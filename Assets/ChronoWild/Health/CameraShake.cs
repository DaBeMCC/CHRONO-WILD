using UnityEngine;
namespace ChronoWild.Health
{
    // The camera is below PrototypePlayer's bob/pitch pivot, so shake never competes with its motion.
    // Besides the random shake on damage, Kick() gives a short directional flinch toward a threat.
    public sealed class CameraShake : MonoBehaviour
    {
        public static CameraShake Main { get; private set; }
        public PlayerHealth health;
        Vector3 rest;
        float until;
        float kickUntil, kickDuration, kickStrength;
        Vector3 kickLocal;

        void Awake() => rest = transform.localPosition;
        void OnEnable() { Main = this; if (health) health.Damaged += Shake; }
        void OnDisable() { if (Main == this) Main = null; if (health) health.Damaged -= Shake; transform.localPosition = rest; }
        void Shake() => until = Time.unscaledTime + 0.35f;

        /// <summary>A flinch toward <paramref name="worldDirection"/>: the view leans and turns slightly to that side.</summary>
        public void Kick(Vector3 worldDirection, float strength, float duration = .5f)
        {
            if (worldDirection.sqrMagnitude < 1e-4f)
                return;
            kickLocal = transform.InverseTransformDirection(worldDirection.normalized);
            kickStrength = Mathf.Clamp01(strength);
            kickDuration = Mathf.Max(.05f, duration);
            kickUntil = Time.unscaledTime + kickDuration;
        }

        void LateUpdate()
        {
            float strength = Mathf.Clamp01((until - Time.unscaledTime) / 0.35f);
            Vector3 offset = Random.insideUnitSphere * (0.045f * strength);

            float k = Mathf.Clamp01((kickUntil - Time.unscaledTime) / kickDuration);
            if (k > 0f)
            {
                // Fast in, slow out, with a little tremor.
                float envelope = Mathf.Sin(k * Mathf.PI * .5f) * kickStrength;
                float side = Mathf.Clamp(kickLocal.x, -1f, 1f);
                float behind = Mathf.Clamp01(-kickLocal.z);
                offset += new Vector3(side * .07f, -.02f * behind, 0f) * envelope + Random.insideUnitSphere * (.012f * envelope);
                // Rotation only while the controller rewrites the pitch every frame (mouse locked), so it never accumulates.
                if (Cursor.lockState == CursorLockMode.Locked)
                    transform.localRotation *= Quaternion.Euler(-1.2f * envelope, 3.5f * side * envelope, -4f * side * envelope);
            }
            transform.localPosition = rest + offset;
        }
    }
}
