using System.Collections;
using UnityEngine;

namespace ChronoWild.Survival
{
    [DisallowMultipleComponent]
    public sealed class FellableTree : MonoBehaviour
    {
        [Min(1)] public int requiredStrikes = 4;
        [Min(1)] public int logYield = 3;
        int RequiredStrikes => requiredStrikes;
        int strikes;

        // Forest trees become fellable only when an axe first touches them: thousands of trees
        // cost nothing until then (no extra components, no per-frame work).
        static readonly (string name, int strikes, int logs)[] Species =
        {
            ("ButtressConifer", 6, 4),
            ("Conifer", 4, 3),
            ("Ginkgo_Jungle", 3, 2),
            ("TreeFern", 2, 1),
        };

        /// <summary>The fellable tree this collider belongs to, adding one to a forest tree on first contact.</summary>
        public static FellableTree For(Collider collider)
        {
            if (collider == null)
                return null;
            var tree = collider.GetComponentInParent<FellableTree>();
            if (tree != null)
                return tree;
            var root = collider.GetComponentInParent<LODGroup>();
            if (root == null || root.gameObject.isStatic || !IsSpecies(root.name, out int strikes, out int logs))
                return null;
            tree = root.gameObject.AddComponent<FellableTree>();
            tree.requiredStrikes = strikes;
            tree.logYield = logs;
            return tree;
        }

