using System;

namespace FuckAllCheatersMenu
{
    // Pure cosmetic observation classifier, not proof of a staff role.
    // IDs and nicknames are deliberately not part of the API.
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

            int flags = None;
            if (remoteCosmetics.IndexOf("LBAAK.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                flags |= Stick;
            }

            if (remoteCosmetics.IndexOf("LBAAD.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                remoteCosmetics.IndexOf("ADMINISTRATOR BADGE",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                flags |= AdminBadge;
            }

            // Forest Guide badge is a community/guide recognition signal.
            // Do NOT label it confirmed moderator/staff.
            if (remoteCosmetics.IndexOf("LMAPY.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                flags |= ForestGuide;
            }

            // AA Creator badge, Finger Painter, etc. deliberately excluded.
            return flags;
        }

        internal static string Describe(int flag)
        {
            switch (flag)
            {
                case Stick:
                    return "Mod Stick";
                case AdminBadge:
                    return "Administrator Badge";
                case ForestGuide:
                    return "Forest Guide / Twig marker";
                default:
                    return "Unknown";
            }
        }
    }
}
