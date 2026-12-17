using System;

namespace FuckAllCheatersMenu
{
    // Pure validation of the game's synchronous rollback catch-up arithmetic.
    // Do not normalize timestamps or mutate snapshots: the original simulation
    // uses the raw Photon clock, and valid inputs must reach it unchanged.
    internal static class ArcadeSnapshotBudget
    {
        // The verified arcade engine already treats a ten-second clock gap as
        // abnormal in its normal Update path. A join uses the same clock.
        private const double MaxClockGapSeconds = 10.0;
        private const int MaxSynchronousFrames = 360;

        internal static bool Allows(double now, double timestamp, int frame, float frameDuration, int anchorInterval)
        {
            if (!Finite(now) || !Finite(timestamp) || !Finite(frameDuration) ||
                frameDuration <= 0f || frame < 0 || anchorInterval <= 0)
            {
                return false;
            }

            double elapsed = now - timestamp;
            if (!Finite(elapsed) || Math.Abs(elapsed) > MaxClockGapSeconds)
            {
                return false;
            }

            // Compute in double/long before the game's int conversions and
            // additions, and bound the possible work before simulation begins.
            double steps = Math.Floor(elapsed / frameDuration);
            if (!Finite(steps) || Math.Abs(steps) > MaxSynchronousFrames)
            {
                return false;
            }

            long targetFrame = (long)frame + (long)steps;
            long furthestFrame = Math.Max(frame, targetFrame) + (long)anchorInterval + 1L;
            return targetFrame >= int.MinValue && furthestFrame <= int.MaxValue;
        }

        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
