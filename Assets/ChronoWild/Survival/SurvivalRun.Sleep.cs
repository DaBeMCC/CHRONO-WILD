using System.Collections;
using ChronoWild.Prototype;
using ChronoWild.UI;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoWild.Survival
{
    /// <summary>
    /// Going to sleep as a short sequence instead of a jump cut: the view lies down, the screen
    /// fades out while the clock runs fast ("Zzz…" and the hour ticking), the night passes, then
    /// the player gets up. Not with a predator closing in, unless sleeping by a campfire.
    /// </summary>
    public sealed partial class SurvivalRun
    {
        bool sleeping;
        internal bool Sleeping => sleeping;

        // ------------------------------------------------------------------ showcase helpers (video / demo)
        /// <summary>Gives a tool and equips it (the showcase director uses it).</summary>
        internal void GrantTool(Tool tool)
        {
            owned.Add(tool);
            Equip(tool);
        }

        /// <summary>Builds a finished, lit campfire at a point (the showcase director uses it).</summary>
        internal void PlaceFinishedFire(Vector3 point)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain != null) point.y = terrain.SampleHeight(point) + terrain.transform.position.y;
            var recipe = Recipes[0];
            var piece = PlaceSite(recipe, point, transform.eulerAngles.y, new[] { recipe.Logs, recipe.Wood, recipe.Stone, recipe.Fiber });
            Refresh(piece);
        }

        /// <summary>Goes to sleep through the normal rules (the showcase director uses it).</summary>
        internal void TrySleep() => Sleep(false);

        /// <summary>A predator hunting nearby keeps the player awake (a campfire keeps raptors away, not the T-Rex).</summary>
        bool PredatorNearby()
        {
            bool byFire = NearFire(transform.position, 10f, out _);
            foreach (var dino in FindObjectsByType<DinoAI>())
            {
                if (dino.IsDead || byFire && dino.fearsFire) continue; // the fire keeps raptors off, not the T-Rex
                bool hunting = dino.state == DinoAI.DinoState.Alert || dino.state == DinoAI.DinoState.Chase ||
                               dino.state == DinoAI.DinoState.Bite || dino.state == DinoAI.DinoState.HitRecovery;
                if (hunting && Vector3.Distance(dino.transform.position, transform.position) < 45f)
                    return true;
            }
            return false;
        }

        IEnumerator SleepSequence(float hours, bool night, bool cabin)
        {
            sleeping = true;
            var eye = movement.cameraPivot;
            Vector3 eyeRest = eye != null ? eye.localPosition : Vector3.zero;
            Quaternion eyeRot = eye != null ? eye.localRotation : Quaternion.identity;
            movement.enabled = false;

            var canvas = UiKit.Overlay("Durmiendo", 90);
            var root = (RectTransform)canvas.transform;
            var black = UiKit.Image(root, "Fundido", new Color(0, 0, 0, 0), Vector2.zero, Vector2.zero);
            UiKit.Stretch(black.rectTransform);
            black.raycastTarget = false;
            var zzz = UiKit.Label(root, "", true, 64, new Color(1, 1, 1, 0), new Vector2(0, 40), new Vector2(600, 90));
            var clockText = UiKit.Label(root, "", false, 26, new Color(1, 1, 1, 0), new Vector2(0, -30), new Vector2(700, 40));
            foreach (var t in new[] { zzz, clockText })
                t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(.5f, .5f);

            // 1. Lie down: the view sinks to the ground and rolls onto its side.
            Quaternion lying = Quaternion.Euler(-20f, 0f, 75f);
            for (float t = 0; t < 1.4f; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / 1.4f);
                if (eye != null)
                {
                    eye.localPosition = Vector3.Lerp(eyeRest, eyeRest + Vector3.down * 1.25f, k);
                    eye.localRotation = Quaternion.Slerp(eyeRot, lying, k);
                }
                black.color = new Color(0, 0, 0, k * .7f);
                yield return null;
            }

            // 2. The night passes fast: the sky turns over behind closed eyes, the clock ticks.
            var clock = DayNightCycle.Instance;
            float start = clock != null ? clock.hour : 0f;
            const float lapse = 3.6f;
            int dayAtStart = clock != null ? clock.day : 1;
            for (float t = 0; t < lapse; t += Time.deltaTime)
            {
                float k = t / lapse;
                float hour = start + hours * Mathf.SmoothStep(0, 1, k);
                if (clock != null)
                {
                    clock.day = dayAtStart + Mathf.FloorToInt(hour / 24f);
                    clock.SetHour(Mathf.Repeat(hour, 24f));
                }
                float eyes = k < .15f ? .7f + 2f * k : k > .85f ? 1f - (k - .85f) * 2f : 1f; // nearly black, lifting at dawn
                black.color = new Color(0, 0, 0, eyes);
                int dots = 1 + (int)(Time.time * 2f) % 3;
                zzz.text = "Z" + new string('z', dots) + "…";
                zzz.color = new Color(1, 1, 1, .85f * Mathf.Sin(k * Mathf.PI));
                float shown = Mathf.Repeat(hour, 24f);
                clockText.text = $"Durmiendo · día {dayAtStart + Mathf.FloorToInt(hour / 24f)}, {(int)shown:00}:{(int)(shown % 1 * 60):00}";
                clockText.color = new Color(1, 1, 1, .7f * Mathf.Sin(k * Mathf.PI));
                yield return null;
            }

            // Rested: needs, health and the save.
            float ratio = Mathf.Clamp01(hours / 9f);
            Hunger = Mathf.Max(.02f, Hunger - RestHunger * ratio * 1.4f);
            Hydration = Mathf.Max(.02f, Hydration - RestThirst * ratio * 1.4f);
            Energy = night ? (cabin ? 1f : .85f) : Mathf.Min(1f, Energy + (cabin ? .45f : .35f));
            Stamina = MaxStamina;
            health.Heal(night ? (cabin ? 35 : 25) : 10);
            bool saved = SaveGame();

            // 3. Wake up and get back on your feet.
            for (float t = 0; t < 1.3f; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / 1.3f);
                if (eye != null)
                {
                    eye.localPosition = Vector3.Lerp(eyeRest + Vector3.down * 1.25f, eyeRest, k);
                    eye.localRotation = Quaternion.Slerp(lying, eyeRot, k);
                }
                black.color = new Color(0, 0, 0, .6f * (1 - k));
                yield return null;
            }
            if (eye != null)
            {
                eye.localPosition = eyeRest;
                eye.localRotation = eyeRot;
            }
            Destroy(canvas.gameObject);
            movement.enabled = true;
            sleeping = false;
            SurvivalSounds.Play(Cue.Finish, .27f);
            string rest = night ? "Dormiste hasta el amanecer" : $"Descansaste {hours:0} horas";
            Notify(saved ? rest + " · partida guardada" : rest);
        }
    }
}
