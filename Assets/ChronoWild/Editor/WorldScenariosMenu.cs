using ChronoWild.Game;
using UnityEditor;

namespace ChronoWild.EditorTools
{
    /// <summary>Plays the world scenarios in Play mode (to test and tune them).</summary>
    static class WorldScenariosMenu
    {
        [MenuItem("CHRONO WILD/Escenarios/Impacto del meteorito")]
        static void Meteor() => WorldScenarios.Play(WorldScenarios.Scenario.MeteorImpact);

        [MenuItem("CHRONO WILD/Escenarios/Tsunami")]
        static void Tsunami() => WorldScenarios.Play(WorldScenarios.Scenario.Tsunami);

        [MenuItem("CHRONO WILD/Escenarios/Tormenta")]
        static void Storm() => WorldScenarios.Play(WorldScenarios.Scenario.Storm);

        [MenuItem("CHRONO WILD/Escenarios/Impacto del meteorito", true)]
        [MenuItem("CHRONO WILD/Escenarios/Tsunami", true)]
        [MenuItem("CHRONO WILD/Escenarios/Tormenta", true)]
        static bool InPlayMode() => EditorApplication.isPlaying && !WorldScenarios.Running;
    }
}
