using System;
using System.Globalization;
using System.Text;

namespace FuckAllCheatersMenu
{
    // JSONL output, local only. Reports are observations, never cheat verdicts.
    internal sealed class LocalIncidentReports
    {
        private readonly IncidentFileWriter _writer;

        public bool Enabled { get; set; } = true;
        public int WrittenCount => _writer.WrittenJsonCount;

        public LocalIncidentReports(IncidentFileWriter writer)
        {
            _writer = writer;
        }

        public void Save(string type, string userId, string player, string reason,
            float? speed, string roomCode, float? threshold = null, string movementClass = "")
        {
            if (!Enabled)
            {
                return;
            }

            bool movement = type == "MOVEMENT_ANOMALY";
            bool antiCheat = type == "ANTICHEAT_SIGNAL";
            string category = movement ? "Suspected cheating" :
                antiCheat ? "Game anti-cheat observation" : "Network safety";
            string incident = movement ? "Unusual remote head movement" :
                antiCheat ? "MonkeAgent.SendReport invoked" :
                IsVoiceReason(reason) ? "Rejected voice traffic" : "Rejected remote network data";
            string detector = movement ? "FACM movement sampler" :
                antiCheat ? "Gorilla Tag SendReport observer" : "FACM network guard";
            string attribution = string.IsNullOrEmpty(userId) ? "Source unknown" :
                movement ? "Observed remote rig" :
                antiCheat ? "Game anti-cheat subject ID" : "Guard-reported sender ID";
            string note = movement
                ? "Movement heuristic only; lag, teleports and game mechanics may explain it."
                : antiCheat
                    ? "SendReport was called; network dispatch and backend acceptance not observed."
                    : "Unsafe input rejected or recovered; intent and cheating unverified.";

            string incidentId = Guid.NewGuid().ToString("N");
            DateTime timestamp = DateTime.UtcNow;
            var json = new StringBuilder(900);
            json.Append('{');
            First(json, "schema", "facm.incident.v2");
            Add(json, "incidentId", incidentId);
            Add(json, "timestampUtc", timestamp.ToString("O", CultureInfo.InvariantCulture));
            Add(json, "kind", type);
            Add(json, "roomCode", roomCode);
            Add(json, "category", category);
            Add(json, "incident", incident);
            Add(json, "detector", detector);
            json.Append(",\"subject\":{");
            First(json, "userId", userId);
            Add(json, "playerName", player);
            Add(json, "attribution", attribution);
            json.Append('}');
            json.Append(",\"evidence\":{");
            First(json, "reason", reason);
            if (movement)
            {
                json.Append(",\"nominalSampleIntervalSeconds\":0.25");
                json.Append(",\"requiredConsecutiveSamples\":3");
                if (threshold.HasValue && !float.IsNaN(threshold.Value) &&
                    !float.IsInfinity(threshold.Value))
                {
                    json.Append(",\"horizontalSpeedThresholdMetersPerSecond\":");
                    json.Append(threshold.Value.ToString("0.###", CultureInfo.InvariantCulture));
                }

                Add(json, "movementClass", movementClass);
                Add(json, "measuredComponent", "horizontal_head_displacement_only");
                if (speed.HasValue && !float.IsNaN(speed.Value) && !float.IsInfinity(speed.Value))
                {
                    json.Append(",\"peakHorizontalHeadSpeedMetersPerSecond\":");
                    json.Append(speed.Value.ToString("0.###", CultureInfo.InvariantCulture));
                }
            }
            json.Append('}');
            json.Append(",\"assessment\":{");
            First(json, "cheatingConfirmed", "false", true);
            Add(json, "confidence", "Unverified");
            Add(json, "limitations", note);
            json.Append('}');
            json.Append(",\"submission\":{");
            First(json, "destination", "local_file");
            Add(json, "sentToGameBackend", "false", true);
            json.Append("}}");

            _writer.EnqueueJson(json.ToString() + "\n");

            // Human-readable companion log. JSONL remains machine-readable
            // and untouched for existing tooling.
            var readable = new StringBuilder(900);
            readable.AppendLine("============================================================");
            readable.AppendLine("[DETECTED] " + Human(type, 40));
            readable.AppendLine("Time (UTC)   : " + timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            readable.AppendLine("Incident ID  : " + incidentId);
            readable.AppendLine("Player       : " + Human(player, 40));
            readable.AppendLine("User ID      : " + Human(userId, 96));
            readable.AppendLine("Room code    : " + (string.IsNullOrEmpty(roomCode) ? "(unknown)" : Human(roomCode, 48)));
            readable.AppendLine("Category     : " + category);
            readable.AppendLine("Observation  : " + incident);
            readable.AppendLine("Detector     : " + detector);
            readable.AppendLine("Reason       : " + Human(reason, 200));
            if (speed.HasValue && !float.IsNaN(speed.Value) && !float.IsInfinity(speed.Value))
            {
                readable.AppendLine("Peak horiz.  : " +
                    speed.Value.ToString("0.0", CultureInfo.InvariantCulture) + " m/s");
                if (threshold.HasValue)
                {
                    readable.AppendLine("Threshold    : " +
                        threshold.Value.ToString("0.0", CultureInfo.InvariantCulture) + " m/s");
                    readable.AppendLine("Movement role: " + movementClass);
                    readable.AppendLine("Fall filter  : downward velocity <= -2.5 m/s excluded");
                }
            }
            readable.AppendLine("Assessment   : UNVERIFIED (review required)");
            readable.AppendLine("Limitations  : " + note);
            readable.AppendLine("Game report  : NOT SENT");
            readable.AppendLine("============================================================");
            readable.AppendLine();
            _writer.EnqueueReadable(readable.ToString());
        }

        internal static string Human(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "(unknown)";
            }

            var cleaned = new StringBuilder(Math.Min(text.Length, maxLength));
            foreach (char c in text)
            {
                if (cleaned.Length >= maxLength)
                {
                    break;
                }

                cleaned.Append(char.IsControl(c) ? ' ' : c);
            }
            return cleaned.ToString().Trim();
        }

        private static bool IsVoiceReason(string reason)
        {
            return reason.IndexOf("voice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                reason.IndexOf("opus", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void First(StringBuilder builder, string name, string value, bool raw = false)
        {
            Quote(builder, name);
            builder.Append(':');
            if (raw)
            {
                builder.Append(value);
            }
            else
            {
                Quote(builder, value);
            }
        }

        private static void Add(StringBuilder builder, string name, string value, bool raw = false)
        {
            builder.Append(',');
            First(builder, name, value, raw);
        }

        internal static void Quote(StringBuilder builder, string value)
        {
            builder.Append('"');
            int limit = Math.Min(value.Length, 256);
            for (int i = 0; i < limit; i++)
            {
                char c = value[i];
                if (c == '"')
                {
                    builder.Append("\\\"");
                }
                else if (c == '\\')
                {
                    builder.Append("\\\\");
                }
                else if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                {
                    builder.Append("\\u");
                    builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
                else if (char.IsSurrogate(c))
                {
                    if (char.IsHighSurrogate(c) && i + 1 < limit &&
                        char.IsLowSurrogate(value[i + 1]))
                    {
                        builder.Append(c);
                        builder.Append(value[++i]);
                    }
                    else
                    {
                        builder.Append('?');
                    }
                }
                else
                {
                    builder.Append(c);
                }
            }
            builder.Append('"');
        }
    }
}
