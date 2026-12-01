using ChronoWild.Survival;
using UnityEngine;

namespace ChronoWild.Prototype
{
    /// <summary>
    /// Receives the animation events baked into the raptor clips (the bite clip calls "Bark").
    /// Without a receiver Unity logs an error every time the bite plays.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaptorAnimationEvents : MonoBehaviour
    {
        float nextBark;

        public void Bark()
        {
            // DinoAI already snarls when the bite starts; keep the clip's bark from stacking on it.
            if (Time.time < nextBark)
                return;
            nextBark = Time.time + 1.5f;
            SurvivalSounds.Play(Cue.Growl, .35f, transform.position, Random.Range(1.05f, 1.2f));
        }
    }
}
