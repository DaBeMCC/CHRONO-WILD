using System.Collections.Generic;
using ChronoWild.Core;
using ChronoWild.Health;
using ChronoWild.Prototype;
using ChronoWild.Story;
using ChronoWild.Survival;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// Warning signals for predators, kept to a small consistent vocabulary:
    /// a raptor that spots the player screeches from its real position, the view flinches toward
    /// it and a yellow edge marker shows the direction; red when it is about to strike; stalkers
    /// growl now and then; a heartbeat speeds up while something is chasing close by.
    /// </summary>
    [RequireComponent(typeof(PlayerHealth))]
    public sealed class ThreatSense : MonoBehaviour
    {
        public enum Level { Lurking, Spotted, Striking }

        public struct Marker
        {
            public Vector3 position;
            public Level level;
            public float until;
        }

        public float hearingRange = 45f;
        public float strikeRange = 8f;
        public float heartbeatRange = 18f;

        /// <summary>Edge markers for the HUD (world position, level, expiry).</summary>
        public readonly List<Marker> Markers = new List<Marker>();
        /// <summary>0..1, how close the nearest chasing predator is (drives the danger vignette).</summary>
        public float Danger01 { get; private set; }

        readonly Dictionary<DinoAI, DinoAI.DinoState> lastState = new Dictionary<DinoAI, DinoAI.DinoState>();
        readonly Dictionary<DinoAI, float> cooldown = new Dictionary<DinoAI, float>();
        PlayerHealth health;
        public float Fear { get; private set; } = .22f;
        float nextBreath, nextThought, nextRustle;
        int thought;
        SurvivalRun run;
        PlayerHazards hazards;
        float nextBeat, scanAt;
        DinoAI[] dinos = new DinoAI[0];

        void Awake()
        {
            health = GetComponent<PlayerHealth>();
            run = GetComponent<SurvivalRun>();
            hazards = GetComponent<PlayerHazards>();
            nextRustle = Time.time + Random.Range(14f, 28f);
            nextThought = Time.time + 10f;
        }

        bool Active => !health.IsDead && !IntroCinematic.Playing &&
                       (GameStateController.Instance == null || GameStateController.Instance.State != GameState.Paused);

        void Update()
        {
            Markers.RemoveAll(m => Time.time > m.until);
            if (!Active)
            {
                Danger01 = 0;
                return;
            }
            if (Time.time >= scanAt)
            {
                dinos = FindObjectsByType<DinoAI>();
                scanAt = Time.time + .5f;
            }

            float nearestChase = float.MaxValue;
            foreach (var dino in dinos)
            {
                if (dino == null || dino.IsDead)
                    continue;
                Vector3 delta = dino.transform.position - transform.position;
                float distance = delta.magnitude;
                if (distance > hearingRange)
                {
                    lastState[dino] = dino.state;
                    continue;
                }
                bool stalking = dino.target == null && dino.GetComponent<RaptorStalker>() != null;
                var state = stalking ? DinoAI.DinoState.Patrol : dino.state;
                lastState.TryGetValue(dino, out var previous);
                cooldown.TryGetValue(dino, out var ready);
                bool hunting = state == DinoAI.DinoState.Alert || state == DinoAI.DinoState.Chase;
                bool wasHunting = previous == DinoAI.DinoState.Alert || previous == DinoAI.DinoState.Chase || previous == DinoAI.DinoState.HitRecovery;

                if (hunting && !wasHunting && Time.time >= ready)
                    Spotted(dino, delta, distance);
                else if (stalking && Time.time >= ready)
                {
                    // Something keeps pace out in the ferns.
                    SurvivalSounds.Play(Cue.Growl, Mathf.Lerp(.5f, .2f, distance / hearingRange), dino.transform.position, Random.Range(.85f, 1.05f));
                    AddMarker(dino.transform.position, Level.Lurking, 2.5f);
                    cooldown[dino] = Time.time + Random.Range(8f, 14f);
                }

                if (state == DinoAI.DinoState.Chase || state == DinoAI.DinoState.HitRecovery)
                {
                    nearestChase = Mathf.Min(nearestChase, distance);
                    if (distance < strikeRange)
                        AddMarker(dino.transform.position, Level.Striking, .3f);
                    else if (distance < hearingRange * .7f)
                        AddMarker(dino.transform.position, Level.Spotted, .3f);
                }
                lastState[dino] = state;
            }

            Danger01 = nearestChase < heartbeatRange ? 1f - nearestChase / heartbeatRange : 0f;
            float night = World.DayNightCycle.Instance ? World.DayNightCycle.Instance.Night : 0f;
            bool exposed = !SurvivalRun.TorchLit && !(hazards && hazards.Sheltered);
            float targetFear = Mathf.Max(Danger01, Mathf.Max(night * (exposed ? .48f : .12f), (1f - health.Current / (float)PlayerHealth.Maximum) * .8f));
            Fear = Mathf.MoveTowards(Fear, targetFear, Time.deltaTime * (targetFear > Fear ? .42f : .027f));
            if (World.DayNightCycle.Instance) World.DayNightCycle.Instance.ObserverFear = Fear;
            if (Fear > .3f && Time.time >= nextBreath)
            {
                SurvivalSounds.Play(Cue.Breath, .13f + Fear * .26f, pitch: .91f + Fear * .22f);
                nextBreath = Time.time + Mathf.Lerp(7f, 2.5f, Fear);
            }
            if (exposed && night > .6f && Time.time >= nextRustle && Danger01 < .1f)
            {
                Vector3 behind = Quaternion.AngleAxis(Random.Range(-65f, 65f), Vector3.up) * -transform.forward;
                SurvivalSounds.Play(Cue.Rustle, .55f, transform.position + behind * Random.Range(5f, 10f));
                nextRustle = Time.time + Random.Range(34f, 75f);
            }
            if (Fear > .34f && run && Time.time >= nextThought && Time.time > run.NoticeUntil)
            {
                string line = Danger01 > .5f ? "Si me caigo ahora, me alcanza." :
                    thought++ % 2 == 0 ? "Desde el accidente, cada rama que cruje suena como un paso." : "Despacio. Si aguanto hasta que amanezca, encontraré la vuelta.";
                run.Notify(line);
                nextThought = Time.time + Random.Range(85f, 145f);
            }
            if (Danger01 > 0f && Time.time >= nextBeat)
            {
                SurvivalSounds.Play(Cue.Heartbeat, Mathf.Lerp(.25f, .7f, Danger01));
                nextBeat = Time.time + Mathf.Lerp(1.1f, .45f, Danger01);
            }
        }

        internal void Startle()
        {
            Fear = Mathf.Max(Fear, .62f);
            nextBreath = Time.time + .75f;
        }

        void Spotted(DinoAI dino, Vector3 delta, float distance)
        {
            float closeness = 1f - distance / hearingRange;
            // The alpha announces itself with a deep roar instead of the pack's screech.
            bool alpha = dino.transform.localScale.x > 1.2f;
            SurvivalSounds.Play(alpha ? Cue.Roar : Cue.Call, Mathf.Lerp(.5f, 1f, closeness), dino.transform.position, alpha ? .85f : Random.Range(.92f, 1.1f));
            SurvivalSounds.Play(Cue.Sting, Mathf.Lerp(.2f, .5f, closeness));
            CameraShake.Main?.Kick(delta, Mathf.Lerp(.35f, 1f, closeness), .55f);
            AddMarker(dino.transform.position, Level.Spotted, 4f);
            cooldown[dino] = Time.time + 12f;
        }

        void AddMarker(Vector3 position, Level level, float seconds)
        {
            // One marker per threat: refresh the closest existing one instead of stacking.
            for (int i = 0; i < Markers.Count; i++)
                if ((Markers[i].position - position).sqrMagnitude < 9f)
                {
                    var m = Markers[i];
                    m.position = position;
                    m.level = (Level)Mathf.Max((int)m.level, (int)level);
                    m.until = Mathf.Max(m.until, Time.time + seconds);
                    Markers[i] = m;
                    return;
                }
            Markers.Add(new Marker { position = position, level = level, until = Time.time + seconds });
        }
    }
}
