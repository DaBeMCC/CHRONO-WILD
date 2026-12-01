using System;
using UnityEngine;
using ChronoWild.Core;

namespace ChronoWild.Health
{
    /// <summary>What hurt the player, so the HUD can show the right feedback (claws only for bites).</summary>
    public enum DamageKind { Generic, Claw, Fall, Burn, Drown, Cold, Lightning, Hunger, Poison }

    public sealed class PlayerHealth : MonoBehaviour
    {
        public const int Maximum = 100;
        public const int AttackDamage = 15;
        public event Action<int> HealthChanged;
        public event Action Damaged;
        public event Action Died;
        public int Current { get; private set; } = Maximum;
        public bool IsDead => Current <= 0;
        public void Heal(int amount)
        {
            if (IsDead || amount <= 0 || Current == Maximum)
                return;
            Current += Mathf.Min(amount, Maximum - Current);
            HealthChanged?.Invoke(Current);
        }

        /// <summary>Sets health directly (loading a saved game). Never kills.</summary>
        public void Restore(int value)
        {
            Current = Mathf.Clamp(value, 1, Maximum);
            HealthChanged?.Invoke(Current);
        }

        /// <summary>What dealt the last damage (shown on the death screen).</summary>
        public string LastCause { get; private set; } = "";

        public DamageKind LastKind { get; private set; }
        /// <summary>World position the last damage came from (attacks), if any.</summary>
        public Vector3? LastSource { get; private set; }

        public void TakeDamage(int amount, string cause) => TakeDamage(amount, cause, DamageKind.Generic, null);

        public void TakeDamage(int amount, string cause, DamageKind kind, Vector3? source = null)
        {
            if (IsDead || amount <= 0) return;
            if (!string.IsNullOrEmpty(cause))
                LastCause = cause;
            LastKind = kind;
            LastSource = source;
            TakeDamage(amount);
        }

        public void TakeDamage(int amount)
        {
            if (IsDead || amount <= 0) return;
            Current = Mathf.Clamp(Current - amount, 0, Maximum);
            HealthChanged?.Invoke(Current); Damaged?.Invoke();
            if (IsDead) { Died?.Invoke(); GameStateController.Instance?.Die(); }
        }
    }
}
