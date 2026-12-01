using System;
using ChronoWild.Core;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.UI;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ChronoWild.Game
{
    /// <summary>
    /// The guided route through the whole game, one objective at a time: basic resources, the axe,
    /// felling a tree, fire, hunting, cooking, a shelter, then each machine part in turn and finally
    /// the repair. Every step says what to do, where it is ("to the north-east, on your left,
    /// about 120 m") with an on-screen marker, and why it matters. A continued game picks up at the
    /// part hunt. J hides it.
    /// </summary>
    [DefaultExecutionOrder(40)]
    public sealed class StarterGuide : MonoBehaviour
    {
        sealed class Step
        {
            public string title, text, why;
            /// <summary>Pickup id to point at (nearest of that kind).</summary>
            public string target;
            /// <summary>Or any other place to point at (null when there is none right now).</summary>
            public Func<Transform> follow;
            public Func<bool> done;
            public Action begin;
            /// <summary>Part of the story route, also shown in continued games.</summary>
            public bool story;
        }

        SurvivalRun run;
        SurvivalHUD survivalHud;
        MissionDirector mission;
        Step[] steps;
        int index = -1;
        int baseline;
        Vector3 firstCamp;
        bool hidden;
        Canvas canvas;
        RectTransform card, marker, arrow;
        GameObject diamondGo;
        Text stepLabel, title, body, why, distance, hint;
        Image progressFill;
        Transform target;
        string targetName;
        float retarget, finishedAt = -1;

        /// <summary>Current objective title (the play-test bot reads it).</summary>
        public static string CurrentObjective { get; private set; }
        /// <summary>Where the current objective is, if it has a place.</summary>
        public static Transform CurrentTarget { get; private set; }
        public static StarterGuide Instance { get; private set; }
        /// <summary>Hides the guide card (recording the showcase video).</summary>
        public static bool HiddenForVideo { get; set; }

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Start()
        {
            run = FindAnyObjectByType<SurvivalRun>();
            mission = MissionDirector.Instance != null ? MissionDirector.Instance : FindAnyObjectByType<MissionDirector>();
            if (run == null)
            {
                enabled = false;
                return;
            }
            bool continued = SurvivalRun.LoadRequested;
            BuildSteps();
            BuildUi();
            // A continued game: the player already knows the basics; start at the first unfinished story step.
            if (continued)
            {
                int first = Array.FindIndex(steps, s => s.story);
                index = Mathf.Max(-1, first - 1);
                Invoke(nameof(SkipFinished), 1.5f); // after the save has restored the parts
                return;
            }
            firstCamp = run.transform.position;
            Advance();
        }

        void HearMovementNearCamp()
        {
            if (run.HasCampfire) return;
            Vector3 towardCamp = Vector3.ProjectOnPlane(firstCamp - run.transform.position, Vector3.up);
            if (towardCamp.sqrMagnitude < 1f) towardCamp = -run.transform.forward;
            Vector3 soundPosition = run.transform.position + towardCamp.normalized * 7f + run.transform.right * 2f;
            SurvivalSounds.Play(Cue.Rustle, .8f, soundPosition, .82f);
            run.Notify("Venía de donde dejé las ramas. Todavía puedo encender el fuego aquí.");
            var threats = run.GetComponent<ThreatSense>();
            if (threats) threats.Startle();
        }

        void SkipFinished()
        {
            Advance();
            while (index < steps.Length && steps[index].done())
                Advance();
        }

        void BuildSteps()
        {
            int Wood() => run.Count(SurvivalRun.Supply.Wood);
            int Water() => run.Count(SurvivalRun.Supply.Water) + run.Count(SurvivalRun.Supply.DirtyWater);
            var list = new System.Collections.Generic.List<Step>
            {
                new Step { title = "Busca madera", target = "wood",
                           text = "E · Recoge 3 ramas.",
                           why = "La madera es la base de todo: herramientas, fuego y refugio.",
                           done = () => run.HasCampfire || Wood() >= 3 },
                new Step { title = "Busca piedras", target = "stone",
                           text = "E · Recoge 3 piedras.",
                           why = "Una piedra afilada es la hoja de tu primera hacha.",
                           done = () => run.HasCampfire || run.Count(SurvivalRun.Supply.Stone) >= 3 },
                new Step { title = "Enciende un fogón",
                           text = "B · Coloca el fogón. E · Añade materiales.",
                           why = "El fuego asa la comida, hierve el agua, da luz y los depredadores lo evitan.",
                           begin = HearMovementNearCamp, done = () => run.HasCampfire },
                new Step { title = "Busca fibra", target = "fiber",
                           text = "E · Recoge fibra de helecho.",
                           why = "La fibra vegetal es tu cuerda: ata la piedra al mango y cubre techos.",
                           begin = () => baseline = run.Count(SurvivalRun.Supply.Fiber), done = () => run.Count(SurvivalRun.Supply.Fiber) >= baseline + 1 },
                new Step { title = "Consigue agua", target = "water",
                           text = "E · Recoge agua en la orilla.",
                           why = "Sin agua solo se aguantan unos 3 días. El agua sucia lleva bacterias: hay que hervirla.",
                           begin = () => baseline = Water(), done = () => Water() > baseline },
                new Step { title = "Fabrica un hacha",
                           text = "P · Fabricar → Hacha.",
                           why = "Las hachas de piedra se usaron durante más de un millón de años.",
                           done = () => run.Owns(SurvivalRun.Tool.Axe) },
                new Step { title = "Tala un árbol",
                           text = "1 · Equipa el hacha. Clic · Tala.",
                           why = "Los troncos (cárgalos con E, suelta con G) sirven para paredes, leñera y cabaña.",
                           begin = () => baseline = run.FelledCount, done = () => run.FelledCount > baseline },
                new Step { title = "Fabrica una lanza",
                           text = "P · Fabricar → Lanza.",
                           why = "La lanza llega lejos: así cazas sin que te alcancen.",
                           done = () => run.Owns(SurvivalRun.Tool.Spear) },
                new Step { title = "Caza una presa", follow = NearestDryosaur,
                           text = "2 · Equipa la lanza. E · Recoge la carne.",
                           why = "Las presas huyen antes si corres. Una sola pieza de carne basta.",
                           begin = () => baseline = run.Count(SurvivalRun.Supply.RawMeat) + run.Count(SurvivalRun.Supply.CookedMeat),
                           done = () => run.Count(SurvivalRun.Supply.RawMeat) + run.Count(SurvivalRun.Supply.CookedMeat) > baseline },
                new Step { title = "Asa la carne",
                           text = "E · Cocina en el fogón.",
                           why = "Cocinar mata parásitos. La carne cruda se pudre rápido: no la guardes mucho.",
                           begin = () => baseline = run.Count(SurvivalRun.Supply.CookedMeat),
                           done = () => run.Count(SurvivalRun.Supply.CookedMeat) > baseline },
                new Step { title = "Construye un refugio",
                           text = "B · Planos → Refugio.",
                           why = "Dormir guarda la partida y recupera energía. De noche salen los raptores.",
                           done = () => run.HasBed },
            };
            int partCount = mission != null ? mission.parts.Length : 6;
            for (int i = 0; i < partCount; i++)
            {
                int needed = i + 1;
                list.Add(new Step
                {
                    story = true,
                    title = $"Pieza {needed} de {partCount}",
                    follow = NearestPart,
                    text = needed == 1 ? "Recupera la pieza del naufragio con E." : "Q · Escanea. E · Suelta el anclaje.",
                    why = needed == 1 ? "Q usa el escáner si pierdes el rastro. Lleva antorcha si se hace de noche."
                        : needed == partCount ? "¡La última! Después vuelve a la máquina." : "Los restos de la expedición siguen la ribera, el páramo y la falda del volcán. Busca las brasas al anochecer.",
                    done = () => mission == null || mission.Recovered >= needed,
                });
            }
            list.Add(new Step
            {
                story = true,
                title = "Repara la máquina",
                follow = Machine,
                text = "E · Repara y defiende la máquina.",
                why = "Tienes que aguantar cerca de la máquina hasta que termine.",
                done = () => EndGameDirector.Instance != null && (EndGameDirector.Instance.Repairing || EndGameDirector.Instance.Ended),
            });
            steps = list.ToArray();
        }

        /// <summary>Skips the current objective (the play-test bot uses it when one is blocked).</summary>
        public void SkipCurrent()
        {
            if (steps != null && index >= 0 && index < steps.Length && finishedAt < 0)
                Advance();
        }

        Transform NearestDryosaur()
        {
            // Already hunted one: point at its meat instead of the next animal (one kill is enough).
            foreach (var p in FindObjectsByType<ResourcePickup>())
                if (p.isActiveAndEnabled && p.itemId == "meat_raw" && (p.transform.position - run.transform.position).sqrMagnitude < 80f * 80f)
                {
                    targetName = "Carne cruda";
                    return p.transform;
                }
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (var dino in FindObjectsByType<Dryosaur>())
            {
                if (dino.IsDead) continue;
                float d = (dino.transform.position - run.transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = dino.transform; }
            }
            return best;
        }

        Transform NearestPart()
        {
            if (mission == null) return null;
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (var part in mission.parts)
            {
                if (part == null || part.Collected) continue;
                float d = (part.transform.position - run.transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = part.transform; }
            }
            return best;
        }

        static Transform Machine()
        {
            var wreck = GameObject.Find("Time Machine Wreck");
            return wreck != null ? wreck.transform : null;
        }

        void Advance()
        {
            index++;
            if (index >= steps.Length)
            {
                finishedAt = Time.time;
                CurrentObjective = null;
                CurrentTarget = null;
                stepLabel.text = "RUTA COMPLETADA";
                title.text = "¡Lo lograste!";
                body.text = "Has recorrido toda la ruta. Sigue explorando la isla.";
                why.text = "";
                marker.gameObject.SetActive(false);
                progressFill.rectTransform.anchorMax = new Vector2(1, 1);
                SurvivalSounds.Play(Cue.Finish, .3f);
                return;
            }
            if (index > 0)
                SurvivalSounds.Play(Cue.Finish, .22f, pitch: 1.2f);
            var step = steps[index];
            step.begin?.Invoke();
            stepLabel.text = $"OBJETIVO {index + 1} DE {steps.Length}";
            title.text = step.title;
            body.text = step.text;
            why.gameObject.SetActive(false);
            CurrentObjective = step.title;
            progressFill.rectTransform.anchorMax = new Vector2(index / (float)steps.Length, 1);
            target = null;
            retarget = 0;
        }

        void Update()
        {
            if (steps == null || index < 0)
                return;
            if (Keyboard.current?.jKey.wasPressedThisFrame == true)
                hidden = !hidden;
            bool playing = GameStateController.Instance == null || GameStateController.Instance.State == GameState.Playing;
            if (!survivalHud && run) survivalHud = run.GetComponentInChildren<SurvivalHUD>(true);
            if (!survivalHud) survivalHud = FindAnyObjectByType<SurvivalHUD>();
            canvas.enabled = !HiddenForVideo && !(survivalHud && survivalHud.PhoneVisible) && !hidden && playing && !IntroCinematic.Playing;
            if (finishedAt >= 0)
            {
                if (Time.time - finishedAt > 9f)
                {
                    Destroy(canvas.gameObject);
                    enabled = false;
                }
                return;
            }
            if (index < steps.Length && steps[index].done())
            {
                Advance();
                return;
            }
            UpdateMarker();
        }

        void UpdateMarker()
        {
            var step = steps[index];
            if (string.IsNullOrEmpty(step.target) && step.follow == null)
            {
                CurrentTarget = null;
                marker.gameObject.SetActive(false);
                return;
            }
            if (Time.time >= retarget || target == null || !target.gameObject.activeInHierarchy)
            {
                retarget = Time.time + 1f;
                if (step.follow != null)
                {
                    targetName = step.title;
                    target = step.follow();
                }
                else
                {
                    var pickup = Nearest(step.target);
                    target = pickup != null ? pickup.transform : null;
                    targetName = pickup != null ? pickup.displayName : null;
                }
            }
            CurrentTarget = target;
            var cam = Camera.main;
            if (mission && mission.Recovered > 0 && target && target.GetComponent<MachinePart>())
            {
                marker.gameObject.SetActive(false);
                return;
            }
            if (target == null || cam == null)
            {
                marker.gameObject.SetActive(false);
                return;
            }
            marker.gameObject.SetActive(true);
            Vector3 world = target.position + Vector3.up * 1.1f;
            Vector3 screen = cam.WorldToScreenPoint(world);
            var rootRect = (RectTransform)canvas.transform;
            float scale = rootRect.rect.width / Screen.width;
            Vector2 half = rootRect.rect.size * .5f;
            Vector2 pos = new Vector2(screen.x, screen.y) * scale - half;
            if (screen.z < 0)
                pos = -pos;
            // Off screen or behind: pin to the edge, pointing the right way.
            Vector2 limit = half - new Vector2(70, 70);
            bool offScreen = screen.z < 0 || Mathf.Abs(pos.x) > limit.x || Mathf.Abs(pos.y) > limit.y;
            if (offScreen)
            {
                float k = Mathf.Min(limit.x / Mathf.Max(.01f, Mathf.Abs(pos.x)), limit.y / Mathf.Max(.01f, Mathf.Abs(pos.y)));
                pos *= Mathf.Min(1f, k);
            }
            // Off screen it becomes an arrow at the edge pointing the way to go.
            diamondGo.SetActive(!offScreen);
            arrow.gameObject.SetActive(offScreen);
            if (offScreen)
                arrow.localEulerAngles = new Vector3(0, 0, Mathf.Atan2(pos.y, pos.x) * Mathf.Rad2Deg);
            marker.anchoredPosition = pos;
            Vector3 delta = target.position - run.transform.position;
            float metres = new Vector2(delta.x, delta.z).magnitude;
            string where = metres < 8f ? "¡aquí mismo!" : $"{Where(delta, cam.transform.forward)} · {Mathf.RoundToInt(metres)} m";
            distance.text = $"{targetName}\n{where}";
            float pulse = .85f + .15f * Mathf.Sin(Time.unscaledTime * 4f);
            marker.localScale = Vector3.one * pulse;
        }

        static readonly string[] Compass = { "norte", "noreste", "este", "sureste", "sur", "suroeste", "oeste", "noroeste" };

        /// <summary>"al noreste, a tu izquierda": compass point plus where that is relative to the view.</summary>
        static string Where(Vector3 delta, Vector3 view)
        {
            float bearing = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            string point = Compass[Mathf.RoundToInt(Mathf.Repeat(bearing, 360f) / 45f) % 8];
            float relative = Vector3.SignedAngle(new Vector3(view.x, 0, view.z), new Vector3(delta.x, 0, delta.z), Vector3.up);
            string side = Mathf.Abs(relative) < 30f ? "delante" : Mathf.Abs(relative) > 135f ? "detrás de ti"
                : relative > 0 ? "a tu derecha" : "a tu izquierda";
            return $"al {point}, {side}";
        }

        ResourcePickup Nearest(string itemId)
        {
            ResourcePickup best = null;
            float bestDistance = 160f * 160f;
            foreach (var pickup in FindObjectsByType<ResourcePickup>())
            {
                if (!pickup.isActiveAndEnabled || pickup.itemId != itemId)
                    continue;
                float d = (pickup.transform.position - run.transform.position).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = pickup;
                }
            }
            return best;
        }

        void BuildUi()
        {
            canvas = UiKit.Overlay("Guía de inicio", 60);
            var root = (RectTransform)canvas.transform;

            card = UiKit.Rect(root, "Tarjeta", Vector2.zero, new Vector2(440, 94));
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0, 1);
            card.anchoredPosition = new Vector2(36, -300);
            var bg = card.gameObject.AddComponent<Image>();
            bg.color = new Color(.02f, .02f, .02f, .69f);
            bg.raycastTarget = false;
            UiKit.Image(card, "Acento", UiKit.Accent, new Vector2(-219, 0), new Vector2(2, 94));
            stepLabel = UiKit.Label(card, "", false, 15, UiKit.Accent, new Vector2(10, 32), new Vector2(420, 24), TextAnchor.MiddleLeft);
            title = UiKit.Label(card, "", true, 23, UiKit.Text, new Vector2(10, 7), new Vector2(420, 40), TextAnchor.MiddleLeft);
            body = UiKit.Label(card, "", false, 16, UiKit.Text, new Vector2(10, -29), new Vector2(420, 39), TextAnchor.UpperLeft);
            why = UiKit.Label(card, "", false, 15, new Color(.91f, .78f, .55f, .9f), new Vector2(10, -66), new Vector2(420, 40), TextAnchor.UpperLeft);
            hint = UiKit.Label(card, "J · ocultar guía", false, 13, new Color(1, 1, 1, .35f), new Vector2(144, 32), new Vector2(140, 18), TextAnchor.MiddleRight);
            var track = UiKit.Image(card, "Progreso", new Color(1, 1, 1, .12f), new Vector2(0, -46), new Vector2(440, 2));
            progressFill = UiKit.Image(track.transform, "Relleno", UiKit.Accent, Vector2.zero, Vector2.zero);
            UiKit.Stretch(progressFill.rectTransform);
            progressFill.rectTransform.anchorMax = new Vector2(0, 1);

            marker = UiKit.Rect(root, "Marcador", Vector2.zero, new Vector2(30, 30));
            var diamond = UiKit.Image(marker, "Rombo", UiKit.Accent, Vector2.zero, new Vector2(22, 22));
            diamond.rectTransform.localEulerAngles = new Vector3(0, 0, 45);
            var outline = diamond.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, .7f);
            outline.effectDistance = new Vector2(2, 2);
            diamondGo = diamond.gameObject;
            arrow = UiKit.Rect(marker, "Flecha", Vector2.zero, new Vector2(56, 56));
            var head = UiKit.Label(arrow, "►", false, 40, UiKit.Accent, Vector2.zero, new Vector2(56, 56), TextAnchor.MiddleCenter);
            var arrowOutline = head.gameObject.AddComponent<Outline>();
            arrowOutline.effectColor = new Color(0, 0, 0, .75f);
            arrowOutline.effectDistance = new Vector2(2, 2);
            arrow.gameObject.SetActive(false);
            distance = UiKit.Label(marker, "", false, 16, UiKit.Text, new Vector2(0, -36), new Vector2(280, 46), shadow: true);
            marker.gameObject.SetActive(false);
        }
    }
}
