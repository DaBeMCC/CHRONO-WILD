using System;
using UnityEngine;

namespace ChronoWild.Survival
{
    /// <summary>
    /// A thrown spear or a shot arrow: simple ballistic flight (gravity plus a little drag), the
    /// model turned along its velocity, and a sphere cast each frame from the last position so
    /// fast arrows never tunnel through thin targets. No Rigidbody, no physics cost when idle.
    /// </summary>
    public sealed class Projectile : MonoBehaviour
    {
        public Vector3 velocity;
        public float gravity = 9.81f;
        public float drag = .05f;
        public float radius = .05f;
        public float lifetime = 4f;
        /// <summary>The model's forward axis in local space (spear models point up).</summary>
        public Vector3 modelAxis = Vector3.up;
        public Transform ignore;
        public Action<RaycastHit, Vector3> Hit;
        public Action<Vector3, Vector3> Expired;

        float age;

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0)
                return;
            age += dt;
            Vector3 from = transform.position;
            velocity += Vector3.down * gravity * dt;
            velocity *= 1f - drag * dt;
            Vector3 step = velocity * dt;
            float length = step.magnitude;
            if (length > 1e-4f)
            {
                var hits = Physics.SphereCastAll(from, radius, step / length, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                RaycastHit best = default;
                float nearest = float.MaxValue;
                foreach (var h in hits)
                {
                    if (ignore != null && h.transform.IsChildOf(ignore))
                        continue;
                    // Distance 0 means it already overlapped at the start of the step (e.g. the thrower).
                    if (h.distance > 0f && h.distance < nearest)
                    {
                        nearest = h.distance;
                        best = h;
                    }
                }
                if (nearest < float.MaxValue)
                {
                    transform.position = best.point;
                    enabled = false;
                    Hit?.Invoke(best, velocity);
                    return;
                }
                transform.position = from + step;
                transform.rotation = Quaternion.FromToRotation(modelAxis, velocity.normalized);
            }
            var terrain = Terrain.activeTerrain;
            bool below = terrain != null && transform.position.y < terrain.SampleHeight(transform.position) + terrain.transform.position.y;
            if (age >= lifetime || below)
            {
                enabled = false;
                Expired?.Invoke(transform.position, velocity);
            }
        }
    }
}
