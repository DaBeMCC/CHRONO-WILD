using ChronoWild.Core;
using ChronoWild.Story;
using ChronoWild.Survival;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChronoWild.Game
{
    /// <summary>
    /// Survival rules for the machine parts: no light beams, each part is scattered to a random
    /// hidden spot around where it fell (seeded per game and saved), and a handheld scanner (Q)
    /// gives a rough bearing and distance to the nearest part on a cooldown.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class PartHunt : MonoBehaviour
    {
        public float scatterMin = 30f;
        public float scatterMax = 75f;
        public float scannerCooldown = 45f;
        public float scannerEnergy = .03f;

        /// <summary>Seed of the current game's scatter (saved with the game).</summary>
        public static int Seed { get; private set; }
        public float ScannerReadyIn => Mathf.Max(0, readyAt - Time.time);

        MissionDirector mission;
        SurvivalRun survival;
        float readyAt, echoAt, echoUntil;
        MachinePart responding;

        void Start()
        {
            mission = MissionDirector.Instance != null ? MissionDirector.Instance : FindAnyObjectByType<MissionDirector>();
            survival = FindAnyObjectByType<SurvivalRun>();
            if (mission == null)
            {
                enabled = false;
                return;
            }
            mission.guideBeams = false;
            mission.PartRecovered += OnPartRecovered;
            Seed = SurvivalRun.LoadRequested && SurvivalRun.SavedPartSeed() is int saved ? saved : System.Environment.TickCount & 0x7fffffff;
            Scatter(Seed);

            var hud = FindAnyObjectByType<UI.GameHUD>();
            if (hud != null)
                for (int i = 0; i < hud.tips.Length; i++)
                    if (hud.tips[i].Contains("haz de luz"))
                        hud.tips[i] = "Usa el escáner (Q) para orientarte: indica la dirección, no el lugar exacto.";
        }

        int Found => mission != null ? mission.Recovered : 0;
        float Cooldown => Mathf.Min(120f, scannerCooldown + 15f * Found);

        // Each part found makes the rest harder: dimmer glow, a slower and coarser scanner.
        void OnPartRecovered(MachinePart part)
        {
            FieldNotes.Mark(part.displayName);
            foreach (var other in mission.parts)
                if (other != null && !other.Collected && other.glowLight != null)
                {
                    other.glowLight.range *= .75f;
                    other.SignalStrength *= .8f;
                }
            if (Found < mission.parts.Length && Found >= 2)
                survival?.Notify("Las piezas que quedan emiten menos señal: el escáner será menos preciso.");
        }

        void Scatter(int seed)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain == null)
                return;
            var rng = new System.Random(seed);
            // The first part lies beside the wreck: a short, safe tutorial pickup.
            for (int i = 1; i < mission.parts.Length; i++)
            {
                var part = mission.parts[i];
                if (part == null || part.Collected)
                    continue;
                Vector3 origin = part.transform.position;
                for (int attempt = 0; attempt < 60; attempt++)
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float distance = Mathf.Lerp(scatterMin, scatterMax, (float)rng.NextDouble());
                    var spot = origin + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * distance;
                    float ground = terrain.SampleHeight(spot) + terrain.transform.position.y;
                    if (ground < 1.6f)
                        continue;
                    var normal = terrain.terrainData.GetInterpolatedNormal(
                        (spot.x - terrain.transform.position.x) / terrain.terrainData.size.x,
                        (spot.z - terrain.transform.position.z) / terrain.terrainData.size.z);
                    if (Vector3.Angle(normal, Vector3.up) > 30f)
                        continue;
                    spot.y = ground + .45f;
                    bool blocked = false;
                    foreach (var c in Physics.OverlapSphere(spot + Vector3.up * .6f, .7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        if (!(c is TerrainCollider) && !c.transform.IsChildOf(part.transform))
                        {
                            blocked = true;
                            break;
                        }
                    if (blocked)
                        continue;
                    part.Relocate(spot, (float)rng.NextDouble() * 360f);
                    break;
                }
            }
        }

        void Update()
        {
            if (survival == null || GameStateController.Instance == null || GameStateController.Instance.State != GameState.Playing || IntroCinematic.Playing)
                return;
            if (responding && !responding.Collected && Time.time < echoUntil && Time.time >= echoAt)
            {
                float range = Vector3.Distance(survival.transform.position, responding.transform.position);
                float fraction = Mathf.Clamp01(range / 24f);
                SurvivalSounds.Play(Cue.Scan, .48f, responding.transform.position, Mathf.Lerp(1.45f, .85f, fraction));
                echoAt = Time.time + Mathf.Lerp(.65f, 2f, fraction);
            }
            if (Keyboard.current?.qKey.wasPressedThisFrame != true)
                return;
            if (Time.time < readyAt)
            {
                survival.Notify($"El escáner se está recargando ({Mathf.CeilToInt(readyAt - Time.time)} s).");
                return;
            }
            Scan();
        }

        void Scan()
        {
            MachinePart nearest = null;
            float best = float.MaxValue;
            Vector3 from = survival.transform.position;
            foreach (var part in mission.parts)
            {
                if (part == null || part.Collected)
                    continue;
                float d = Vector3.Distance(from, part.transform.position);
                if (d < best)
                {
                    best = d;
                    nearest = part;
                }
            }
            if (nearest == null)
            {
                survival.Notify("Escáner: no quedan piezas. Vuelve a la máquina del tiempo.");
                return;
            }
            readyAt = Time.time + Cooldown;
            survival.Tire(scannerEnergy);
            SurvivalSounds.Play(Cue.Scan, .31f, pitch: Mathf.Lerp(1.2f, .8f, Mathf.Clamp01(best / 250f)));
            Vector3 delta = nearest.transform.position - from;
            if (best < 20f)
            {
                responding = nearest;
                responding.AnswerScanner();
                echoAt = Time.time + .45f;
                echoUntil = Time.time + 8f;
                survival.Notify("La pieza responde. Sigue los pitidos y el destello entre las hojas.");
                return;
            }
            float bearing = Mathf.Repeat(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg, 360f);
            string direction;
            if (Found >= 4)
            {
                // Late game: only the four cardinal directions.
                string[] coarse = { "norte", "este", "sur", "oeste" };
                direction = coarse[Mathf.RoundToInt(bearing / 90f) % 4];
            }
            else
            {
                string[] names = { "norte", "noreste", "este", "sureste", "sur", "suroeste", "oeste", "noroeste" };
                direction = names[Mathf.RoundToInt(bearing / 45f) % 8];
            }
            // Rounded so the scanner points the way without giving the exact spot; coarser with every part found.
            float step = 25f * (1f + Found * .5f);
            int rounded = Mathf.Max(20, Mathf.RoundToInt(Mathf.RoundToInt(best / step) * step));
            string strength = best > 200 ? "débil" : best > 90 ? "moderada" : "fuerte";
            if (Found >= 5 && Random.value < .35f)
                survival.Notify($"Escáner: señal intermitente hacia el {direction}... sin lectura de distancia.");
            else
                survival.Notify($"Escáner: señal {strength} hacia el {direction}, a unos {rounded} m.");
        }
    }
}
