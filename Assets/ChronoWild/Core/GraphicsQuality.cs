using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace ChronoWild.Core
{
    public enum GraphicsPreset { Bajo, Medio, Alto, Ultra }

    /// <summary>
    /// Graphics presets for the settings menus. Works on a runtime copy of the URP asset so the
    /// project's assets are never modified (in the Editor the original is restored on exit), and
    /// re-applies the terrain settings every time a scene loads. Saved in PlayerPrefs.
    /// </summary>
    public static class GraphicsQuality
    {
        const string Key = "Graphics.Quality";
        static UniversalRenderPipelineAsset source, runtime;
        static RenderPipelineAsset originalQualityAsset;
        static bool initialised;

        public static GraphicsPreset Current { get; private set; } = GraphicsPreset.Alto;

        public static string Describe(GraphicsPreset p) => p switch
        {
            GraphicsPreset.Bajo => "Equipos modestos · resolución interna 70 %, una cascada de sombras, menos hierba",
            GraphicsPreset.Medio => "Equilibrado · resolución 85 %, sombras a 35 m, hierba media",
            GraphicsPreset.Alto => "Recomendado · resolución nativa, sombras a 50 m, hierba completa",
            _ => "Máximo detalle · MSAA 4x, sombras a 80 m en 4 cascadas, hierba lejana",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (initialised)
                return;
            initialised = true;
            SceneManager.sceneLoaded += (_, __) => ApplyScene();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += state =>
            {
                if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) Restore();
            };
#endif
            // The browser has less GPU budget than a desktop build: start the web version on Medio.
            var fallback = Application.platform == RuntimePlatform.WebGLPlayer ? GraphicsPreset.Medio : GraphicsPreset.Alto;
            Apply((GraphicsPreset)PlayerPrefs.GetInt(Key, (int)fallback));
        }

        public static void Set(GraphicsPreset preset)
        {
            PlayerPrefs.SetInt(Key, (int)preset);
            PlayerPrefs.Save();
            Apply(preset);
        }

        static void Apply(GraphicsPreset preset)
        {
            Current = preset;
            int i = (int)preset;
            if (source == null)
            {
                originalQualityAsset = QualitySettings.renderPipeline;
                source = (originalQualityAsset ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            }
            if (source != null)
            {
                if (runtime == null)
                {
                    runtime = Object.Instantiate(source);
                    runtime.name = source.name + " (ajustes)";
                }
                runtime.renderScale = new[] { .7f, .85f, 1f, 1f }[i];
                runtime.shadowDistance = new[] { 25f, 35f, 50f, 80f }[i];
                runtime.shadowCascadeCount = new[] { 1, 2, 2, 4 }[i];
                runtime.msaaSampleCount = new[] { 1, 1, 2, 4 }[i];
                runtime.mainLightShadowmapResolution = new[] { 1024, 2048, 2048, 4096 }[i];
                QualitySettings.renderPipeline = runtime;
            }
            QualitySettings.lodBias = new[] { .9f, 1.2f, 1.5f, 2.2f }[i];
            QualitySettings.globalTextureMipmapLimit = preset == GraphicsPreset.Bajo ? 1 : 0;
            QualitySettings.anisotropicFiltering = preset == GraphicsPreset.Bajo ? AnisotropicFiltering.Disable
                : preset == GraphicsPreset.Ultra ? AnisotropicFiltering.ForceEnable : AnisotropicFiltering.Enable;
            ApplyScene();
        }

        static void ApplyScene()
        {
            int i = (int)Current;
            foreach (var terrain in Terrain.activeTerrains)
            {
                terrain.detailObjectDistance = new[] { 35f, 50f, 70f, 110f }[i];
                terrain.detailObjectDensity = new[] { .45f, .7f, 1f, 1f }[i];
                terrain.heightmapPixelError = new[] { 10f, 7f, 5f, 3f }[i];
                terrain.basemapDistance = new[] { 120f, 160f, 200f, 300f }[i];
            }
        }

        static void Restore()
        {
            QualitySettings.renderPipeline = originalQualityAsset;
            QualitySettings.globalTextureMipmapLimit = 0;
            if (runtime != null)
                Object.DestroyImmediate(runtime);
            runtime = null;
            source = null;
            initialised = false;
        }
    }
}
