using System.Collections.Generic;
using ChronoWild.Prototype;
using ChronoWild.Story;
using ChronoWild.World;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// Predator pressure: a raptor guards every hidden part (an alpha guards the chrono core),
    /// hunting packs come out at night and grow with each day, and waves can be sent at the player
    /// (the final siege at the time machine).
    /// </summary>
    public sealed class PredatorDirector : MonoBehaviour
    {
        public static PredatorDirector Instance { get; private set; }

        public GameObject raptorPrefab;
        public float guardDistance = 35f;
        [Tooltip("Night hunters spawn this far from the player (min, max).")]
        public Vector2 huntDistance = new Vector2(65f, 90f);
        public int maxPack = 5;
        public float waterLevel = .6f;
        [Tooltip("Fixed hunting pack every night. The survival director turns this off and paces attacks itself.")]
        public bool nightHunts = true;
        public DinoAI LastSpawned { get; private set; }

        public int Kills { get; private set; }
        readonly List<DinoAI> hunters = new List<DinoAI>();
        Transform player;
        int lastHuntNight = -1;

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Start()
        {
            var controller = FindAnyObjectByType<Player.DebugFirstPersonController>();
            player = controller != null ? controller.transform : null;
            Survival.Carcass.MeatDropped += CountKill;
            if (MissionDirector.Instance != null)
                MissionDirector.Instance.PartRecovered += OnPartRecovered;
            Invoke(nameof(PlaceGuardians), .5f);
        }

        void OnDestroy() => Survival.Carcass.MeatDropped -= CountKill;

        void CountKill(Vector3 at, int portions) => Kills++;

        /// <summary>Every part recovered puts another guardian on each part still out there.</summary>
        void OnPartRecovered(MachinePart part)
        {
            var mission = MissionDirector.Instance;
            if (mission == null || raptorPrefab == null)
                return;
            bool any = false;
            foreach (var other in mission.parts)
            {
                if (other == null || other.Collected || other == part)
                    continue;
                if (TryGround(other.transform.position, 8f, 16f, out var spot))
                {
                    var raptor = Spawn(spot, "Raptor guardián");
                    raptor.territoryRadius = 24f;
                    any = true;
                }
            }
            if (any && mission.Recovered < mission.parts.Length)
                Say("Los raptores han olido el metal: ahora rondan las piezas que quedan.");
        }

        void PlaceGuardians()
        {
            var mission = MissionDirector.Instance;
            if (mission == null || raptorPrefab == null || player == null)
                return;
            var existing = FindObjectsByType<DinoAI>();
            for (int i = 1; i < mission.parts.Length; i++)
            {
                var part = mission.parts[i];
                if (part == null || part.Collected)
                    continue;
                bool alpha = i == mission.parts.Length - 1;
                bool guarded = false;
                foreach (var d in existing)
                    if (d != null && (d.transform.position - part.transform.position).sqrMagnitude < guardDistance * guardDistance)
                        guarded = true;
                if (guarded && !alpha)
                    continue;
                if (TryGround(part.transform.position, 7f, 12f, out var spot))
                {
                    var raptor = Spawn(spot, alpha ? "Raptor alfa" : "Raptor guardián");
                    raptor.territoryRadius = alpha ? 30f : 24f;
                    if (alpha)
                        MakeAlpha(raptor);
                }
            }
        }

        static void MakeAlpha(DinoAI raptor)
        {
            raptor.transform.localScale *= 1.45f;
            var hide = new MaterialPropertyBlock();
            hide.SetColor("_BaseColor", new Color(.83f, .57f, .36f));
            foreach (var renderer in raptor.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                    if (materials[slot] && materials[slot].name.StartsWith("RaptorBody"))
                        renderer.SetPropertyBlock(hide, slot);
            }
            raptor.health = 40;
            raptor.attackDamage = 25;
            raptor.chaseSpeed = 7f;
            raptor.closeRange = 16f;
            raptor.meatPortions = 6;
        }

        void Update()
        {
            var clock = DayNightCycle.Instance;
            if (clock == null || player == null || raptorPrefab == null || IntroCinematic.Playing)
                return;
            bool night = nightHunts && (clock.hour >= 20f || clock.hour < 5f);
            // Each night counts once; the night after day N belongs to day N.
            int nightIndex = clock.hour < 5f ? clock.day - 1 : clock.day;
            if (night && nightIndex != lastHuntNight)
            {
                lastHuntNight = nightIndex;
                int size = Mathf.Min(maxPack, 1 + Mathf.Max(0, clock.day - 1) / 3);
                SendWave(player.position, size, huntDistance);
                Say(size == 1 ? "Algo te acecha en la oscuridad..." : $"Se oyen {size} raptores de caza. Enciende una antorcha o refúgiate.");
            }

            // Hunters that lost the player far away go back to the jungle (stalkers keep their distance on purpose).
            for (int i = hunters.Count - 1; i >= 0; i--)
            {
                var h = hunters[i];
                if (h == null) { hunters.RemoveAt(i); continue; }
                if (!h.IsDead && h.GetComponent<RaptorStalker>() == null && (h.transform.position - player.position).sqrMagnitude > 90f * 90f)
                {
                    Destroy(h.gameObject);
                    hunters.RemoveAt(i);
                }
            }
        }

        /// <summary>Spawns <paramref name="count"/> hunters around a point that go straight for the player.</summary>
        public int SendWave(Vector3 around, int count, Vector2 distance)
        {
            int spawned = 0;
            for (int i = 0; i < count; i++)
                if (TryGround(around, distance.x, distance.y, out var spot))
                {
                    var raptor = Spawn(spot, "Raptor cazador");
                    raptor.territoryRadius = 0f;
                    raptor.mediumRange = 60f;
                    raptor.closeRange = 35f;
                    raptor.escapeSeconds = 25f;
                    raptor.state = DinoAI.DinoState.Chase;
                    hunters.Add(raptor);
                    spawned++;
                }
            return spawned;
        }

        public int LivingHunters
        {
            get
            {
                int n = 0;
                foreach (var h in hunters)
                    if (h != null && !h.IsDead) n++;
                return n;
            }
        }

        DinoAI Spawn(Vector3 position, string label)
        {
            var go = Instantiate(raptorPrefab, position, Quaternion.Euler(0, Random.Range(0, 360f), 0), transform);
            go.name = label;
            var ai = go.GetComponent<DinoAI>();
            ai.target = player;
            ai.waterLevel = waterLevel;
            LastSpawned = ai;
            return ai;
        }

        bool TryGround(Vector3 around, float min, float max, out Vector3 spot)
        {
            var terrain = Terrain.activeTerrain;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                float a = Random.Range(0, Mathf.PI * 2f);
                spot = around + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * Random.Range(min, max);
                if (terrain == null)
                    return true;
                spot.y = terrain.SampleHeight(spot) + terrain.transform.position.y + .1f;
                if (spot.y > waterLevel + 1f && !Physics.CheckSphere(spot + Vector3.up * 1.2f, .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    return true;
            }
            spot = around;
            return false;
        }

        static void Say(string text)
        {
            var run = FindAnyObjectByType<Survival.SurvivalRun>();
            if (run != null)
                run.Notify(text);
        }
    }
}
