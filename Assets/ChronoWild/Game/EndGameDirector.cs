using System.Collections;
using ChronoWild.Core;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ChronoWild.Game
{
    /// <summary>
    /// The end of a run. With every part recovered the player returns to the wrecked time machine
    /// and repairs it (E) while raptor waves attack; finishing the repair is the escape. If the
    /// meteor arrives first, the island is destroyed. Both endings show a summary and clear the save.
    /// </summary>
    public sealed class EndGameDirector : MonoBehaviour
    {
        public static EndGameDirector Instance { get; private set; }

        public float repairSeconds = 45f;
        public float repairRadius = 14f;
        public float interactRadius = 4.5f;

        enum Phase { Searching, ReturnToMachine, Repairing, Ended }
        Phase phase = Phase.Searching;
        MissionDirector mission;
        SurvivalRun survival;
        GameStateController states;
        Transform machine;
        Light machineLight;
        float progress, baseLight;
        bool secondWave;
        int lastWarnedDays = -1;
        float startedAt;

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Start()
        {
            mission = MissionDirector.Instance != null ? MissionDirector.Instance : FindAnyObjectByType<MissionDirector>();
            survival = FindAnyObjectByType<SurvivalRun>();
            states = GameStateController.Instance;
            var wreck = GameObject.Find("Time Machine Wreck");
            machine = wreck != null ? wreck.transform : null;
            machineLight = wreck != null ? wreck.GetComponentInChildren<Light>() : null;
            baseLight = machineLight != null ? machineLight.intensity : 0;
            startedAt = Time.time;
            if (mission != null)
                mission.Objective = "Recupera las 6 piezas de la máquina · Q: escáner";
        }

        /// <summary>True when E at the machine starts the repair (SurvivalRun defers its own E to this).</summary>
        public bool InReach(Vector3 origin) =>
            phase == Phase.ReturnToMachine && machine != null && Flat(origin - machine.position) < interactRadius;

        public string Prompt => "[E] Reparar la máquina del tiempo";
        public bool Ended => phase == Phase.Ended;
        public bool Repairing => phase == Phase.Repairing;

        public void BeginRepair()
        {
            if (phase != Phase.ReturnToMachine)
                return;
            phase = Phase.Repairing;
            SurvivalSounds.Play(Cue.Build, .55f, machine.position, .75f);
            progress = 0;
            var predators = PredatorDirector.Instance;
            int sent = predators != null ? predators.SendWave(machine.position, 3, new Vector2(40f, 55f)) : 0;
            survival?.Notify(sent > 0 ? "El ruido de la máquina atrae a los raptores. ¡Resiste!" : "Reparando la máquina...");
        }

        static float Flat(Vector3 v)
        {
            v.y = 0;
            return v.magnitude;
        }

        void Update()
        {
            if (phase == Phase.Ended || mission == null || survival == null)
                return;
            if (states != null && states.State == GameState.Dead)
                return;

            CheckMeteor();
            if (phase == Phase.Ended)
                return;

            if (phase == Phase.Searching && mission.Recovered >= mission.parts.Length)
            {
                phase = Phase.ReturnToMachine;
                survival.Notify("¡Tienes todas las piezas! Vuelve a la máquina del tiempo en la playa.");
            }

            switch (phase)
            {
                case Phase.Searching:
                    mission.Objective = $"Recupera las piezas de la máquina ({mission.Recovered}/{mission.parts.Length}) · Q: escáner";
                    break;
                case Phase.ReturnToMachine:
                    mission.Objective = "Vuelve a la máquina del tiempo (playa del naufragio) y repárala";
                    break;
                case Phase.Repairing:
                    UpdateRepair();
                    break;
            }
        }

        void UpdateRepair()
        {
            if (states != null && states.State != GameState.Playing)
                return;
            bool near = Flat(survival.transform.position - machine.position) < repairRadius;
            if (near)
                progress += Time.deltaTime / repairSeconds;
            if (machineLight != null)
                machineLight.intensity = baseLight * (1f + 1.5f * progress) * (.8f + .2f * Mathf.Sin(Time.time * 9f));
            mission.Objective = near
                ? $"Reparando la máquina: {Mathf.FloorToInt(progress * 100)} % · ¡defiéndete!"
                : "¡Vuelve junto a la máquina para seguir reparándola!";
            if (!secondWave && progress >= .5f)
            {
                secondWave = true;
                SurvivalSounds.Play(Cue.Scan, .5f, machine.position, .7f);
                PredatorDirector.Instance?.SendWave(machine.position, 4, new Vector2(35f, 50f));
                survival.Notify("¡Más raptores! Aguanta un poco más.");
            }
            if (progress >= 1f)
                StartCoroutine(Ending(true));
        }

        void CheckMeteor()
        {
            int days = mission.DaysLeft;
            if (days != lastWarnedDays)
            {
                if (lastWarnedDays >= 0 && days > 0 && days <= 3)
                    survival.Notify(days == 1 ? "¡Último día antes del impacto!" : $"Quedan {days} días para el impacto.");
                lastWarnedDays = days;
            }
            if (days <= 0 && phase != Phase.Ended)
            {
                // Impact day: the meteor falls and the tsunami hits first, then the ending.
                phase = Phase.Ended;
                WorldScenarios.Play(WorldScenarios.Scenario.MeteorImpact, () => StartCoroutine(Ending(false)), lethal: false);
            }
        }

        IEnumerator Ending(bool escaped)
        {
            phase = Phase.Ended;
            SurvivalSounds.Play(escaped ? Cue.Finish : Cue.Timber, .65f, pitch: escaped ? 1f : .7f);
            mission.Objective = "";
            mission.hudVisible = false;
            SurvivalRun.DeleteSave();
            var canvas = BuildCanvas(out var flash, out var panel, out var title, out var body, out var hint);
            flash.color = escaped ? new Color(.85f, .95f, 1f, 0) : new Color(1f, .45f, .1f, 0);
            var shake = Camera.main != null ? Camera.main.transform : null;
            Vector3 shakeRest = shake != null ? shake.localPosition : Vector3.zero;

            // Build-up: the machine powering up, or the meteor's arrival with the ground shaking.
            for (float t = 0; t < 3f; t += Time.unscaledDeltaTime)
            {
                float k = t / 3f;
                flash.color = new Color(flash.color.r, flash.color.g, flash.color.b, k * k);
                if (shake != null && !escaped)
                    shake.localPosition = shakeRest + Random.insideUnitSphere * .25f * k;
                yield return null;
            }
            if (shake != null)
                shake.localPosition = shakeRest;
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (states != null)
                states.enabled = false;
            var controller = survival.GetComponent<Player.DebugFirstPersonController>();
            if (controller != null)
                controller.enabled = false;

            var clock = DayNightCycle.Instance;
            int day = clock != null ? clock.day : 1;
            int kills = PredatorDirector.Instance != null ? PredatorDirector.Instance.Kills : 0;
            int minutes = Mathf.RoundToInt((Time.time - startedAt) / 60f);
            title.text = escaped ? "Has vuelto a casa" : "El meteorito impactó";
            body.text = (escaped
                    ? "La máquina del tiempo ruge, el aire se pliega y la isla desaparece en un destello. Escapaste del Jurásico antes de que cayera el cielo."
                    : "El cielo se volvió fuego. No lograste reparar la máquina a tiempo y la isla quedó sepultada para siempre.") +
                $"\n\nDías sobrevividos: {day}     Piezas: {mission.Recovered}/{mission.parts.Length}\n" +
                $"Dinosaurios abatidos: {kills}     Estructuras: {survival.StructureCount}     Tiempo: {minutes} min";
            hint.text = "Pulsa ENTER para volver al menú principal";
            panel.gameObject.SetActive(true);

            var reveal = panel.gameObject.AddComponent<CanvasGroup>();
            for (float t = 0; t < 1f; t += Time.unscaledDeltaTime)
            {
                reveal.alpha = Mathf.SmoothStep(0, 1, t);
                title.rectTransform.localScale = Vector3.one * Mathf.Lerp(escaped ? .92f : 1.12f, 1f, reveal.alpha);
                yield return null;
            }
            reveal.alpha = 1;
            title.rectTransform.localScale = Vector3.one;
            while (Keyboard.current == null || !(Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
            {
                hint.color = new Color(1, 1, 1, .55f + .45f * Mathf.Sin(Time.unscaledTime * 3f));
                yield return null;
            }
            Time.timeScale = 1f;
            if (states != null)
            {
                states.enabled = true;
                states.MainMenu();
            }
            else
                UnityEngine.SceneManagement.SceneManager.LoadScene(0);
            Destroy(canvas, 2f);
        }

        GameObject BuildCanvas(out Image flash, out RectTransform panel, out Text title, out Text body, out Text hint)
        {
            var go = new GameObject("Final", typeof(Canvas), typeof(CanvasScaler));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var titleFont = Resources.Load<Font>("SurvivalGuide/NotoSans-CondensedBlack") ?? font;

            flash = Stretch(new GameObject("Destello", typeof(Image)), go.transform).GetComponent<Image>();
            panel = new GameObject("Resumen", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            panel.SetParent(go.transform, false);
            panel.sizeDelta = new Vector2(1100, 560);
            panel.GetComponent<Image>().color = new Color32(16, 34, 42, 245);
            title = Label(panel, titleFont, 72, new Vector2(0, 175), new Vector2(1000, 110), new Color32(255, 186, 91, 255));
            body = Label(panel, font, 28, new Vector2(0, -10), new Vector2(960, 260), new Color32(248, 242, 222, 255));
            hint = Label(panel, font, 26, new Vector2(0, -225), new Vector2(960, 50), Color.white);
            panel.gameObject.SetActive(false);
            return go;
        }

        static GameObject Stretch(GameObject go, Transform parent)
        {
            var r = go.GetComponent<RectTransform>();
            r.SetParent(parent, false);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            return go;
        }

        static Text Label(RectTransform parent, Font font, int size, Vector2 position, Vector2 dimensions, Color color)
        {
            var text = new GameObject("Texto", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(parent, false);
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = dimensions;
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }
    }
}
