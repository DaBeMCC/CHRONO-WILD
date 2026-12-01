using ChronoWild.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChronoWild.Story
{
    /// <summary>
    /// Runs the survival mission: the parts to recover, the journal entries found with them, the
    /// light beam that points at the next part and the countdown to the meteor impact.
    /// </summary>
    public class MissionDirector : MonoBehaviour
    {
        public static MissionDirector Instance { get; private set; }

        public Transform player;
        public MachinePart[] parts = new MachinePart[0];
        [Tooltip("Days left before the impact on the first day of the mission.")]
        public int impactDays = 15;
        [TextArea] public string finalEntry = "Tenemos todas las piezas. Con el núcleo en su sitio podemos reparar la máquina. Quizá volvamos a casa antes de que caiga el cielo.";
        public bool hudVisible = true;
        [Tooltip("Light beams over the nearest part. Off in survival mode, where the scanner gives hints instead.")]
        public bool guideBeams = true;
        /// <summary>Current objective, shown under the mission status (set by the end-game rules).</summary>
        public string Objective { get; set; }
        public event System.Action<MachinePart> PartRecovered;

        [Header("Voice")]
        [Tooltip("Day-one log read at the end of the intro.")]
        public AudioClip introVoice;
        public AudioClip finalVoice;
        [Range(0f, 1f)] public float voiceVolume = 1f;
        AudioSource voice;

        public int Recovered { get; private set; }
        public bool PartInReach => nearby != null;
        public bool InterfaceOpen { get; set; }
        public int DaysLeft
        {
            get
            {
                var clock = DayNightCycle.Instance;
                return Mathf.Max(0, impactDays - ((clock != null ? clock.day : 1) - 1));
            }
        }

        string message;
        float messageUntil;
        MachinePart nearby, extracting;
        float extractionLeft;
        public string PartPrompt => extracting ? $"Soltando el anclaje… {Mathf.CeilToInt(extractionLeft)} s" :
            nearby ? (Recovered == 0 ? "[E] Recuperar " : "[E] Soltar el anclaje de ") + nearby.displayName : "";
        GUIStyle  messageStyle, promptStyle;

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Start()
        {
            foreach (var part in parts)
                if (part != null) part.player = player;
            UpdateGuide();
        }

        /// <summary>Shows a journal line; with a voice clip it is read aloud and the text stays as its subtitle.</summary>
        public void ShowMessage(string text, float seconds = 9f, AudioClip clip = null)
        {
            if (clip != null)
            {
                if (voice == null)
                {
                    voice = gameObject.AddComponent<AudioSource>();
                    voice.playOnAwake = false;
                    voice.spatialBlend = 0f;
                }
                voice.Stop();
                voice.clip = clip;
                voice.volume = voiceVolume;
                voice.Play();
                seconds = Mathf.Max(seconds, clip.length + 1.5f);
            }
            message = text;
            messageUntil = Time.time + seconds;
        }

        void UpdateGuide()
        {
            // Only the nearest unrecovered part keeps its beam, so the island always says where to go next.
            if (player == null)
                return;
            if (!guideBeams)
            {
                foreach (var part in parts)
                    if (part != null) part.SetGuided(false);
                return;
            }
            MachinePart next = null;
            float best = float.MaxValue;
            foreach (var part in parts)
            {
                if (part == null || part.Collected) continue;
                float d = Vector3.Distance(part.transform.position, player.position);
                if (d < best) { best = d; next = part; }
            }
            foreach (var part in parts)
                if (part != null) part.SetGuided(part == next);
        }

        void Update()
        {
            nearby = null;
            if (player == null)
                return;
            foreach (var part in parts)
            {
                if (part == null || part.Collected) continue;
                if (Vector3.Distance(part.transform.position, player.position) <= part.pickupRadius)
                    nearby = part;
            }
            var keyboard = Keyboard.current;
            bool interactive = nearby && !IntroCinematic.Playing && Time.timeScale > 0 && Cursor.lockState == CursorLockMode.Locked;
            if (extracting && extracting != nearby && !IntroCinematic.Playing)
                ShowMessage("Has soltado el anclaje. Vuelve a la pieza para reintentarlo.", 2.5f);
            if (!interactive || extracting != nearby) extracting = null;
            if (interactive && !extracting && keyboard?.eKey.wasPressedThisFrame == true)
            {
                extracting = nearby;
                extractionLeft = Recovered == 0 ? 0f : Mathf.Min(6f, 1f + Recovered);
            }
            if (extracting && (extractionLeft -= Time.deltaTime) <= 0f)
            {
                extracting = null;
                nearby.Collect();
                Recovered++;
                PartRecovered?.Invoke(nearby);
                ShowMessage(nearby.journalEntry, 9f, nearby.voiceLine);
                if (Recovered == parts.Length)
                    Invoke(nameof(ShowFinal), Mathf.Max(9.5f, nearby.voiceLine != null ? nearby.voiceLine.length + 2f : 0f));
                UpdateGuide();
            }
            else if (Time.frameCount % 30 == 0)
            {
                UpdateGuide();
            }
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame)
                hudVisible = !hudVisible;
        }

        void ShowFinal() => ShowMessage(finalEntry, 12f, finalVoice);

        /// <summary>Which parts are recovered, in the order of <see cref="parts"/> (for saved games).</summary>
        public bool[] CollectedFlags()
        {
            var flags = new bool[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                flags[i] = parts[i] != null && parts[i].Collected;
            return flags;
        }

        /// <summary>Restores recovered parts from a saved game without replaying their journal entries.</summary>
        public void RestoreProgress(bool[] collected)
        {
            if (collected == null)
                return;
            for (int i = 0; i < parts.Length && i < collected.Length; i++)
                if (collected[i] && parts[i] != null && !parts[i].Collected)
                {
                    parts[i].Collect();
                    Recovered++;
                }
            UpdateGuide();
        }

        void OnGUI()
        {
            // IMGUI draws over every canvas: hide while a menu, the backpack or the death screen is up (cursor free).
            if (!hudVisible || InterfaceOpen || IntroCinematic.Playing || Cursor.lockState != CursorLockMode.Locked)
                return;
            if (messageStyle == null)
            {
                // The game's condensed title font for the status lines; scaled with the screen height.
                var title = Resources.Load<Font>("SurvivalGuide/NotoSans-CondensedBlack");
                int scale = Mathf.RoundToInt(Mathf.Clamp(Screen.height / 1080f, .7f, 2f) * 100);
                messageStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 21 * scale / 100, wordWrap = true };
                promptStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 * scale / 100, font = title };
            }
            if (nearby != null)
            {
                Shadowed(new Rect(0, Screen.height * 0.58f, Screen.width, 30), PartPrompt, promptStyle, Color.white);
            }
            if (!string.IsNullOrEmpty(message) && Time.time < messageUntil)
            {
                float alpha = Mathf.Clamp01((messageUntil - Time.time) / 1.2f);
                float messageWidth = Mathf.Min(1000f, Screen.width - 80f);
                Shadowed(new Rect((Screen.width - messageWidth) * 0.5f, Screen.height * 0.8f - 150, messageWidth, 150), message, messageStyle, new Color(1f, 0.95f, 0.85f, alpha));
            }
        }

        static void Shadowed(Rect rect, string text, GUIStyle style, Color color)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.75f);
            GUI.Label(new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height), text, style);
            GUI.color = color;
            GUI.Label(rect, text, style);
            GUI.color = old;
        }
    }
}
