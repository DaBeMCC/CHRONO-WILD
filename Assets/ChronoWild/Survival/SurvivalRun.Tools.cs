using System.Collections;
using System.Collections.Generic;
using ChronoWild.Prototype;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChronoWild.Survival
{
    // Hand-made tools and weapons: crafted in the backpack, selected with 1-4 (F holsters),
    // swung with the left mouse button. Axes fell conifers; every tool hurts creatures.
    public sealed partial class SurvivalRun
    {
        internal enum Tool { None, Axe, StoneAxe, Spear, Club, Torch, Bow, Arrows }

        internal readonly struct ToolRecipe
        {
            public readonly Tool Tool, Requires;
            public readonly string Name, Description, Preview;
            public readonly int Wood, Stone, Fiber;

            public ToolRecipe(Tool tool, string name, string description, string preview, int wood, int stone, int fiber, Tool requires = Tool.None)
            {
                Tool = tool;
                Name = name;
                Description = description;
                Preview = preview;
                Wood = wood;
                Stone = stone;
                Fiber = fiber;
                Requires = requires;
            }
        }

        internal static readonly ToolRecipe[] ToolRecipes =
        {
            new ToolRecipe(Tool.Axe, "Hacha de campo", "Tala coníferas en 4 golpes. Tecla 1.", "axe", 2, 2, 1),
            new ToolRecipe(Tool.StoneAxe, "Hacha reforzada", "Mejora tu hacha: tala en 2 golpes y pega más fuerte. Tecla 1.", "stoneaxe", 1, 2, 2, Tool.Axe),
            new ToolRecipe(Tool.Spear, "Lanza", "Mucho alcance. Clic: estocada · clic derecho: lanzarla (luego recógela con E). Tecla 2.", "spear", 2, 1, 2),
            new ToolRecipe(Tool.Club, "Garrote", "Golpe pesado que hace retroceder a los raptores. Tecla 3.", "club", 2, 2, 1),
            new ToolRecipe(Tool.Torch, "Antorcha", "Alumbra 4 minutos y los raptores no se acercan. Tecla 4.", "torch", 1, 0, 2),
            new ToolRecipe(Tool.Bow, "Arco", "Caza a distancia: mantén clic para tensar y suelta. Cuanto más tenses, más lejos y más daño. Tecla 5.", "bow", 3, 0, 3),
            new ToolRecipe(Tool.Arrows, "Flechas (x5)", "Cinco flechas con punta de piedra para el arco. Las que fallan se pueden recoger, si no se rompen.", "arrows", 1, 1, 1, Tool.Bow),
        };

        const float SwingDuration = .66f;
        const float Contact = .44f;
        const float TorchDuration = 240f;

        [SerializeField] Material freshWoodMaterial;
        [SerializeField] GameObject stoneAxePrefab, spearPrefab, clubPrefab, torchPrefab;

        readonly HashSet<Tool> owned = new HashSet<Tool>();
        readonly List<Vector3> felledTrees = new List<Vector3>();
        Tool equipped, lastEquipped = Tool.Axe;
        Transform held;
        Tool heldKind;
        Light torchLight;
        float torchFuel;
        float swingAt = float.NegativeInfinity, equipBlend;
        bool strikePending, solidContact;
        float bufferedUntil = float.NegativeInfinity;

        internal bool HasAxe => owned.Contains(Tool.Axe) || owned.Contains(Tool.StoneAxe);
        internal Tool Equipped => equipped;
        internal float TorchFuel => torchFuel;
        internal bool Owns(Tool tool) => owned.Contains(tool) || tool == Tool.Axe && owned.Contains(Tool.StoneAxe);

        static int TreePower(Tool t) => t == Tool.Axe ? 1 : t == Tool.StoneAxe ? 2 : 0;
        static int Damage(Tool t) => t switch { Tool.Axe => 2, Tool.StoneAxe => 3, Tool.Spear => 3, Tool.Club => 4, _ => 1 };
        static float Reach(Tool t) => t switch { Tool.Spear => 3.7f, Tool.Club => 2.6f, Tool.Torch => 2.4f, _ => 3.0f };
        static float SwingCost(Tool t) => t == Tool.Club ? .13f : t == Tool.Spear ? .08f : .10f;
        internal static string ToolName(Tool t) => t switch
        {
            Tool.Axe => "Hacha", Tool.StoneAxe => "Hacha reforzada", Tool.Spear => "Lanza",
            Tool.Club => "Garrote", Tool.Torch => "Antorcha", Tool.Bow => "Arco", Tool.Arrows => "Flechas", _ => ""
        };

        internal bool CanCraft(ToolRecipe r) =>
            !owned.Contains(r.Tool) && (r.Requires == Tool.None || owned.Contains(r.Requires)) &&
            Count(Supply.Wood) >= r.Wood && Count(Supply.Stone) >= r.Stone && Count(Supply.Fiber) >= r.Fiber;

        internal void Craft(ToolRecipe r)
        {
            if (states.State != Core.GameState.Backpack || !CanCraft(r))
                return;
            inventory[(int)Supply.Wood] -= r.Wood;
            inventory[(int)Supply.Stone] -= r.Stone;
            inventory[(int)Supply.Fiber] -= r.Fiber;
            if (r.Tool == Tool.Arrows)
            {
                arrows += ArrowsPerCraft;
                SurvivalSounds.Play(Cue.Finish, .22f, pitch: 1.3f);
                Notify($"+{ArrowsPerCraft} flechas ({arrows}) · equipa el arco con la tecla 5");
                return;
            }
            if (r.Tool == Tool.StoneAxe)
                owned.Remove(Tool.Axe);
            owned.Add(r.Tool);
            if (r.Tool == Tool.Torch)
                torchFuel = TorchDuration;
            Equip(r.Tool);
            SurvivalSounds.Play(Cue.Finish, .28f);
            Notify($"{r.Name} lista · {ToolKeys()}");
        }

        void Equip(Tool tool)
        {
            if (tool == Tool.Axe && owned.Contains(Tool.StoneAxe))
                tool = Tool.StoneAxe;
            bufferedUntil = float.NegativeInfinity;
            strikePending = false;
            equipped = tool;
            if (tool != Tool.None)
                lastEquipped = tool;
        }

        internal string ToolKeys()
        {
            var keys = new List<string>();
            if (HasAxe) keys.Add("1 " + ToolName(owned.Contains(Tool.StoneAxe) ? Tool.StoneAxe : Tool.Axe));
            if (owned.Contains(Tool.Spear)) keys.Add("2 Lanza");
            if (owned.Contains(Tool.Club)) keys.Add("3 Garrote");
            if (owned.Contains(Tool.Torch)) keys.Add($"4 Antorcha {Mathf.CeilToInt(torchFuel)}s");
            if (owned.Contains(Tool.Bow)) keys.Add($"5 Arco ({arrows} flechas)");
            if (keys.Count > 0) keys.Add("F guardar");
            return string.Join("   ", keys);
        }

        void UpdateTools(Transform eye, Vector3 origin, bool active)
        {
            var keyboard = Keyboard.current;
            if (active && keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame) TrySelect(Tool.Axe);
                if (keyboard.digit2Key.wasPressedThisFrame) TrySelect(Tool.Spear);
                if (keyboard.digit3Key.wasPressedThisFrame) TrySelect(Tool.Club);
                if (keyboard.digit4Key.wasPressedThisFrame) TrySelect(Tool.Torch);
                if (keyboard.digit5Key.wasPressedThisFrame) TrySelect(Tool.Bow);
                if (keyboard.fKey.wasPressedThisFrame)
                    Equip(equipped != Tool.None ? Tool.None : Owns(lastEquipped) ? lastEquipped : FirstOwned());
            }

            bool ready = active && equipped != Tool.None && !blueprint.HasValue && carriedLogs == 0;
            bool show = ready && (thirdPerson == null || !thirdPerson.ThirdPerson);
            if (held != null && heldKind != equipped)
            {
                Destroy(held.gameObject);
                held = null;
                torchLight = null;
            }
            if (show && held == null && eye != null)
                CreateHeld(eye, equipped);
            if (held != null)
            {
                AnimateHeld(show, active);
                if (heldKind == Tool.Bow) UpdateBowPose();
            }
            TorchLit = ready && equipped == Tool.Torch;
            if (torchLight != null)
                torchLight.enabled = TorchLit;

            if (!ready)
            {
                strikePending = false;
                bufferedUntil = float.NegativeInfinity;
            }
            if (!active || blueprint.HasValue || eye == null)
                return;

            // Ranged: the bow has its own draw-and-release; the spear can be thrown with right click.
            if (equipped == Tool.Bow)
            {
                UpdateBow(eye, origin, ready);
                return;
            }
            if (equipped == Tool.Spear && ready && Mouse.current?.rightButton.wasPressedThisFrame == true && Time.time - swingAt > SwingDuration)
            {
                ThrowSpear(eye, origin);
                return;
            }

            float reach = Reach(equipped == Tool.None ? Tool.Axe : equipped);
            Component target = null;
            bool aimed = Physics.Raycast(origin, eye.forward, out var hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (aimed)
                target = (Component)FellableTree.For(hit.collider) ??
                         (Component)hit.collider.GetComponentInParent<Dryosaur>() ??
                         hit.collider.GetComponentInParent<DinoAI>();

            if (target is FellableTree aimedTree && !aimedTree.Falling && hit.distance < 3.45f)
                Hint = ready && TreePower(equipped) > 0
                    ? $"Clic · Talar árbol ({Mathf.CeilToInt(aimedTree.Remaining / (float)TreePower(equipped))} golpes)"
                    : HasAxe ? "1 · Saca el hacha para talar" : "P · Fabrica un hacha para talar";

            if (strikePending && Time.time - swingAt >= SwingDuration * Contact)
            {
                strikePending = false;
                Strike(target, hit, eye.forward, origin);
            }

            if (ready && Mouse.current?.leftButton.wasPressedThisFrame == true)
                bufferedUntil = Time.time + .14f;
            if (!ready || Time.time > bufferedUntil || Time.time - swingAt < SwingDuration + .04f)
                return;
            bufferedUntil = float.NegativeInfinity;
            if (Stamina < SwingCost(equipped) + .01f)
            {
                Notify("Necesitas recuperar resistencia.");
                return;
            }
            SurvivalSounds.Play(Cue.Swing, .25f);
            solidContact = false;
            swingAt = Time.time;
            strikePending = true;
        }

        Tool FirstOwned()
        {
            foreach (var t in new[] { Tool.StoneAxe, Tool.Axe, Tool.Spear, Tool.Club, Tool.Torch, Tool.Bow })
                if (owned.Contains(t))
                    return t;
            return Tool.None;
        }

        void TrySelect(Tool tool)
        {
            if (!Owns(tool))
            {
                Notify($"No tienes {ToolName(tool).ToLowerInvariant()} · fabrícala en la mochila (P)");
                return;
            }
            Equip(equipped == tool || (tool == Tool.Axe && equipped == Tool.StoneAxe) ? Tool.None : tool);
        }

        void Strike(Component target, RaycastHit hit, Vector3 direction, Vector3 origin)
        {
            Stamina = Mathf.Max(0, Stamina - SwingCost(equipped));
            Energy = Mathf.Max(0, Energy - .006f);
            switch (target)
            {
                case FellableTree tree when TreePower(equipped) > 0:
                    if (tree.Strike(direction, (ground, heading, radius) => CreateFelledWood(ground, heading, radius, tree.logYield), TreePower(equipped)))
                    {
                        solidContact = true;
                        ChronoWild.Health.CameraShake.Main?.Kick(direction, .28f, .2f);
                        Game.SurvivalDirector.Instance?.HearWork(tree.Falling ? 8f : 3f);
                        SurvivalSounds.Play(Cue.Chop, .7f, hit.point, 1f + .025f * tree.Remaining);
                        Notify(tree.Falling ? "¡Cuidado, cae el árbol!" : "Golpe en el tronco");
                        if (!tree.Falling)
                            tree.Wound(hit.point, direction, freshWoodMaterial);
                        StartCoroutine(WoodChips(hit.point, hit.normal));
                    }
                    break;
                case Dryosaur dino:
                    SurvivalSounds.Play(Cue.Impact, .7f, hit.point);
                    solidContact = true;
                    ChronoWild.Health.CameraShake.Main?.Kick(direction, .4f, .22f);
                    dino.TakeHit(Damage(equipped), origin);
                    Game.HitReaction.Play(dino.transform, hit.point, direction, dino.IsDead, true);
                    Notify(dino.IsDead ? "Cazaste un dryosaurio · recoge la carne" : "¡Le diste!");
                    break;
                case DinoAI raptor:
                    SurvivalSounds.Play(Cue.Impact, .7f, hit.point);
                    solidContact = true;
                    ChronoWild.Health.CameraShake.Main?.Kick(direction, .4f, .22f);
                    raptor.TakeHit(Damage(equipped), origin);
                    Game.HitReaction.Play(raptor.transform, hit.point, direction, raptor.IsDead, false);
                    if (raptor.IsDead)
                        Notify("Abatiste al raptor.");
                    break;
            }
        }

        void CreateHeld(Transform eye, Tool tool)
        {
            heldKind = tool;
            var prefab = tool switch
            {
                Tool.StoneAxe => stoneAxePrefab, Tool.Spear => spearPrefab, Tool.Club => clubPrefab, Tool.Torch => torchPrefab, _ => null
            };
            if (tool == Tool.Bow)
            {
                CreateBow(eye);
            }
            else if (prefab == null)
            {
                CreateAxe(eye);
            }
            else
            {
                held = new GameObject(ToolName(tool)).transform;
                held.SetParent(eye, false);
                var model = Instantiate(prefab, held, false).transform;
                foreach (var c in model.GetComponentsInChildren<Collider>())
                    Destroy(c);
                // Models: grip at the origin, pointing up. Shift so the hand holds it a little up the shaft.
                model.localPosition = tool == Tool.Spear ? Vector3.down * .55f : Vector3.down * .12f;
            }
            if (tool == Tool.Torch)
            {
                torchLight = new GameObject("Luz de antorcha").AddComponent<Light>();
                torchLight.transform.SetParent(held, false);
                torchLight.transform.localPosition = Vector3.up * .62f;
                torchLight.type = LightType.Point;
                torchLight.range = 11f;
                torchLight.intensity = 2.4f;
                torchLight.color = new Color(1, .58f, .26f);
                torchLight.shadows = LightShadows.None;
                AddFlame(held, Vector3.up * .58f, .7f);
            }
            foreach (var renderer in held.GetComponentsInChildren<Renderer>())
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void AnimateHeld(bool show, bool active)
        {
            equipBlend = active ? Mathf.MoveTowards(equipBlend, show ? 1f : 0f, Time.deltaTime * 5.4f) : 0;
            held.gameObject.SetActive(equipBlend > 0f);
            if (equipBlend <= 0f)
                return;

            float t = Mathf.Clamp01((Time.time - swingAt) / SwingDuration);
            bool spear = heldKind == Tool.Spear;
            var neutral = spear ? new Vector3(.27f, -.32f, .5f) : new Vector3(.31f, -.30f, .67f);
            var windup = spear ? new Vector3(.3f, -.27f, .32f) : new Vector3(.42f, -.12f, .57f);
            var impact = spear ? new Vector3(.12f, -.24f, 1.05f) : new Vector3(.025f, -.16f, .83f);
            var recoil = spear ? new Vector3(.2f, -.3f, .7f) : new Vector3(.13f, -.23f, .71f);
            var idleRotation = spear ? Quaternion.Euler(78, -6, 0) : Quaternion.Euler(-12, -23, -25);
            var backRotation = spear ? Quaternion.Euler(80, -4, 0) : Quaternion.Euler(-48, 22, -62);
            var hitRotation = spear ? Quaternion.Euler(86, -2, 0) : Quaternion.Euler(51, -57, 17);
            var recoilRotation = spear ? Quaternion.Euler(82, -5, 0) : Quaternion.Euler(30, -39, 5);
            if (heldKind == Tool.Torch)
            {
                idleRotation = backRotation = Quaternion.Euler(-8, -12, -14);
                neutral = windup = new Vector3(.3f, -.36f, .58f);
            }

            Vector3 position;
            Quaternion rotation;
            if (t < .28f)
            {
                float p = Mathf.SmoothStep(0, 1, t / .28f);
                position = Vector3.Lerp(neutral, windup, p);
                rotation = Quaternion.Slerp(idleRotation, backRotation, p);
            }
            else if (t < Contact)
            {
                float p = Mathf.InverseLerp(.28f, Contact, t);
                p *= p;
                position = Vector3.Lerp(windup, impact, p);
                rotation = Quaternion.Slerp(backRotation, hitRotation, p);
            }
            else if (t < .61f)
            {
                float p = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Contact, .61f, t));
                position = Vector3.Lerp(impact, recoil, p);
                rotation = Quaternion.Slerp(hitRotation, recoilRotation, p);
            }
            else
            {
                float p = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.61f, 1, t));
                position = Vector3.Lerp(recoil, neutral, p);
                rotation = Quaternion.Slerp(recoilRotation, idleRotation, p);
                position.x += Mathf.Sin(Time.time * 2.6f) * .008f * p;
                position.y += (Mathf.Sin(Time.time * 3f) * .008f +
                    Mathf.Sin(movement.DistanceTravelled * 4.4f) * (movement.IsRunning ? .018f : .008f)) * p;
            }

            if (heldKind == Tool.Axe || heldKind == Tool.StoneAxe || heldKind == Tool.Club)
                ChopPose(t, out position, out rotation);
            if (heldKind == Tool.Bow)
            {
                // Held upright on the left; drawn, it comes to the centre of the view to aim.
                float aim = drawing ? Mathf.SmoothStep(0, 1, bowDraw / .25f) : 0;
                position = Vector3.Lerp(new Vector3(-.22f, -.2f, .62f), new Vector3(-.04f, -.07f, .5f), aim);
                position.y += Mathf.Sin(movement.DistanceTravelled * 4.4f) * (movement.IsRunning ? .016f : .006f) * (1 - aim);
                rotation = Quaternion.Slerp(Quaternion.Euler(4, 8, 14), Quaternion.Euler(0, 0, 6), aim);
            }
            float equippedBlend = Mathf.SmoothStep(0, 1, equipBlend);
            held.localPosition = position + Vector3.down * (.35f * (1 - equippedBlend));
            held.localRotation = Quaternion.Slerp(Quaternion.Euler(20, -20, -47), rotation, equippedBlend);
        }

        /// <summary>
        /// A chop built from poses defined by where the haft points and where the cutting edge faces,
        /// so the swing follows a natural arc without wrist twists: lift over the right shoulder,
        /// accelerate down across the body edge-first, bite into wood (short rebound) or carry
        /// through on a miss, then settle back. Camera space: x right, y up, z forward.
        /// </summary>
        void ChopPose(float t, out Vector3 position, out Quaternion rotation)
        {
            // The procedural axe has its edge on local -X; the Blender-built tools on +X (mirrored on export).
            // LookRotation(forward, up) sends local +X to up x forward, so forward = edgeSign*edge x haft
            // puts the cutting edge exactly on `edge`.
            float edgeSign = heldKind == Tool.Axe ? -1f : 1f;
            Quaternion Pose(Vector3 haft, Vector3 edge) =>
                Quaternion.LookRotation(Vector3.Cross(edge * edgeSign, haft).normalized, haft.normalized);

            // Ready: held at the right, head up, edge facing forward.
            var idlePos = new Vector3(.30f, -.36f, .56f);
            var idleRot = Pose(new Vector3(-.12f, .93f, .34f), new Vector3(-.25f, .3f, .92f));
            // Wind-up: drawn back over the right shoulder, head behind, edge leading.
            var liftPos = new Vector3(.38f, -.2f, .5f);
            var liftRot = Pose(new Vector3(.38f, .86f, -.22f), new Vector3(-.62f, .22f, .75f));
            // Contact: a diagonal swing from the upper right; edge biting straight ahead.
            var hitPos = new Vector3(.40f, -.4f, .62f);
            var hitRot = Pose(new Vector3(-.8f, .45f, .38f), new Vector3(.3f, -.2f, .93f));
            // Miss: the head keeps going left and around.
            var throughPos = new Vector3(.22f, -.46f, .54f);
            var throughRot = Pose(new Vector3(-.78f, -.32f, .52f), new Vector3(-.3f, -.75f, -.6f));
            // Halfway through the strike the haft points up and forward, edge leading down and left.
            var midRot = Pose(new Vector3(-.2f, .75f, .6f), new Vector3(-.4f, -.6f, .7f));

            // Gentle idle sway and walk bob, faded out during the swing.
            float idleWeight = t <= 0f || t >= 1f ? 1f : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.75f, 1f, t));
            Vector3 bob = new Vector3(Mathf.Sin(Time.time * 1.7f) * .006f,
                Mathf.Sin(Time.time * 2.3f) * .006f + Mathf.Sin(movement.DistanceTravelled * 4.4f) * (movement.IsRunning ? .016f : .007f), 0) * idleWeight;

            const float lift = .30f, strike = Contact; // Contact = .44
            if (t < lift)
            {
                // Anticipation: ease out into the raised pose, slight overshoot back.
                float p = 1f - Mathf.Pow(1f - t / lift, 3f);
                position = Vector3.Lerp(idlePos, liftPos, p) + new Vector3(0, .02f, -.02f) * Mathf.Sin(p * Mathf.PI);
                rotation = Quaternion.Slerp(idleRot, liftRot, p);
            }
            else if (t < strike)
            {
                // The strike accelerates (ease in) along an arc bowed up and out.
                float p = Mathf.InverseLerp(lift, strike, t);
                p = p * p * p;
                Vector3 mid = (liftPos + hitPos) * .5f + new Vector3(.04f, .06f, .06f);
                position = Bezier(liftPos, mid, hitPos, p);
                rotation = p < .5f ? Quaternion.Slerp(liftRot, midRot, p * 2f) : Quaternion.Slerp(midRot, hitRot, p * 2f - 1f);
            }
            else if (solidContact)
            {
                // Bite: hold for a beat (hit-stop), rebound a little, then recover.
                float p = Mathf.InverseLerp(strike, 1f, t);
                float hold = Mathf.InverseLerp(0f, .12f, p);
                float rebound = Mathf.Sin(Mathf.Clamp01(Mathf.InverseLerp(.12f, .35f, p)) * Mathf.PI) * .035f;
                float back = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.3f, 1f, p));
                position = Vector3.Lerp(hitPos + new Vector3(.01f, .015f, -.03f) * rebound / .035f * (hold >= 1 ? 1 : 0), idlePos, back);
                rotation = Quaternion.Slerp(hitRot * Quaternion.Euler(-6f * rebound / .035f, 0, 0), idleRot, back);
            }
            else
            {
                // Miss: momentum carries through low across the body, then a slower return.
                float p = Mathf.InverseLerp(strike, 1f, t);
                float through = Mathf.Sin(Mathf.Clamp01(p / .4f) * Mathf.PI * .5f);
                float back = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.35f, 1f, p));
                position = Vector3.Lerp(Vector3.Lerp(hitPos, throughPos, through), idlePos, back);
                rotation = Quaternion.Slerp(Quaternion.Slerp(hitRot, throughRot, through), idleRot, back);
            }
            position += bob;
        }

        static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t) =>
            Vector3.Lerp(Vector3.Lerp(a, b, t), Vector3.Lerp(b, c, t), t);

        void UpdateTorch(float dt)
        {
            if (!owned.Contains(Tool.Torch))
                return;
            // Fuel burns only while the torch is out.
            if (equipped == Tool.Torch && carriedLogs == 0)
                torchFuel -= dt;
            if (torchFuel > 0)
                return;
            owned.Remove(Tool.Torch);
            if (equipped == Tool.Torch)
                Equip(Tool.None);
            Notify("La antorcha se apagó.");
        }

        void CreateAxe(Transform eye)
        {
            held = new GameObject("Hacha de campo").transform;
            held.SetParent(eye, false);
            var handle = Shape(held, PrimitiveType.Cylinder, Vector3.zero, new Vector3(.047f, .29f, .044f),
                Quaternion.Euler(0, 0, -8), woodMaterial);
            handle.GetComponent<Collider>().enabled = false;
            for (int i = 0; i < 4; i++)
            {
                var wrap = Shape(held, PrimitiveType.Cylinder, new Vector3(.019f, .152f + i * .018f, 0),
                    new Vector3(.088f, .009f, .079f), Quaternion.Euler(i % 2 == 0 ? -16 : 15, 0, -8), fiberMaterial);
                wrap.GetComponent<Collider>().enabled = false;
            }

            Vector2[] blade = { new Vector2(-.18f,.135f), new Vector2(-.19f,.215f), new Vector2(-.153f,.292f),
                new Vector2(-.052f,.258f), new Vector2(.076f,.211f), new Vector2(.053f,.151f) };
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var indices = new List<int>();
            for (int side = -1; side <= 1; side += 2)
            {
                int offset = vertices.Count;
                foreach (var p in blade)
                {
                    vertices.Add(new Vector3(p.x, p.y, side * (p.x < -.14f ? .008f : .039f)));
                    uv.Add(p * 3.5f + Vector2.one * .5f);
                }
                for (int i = 1; i < blade.Length - 1; i++)
                {
                    indices.Add(offset);
                    indices.Add(offset + (side > 0 ? i + 1 : i));
                    indices.Add(offset + (side > 0 ? i : i + 1));
                }
            }
            for (int i = 0; i < blade.Length; i++)
            {
                int next = (i + 1) % blade.Length;
                indices.Add(i); indices.Add(next); indices.Add(i + blade.Length);
                indices.Add(next); indices.Add(next + blade.Length); indices.Add(i + blade.Length);
            }
            CampMesh(held, "Cabeza de piedra tallada", vertices, uv, indices, stoneMaterial);
        }

        IEnumerator WoodChips(Vector3 point, Vector3 normal)
        {
            var cluster = new GameObject("Astillas");
            cluster.transform.position = point;
            for (int i = 0; i < 5; i++)
            {
                var chip = Shape(cluster.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(.021f,.065f,.025f),
                    Random.rotation, freshWoodMaterial);
                chip.GetComponent<Collider>().enabled = false;
                var body = chip.AddComponent<Rigidbody>();
                body.linearVelocity = normal * Random.Range(.45f, 1.5f) + Random.insideUnitSphere + Vector3.up * 1.1f;
                body.angularVelocity = Random.insideUnitSphere * 8;
            }
            yield return new WaitForSeconds(.64f);
            Destroy(cluster);
        }

        /// <summary>A felled tree leaves a stump and its logs to carry (two at a time).</summary>
        void CreateFelledWood(Vector3 ground, Vector3 heading, float radius, int logs = 3)
        {
            felledTrees.Add(ground);
            CreateStump(ground, radius);
            Vector3 side = Vector3.Cross(Vector3.up, heading);
            float yaw = Quaternion.LookRotation(heading).eulerAngles.y - 90f;
            for (int i = 0; i < logs; i++)
                SpawnWorldLog(ground + heading * (2.4f + i * 3.1f) + side * ((i % 2 == 0 ? -1 : 1) * .45f), yaw + Random.Range(-8f, 8f));
        }

        void CreateStump(Vector3 ground, float radius)
        {
            if (stumpPrefab != null)
            {
                var stump = Instantiate(stumpPrefab, ground, Quaternion.Euler(0, Random.Range(0, 360f), 0));
                stump.name = "Tocón";
                stump.transform.localScale = new Vector3(radius * 2.6f, radius * 2.2f, radius * 2.6f);
                stump.AddComponent<CapsuleCollider>().radius = .35f;
            }
            else
            {
                var stump = new GameObject("Tocón").transform;
                stump.position = ground;
                Shape(stump, PrimitiveType.Cylinder, Vector3.up * .2f, new Vector3(radius * 2.15f, .2f, radius * 2.15f), Quaternion.identity, woodMaterial);
            }
        }
    }
}
