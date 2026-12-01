using ChronoWild.Prototype;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChronoWild.Survival
{
    /// <summary>
    /// Ranged weapons: the spear can be thrown (right click) and picked up again, and the bow
    /// shoots arrows (hold click to draw, release to shoot; a full draw flies further and hits
    /// harder). Arrows that land can be recovered unless they break.
    /// </summary>
    public sealed partial class SurvivalRun
    {
        const int ArrowsPerCraft = 5;
        const float FullDraw = .8f;
        int arrows;
        float bowDraw;
        bool drawing;
        GameObject thrownSpear;
        LineRenderer bowString;
        Transform nockedArrow;

        internal int Arrows => arrows;
        /// <summary>True while the spear is lying somewhere after a throw (it still counts as owned for saving).</summary>
        internal bool SpearThrown => thrownSpear != null;

        // ------------------------------------------------------------------ spear
        void ThrowSpear(Transform eye, Vector3 origin)
        {
            if (Stamina < .14f)
            {
                Notify("Necesitas recuperar resistencia para lanzar.");
                return;
            }
            Stamina = Mathf.Max(0, Stamina - .14f);
            owned.Remove(Tool.Spear);
            Equip(Tool.None);
            SurvivalSounds.Play(Cue.Swing, .45f, pitch: .8f);

            var spear = spearPrefab != null ? Instantiate(spearPrefab) : BuildSpearModel();
            spear.name = "Lanza lanzada";
            foreach (var c in spear.GetComponentsInChildren<Collider>()) Destroy(c);
            spear.transform.position = origin + eye.forward * .6f + eye.right * .18f - eye.up * .05f;
            var flight = spear.AddComponent<Projectile>();
            flight.velocity = eye.forward * 23f + Vector3.up * 1.2f;
            flight.radius = .07f;
            flight.drag = .08f;
            flight.ignore = transform;
            flight.Hit = (hit, velocity) => SpearLanded(spear, hit, velocity, origin);
            flight.Expired = (position, velocity) => LeavePickup(spear, position, velocity, "spear", "Lanza", true);
            thrownSpear = spear;
            Notify("¡Lanza lanzada! Ve a recogerla con E.");
        }

        void SpearLanded(GameObject spear, RaycastHit hit, Vector3 velocity, Vector3 thrower)
        {
            int damage = 4;
            if (HitCreature(hit, velocity, damage, thrower, "lanza"))
            {
                // It bounces off and drops next to the animal.
                LeavePickup(spear, hit.point - velocity.normalized * .4f, Vector3.down, "spear", "Lanza", false);
                return;
            }
            SurvivalSounds.Play(Cue.Impact, .5f, hit.point, 1.3f);
            // Only the ground holds it upright; off a trunk or a rock it bounces and drops at its foot
            // (stuck inside a trunk the tree itself would hide the pickup).
            bool ground = hit.collider is TerrainCollider;
            LeavePickup(spear, hit.point - velocity.normalized * (ground ? .25f : .6f), velocity, "spear", "Lanza", ground);
        }

        // ------------------------------------------------------------------ bow
        void UpdateBow(Transform eye, Vector3 origin, bool ready)
        {
            var mouse = Mouse.current;
            if (!ready || mouse == null)
            {
                drawing = false;
                bowDraw = 0;
                return;
            }
            if (arrows <= 0)
            {
                Hint = "Sin flechas · fabrícalas en la mochila (P) o recógelas";
                drawing = false;
                return;
            }
            if (mouse.leftButton.wasPressedThisFrame && Stamina > .05f)
            {
                drawing = true;
                bowDraw = 0;
                SurvivalSounds.Play(Cue.Rustle, .2f, pitch: 1.6f);
            }
            if (drawing)
            {
                bowDraw = Mathf.Min(FullDraw, bowDraw + Time.deltaTime);
                Stamina = Mathf.Max(0, Stamina - Time.deltaTime * .04f);
                Hint = bowDraw >= FullDraw ? $"Tensión máxima · suelta para disparar ({arrows} flechas)" : $"Tensando… ({arrows} flechas)";
                if (!mouse.leftButton.isPressed)
                {
                    drawing = false;
                    if (bowDraw > .12f)
                        ShootArrow(eye, origin, bowDraw / FullDraw);
                    bowDraw = 0;
                }
            }
            else
                Hint ??= $"Mantén clic para tensar el arco · {arrows} flechas";
        }

        void ShootArrow(Transform eye, Vector3 origin, float power)
        {
            arrows--;
            SurvivalSounds.Play(Cue.Swing, .35f, pitch: 1.7f);
            var arrow = BuildArrowModel();
            arrow.name = "Flecha";
            arrow.transform.position = origin + eye.forward * .7f;
            var flight = arrow.AddComponent<Projectile>();
            flight.velocity = eye.forward * Mathf.Lerp(16f, 44f, power) + Vector3.up * .3f;
            flight.radius = .03f;
            flight.drag = .03f;
            flight.modelAxis = Vector3.forward;
            flight.lifetime = 5f;
            flight.ignore = transform;
            int damage = power > .95f ? 3 : 2;
            flight.Hit = (hit, velocity) =>
            {
                if (HitCreature(hit, velocity, damage, origin, "flecha"))
                {
                    // Arrows that hit an animal break or stay in it: gone.
                    Destroy(arrow);
                    return;
                }
                SurvivalSounds.Play(Cue.Impact, .3f, hit.point, 1.8f);
                bool broke = Random.value < .3f;
                if (broke)
                {
                    Notify("La flecha se rompió.");
                    Destroy(arrow, .1f);
                    return;
                }
                bool ground = hit.collider is TerrainCollider;
                LeavePickup(arrow, hit.point - velocity.normalized * (ground ? .15f : .5f), velocity, "arrow", "Flecha", ground);
            };
            flight.Expired = (position, velocity) => Destroy(arrow);
        }

        // ------------------------------------------------------------------ shared
        bool HitCreature(RaycastHit hit, Vector3 velocity, int damage, Vector3 from, string weapon)
        {
            var dino = hit.collider.GetComponentInParent<Dryosaur>();
            if (dino != null && !dino.IsDead)
            {
                SurvivalSounds.Play(Cue.Impact, .7f, hit.point);
                dino.TakeHit(damage, from);
                Game.HitReaction.Play(dino.transform, hit.point, velocity.normalized, dino.IsDead, true);
                Notify(dino.IsDead ? $"¡Cazado con la {weapon}! Recoge la carne." : $"¡Le diste con la {weapon}!");
                return true;
            }
            var raptor = hit.collider.GetComponentInParent<DinoAI>();
            if (raptor != null && !raptor.IsDead)
            {
                SurvivalSounds.Play(Cue.Impact, .7f, hit.point);
                raptor.TakeHit(damage, from);
                Game.HitReaction.Play(raptor.transform, hit.point, velocity.normalized, raptor.IsDead, true);
                Notify(raptor.IsDead ? "¡Raptor abatido!" : $"¡Le diste al raptor con la {weapon}!");
                return true;
            }
            return false;
        }

        /// <summary>Leaves a landed spear or arrow where it fell, stuck in at an angle, as an E pickup.</summary>
        void LeavePickup(GameObject item, Vector3 position, Vector3 velocity, string id, string label, bool stuck)
        {
            if (item == null)
                return;
            var flight = item.GetComponent<Projectile>();
            if (flight != null) Destroy(flight);
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                float ground = terrain.SampleHeight(position) + terrain.transform.position.y;
                if (position.y < ground + .05f || !stuck)
                    position.y = ground + (stuck ? .05f : .06f);
            }
            item.transform.position = position;
            Vector3 axis = id == "arrow" ? Vector3.forward : Vector3.up;
            Vector3 dir = stuck && velocity.sqrMagnitude > .01f ? velocity.normalized : Quaternion.Euler(0, Random.Range(0, 360f), 0) * Vector3.forward;
            if (!stuck) dir = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
            item.transform.rotation = Quaternion.FromToRotation(axis, dir);
            if (stuck)
                // Buried a little: the tip is in the ground or the trunk.
                item.transform.position += dir * (id == "arrow" ? .12f : .3f);
            var pickup = item.AddComponent<ResourcePickup>();
            pickup.itemId = id;
            pickup.displayName = label;
            pickup.interactDistance = 2.8f;
            pickup.amount = 1;
            dropPickups.Add(pickup);
        }

        /// <summary>E on a landed spear or arrow. Returns false for any other pickup.</summary>
        bool GatherWeapon(ResourcePickup pickup)
        {
            if (pickup.itemId == "spear")
            {
                owned.Add(Tool.Spear);
                thrownSpear = null;
                Equip(Tool.Spear);
                SurvivalSounds.Play(Cue.Rustle, .35f);
                Notify("Recuperaste la lanza · clic derecho para lanzarla de nuevo");
            }
            else if (pickup.itemId == "arrow")
            {
                arrows++;
                SurvivalSounds.Play(Cue.Rustle, .25f, pitch: 1.5f);
                Notify($"+1 flecha ({arrows})");
            }
            else
                return false;
            FieldNotes.Mark(pickup.itemId == "arrow" ? "Flecha" : "Lanza");
            dropPickups.Remove(pickup);
            Destroy(pickup.gameObject);
            return true;
        }

        static bool IsWeaponPickup(string id) => id == "spear" || id == "arrow";

        // ------------------------------------------------------------------ models (built from primitives)
        GameObject BuildSpearModel()
        {
            var root = new GameObject("Lanza");
            NoCollider(Shape(root.transform, PrimitiveType.Cylinder, Vector3.up * .9f, new Vector3(.035f, .9f, .035f), Quaternion.identity, woodMaterial));
            NoCollider(Shape(root.transform, PrimitiveType.Cube, Vector3.up * 1.86f, new Vector3(.06f, .16f, .02f), Quaternion.Euler(0, 0, 45), stoneMaterial));
            return root;
        }

        GameObject BuildArrowModel()
        {
            // Points along +Z: shaft, stone tip, fibre fletching.
            var root = new GameObject("Flecha");
            NoCollider(Shape(root.transform, PrimitiveType.Cylinder, Vector3.zero, new Vector3(.012f, .36f, .012f), Quaternion.Euler(90, 0, 0), woodMaterial));
            NoCollider(Shape(root.transform, PrimitiveType.Cube, Vector3.forward * .38f, new Vector3(.025f, .025f, .06f), Quaternion.Euler(0, 0, 45), stoneMaterial));
            NoCollider(Shape(root.transform, PrimitiveType.Cube, Vector3.back * .3f, new Vector3(.002f, .045f, .09f), Quaternion.identity, fiberMaterial));
            NoCollider(Shape(root.transform, PrimitiveType.Cube, Vector3.back * .3f, new Vector3(.045f, .002f, .09f), Quaternion.identity, fiberMaterial));
            foreach (var r in root.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root;
        }

        void CreateBow(Transform eye)
        {
            held = new GameObject("Arco").transform;
            held.SetParent(eye, false);
            // A curved limb from short wooden segments, held upright in the left of the view.
            const int segments = 9;
            const float height = 1.1f, bend = .16f;
            Vector3 Point(float t) => new Vector3(0, (t - .5f) * height, Mathf.Sin(t * Mathf.PI) * bend);
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = Point(i / (float)segments), b = Point((i + 1) / (float)segments);
                float thickness = Mathf.Lerp(.028f, .016f, Mathf.Abs(i - segments * .5f) / (segments * .5f));
                var limb = Shape(held, PrimitiveType.Cylinder, (a + b) * .5f, new Vector3(thickness, (b - a).magnitude * .5f + .004f, thickness),
                    Quaternion.FromToRotation(Vector3.up, b - a), woodMaterial);
                NoCollider(limb);
            }
            NoCollider(Shape(held, PrimitiveType.Cylinder, Vector3.zero, new Vector3(.04f, .07f, .04f), Quaternion.identity, fiberMaterial));
            bowString = new GameObject("Cuerda").AddComponent<LineRenderer>();
            bowString.transform.SetParent(held, false);
            bowString.useWorldSpace = false;
            bowString.positionCount = 3;
            bowString.widthMultiplier = .004f;
            bowString.sharedMaterial = fiberMaterial;
            bowString.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            nockedArrow = BuildArrowModel().transform;
            nockedArrow.SetParent(held, false);
            nockedArrow.localRotation = Quaternion.identity;
            UpdateBowPose();
        }

        /// <summary>The string pulls back (and the nocked arrow with it) as the bow is drawn.</summary>
        void UpdateBowPose()
        {
            if (bowString == null)
                return;
            float pull = drawing ? bowDraw / FullDraw : 0;
            Vector3 top = new Vector3(0, .55f, 0), bottom = new Vector3(0, -.55f, 0);
            Vector3 middle = new Vector3(0, 0, -.04f - .34f * pull);
            bowString.SetPosition(0, top);
            bowString.SetPosition(1, middle);
            bowString.SetPosition(2, bottom);
            if (nockedArrow != null)
            {
                nockedArrow.gameObject.SetActive(arrows > 0);
                nockedArrow.localPosition = middle + Vector3.forward * .36f;
            }
        }

        static void NoCollider(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
        }
    }
}
