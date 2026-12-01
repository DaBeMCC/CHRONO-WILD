using System.Collections;
using System.Collections.Generic;
using ChronoWild.Player;
using UnityEngine;

namespace ChronoWild.Survival
{
    /// <summary>Keeps a few dryosaurs grazing around the island and replaces the ones that are hunted.</summary>
    public sealed class DryosaurHerd : MonoBehaviour
    {
        public GameObject model;
        public Vector3[] spawnPoints = new Vector3[0];
        [Min(1)] public int population = 8;
        [Tooltip("Seconds before a hunted dryosaur is replaced, out of the player's sight.")]
        public float respawnSeconds = 150f;
        public float minSpawnDistance = 45f;

        readonly List<Dryosaur> living = new List<Dryosaur>();
        Transform player;
        GameObject turtle, croc, salamander;

        void Start()
        {
            var controller = FindAnyObjectByType<DebugFirstPersonController>();
            player = controller ? controller.transform : null;
            if (model == null || spawnPoints.Length == 0)
                return;
            turtle = Resources.Load<GameObject>("Fauna/Glyptops");
            croc = Resources.Load<GameObject>("Fauna/Hoplosuchus");
            salamander = Resources.Load<GameObject>("Fauna/Salamandra");
            if (salamander) population += 3;
            if (turtle) population += 4;
            if (croc) population += 2;
            for (int i = 0; i < population; i++)
                Spawn(spawnPoints[i % spawnPoints.Length], false);
        }

        void Spawn(Vector3 point, bool awayFromPlayer)
        {
            if (awayFromPlayer && player)
            {
                // Pick the first spawn point out of easy reach; skip this round if none is.
                Vector3? far = null;
                foreach (var candidate in Shuffled())
                    if ((candidate - player.position).sqrMagnitude > minSpawnDistance * minSpawnDistance)
                    {
                        far = candidate;
                        break;
                    }
                if (far == null)
                {
                    StartCoroutine(Replace(30f));
                    return;
                }
                point = far.Value;
            }
            var offset = Random.insideUnitCircle * 4f;
            bool shell = turtle && living.FindAll(animal => animal && animal.gameObject.name == "Glyptops").Count < 4;
            bool crocodilian = !shell && croc && living.FindAll(animal => animal && animal.gameObject.name == "Hoplosuchus").Count < 2;
            bool amphibian = !shell && !crocodilian && salamander && living.FindAll(a => a && a.name == "Salamandra").Count < 3;
            bool swamp = shell || crocodilian || amphibian;
            if (swamp)
            {
                // Shore of the ellipse used by IslandBiomeBuilder.
                float angle = Random.value * Mathf.PI * 2f;
                point = new Vector3(462f + 38f * Mathf.Cos(angle), 0, 215f + 51f * Mathf.Sin(angle));
                if (awayFromPlayer && player && Vector3.Distance(point, player.position) < minSpawnDistance)
                {
                    StartCoroutine(Replace(30f));
                    return;
                }
            }
            point += new Vector3(offset.x, 0, offset.y);
            var terrain = Terrain.activeTerrain;
            if (terrain) point.y = terrain.SampleHeight(point) + terrain.transform.position.y;
            if (swamp) point.y = Mathf.Max(point.y, Dryosaur.SwampSurfaceHeight);
            var go = Instantiate(amphibian ? salamander : crocodilian ? croc : shell ? turtle : model, point, Quaternion.Euler(0, Random.Range(0, 360f), 0), transform);
            go.name = amphibian ? "Salamandra" : crocodilian ? "Hoplosuchus" : shell ? "Glyptops" : "Dryosaurus";
            var dino = go.AddComponent<Dryosaur>();
            if (swamp)
            {
                dino.health = 1;
                dino.meatPortions = 1;
                dino.fleeRadius = 8f;
                dino.homeRadius = 5f;
                dino.swampResident = true;
                dino.walkSpeed = shell ? .26f : .65f;
                dino.fleeSpeed = shell ? .65f : 2f;
                var hit = go.GetComponent<CapsuleCollider>();
                hit.center = new Vector3(0, .14f, 0);
                hit.radius = shell ? .2f : .12f;
                hit.height = .92f;
            }
            dino.player = player;
            dino.Died += OnDied;
            living.Add(dino);
        }

        IEnumerable<Vector3> Shuffled()
        {
            var list = new List<Vector3>(spawnPoints);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        void OnDied(Dryosaur dino)
        {
            living.Remove(dino);
            StartCoroutine(Replace(respawnSeconds));
        }

        IEnumerator Replace(float delay)
        {
            yield return new WaitForSeconds(delay);
            if (living.Count < population)
                Spawn(Vector3.zero, true);
        }
    }
}
