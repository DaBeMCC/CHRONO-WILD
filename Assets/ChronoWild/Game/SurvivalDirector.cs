using System.Collections;
using System.Collections.Generic;
using ChronoWild.Core;
using ChronoWild.Health;
using ChronoWild.Prototype;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.World;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// Dynamic pacing for replayability. Tracks how intense the last moments were for the player
    /// (damage, predators on them, low health) and runs a build-up → event → peak → relief cycle,
    /// picking a different event each time from the context: ambush from behind, a stalker, a
    /// stampede, a storm, a raid on the camp, or a supply crate as relief. Difficulty adapts to how
    /// well the player is doing, and every event is telegraphed a few seconds before it happens.
    /// </summary>
    public sealed class SurvivalDirector : MonoBehaviour
    {
        public static SurvivalDirector Instance { get; private set; }

        public enum Phase { BuildUp, Active, Peak, Relax }

        [Header("Pacing")]
        [Tooltip("Calm time before the next event (s), scaled by night and by how the player is doing.")]
        public Vector2 buildUp = new Vector2(55f, 140f);
        public Vector2 relax = new Vector2(45f, 100f);
        public float peakThreshold = .7f;
        public float calmThreshold = .22f;
        public float decayPerSecond = .035f;
        [Tooltip("Seconds between the warning and the event.")]
        public float telegraphSeconds = 6f;
        [Header("World variation")]
        [Range(0, 1)] public float pickupShuffle = .4f;
        public float pickupShuffleRadius = 12f;

        public float Intensity { get; private set; }
        public Phase Current { get; private set; } = Phase.BuildUp;
        public string LastEvent { get; private set; } = "";
        public float NextEventIn => Mathf.Max(0, timer);

        SurvivalRun survival;
        PlayerHealth health;
        Transform player;
        Camera view;
        PredatorDirector predators;
        DryosaurHerd herd;
        // Work in the forest gives nearby hunters more opportunities to find camp.
        internal void HearWork(float seconds)
        {
            if (Current == Phase.BuildUp && Playing) timer = Mathf.Max(0f, timer - seconds);
        }

        Vector3 wreckPosition;
        internal float Inland { get; private set; }
        float timer, peakReached, activeSince;
        bool engaged;
        int lastHealth;
        bool busy;
        string lastKind = "";
        readonly List<GameObject> temporary = new List<GameObject>();

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Start()
        {
            survival = FindAnyObjectByType<SurvivalRun>();
            if (survival == null)
            {
                enabled = false;
                return;
            }
            health = survival.GetComponent<PlayerHealth>();
            player = survival.transform;
            predators = PredatorDirector.Instance != null ? PredatorDirector.Instance : FindAnyObjectByType<PredatorDirector>();
            herd = FindAnyObjectByType<DryosaurHerd>();
            if (predators != null)
                predators.nightHunts = false;   // the director owns the pacing now
            var mission = MissionDirector.Instance;
            wreckPosition = mission && mission.parts.Length > 0 && mission.parts[0] ? mission.parts[0].transform.position : player.position;
            lastHealth = health.Current;
            timer = Random.Range(buildUp.x, buildUp.y) * .6f;
            ShuffleResources();
        }

        // ------------------------------------------------------------------ world variation
        void ShuffleResources()
        {
            var root = GameObject.Find("Supervivencia · recursos");
            var terrain = Terrain.activeTerrain;
            if (root == null || terrain == null)
                return;
            var rng = new System.Random(PartHunt.Seed ^ 0x5eed);
            foreach (var pickup in root.GetComponentsInChildren<ResourcePickup>(true))
            {
                if (rng.NextDouble() > pickupShuffle)
                    continue;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = (float)rng.NextDouble() * pickupShuffleRadius;
                    var spot = pickup.transform.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    spot.y = terrain.SampleHeight(spot) + terrain.transform.position.y;
                    if (spot.y < 1.2f || Physics.CheckSphere(spot + Vector3.up * .5f, .3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        continue;
                    pickup.transform.position = spot;
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ intensity
        bool Playing => GameStateController.Instance != null && GameStateController.Instance.State == GameState.Playing &&
                        !IntroCinematic.Playing && !health.IsDead && (EndGameDirector.Instance == null || !EndGameDirector.Instance.Ended);

        int ThreatsNear(float radius)
        {
            int count = 0;
            foreach (var dino in FindObjectsByType<DinoAI>())
                if (!dino.IsDead && (dino.state == DinoAI.DinoState.Bite || dino.state == DinoAI.DinoState.Chase || dino.state == DinoAI.DinoState.HitRecovery || dino.state == DinoAI.DinoState.Alert) &&
                    (dino.transform.position - player.position).sqrMagnitude < radius * radius)
                    count++;
            return count;
        }

        /// <summary>0 = struggling badly, 1 = comfortable (full health, fed, armed).</summary>
        float Performance
        {
            get
            {
                float score = health.Current / (float)PlayerHealth.Maximum * .45f + Mathf.Min(survival.Hunger, survival.Hydration) * .3f +
                              survival.Energy * .1f + (survival.Owns(SurvivalRun.Tool.Spear) || survival.Owns(SurvivalRun.Tool.Club) ? .15f : 0f);
                return Mathf.Clamp01(score);
            }
        }

        void Update()
        {
            if (!Playing)
                return;
            float dt = Time.deltaTime;
            view = view != null ? view : Camera.main;

            Vector3 fromWreck = player.position - wreckPosition;
            Inland = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(65f, 230f, new Vector2(fromWreck.x, fromWreck.z).magnitude));
            if (DayNightCycle.Instance) DayNightCycle.Instance.InteriorBlend = Inland;
            int hp = health.Current;
            if (hp < lastHealth)
                Intensity += (lastHealth - hp) / 100f * 1.6f;
            lastHealth = hp;
            int threats = ThreatsNear(30f);
            Intensity += threats * .06f * dt;
            if (hp < 35 && threats > 0)
                Intensity = Mathf.Max(Intensity, .45f);
            if (threats == 0)
                Intensity -= decayPerSecond * dt;
            Intensity = Mathf.Clamp01(Intensity);

            switch (Current)
            {
                case Phase.BuildUp:
                    timer -= dt * (1f + Inland * .75f);
                    if (timer <= 0 && Intensity < .35f && !busy)
                        StartCoroutine(RunEvent());
                    break;
                case Phase.Active:
                    if (Intensity > calmThreshold + .1f)
                        engaged = true;
                    if (Intensity >= peakThreshold)
                    {
                        Current = Phase.Peak;
                        peakReached = Intensity;
                    }
                    // Give the predators time to arrive: relax only after the fight, or if nothing came.
                    else if (!busy && threats == 0 && Intensity <= calmThreshold && (engaged || Time.time - activeSince > 30f))
                        EnterRelax();
                    break;
                case Phase.Peak:
                    peakReached = Mathf.Max(peakReached, Intensity);
                    if (Intensity <= calmThreshold && ThreatsNear(45f) == 0)
                        EnterRelax();
                    break;
                case Phase.Relax:
                    timer -= dt;
                    if (timer <= 0)
                    {
                        Current = Phase.BuildUp;
                        timer = NextBuildUp();
                    }
                    break;
            }
        }

        void EnterRelax()
        {
            Current = Phase.Relax;
            timer = Random.Range(relax.x, relax.y);
            // A hard fight earns some relief.
            if (peakReached >= .85f && Random.value < .6f)
                StartCoroutine(Cache("Tras el combate, ves una bengala roja", relief: true));
            peakReached = 0;
            CleanUp();
        }

        float NextBuildUp()
        {
            var clock = DayNightCycle.Instance;
            bool night = clock != null && (clock.hour >= 20f || clock.hour < 5f);
            float t = Random.Range(buildUp.x, buildUp.y);
            int parts = MissionDirector.Instance != null ? MissionDirector.Instance.Recovered : 0;
            t *= Mathf.Lerp(1f, .63f, parts / 5f);
            if (night) t *= .6f;
            if (Performance < .4f) t *= 1.4f;
            return t;
        }

        // ------------------------------------------------------------------ events
        /// <summary>Runs a specific event now (testing and debugging).</summary>
        public void ForceEvent(string kind)
        {
            if (!busy)
                StartCoroutine(RunEvent(kind));
        }

        IEnumerator RunEvent(string forced = null)
        {
            busy = true;
            var clock = DayNightCycle.Instance;
            int day = clock != null ? clock.day : 1;
            bool night = clock != null && (clock.hour >= 20f || clock.hour < 5f);
            bool raining = WeatherSystem.Instance != null && WeatherSystem.Instance.Rain > .3f;
            bool nearCamp = survival.NearestStructure(player.position, out _) < 30f;
            float performance = Performance;

            var options = new List<(string kind, float weight)>
            {
                ("ambush", night ? 5f : 3f),
                ("stalker", FindObjectsByType<RaptorStalker>().Length == 0 ? (night ? 5f : 2f) + Inland * 3f : 0f),
                ("stampede", !night && herd != null && herd.model != null ? 1.5f : 0f),
                ("storm", raining || WeatherSystem.Instance == null ? 0f : 1f),
                ("raid", night && nearCamp ? 4f : 0f),
                ("cache", performance < .4f ? 3f : .6f),
            };
            // Never the same event twice in a row.
            for (int i = 0; i < options.Count; i++)
                if (options[i].kind == lastKind)
                    options[i] = (options[i].kind, options[i].weight * .15f);
            string kind = forced ?? Pick(options);
            lastKind = kind;
            LastEvent = kind;
            int pack = Mathf.Clamp(1 + day / 3 + (MissionDirector.Instance != null ? MissionDirector.Instance.Recovered / 2 : 0) + (performance > .8f ? 1 : 0) - (performance < .35f ? 1 : 0), 1, 6);

            Current = Phase.Active;
            activeSince = Time.time;
            engaged = false;
            switch (kind)
            {
                case "ambush":
                    Say(night ? "Ramas que se parten en la oscuridad, detrás de ti..." : "Los pájaros se callan de golpe. Algo se acerca por detrás.");
                    // A distant call from where they will come: the warning can be heard, not only read.
                    if (HiddenSpot(28f, 40f, out var callFrom))
                        SurvivalSounds.Play(Cue.Call, .55f, callFrom, Random.Range(.85f, .95f));
                    yield return new WaitForSeconds(telegraphSeconds);
                    Ambush(pack, 26f, 40f);
                    break;
                case "stalker":
                    Say(night ? "Dos reflejos entre las hojas. Si se acercan, apunta la antorcha hacia ellos." : "Tienes la sensación de que algo te observa.");
                    yield return new WaitForSeconds(telegraphSeconds * .5f);
                    Stalker();
                    break;
                case "stampede":
                    Say("El suelo tiembla: ¡una manada viene en estampida!");
                    yield return new WaitForSeconds(telegraphSeconds * .5f);
                    Stampede(Random.Range(6, 10));
                    Current = Phase.BuildUp;
                    timer = NextBuildUp() * .7f;
                    break;
                case "storm":
                    WeatherSystem.Instance.Force(WeatherKind.RainWithMist, Random.Range(1.5f, 3.5f), Random.Range(.7f, 1f));
                    Say("Se desata una tormenta: menos visibilidad, pero los recolectores se llenan.");
                    if (Random.value < .5f)
                    {
                        yield return new WaitForSeconds(telegraphSeconds * 2f);
                        Ambush(Mathf.Max(1, pack - 1), 22f, 32f);
                    }
                    else
                    {
                        Current = Phase.BuildUp;
                        timer = NextBuildUp();
                    }
                    break;
                case "raid":
                    Say("Los raptores han olido tu campamento. ¡Defiéndelo!");
                    yield return new WaitForSeconds(telegraphSeconds);
                    survival.NearestStructure(player.position, out var camp);
                    predators?.SendWave(camp, pack + 1, new Vector2(38f, 50f));
                    break;
                default:
                    yield return Cache("Ves una bengala roja a lo lejos", relief: performance < .4f);
                    Current = Phase.BuildUp;
                    timer = NextBuildUp();
                    break;
            }
            busy = false;
        }

        static string Pick(List<(string kind, float weight)> options)
        {
            float total = 0;
            foreach (var o in options) total += o.weight;
            float roll = Random.value * total;
            foreach (var o in options)
            {
                roll -= o.weight;
                if (roll <= 0 && o.weight > 0) return o.kind;
            }
            return "ambush";
        }

        void Ambush(int count, float min, float max)
        {
            if (predators == null)
                return;
            int sent = 0;
            for (int attempt = 0; attempt < count * 3 && sent < count; attempt++)
                if (HiddenSpot(min, max, out var spot))
                    sent += predators.SendWave(spot, 1, new Vector2(.5f, 2f));
        }

        void Stalker()
        {
            if (predators == null)
                return;
            // Start far and come closer if the jungle leaves no room out of sight.
            foreach (var range in new[] { new Vector2(40f, 55f), new Vector2(30f, 45f), new Vector2(24f, 34f) })
                if (HiddenSpot(range.x, range.y, out var spot) && predators.SendWave(spot, 1, new Vector2(.5f, 2f)) > 0)
                {
                    predators.LastSpawned.gameObject.AddComponent<RaptorStalker>().Begin(player, view);
                    return;
                }
        }

        void Stampede(int count)
        {
            Vector3 side = Vector3.Cross(Vector3.up, player.forward).normalized * (Random.value < .5f ? 1 : -1);
            Vector3 start = player.position + side * 38f + player.forward * Random.Range(5f, 20f);
            Vector3 heading = -side;
            var terrain = Terrain.activeTerrain;
            for (int i = 0; i < count; i++)
            {
                var p = start + new Vector3(Random.Range(-6f, 6f), 0, Random.Range(-6f, 6f));
                if (terrain != null) p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
                if (p.y < 1.2f) continue;
                var go = Instantiate(herd.model, p, Quaternion.LookRotation(heading));
                go.name = "Dryosaurio en estampida";
                var dino = go.AddComponent<Dryosaur>();
                dino.player = player;
                dino.Stampede(heading, Random.Range(6.5f, 8f));
                temporary.Add(go);
            }
        }

        IEnumerator Cache(string message, bool relief)
        {
            var terrain = Terrain.activeTerrain;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                float a = Random.Range(0, Mathf.PI * 2f);
                var spot = player.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * Random.Range(35f, 70f);
                if (terrain != null && terrain.SampleHeight(spot) + terrain.transform.position.y < 1.5f)
                    continue;
                var crate = survival.SpawnCache(spot, "Alijo de suministros");
                // Fill it with what the player is short of.
                crate.food = survival.Hunger < .5f || relief ? Random.Range(1, 3) : 0;
                crate.water = survival.Hydration < .5f || relief ? Random.Range(1, 3) : 0;
                crate.wood = Random.Range(2, 6);
                crate.stone = Random.Range(1, 4);
                crate.fiber = Random.Range(1, 4);
                crate.cookedMeat = relief && Random.value < .5f ? 1 : 0;
                Vector3 d = spot - player.position;
                string[] names = { "norte", "noreste", "este", "sureste", "sur", "suroeste", "oeste", "noroeste" };
                string dir = names[Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f) / 45f) % 8];
                Say($"{message} hacia el {dir}: puede haber suministros.");
                break;
            }
            yield break;
        }

        /// <summary>A spot on dry land, out of the camera's view, between min and max metres from the player.</summary>
        bool HiddenSpot(float min, float max, out Vector3 spot)
        {
            var terrain = Terrain.activeTerrain;
            Vector3 forward = view != null ? Vector3.ProjectOnPlane(view.transform.forward, Vector3.up).normalized : player.forward;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                // Behind or to the sides: at least 110° away from where the player is looking.
                float angle = Random.Range(110f, 250f);
                var dir = Quaternion.Euler(0, angle, 0) * forward;
                spot = player.position + dir * Random.Range(min, max);
                if (terrain != null)
                    spot.y = terrain.SampleHeight(spot) + terrain.transform.position.y + .1f;
                if (spot.y < PlayerHazards.SeaLevel + 1f)
                    continue;
                if (Physics.CheckSphere(spot + Vector3.up * 1.2f, .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                return true;
            }
            spot = default;
            return false;
        }

        void CleanUp()
        {
            for (int i = temporary.Count - 1; i >= 0; i--)
            {
                var go = temporary[i];
                if (go == null) { temporary.RemoveAt(i); continue; }
                if ((go.transform.position - player.position).sqrMagnitude > 60f * 60f)
                {
                    Destroy(go);
                    temporary.RemoveAt(i);
                }
            }
        }

        void Say(string text) => survival.Notify(text);
    }
}
