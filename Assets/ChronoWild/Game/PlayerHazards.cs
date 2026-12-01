using ChronoWild.Core;
using ChronoWild.Health;
using ChronoWild.Player;
using ChronoWild.Story;
using ChronoWild.Survival;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// Environmental dangers on the player: fall damage, swimming that costs stamina, drowning when
    /// the air runs out under water, and burns from standing in a fire.
    /// </summary>
    [RequireComponent(typeof(DebugFirstPersonController), typeof(PlayerHealth))]
    public sealed class PlayerHazards : MonoBehaviour
    {
        public const float SeaLevel = .6f;
        [Tooltip("Drops higher than this hurt (m).")]
        public float safeDrop = 6f;
        public float damagePerMetre = 9f;
        [Tooltip("No fall damage for this long after the scene starts, the intro ends or a game loads (s).")]
        public float graceSeconds = 5f;
        public float breathSeconds = 20f;
        public float swimStaminaPerSecond = .3f;
        public float burnDamagePerSecond = 12f;

        public float Oxygen01 => oxygen / breathSeconds;
        /// <summary>Body warmth 0..1: rain, swimming and night chill you; fire and a roof warm you.</summary>
        public float Warmth01 { get; private set; } = .85f;
        public float Wetness01 { get; private set; }
        public bool Sheltered { get; private set; }
        public bool Underwater => movement != null && movement.HeadUnderwater;
        public bool Swimming => movement != null && movement.Swimming;

        DebugFirstPersonController movement;
        PlayerHealth health;
        SurvivalRun survival;
        float oxygen, drownTick, burnTick, burnNoticeAt, graceUntil;
        bool introWasPlaying = true;

        /// <summary>Suspends fall damage briefly (teleports, loading a game).</summary>
        public void Grace() => graceUntil = Time.time + graceSeconds;

        void Awake()
        {
            movement = GetComponent<DebugFirstPersonController>();
            health = GetComponent<PlayerHealth>();
            survival = GetComponent<SurvivalRun>();
            oxygen = breathSeconds;
            movement.waterLevel = SeaLevel;
            movement.Landed += OnLanded;
        }

        void Start()
        {
            Grace();
            // The crashed machine is still burning.
            var wreckFire = GameObject.Find("Wreck Fire");
            if (wreckFire != null && wreckFire.GetComponent<FireHazard>() == null)
            {
                var hazard = wreckFire.AddComponent<FireHazard>();
                hazard.radius = 1.3f;
                hazard.offset = Vector3.down * 1.2f;
            }
        }

        void OnDestroy()
        {
            if (movement != null)
                movement.Landed -= OnLanded;
        }

        bool Active => !health.IsDead && !IntroCinematic.Playing &&
                       (GameStateController.Instance == null || GameStateController.Instance.State != GameState.Paused);

        void OnLanded(float speed, float drop)
        {
            if (!Active || Time.time < graceUntil || drop <= safeDrop)
                return;
            int damage = Mathf.RoundToInt((drop - safeDrop) * damagePerMetre);
            health.TakeDamage(damage, "La caída fue mortal", DamageKind.Fall);
            Say(damage >= 30 ? "¡Te rompiste algo en la caída!" : "Caíste muy fuerte.");
        }

        void Update()
        {
            // The intro ends with the arrival drop: never count it as a fall.
            if (introWasPlaying && !IntroCinematic.Playing)
                Grace();
            introWasPlaying = IntroCinematic.Playing;
            if (!Active)
                return;
            float dt = Time.deltaTime;
            UpdateWater(dt);
            UpdateFire(dt);
            UpdateCold(dt);
            UpdateLightning();
        }

        bool wasSwimming;
        float nextNightCall, nextWaterWarning;
        Vector3 lastShore;
        bool hasShore;

        void UpdateWater(float dt)
        {
            if (!movement.Swimming && movement.GetComponent<CharacterController>().isGrounded)
            {
                lastShore = transform.position;
                hasShore = true;
            }
            if (movement.Swimming && hasShore)
            {
                Vector3 inland = lastShore - transform.position;
                inland.y = 0f;
                if (inland.sqrMagnitude < 36f && inland.sqrMagnitude > .0001f)
                    movement.GetComponent<CharacterController>().Move(inland.normalized * Mathf.Min(inland.magnitude, 7f * dt));
                if (Time.time >= nextWaterWarning)
                {
                    Say("Algo enorme se mueve bajo el agua. Mejor bordear la orilla.");
                    SurvivalSounds.Play(Cue.Bubbles, .55f, transform.position + transform.forward * 3f, .72f);
                    nextWaterWarning = Time.time + 14f;
                }
            }
            if (movement.Swimming && !wasSwimming)
                SurvivalSounds.Play(Cue.Splash, .6f, transform.position);
            wasSwimming = movement.Swimming;
            if (movement.Swimming && survival != null)
            {
                bool moving = movement.LastMoveInput.sqrMagnitude > .01f;
                survival.Exert(swimStaminaPerSecond * (moving ? 1f : .55f) * dt);
                // Out of strength: the body starts to sink until some stamina comes back.
                if (survival.Stamina <= .02f)
                    movement.Sinking = true;
                else if (survival.Stamina > .25f)
                    movement.Sinking = false;
            }
            else
                movement.Sinking = false;

            if (movement.HeadUnderwater)
            {
                oxygen = Mathf.Max(0, oxygen - dt);
                if (oxygen <= 0 && (drownTick -= dt) <= 0)
                {
                    drownTick = 1f;
                    health.TakeDamage(9, "Te ahogaste", DamageKind.Drown);
                    Say("¡Te ahogas! Sube a la superficie (Espacio).");
                }
            }
            else
            {
                oxygen = Mathf.Min(breathSeconds, oxygen + dt * 5f);
                drownTick = 0;
            }
        }

        void UpdateFire(float dt)
        {
            bool burning = false;
            foreach (var fire in FireHazard.Active)
            {
                Vector3 d = transform.position - fire.Centre;
                if (Mathf.Abs(d.y) > fire.height)
                    continue;
                d.y = 0;
                if (d.magnitude < fire.radius)
                {
                    burning = true;
                    break;
                }
            }
            if (!burning)
            {
                burnTick = 0;
                return;
            }
            if ((burnTick -= dt) <= 0)
            {
                burnTick = .5f;
                health.TakeDamage(Mathf.CeilToInt(burnDamagePerSecond * .5f), "Moriste quemado", DamageKind.Burn);
            }
            if (Time.time >= burnNoticeAt)
            {
                burnNoticeAt = Time.time + 2.5f;
                Say("¡Te estás quemando! Sal del fuego.");
            }
        }

        // ------------------------------------------------------------------ cold
        float shelterCheck, coldTick, coldNoticeAt;
        bool coldWarned;

        void UpdateCold(float dt)
        {
            var weather = World.WeatherSystem.Instance;
            var clock = World.DayNightCycle.Instance;
            if (Time.time >= shelterCheck)
            {
                shelterCheck = Time.time + .5f;
                Sheltered = Physics.Raycast(transform.position + Vector3.up * 1.7f, Vector3.up, out var roof, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                            !(roof.collider is TerrainCollider);
            }
            float rain = weather != null ? weather.Rain : 0f;
            bool night = clock != null && (clock.hour >= 20f || clock.hour < 5.5f);
            if (night && !Sheltered && Time.time >= nextNightCall)
            {
                nextNightCall = Time.time + Random.Range(28f, 64f);
                Vector2 bearing = Random.insideUnitCircle.normalized * Random.Range(12f, 28f);
                SurvivalSounds.Play(Cue.Call, .48f, transform.position + new Vector3(bearing.x, 1f, bearing.y), Random.Range(.62f, .84f));
            }
            float fire = 0f;
            foreach (var f in FireHazard.Active)
            {
                float d = Vector3.Distance(transform.position, f.Centre);
                if (d < 5f) fire = Mathf.Max(fire, 1f - d / 5f);
            }
            // Getting wet is quick; drying takes a while (much faster by a fire).
            float soak = movement.Swimming ? 1f : !Sheltered && rain > .25f ? rain * .35f : 0f;
            Wetness01 = soak > 0 ? Mathf.MoveTowards(Wetness01, 1f, soak * dt) : Mathf.MoveTowards(Wetness01, 0f, (1f / 240f + fire / 25f) * dt);

            float target = (night ? .5f : .85f) - Wetness01 * .45f - (!Sheltered ? rain * .1f : 0f) + fire * .7f + (Sheltered ? .15f : 0f);
            target = Mathf.Clamp01(target);
            Warmth01 = Mathf.MoveTowards(Warmth01, target, dt / (target > Warmth01 ? 40f : 110f));

            if (Warmth01 < .35f)
            {
                survival?.Tire(dt * .0025f);
                if (!coldWarned || Time.time >= coldNoticeAt)
                {
                    coldWarned = true;
                    coldNoticeAt = Time.time + 60f;
                    Say(Warmth01 < .15f ? "¡Hipotermia! Busca fuego o un refugio ya." : "Tienes frío: sécate junto al fuego o bajo techo.");
                }
            }
            else if (Warmth01 > .45f)
                coldWarned = false;
            if (Warmth01 < .15f && (coldTick -= dt) <= 0)
            {
                coldTick = 6f;
                health.TakeDamage(3, "Moriste de hipotermia", DamageKind.Cold);
            }
        }

        // ------------------------------------------------------------------ lightning
        float nextStrike;
        bool stormWarned;

        void UpdateLightning()
        {
            var weather = World.WeatherSystem.Instance;
            bool storm = weather != null && weather.Rain > .6f &&
                         (weather.Kind == World.WeatherKind.Rain || weather.Kind == World.WeatherKind.RainWithMist);
            if (!storm)
            {
                stormWarned = false;
                nextStrike = Time.time + Random.Range(10f, 30f);
                return;
            }
            if (!stormWarned)
            {
                stormWarned = true;
                Say("Tormenta eléctrica: los rayos caen en zonas abiertas. Refúgiate bajo techo.");
            }
            if (Time.time < nextStrike)
                return;
            nextStrike = Time.time + Random.Range(20f, 60f);
            // Mostly far away; now and then dangerously close to someone standing in the open.
            bool close = !Sheltered && Random.value < .12f;
            float a = Random.Range(0f, Mathf.PI * 2f);
            float r = close ? Random.Range(1.5f, 6f) : Random.Range(18f, 110f);
            var strike = transform.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
                strike.y = terrain.SampleHeight(strike) + terrain.transform.position.y;
            StartCoroutine(Bolt(strike, r));
        }

        System.Collections.IEnumerator Bolt(Vector3 ground, float distance)
        {
            var go = new GameObject("Rayo");
            var line = go.AddComponent<LineRenderer>();
            line.positionCount = 12;
            line.widthMultiplier = .18f;
            line.widthCurve = new AnimationCurve(new Keyframe(0, .4f), new Keyframe(.7f, 1f), new Keyframe(1, .6f));
            line.material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(.9f, .95f, 1f) };
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            for (int i = 0; i < 12; i++)
            {
                float k = i / 11f;
                var jitter = i == 0 || i == 11 ? Vector3.zero : new Vector3(Random.Range(-3f, 3f), 0, Random.Range(-3f, 3f)) * (1f - k * .6f);
                line.SetPosition(i, ground + Vector3.up * (120f * (1f - k)) + jitter);
            }
            var flash = go.AddComponent<Light>();
            go.transform.position = ground + Vector3.up * 25f;
            flash.type = LightType.Point;
            flash.range = 160f;
            flash.intensity = 60f;
            flash.color = new Color(.85f, .9f, 1f);
            flash.shadows = LightShadows.None;
            if (distance < 4f)
                health.TakeDamage(45, "Te alcanzó un rayo", DamageKind.Lightning);
            else if (distance < 12f)
                CameraShake.Main?.Kick(ground - transform.position, .8f, .6f);
            yield return new WaitForSeconds(.12f);
            line.enabled = false;
            yield return new WaitForSeconds(.06f);
            line.enabled = true;
            yield return new WaitForSeconds(.08f);
            Destroy(line.material);
            Destroy(go);
            // Thunder arrives at the speed of sound.
            yield return new WaitForSeconds(distance / 340f);
            SurvivalSounds.Play(Cue.Thunder, Mathf.Lerp(1f, .35f, distance / 110f), pitch: Random.Range(.85f, 1.05f));
        }

        void Say(string text)
        {
            if (survival != null)
                survival.Notify(text);
        }
    }
}
