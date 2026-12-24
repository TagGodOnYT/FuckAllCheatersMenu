using System;
using System.Collections.Generic;

namespace FuckAllCheatersMenu
{
    // Cosmetic indicators ONLY. These never establish a verified staff role.
    // No player identity or nickname is accessed or returned.
    internal static class StaffCosmeticClassifier
    {
        internal const int None = 0;
        internal const int Stick = 1;
        internal const int AdminBadge = 2;
        internal const int ForestGuide = 4;

        internal static int Classify(string? remoteCosmetics)
        {
            if (string.IsNullOrEmpty(remoteCosmetics))
            {
                return None;
            }

            // The concatenated rig string uses a period after cosmetic IDs.
            // Exact token checks avoid matching another product with a
            // coincidental shared prefix.
            int flags = None;
            if (remoteCosmetics.IndexOf("LBAAK.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                remoteCosmetics.Trim().Equals("LBAAK", StringComparison.OrdinalIgnoreCase))
            {
                flags |= Stick;
            }

            if (remoteCosmetics.IndexOf("LBAAD.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                remoteCosmetics.Trim().Equals("LBAAD", StringComparison.OrdinalIgnoreCase) ||
                remoteCosmetics.IndexOf("ADMINISTRATOR BADGE",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                flags |= AdminBadge;
            }

            if (remoteCosmetics.IndexOf("LMAPY.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                remoteCosmetics.Trim().Equals("LMAPY", StringComparison.OrdinalIgnoreCase))
            {
                flags |= ForestGuide;
            }

            // AA badge alone is deliberately NOT a qualifying signal.
            return flags;
        }

        // Some checker implementations use a private per-rig
        // HashSet<string> instead of the concatenated cosmetics string.
        // Each entry is a single item code without punctuation.
        internal static int Classify(IEnumerable<string>? cosmeticCodes)
        {
            if (cosmeticCodes == null)
            {
                return None;
            }

            int flags = None;
            foreach (string code in cosmeticCodes)
            {
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                switch (code.Trim().TrimEnd('.').ToUpperInvariant())
                {
                    case "LBAAK":
                        flags |= Stick;
                        break;
                    case "LBAAD":
                        flags |= AdminBadge;
                        break;
                    case "LMAPY":
                        flags |= ForestGuide;
                        break;
                }
            }

            return flags;
        }
    }
}
