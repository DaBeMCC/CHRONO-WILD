using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using ChronoWild.Core;
using ChronoWild.Game;
using ChronoWild.Health;
using ChronoWild.Player;
using ChronoWild.Prototype;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ChronoWild.Diagnostics
{
    /// <summary>
    /// Play-test bot. It plays the island on its own by pressing the same keys a player would
    /// (W/Shift to walk, E to interact, 1/2 for tools, click to strike), following the guided
    /// route, and meanwhile watches for problems: console errors and exceptions, frame-time spikes
    /// under 60 Hz, getting stuck, falling out of the world, objectives that never complete,
    /// broken dinosaurs and missing materials. At the end it writes a report (Markdown) with every
    /// finding, where and when it happened, plus screenshots of the worst ones.
    ///
    /// Start it from the Editor menu CHRONO WILD → Bot de pruebas, with
    /// <c>PlaytestBot.Launch(minutes)</c> during Play mode, or in a build with <c>-playtest-bot 10</c>.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class PlaytestBot : MonoBehaviour
    {
        // ------------------------------------------------------------------ launching
        const string MinutesKey = "cw_playtest_bot_minutes";
        public static PlaytestBot Instance { get; private set; }
        public static string LastReportPath { get; private set; }

        static float RequestedMinutes()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-playtest-bot" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float m))
                    return m;
#if UNITY_EDITOR
            return UnityEditor.SessionState.GetFloat(MinutesKey, 0f);
#else
            return 0f;
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BeforeScene()
        {
            // The showcase video keeps the intro cinematic (the story); test runs skip it.
            if (RequestedMinutes() > 0f && !HasArg("-showcase"))
                IntroCinematic.SkipNext = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AfterScene()
        {
            float minutes = RequestedMinutes();
#if UNITY_EDITOR
            UnityEditor.SessionState.EraseFloat(MinutesKey);
#endif
            if (minutes <= 0f)
                return;
            // A build starts on the main menu: go straight to the island, then start.
            if (FindAnyObjectByType<SurvivalRun>() == null && UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings > 1)
            {
                void Loaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
                {
                    UnityEngine.SceneManagement.SceneManager.sceneLoaded -= Loaded;
                    if (HasArg("-showcase")) Showcase(ArgValue("-record"));
                    else Launch(minutes);
                }
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += Loaded;
                UnityEngine.SceneManagement.SceneManager.LoadScene(1);
                return;
            }
            if (HasArg("-showcase")) Showcase(ArgValue("-record"));
            else Launch(minutes);
        }

        static bool HasArg(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;
        static string ArgValue(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        /// <summary>Game speed while the bot plays (x3 so a run covers more ground).</summary>
        public static float Speed = 3f;

        /// <summary>
        /// Showcase for the backup video: real speed, never dies, plays the route for a while, then
        /// meets the T-Rex and finally the meteor impact plays. Recorded to frames when
        /// <paramref name="recordFolder"/> is given.
        /// </summary>
        public static PlaytestBot Showcase(string recordFolder = null, float playSeconds = 40f)
        {
            Speed = 1f;
            var bot = Launch(10f);
            bot.showcase = true;
            // No explanations on screen in the video: the guide card and the field-guide cards stay hidden.
            StarterGuide.HiddenForVideo = true;
            DinoFieldGuide.HiddenForVideo = true;
            bot.showcasePlay = playSeconds;
            if (!string.IsNullOrEmpty(recordFolder))
                FrameRecorder.Begin(recordFolder, 30, 600f); // stops when the showcase ends
            return bot;
        }

        bool showcase, rexShown, meteorStarted, meteorDone;
        float showcasePlay = 40f;

        /// <summary>Starts the bot in the running game (Play mode or a build).</summary>
        public static PlaytestBot Launch(float minutes = 5f)
        {
            if (Instance != null)
                return Instance;
            var bot = new GameObject("Bot de pruebas").AddComponent<PlaytestBot>();
            bot.duration = Mathf.Max(.5f, minutes) * 60f;
            return bot;
        }

#if UNITY_EDITOR
        /// <summary>Editor only: remembers the run length and enters Play mode.</summary>
        public static void PlayInEditor(float minutes)
        {
            UnityEditor.SessionState.SetFloat(MinutesKey, minutes);
            UnityEditor.EditorApplication.isPlaying = true;
        }
#endif

        // ------------------------------------------------------------------ findings
        sealed class Finding
        {
            public string kind, message, objective, detail;
            public float time;
            public Vector3 position;
            public int count = 1;
            public string screenshot;
        }

        readonly Dictionary<string, Finding> findings = new Dictionary<string, Finding>();
        readonly List<Finding> order = new List<Finding>();
        readonly List<string> timeline = new List<string>();
        int screenshots;
        string reportDir;

        void Report(string kind, string message, string detail = null, bool screenshot = false)
        {
            string key = kind + "|" + message;
            if (findings.TryGetValue(key, out var existing))
            {
                existing.count++;
                return;
            }
            var f = new Finding
            {
                kind = kind, message = message, detail = detail, time = elapsed,
                position = run != null ? run.transform.position : Vector3.zero,
                objective = StarterGuide.CurrentObjective ?? "(sin objetivo)",
            };
            if (screenshot && screenshots < 12)
            {
                f.screenshot = $"captura_{++screenshots:00}.png";
                ScreenCapture.CaptureScreenshot(Path.Combine(reportDir, f.screenshot));
            }
            findings[key] = f;
            order.Add(f);
            Debug.Log($"[Bot de pruebas] {kind}: {message}");
        }

        void Log(string line) => timeline.Add($"{Clock(elapsed)}  {line}");

        // ------------------------------------------------------------------ state
        float duration = 300f, elapsed;
        SurvivalRun run;
        DebugFirstPersonController controller;
        PlayerHealth health;
        GameStateController states;
        FieldInfo pitchField;
        Keyboard keyboard;
        Mouse mouse;
        readonly HashSet<Key> held = new HashSet<Key>();
        readonly HashSet<Key> tapped = new HashSet<Key>();
        bool click, rightClick;
        float nextThrow;
        Vector3 lastGoalPosition, startPosition;

        void Teleport(Vector3 position)
        {
            var cc = run.GetComponent<CharacterController>();
            if (cc) cc.enabled = false;
            run.transform.position = position + Vector3.up * .5f;
            if (cc) cc.enabled = true;
            stuckAnchor = run.transform.position;
            stuckSince = elapsed;
        }
        float pitch;

        // Performance
        readonly List<float> frameMs = new List<float>(20000);
        int slowFrames, hitches;
        long gcStart;
        int gcCollectionsStart;

        // Progress / stuck detection
        Vector3 stuckAnchor;
        float stuckSince, lastProgressCheck, unstickUntil;
        int unstickDirection = 1, stuckCount;
        string objective;
        float objectiveSince;
        Transform goal;
        float nextInteract, nextThink, nextAudit;
        Vector3 wanderPoint;
        int deaths;

        void Awake()
        {
            Instance = this;
            reportDir = Path.Combine(Application.isEditor ? Path.GetDirectoryName(Application.dataPath) : Application.persistentDataPath,
                "PlaytestReports", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(reportDir);
            Application.logMessageReceived += OnLog;
            gcStart = GC.GetTotalMemory(false);
            gcCollectionsStart = GC.CollectionCount(0);
            pitchField = typeof(DebugFirstPersonController).GetField("pitch", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        InputSettings originalSettings;

        /// <summary>What the bot is doing right now (for watching it from the CLI).</summary>
        public static string Status { get; private set; }

        void OnDestroy()
        {
            if (originalSettings != null) InputSystem.settings = originalSettings;
            Application.logMessageReceived -= OnLog;
            if (Instance == this) Instance = null;
            ReleaseInput();
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (message.StartsWith("[Bot de pruebas]"))
                return;
            if (message.StartsWith("Shader warning"))
            {
                Report("Aviso de consola", "Avisos de compilación de shaders (no afectan al juego en marcha)");
                return;
            }
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                Report(type == LogType.Exception ? "Excepción" : "Error de consola", FirstLine(message), FirstLines(stack, 6), true);
            else if (type == LogType.Warning)
                Report("Aviso de consola", FirstLine(message), FirstLines(stack, 3));
        }

        void Start()
        {
            run = FindAnyObjectByType<SurvivalRun>();
            if (run == null)
            {
                Report("Configuración", "No hay SurvivalRun en la escena: el bot no puede jugar aquí.");
                Finish();
                return;
            }
            controller = run.GetComponent<DebugFirstPersonController>();
            health = run.GetComponent<PlayerHealth>();
            states = GameStateController.Instance;
            health.Died += () => { deaths++; Report("Muerte", $"El jugador murió: {health.LastCause}", null, true); };
            // The bot presses keys even while the window is unfocused: a runtime copy of the input
            // settings ignores focus (the project's settings asset is left untouched and restored).
            originalSettings = InputSystem.settings;
            var settings = Instantiate(originalSettings);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = settings;
            keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>("Bot Keyboard");
            mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>("Bot Mouse");
            stuckAnchor = run.transform.position;
            wanderPoint = run.transform.position;
            startPosition = run.transform.position;
            Log($"Inicio · {duration / 60f:0.#} min · escena {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
            AuditScene();
        }

        void Update()
        {
            if (run == null)
                return;
            float dt = FrameRecorder.Recording ? Time.deltaTime : Time.unscaledDeltaTime;
            elapsed += dt;
            RecordFrame(dt);
            if (elapsed >= duration)
            {
                Finish();
                return;
            }

            held.Clear();
            tapped.Clear();
            click = rightClick = false;

            if (health.IsDead)
            {
                // A death is a finding in itself and ends the run (the report says how it happened).
                Finish();
                return;
            }
            if (states != null && states.State != GameState.Playing && states.State != GameState.Backpack)
                states.Resume();
            if (IntroCinematic.Playing)
            {
                ApplyInput();
                return;
            }

            // x3: the game's own states put timeScale back to 1, so set it every frame.
            Time.timeScale = Speed;
            KeepAlive();
            WatchWorld();
            if (!scripted) Think();
            ApplyInput();
            CheckInputWorks();
            if (Time.frameCount % 30 == 0) Status = $"{Clock(elapsed)} obj={objective} goal={(goal != null ? goal.name : "explorar")} keys=[{string.Join(",", held)}{(tapped.Count > 0 ? " tap:" + string.Join(",", tapped) : "")}{(click ? " clic" : "")}] W={keyboard?.wKey.isPressed} move={controller.LastMoveInput} pos={Round(run.transform.position)} hint={run.Hint}";
        }

        // If held keys never reach the player controller, say so: everything else in the run depends on it.
        int framesHoldingW, framesMoving;
        bool inputReported;
        void CheckInputWorks()
        {
            if (inputReported || !held.Contains(Key.W)) return;
            framesHoldingW++;
            if (controller.LastMoveInput.y > 0) framesMoving++;
            if (framesHoldingW == 300)
            {
                inputReported = true;
                if (framesMoving == 0)
                    Report("Entrada", "Las teclas simuladas no llegan al control del jugador (W pulsada 300 frames sin moverse).");
                else
                    Log($"Entrada simulada OK ({framesMoving}/300 frames con W activa)");
            }
        }

        // ------------------------------------------------------------------ brain
        void KeepAlive()
        {
            // The bot tests systems, not its own survival skills: keep it fed and healthy, but note it.
            if (showcase)
            {
                // The video must not end on a death screen.
                if (health.Current < PlayerHealth.Maximum) health.Heal(PlayerHealth.Maximum);
                ShowcaseBeats();
            }
            if (health.Current < 35)
            {
                health.Heal(PlayerHealth.Maximum);
                Report("Supervivencia", "La salud bajó del 35 % (el bot se curó para seguir).");
            }
            if (run.Hunger < .2f)
            {
                if (run.Count(SurvivalRun.Supply.CookedMeat) > 0) run.Consume(SurvivalRun.Supply.CookedMeat);
                else if (run.Count(SurvivalRun.Supply.Food) > 0) run.Consume(SurvivalRun.Supply.Food);
            }
            if (run.Hydration < .2f && run.Count(SurvivalRun.Supply.Water) > 0)
                run.Consume(SurvivalRun.Supply.Water);
        }

        void Think()
        {
            string current = StarterGuide.CurrentObjective;
            if (current != objective)
            {
                if (objective != null)
                    Log($"Objetivo completado: {objective} ({elapsed - objectiveSince:0}s)");
                objective = current;
                objectiveSince = elapsed;
                if (site != null) { Destroy(site.gameObject); site = null; }
                if (current != null)
                    Log($"Nuevo objetivo: {current}");
            }
            else if (current != null && elapsed - objectiveSince > 90f)
            {
                // Blocked: note it, restart from the starting point and carry on with the next objective.
                Report("Progreso", $"El objetivo «{current}» no se completó en 90 s: el bot lo salta y reinicia desde el inicio.", run.Hint, true);
                Log($"Atascado en «{current}»: reinicio desde el punto de partida");
                Teleport(startPosition);
                StarterGuide.Instance?.SkipCurrent();
                objectiveSince = elapsed;
            }

            if (Time.time >= nextThink)
            {
                nextThink = Time.time + .5f;
                var nextGoal = ChooseGoal(current);
                if (nextGoal != goal && nextGoal) lastGoalPosition = nextGoal.position;
                goal = nextGoal;
            }

            if (placing && run.HasBlueprint)
            {
                held.Clear();
                Aim(run.transform.position + run.transform.forward * 4f);
                if (run.Hint != null && run.Hint.Contains("clic para colocar") && Time.frameCount % 10 == 0) click = true;
                else if (Time.frameCount % 45 == 0) run.transform.Rotate(0, 35f, 0);
                if (elapsed - buildStartedAt > 15f)
                {
                    Report("Construcción", "El bot no encontró sitio válido para colocar el plano en 15 s.", run.Hint, true);
                    buildStartedAt = elapsed;
                }
                return;
            }
            if (Time.time < unstickUntil)
            {
                // Back off sideways and jump to get around whatever blocked the way.
                held.Add(unstickDirection > 0 ? Key.D : Key.A);
                held.Add(Key.S);
                if (Time.frameCount % 20 == 0) tapped.Add(Key.Space);
                return;
            }

            Vector3 destination = goal != null ? goal.position : wanderPoint;
            if (goal == null && Flat(wanderPoint - run.transform.position).magnitude < 3f)
                wanderPoint = run.transform.position + Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0) * Vector3.forward * UnityEngine.Random.Range(20f, 60f);

            float distance = Flat(destination - run.transform.position).magnitude;
            float reach = ReachFor(current);
            if (controller.Swimming) held.Add(Key.Space); // keep the head above water
            // Hunting: throw the spear from 6-16 m instead of running the animal down.
            if (current == "Caza una presa" && goal != null && goal.TryGetComponent<Dryosaur>(out var prey) && !prey.IsDead && run.Equipped == SurvivalRun.Tool.Spear && distance > 4f && distance < 14f && Time.time >= nextThrow)
            {
                // Lead a moving animal: aim where it will be when the spear (about 23 m/s) arrives.
                float flightTime = Mathf.Max(0f, distance - .6f) / 23f;
                Vector3 velocity = (goal.position - lastGoalPosition) / Mathf.Max(.001f, Time.deltaTime);
                Vector3 lead = prey.GetComponent<Collider>().bounds.center + Flat(velocity) * flightTime;
                lead += Vector3.up * (4.905f * flightTime * flightTime - 1.2f * flightTime + .05f);
                lead -= controller.cameraPivot.right * .18f;
                TurnToward(lead);
                Aim(lead);
                bool aimed = Vector3.Angle(controller.cameraPivot.forward, lead - controller.cameraPivot.position) < 5f;
                if (aimed && run.Stamina > .2f)
                {
                    rightClick = true;
                    nextThrow = Time.time + 1f;
                    Log($"Lanza la lanza a {distance:0} m");
                }
                lastGoalPosition = goal.position;
                return;
            }
            if (goal != null) lastGoalPosition = goal.position;
            TurnToward(destination);
            if (distance > reach)
            {
                held.Add(Key.W);
                bool stalking = current == "Caza una presa" && distance < 20f;
                    // Hunting: walk the last 25 m (a running player scares the herd from further away).
                bool hunting = current == "Caza una presa" && !run.SpearThrown;
                if (distance > 25f && run.Stamina > .3f && !(hunting && distance < 30f))
                    held.Add(Key.LeftShift);
                AvoidObstacles();
                CheckStuck();
            }
            else
            {
                stuckAnchor = run.transform.position;
                stuckSince = elapsed;
                Act(current);
            }
            if (!string.IsNullOrEmpty(run.Hint) && run.Hint.StartsWith("[E]") && Time.time >= nextInteract)
            {
                tapped.Add(Key.E);
                nextInteract = Time.time + .4f;
            }
        }

        Transform ChooseGoal(string current)
        {
            if (current == null)
                return null;
            switch (current)
            {
                case "Fabrica un hacha": return CraftOrGather(SurvivalRun.Tool.Axe);
                case "Fabrica una lanza": return CraftOrGather(SurvivalRun.Tool.Spear);
                case "Tala un árbol": EnsureTool(SurvivalRun.Tool.Axe); return NearestTree();
                case "Enciende un fogón": return BuildOrSupply(SurvivalRun.Structure.Fire);
                case "Construye un refugio": return BuildOrSupply(SurvivalRun.Structure.Shelter);
                case "Caza una presa":
                    // One kill is enough: pick up its meat, then the objective is done.
                    var meat = NearestPickup("meat_raw", 80f);
                    if (meat != null) return meat;
                    if (run.SpearThrown) return NearestPickup("spear"); // go and fetch the thrown spear
                    EnsureTool(SurvivalRun.Tool.Spear);
                    return StarterGuide.CurrentTarget;
                case "Asa la carne": return NearestFire();
            }
            return StarterGuide.CurrentTarget;
        }

        float ReachFor(string current) => current switch
        {
            "Tala un árbol" => 2.2f,
            "Caza una presa" => goal && goal.GetComponent<ResourcePickup>() ? 1.2f : 2.6f,
            "Asa la carne" => 2f,
            _ => goal != null && goal.GetComponent<ResourcePickup>() != null ? 1.6f : 2.4f,
        };

        void Act(string current)
        {
            if (goal == null)
                return;
            bool striking = current == "Tala un árbol" || (current == "Caza una presa" && goal.TryGetComponent<Dryosaur>(out _));
            if (striking)
            {
                Aim(goal.position + Vector3.up * (current == "Tala un árbol" ? 1.2f : .6f));
                if (Time.frameCount % 12 == 0) click = true;
                return;
            }
            Aim(goal.position + Vector3.up * .3f);
            if (Time.time >= nextInteract)
            {
                tapped.Add(Key.E);
                nextInteract = Time.time + .45f;
            }
        }

        Transform CraftOrGather(SurvivalRun.Tool tool)
        {
            var recipe = Array.Find(SurvivalRun.ToolRecipes, r => r.Tool == tool);
            if (run.CanCraft(recipe))
            {
                states.SetState(GameState.Backpack);
                run.Craft(recipe);
                states.Resume();
                Log($"Fabricó {recipe.Name}");
                return null;
            }
            if (run.Count(SurvivalRun.Supply.Wood) < recipe.Wood) return NearestPickup("wood");
            if (run.Count(SurvivalRun.Supply.Stone) < recipe.Stone) return NearestPickup("stone");
            return NearestPickup("fiber");
        }

        void EnsureTool(SurvivalRun.Tool tool)
        {
            if (!run.Owns(tool))
            {
                CraftOrGather(tool);
                return;
            }
            if (run.Equipped != tool && !(tool == SurvivalRun.Tool.Axe && run.Equipped == SurvivalRun.Tool.StoneAxe))
                tapped.Add(tool == SurvivalRun.Tool.Spear ? Key.Digit2 : Key.Digit1);
        }

        float buildStartedAt = -1;
        bool placing;
        Transform site;

        Transform BuildOrSupply(SurvivalRun.Structure kind)
        {
            var recipe = Array.Find(SurvivalRun.Recipes, r => r.Kind == kind);
            if (run.HasBlueprint)
            {
                // Placing the blueprint: look at the ground a few metres ahead and click when it is valid.
                placing = true;
                return null;
            }
            if (placing)
            {
                placing = false;
                Log($"Plano colocado: {recipe.Name}");
            }
            int wood = run.Count(SurvivalRun.Supply.Wood), stone = run.Count(SurvivalRun.Supply.Stone), fiber = run.Count(SurvivalRun.Supply.Fiber);
            // An unfinished site: if we carry anything it needs, go and press E on it.
            if (run.NearestSite(run.transform.position, out var sitePosition) < 80f)
            {
                bool useful = recipe.Wood > 0 && wood > 0 || recipe.Stone > 0 && stone > 0 || recipe.Fiber > 0 && fiber > 0;
                if (useful)
                {
                    if (site == null) site = new GameObject("Bot · obra").transform;
                    site.position = sitePosition;
                    return site;
                }
                if (recipe.Wood > 0) return NearestPickup("wood");
                if (recipe.Fiber > 0) return NearestPickup("fiber");
                return NearestPickup("stone");
            }
            if (wood < recipe.Wood) return NearestPickup("wood");
            if (stone < recipe.Stone) return NearestPickup("stone");
            if (fiber < recipe.Fiber) return NearestPickup("fiber");
            if (!run.HasBlueprint && Time.time >= nextInteract)
            {
                states.SetState(GameState.Backpack);
                run.BeginBuild(recipe);
                buildStartedAt = elapsed;
                nextInteract = Time.time + 1f;
                Log($"Coloca plano: {recipe.Name}");
            }
            // Materials go in by pressing E on the site, which the generic [E] hint handling does.
            return null;
        }

        Transform NearestPickup(string id, float within)
        {
            foreach (var p in FindObjectsByType<ResourcePickup>())
                if (p.isActiveAndEnabled && p.itemId == id && (p.transform.position - run.transform.position).sqrMagnitude < within * within)
                    return p.transform;
            return null;
        }

        Transform NearestPickup(string id)
        {
            Transform best = null;
            float bestDistance = float.MaxValue;
            var terrain = Terrain.activeTerrain;
            foreach (var p in FindObjectsByType<ResourcePickup>())
            {
                if (!p.isActiveAndEnabled || p.itemId != id) continue;
                // Skip pickups out in the water: the bot walks in straight lines and would drown.
                if (terrain != null && terrain.SampleHeight(p.transform.position) + terrain.transform.position.y < .7f) continue;
                float d = (p.transform.position - run.transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = p.transform; }
            }
            if (best == null && id != "spear") // a thrown spear is still flying before it becomes a pickup
                Report("Recursos", $"No queda ningún recurso «{id}» activo en la isla.");
            return best;
        }

        Transform NearestTree()
        {
            Transform best = null;
            float bestDistance = 60f * 60f;
            foreach (var c in Physics.OverlapSphere(run.transform.position, 60f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (c is not CapsuleCollider) continue;
                var lod = c.GetComponentInParent<LODGroup>();
                if (lod == null || !(lod.name.Contains("Conifer") || lod.name.Contains("Ginkgo_Jungle") || lod.name.Contains("TreeFern"))) continue;
                var tree = c.GetComponentInParent<FellableTree>();
                if (tree != null && tree.Falling) continue;
                float d = (c.transform.position - run.transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = c.transform; }
            }
            if (best == null)
                Report("Árboles", "No hay ningún árbol talable a menos de 60 m del jugador.");
            return best;
        }

        Transform NearestFire()
        {
            run.NearestStructure(run.transform.position, out var position);
            if (fireMarker == null) fireMarker = new GameObject("Bot · destino").transform;
            fireMarker.position = position;
            return fireMarker;
        }
        Transform fireMarker;

        // ------------------------------------------------------------------ steering
        void TurnToward(Vector3 point)
        {
            Vector3 flat = Flat(point - run.transform.position);
            if (flat.sqrMagnitude < .01f) return;
            var wanted = Quaternion.LookRotation(flat);
            run.transform.rotation = Quaternion.RotateTowards(run.transform.rotation, wanted, 240f * Time.deltaTime);
        }

        void Aim(Vector3 point)
        {
            if (controller.cameraPivot == null || pitchField == null) return;
            Vector3 d = point - controller.cameraPivot.position;
            float wantedPitch = Mathf.Clamp(-Mathf.Atan2(d.y, Flat(d).magnitude) * Mathf.Rad2Deg, -80f, 80f);
            pitch = Mathf.MoveTowards((float)pitchField.GetValue(controller), wantedPitch, 180f * Time.deltaTime);
            pitchField.SetValue(controller, pitch);
            controller.cameraPivot.localRotation = Quaternion.Euler(pitch, 0, 0);
        }

        void AvoidObstacles()
        {
            Vector3 origin = run.transform.position + Vector3.up * .5f;
            if (Physics.SphereCast(origin, .3f, run.transform.forward, out var hit, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(run.transform))
            {
                held.Add(unstickDirection > 0 ? Key.D : Key.A);
                if (Time.frameCount % 30 == 0) tapped.Add(Key.Space);
            }
            if (pitchField != null && controller.cameraPivot != null && Mathf.Abs(pitch) > 1f)
            {
                pitch = Mathf.MoveTowards(pitch, 8f, 90f * Time.deltaTime);
                pitchField.SetValue(controller, pitch);
            }
        }

        void CheckStuck()
        {
            if (elapsed - lastProgressCheck < 1f) return;
            lastProgressCheck = elapsed;
            if ((run.transform.position - stuckAnchor).magnitude > 1.5f)
            {
                stuckAnchor = run.transform.position;
                stuckSince = elapsed;
                return;
            }
            float stuckFor = elapsed - stuckSince;
            if (stuckFor > 4f && Time.time >= unstickUntil)
            {
                unstickDirection = -unstickDirection;
                unstickUntil = Time.time + 1.2f;
            }
            if (stuckFor > 15f)
            {
                stuckCount++;
                Report("Atasco", $"Jugador atascado cerca de {Round(run.transform.position)} intentando llegar a «{(goal != null ? goal.name : "explorar")}».", run.Hint, true);
                // Hop past it so the rest of the run still tests something.
                var cc = run.GetComponent<CharacterController>();
                Vector3 target = goal != null ? goal.position : run.transform.position + run.transform.forward * 6f;
                Vector3 jump = run.transform.position + Flat(target - run.transform.position).normalized * 4f;
                var terrain = Terrain.activeTerrain;
                if (terrain != null) jump.y = terrain.SampleHeight(jump) + terrain.transform.position.y + 1.5f;
                if (cc) cc.enabled = false;
                run.transform.position = jump;
                if (cc) cc.enabled = true;
                stuckAnchor = jump;
                stuckSince = elapsed;
                if (goal != null && stuckCount % 3 == 0)
                    wanderPoint = run.transform.position + UnityEngine.Random.insideUnitSphere * 30f;
            }
        }

        // ------------------------------------------------------------------ input
        void ApplyInput()
        {
            if (keyboard == null) return;
            var keys = new KeyboardState();
            foreach (var k in held) keys.Set(k, true);
            foreach (var k in tapped) keys.Set(k, true);
            InputState.Change(keyboard, keys);
            if (mouse != null)
            {
                var m = new MouseState();
                if (click) m = m.WithButton(MouseButton.Left, true);
                if (rightClick) m = m.WithButton(MouseButton.Right, true);
                InputState.Change(mouse, m);
            }
        }

        void ReleaseInput()
        {
            if (keyboard != null && keyboard.added) InputState.Change(keyboard, new KeyboardState());
            if (mouse != null && mouse.added) InputState.Change(mouse, new MouseState());
        }

        // ------------------------------------------------------------------ watching
        void RecordFrame(float dt)
        {
            float ms = dt * 1000f;
            if (elapsed < 10f) return; // loading and first shader compiles are expected
            frameMs.Add(ms);
            if (ms > 1000f / 55f) slowFrames++;
            if (ms > 100f)
            {
                hitches++;
                Report("Rendimiento", $"Tirón de {ms:0} ms (más de 100 ms) · objetivo «{StarterGuide.CurrentObjective}»", null, hitches <= 3);
            }
        }

        void WatchWorld()
        {
            var p = run.transform.position;
            if (float.IsNaN(p.x) || float.IsNaN(p.y))
                Report("Física", "La posición del jugador es NaN.");
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
                if (p.y < ground - 3f && !controller.Swimming)
                {
                    Report("Física", $"El jugador cayó por debajo del terreno en {Round(p)}.", null, true);
                    var cc = run.GetComponent<CharacterController>();
                    if (cc) cc.enabled = false;
                    run.transform.position = new Vector3(p.x, ground + 2f, p.z);
                    if (cc) cc.enabled = true;
                }
            }
            if (Camera.main == null)
                Report("Cámara", "No hay Camera.main (MainCamera) activa.");

            if (Time.time < nextAudit) return;
            nextAudit = Time.time + 2f;
            foreach (var r in FindObjectsByType<DinoAI>())
                CheckCreature(r.transform, "Raptor", r.IsDead);
            int turtles = 0, crocs = 0, amphibians = 0;
            foreach (var d in FindObjectsByType<Dryosaur>())
            {
                CheckCreature(d.transform, d.name, d.IsDead, d.swampResident);
                if (d.name == "Glyptops") turtles++;
                if (d.name == "Salamandra") amphibians++;
                if (d.name == "Hoplosuchus") crocs++;
            }
            if (!faunaObserved && elapsed > 3f)
            {
                faunaObserved = true;
                Log($"Fauna observada: {turtles} tortugas, {crocs} crocodiliformes y {amphibians} salamandras.");
                if (turtles == 0 || crocs == 0 || amphibians == 0)
                    Report("Fauna", "Falta una especie de caza menor en la isla.");
            }
        }

        bool faunaObserved;

        void CheckCreature(Transform t, string label, bool dead, bool swampResident = false)
        {
            var p = t.position;
            if (float.IsNaN(p.x))
            {
                Report("Dinosaurios", $"{label} con posición NaN ({t.name}).");
                return;
            }
            var terrain = Terrain.activeTerrain;
            if (terrain == null || dead) return;
            float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
            if (swampResident) ground = Mathf.Max(ground, Dryosaur.SwampSurfaceHeight);
            if (p.y < ground - 1.5f)
                Report("Dinosaurios", $"{label} enterrado bajo el terreno en {Round(p)}.");
            else if (p.y > ground + 3f)
                Report("Dinosaurios", $"{label} flotando {p.y - ground:0.0} m sobre el suelo en {Round(p)}.");
        }

        void AuditScene()
        {
            int missing = 0;
            string example = null;
            foreach (var r in FindObjectsByType<Renderer>())
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                foreach (var m in r.sharedMaterials)
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader")
                    {
                        missing++;
                        example ??= Hierarchy(r.transform);
                        break;
                    }
            }
            if (missing > 0)
                Report("Materiales", $"{missing} objetos con material vacío o shader roto (rosa).", "Ejemplo: " + example);

            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                int buried = 0, underwater = 0;
                foreach (var p in FindObjectsByType<ResourcePickup>())
                {
                    var pos = p.transform.position;
                    float ground = terrain.SampleHeight(pos) + terrain.transform.position.y;
                    if (pos.y < ground - .5f) buried++;
                    if (ground < .4f) underwater++;
                }
                if (buried > 0) Report("Recursos", $"{buried} recursos recogibles enterrados bajo el terreno.");
                if (underwater > 0) Report("Recursos", $"{underwater} recursos recogibles bajo el nivel del mar.");
            }
            Log($"Auditoría de escena: {FindObjectsByType<Renderer>().Length} renderers, {FindObjectsByType<Light>().Length} luces.");
        }

        // ------------------------------------------------------------------ report
        bool finished;

        // ------------------------------------------------------------------ showcase director (backup video)
        // Timeline: the bot plays the route → a tour of the island's places with captions → a spear
        // hunt → the T-Rex → a night by the campfire (sleep) → the meteor impact and tsunami.
        static readonly (string title, string text, Vector3 stand, Vector3 look)[] Tour =
        {
            ("El naufragio", "Aquí cayó la máquina del tiempo: el punto de partida y de regreso.", new Vector3(334, 0, 92), new Vector3(322, 3, 109)),
            ("La playa", "Las olas rompen según la profundidad real del fondo marino.", new Vector3(305, 0, 120), new Vector3(296, .6f, 40)),
            ("Jungla jurásica", "Helechos arborescentes, cícadas y coníferas: flora del Jurásico.", new Vector3(276, 0, 232), new Vector3(290, 12, 250)),
            ("El pantano", "Agua quieta, colas de caballo y coníferas de raíces tabulares.", new Vector3(405, 0, 188), new Vector3(430, 6, 215)),
            ("El páramo", "Rocas, helechos bajos y pozas de turbera.", new Vector3(214, 0, 418), new Vector3(238, 30, 436)),
            ("El volcán", "El punto más alto de la isla, rodeado de árboles calcinados.", new Vector3(335, 0, 365), new Vector3(385, 80, 412)),
        };
        const float TourStop = 6f;
        bool scripted, huntStarted, nightStarted, slept, partStarted;
        MachinePart part;
        int tourIndex = -1;
        float beatStart;
        Dryosaur prey;
        Canvas captionCanvas;
        UnityEngine.UI.Text captionTitle, captionText;

        /// <summary>On-screen titles for the tour (off: the video carries no explanations).</summary>
        public static bool ShowCaptions = false;

        void Caption(string title, string text)
        {
            if (!ShowCaptions) return;
            if (captionCanvas == null)
            {
                captionCanvas = ChronoWild.UI.UiKit.Overlay("Rótulos", 70);
                var root = (RectTransform)captionCanvas.transform;
                captionTitle = ChronoWild.UI.UiKit.Label(root, "", true, 54, ChronoWild.UI.UiKit.Text, Vector2.zero, new Vector2(1200, 70), TextAnchor.MiddleLeft, shadow: true);
                captionText = ChronoWild.UI.UiKit.Label(root, "", false, 26, ChronoWild.UI.UiKit.Muted, Vector2.zero, new Vector2(1200, 40), TextAnchor.MiddleLeft, shadow: true);
                foreach (var (t, y) in new[] { (captionTitle, 150f), (captionText, 100f) })
                {
                    t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = new Vector2(0, 0);
                    t.rectTransform.anchoredPosition = new Vector2(70, y);
                }
            }
            captionTitle.text = title;
            captionText.text = text;
        }

        Vector3 Ground(Vector3 p)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain != null) p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            return p;
        }

        /// <summary>Nearest spot around <paramref name="p"/> where the player fits (not inside a tree or rock).</summary>
        Vector3 Free(Vector3 p)
        {
            for (float r = 0; r <= 9f; r += 1.5f)
                for (int a = 0; a < (r == 0 ? 1 : 10); a++)
                {
                    Vector3 c = Ground(p + Quaternion.Euler(0, a * 36f, 0) * Vector3.forward * r);
                    if (!Physics.CheckCapsule(c + Vector3.up * .5f, c + Vector3.up * 1.9f, .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        return c;
                }
            return Ground(p);
        }

        float showStart = -1f;

        void ShowcaseBeats()
        {
            // The timeline starts when the intro cinematic has finished.
            if (showStart < 0f)
            {
                showStart = elapsed;
                // Daylight for the whole tour: the clock stays at morning until the night beat.
                var sky = DayNightCycle.Instance;
                if (sky != null) { sky.SetHour(8.5f); sky.paused = true; }
            }
            float e = elapsed - showStart;
            float tTour = showcasePlay, tPart = tTour + Tour.Length * TourStop, tHunt = tPart + 14f, tRex = tHunt + 14f, tNight = tRex + 18f, tMeteor = tNight + 13f;

            // 1. Tour of the island.
            if (e >= tTour && e < tPart)
            {
                scripted = true;
                int i = Mathf.Min(Tour.Length - 1, (int)((e - tTour) / TourStop));
                var stop = Tour[i];
                if (i != tourIndex)
                {
                    tourIndex = i;
                    Teleport(Free(stop.stand));
                    Caption(stop.title, stop.text);
                    Log($"Exhibición: {stop.title}");
                }
                float k = (e - tTour - i * TourStop) / TourStop;
                Vector3 to = Flat(stop.look - run.transform.position);
                if (to.sqrMagnitude > .01f)
                    run.transform.rotation = Quaternion.LookRotation(to) * Quaternion.Euler(0, Mathf.Lerp(-18f, 18f, k), 0);
                Aim(stop.look);
                return;
            }

            // 2. The story: scan for a machine part, walk to it and pick it up (journal entry + voice).
            if (e >= tPart && e < tHunt)
            {
                scripted = true;
                var mission = MissionDirector.Instance;
                if (!partStarted)
                {
                    partStarted = true;
                    part = null;
                    float best = float.MaxValue;
                    if (mission != null)
                        foreach (var mp in mission.parts)
                            if (mp != null && !mp.Collected && (mp.transform.position - run.transform.position).sqrMagnitude < best)
                            { best = (mp.transform.position - run.transform.position).sqrMagnitude; part = mp; }
                    if (part != null)
                    {
                        Vector3 dir = Flat(part.transform.position - run.transform.position).normalized;
                        if (dir.sqrMagnitude < .01f) dir = Vector3.forward;
                        Teleport(Free(part.transform.position - dir * 9f));
                        run.transform.rotation = Quaternion.LookRotation(dir);
                    }
                    tapped.Add(Key.Q); // the scanner points the way
                    Log("Exhibición: búsqueda de una pieza");
                }
                if (part != null && !part.Collected)
                {
                    Vector3 to = Flat(part.transform.position - run.transform.position);
                    if (to.sqrMagnitude > .01f) run.transform.rotation = Quaternion.LookRotation(to);
                    Aim(part.transform.position + Vector3.up * .3f);
                    if (e - tPart > 2f)
                    {
                        if (mission != null && mission.PartInReach) { if (Time.frameCount % 15 == 0) tapped.Add(Key.E); }
                        else if (to.magnitude > 1.5f) held.Add(Key.W);
                    }
                }
                return;
            }

            // 3. Spear hunt.
            if (e >= tHunt && e < tRex)
            {
                scripted = true;
                if (!huntStarted)
                {
                    huntStarted = true;
                    float best = float.MaxValue;
                    foreach (var d in FindObjectsByType<Dryosaur>())
                        if (!d.IsDead && (d.transform.position - startPosition).sqrMagnitude < best) { best = (d.transform.position - startPosition).sqrMagnitude; prey = d; }
                    if (prey != null)
                    {
                        Vector3 dir = Flat(prey.transform.position - run.transform.position).normalized;
                        if (dir.sqrMagnitude < .01f) dir = Vector3.forward;
                        Teleport(Free(prey.transform.position - dir * 13f));
                    }
                    run.GrantTool(SurvivalRun.Tool.Spear);
                    Caption("La caza", "Clic derecho: la lanza se lanza, vuela con física y luego se recoge.");
                    Log("Exhibición: caza con lanza");
                }
                if (prey != null && !prey.IsDead && run.Equipped == SurvivalRun.Tool.Spear)
                {
                    Vector3 target = prey.transform.position + Vector3.up * .7f;
                    Vector3 to = Flat(target - run.transform.position);
                    if (to.sqrMagnitude > .01f) run.transform.rotation = Quaternion.LookRotation(to);
                    Aim(target + Vector3.up * (to.magnitude * .012f));
                    if (e - tHunt > 1.5f && Time.time >= nextThrow)
                    {
                        rightClick = true;
                        nextThrow = Time.time + 2f;
                    }
                }
                return;
            }

            // 3. The T-Rex.
            if (e >= tRex && e < tNight)
            {
                scripted = true;
                if (!rexShown)
                {
                    rexShown = true;
                    var rex = FindAnyObjectByType<Game.ApexPredator>();
                    if (rex != null)
                    {
                        Vector3 away = Flat(Ground(rex.transform.position + Vector3.forward * 35f) - rex.transform.position).normalized;
                        Teleport(Free(rex.transform.position + away * 36f));
                        run.transform.rotation = Quaternion.LookRotation(-away);
                    }
                    Caption("Tyrannosaurus rex", "El superdepredador: ruge, hace temblar el suelo y no le asusta el fuego.");
                    Log("Exhibición: encuentro con el T-Rex");
                }
                var apex = FindAnyObjectByType<Game.ApexPredator>();
                if (apex != null)
                {
                    Vector3 to = Flat(apex.transform.position - run.transform.position);
                    if (to.sqrMagnitude > .01f) run.transform.rotation = Quaternion.LookRotation(to);
                    Aim(apex.transform.position + Vector3.up * 4.5f);
                    // Back away from it (S) so the chase lasts.
                    held.Add(Key.S);
                }
                return;
            }

            // 4. Night by the campfire.
            if (e >= tNight && e < tMeteor)
            {
                scripted = true;
                if (!nightStarted)
                {
                    nightStarted = true;
                    Teleport(Free(startPosition + new Vector3(-6, 0, 18)));
                    run.transform.rotation = Quaternion.Euler(0, 200f, 0);
                    DayNightCycle.Instance?.SetHour(20.6f); // night falls; sleeping takes it to dawn
                    run.PlaceFinishedFire(run.transform.position + run.transform.forward * 2.5f);
                    Caption("La noche", "Un fogón ahuyenta a los raptores. Dormir pasa la noche y guarda la partida.");
                    Log("Exhibición: noche y fogón");
                }
                Aim(run.transform.position + run.transform.forward * 3f + Vector3.down * .6f);
                if (!slept && e - tNight > 3.5f)
                {
                    slept = true;
                    run.TrySleep();
                }
                return;
            }

            // 5. The meteor impact and the tsunami.
            if (e >= tMeteor && !meteorStarted && !run.Sleeping)
            {
                scripted = true;
                meteorStarted = true;
                Teleport(Free(startPosition));
                run.transform.rotation = Quaternion.Euler(0, 190f, 0);
                Aim(run.transform.position + run.transform.forward * 50f + Vector3.up * 12f);
                Caption("El impacto", "Día 15: el meteorito cae al mar, el agua se retira… y llega el tsunami.");
                Log("Exhibición: impacto del meteorito");
                Game.WorldScenarios.Play(Game.WorldScenarios.Scenario.MeteorImpact, () => meteorDone = true, lethal: false);
            }
            if (meteorStarted)
            {
                // Keep looking out to sea: follow the fireball while it falls, then the horizon and the wave.
                scripted = true;
                var fireball = GameObject.Find("Meteorito");
                var wave = GameObject.Find("Tsunami");
                Vector3 look = fireball != null ? fireball.transform.position
                    : wave != null ? wave.transform.position + Vector3.up * 8f
                    : run.transform.position + Quaternion.Euler(0, 190f, 0) * Vector3.forward * 200f + Vector3.up * 12f;
                Vector3 to = Flat(look - run.transform.position);
                if (to.sqrMagnitude > .01f)
                    run.transform.rotation = Quaternion.RotateTowards(run.transform.rotation, Quaternion.LookRotation(to), 60f * Time.deltaTime);
                Aim(look);
            }
            if (meteorStarted && e - tMeteor > 6f && captionTitle != null)
                Caption("", "");
            if (meteorDone)
                Finish();
        }

        void Finish()
        {
            FrameRecorder.End();
            if (finished) return;
            finished = true;
            if (!faunaObserved) Report("Cobertura", "La prueba terminó antes de observar la fauna en partida.");
            Time.timeScale = 1f;
            ReleaseInput();
            Log("Fin de la prueba");
            LastReportPath = Path.Combine(reportDir, "informe.md");
            File.WriteAllText(LastReportPath, BuildReport(), Encoding.UTF8);
            Debug.Log($"[Bot de pruebas] Informe escrito en {LastReportPath}");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            if (RequestedMinutes() > 0f) Application.Quit();
#endif
            Destroy(gameObject);
        }

        string BuildReport()
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine("# Informe del bot de pruebas · CHRONO WILD");
            sb.AppendLine();
            sb.AppendLine($"- Fecha: {DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine($"- Duración real: {Clock(elapsed)} · velocidad x{Speed:0.#} (≈ {Clock(elapsed * Speed)} de juego)");
            sb.AppendLine($"- Último objetivo alcanzado: {objective ?? "(ninguno)"}");
            if (run != null)
            {
                sb.AppendLine($"- Herramientas: hacha {(run.Owns(SurvivalRun.Tool.Axe) ? "sí" : "no")}, lanza {(run.Owns(SurvivalRun.Tool.Spear) ? "sí" : "no")} · estructuras construidas: {run.StructureCount} · árboles talados: {run.FelledCount}");
                if (MissionDirector.Instance != null)
                    sb.AppendLine($"- Piezas de la máquina: {MissionDirector.Instance.Recovered} de {MissionDirector.Instance.parts.Length}");
            }
            sb.AppendLine($"- Muertes: {deaths} · atascos: {stuckCount}");
            sb.AppendLine();

            sb.AppendLine("## Rendimiento");
            if (frameMs.Count > 0)
            {
                var sorted = new List<float>(frameMs);
                sorted.Sort();
                float avg = 0;
                foreach (var f in frameMs) avg += f;
                avg /= frameMs.Count;
                float p99 = sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * .99f))];
                float worst = sorted[sorted.Count - 1];
                sb.AppendLine($"- FPS medio: {1000f / avg:0.0} ({avg:0.0} ms por frame)");
                sb.AppendLine($"- 1 % peor: {1000f / p99:0.0} FPS ({p99:0.0} ms) · peor frame: {worst:0} ms");
                sb.AppendLine($"- Frames por debajo de 55 FPS: {slowFrames} de {frameMs.Count} ({100f * slowFrames / frameMs.Count:0.0} %) · tirones > 100 ms: {hitches}");
                sb.AppendLine($"- Recolecciones de basura (GC gen0): {GC.CollectionCount(0) - gcCollectionsStart} · memoria gestionada {(GC.GetTotalMemory(false) - gcStart) / 1048576f:+0.0;-0.0} MB");
                sb.AppendLine((Application.isEditor ? "- Nota: medido dentro del Editor; una build va más rápida." : "") + (Speed > 1f ? $" A x{Speed:0.#} la física trabaja {Speed:0.#} veces más por frame, así que estos FPS son pesimistas." : ""));
            }
            sb.AppendLine();

            sb.AppendLine($"## Problemas encontrados ({order.Count})");
            if (order.Count == 0)
                sb.AppendLine("Ninguno. 🎉");
            var kinds = new List<string>();
            foreach (var f in order) if (!kinds.Contains(f.kind)) kinds.Add(f.kind);
            foreach (var kind in kinds)
            {
                sb.AppendLine();
                sb.AppendLine($"### {kind}");
                foreach (var f in order)
                {
                    if (f.kind != kind) continue;
                    sb.AppendLine($"- **{f.message}**{(f.count > 1 ? $" ×{f.count}" : "")}");
                    sb.AppendLine($"  - A los {Clock(f.time)}, en {Round(f.position)}, objetivo «{f.objective}»");
                    if (!string.IsNullOrEmpty(f.detail))
                        sb.AppendLine("  - `" + f.detail.Replace("\n", " ⏎ ").Replace("`", "'") + "`");
                    if (f.screenshot != null)
                        sb.AppendLine($"  - Captura: ![{f.screenshot}]({f.screenshot})");
                }
            }
            sb.AppendLine();
            sb.AppendLine("## Cronología");
            foreach (var line in timeline) sb.AppendLine("- " + line);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ helpers
        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
        static string Round(Vector3 p) => string.Format(CultureInfo.InvariantCulture, "({0:0}, {1:0}, {2:0})", p.x, p.y, p.z);
        static string Clock(float seconds) => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";
        static string FirstLine(string s) { int i = s.IndexOf('\n'); return (i < 0 ? s : s.Substring(0, i)).Trim(); }
        static string FirstLines(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var lines = s.Split('\n');
            return string.Join("\n", lines, 0, Mathf.Min(n, lines.Length)).Trim();
        }
        static string Hierarchy(Transform t) => t.parent == null ? t.name : Hierarchy(t.parent) + "/" + t.name;
    }
}
