using System.Collections;
using UnityEngine;

namespace ChronoWild.Survival
{
    /// <summary>
    /// Small Jurassic herbivore: grazes, wanders near its home, bolts away from the player and
    /// drops raw meat when killed. The model's parts (Body, Head, Tail, LegL, LegR) are animated
    /// procedurally, so it needs no rig.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Dryosaur : MonoBehaviour
    {
        enum Mode { Graze, Walk, Flee, Dead }

        public float walkSpeed = 1.3f;
        public float fleeSpeed = 6.4f;
        [Tooltip("Starts fleeing when the player comes this close (more if the player runs).")]
        public float fleeRadius = 11f;
        public float calmRadius = 26f;
        public const float SwampSurfaceHeight = 1.30f;
        public bool swampResident;
        public float homeRadius = 32f;
        public int health = 3;
        public int meatPortions = 2;
        public float waterLevel = 0.6f;
        [HideInInspector] public Transform player;

        public bool IsDead => mode == Mode.Dead;
        public event System.Action<Dryosaur> Died;

        Transform body, head, tail, legL, legR, pose;
        Quaternion headRest, tailRest, legLRest, legRRest;
        Mode mode = Mode.Graze;
        float stampedeUntil;
        Vector3 heading, home;
        float timer, stride, speed, grazeBlend;
        // Procedural "weight": lean into turns, follow the slope, tail lagging behind the turn,
        // head watching a nearby player before it bolts.
        float lastYaw, yawRate, lean, pitch, watch, breath;
        Vector3 bodyRest;
        Terrain terrain;
        Player.DebugFirstPersonController playerController;

        Transform hindL, hindR;
        Quaternion hindLRest, hindRRest;
        float travelSpeed;

        void Awake()
        {
            home = transform.position;
            heading = transform.forward;
            terrain = Terrain.activeTerrain;
            foreach (var t in GetComponentsInChildren<Transform>())
            {
                if (t.name == "PieL") hindL = t;
                if (t.name == "PieR") hindR = t;
                if (t.name.StartsWith("Body")) body = t;
                else if (t.name.StartsWith("Head")) head = t;
                else if (t.name.StartsWith("Tail")) tail = t;
                else if (t.name.StartsWith("LegL")) legL = t;
                else if (t.name.StartsWith("LegR")) legR = t;
            }
            if (head) headRest = head.localRotation;
            if (tail) tailRest = tail.localRotation;
            if (legL) legLRest = legL.localRotation;
            if (legR) legRRest = legR.localRotation;
            if (hindL) hindLRest = hindL.localRotation;
            if (hindR) hindRRest = hindR.localRotation;
            if (body) bodyRest = body.localPosition;
            // All parts hang from one pivot so the whole animal can lean and pitch as a unit.
            // (The outer "Modelo" stays free for the hit flinch, which jolts the root's first child.)
            var model = new GameObject("Modelo").transform;
            model.SetParent(transform, false);
            pose = new GameObject("Paso").transform;
            pose.SetParent(model, false);
            foreach (var part in new[] { body, head, tail, legL, legR })
                if (part != null && part.parent == transform)
                    part.SetParent(pose, true);
            lastYaw = transform.eulerAngles.y;
            breath = Random.value * 10f;
            var capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.direction = 2;
            capsule.center = new Vector3(0, .62f, .05f);
            capsule.radius = .26f;
            capsule.height = 1.5f;
            timer = Random.Range(2f, 6f);
            foreach (var r in GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        void Update()
        {
            if (mode == Mode.Dead)
                return;
            float dt = Time.deltaTime;
            float distance = player ? Flat(transform.position - player.position).magnitude : float.MaxValue;
            if (player && playerController == null)
                playerController = player.GetComponent<Player.DebugFirstPersonController>();
            bool playerRunning = playerController != null && playerController.IsRunning;
            float alarm = fleeRadius * (playerRunning ? 1.6f : 1f);

            if (Time.time < stampedeUntil)
            {
                Move(Time.deltaTime);
                Animate(Time.deltaTime);
                return;
            }
            // Heads up and watching when the player is near but not yet too close.
            watch = Mathf.MoveTowards(watch, mode != Mode.Flee && distance < alarm * 1.7f ? 1 : 0, dt * 2.5f);
            if (mode != Mode.Flee && distance < alarm)
                StartFleeing(player.position);
            else if (mode != Mode.Flee && SurvivalRun.NearFire(transform.position, 14f, out var fire))
                StartFleeing(fire); // herbivores bolt from fire too
            else if (mode == Mode.Flee && distance > calmRadius)
            {
                mode = Mode.Walk;
                timer = Random.Range(3f, 6f);
            }

            timer -= dt;
            switch (mode)
            {
                case Mode.Graze:
                    speed = Mathf.MoveTowards(speed, 0, dt * 4);
                    if (timer <= 0) { mode = Mode.Walk; timer = Random.Range(3f, 7f); heading = Wander(); }
                    break;
                case Mode.Walk:
                    speed = Mathf.MoveTowards(speed, walkSpeed, dt * 3);
                    if (timer <= 0) { mode = Mode.Graze; timer = Random.Range(3f, 8f); }
                    break;
                case Mode.Flee:
                    speed = Mathf.MoveTowards(speed, fleeSpeed, dt * 14);
                    if (player && timer <= 0)
                    {
                        // Zig-zag a little so it is not trivial to run down.
                        heading = Quaternion.Euler(0, Random.Range(-35f, 35f), 0) * Flat(transform.position - player.position).normalized;
                        timer = Random.Range(.6f, 1.4f);
                    }
                    break;
            }
            Move(dt);
            Animate(dt);
        }

        void StartFleeing(Vector3 from)
        {
            mode = Mode.Flee;
            heading = Flat(transform.position - from).normalized;
            timer = .8f;
        }

        Vector3 Wander()
        {
            Vector3 toHome = Flat(home - transform.position);
            if (toHome.magnitude > homeRadius)
                return toHome.normalized;
            return Quaternion.Euler(0, Random.Range(-140f, 140f), 0) * transform.forward;
        }

        void Move(float dt)
        {
            travelSpeed = 0f;
            if (speed < .01f || dt <= 0f)
            {
                Ground();
                return;
            }
            var facing = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(heading),
                (mode == Mode.Flee ? 420f : 140f) * dt);
            transform.rotation = facing;
            Vector3 forward = facing * Vector3.forward;
            float alignment = Mathf.Clamp01(Vector3.Dot(forward, heading));
            Vector3 next = transform.position + forward * (speed * alignment * dt);
            bool blocked = Physics.Raycast(transform.position + Vector3.up * .45f, forward, 1.1f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (swampResident && Flat(next - home).sqrMagnitude > homeRadius * homeRadius)
            {
                heading = Flat(home - transform.position).normalized;
                return;
            }
            bool wet = !swampResident && terrain && terrain.SampleHeight(next + heading * 1.5f) + terrain.transform.position.y < waterLevel + .15f;
            if (blocked || wet)
            {
                heading = Quaternion.Euler(0, Random.value < .5f ? 110f : -110f, 0) * heading;
                return;
            }
            travelSpeed = speed * alignment;
            transform.position = next;
            Ground();

        }

        void Ground()
        {
            if (!terrain)
                return;
            var p = transform.position;
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            if (swampResident) p.y = Mathf.Max(p.y, SwampSurfaceHeight);
            transform.position = p;
        }

        void Animate(float dt)
        {
            if (dt <= 0)
                return;
            float pace = travelSpeed / Mathf.Max(.01f, fleeSpeed);
            // Longer, slower strides when walking; quick ones when sprinting (cadence grows slower than speed).
            stride += dt * travelSpeed * (swampResident ? 16f : Mathf.Lerp(5.5f, 2.5f, pace));
            float moving = Mathf.Clamp01(travelSpeed / .3f);
            float swing = Mathf.Lerp(18f, 46f, pace) * moving;
            // Legs: fast forward swing, slower push back (a bit of lift on the forward swing).
            float l = Mathf.Sin(stride), r = Mathf.Sin(stride + Mathf.PI);
            if (legL) legL.localRotation = legLRest * Quaternion.Euler(Gait(l) * swing, 0, 0);
            if (legR) legR.localRotation = legRRest * Quaternion.Euler(Gait(r) * swing, 0, 0);

            if (hindL) hindL.localRotation = hindLRest * Quaternion.Euler(Gait(r) * swing * .65f, 0, 0);
            if (hindR) hindR.localRotation = hindRRest * Quaternion.Euler(Gait(l) * swing * .65f, 0, 0);

            float yaw = transform.eulerAngles.y;
            float rate = Mathf.DeltaAngle(lastYaw, yaw) / dt;
            lastYaw = yaw;
            yawRate = Mathf.Lerp(yawRate, rate, 1 - Mathf.Exp(-dt * 6f));
            lean = Mathf.Lerp(lean, Mathf.Clamp(-yawRate * speed * .012f, -14f, 14f), 1 - Mathf.Exp(-dt * 5f));
            pitch = Mathf.Lerp(pitch, SlopePitch() + 7f * pace, 1 - Mathf.Exp(-dt * 4f));
            breath += dt * (1.1f + 2.5f * pace);
            if (pose)
            {
                // Two footfalls per stride: the body dips at each and rises mid-step.
                float bob = (Mathf.Abs(Mathf.Sin(stride)) - .5f) * Mathf.Lerp(.025f, .07f, pace) * moving;
                pose.localPosition = new Vector3(Mathf.Sin(stride) * .02f * moving, bob, 0);
                pose.localRotation = Quaternion.Euler(pitch + Mathf.Sin(stride * 2f) * 1.5f * moving, 0, lean + Mathf.Sin(stride) * 2.5f * moving);
            }
            if (body)
                body.localPosition = bodyRest + Vector3.up * (Mathf.Sin(breath) * .006f * (1 - moving));

            grazeBlend = Mathf.MoveTowards(grazeBlend, mode == Mode.Graze && watch < .5f ? 1 : 0, dt * 1.5f);
            if (head)
            {
                float peck = !swampResident && mode == Mode.Graze ? Mathf.Max(0, Mathf.Sin(Time.time * 2.3f + home.x)) * 12f : 0;
                // Head stabilised while running (counters the body bob), turned toward the player when watching.
                float look = 0, lift = 0;
                if (player && watch > 0)
                {
                    Vector3 local = transform.InverseTransformDirection(Flat(player.position - transform.position));
                    look = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -70f, 70f) * watch;
                    lift = -14f * watch;
                }
                float steady = -Mathf.Sin(stride * 2f) * 3f * pace - pitch * .6f;
                head.localRotation = headRest * Quaternion.Euler(grazeBlend * (swampResident ? 9f : 48f) * (1 - watch) + peck * (1 - watch) + steady + lift, look - yawRate * .04f, 0);
            }
            if (tail)
            {
                // The tail trails the turn and counterbalances each stride.
                float trail = Mathf.Clamp(-yawRate * .09f, -28f, 28f);
                float sway = Mathf.Sin(stride + .9f) * 6f * moving + Mathf.Sin(Time.time * 1.7f + home.z) * 7f * (1 - moving);
                tail.localRotation = tailRest * Quaternion.Euler(-8f * pace + Mathf.Sin(stride * 2f + .6f) * 2f * moving, trail + sway, 0);
            }
        }

        static float Gait(float phase) => phase > 0 ? phase : phase * .75f;

        float SlopePitch()
        {
            if (!terrain)
                return 0;
            Vector3 p = transform.position, f = transform.forward;
            float ahead = terrain.SampleHeight(p + f * .7f), behind = terrain.SampleHeight(p - f * .7f);
            return Mathf.Clamp(-Mathf.Atan2(ahead - behind, 1.4f) * Mathf.Rad2Deg, -22f, 22f);
        }

        /// <summary>Runs flat out in one direction for a while (stampede event), ignoring the player.</summary>
        public void Stampede(Vector3 heading, float speed)
        {
            mode = Mode.Flee;
            this.heading = Flat(heading).normalized;
            fleeSpeed = speed;
            this.speed = speed;
            timer = 12f;
            stampedeUntil = Time.time + 12f;
        }

        /// <summary>A weapon hit: hurts it and sends it running away from the attacker.</summary>
        public void TakeHit(int damage, Vector3 from)
        {
            if (mode == Mode.Dead)
                return;
            health -= damage;
            if (health <= 0)
            {
                StartCoroutine(Die());
                return;
            }
            StartFleeing(from);
            speed = fleeSpeed;
        }

        IEnumerator Die()
        {
            mode = Mode.Dead;
            GetComponent<Collider>().enabled = false;
            Quaternion start = transform.rotation;
            float side = Random.value < .5f ? 84f : -84f;
            Quaternion end = start * Quaternion.Euler(0, 0, side);
            Vector3 low = transform.position;
            // Stumbles forward a step, knees buckle, then it drops onto its side with a small bounce.
            for (float t = 0; t < 1; t += Time.deltaTime / .35f)
            {
                transform.position = low + transform.forward * (.5f * t);
                if (pose) pose.localRotation = Quaternion.Euler(Mathf.Lerp(pitch, 18f, t), 0, 0);
                if (legL) legL.localRotation = legLRest * Quaternion.Euler(-30f * t, 0, 0);
                if (legR) legR.localRotation = legRRest * Quaternion.Euler(-25f * t, 0, 0);
                yield return null;
            }
            low = transform.position;
            for (float t = 0; t < 1; t += Time.deltaTime / .6f)
            {
                float fall = t * t;
                float bounce = t > .8f ? Mathf.Sin((t - .8f) / .2f * Mathf.PI) * 4f : 0;
                transform.rotation = Quaternion.Slerp(start, end, fall) * Quaternion.Euler(0, 0, -Mathf.Sign(side) * bounce);
                if (head) head.localRotation = headRest * Quaternion.Euler(-30f * t, 0, 0);
                if (tail) tail.localRotation = tailRest * Quaternion.Euler(10f * t, 0, 0);
                yield return null;
            }
            transform.rotation = end;
            Carcass.Drop(transform.position + Vector3.up * .1f, meatPortions);
            Died?.Invoke(this);
            yield return new WaitForSeconds(25f);
            Destroy(gameObject);
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0;
            return v;
        }
    }
}
