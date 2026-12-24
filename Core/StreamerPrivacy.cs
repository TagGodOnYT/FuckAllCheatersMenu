using System;
using System.Text.RegularExpressions;

namespace FuckAllCheatersMenu
{
    // Visual-only identifier redaction. A full user ID must never be shown by
    // FACM UI, even when Streamer Mode is OFF. Do not use these shortened
    // values for identity comparisons or evidence/JSON/TXT persistence.
    internal static class StreamerPrivacy
    {
        private static bool _enabled;
        private static int _revision;

        // Normal Gorilla Tag/PlayFab IDs are typically sixteen hexadecimal
        // digits. Also catch longer IDs, hashes, and hex strings inside paths.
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

        // Explicitly labeled player IDs always get shortened. This is
        // independent of Streamer Mode so accidental toggles cannot leak IDs.
        internal static string UserId(string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
            {
                return "[HIDDEN]";
            }

            string id = userId.Trim();
            if (id == "[HIDDEN]" || IsAlreadyMasked(id))
            {
                return id;
            }

            // Do not display a short identifier in full.
            if (id.Length < 8)
            {
                return "[HIDDEN]";
            }

            return id.Substring(0, 2) + "******" + id.Substring(id.Length - 2);
        }

        private static bool IsAlreadyMasked(string id)
        {
            // Preserve our own format across repeated HUD updates.
            return id.Length == 10 &&
                id.Substring(2, 6) == "******";
        }

        internal static string RoomCode(string? roomCode)
        {
            return Enabled ? "[PRIVATE]" : roomCode ?? string.Empty;
        }

        internal static string SafeText(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            // Unconditional ID protection. Nameplates, status strings and
            // OBS clip completion notices must never expose a raw PlayFab ID.
            string safe = LabeledIds.Replace(text, match =>
                match.Groups[1].Value + ": " + UserId(match.Groups[2].Value));
            safe = HexIds.Replace(safe, match => UserId(match.Value));

            // Streamer Mode additionally hides room codes.
            if (Enabled)
            {
                safe = LabeledRooms.Replace(safe, "$1: [PRIVATE]");
                safe = InlineRooms.Replace(safe, "$1[PRIVATE]");
            }

            return safe;
        }
    }
}
