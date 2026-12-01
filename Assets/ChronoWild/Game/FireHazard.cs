using System.Collections.Generic;
using UnityEngine;

namespace ChronoWild.Game
{
    /// <summary>A fire that burns whoever stands in it. Enabled only while the fire is lit.</summary>
    public sealed class FireHazard : MonoBehaviour
    {
        public static readonly List<FireHazard> Active = new List<FireHazard>();
        public float radius = .8f;
        public float height = 1.6f;
        public Vector3 offset;

        public Vector3 Centre => transform.position + transform.rotation * offset;

        void OnEnable() => Active.Add(this);
        void OnDisable() => Active.Remove(this);
    }
}
