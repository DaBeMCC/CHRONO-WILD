using ChronoWild.Game;
using ChronoWild.Health;
using ChronoWild.Survival;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoWild.UI
{
    /// <summary>
    /// Screen feedback for damage and danger. Each kind of damage has its own look (claws are only
    /// for bites, handled by GameHUD); bites also show a red arc toward the attacker. Threat markers
    /// from <see cref="ThreatSense"/> sit on a ring around the centre: up is ahead, down is behind.
    /// Low health and nearby chases add a persistent vignette.
    /// </summary>
    public sealed class DamageFeedback : MonoBehaviour
    {
        const int MarkerPool = 8;
        static Texture2D vignetteTexture, chevronTexture, arcTexture;

        PlayerHealth health;
        ThreatSense threats;
        PlayerHazards hazards;
        RectTransform root;
        RawImage vignette, persistent, arc;
        readonly RawImage[] markers = new RawImage[MarkerPool];
        Color flashColor;
        float flashAt = -10f, flashDuration = .6f, arcAt = -10f;
        Vector3 arcSource;

        public void Initialize(PlayerHealth playerHealth, RectTransform parent)
        {
            health = playerHealth;
            threats = health.GetComponent<ThreatSense>();
            hazards = health.GetComponent<PlayerHazards>();
            root = new GameObject("Avisos de daño", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(parent, false);
            Stretch(root);
            root.SetAsFirstSibling();
            persistent = Raw("Viñeta persistente", Vignette(), true);
            vignette = Raw("Viñeta de daño", Vignette(), true);
            arc = Raw("Arco de ataque", Arc(), false);
            arc.rectTransform.sizeDelta = new Vector2(520, 260);
            for (int i = 0; i < MarkerPool; i++)
            {
                markers[i] = Raw("Amenaza", Chevron(), false);
                markers[i].rectTransform.sizeDelta = new Vector2(46, 46);
            }
            health.Damaged += OnDamaged;
        }

        void OnDestroy()
        {
            if (health != null)
                health.Damaged -= OnDamaged;
        }

        void OnDamaged()
        {
            switch (health.LastKind)
            {
                case DamageKind.Claw:
                    Flash(new Color(.75f, 0f, 0f, .55f), .7f);
                    if (health.LastSource.HasValue)
                    {
                        arcSource = health.LastSource.Value;
                        arcAt = Time.unscaledTime;
                    }
                    break;
                case DamageKind.Burn:
                    Flash(new Color(1f, .45f, .05f, .6f), .5f);
                    SurvivalSounds.Play(Cue.Sizzle, .45f);
                    break;
                case DamageKind.Drown:
                    Flash(new Color(.05f, .25f, .7f, .65f), .9f);
                    SurvivalSounds.Play(Cue.Bubbles, .55f);
                    break;
                case DamageKind.Cold:
                    Flash(new Color(.7f, .9f, 1f, .5f), 1.2f);
                    break;
                case DamageKind.Lightning:
                    Flash(new Color(1f, 1f, .95f, .95f), .35f);
                    break;
                case DamageKind.Hunger:
                case DamageKind.Poison:
                    Flash(new Color(.35f, .55f, .1f, .5f), .9f);
                    SurvivalSounds.Play(Cue.Hurt, .4f, pitch: .9f);
                    break;
                default:
                    Flash(new Color(.8f, .05f, .05f, .6f), .6f);
                    SurvivalSounds.Play(Cue.Hurt, .5f);
                    break;
            }
        }

        void Flash(Color color, float duration)
        {
            flashColor = color;
            flashDuration = duration;
            flashAt = Time.unscaledTime;
        }

        void LateUpdate()
        {
            if (health == null)
                return;
            float t = (Time.unscaledTime - flashAt) / flashDuration;
            float flicker = health.LastKind == DamageKind.Burn ? .75f + .25f * Mathf.Sin(Time.unscaledTime * 40f) : 1f;
            vignette.color = t < 1f ? new Color(flashColor.r, flashColor.g, flashColor.b, flashColor.a * (1f - t) * flicker) : Color.clear;

            // Persistent vignette: low health pulses red, a close chase darkens, cold turns it frosty.
            float low = health.IsDead ? 0f : Mathf.Clamp01((35f - health.Current) / 35f);
            float danger = threats != null ? threats.Danger01 : 0f;
            float cold = hazards != null ? Mathf.Clamp01((.4f - hazards.Warmth01) / .4f) : 0f;
            float pulse = .75f + .25f * Mathf.Sin(Time.unscaledTime * (low > 0 ? 5f : 2f));
            Color c = Color.clear;
            if (low > 0) c = new Color(.6f, 0f, 0f, .55f * low * pulse);
            if (danger > 0) c = Color.Lerp(c, new Color(.05f, 0f, 0f, Mathf.Max(c.a, .45f * danger)), .6f);
            if (cold > 0) c = Color.Lerp(c, new Color(.75f, .9f, 1f, Mathf.Max(c.a, .5f * cold)), .7f);
            persistent.color = c;

            var cam = Camera.main;
            float arcT = (Time.unscaledTime - arcAt) / 1.3f;
            arc.enabled = arcT < 1f && cam != null;
            if (arc.enabled)
            {
                float angle = ScreenAngle(cam, arcSource);
                arc.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 300f;
                arc.rectTransform.localEulerAngles = new Vector3(0, 0, -angle * Mathf.Rad2Deg);
                arc.color = new Color(.95f, .1f, .05f, .85f * (1f - arcT));
            }

            int used = 0;
            if (threats != null && cam != null && !health.IsDead)
                foreach (var m in threats.Markers)
                {
                    if (used >= MarkerPool) break;
                    var image = markers[used++];
                    float angle = ScreenAngle(cam, m.position);
                    image.enabled = true;
                    image.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 260f;
                    image.rectTransform.localEulerAngles = new Vector3(0, 0, -angle * Mathf.Rad2Deg);
                    float fade = Mathf.Clamp01((m.until - Time.time) * 2f);
                    float beat = m.level == ThreatSense.Level.Striking ? .7f + .3f * Mathf.Sin(Time.unscaledTime * 18f) : 1f;
                    image.color = m.level switch
                    {
                        ThreatSense.Level.Striking => new Color(1f, .15f, .1f, .95f * fade * beat),
                        ThreatSense.Level.Spotted => new Color(1f, .78f, .2f, .9f * fade),
                        _ => new Color(.85f, .85f, .8f, .45f * fade),
                    };
                    float scale = m.level == ThreatSense.Level.Striking ? 1.35f : m.level == ThreatSense.Level.Spotted ? 1.1f : .8f;
                    image.rectTransform.localScale = Vector3.one * scale;
                }
            for (int i = used; i < MarkerPool; i++)
                markers[i].enabled = false;
        }

        /// <summary>Angle around the screen centre (radians, 0 = straight ahead, π = behind).</summary>
        static float ScreenAngle(Camera cam, Vector3 world)
        {
            Vector3 local = cam.transform.InverseTransformPoint(world);
            return Mathf.Atan2(local.x, local.z);
        }

        RawImage Raw(string name, Texture2D texture, bool stretch)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            image.rectTransform.SetParent(root, false);
            if (stretch)
                Stretch(image.rectTransform);
            image.texture = texture;
            image.raycastTarget = false;
            image.color = Color.clear;
            return image;
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        static Texture2D Vignette()
        {
            if (vignetteTexture != null) return vignetteTexture;
            const int size = 256;
            vignetteTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (size - 1f) * 2f - 1f, v = y / (size - 1f) * 2f - 1f;
                    float d = Mathf.Sqrt(u * u * .9f + v * v * 1.1f);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, 1.25f, d));
                    px[y * size + x] = new Color(1, 1, 1, a);
                }
            vignetteTexture.SetPixels32(px);
            vignetteTexture.Apply();
            return vignetteTexture;
        }

        static Texture2D Chevron()
        {
            if (chevronTexture != null) return chevronTexture;
            const int size = 64;
            chevronTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // A thick upward-pointing chevron with soft edges.
                    float u = (x - 31.5f) / 31.5f, v = (y - 31.5f) / 31.5f;
                    float outer = v - (.9f - Mathf.Abs(u) * 1.25f);
                    float inner = v - (.25f - Mathf.Abs(u) * 1.25f);
                    float a = Mathf.Clamp01(.5f - outer * 10f) * Mathf.Clamp01(.5f + inner * 10f) * Mathf.Clamp01((1f - Mathf.Abs(u)) * 6f);
                    px[y * size + x] = new Color(1, 1, 1, a);
                }
            chevronTexture.SetPixels32(px);
            chevronTexture.Apply();
            return chevronTexture;
        }

        static Texture2D Arc()
        {
            if (arcTexture != null) return arcTexture;
            const int w = 256, h = 128;
            arcTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // A crescent bulging outward (upward), brightest in the middle.
                    float u = (x - w * .5f) / (w * .5f), v = y / (float)h;
                    float curve = 1f - u * u * .55f;
                    float band = 1f - Mathf.Abs(v - curve * .62f) / .14f;
                    float a = Mathf.Clamp01(band) * Mathf.Clamp01(1f - Mathf.Abs(u)) * 1.4f;
                    px[y * w + x] = new Color(1, 1, 1, Mathf.Clamp01(a));
                }
            arcTexture.SetPixels32(px);
            arcTexture.Apply();
            return arcTexture;
        }
    }
}
