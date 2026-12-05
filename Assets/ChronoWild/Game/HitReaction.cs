using System.Collections;
using System.Collections.Generic;
using ChronoWild.Survival;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>
    /// Makes a weapon hit on a creature read as damage: a spray of blood and drops on the ground,
    /// the body flashes red and flinches away from the blow, a pained cry, a few frames of
    /// hit-stop and a hit marker on the crosshair (bigger and red on a kill).
    /// </summary>
    public sealed class HitReaction : MonoBehaviour
    {
        static HitReaction host;
        static Material bloodMaterial, decalMaterial;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        float markerUntil, markerStart;
        bool markerKill;
        Texture2D white;
        readonly HashSet<Transform> flinching = new HashSet<Transform>();

        static HitReaction Host
        {
            get
            {
                if (host == null)
                {
                    host = new GameObject("Reacción a golpes").AddComponent<HitReaction>();
                    host.gameObject.hideFlags = HideFlags.DontSave;
                }
                return host;
            }
        }

        /// <param name="body">Root of the creature that was hit.</param>
        /// <param name="direction">Direction of the blow (from the player).</param>
        /// <param name="small">Small prey: higher-pitched cry, less blood.</param>
        public static void Play(Transform body, Vector3 point, Vector3 direction, bool killed, bool small)
        {
            var h = Host;
            direction = direction.sqrMagnitude > .001f ? direction.normalized : body.forward;
            h.SprayBlood(point, -direction, killed ? 1.6f : small ? .8f : 1.1f);
            h.StartCoroutine(h.Drops(body, point, direction, killed ? 5 : 3));
            h.StartCoroutine(h.Flash(body));
            if (!h.flinching.Contains(body))
                h.StartCoroutine(h.Flinch(body, direction, killed ? 1.4f : 1f));
            SurvivalSounds.Play(Cue.Snarl, killed ? .85f : .65f, point, small ? Random.Range(1.3f, 1.45f) : Random.Range(.95f, 1.1f));
            h.StartCoroutine(h.HitStop(killed ? .11f : .06f));
            h.markerStart = Time.unscaledTime;
            h.markerUntil = Time.unscaledTime + (killed ? .45f : .25f);
            h.markerKill = killed;
        }

        void SprayBlood(Vector3 point, Vector3 normal, float amount)
        {
            if (bloodMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                bloodMaterial = new Material(shader) { name = "Sangre (partículas)" };
                bloodMaterial.SetColor(BaseColor, Color.white);
                // Soft round droplet, alpha blended.
                var drop = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 32; x++)
                    {
                        float d = new Vector2(x - 15.5f, y - 15.5f).magnitude / 15.5f;
                        float a = Mathf.Clamp01((1 - d) * 2.2f);
                        drop.SetPixel(x, y, new Color(1, 1, 1, a * a));
                    }
                drop.Apply();
                bloodMaterial.SetTexture("_BaseMap", drop);
                bloodMaterial.mainTexture = drop;
                bloodMaterial.SetFloat("_Surface", 1);
                bloodMaterial.SetFloat("_Blend", 0);
                bloodMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                bloodMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                bloodMaterial.SetFloat("_ZWrite", 0);
                bloodMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                bloodMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            var go = new GameObject("Sangre");
            go.transform.SetPositionAndRotation(point, Quaternion.LookRotation(normal + Vector3.up * .35f));
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = .2f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.5f, 1.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(.04f, .11f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(.16f, .005f, .005f), new Color(.32f, .015f, .01f));
            main.gravityModifier = 1.2f;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;
            var emission = ps.emission;
            emission.rateOverTime = 0;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0, (short)(40 * amount), (short)(60 * amount)), new ParticleSystem.Burst(.05f, (short)(12 * amount), (short)(20 * amount)) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 38;
            shape.radius = .03f;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 1, 1, .3f));
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = bloodMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = .04f;
            renderer.lengthScale = 1.4f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
        }

        IEnumerator Drops(Transform body, Vector3 point, Vector3 direction, int count)
        {
            if (decalMaterial == null)
            {
                decalMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Sangre (suelo)" };
                decalMaterial.SetColor(BaseColor, new Color(.13f, .008f, .006f));
                decalMaterial.SetFloat("_Smoothness", .8f);
            }
            var drops = new List<Transform>();
            for (int i = 0; i < count; i++)
            {
                Vector3 from = point + direction * Random.Range(.2f, 1.2f) + Random.insideUnitSphere * .5f + Vector3.up;
                if (!Physics.Raycast(from, Vector3.down, out var hit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.collider.transform.IsChildOf(body) || hit.collider.GetComponentInParent<CharacterController>() != null || hit.collider.attachedRigidbody != null)
                    continue;
                var drop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                drop.name = "Mancha de sangre";
                Destroy(drop.GetComponent<Collider>());
                drop.GetComponent<Renderer>().sharedMaterial = decalMaterial;
                drop.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float r = Random.Range(.06f, .18f);
                drop.transform.SetPositionAndRotation(hit.point + hit.normal * .006f,
                    Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0, Random.Range(0, 360f), 0));
                drop.transform.localScale = new Vector3(r, .002f, r * Random.Range(.6f, 1f));
                drops.Add(drop.transform);
            }
            yield return new WaitForSeconds(30f);
            foreach (var d in drops)
                if (d != null) Destroy(d.gameObject);
        }

        static readonly Dictionary<Material, Material> flashCopies = new Dictionary<Material, Material>();
        static readonly Dictionary<Material, Material> sourceOf = new Dictionary<Material, Material>();

        /// <summary>
        /// Tints the body red for a moment by swapping in red copies of its materials (property
        /// blocks are ignored by the GPU Resident Drawer).
        /// </summary>
        IEnumerator Flash(Transform body)
        {
            var renderers = body.GetComponentsInChildren<Renderer>();
            var original = new Material[renderers.Length][];
            var used = new HashSet<Material>();
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] is ParticleSystemRenderer) continue;
                original[r] = renderers[r].sharedMaterials;
                // A flash already running: restore to the real materials, not its red copies.
                for (int i = 0; i < original[r].Length; i++)
                    if (original[r][i] != null && sourceOf.TryGetValue(original[r][i], out var real))
                        original[r][i] = real;
                var swapped = new Material[original[r].Length];
                for (int i = 0; i < swapped.Length; i++)
                {
                    var source = original[r][i];
                    if (source == null) continue;
                    // A cached copy can be destroyed (scene reload, a material that was itself a runtime copy): rebuild it.
                    if (!flashCopies.TryGetValue(source, out var copy) || copy == null)
                    {
                        copy = new Material(source) { name = source.name + " (golpe)" };
                        flashCopies[source] = copy;
                        sourceOf[copy] = source;
                    }
                    swapped[i] = copy;
                    used.Add(copy);
                }
                renderers[r].sharedMaterials = swapped;
            }
            for (float t = 0; t < .2f; t += Time.unscaledDeltaTime)
            {
                float k = 1 - t / .2f;
                foreach (var pair in flashCopies)
                    if (pair.Key != null && pair.Value != null && used.Contains(pair.Value) && pair.Key.HasProperty(BaseColor))
                        pair.Value.SetColor(BaseColor, Color.Lerp(pair.Key.GetColor(BaseColor), new Color(1f, .12f, .08f), k * .8f));
                yield return null;
            }
            for (int r = 0; r < renderers.Length; r++)
                if (renderers[r] != null && original[r] != null)
                    renderers[r].sharedMaterials = original[r];
        }

        /// <summary>Jolts the visible model (not the gameplay root) away from the blow.</summary>
        IEnumerator Flinch(Transform body, Vector3 direction, float strength)
        {
            var anim = body.GetComponentInChildren<Animator>();
            Transform model = anim != null && anim.transform != body ? anim.transform
                : body.childCount > 0 ? body.GetChild(0) : null;
            if (model == null)
                yield break;
            flinching.Add(body);
            Vector3 restPos = model.localPosition;
            Quaternion restRot = model.localRotation;
            Vector3 restScale = model.localScale;
            Vector3 away = body.InverseTransformDirection(Vector3.ProjectOnPlane(direction, Vector3.up)).normalized;
            Vector3 axis = Vector3.Cross(Vector3.up, away);
            const float duration = .32f;
            for (float t = 0; t < duration; t += Time.deltaTime)
            {
                if (model == null) break;
                float p = t / duration;
                // Fast hit, damped wobble back.
                float k = Mathf.Sin(p * Mathf.PI * 2.2f) * Mathf.Exp(-p * 5f) * strength;
                model.localPosition = restPos + away * (.12f * k / Mathf.Max(.01f, body.lossyScale.x));
                model.localRotation = Quaternion.AngleAxis(9f * k, axis) * Quaternion.Euler(0, 6f * k, 0) * restRot;
                model.localScale = Vector3.Scale(restScale, new Vector3(1 + .05f * k, 1 - .06f * k, 1 + .05f * k));
                yield return null;
            }
            if (model != null)
            {
                model.localPosition = restPos;
                model.localRotation = restRot;
                model.localScale = restScale;
            }
            flinching.Remove(body);
        }

        /// <summary>Freezes the game for a moment on an impact (hitstop): the brain reads it as weight.</summary>
        public static void Freeze(float seconds) => Host.StartCoroutine(Host.HitStop(seconds));

        IEnumerator HitStop(float seconds)
        {
            if (Time.timeScale < .99f)
                yield break;
            Time.timeScale = .05f;
            yield return new WaitForSecondsRealtime(seconds);
            if (Time.timeScale < .1f)
                Time.timeScale = 1f;
        }

        void OnGUI()
        {
            if (Time.unscaledTime > markerUntil || Cursor.lockState != CursorLockMode.Locked)
                return;
            if (white == null)
            {
                white = new Texture2D(1, 1);
                white.SetPixel(0, 0, Color.white);
                white.Apply();
            }
            float p = (Time.unscaledTime - markerStart) / (markerUntil - markerStart);
            float scale = Screen.height / 1080f;
            float gap = (9f + 6f * p) * scale, length = (markerKill ? 14f : 10f) * scale, width = 2.5f * scale;
            var center = new Vector2(Screen.width * .5f, Screen.height * .5f);
            GUI.color = markerKill ? new Color(1f, .2f, .15f, 1 - p) : new Color(1f, 1f, 1f, 1 - p);
            var matrix = GUI.matrix;
            for (int i = 0; i < 4; i++)
            {
                GUIUtility.RotateAroundPivot(45 + 90 * i, center);
                GUI.DrawTexture(new Rect(center.x - width * .5f, center.y - gap - length, width, length), white);
                GUI.matrix = matrix;
            }
            GUI.color = Color.white;
        }
    }
}
