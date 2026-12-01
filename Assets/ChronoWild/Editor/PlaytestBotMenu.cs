using ChronoWild.Diagnostics;
using UnityEditor;

namespace ChronoWild.EditorTools
{
    /// <summary>Menu entries that start the play-test bot in Play mode.</summary>
    static class PlaytestBotMenu
    {
        [MenuItem("CHRONO WILD/Bot de pruebas/Jugar 3 minutos")]
        static void Short() => PlaytestBot.PlayInEditor(3f);

        [MenuItem("CHRONO WILD/Bot de pruebas/Jugar 10 minutos")]
        static void Long() => PlaytestBot.PlayInEditor(10f);

        [MenuItem("CHRONO WILD/Bot de pruebas/Abrir carpeta de informes")]
        static void OpenReports()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath), "PlaytestReports");
            System.IO.Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }

        [MenuItem("CHRONO WILD/Bot de pruebas/Jugar 3 minutos", true)]
        [MenuItem("CHRONO WILD/Bot de pruebas/Jugar 10 minutos", true)]
        static bool CanStart() => !EditorApplication.isPlaying;
    }
}
