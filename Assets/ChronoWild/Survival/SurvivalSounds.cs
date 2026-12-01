using UnityEngine;

namespace ChronoWild.Survival
{
    internal enum Cue { Swing, Chop, Timber, Impact, Snarl, Rustle, Drink, Build, Finish, Scan, Call, Growl, Thunder, Heartbeat, Hurt, Sizzle, Bubbles, Sting, Roar, Splash, RexRoar, RexHuff, Breath }

    internal sealed class SurvivalSounds : MonoBehaviour
    {
        static SurvivalSounds active;
        readonly AudioSource[] voices = new AudioSource[12];
        AudioClip[][] clips;
        int next;

        void Awake()
        {
            active = this;
            var names = System.Enum.GetNames(typeof(Cue));
            // Each cue can have recorded variants (Name, Name_2, Name_3...): one is picked at random.
            clips = new AudioClip[names.Length][];
            for (int i = 0; i < names.Length; i++)
            {
                var found = new System.Collections.Generic.List<AudioClip>();
                var first = Resources.Load<AudioClip>("SurvivalSounds/" + names[i]);
                if (first != null) found.Add(first);
                for (int v = 2; v <= 8; v++)
                {
                    var variant = Resources.Load<AudioClip>("SurvivalSounds/" + names[i] + "_" + v);
                    if (variant == null) break;
                    found.Add(variant);
                }
                clips[i] = found.ToArray();
            }
            for (int i = 0; i < voices.Length; i++)
            {
                var channel = new GameObject("Efecto");
                channel.transform.SetParent(transform, false);
                var source = channel.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.dopplerLevel = 0;
                source.minDistance = 3;
                source.maxDistance = 45;
                voices[i] = source;
            }
        }

        void OnDestroy()
        {
            if (active == this) active = null;
        }

        internal static void Play(Cue cue, float volume, Vector3? position = null, float pitch = 1f)
        {
            if (!active) return;
            var bank = active;
            var source = bank.voices[bank.next];
            bank.next = (bank.next + 1) % bank.voices.Length;
            source.Stop();
            source.transform.position = position ?? bank.transform.position;
            source.spatialBlend = position.HasValue ? 1f : 0f;
            var set = bank.clips[(int)cue];
            if (set.Length == 0) return;
            source.pitch = pitch * Random.Range(.96f, 1.04f);
            source.volume = volume;
            source.clip = set[Random.Range(0, set.Length)];
            source.Play();
        }
    }
}
