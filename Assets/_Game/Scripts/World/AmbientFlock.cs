using UnityEngine;

namespace ChronoWild.World
{
    /// <summary>
    /// Keeps a group of flying creatures wandering over an area: each follows its own looping path
    /// made of a few overlapping circles, so no two trace the same route and none ever lands.
    /// </summary>
    public class AmbientFlock : MonoBehaviour
    {
        public Mesh mesh;
        public Material material;
        public int count = 8;
        public Vector3 center;
        [Tooltip("Horizontal size of the area (m).")]
        public float radius = 90f;
        [Tooltip("Lowest and highest flight height above the center (m).")]
        public Vector2 height = new Vector2(20f, 60f);
        [Tooltip("Flight speed (m/s).")]
        public Vector2 speed = new Vector2(8f, 13f);
        public Vector2 scale = new Vector2(1f, 1.6f);
        [Tooltip("How sharply the creature banks into turns.")]
        public float banking = 30f;
        public int seed = 1;
        [Tooltip("Hides the creatures at night and in rain.")]
        public bool fairWeatherOnly = true;

        struct Agent
        {
            public Transform transform;
            public float phaseA, phaseB, rateA, rateB, radiusA, radiusB, heightPhase, heightRate;
        }

        Agent[] agents;
        MeshRenderer[] renderers;
        bool visible = true;
        Mesh reptileMesh;

        // The shared silhouette has an upper bill. Add a tapered lower bill with
        // green vertex weights measured from its hinge for the feeding animation.
        Mesh WithLowerBill()
        {
            var result = Instantiate(mesh);
            var points = new System.Collections.Generic.List<Vector3>(mesh.vertices);
            var colors = new System.Collections.Generic.List<Color>(mesh.colors);
            var normals = new System.Collections.Generic.List<Vector3>(mesh.normals);
            var faces = new System.Collections.Generic.List<int>(mesh.triangles);
            int first = points.Count;
            points.AddRange(new[] { new Vector3(-.075f,-.025f,.73f), new Vector3(.075f,-.025f,.73f),
                new Vector3(0,-.13f,.82f), new Vector3(0,-.025f,1.52f) });
            colors.AddRange(new[]{Color.black,Color.black,new Color(0,.1f,0),Color.green});
            normals.AddRange(new[]{Vector3.left,Vector3.right,Vector3.down,Vector3.forward});
            foreach (int i in new[]{0,2,3, 1,3,2, 0,3,1, 0,1,2}) faces.Add(first+i);
            result.SetVertices(points);
            result.SetColors(colors);
            result.SetNormals(normals);
            result.SetTriangles(faces,0);
            result.bounds = new Bounds(result.bounds.center,result.bounds.size + Vector3.up * 2f);
            return result;
        }

        void OnDestroy()
        {
            if (reptileMesh) Destroy(reptileMesh);
        }

        void Start()
        {
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            if (mesh && material && material.HasProperty("_FlapRate") && scale.x >= 1f)
                reptileMesh = WithLowerBill();
            var properties = new MaterialPropertyBlock();
            agents = new Agent[count];
            renderers = new MeshRenderer[count];
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Creature " + i);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = reptileMesh ? reptileMesh : mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderers[i] = renderer;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localScale = Vector3.one * Mathf.Lerp(scale.x, scale.y, R());
                float radiusA = radius * Mathf.Lerp(0.35f, 0.7f, R()), radiusB = radius * Mathf.Lerp(0.1f, 0.3f, R());
                float v = Mathf.Lerp(speed.x, speed.y, R());
                float rateA = v / radiusA * (R() < 0.5f ? 1f : -1f);
                agents[i] = new Agent
                {
                    transform = go.transform,
                    phaseA = R() * Mathf.PI * 2f,
                    phaseB = R() * Mathf.PI * 2f,
                    rateA = rateA,
                    rateB = rateA * Mathf.Lerp(1.7f, 2.9f, R()),
                    radiusA = radiusA,
                    radiusB = radiusB,
                    heightPhase = R() * Mathf.PI * 2f,
                    heightRate = Mathf.Lerp(0.08f, 0.2f, R())
                };
                properties.SetFloat("_FlightPhase", agents[i].phaseA);
                properties.SetFloat("_HuntPhase", agents[i].heightPhase);
                properties.SetFloat("_HuntRate", agents[i].heightRate);
                properties.SetFloat("_Reptile", reptileMesh ? 1f : 0f);
                renderer.SetPropertyBlock(properties);
            }
        }

        Vector3 PositionOf(in Agent a, float t)
        {
            float ta = a.phaseA + a.rateA * t, tb = a.phaseB + a.rateB * t;
            float h = Mathf.Lerp(height.x, height.y, Mathf.Sin(a.heightPhase + a.heightRate * t) * 0.5f + 0.5f);
            return center + new Vector3(Mathf.Cos(ta) * a.radiusA + Mathf.Cos(tb) * a.radiusB, h, Mathf.Sin(ta) * a.radiusA + Mathf.Sin(tb) * a.radiusB);
        }

        void Update()
        {
            var clock = DayNightCycle.Instance;
            var weather = WeatherSystem.Instance;
            bool show = !fairWeatherOnly || ((clock == null || clock.Daylight > 0.3f) && (weather == null || weather.Rain < 0.25f));
            if (show != visible)
            {
                visible = show;
                foreach (var r in renderers)
                    r.enabled = show;
            }
            if (!visible)
                return;
            float t = Time.time;
            for (int i = 0; i < agents.Length; i++)
            {
                ref Agent a = ref agents[i];
                Vector3 now = PositionOf(a, t), next = PositionOf(a, t + 0.25f), after = PositionOf(a, t + 0.5f);
                Vector3 forward = (next - now).normalized;
                Vector3 turn = (after - next).normalized - forward;
                float roll = Mathf.Clamp(Vector3.Dot(turn, Vector3.Cross(Vector3.up, forward)) * banking * 8f, -55f, 55f);
                a.transform.SetPositionAndRotation(now, Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0f, 0f, -roll));
            }
        }
    }
}
