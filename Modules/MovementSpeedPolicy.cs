using System;
using GorillaGameModes;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    // Conservative locomotion heuristic, NOT a hard anti-cheat speed cap.
    // The game exposes jump-launch caps, not a universal world-space
    // player speed maximum; movement mechanics can legitimately exceed them.
    internal readonly struct MovementAllowance
    {
        internal readonly float HorizontalThreshold;
        internal readonly string Role;

        internal MovementAllowance(float threshold, string role)
        {
            HorizontalThreshold = threshold;
            Role = role;
        }
    }

    internal static class MovementSpeedPolicy
    {
        // A world-space HEAD displacement can exceed a jump launch velocity
        // because of arm movement, moving platforms, extra multipliers, etc.
        // Use a generous allowance rather than the launch cap itself.
        private const float HorizontalFactor = 2.75f;
        private const float HorizontalAllowance = 4f;
        private const float MinimumThreshold = 20f;
        internal const float FallingVerticalMetersPerSecond = -2.5f;

        internal static bool TryGet(NetPlayer player, out MovementAllowance allowance)
        {
            allowance = default;

            // Don't invent legal movement thresholds for Hunt, Paintbrawl,
            // custom game modes or special movement rules. The active
            // classic Tag/Infection manager is our only trusted context.
            GorillaTagManager? manager = GorillaGameManager.instance as GorillaTagManager;
            if (manager == null || manager.GetType() != typeof(GorillaTagManager) ||
                player == null)
            {
                return false;
            }

            float slow = manager.slowJumpLimit;
            float fast = manager.fastJumpLimit;
            if (!FinitePositive(slow) || !FinitePositive(fast))
            {
                return false;
            }

            fast = Mathf.Max(slow, fast);
            float launchReference = slow;
            string role = "Normal";

            if (manager.isCurrentlyTag)
            {
                // Rock Monkey applies only to the player who is "it".
                // Keep a 3x base margin even if older serialized fast
                // jump-limit values are lower than the claimed boost.
                if (manager.currentIt != null &&
                    manager.currentIt.ActorNumber == player.ActorNumber)
                {
                    launchReference = Mathf.Max(fast, slow * 3f);
                    role = "Rock Monkey";
                }
            }
            else if (IsInfected(manager, player))
            {
                int total = GameMode.ParticipatingPlayers.Count;
                int infected = manager.currentInfected.Count;
                if (total <= 1)
                {
                    launchReference = fast;
                }
                else
                {
                    int clampedInfected = Mathf.Clamp(infected, 1, total);
                    float fraction = (float)(total - clampedInfected) / (total - 1);
                    launchReference = Mathf.Lerp(slow, fast, fraction);
                }

                role = "Lava Monkey";
            }

            float threshold = Math.Max(MinimumThreshold,
                launchReference * HorizontalFactor + HorizontalAllowance);
            if (!FinitePositive(threshold))
            {
                return false;
            }

            allowance = new MovementAllowance(threshold, role);
            return true;
        }

        private static bool IsInfected(GorillaTagManager manager, NetPlayer player)
        {
            foreach (NetPlayer infected in manager.currentInfected)
            {
                if (infected != null && infected.ActorNumber == player.ActorNumber)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool FinitePositive(float value)
        {
            return value > 0f && !float.IsInfinity(value) && !float.IsNaN(value);
        }

        // Pure math for unit checks without booting Unity.
        internal static float HorizontalSpeed(float dx, float dz, float seconds)
        {
            if (seconds <= 0f || float.IsNaN(seconds) || float.IsInfinity(seconds))
            {
                return 0f;
            }

            return (float)(Math.Sqrt((double)dx * dx + (double)dz * dz) / seconds);
        }
    }
}
