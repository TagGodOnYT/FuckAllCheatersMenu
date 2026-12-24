using System;
using System.Text.RegularExpressions;

namespace FuckAllCheatersMenu
{
    // Screen-only redaction. Evidence archives, report IDs, and network identity
    // comparisons must always continue to use the unmodified source values.
    internal static class StreamerPrivacy
    {
        private static bool _enabled;
        private static int _revision;

        // Gorilla Tag/PlayFab IDs are commonly 16-character hex values.
        // Also cover longer hex identifiers and explicitly labeled IDs
        // without assuming that every provider uses the same ID format.
        private static readonly Regex HexIds = new Regex(
            @"(?<![A-Za-z0-9])[A-Fa-f0-9]{12,40}(?![A-Za-z0-9])",
            RegexOptions.CultureInvariant);
        private static readonly Regex LabeledIds = new Regex(
            @"\b((?:(?:User|Player)\s*ID)|UserId|PlayerId|ID)\s*[:=]\s*([^\s|,;]+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex LabeledRooms = new Regex(
            @"\b(Room(?:\s+Code)?|Code)\s*[:=]\s*([^\s|,;]+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex InlineRooms = new Regex(
            @"(\bRoom\s+)([A-Z0-9]{1,12})\b",
            RegexOptions.CultureInvariant);

        internal static bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                {
                    return;
                }

                _enabled = value;
                _revision++;
            }
        }

        internal static int Revision => _revision;

        internal static string UserId(string? userId)
        {
            return Enabled ? "[HIDDEN ID]" : userId ?? string.Empty;
        }

        internal static string RoomCode(string? roomCode)
        {
            return Enabled ? "[PRIVATE ROOM]" : roomCode ?? string.Empty;
        }

        internal static string SafeText(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (!Enabled)
            {
                return text;
            }

            string safe = LabeledIds.Replace(text, "$1: [HIDDEN ID]");
            safe = HexIds.Replace(safe, "[HIDDEN ID]");
            safe = LabeledRooms.Replace(safe, "$1: [PRIVATE ROOM]");
            return InlineRooms.Replace(safe, "$1[PRIVATE ROOM]");
        }
    }
}
