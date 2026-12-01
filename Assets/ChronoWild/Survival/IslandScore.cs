using ChronoWild.Core;
using ChronoWild.Game;
using ChronoWild.Story;
using ChronoWild.World;
using UnityEngine;

namespace ChronoWild.Survival
{
    public sealed class IslandScore : MonoBehaviour
    {
        AudioSource embers, dusk, hunt, marsh, heath, wounded, omen;
        Health.PlayerHealth health;
        SurvivalRun run;
        ThreatSense threats;
        float pursuit;

        void Start()
        {
            run = GetComponent<SurvivalRun>();
            threats = GetComponent<ThreatSense>();
            double downbeat = AudioSettings.dspTime + .35;
            embers = Layer("Embers", downbeat);
            dusk = Layer("Dusk", downbeat);
            hunt = Layer("Hunt", downbeat);
            marsh = Layer("Marsh", downbeat);
            heath = Layer("Heath", downbeat);
            wounded = Layer("Wounded", downbeat);
            omen = Layer("Omen", downbeat);
            health = GetComponent<Health.PlayerHealth>();
        }

        AudioSource Layer(string clipName, double downbeat)
        {
            var voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.loop = true;
            voice.volume = 0;
            voice.clip = Resources.Load<AudioClip>("IslandScore/" + clipName);
            if (voice.clip) voice.PlayScheduled(downbeat);
            return voice;
        }

        void Update()
        {
            bool playing = !IntroCinematic.Playing && GameStateController.Instance &&
                GameStateController.Instance.State == GameState.Playing && Time.timeScale > 0;
            if (!threats && Time.frameCount % 120 == 0) threats = GetComponent<ThreatSense>();
            float danger = threats ? threats.Danger01 : 0;
            pursuit = Mathf.MoveTowards(pursuit, danger, Time.unscaledDeltaTime * (danger > pursuit ? 1.8f : .13f));
            var clock = DayNightCycle.Instance;
            float night = clock ? clock.Night : 0f;
            float deadline = MissionDirector.Instance ? Mathf.InverseLerp(8, 1, MissionDirector.Instance.DaysLeft) : 0;
            bool camp = run.AtCampfire;
            float critical = health ? Mathf.InverseLerp(40f, 10f, health.Current) : 0f;
            var mission = MissionDirector.Instance;
            float impact = mission && clock ? Mathf.InverseLerp(48f, 0f, mission.DaysLeft * 24f - clock.hour) : 0f;
            float landscape = playing && !camp ? .37f * (1f - pursuit) * (1f - .7f * critical) * (1f - impact) : 0f;
            Mix(marsh, landscape * Habitat(462f, 215f, 54f, 74f));
            Mix(heath, landscape * Habitat(195f, 440f, 115f, 80f));
            Mix(wounded, playing ? .38f * critical : 0f);
            Mix(omen, playing ? .46f * impact : 0f);
            Mix(embers, playing ? (camp ? .43f : .17f) * (1f - pursuit) : 0);
            Mix(dusk, playing ? (.10f + .20f * night + .12f * deadline) * (camp ? .15f : 1f) : 0);
            Mix(hunt, playing ? Mathf.Max(pursuit * .64f, camp ? 0 : deadline * night * .12f) : 0);
        }

        float Habitat(float x, float z, float radiusX, float radiusZ)
        {
            Vector3 p = transform.position;
            float radius = new Vector2((p.x - x) / radiusX, (p.z - z) / radiusZ).magnitude;
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.25f, .7f, radius));
        }

        static void Mix(AudioSource source, float target)
        {
            source.volume = Mathf.MoveTowards(source.volume, target, Time.unscaledDeltaTime * .32f);
        }
    }
}
