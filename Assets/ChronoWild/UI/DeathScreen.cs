using ChronoWild.Core;
using ChronoWild.Health;
using ChronoWild.Story;
using ChronoWild.Survival;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ChronoWild.UI
{
    /// <summary>
    /// Game over screen: what killed the player, a short summary of the run and clear choices —
    /// load the last save (made by sleeping), start again, or go back to the main menu.
    /// </summary>
    public sealed class DeathScreen : MonoBehaviour
    {
        GameStateController states;
        PlayerHealth health;
        Canvas canvas;
        CanvasGroup group;
        RawImage background;
        Text cause, stats;
        Button load, retry, menu;
        Transform fallenCamera;
        Vector3 eyePosition;
        Quaternion eyeRotation;
        float shownAt;
        float startedAt;

        public void Initialize(GameStateController controller, PlayerHealth playerHealth)
        {
            states = controller;
            health = playerHealth;
            startedAt = Time.time;
            UiKit.EnsureEventSystem();
            canvas = UiKit.Overlay("Pantalla de muerte", 400);
            // A root canvas: nested under the HUD it would inherit a 100x100 rect.
            group = canvas.gameObject.AddComponent<CanvasGroup>();
            var root = (RectTransform)canvas.transform;

            background = UiKit.Stretch(UiKit.Rect(root, "Fondo", Vector2.zero, Vector2.zero)).gameObject.AddComponent<RawImage>();
            background.texture = UiKit.Gradient(new Color(.32f, .02f, .02f, .92f), new Color(0, 0, 0, .97f));
            background.raycastTarget = true;

            UiKit.Label(root, "HAS MUERTO", true, 128, UiKit.Danger, new Vector2(0, 250), new Vector2(1400, 170), shadow: true);
            cause = UiKit.Label(root, "", false, 34, UiKit.Text, new Vector2(0, 150), new Vector2(1200, 50), shadow: true);
            UiKit.Image(root, "Separador", new Color(1, 1, 1, .18f), new Vector2(0, 108), new Vector2(520, 2));
            stats = UiKit.Label(root, "", false, 24, UiKit.Muted, new Vector2(0, 66), new Vector2(1200, 40));

            float y = -40;
            {
                load = UiKit.Button(root, "Cargar última partida", new Vector2(0, y), new Vector2(420, 62), LoadLast, true);
                y -= 78;
            }
            retry = UiKit.Button(root, "Reintentar", new Vector2(0, y), new Vector2(420, 62), Retry, load == null);
            y -= 78;
            menu = UiKit.Button(root, "Menú principal", new Vector2(0, y), new Vector2(420, 62), Menu, false);
            UiKit.Label(root, "La partida se guarda al llegar al fogón y al descansar.", false, 20, new Color(1, 1, 1, .45f),
                new Vector2(0, -400), new Vector2(1200, 30));
            canvas.gameObject.SetActive(false);
            states.StateChanged += OnState;
        }

        void OnDestroy()
        {
            if (states != null)
                states.StateChanged -= OnState;
        }

        void OnState(GameState state)
        {
            if (state != GameState.Dead)
                return;
            load.interactable = SurvivalRun.HasSave;
            canvas.gameObject.SetActive(true);
            fallenCamera = Camera.main ? Camera.main.transform : null;
            if (fallenCamera)
            {
                eyePosition = fallenCamera.localPosition;
                eyeRotation = fallenCamera.localRotation;
            }
            if (health && health.LastKind == DamageKind.Drown)
                SurvivalSounds.Play(Cue.Bubbles, .65f, pitch: .65f);
            shownAt = Time.unscaledTime;
            group.alpha = 0;
            string why = health != null && !string.IsNullOrEmpty(health.LastCause) ? health.LastCause : "La isla no perdona.";
            cause.text = why;
            var clock = World.DayNightCycle.Instance;
            var mission = MissionDirector.Instance;
            int kills = Game.PredatorDirector.Instance != null ? Game.PredatorDirector.Instance.Kills : 0;
            int minutes = Mathf.Max(1, Mathf.RoundToInt((Time.time - startedAt) / 60f));
            stats.text = $"Día {(clock != null ? clock.day : 1)}     ·     Piezas {(mission != null ? mission.Recovered : 0)}/{(mission != null ? mission.parts.Length : 6)}" +
                         $"     ·     Dinosaurios abatidos {kills}     ·     {minutes} min";
            EventSystem.current?.SetSelectedGameObject((load.interactable ? load : retry).gameObject);
        }

        void Update()
        {
            if (canvas == null || !canvas.gameObject.activeSelf)
                return;
            float elapsed = Time.unscaledTime - shownAt;
            bool drowned = health && health.LastKind == DamageKind.Drown;
            float collapse = Mathf.SmoothStep(0, 1, elapsed / (drowned ? 2.1f : 1.05f));
            if (fallenCamera)
            {
                fallenCamera.localPosition = eyePosition + Vector3.down * (.55f * collapse);
                fallenCamera.localRotation = eyeRotation * Quaternion.Euler(drowned ? -18f * collapse : 12f * collapse, 0, (drowned ? 14f : 30f) * collapse);
            }
            background.color = drowned ? new Color(.35f, .68f, .76f) : Color.white;
            group.alpha = Mathf.SmoothStep(0f, 1f, (elapsed - .25f) / (drowned ? 2f : 1.3f));
            float settle = Mathf.SmoothStep(0f, 1f, (elapsed - .25f) / 1.1f);
            cause.rectTransform.anchoredPosition = new Vector2(0, Mathf.Lerp(170f, 150f, settle));
            cause.color = new Color(cause.color.r, cause.color.g, cause.color.b, settle);
            group.interactable = group.blocksRaycasts = group.alpha > .6f;
        }

        void LoadLast()
        {
            SurvivalRun.LoadRequested = true;
            IntroCinematic.SkipNext = true;
            Reload();
        }

        void Retry()
        {
            IntroCinematic.SkipNext = true;
            Reload();
        }

        void Menu() => states.MainMenu();

        static void Reload()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }
}
