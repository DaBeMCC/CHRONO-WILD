using UnityEditor;
using UnityEngine;

namespace ChronoWild.EditorTools
{
    // Project UVs in the bind pose. The pattern then travels with the skinned vertices.
    sealed class TRexSkinImporter : AssetPostprocessor
    {
        void OnPostprocessModel(GameObject root)
        {
            if (assetPath != "Assets/ThirdParty/Quaternius/Dinosaurs/Trex.fbx") return;
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                Mesh mesh = skin.sharedMesh;
                if (!mesh || mesh.uv.Length != 0) continue;
                var positions = mesh.vertices;
                var uv = new Vector2[positions.Length];
                var bounds = mesh.bounds;
                float size = Mathf.Max(bounds.size.x,bounds.size.y,bounds.size.z);
                for (int i = 0; i < uv.Length; i++)
                {
                    Vector3 p = (positions[i] - bounds.center) / size;
                    uv[i] = new Vector2(p.z + p.x * .46f, p.y + p.x * .31f) * 3f;
                }
                mesh.uv = uv;
                mesh.RecalculateTangents();
            }
        }
    }
}
