using UnityEngine;

namespace ChronoWild.Survival
{
    /// <summary>A crate of mixed supplies left by the survival director; opened with E all at once.</summary>
    [DisallowMultipleComponent]
    public sealed class SupplyCache : MonoBehaviour
    {
        internal int expeditionIndex = -1;
        public int wood, stone, fiber, food, water, cookedMeat;
        [Tooltip("Shown in the prompt and the pickup notice.")]
        public string label = "Alijo de suministros";
    }
}
