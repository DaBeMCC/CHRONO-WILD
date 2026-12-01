using System;
using System.Collections;
using System.Collections.Generic;
using ChronoWild.Core;
using ChronoWild.Health;
using ChronoWild.Player;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.UI;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoWild.Game
{
    /// <summary>
    /// Big world events built on the game's own systems (ocean material and surface, weather,
    /// sun, sounds, camera shake):
    ///  - <see cref="Scenario.MeteorImpact"/>: the storm closes in, the meteor falls into the sea,
    ///    flash and shock wave, the sea draws back from the beach and a tsunami comes in.
    ///  - <see cref="Scenario.Storm"/>: heavy rain, lightning and big surf for a while.
    ///  - <see cref="Scenario.Tsunami"/>: the sea draws back and the wave arrives.
    /// Everything it changes is restored afterwards; the ocean material is a runtime copy, so no
    /// asset is modified. Start with <c>WorldScenarios.Play(...)</c> (Editor menu CHRONO WILD → Escenarios).
    /// </summary>
    public sealed class WorldScenarios : MonoBehaviour
    {
        public enum Scenario { MeteorImpact, Storm, Tsunami }

        public static WorldScenarios Instance { get; private set; }
        public static bool Running => Instance != null && Instance.running;

        /// <summary>Plays a scenario. <paramref name="lethal"/> false: the wave only knocks the player about.</summary>
        public static void Play(Scenario scenario, Action done = null, bool lethal = true)
        {
            if (Instance == null)
                Instance = new GameObject("Escenarios del mundo").AddComponent<WorldScenarios>();
            if (Instance.running)
                return;
            Instance.StartCoroutine(Instance.Run(scenario, done, lethal));
        }

        // ------------------------------------------------------------------ setup
        static readonly Vector2 IslandCentre = new Vector2(300f, 300f);
        const float SeaLevel = .6f;
        /// <summary>How far the sea drops before the wave (m). The beach shelves to -18 m about 120 m out.</summary>
        const float Recede = 14f;

        bool running;
        SurvivalRun run;
        DebugFirstPersonController player;
        PlayerHealth health;
        readonly List<Renderer> oceans = new List<Renderer>();
        readonly List<float> oceanBaseY = new List<float>();
        Material oceanAsset, oceanCopy;
        GameObject breakers;
        float baseWaterLevel, seaOffset;
        readonly Dictionary<string, float> baseWave = new Dictionary<string, float>();
        Canvas overlay;
        Image flash;
        Text caption;
        Material glow, spray, waveMaterial;

        static readonly string[] WaveProps = { "_WaveHeight", "_SurfHeight", "_Whitecaps", "_WaveSpeed", "_FFTStrength", "_BreakFoam", "_FarSwell" };

        void Prepare()
        {
            run = FindAnyObjectByType<SurvivalRun>();
            player = run != null ? run.GetComponent<DebugFirstPersonController>() : FindAnyObjectByType<DebugFirstPersonController>();
            health = player != null ? player.GetComponent<PlayerHealth>() : null;
            baseWaterLevel = player != null ? player.waterLevel : SeaLevel;

            oceans.Clear();
            oceanBaseY.Clear();
            var coast = GameObject.Find("16 Coastal Ocean");
            if (coast != null)
            {
                foreach (var r in coast.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!r.name.StartsWith("Ocean")) continue;
                    oceans.Add(r);
                    oceanBaseY.Add(r.transform.position.y);
                }
                var surf = coast.transform.Find("Surf Breakers");
                breakers = surf != null ? surf.gameObject : null;
                var sprayPs = coast.GetComponentInChildren<ParticleSystemRenderer>(true);
                spray = sprayPs != null ? sprayPs.sharedMaterial : null;
            }
            if (oceans.Count > 0)
            {
                oceanAsset = oceans[0].sharedMaterial;
                oceanCopy = new Material(oceanAsset) { name = oceanAsset.name + " (escenario)" };
                foreach (var r in oceans) r.sharedMaterial = oceanCopy;
                baseWave.Clear();
                foreach (var p in WaveProps)
                    if (oceanCopy.HasProperty(p)) baseWave[p] = oceanCopy.GetFloat(p);
            }

            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            glow = new Material(unlit) { name = "Meteorito (brillo)" };
            glow.SetColor("_BaseColor", new Color(1f, .62f, .25f));
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            waveMaterial = new Material(lit) { name = "Tsunami" };
            waveMaterial.SetColor("_BaseColor", new Color(.07f, .24f, .27f));
            waveMaterial.SetFloat("_Smoothness", .88f);
            waveMaterial.SetFloat("_Cull", 0f); // render both faces: seen from the beach and from above

            overlay = UiKit.Overlay("Escenario", 80);
            var root = (RectTransform)overlay.transform;
            flash = UiKit.Image(root, "Destello", new Color(1, 1, 1, 0), Vector2.zero, Vector2.zero);
            UiKit.Stretch(flash.rectTransform);
            flash.raycastTarget = false;
            caption = UiKit.Label(root, "", true, 30, UiKit.Text, new Vector2(0, -260), new Vector2(1100, 90), TextAnchor.MiddleCenter, shadow: true);
            var r2 = caption.rectTransform;
            r2.anchorMin = r2.anchorMax = new Vector2(.5f, .5f);
        }

        void Restore()
        {
            SetSea(0f);
            SetWaves(0f);
            foreach (var r in oceans)
                if (r != null) r.sharedMaterial = oceanAsset;
            if (oceanCopy != null) Destroy(oceanCopy);
            if (breakers != null) breakers.SetActive(true);
            if (overlay != null) Destroy(overlay.gameObject);
            if (glow != null) Destroy(glow);
            if (waveMaterial != null) Destroy(waveMaterial);
        }

        IEnumerator Run(Scenario scenario, Action done, bool lethal)
        {
            running = true;
            Prepare();
            try
            {
                switch (scenario)
                {
                    case Scenario.MeteorImpact: yield return MeteorImpact(lethal); break;
                    case Scenario.Storm: yield return Storm(45f); break;
                    case Scenario.Tsunami: yield return TsunamiOnly(lethal); break;
                }
            }
            finally
            {
                Restore();
                running = false;
            }
            done?.Invoke();
        }

        // ------------------------------------------------------------------ scenarios
        IEnumerator MeteorImpact(bool lethal)
        {
            var meteorBody = FindAnyObjectByType<ApproachingMeteor>();
            Vector3 impact = SeaPoint(meteorBody != null ? meteorBody.azimuth : 190f, 520f);
            Vector3 start = meteorBody != null ? meteorBody.transform.position : impact + new Vector3(0, 700, -300);

            Say("El cielo se oscurece… el meteorito está cayendo", 5f);
            ForceWeather(WeatherKind.ThickOvercast, 3f);
            yield return Over(4f, k => SetWaves(k * .4f));

            // The fall: a fireball with a long trail and its own light, accelerating into the sea.
            if (meteorBody != null) meteorBody.gameObject.SetActive(false);
            var ball = Fireball(start);
            SurvivalSounds.Play(Cue.Roar, 1f, pitch: .45f);
            const float fall = 7f;
            for (float t = 0; t < fall; t += Time.deltaTime)
            {
                float k = t / fall;
                ball.position = Vector3.Lerp(start, impact, k * k * k);
                CameraShake.Main?.Kick(UnityEngine.Random.onUnitSphere, .05f + .25f * k * k, .2f);
                flash.color = new Color(1f, .7f, .4f, .12f * k * k);
                yield return null;
            }
            Destroy(ball.gameObject, .05f);

            // Impact: white flash now, the boom when the sound arrives (343 m/s).
            Say("¡IMPACTO!", 3f);
            StartCoroutine(ImpactSky());
            StartCoroutine(SunPulse(8f, 1.5f));
            Burst(impact, 60f, 40f, 500, 2.5f);           // water column
            Ring(impact, 260f, 300);                       // shock wave over the sea
            float distance = Vector3.Distance(Flat(impact), Flat(player != null ? player.transform.position : impact));
            yield return new WaitForSeconds(Mathf.Min(distance / 343f, 3f));
            SurvivalSounds.Play(Cue.Thunder, 1f, pitch: .5f);
            SurvivalSounds.Play(Cue.Timber, 1f, pitch: .4f);
            for (int i = 0; i < 8; i++)
                CameraShake.Main?.Kick(UnityEngine.Random.onUnitSphere, 1.2f - i * .12f, .4f);

            ForceWeather(WeatherKind.RainWithMist, 6f);
            yield return Tsunami(impact, lethal);
            yield return Storm(20f);
            if (meteorBody != null && !lethal) meteorBody.gameObject.SetActive(true);
        }

        IEnumerator ImpactSky()
        {
            Color ash = new Color(.035f, .027f, .04f, .72f);
            Color ember = new Color(.64f, .065f, .014f, .38f);
            yield return Over(.35f, k => flash.color = Color.Lerp(Color.clear, Color.white, Smooth(k)));
            yield return Over(2.2f, k => flash.color = Color.Lerp(Color.white, ash, Smooth(k)));
            yield return Over(4f, k => flash.color = Color.Lerp(ash, ember, Smooth(k)));
            yield return Over(9f, k => flash.color = Color.Lerp(ember, Color.clear, Smooth(k)));
        }

        IEnumerator TsunamiOnly(bool lethal)
        {
            ForceWeather(WeatherKind.Overcast, 2f);
            yield return Tsunami(SeaPoint(190f, 520f), lethal);
        }

        /// <summary>The sea draws back far from the beach, then the wave comes in and the sea returns.</summary>
        IEnumerator Tsunami(Vector3 from, bool lethal)
        {
            Say("El mar se retira… Cuando el agua se va de golpe, llega un tsunami: ¡SUBE A UN SITIO ALTO!", 9f);
            if (breakers != null) breakers.SetActive(false);
            yield return Over(14f, k => { SetSea(-Recede * Smooth(k)); SetWaves(.4f - .3f * k); });

            Say("¡Ahí viene la ola!", 4f);
            SurvivalSounds.Play(Cue.Roar, 1f, pitch: .3f);
            Vector3 toIsland = (new Vector3(IslandCentre.x, 0, IslandCentre.y) - Flat(from)).normalized;
            var wave = WaveWall(toIsland, out float waveHeight);
            float travelled = 0;
            float total = Vector3.Distance(Flat(from), new Vector3(IslandCentre.x, 0, IslandCentre.y)) + 60f;
            var shorelineTrees = new List<FellableTree>();
            if (player)
            {
                foreach (var collider in Physics.OverlapSphere(player.transform.position, 65f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    var tree = FellableTree.For(collider);
                    if (tree && !shorelineTrees.Contains(tree)) shorelineTrees.Add(tree);
                    if (shorelineTrees.Count >= 18) break;
                }
            }
            bool hitPlayer = false;
            while (travelled < total)
            {
                float speed = Mathf.Lerp(38f, 18f, travelled / total); // slows and steepens in shallow water
                travelled += speed * Time.deltaTime;
                Vector3 front = Flat(from) + toIsland * (travelled - 140f);
                float onLand = Mathf.Clamp01((travelled - (total - 200f)) / 200f);
                float height = waveHeight * (1f - .75f * onLand);
                wave.position = new Vector3(front.x, SeaLevel - 2f, front.z);
                wave.localScale = new Vector3(1f, height / waveHeight, 1f);
                for (int i = shorelineTrees.Count - 1; i >= 0; i--)
                {
                    var tree = shorelineTrees[i];
                    if (tree && Vector3.Dot(Flat(tree.transform.position) - front, toIsland) > 0f) continue;
                    if (tree && tree.transform.position.y < SeaLevel + height)
                        tree.Strike(toIsland, null, tree.Remaining);
                    shorelineTrees.RemoveAt(i);
                }
                // The sea level follows the wave back in.
                SetSea(Mathf.Lerp(-Recede, 1.2f, Smooth(travelled / total)));
                if (!hitPlayer && player != null)
                {
                    float along = Vector3.Dot(Flat(player.transform.position) - Flat(from), toIsland);
                    if (along < travelled - 140f)
                    {
                        hitPlayer = true;
                        float reach = SeaLevel + height * .8f;
                        if (player.transform.position.y < reach)
                            SweepPlayer(toIsland, lethal);
                        else
                            Say("¡Te salvaste por estar en alto!", 4f);
                    }
                }
                if (Time.frameCount % 6 == 0)
                    CameraShake.Main?.Kick(toIsland, .08f, .25f);
                yield return null;
            }
            Destroy(wave.gameObject);
            yield return Over(10f, k => SetSea(Mathf.Lerp(1.2f, 0f, Smooth(k))));
            if (breakers != null) breakers.SetActive(true);
        }

        IEnumerator Storm(float seconds)
        {
            ForceWeather(WeatherKind.RainWithMist, 4f);
            Say("Tormenta: grandes olas y rayos", 4f);
            float next = 1f;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float k = Mathf.Sin(Mathf.Clamp01(t / seconds) * Mathf.PI);
                SetWaves(.4f + .6f * k);
                next -= Time.deltaTime;
                if (next <= 0)
                {
                    next = UnityEngine.Random.Range(3f, 8f);
                    StartCoroutine(Flash(new Color(.85f, .9f, 1f), .25f));
                    StartCoroutine(SunPulse(4f, .3f));
                    StartCoroutine(Delayed(UnityEngine.Random.Range(.4f, 2.5f), () => SurvivalSounds.Play(Cue.Thunder, .9f)));
                }
                yield return null;
            }
            yield return Over(5f, k => SetWaves(.4f * (1 - k)));
        }

        /// <summary>The weather changes at once (the forecast blends over game hours, too slow for an event).</summary>
        static void ForceWeather(WeatherKind kind, float hours)
        {
            var weather = WeatherSystem.Instance;
            if (weather == null) return;
            weather.Force(kind, hours, 1f);
            weather.Snap();
        }

        // ------------------------------------------------------------------ the player in the wave
        void SweepPlayer(Vector3 direction, bool lethal)
        {
            Say(lethal ? "¡La ola te arrastra!" : "¡La ola te golpea!", 4f);
            StartCoroutine(Flash(new Color(.1f, .3f, .35f), .8f));
            CameraShake.Main?.Kick(direction, 2f, .8f);
            SurvivalSounds.Play(Cue.Splash, 1f);
            if (health != null)
                health.TakeDamage(lethal ? 70 : 20, "Te arrastró el tsunami", DamageKind.Drown, player.transform.position - direction * 5f);
            var cc = player.GetComponent<CharacterController>();
            if (cc && cc.enabled && (!health || !health.IsDead)) StartCoroutine(Surge(cc, direction));
        }

        IEnumerator Surge(CharacterController cc, Vector3 direction)
        {
            float previous = 0;
            yield return Over(1.35f, k =>
            {
                float distance = 12f * (1f - (1f - k) * (1f - k));
                if (cc && cc.enabled && (!health || !health.IsDead))
                    cc.Move(direction * (distance - previous));
                previous = distance;
            });
        }

        // ------------------------------------------------------------------ world controls
        void SetSea(float offset)
        {
            seaOffset = offset;
            for (int i = 0; i < oceans.Count; i++)
            {
                if (oceans[i] == null) continue;
                var p = oceans[i].transform.position;
                oceans[i].transform.position = new Vector3(p.x, oceanBaseY[i] + offset, p.z);
            }
            // The player can walk on the exposed seabed (and swims higher when the sea comes back).
            if (player != null) player.waterLevel = baseWaterLevel + offset;
        }

        /// <summary>0 = the ocean as authored, 1 = storm waves.</summary>
        void SetWaves(float k)
        {
            if (oceanCopy == null) return;
            k = Mathf.Clamp01(k);
            foreach (var pair in baseWave)
            {
                float storm = pair.Key switch
                {
                    "_WaveHeight" => pair.Value * 5f + .5f,
                    "_SurfHeight" => Mathf.Max(pair.Value * 3f, 4f),
                    "_Whitecaps" => Mathf.Max(pair.Value * 3f, 3f),
                    "_WaveSpeed" => pair.Value * 1.6f,
                    "_FFTStrength" => pair.Value * 2.5f,
                    "_BreakFoam" => pair.Value * 2.5f,
                    "_FarSwell" => pair.Value * 6f,
                    _ => pair.Value,
                };
                oceanCopy.SetFloat(pair.Key, Mathf.Lerp(pair.Value, storm, k));
            }
        }

        // ------------------------------------------------------------------ effects
        Transform Fireball(Vector3 at)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.name = "Meteorito";
            go.transform.position = at;
            go.transform.localScale = Vector3.one * 28f;
            go.GetComponent<Renderer>().sharedMaterial = glow;
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 2.2f;
            trail.widthMultiplier = 26f;
            trail.widthCurve = AnimationCurve.Linear(0, 1, 1, 0);
            trail.sharedMaterial = spray != null ? spray : glow;
            trail.startColor = new Color(1f, .75f, .4f, 1f);
            trail.endColor = new Color(.4f, .35f, .3f, 0f);
            var light = new GameObject("Luz").AddComponent<Light>();
            light.transform.SetParent(go.transform, false);
            light.type = LightType.Point;
            light.range = 900f;
            light.intensity = 6f;
            light.color = new Color(1f, .6f, .3f);
            light.shadows = LightShadows.None;
            return go.transform;
        }

        ParticleSystem Particles(string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2000;
            var emission = ps.emission;
            emission.rateOverTime = 0;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = spray;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Destroy(go, 20f);
            return ps;
        }

        void Burst(Vector3 at, float speed, float size, int count, float gravity)
        {
            if (spray == null) return;
            var ps = Particles("Columna de agua", at);
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * .5f, speed * 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(size * .5f, size * 1.5f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 8f);
            main.gravityModifier = gravity;
            main.startColor = new Color(.9f, .93f, .95f, .8f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = 20f;
            shape.rotation = new Vector3(-90, 0, 0);
            ps.Emit(count);
        }

        void Ring(Vector3 at, float speed, int count)
        {
            if (spray == null) return;
            var ps = Particles("Onda expansiva", at + Vector3.up * 2f);
            var main = ps.main;
            main.startSpeed = speed;
            main.startSize = new ParticleSystem.MinMaxCurve(18f, 34f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 3.5f);
            main.startColor = new Color(.95f, .95f, .95f, .55f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 5f;
            shape.radiusThickness = 0f;
            shape.rotation = new Vector3(-90, 0, 0);
            ps.Emit(count);
        }

        /// <summary>A long curved wall of water with foam along its crest; scaled in height as it runs aground.</summary>
        Transform WaveWall(Vector3 direction, out float height)
        {
            height = 16f;
            var root = new GameObject("Tsunami").transform;
            root.rotation = Quaternion.LookRotation(direction);
            const float width = 1400f;
            const int across = 40, profile = 8;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            // Cross-section: long gentle back, steep curling face (z = travel direction).
            Vector2[] section =
            {
                new Vector2(-90f, 0f), new Vector2(-50f, .35f), new Vector2(-20f, .75f), new Vector2(-6f, .97f),
                new Vector2(0f, 1f), new Vector2(4f, .9f), new Vector2(6f, .55f), new Vector2(5f, 0f),
            };
            for (int i = 0; i <= across; i++)
            {
                float x = (i / (float)across - .5f) * width;
                float bow = -Mathf.Pow(x / (width * .5f), 2) * 120f; // the flanks lag behind the centre
                for (int j = 0; j < profile; j++)
                    vertices.Add(new Vector3(x, section[j].y * height, section[j].x + bow));
            }
            for (int i = 0; i < across; i++)
                for (int j = 0; j < profile - 1; j++)
                {
                    int a = i * profile + j, b = a + profile;
                    triangles.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
                }
            var mesh = new Mesh { name = "Tsunami" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var body = new GameObject("Agua");
            body.transform.SetParent(root, false);
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = body.AddComponent<MeshRenderer>();
            r.sharedMaterial = waveMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            if (spray != null)
            {
                // Foam blowing off the crest along the whole width.
                var go = new GameObject("Espuma");
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(0, height, 0);
                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 12f);
                main.startSize = new ParticleSystem.MinMaxCurve(6f, 14f);
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 3f);
                main.gravityModifier = .6f;
                main.maxParticles = 3000;
                main.startColor = new Color(.95f, .97f, 1f, .7f);
                var emission = ps.emission;
                emission.rateOverTime = 900f;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(width * .8f, 1f, 4f);
                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = spray;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return root;
        }

        IEnumerator Flash(Color color, float seconds)
        {
            for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
            {
                float k = 1f - t / seconds;
                flash.color = new Color(color.r, color.g, color.b, k * k);
                yield return null;
            }
            flash.color = Color.clear;
        }

        IEnumerator SunPulse(float boost, float seconds)
        {
            var sun = DayNightCycle.Instance != null ? DayNightCycle.Instance.mainLight : RenderSettings.sun;
            if (sun == null) yield break;
            // DayNightCycle sets the intensity every Update; coroutines run after it, so boost on top each frame.
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                sun.intensity *= 1f + boost * (1f - t / seconds);
                yield return null;
            }
        }

        IEnumerator Delayed(float seconds, Action action)
        {
            yield return new WaitForSeconds(seconds);
            action();
        }

        float captionUntil;
        void Say(string text, float seconds)
        {
            caption.text = text;
            captionUntil = Time.time + seconds;
            run?.Notify(text);
        }

        void Update()
        {
            if (caption != null && Time.time > captionUntil)
                caption.text = "";
        }

        static IEnumerator Over(float seconds, Action<float> step)
        {
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                step(t / seconds);
                yield return null;
            }
            step(1f);
        }

        static float Smooth(float k) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(k));
        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        static Vector3 SeaPoint(float azimuth, float distance)
        {
            float a = azimuth * Mathf.Deg2Rad;
            return new Vector3(IslandCentre.x + Mathf.Sin(a) * distance, SeaLevel, IslandCentre.y + Mathf.Cos(a) * distance);
        }
    }
}
