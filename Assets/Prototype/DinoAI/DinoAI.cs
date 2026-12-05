using UnityEngine;
using ChronoWild.Health;
using ChronoWild.Survival;

namespace ChronoWild.Prototype
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class DinoAI : MonoBehaviour
    {
        public enum DinoState { Patrol, Rest, Alert, Chase, HitRecovery, Bite }

        [Header("Target")]
        [Tooltip("Target used by detection and pursuit. Assign the scene player's Transform.")]
        public Transform target;
        [Tooltip("Optional: the prototype player (only in the DinoAI test scene).")]
        public PrototypePlayer player;
        public DinoState state = DinoState.Patrol;
        public Animator animator;

        [Header("Raptor presentation")]
        [SerializeField, Range(-180f, 180f)] float modelYawOffset = 180f;
        [SerializeField, Min(0f)] float rotationDegreesPerSecond = 360f;
        [SerializeField, Min(0.1f)] float chaseAnimationSpeed = 1.4f;
        [SerializeField, Min(0.1f)] float normalAnimationSpeed = 1f;
        [SerializeField, Min(0f)] float animationBlendSeconds = 0.15f;

        [Header("Movement")]
        [Min(0f)] public float patrolSpeed = 1.8f;
        [Min(0f)] public float chaseSpeed = 6.2f;
        public Vector2 patrolTravelSeconds = new Vector2(3f, 6f);
        public Vector2 patrolRestSeconds = new Vector2(3f, 6f);
        public Vector2 turnAngleDegrees = new Vector2(20f, 180f);

        [Header("Detection (Unity metres)")]
        [Min(0f)] public float mediumRange = 24f;
        [Min(0f)] public float closeRange = 12f;
        [Min(0f)] public float escapeRange = 10f;
        [Min(0f)] public float alertSeconds = 3f;
        [Min(0f)] public float escapeSeconds = 5f;
        [Min(0f)] public float hitRange = 1.4f;
        [Min(0f)] public float hitRecoverySeconds = 2f;

        [Header("Combat")]
        [Tooltip("Hit points against the player's weapons (axe 2, spear 3, club 4).")]
        [Min(1)] public int health = 14;
        [Tooltip("Raw meat portions left behind when it dies.")]
        [Min(0)] public int meatPortions = 3;
        [Tooltip("Damage per bite to the player.")]
        [Min(1)] public int attackDamage = PlayerHealth.AttackDamage;
        [Tooltip("Keeps out of a campfire's light, and won't attack a player standing by one.")]
        public bool fearsFire = true;
        [Min(0f)] public float fireFearRadius = 12f;
        [Tooltip("Cause of death shown when its bite kills the player.")]
        public string killMessage = "Te atrapó un raptor";
        [Tooltip("A lit torch keeps it at least this far from the player.")]
        [Min(0f)] public float torchFearRange = 4.5f;
        public bool IsDead { get; private set; }

        [Header("Territory")]
        [Tooltip("The raptor patrols within this radius of where it starts and gives up a chase far beyond it (0 = anywhere).")]
        [Min(0f)] public float territoryRadius = 0f;
        [Tooltip("Ground lower than this world height is treated as water and avoided.")]
        public float waterLevel = float.NegativeInfinity;

        static readonly System.Collections.Generic.List<DinoAI> active = new();
        bool apex;
        void OnEnable() => active.Add(this);
        void OnDisable() => active.Remove(this);

        Vector3 Approach(Vector3 toPlayer, float distance)
        {
            Vector3 forward = toPlayer.normalized;
            if (apex || distance < hitRange * 2f) return forward;
            foreach (var other in active)
            {
                if (other == this || other.apex || other.IsDead || other.target != target || other.state != DinoState.Chase) continue;
                Vector3 separation = Flat(transform.position - other.transform.position);
                if (separation.sqrMagnitude > 64f) continue;
                Vector3 side = Vector3.Cross(Vector3.up, forward);
                float sign = Vector3.Dot(side, separation);
                if (Mathf.Abs(sign) < .05f) sign = active.IndexOf(this) < active.IndexOf(other) ? -1f : 1f;
                return (forward + side * Mathf.Sign(sign) * .75f).normalized;
            }
            return forward;
        }

        CharacterController controller;
        Vector3 patrolDirection;
        float stateElapsed;
        float stateDuration;
        float escapeElapsed;
        bool biteResolved;
        const float BiteContact = .32f;
        const float BiteDuration = .75f;
        float verticalVelocity;
        string currentAnimation;
        PlayerHealth targetHealth;
        Vector3 home;

        // Procedural layer on top of the clips: momentum, stride-matched playback, leaning into
        // turns, following the slope, head tracking the prey and the tail trailing the turn.
        [Header("Motion polish")]
        [SerializeField, Min(0.1f)] float acceleration = 9f;
        [SerializeField, Min(0.1f)] float deceleration = 14f;
        [SerializeField, Range(0f, 25f)] float maxLean = 12f;
        [SerializeField, Range(0f, 90f)] float headTurnLimit = 65f;
        float currentSpeed, lastYaw, yawRate, lean, slope, lookWeight;
        Transform[] neckChain, tailChain;
        Transform chest, jaw, lowerJaw;
        Vector3 chestRest;
        Quaternion jawRest, lowerJawRest;

        public float StateElapsed => stateElapsed;
        public float EscapeElapsed => escapeElapsed;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            apex = GetComponent<ChronoWild.Game.ApexPredator>() != null;
            if (animator == null) animator = GetComponentInChildren<Animator>();
            ApplyModelOrientation();
            if (target == null && player != null) target = player.transform;
            if (target != null) targetHealth = target.GetComponentInParent<PlayerHealth>();
            home = transform.position;
            patrolDirection = transform.forward;
            stateDuration = Random.Range(patrolTravelSeconds.x, patrolTravelSeconds.y);
            lastYaw = transform.eulerAngles.y;
            if (animator != null)
            {
                if (!animator.TryGetComponent<RaptorAnimationEvents>(out _))
                    animator.gameObject.AddComponent<RaptorAnimationEvents>();
                // Raptor rig (Neck_1, Tail_1...) or the T-Rex rig (Neck, Tail1...).
                neckChain = FindBones(animator.transform, "Neck_1", "Neck_2", "Neck_3", "Neck", "Head");
                var torso = FindBones(animator.transform, "Spine_2", "Torso");
                if (torso.Length > 0) { chest = torso[0]; chestRest = chest.localScale; }
                var mandible = FindBones(animator.transform, "Jaw_1");
                if (mandible.Length > 0) { jaw = mandible[0]; jawRest = jaw.localRotation; }
                var distal = FindBones(animator.transform, "Jaw_2");
                if (distal.Length > 0) { lowerJaw = distal[0]; lowerJawRest = lowerJaw.localRotation; }
                tailChain = FindBones(animator.transform, "Tail_1", "Tail_2", "Tail_3", "Tail_4", "Tail_5", "Tail_6", "Tail_7", "Tail_8",
                    "Tail1", "Tail2", "Tail3", "Tail4", "Tail5");
            }
        }

        static Transform[] FindBones(Transform root, params string[] names)
        {
            var found = new System.Collections.Generic.List<Transform>();
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var n in names)
                foreach (var t in all)
                    if (t.name == n) { found.Add(t); break; }
            return found.ToArray();
        }

        void Update()
        {
            if (target == null || IsDead) return;
            if (targetHealth == null) targetHealth = target.GetComponentInParent<PlayerHealth>();
            float dt = Time.deltaTime;
            stateElapsed += dt;
            Vector3 toPlayer = target.position - transform.position;
            toPlayer.y = 0f;
            float distance = toPlayer.magnitude;

            // A dead player, or one far outside the territory, is left alone.
            bool targetGone = (targetHealth != null && targetHealth.IsDead) ||
                (territoryRadius > 0f && Flat(target.position - home).magnitude > territoryRadius * 1.6f);
            if (targetGone)
            {
                if (state == DinoState.Chase || state == DinoState.Alert || state == DinoState.HitRecovery || state == DinoState.Bite)
                    Enter(DinoState.Rest);
                distance = float.MaxValue;
            }

            if (state == DinoState.Patrol || state == DinoState.Rest || state == DinoState.Alert)
            {
                if (distance <= closeRange)
                    Enter(DinoState.Chase);
                else if (distance <= mediumRange)
                {
                    if (state != DinoState.Alert) Enter(DinoState.Alert);
                    else if (stateElapsed >= alertSeconds) Enter(DinoState.Chase);
                }
                else if (state == DinoState.Alert)
                    Enter(DinoState.Rest);
            }

            if (state == DinoState.Chase || state == DinoState.HitRecovery)
            {
                escapeElapsed = distance > escapeRange ? escapeElapsed + dt : 0f;
                if (escapeElapsed >= escapeSeconds) Enter(DinoState.Rest);
            }

            Vector3 direction = Vector3.zero;
            float speed = 0f;
            switch (state)
            {
                case DinoState.Patrol:
                    if (fearsFire && SurvivalRun.NearFire(transform.position, fireFearRadius, out var campfire))
                        patrolDirection = Flat(transform.position - campfire).normalized;
                    // Wandering out of its territory or toward the water: head back home.
                    if ((territoryRadius > 0f && Flat(transform.position - home).magnitude > territoryRadius) ||
                        IsWater(transform.position + patrolDirection * 3f))
                        patrolDirection = Flat(home - transform.position).normalized;
                    direction = patrolDirection;
                    speed = patrolSpeed;
                    if (stateElapsed >= stateDuration) Enter(DinoState.Rest);
                    break;
                case DinoState.Rest:
                    if (stateElapsed >= stateDuration)
                    {
                        float turn = Random.Range(turnAngleDegrees.x, turnAngleDegrees.y);
                        if (Random.value < 0.5f) turn = -turn;
                        patrolDirection = Quaternion.Euler(0f, turn, 0f) * patrolDirection;
                        Enter(DinoState.Patrol);
                    }
                    break;
                case DinoState.Alert:
                    direction = toPlayer.normalized;
                    break;
                case DinoState.Chase:
                    // The prey is by a campfire: stay outside the firelight and watch from there.
                    if (fearsFire && SurvivalRun.NearFire(target.position, fireFearRadius + 2f, out var fire))
                    {
                        Vector3 fromFire = Flat(transform.position - fire);
                        if (fromFire.magnitude < fireFearRadius + 5f)
                        {
                            direction = fromFire.normalized;
                            speed = patrolSpeed * 1.6f;
                        }
                        else
                            direction = toPlayer.normalized; // stands and stares (speed stays 0)
                        break;
                    }
                    // A lit torch: circle at a distance instead of closing in.
                    if (SurvivalRun.TorchLit && distance < torchFearRange)
                    {
                        direction = -toPlayer.normalized;
                        speed = patrolSpeed * 1.4f;
                        break;
                    }
                    if (distance <= hitRange && HasBiteSight())
                    {
                        Enter(DinoState.Bite);
                        direction = toPlayer.normalized;
                        break;
                    }
                    direction = Approach(toPlayer, distance);
                    speed = chaseSpeed;
                    break;
                case DinoState.Bite:
                    direction = toPlayer.normalized;
                    if (!biteResolved && stateElapsed >= BiteContact)
                    {
                        biteResolved = true;
                        if (distance <= hitRange && !SurvivalRun.TorchLit && HasBiteSight() &&
                            !(fearsFire && SurvivalRun.NearFire(target.position, fireFearRadius, out _)))
                        {
                            if (player != null) player.ReceiveHit();
                            else targetHealth?.TakeDamage(attackDamage, killMessage, DamageKind.Claw, transform.position);
                        }
                    }
                    if (stateElapsed >= BiteDuration) Enter(DinoState.HitRecovery);
                    break;
                case DinoState.HitRecovery:
                    direction = toPlayer.normalized;
                    if (stateElapsed >= hitRecoverySeconds) Enter(DinoState.Chase);
                    break;
            }

            if (state == DinoState.Rest || state == DinoState.Alert)
            {
                direction = Vector3.zero;
                speed = 0f;
            }
            // Never run into the sea, not even after the player.
            if (speed > 0f && IsWater(transform.position + direction * 2f))
                speed = 0f;

            // Momentum: it builds up to a sprint and skids to a stop instead of switching instantly.
            currentSpeed = Mathf.MoveTowards(currentSpeed, speed, (speed > currentSpeed ? acceleration : deceleration) * dt);

            // The clip follows the real ground speed, so the feet don't slide.
            float runFrom = Mathf.Lerp(patrolSpeed, chaseSpeed, .35f);
            string desiredAnimation = currentSpeed > runFrom ? "Run" : currentSpeed > .25f ? "Walk" : "Idle";
            if (state == DinoState.Bite)
                desiredAnimation = "Attack";
            PlayAnimation(desiredAnimation);
            if (animator != null)
                animator.speed = desiredAnimation == "Run" ? chaseAnimationSpeed * Mathf.Clamp(currentSpeed / Mathf.Max(.1f, chaseSpeed), .65f, 1.3f)
                    : desiredAnimation == "Walk" ? normalAnimationSpeed * Mathf.Clamp(currentSpeed / Mathf.Max(.1f, patrolSpeed), .5f, 1.9f)
                    : normalAnimationSpeed;

            if (direction.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation,
                    Quaternion.LookRotation(direction), rotationDegreesPerSecond * dt);
            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
            verticalVelocity += -20f * dt;
            Vector3 travel = direction.sqrMagnitude > .001f ? direction : transform.forward * (currentSpeed > .05f ? 1f : 0f);
            CollisionFlags flags = controller.Move((travel * currentSpeed + Vector3.up * verticalVelocity) * dt);
            if (state == DinoState.Patrol && (flags & CollisionFlags.Sides) != 0)
                Enter(DinoState.Rest);
        }

        bool HasBiteSight()
        {
            Vector3 height = Vector3.up * 1.2f;
            if (!Physics.Linecast(transform.position + height, target.position + height, out var obstacle,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return true;
            return obstacle.transform.IsChildOf(target) ||
                (targetHealth != null && obstacle.collider.GetComponentInParent<PlayerHealth>() == targetHealth);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>A weapon hit from the player: knocks it back and makes it recover before chasing again.</summary>
        public void TakeHit(int damage, Vector3 from)
        {
            if (IsDead || damage <= 0) return;
            health -= damage;
            Vector3 away = Flat(transform.position - from).normalized;
            if (controller.enabled) controller.Move(away * 0.7f);
            if (health <= 0) { Die(); return; }
            state = DinoState.Chase;   // force a fresh HitRecovery even if it was already recovering
            Enter(DinoState.HitRecovery);
        }

        void Die()
        {
            IsDead = true;
            if (animator != null) animator.speed = 0f;
            controller.enabled = false;
            StartCoroutine(Collapse());
        }

        System.Collections.IEnumerator Collapse()
        {
            Quaternion start = transform.rotation;
            float side = Random.value < .5f ? 88f : -88f;
            Quaternion end = start * Quaternion.Euler(0f, 0f, side);
            Vector3 from = transform.position;
            Vector3 slide = transform.forward * Mathf.Min(currentSpeed * .35f, 2f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.75f)
            {
                // Carried forward by its momentum, then a small bounce as it hits the ground.
                float bounce = t > .78f ? Mathf.Sin((t - .78f) / .22f * Mathf.PI) * 5f : 0f;
                transform.rotation = Quaternion.Slerp(start, end, t * t) * Quaternion.Euler(0f, 0f, -Mathf.Sign(side) * bounce);
                transform.position = from + slide * (1f - (1f - t) * (1f - t));
                yield return null;
            }
            transform.rotation = end;
            Carcass.Drop(transform.position + transform.forward * 0.6f, meatPortions);
            yield return new WaitForSeconds(90f);
            Destroy(gameObject);
        }

        bool IsWater(Vector3 position)
        {
            if (float.IsNegativeInfinity(waterLevel)) return false;
            var terrain = Terrain.activeTerrain;
            if (terrain == null) return false;
            return terrain.SampleHeight(position) + terrain.transform.position.y < waterLevel;
        }

        void Enter(DinoState next)
        {
            if (state == next) return;
            state = next;
            stateElapsed = 0f;
            if (next == DinoState.Patrol)
                stateDuration = Random.Range(patrolTravelSeconds.x, patrolTravelSeconds.y);
            else if (next == DinoState.Rest)
                stateDuration = Random.Range(patrolRestSeconds.x, patrolRestSeconds.y);
            if (next == DinoState.Chase && escapeElapsed >= escapeSeconds)
                escapeElapsed = 0f;
            if (next == DinoState.Rest) escapeElapsed = 0f;
            if (next == DinoState.Bite)
            {
                biteResolved = false;
                SurvivalSounds.Play(Cue.Snarl, .56f, transform.position);
                PlayAnimation("Attack", true);
            }
        }

        void PlayAnimation(string name, bool restart = false)
        {
            if (animator == null || (!restart && currentAnimation == name)) return;
            animator.CrossFadeInFixedTime(name, restart ? 0.03f : animationBlendSeconds, 0, 0f);
            currentAnimation = name;
        }

        void ApplyModelOrientation()
        {
            // DinoAI's root +Z remains the movement direction; only the FBX visual is reversed.
            // Slope pitch and turn lean are applied in the root's space, before the reversal.
            if (animator != null && animator.transform != transform)
                animator.transform.localRotation = Quaternion.Euler(slope, 0f, lean) * Quaternion.Euler(0f, modelYawOffset, 0f);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (!IsDead && dt > 0f)
            {
                float yaw = transform.eulerAngles.y;
                yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(lastYaw, yaw) / dt, 1f - Mathf.Exp(-dt * 8f));
                lastYaw = yaw;
                // Lean into the turn harder the faster it runs; pitch with the ground under it.
                lean = Mathf.Lerp(lean, Mathf.Clamp(-yawRate * currentSpeed * .006f, -maxLean, maxLean), 1f - Mathf.Exp(-dt * 6f));
                slope = Mathf.Lerp(slope, GroundPitch(), 1f - Mathf.Exp(-dt * 5f));
            }
            // Apply after Animator has evaluated the pose so imported root keys cannot undo it.
            ApplyModelOrientation();
            if (!IsDead && dt > 0f)
            {
                TrackTarget(dt);
                TrailTail();
                AnimateEffort();
            }
        }

        void AnimateEffort()
        {
            bool biting = state == DinoState.Bite;
            float load = biting ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(stateElapsed / BiteContact)) : 0f;
            float effort = Mathf.Clamp01(currentSpeed / Mathf.Max(.01f,chaseSpeed));
            float breath = Mathf.Sin(Time.time * 2.3f + home.x) * (1f + .5f * effort);
            if (chest)
            {
                float expansion = .012f * breath + .048f * load;
                chest.localScale = Vector3.Scale(chestRest,new Vector3(1+expansion,1+.6f*expansion,1-.35f*expansion));
            }
            if (!biting || neckChain == null || neckChain.Length == 0) return;
            float snap = Mathf.SmoothStep(0,1,Mathf.InverseLerp(BiteContact-.09f,BiteContact,stateElapsed));
            float recovery = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(BiteContact,BiteDuration,stateElapsed));
            float pitch = (-10f*load + 13f*snap*recovery)/neckChain.Length;
            foreach (var bone in neckChain)
                bone.rotation = Quaternion.AngleAxis(pitch,transform.right) * bone.rotation;
            if (jaw)
            {
                float gape = Mathf.SmoothStep(0,1,stateElapsed/.2f) * (1-snap);
                if (lowerJaw) lowerJaw.localRotation = lowerJawRest;
                var closed = jaw.parent.rotation * jawRest;
                jaw.rotation = Quaternion.AngleAxis(Mathf.Lerp(-49f, 4f, gape), transform.right) * closed;
            }
        }

        float GroundPitch()
        {
            var terrain = Terrain.activeTerrain;
            if (terrain == null) return 0f;
            Vector3 p = transform.position, f = transform.forward;
            float ahead = terrain.SampleHeight(p + f * 1.2f), behind = terrain.SampleHeight(p - f * 1.2f);
            return Mathf.Clamp(-Mathf.Atan2(ahead - behind, 2.4f) * Mathf.Rad2Deg, -20f, 20f);
        }

        // Neck and head turn toward the prey while it is stalking or chasing, spread along the chain.
        void TrackTarget(float dt)
        {
            bool interested = target != null && (state == DinoState.Alert || state == DinoState.Chase ||
                state == DinoState.HitRecovery || state == DinoState.Bite);
            lookWeight = Mathf.MoveTowards(lookWeight, interested ? 1f : 0f, dt * 2.5f);
            if (lookWeight <= 0f || neckChain == null || neckChain.Length == 0) return;
            Transform head = neckChain[neckChain.Length - 1];
            Vector3 toTarget = target.position + Vector3.up * 1.3f - head.position;
            Vector3 flat = Flat(toTarget);
            if (flat.sqrMagnitude < .01f) return;
            float yaw = Mathf.Clamp(Vector3.SignedAngle(Flat(transform.forward), flat, Vector3.up), -headTurnLimit, headTurnLimit);
            float elevation = Mathf.Clamp(Mathf.Atan2(toTarget.y, flat.magnitude) * Mathf.Rad2Deg, -25f, 25f);
            Quaternion yawTurn = Quaternion.AngleAxis(yaw, Vector3.up);
            Quaternion full = Quaternion.AngleAxis(-elevation, yawTurn * transform.right) * yawTurn;
            Quaternion step = Quaternion.Slerp(Quaternion.identity, full, lookWeight / neckChain.Length);
            foreach (var bone in neckChain)
                bone.rotation = step * bone.rotation;
        }

        // The tail swings out opposite to the turn, a little more toward the tip.
        void TrailTail()
        {
            if (tailChain == null || tailChain.Length == 0) return;
            float total = Mathf.Clamp(-yawRate * .08f, -35f, 35f);
            for (int i = 0; i < tailChain.Length; i++)
            {
                float share = total * (i + 1) / (tailChain.Length * (tailChain.Length + 1) * .5f);
                float sway = Mathf.Sin(Time.time * 4.15f - i * .28f) * Mathf.Clamp01(currentSpeed) / tailChain.Length;
                tailChain[i].rotation = Quaternion.AngleAxis(sway * 3f, transform.right) * Quaternion.AngleAxis(share, Vector3.up) * tailChain[i].rotation;
            }
        }

        void OnValidate()
        {
            if (animator != null) ApplyModelOrientation();
        }

        void OnDrawGizmos()
        {
            Vector3 origin = transform.position + Vector3.up * 2.2f;
            Gizmos.color = Color.red;
            Gizmos.DrawLine(origin, origin + transform.right * 1.5f);
            Gizmos.color = Color.green;
            Gizmos.DrawLine(origin, origin + transform.up * 1.5f);
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(origin, origin + transform.forward * 1.5f);
            Gizmos.color = new Color(1f, 0.7f, 0f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, mediumRange);
            Gizmos.color = new Color(1f, 0f, 0f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, closeRange);
        }
    }
}
