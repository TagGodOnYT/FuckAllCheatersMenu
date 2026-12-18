using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FuckAllCheatersMenu
{
    // JSONL output, local only. Reports are observations, never cheat verdicts.
    internal sealed class LocalIncidentReports
    {
        private const long MaxBytes = 4L * 1024 * 1024;
        private readonly string _path;
        private readonly Action<string> _log;
        private bool _warned;

        public bool Enabled { get; set; } = true;
        public int WrittenCount { get; private set; }

        public LocalIncidentReports(string path, Action<string> log)
        {
            _path = path;
            _log = log;
        }

        public void Save(string type, string userId, string player, string reason, float? speed)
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

            var json = new StringBuilder(900);
            json.Append('{');
            First(json, "schema", "facm.incident.v1");
            Add(json, "incidentId", Guid.NewGuid().ToString("N"));
            Add(json, "timestampUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            Add(json, "kind", type);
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
                json.Append(",\"speedThresholdMetersPerSecond\":45");
                if (speed.HasValue && !float.IsNaN(speed.Value) && !float.IsInfinity(speed.Value))
                {
                    json.Append(",\"peakHeadSpeedMetersPerSecond\":");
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

            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
                {
                    File.Copy(_path, _path + ".previous", true);
                    File.Delete(_path);
                }

                File.AppendAllText(_path, json.ToString() + "\n", Encoding.UTF8);
                WrittenCount++;
            }
            catch (Exception error)
            {
                if (!_warned)
                {
                    _warned = true;
                    _log("FACM local JSON report write failed: " + error.Message);
                }
            }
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

        private static void Quote(StringBuilder builder, string value)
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
