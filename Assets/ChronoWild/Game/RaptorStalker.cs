using ChronoWild.Prototype;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// A raptor that follows the player at a distance without attacking, then pounces: when the
    /// player gets close, stares at it for a moment, or simply when it has waited long enough.
    /// While stalking the DinoAI brain is idle (no target) and this script moves the body.
    /// </summary>
    [RequireComponent(typeof(DinoAI))]
    public sealed class RaptorStalker : MonoBehaviour
    {
        public float keepDistance = 22f;
        public float walkSpeed = 3.2f;

        DinoAI ai;
        CharacterController body;
        Animator animator;
        Transform player;
        Camera view;
        float pounceAt, stared, fall;
        GameObject eyes;
        Material reflection;
        bool walking;
        float torchExposure;
        void OnDestroy()
        {
            if (eyes) Destroy(eyes);
            if (reflection) Destroy(reflection);
        }

        void CreateEyes()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader || !animator) return;
            Transform head = null;
            foreach (var bone in animator.GetComponentsInChildren<Transform>())
                if (bone.name.IndexOf("Head", System.StringComparison.OrdinalIgnoreCase) >= 0) { head = bone; break; }
            if (!head) return;
            reflection = new Material(shader);
            reflection.SetColor("_BaseColor", new Color(.85f,.92f,.81f));
            eyes = new GameObject("Reflejo ocular");
            eyes.transform.position = head.position + transform.forward * .10f + Vector3.up * .075f;
            eyes.transform.rotation = transform.rotation;
            for (int i = -1; i <= 1; i += 2)
            {
                var glint = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                glint.transform.SetParent(eyes.transform, false);
                glint.transform.localPosition = Vector3.right * (.092f * i);
                glint.transform.localScale = new Vector3(.049f,.036f,.046f);
                glint.GetComponent<Collider>().enabled = false;
                glint.GetComponent<Renderer>().sharedMaterial = reflection;
            }
            eyes.transform.SetParent(head, true);
        }

        public void Begin(Transform target, Camera camera)
        {
            ai = GetComponent<DinoAI>();
            body = GetComponent<CharacterController>();
            animator = ai.animator;
            player = target;
            view = camera;
            ai.target = null;
            CreateEyes();
            walking = true;
            pounceAt = Time.time + Random.Range(25f, 45f);
            if (animator != null)
                animator.CrossFadeInFixedTime("Walk", .2f, 0, 0f);
        }

        void Update()
        {
            if (ai == null || player == null || ai.IsDead)
            {
                Destroy(this);
                return;
            }
            Vector3 to = player.position - transform.position;
            to.y = 0;
            float distance = to.magnitude;

            if (eyes) eyes.SetActive(World.DayNightCycle.Instance && World.DayNightCycle.Instance.Night > .6f && Vector3.Dot(transform.forward, to.normalized) > .65f);
            if (view != null)
            {
                Vector3 eye = view.transform.position, chest = transform.position + Vector3.up * 1.1f;
                bool inView = false;
                if (Vector3.Angle(view.transform.forward, chest - eye) < 25f && distance < 40f)
                {
                    // Seen unless something other than the raptor itself blocks the line of sight.
                    bool blocked = Physics.Linecast(eye, chest, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    inView = !blocked || hit.collider.transform.IsChildOf(transform);
                }
                stared = inView ? stared + Time.deltaTime : Mathf.Max(0, stared - Time.deltaTime);
            }

            bool facing = view && Vector3.Angle(view.transform.forward, -to) < 28f;
            if (Survival.SurvivalRun.TorchLit && facing && stared > 0f && distance < 32f)
                torchExposure += Time.deltaTime;
            else torchExposure = 0f;
            if (torchExposure > .7f)
            {
                Survival.SurvivalSounds.Play(Survival.Cue.Rustle, .65f, transform.position);
                ai.target = null;
                ai.state = DinoAI.DinoState.Patrol;
                transform.rotation = Quaternion.LookRotation(-to.normalized);
                player.GetComponent<Survival.SurvivalRun>()?.Notify("Las hojas se alejan. Puedo seguir.");
                if (animator) animator.speed = 1f;
                Destroy(this);
                return;
            }
            if (Time.time >= pounceAt || distance < 10f || stared > 1.2f)
            {
                Pounce();
                return;
            }

            // Circle in at the stalking distance, always facing the prey.
            float sidestep = Mathf.Sin(Time.time * .18f) * 4f;
            Vector3 wanted = player.position - to.normalized * keepDistance + Vector3.Cross(Vector3.up, to.normalized) * sidestep;
            Vector3 move = wanted - transform.position;
            move.y = 0;
            Vector3 velocity = move.magnitude > .5f ? move.normalized * walkSpeed : Vector3.zero;
            if (stared >= .25f) velocity = Vector3.zero;
            fall = body.isGrounded ? -2f : fall - 20f * Time.deltaTime;
            body.Move((velocity + Vector3.up * fall) * Time.deltaTime);
            if (to.sqrMagnitude > .01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 240f * Time.deltaTime);
            if (animator != null)
            {
                bool moving = velocity.sqrMagnitude > .04f && stared < .25f;
                if (walking != moving) animator.CrossFadeInFixedTime(moving ? "Walk" : "Idle", .25f);
                walking = moving;
                animator.speed = moving ? .9f : .72f;
            }
        }

        void Pounce()
        {
            ai.target = player;
            ai.state = DinoAI.DinoState.Chase;
            if (animator != null)
                animator.speed = 1f;
            Destroy(this);
        }
    }
}
