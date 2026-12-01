using ChronoWild.Game;
using ChronoWild.Prototype;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ChronoWild.EditorTools
{
    /// <summary>
    /// Builds the T-Rex from the Quaternius CC0 model: loops its clips, makes an Animator
    /// Controller whose states use the names DinoAI plays (Idle, Walk, Run, Attack), a prefab with
    /// a CharacterController + DinoAI + ApexPredator tuned as an apex predator, and places one in
    /// the open scene with the same target and water level as the scene's raptors.
    /// </summary>
    public static class TRexInstaller
    {
        const string ModelPath = "Assets/ThirdParty/Quaternius/Dinosaurs/Trex.fbx";
        const string ControllerPath = "Assets/ChronoWild/Prefabs/TRex.controller";
        const string PrefabPath = "Assets/ChronoWild/Prefabs/TRex.prefab";
        const float ModelScale = .4f; // the model is ~31 m long; a real T-Rex was ~12 m

        [MenuItem("CHRONO WILD/Instalar T-Rex en la escena")]
        public static void InstallMenu() => Debug.Log(Install(new Vector3(200f, 0f, 225f)));

        public static string Install(Vector3 position)
        {
            LoopClips();
            var controller = BuildController();
            var prefab = BuildPrefab(controller);
            return PlaceInScene(prefab, position);
        }

        static void LoopClips()
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
            foreach (var clip in clips)
                clip.loopTime = clip.name.Contains("Idle") || clip.name.Contains("Walk") || clip.name.Contains("Run");
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        static AnimationClip Clip(string part)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
                if (o is AnimationClip c && !c.name.StartsWith("__") && c.name.Contains(part))
                    return c;
            return null;
        }

        static AnimatorController BuildController()
        {
            AssetDatabase.DeleteAsset(ControllerPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var machine = controller.layers[0].stateMachine;
            foreach (var (state, clip) in new[] { ("Idle", "TRex_Idle"), ("Walk", "TRex_Walk"), ("Run", "TRex_Run"), ("Attack", "TRex_Attack"), ("Death", "TRex_Death") })
            {
                var s = machine.AddState(state);
                s.motion = Clip(clip);
                if (state == "Idle") machine.defaultState = s;
            }
            AssetDatabase.SaveAssets();
            return controller;
        }

        static GameObject BuildPrefab(AnimatorController controller)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var root = new GameObject("T-Rex");
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            visual.name = "T-Rex Modelo";
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * ModelScale;
            if (!visual.TryGetComponent<Animator>(out var animator))
                animator = visual.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            // Which way does the model face? Put the head in front (+Z) of the root.
            var head = FindDeep(visual.transform, "Head");
            float yaw = head != null && root.transform.InverseTransformPoint(head.position).z < 0 ? 180f : 0f;

            var cc = root.AddComponent<CharacterController>();
            cc.height = 6f;
            cc.radius = 1.6f;
            cc.center = new Vector3(0, 3.1f, 0);
            cc.slopeLimit = 40f;
            cc.stepOffset = .8f;

            var ai = root.AddComponent<DinoAI>();
            ai.animator = animator;
            ai.patrolSpeed = 1.6f;
            ai.chaseSpeed = 6.3f;            // a sprinting player (7 m/s) can just get away
            ai.mediumRange = 42f;
            ai.closeRange = 22f;
            ai.escapeRange = 34f;
            ai.alertSeconds = 2f;
            ai.escapeSeconds = 6f;
            ai.hitRange = 4.6f;
            ai.hitRecoverySeconds = 2.4f;
            ai.health = 60;
            ai.meatPortions = 10;
            ai.attackDamage = 45;
            ai.killMessage = "Te devoró el T-Rex";
            ai.fearsFire = false; // the apex predator is not scared off by a campfire
            ai.territoryRadius = 75f;
            var so = new SerializedObject(ai);
            so.FindProperty("modelYawOffset").floatValue = yaw;
            so.FindProperty("rotationDegreesPerSecond").floatValue = 110f; // heavy: turns slowly
            so.FindProperty("chaseAnimationSpeed").floatValue = 1f;
            so.FindProperty("acceleration").floatValue = 4f;
            so.FindProperty("deceleration").floatValue = 6f;
            so.FindProperty("maxLean").floatValue = 5f;
            so.ApplyModifiedPropertiesWithoutUndo();
            root.AddComponent<ApexPredator>();

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static string PlaceInScene(GameObject prefab, Vector3 position)
        {
            foreach (var old in Object.FindObjectsByType<ApexPredator>(FindObjectsInactive.Include))
                Object.DestroyImmediate(old.gameObject);
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
                position.y = terrain.SampleHeight(position) + terrain.transform.position.y + .2f;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.position = position;
            instance.transform.rotation = Quaternion.Euler(0, Random.Range(0, 360f), 0);
            var parent = GameObject.Find("40 Raptors");
            if (parent != null) instance.transform.SetParent(parent.transform, true);

            // Same target and sea as the scene's raptors.
            var ai = instance.GetComponent<DinoAI>();
            foreach (var raptor in Object.FindObjectsByType<DinoAI>(FindObjectsInactive.Include))
            {
                if (raptor == ai || raptor.target == null) continue;
                ai.target = raptor.target;
                ai.waterLevel = raptor.waterLevel;
                break;
            }
            EditorUtility.SetDirty(instance);
            EditorSceneManager.MarkSceneDirty(instance.scene);
            EditorSceneManager.SaveScene(instance.scene);
            return $"T-Rex en {instance.transform.position} · objetivo {(ai.target != null ? ai.target.name : "NINGUNO")} · mira hacia {(ai != null ? "ok" : "-")}";
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
