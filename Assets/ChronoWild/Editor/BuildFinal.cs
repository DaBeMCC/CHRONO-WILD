using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ChronoWild.EditorTools
{
    /// <summary>
    /// Release builds into Build_Final/ next to the project: Linux/ (x86_64), Windows/ (.exe) and
    /// WebGL/ (open with a local web server).
    /// </summary>
    public static class BuildFinal
    {
        public const string Folder = "Build_Final";

        [MenuItem("CHRONO WILD/Build final/Linux")]
        static void LinuxMenu() => Debug.Log(Linux());
        [MenuItem("CHRONO WILD/Build final/Windows")]
        static void WindowsMenu() => Debug.Log(Windows());
        [MenuItem("CHRONO WILD/Build final/Web (WebGL)")]
        static void WebMenu() => Debug.Log(Web());

        public static string Linux() => Build(BuildTarget.StandaloneLinux64, BuildTargetGroup.Standalone, "Linux", "CHRONO_WILD.x86_64");
        public static string Windows() => Build(BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "Windows", "CHRONO_WILD.exe");

        public static string Web()
        {
            // Brotli (smaller than Gzip: every file stays under itch.io's 200 MB limit) with a
            // JavaScript fallback, so it plays from any web server without special headers.
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            return Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "WebGL", "");
        }

        /// <summary>Kept for the earlier menu and scripts: the Linux build.</summary>
        public static string Build() => Linux();

        static string Build(BuildTarget target, BuildTargetGroup group, string sub, string executable)
        {
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                return $"{sub}: falta el módulo de build de Unity para {target}";
            string root = Path.GetDirectoryName(Application.dataPath);
            string output = Path.Combine(root, Folder, sub);
            if (Directory.Exists(output))
                Directory.Delete(output, true);
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = string.IsNullOrEmpty(executable) ? output : Path.Combine(output, executable),
                target = target,
                targetGroup = group,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            // Unity's debug-symbol backup folder is not part of a release.
            foreach (var dir in Directory.Exists(output) ? Directory.GetDirectories(output, "*_BackUpThisFolder_ButDontShipItWithYourGame") : new string[0])
                Directory.Delete(dir, true);
            var s = report.summary;
            return $"{sub}: {s.result} · {s.totalSize / 1048576f:0} MB · {s.totalTime.TotalMinutes:0.0} min · errores {s.totalErrors} · avisos {s.totalWarnings}";
        }
    }
}
