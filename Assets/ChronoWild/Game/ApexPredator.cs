using ChronoWild.Health;
using ChronoWild.Prototype;
using ChronoWild.Survival;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// What makes the T-Rex feel huge on top of its <see cref="DinoAI"/>: a roar heard from far
    /// away when it spots the player, low huffs while it wanders nearby, and the ground shaking
    /// under each footstep when it runs. Polls its AI a few times a second, no per-frame cost.
    /// </summary>
    [RequireComponent(typeof(DinoAI))]
    public sealed class ApexPredator : MonoBehaviour
    {
        [Tooltip("Distance at which its roar still reaches the player (m).")]
        public float hearing = 140f;
        [Tooltip("Distance at which its footsteps shake the camera (m).")]
        public float tremorRange = 35f;

        DinoAI ai;
        DinoAI.DinoState last;
        float nextHuff, stride, nextCheck;
        Vector3 lastPosition;

        void Awake()
        {
            ai = GetComponent<DinoAI>();
            last = ai.state;
            lastPosition = transform.position;
            nextHuff = Time.time + Random.Range(6f, 12f);
        }

        void Update()
        {
            if (ai.IsDead || ai.target == null)
                return;
            float distance = Vector3.Distance(transform.position, ai.target.position);
            var state = ai.state;

            // Spotting the player: the roar, louder the closer it is.
            if (state != last && (state == DinoAI.DinoState.Alert || state == DinoAI.DinoState.Chase) &&
                last != DinoAI.DinoState.Alert && last != DinoAI.DinoState.Chase && distance < hearing)
            {
                float loud = Mathf.Lerp(1f, .25f, distance / hearing);
                SurvivalSounds.Play(Cue.RexRoar, loud, null, Random.Range(.92f, 1.04f));
                if (distance < tremorRange * 1.5f)
                    CameraShake.Main?.Kick(transform.position - ai.target.position, .35f * loud, .6f);
            }
            last = state;

            // Huffs and growls while it wanders not far from the player.
            if ((state == DinoAI.DinoState.Patrol || state == DinoAI.DinoState.Rest) && distance < 60f && Time.time >= nextHuff)
            {
                nextHuff = Time.time + Random.Range(7f, 15f);
                SurvivalSounds.Play(Cue.RexHuff, Mathf.Lerp(.8f, .2f, distance / 60f), transform.position, Random.Range(.85f, 1f));
            }

            // Heavy footfalls: a thump through the ground on each step while it chases.
            if (Time.time < nextCheck)
                return;
            nextCheck = Time.time + .05f;
            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            delta.y = 0f;
            bool running = state == DinoAI.DinoState.Chase;
            if ((running || state == DinoAI.DinoState.Patrol) && distance < tremorRange && delta.magnitude < 4f)
            {
                stride += delta.magnitude / (running ? 2.8f : 1.4f);
                if (stride >= 1f)
                {
                    stride -= 1f;
                    float k = 1f - distance / tremorRange;
                    CameraShake.Main?.Kick(Vector3.down, (running ? .34f : .21f) * k * k, .25f);
                    SurvivalSounds.Play(Cue.Impact, .35f * k, transform.position, .45f);
                }
            }
        }
    }
}
