using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FuckAllCheatersMenu
{
    // Manual assessments are distinct from automated detector observations
    // and are never submitted to Gorilla Tag.
    internal sealed class IncidentReviewQueue
    {
        internal sealed class Case
        {
            internal readonly int Number;
            internal readonly string Kind;
            internal readonly string UserId;
            internal readonly string Player;
            internal readonly string RoomCode;
            internal readonly string Reason;
            internal readonly float? PeakSpeed;
            internal readonly DateTime DetectedAt;

            internal Case(int number, string kind, string userId, string player,
                string roomCode, string reason, float? peakSpeed)
            {
                Number = number;
                Kind = kind;
                UserId = userId;
                Player = player;
                RoomCode = roomCode;
                Reason = reason;
                PeakSpeed = peakSpeed;
                DetectedAt = DateTime.UtcNow;
            }
        }

        private readonly List<Case> _pending = new();
        private readonly HashSet<string> _completed = new();
        private readonly IncidentFileWriter _writer;
        private int _nextNumber;

        internal IReadOnlyList<Case> Pending => _pending;
        internal Case? Latest { get; private set; }
        internal int Revision { get; private set; }
        internal Action<string>? OnUserReported { get; set; }

        internal IncidentReviewQueue(IncidentFileWriter writer)
        {
            _writer = writer;
        }

        internal bool Offer(string kind, string userId, string player,
            string reason, float? peakSpeed, string roomCode)
        {
            if (string.IsNullOrEmpty(userId) ||
                (kind != "MOVEMENT_ANOMALY" && kind != "ANTICHEAT_SIGNAL" &&
                kind != "MANUAL_SELECTION" && kind != "POSSIBLE_MOD_MENU_EXIT" &&
                kind != "POSSIBLE_ANTI_STAFF_EXIT" &&
                kind != "UNCLASSIFIED_DEPARTURE"))
            {
                return false;
            }

            string key = kind + "|" + userId;
            if (_completed.Contains(key) || _pending.Count >= 24)
            {
                return false;
            }

            foreach (Case existing in _pending)
            {
                if (existing.UserId == userId && existing.Kind == kind)
                {
                    return false;
                }
            }

            var item = new Case(++_nextNumber, kind, Clean(userId, 96),
                Clean(player, 40), Clean(roomCode, 48), Clean(reason, 180), peakSpeed);
            _pending.Add(item);
            Latest = item;
            Revision++;
            return true;
        }

        internal bool Contains(Case item)
        {
            return _pending.Contains(item);
        }

        internal bool Complete(Case item, bool confirmed, string note, bool reportLocally = false)
        {
            if (!_pending.Remove(item))
            {
                return false;
            }

            _completed.Add(item.Kind + "|" + item.UserId);
            Latest = _pending.Count == 0 ? null : _pending[_pending.Count - 1];
            Revision++;

            // A user assertion never modifies the detector's original event.
            string reviewId = Guid.NewGuid().ToString("N");
            DateTimeOffset localTimestamp = DateTimeOffset.Now;
            DateTime timestamp = localTimestamp.UtcDateTime;
            string decision = reportLocally ? "REPORTED LOCALLY" :
                confirmed ? "CONFIRMED BY USER" : "DISMISSED BY USER";
            var json = new StringBuilder(650);
            json.Append('{');
            Append(json, "schema", "facm.manualReview.v1", true);
            Append(json, "reviewId", reviewId);
            Append(json, "timestampUtc", timestamp.ToString("O", CultureInfo.InvariantCulture));
            Append(json, "detectedUtc", item.DetectedAt.ToString("O", CultureInfo.InvariantCulture));
            Append(json, "kind", item.Kind);
            Append(json, "userId", item.UserId);
            Append(json, "playerName", item.Player);
            Append(json, "roomCode", item.RoomCode);
            Append(json, "reason", item.Reason);
            Append(json, "decision", reportLocally ? "reported_locally" :
                confirmed ? "confirmed_by_user" : "dismissed_by_user");
            Append(json, "note", Clean(note, 160));
            if (item.PeakSpeed.HasValue && !float.IsNaN(item.PeakSpeed.Value) &&
                !float.IsInfinity(item.PeakSpeed.Value))
            {
                json.Append(",\"peakHorizontalHeadSpeedMetersPerSecond\":");
                json.Append(item.PeakSpeed.Value.ToString("0.###", CultureInfo.InvariantCulture));
            }
            json.Append(",\"officialGameReportSent\":false}");
            _writer.EnqueueJson(json.ToString() + "\n");

            var readable = new StringBuilder(650);
            readable.AppendLine("============================================================");
            readable.AppendLine("[MANUAL REVIEW] " + decision);
            readable.AppendLine("Time (UTC)   : " + timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            readable.AppendLine("Review ID    : " + reviewId);
            readable.AppendLine("Detected UTC : " + item.DetectedAt.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            readable.AppendLine("Player       : " + LocalIncidentReports.Human(item.Player, 40));
            readable.AppendLine("User ID      : " + LocalIncidentReports.Human(item.UserId, 96));
            readable.AppendLine("Room code    : " + LocalIncidentReports.Human(item.RoomCode, 48));
            readable.AppendLine("Case type    : " + LocalIncidentReports.Human(item.Kind, 40));
            readable.AppendLine("Reason       : " + LocalIncidentReports.Human(item.Reason, 200));
            readable.AppendLine("User note    : " + LocalIncidentReports.Human(note, 160));
            readable.AppendLine("Assessment   : USER'S OWN DECISION; not proof of cheating");
            readable.AppendLine("Game report  : NOT SENT");
            readable.AppendLine("============================================================");
            readable.AppendLine();
            _writer.EnqueueReadable(readable.ToString());

            if (reportLocally || (confirmed && item.Kind != "MANUAL_SELECTION"))
            {
                // Both explicit local reports and user-confirmed detector
                // observations use the same archive. Never archive unreviewed
                // detector hits as confirmed findings or mark a confirmed
                // observation as already reported to the game.
                _writer.EnqueueManualReport(new ReportArchive.Report
                {
                    ReportId = reviewId,
                    Decision = reportLocally ? "reported_locally" : "confirmed_by_user",
                    TimestampUtc = timestamp.ToString("O", CultureInfo.InvariantCulture),
                    TimestampLocal = localTimestamp.ToString("O", CultureInfo.InvariantCulture),
                    DetectedUtc = item.DetectedAt.ToString("O", CultureInfo.InvariantCulture),
                    UserId = item.UserId,
                    PlayerName = item.Player,
                    RoomCode = item.RoomCode,
                    Kind = item.Kind,
                    Reason = item.Reason,
                    Note = Clean(note, 160),
                    PeakSpeed = item.PeakSpeed.HasValue &&
                        !float.IsNaN(item.PeakSpeed.Value) &&
                        !float.IsInfinity(item.PeakSpeed.Value)
                        ? item.PeakSpeed : null
                });
                if (reportLocally)
                {
                    OnUserReported?.Invoke(item.UserId);
                }
            }
            return true;
        }

        private static void Append(StringBuilder sb, string key, string value, bool first = false)
        {
            if (!first)
            {
                sb.Append(',');
            }
            LocalIncidentReports.Quote(sb, key);
            sb.Append(':');
            LocalIncidentReports.Quote(sb, value);
        }

        private static string Clean(string value, int limit)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }

            var sb = new StringBuilder();
            foreach (char c in value)
            {
                if (sb.Length >= limit)
                {
                    break;
                }
                if (!char.IsControl(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