        /// <summary>Hides the forest tree standing at <paramref name="spot"/> (loading a save).</summary>
        public static FellableTree FindAt(Vector3 spot)
        {
            foreach (var c in Physics.OverlapSphere(spot + Vector3.up, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var tree = For(c);
                if (tree != null && !tree.Falling && (Flat(tree.transform.position - spot)).sqrMagnitude < .6f)
                    return tree;
            }
            return null;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        static bool IsSpecies(string name, out int strikes, out int logs)
        {
            foreach (var s in Species)
                if (name.Contains(s.name))
                {
                    strikes = s.strikes;
                    logs = s.logs;
                    return true;
                }
            strikes = logs = 0;
            return false;
        }
        public bool Falling { get; private set; }
        public int Remaining => RequiredStrikes - strikes;

        /// <summary>Removes the tree at once (a saved game where it was already felled).</summary>
        public void MarkFelled()
        {
            Falling = true;
            strikes = RequiredStrikes;
            gameObject.SetActive(false);
        }

        public bool Strike(Vector3 direction, System.Action<Vector3, Vector3, float> onFelled, int power = 1)
        {
            if (Falling)
                return false;
            if (shake != null)
            {
                StopCoroutine(shake);
                shake = null;
                transform.SetPositionAndRotation(restPosition, restRotation);
            }
            strikes = Mathf.Min(RequiredStrikes, strikes + Mathf.Max(1, power));
            if (strikes < RequiredStrikes)
                return true;

            Falling = true;
            var capsule = GetComponent<CapsuleCollider>();
            float trunkRadius = capsule != null ? capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : .48f;
            foreach (var collider in GetComponentsInChildren<Collider>())
                collider.enabled = false;
            StartCoroutine(Fall(direction, Mathf.Clamp(trunkRadius, .28f, .68f), onFelled));
            return true;
        }

        // ---------------------------------------------------------------- chopping feedback
        Coroutine shake;
        Vector3 restPosition;
        Quaternion restRotation;
        Transform notch;
        float notchHeight = float.NaN, surfaceRadius = float.NaN;
        Vector3 notchFacing;
        static Material notchDark, notchCrease, notchLight;

        float TrunkRadius()
        {
            var capsule = GetComponent<CapsuleCollider>();
            float r = capsule != null ? capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : .4f;
            return Mathf.Clamp(r, .18f, .7f);
        }

        /// <summary>
        /// Opens (and with each blow widens and deepens) a notch on the side facing the player at the
        /// height of the first blow, and makes the whole tree shudder.
        /// </summary>
        public void Wound(Vector3 point, Vector3 direction, Material freshWood)
        {
            if (Falling)
                return;
            float radius = TrunkRadius();
            Vector3 trunk = transform.position;
            if (float.IsNaN(notchHeight))
            {
                notchHeight = Mathf.Clamp(point.y - trunk.y, .3f, 3f);
                Vector3 facing = Vector3.ProjectOnPlane(-direction, Vector3.up);
                notchFacing = facing.sqrMagnitude > .001f ? facing.normalized : -transform.forward;
            }
            if (float.IsNaN(surfaceRadius))
                surfaceRadius = SurfaceRadius(notchFacing, notchHeight, radius);
            float progress = Mathf.Clamp01(strikes / (float)RequiredStrikes);
            if (notch != null)
                Destroy(notch.gameObject);
            notch = BuildNotch(surfaceRadius, progress, freshWood).transform;
            // The notch mesh is built around the trunk axis at local (0, 0, -radius): put its origin on the bark.
            notch.SetPositionAndRotation(trunk + Vector3.up * notchHeight + notchFacing * surfaceRadius, Quaternion.LookRotation(notchFacing));
            notch.SetParent(transform, true);

            restPosition = transform.position;
            restRotation = transform.rotation;
            shake = StartCoroutine(Shudder(-notchFacing, .6f + .5f * progress));
        }

        /// <summary>
        /// Distance from the trunk axis to the visible bark toward <paramref name="facing"/> at that
        /// height, read from the readable trunk mesh (the collider is only an approximation).
        /// </summary>
        // Reading a big trunk mesh allocates its whole vertex array: share one buffer between trees.
        static readonly System.Collections.Generic.List<Vector3> vertexBuffer = new System.Collections.Generic.List<Vector3>(4096);

        float SurfaceRadius(Vector3 facing, float height, float fallback)
        {
            float best = 0;
            Vector3 axis = transform.position;
            float y = axis.y + height;
            foreach (var filter in GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable || filter.name != "Wood")
                    continue;
                var matrix = filter.transform.localToWorldMatrix;
                mesh.GetVertices(vertexBuffer);
                foreach (var local in vertexBuffer)
                {
                    Vector3 p = matrix.MultiplyPoint3x4(local);
                    if (Mathf.Abs(p.y - y) > .2f)
                        continue;
                    Vector3 flat = new Vector3(p.x - axis.x, 0, p.z - axis.z);
                    float along = Vector3.Dot(flat, facing);
                    if (along > best && along > flat.magnitude * .93f)
                        best = along;
                }
                break; // LOD0 is enough.
            }
            return best > .05f ? Mathf.Min(best, fallback * 2f) : fallback;
        }

        GameObject BuildNotch(float radius, float progress, Material freshWood)
        {
            if (notchDark == null)
            {
                notchDark = new Material(freshWood) { name = "Corte (cara superior)" };
                notchDark.color = new Color(.5f, .37f, .24f);
                notchLight = new Material(freshWood) { name = "Corte (cara inferior)" };
                notchLight.color = new Color(.66f, .5f, .34f);
                notchCrease = new Material(freshWood) { name = "Corte (fondo)" };
                notchCrease.color = new Color(.2f, .12f, .06f);
            }
            float half = Mathf.Lerp(16f, 58f, progress) * Mathf.Deg2Rad;
            float top = .035f + .085f * progress, bottom = .022f + .045f * progress;
            float crease = .006f + .006f * progress;
            float r = radius + .006f;
            const int steps = 14;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var upper = new System.Collections.Generic.List<int>();
            var lower = new System.Collections.Generic.List<int>();
            var middle = new System.Collections.Generic.List<int>();
            // Rows: top edge, crease top, crease bottom, bottom edge; on the trunk's surface around
            // the facing direction (local +Z), centred on the trunk axis at local (0, 0, -radius).
            float[] rowY = { 1, 0, 0, -1 };
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.Lerp(-half, half, i / (float)steps);
                float lens = Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(a / half, 2)));
                Vector3 outward = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
                Vector3 surface = outward * r + new Vector3(0, 0, -radius);
                float[] y = { top * lens, crease * lens, -crease * lens, -bottom * lens };
                Vector3[] n =
                {
                    (outward * .85f + Vector3.down * .5f).normalized,
                    (outward * .85f + Vector3.down * .5f).normalized,
                    (outward * .85f + Vector3.up * .5f).normalized,
                    (outward * .85f + Vector3.up * .5f).normalized,
                };
                for (int row = 0; row < 4; row++)
                {
                    vertices.Add(surface + Vector3.up * y[row]);
                    normals.Add(n[row]);
                }
            }
            for (int i = 0; i < steps; i++)
            {
                int a = i * 4, b = (i + 1) * 4;
                void Quad(System.Collections.Generic.List<int> list, int row)
                {
                    // Clockwise seen from outside the trunk.
                    list.Add(a + row); list.Add(b + row + 1); list.Add(b + row);
                    list.Add(a + row); list.Add(a + row + 1); list.Add(b + row + 1);
                }
                Quad(upper, 0);
                Quad(middle, 1);
                Quad(lower, 2);
            }
            var mesh = new Mesh { name = "Muesca de tala" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(upper, 0);
            mesh.SetTriangles(middle, 1);
            mesh.SetTriangles(lower, 2);
            mesh.RecalculateBounds();
            var go = new GameObject("Muesca de tala");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { notchDark, notchCrease, notchLight };
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        IEnumerator Shudder(Vector3 away, float strength)
        {
            Vector3 axis = Vector3.Cross(Vector3.up, away);
            Vector3 pivot = restPosition;
            for (float t = 0; t < .7f; t += Time.deltaTime)
            {
                float k = Mathf.Sin(t * 38f) * Mathf.Exp(-t * 6f) * strength;
                var tilt = Quaternion.AngleAxis(1.1f * k, axis);
                transform.SetPositionAndRotation(pivot + tilt * (restPosition - pivot), tilt * restRotation);
                yield return null;
            }
            transform.SetPositionAndRotation(restPosition, restRotation);
            shake = null;
        }

        IEnumerator Fall(Vector3 direction, float radius, System.Action<Vector3, Vector3, float> onFelled)
        {
            Vector3 ground = transform.position;
            Vector3 pivot = ground + Vector3.up * .43f;
            Vector3 fall = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            if (fall.sqrMagnitude < .01f)
                fall = transform.forward;
            Vector3 axis = Vector3.Cross(Vector3.up, fall);
            Quaternion start = transform.rotation;
            bool landed = false;
            const float duration = 2.85f;
            for (float elapsed = 0; elapsed < duration; elapsed += Time.deltaTime)
            {
                float t = elapsed / duration;
                float angle;
                if (t < .16f)
                {
                    float tension = t / .16f;
                    angle = 4f * tension + Mathf.Sin(tension * Mathf.PI * 2f) * 1.25f;
                }
                else if (t < .88f)
                {
                    float fallProgress = Mathf.InverseLerp(.16f, .88f, t);
                    angle = Mathf.Lerp(4f, 87f, fallProgress * fallProgress);
                }
                else
                {
                    float settle = Mathf.InverseLerp(.88f, 1f, t);
                    angle = 87f - Mathf.Sin(settle * Mathf.PI) * (1f - settle) * 4.25f;
                }
                if (!landed && t >= .88f)
                {
                    SurvivalSounds.Play(Cue.Timber, .86f, ground + fall * 3f);
                    landed = true;
                }
                ApplyTilt(angle);
                yield return null;
            }
            ApplyTilt(87f);

            void ApplyTilt(float degrees)
            {
                var tilt = Quaternion.AngleAxis(degrees, axis);
                transform.SetPositionAndRotation(pivot + tilt * (ground - pivot), tilt * start);
            }

            onFelled?.Invoke(ground, fall, radius);
            gameObject.SetActive(false);
        }
    }
}
