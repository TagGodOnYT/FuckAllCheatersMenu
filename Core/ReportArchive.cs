using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace FuckAllCheatersMenu
{
    // All methods touching disk are called by IncidentFileWriter's background
    // thread, never Unity's LateUpdate. This stores explicit local reports
    // and reviewed/confirmed detector observations, not raw detector hits.
    internal sealed class ReportArchive
    {
        private const string IndexSchema = "facm.reportIndex.v1";
        private const string ReportSchema = "facm.localReport.v1";
        private readonly string _root;
        private readonly string _indexPath;
        private IndexDocument? _index;

        [DataContract]
        internal sealed class Report
        {
            [DataMember(Name = "schema")] public string Schema = ReportSchema;
            [DataMember(Name = "reportId")] public string ReportId = "";
            [DataMember(Name = "timestampUtc")] public string TimestampUtc = "";
            [DataMember(Name = "timestampLocal")] public string TimestampLocal = "";
            [DataMember(Name = "detectedUtc")] public string DetectedUtc = "";
            [DataMember(Name = "userId")] public string UserId = "";
            [DataMember(Name = "playerName")] public string PlayerName = "";
            [DataMember(Name = "roomCode")] public string RoomCode = "";
            [DataMember(Name = "kind")] public string Kind = "";
            [DataMember(Name = "reason")] public string Reason = "";
            [DataMember(Name = "note")] public string Note = "";
            [DataMember(Name = "decision")] public string Decision = "reported_locally";
            [DataMember(Name = "officialGameReportSent")] public bool OfficialGameReportSent;
            [DataMember(Name = "peakHorizontalHeadSpeedMetersPerSecond", EmitDefaultValue = false)]
            public float? PeakSpeed;
            [DataMember(Name = "clipStatus")] public string ClipStatus = "not_captured";
            [DataMember(Name = "clipFile")] public string ClipFile = "";
            [DataMember(Name = "clipError")] public string ClipError = "";
            [DataMember(Name = "clipCapturedUtc")] public string ClipCapturedUtc = "";
            [DataMember(Name = "suggestedClipBaseName")] public string SuggestedClipBaseName = "";
            [DataMember(Name = "relativeDirectory")] public string RelativeDirectory = "";
        }

        [DataContract]
        private sealed class IndexDocument
        {
            [DataMember(Name = "schema")] public string Schema = IndexSchema;
            [DataMember(Name = "updatedUtc")] public string UpdatedUtc = "";
            [DataMember(Name = "reports")] public List<IndexEntry> Reports = new();
        }

        [DataContract]
        private sealed class IndexEntry
        {
            [DataMember(Name = "reportId")] public string ReportId = "";
            [DataMember(Name = "userId")] public string UserId = "";
            [DataMember(Name = "playerName")] public string PlayerName = "";
            [DataMember(Name = "timestampUtc")] public string TimestampUtc = "";
            [DataMember(Name = "roomCode")] public string RoomCode = "";
            [DataMember(Name = "reason")] public string Reason = "";
            [DataMember(Name = "decision")] public string Decision = "";
            [DataMember(Name = "directory")] public string Directory = "";
            [DataMember(Name = "clipStatus")] public string ClipStatus = "";
        }

        internal ReportArchive(string reportsRoot)
        {
            _root = Path.GetFullPath(reportsRoot);
            _indexPath = Path.Combine(_root, "Index.json");
        }

        internal void Save(Report report)
        {
            EnsureIndexLoaded();

            // Local date/hour make the archive easy to browse in Explorer;
            // the full local offset and UTC timestamp remain in Info.json.
            DateTimeOffset local = DateTimeOffset.Parse(report.TimestampLocal,
                CultureInfo.InvariantCulture, DateTimeStyles.None);
            string day = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string hour = local.ToString("HH", CultureInfo.InvariantCulture);
            // Keep report directories privacy-safe when seen in Explorer.
            // OBS case clips intentionally retain the full ID in their private
            // filename so offline Dyno reporting can identify the player.
            // Never display that filename in an in-game notification.
            string visibleId = StreamerPrivacy.UserId(report.UserId).Replace('*', '_');
            string userFolder = SafeSegment(visibleId, 64, "UNKNOWN");
            string caseFolder = local.ToString("HHmmssfff", CultureInfo.InvariantCulture) +
                "_" + report.ReportId.Substring(0, 12);
            string relative = day + "/" + hour + "/" + userFolder + "/" + caseFolder;
            string directory = Path.Combine(_root, day, hour, userFolder, caseFolder);
            report.RelativeDirectory = relative;
            string clipDescription = string.IsNullOrWhiteSpace(report.Note) ? report.Reason : report.Note;
            report.SuggestedClipBaseName = SafeSegment(report.UserId, 64, "UNKNOWN") +
                "_" + local.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) +
                "_" + SafeSegment(StreamerPrivacy.SafeText(clipDescription)
                    .Replace('*', '_'), 44, "evidence");

            // Each explicit report gets a unique directory. No overwrite
            // when the same user is reported repeatedly within an hour.
            Directory.CreateDirectory(directory);
            string infoJson = Path.Combine(directory, "Info.json");
            string infoText = Path.Combine(directory, "Info.txt");
            if (File.Exists(infoJson) || File.Exists(infoText))
            {
                throw new IOException("Report archive already contains " + relative);
            }

            WriteObject(infoJson, report);
            File.WriteAllText(infoText, BuildReadable(report), Encoding.UTF8);
            IndexEntry item = ToIndexEntry(report);
            _index!.Reports.Add(item);
            try
            {
                SaveIndex();
            }
            catch
            {
                // Files remain intact; next startup can reconstruct Index.json.
                _index.Reports.Remove(item);
                throw;
            }
        }

        // Called only on IncidentFileWriter's worker thread, in the same
        // sequence as Save(). Never mutate Index.json from OBS's worker.
        internal void UpdateClip(ClipArchiveResult result)
        {
            EnsureIndexLoaded();
            IndexEntry? indexed = _index!.Reports.Find(entry =>
                entry.ReportId == result.ReportId);
            if (indexed == null)
            {
                throw new IOException("Report missing from index: " + result.ReportId);
            }

            string rootPrefix = _root.TrimEnd(Path.DirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            string directory = Path.GetFullPath(Path.Combine(_root,
                indexed.Directory.Replace('/', Path.DirectorySeparatorChar)));
            if (!directory.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Unsafe report archive location");
            }

            string infoPath = Path.Combine(directory, "Info.json");
            Report report = ReadObject<Report>(infoPath);
            if (report.ReportId != result.ReportId)
            {
                throw new IOException("Clip report ID mismatch");
            }

            if (result.Status == "saved")
            {
                if (string.IsNullOrWhiteSpace(result.ClipFile) ||
                    Path.GetFileName(result.ClipFile) != result.ClipFile ||
                    !File.Exists(Path.Combine(directory, result.ClipFile)))
                {
                    throw new IOException("Clip filename or file verification failed");
                }
                report.ClipStatus = "saved";
                report.ClipFile = result.ClipFile;
                report.ClipError = "";
                report.ClipCapturedUtc = DateTime.UtcNow.ToString("O",
                    CultureInfo.InvariantCulture);
            }
            else
            {
                report.ClipStatus = "capture_failed";
                report.ClipFile = "";
                report.ClipError = result.Error.Length <= 130
                    ? result.Error : result.Error.Substring(0, 130);
            }

            string temp = infoPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteObject(temp, report);
                File.Replace(temp, infoPath, null);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }

            // The individual report remains canonical if the index update
            // cannot complete; next load reconciles from Info.json.
            indexed.ClipStatus = report.ClipStatus;
            SaveIndex();
            File.WriteAllText(Path.Combine(directory, "Info.txt"),
                BuildReadable(report), Encoding.UTF8);
        }

        private void EnsureIndexLoaded()
        {
            if (_index != null)
            {
                return;
            }

            Directory.CreateDirectory(_root);

            // Reconcile the index with the source-of-truth report folders once
            // per launch, on the background writer. This recovers a report
            // whose Info.json survived a crash before Index.json was replaced,
            // and removes index entries whose report folders were deleted.
            var rebuilt = new IndexDocument();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(_root,
                "Info.json", SearchOption.AllDirectories))
            {
                try
                {
                    Report report = ReadObject<Report>(file);
                    if (report.Schema == ReportSchema &&
                        !string.IsNullOrEmpty(report.ReportId) &&
                        seen.Add(report.ReportId))
                    {
                        // Ground the index path in the actual existing file,
                        // not a possibly stale path embedded in its JSON.
                        string parent = Path.GetDirectoryName(file) ?? _root;
                        report.RelativeDirectory = Path.GetRelativePath(_root, parent)
                            .Replace('\\', '/');
                        rebuilt.Reports.Add(ToIndexEntry(report));
                    }
                }
                catch (Exception)
                {
                    // Do not make one malformed report destroy other entries.
                }
            }

            rebuilt.Reports.Sort((a, b) =>
                StringComparer.Ordinal.Compare(a.TimestampUtc, b.TimestampUtc));
            _index = rebuilt;
            SaveIndex();
        }

        private static IndexEntry ToIndexEntry(Report report)
        {
            return new IndexEntry
            {
                ReportId = report.ReportId,
                UserId = report.UserId,
                PlayerName = report.PlayerName,
                TimestampUtc = report.TimestampUtc,
                RoomCode = report.RoomCode,
                Reason = report.Reason,
                Decision = report.Decision,
                Directory = report.RelativeDirectory,
                ClipStatus = report.ClipStatus
            };
        }

        private void SaveIndex()
        {
            _index!.UpdatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            string temp = _indexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteObject(temp, _index);
                if (File.Exists(_indexPath))
                {
                    // Same-volume replacement avoids partially written indexes.
                    File.Replace(temp, _indexPath, null);
                }
                else
                {
                    File.Move(temp, _indexPath);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        private static void WriteObject<T>(string path, T item)
        {
            using var stream = new FileStream(path, FileMode.CreateNew,
                FileAccess.Write, FileShare.None);
            var serializer = new DataContractJsonSerializer(typeof(T));
            serializer.WriteObject(stream, item);
            stream.Flush(true);
        }

        private static T ReadObject<T>(string path)
        {
            using var stream = File.OpenRead(path);
            var serializer = new DataContractJsonSerializer(typeof(T));
            return (T)(serializer.ReadObject(stream) ??
                throw new InvalidDataException("Empty JSON archive record"));
        }

        private static string SafeSegment(string value, int length, string fallback)
        {
            var result = new StringBuilder(length);
            bool modified = false;
            foreach (char c in value ?? "")
            {
                if (result.Length >= length)
                {
                    modified = true;
                    break;
                }

                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || c == '_' || c == '-')
                {
                    result.Append(c);
                }
                else
                {
                    modified = true;
                    result.Append('_');
                }
            }

            string cleaned = result.ToString().Trim('_', '-', ' ', '.');
            if (string.IsNullOrEmpty(cleaned))
            {
                cleaned = fallback;
                modified = true;
            }
            string upper = cleaned.ToUpperInvariant();
            if (upper == "CON" || upper == "PRN" || upper == "AUX" ||
                upper == "NUL" ||
                (upper.Length == 4 &&
                 (upper.StartsWith("COM", StringComparison.Ordinal) ||
                  upper.StartsWith("LPT", StringComparison.Ordinal)) &&
                 upper[3] >= '1' && upper[3] <= '9'))
            {
                cleaned = "_" + cleaned;
                modified = true;
            }

            if (modified)
            {
                // Avoid collisions between IDs that sanitize to the same
                // Windows filename, without ever including path separators.
                using SHA256 sha = SHA256.Create();
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""));
                cleaned = cleaned.Substring(0, Math.Min(cleaned.Length, Math.Max(1, length - 9))) +
                    "_" + BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
            }

            return cleaned;
        }

        private static string BuildReadable(Report report)
        {
            var text = new StringBuilder(1100);
            text.AppendLine(report.Decision == "confirmed_by_user"
                ? "FACM | USER-CONFIRMED DETECTOR OBSERVATION"
                : "FACM | LOCAL PLAYER REPORT");
            text.AppendLine("============================================================");
            text.AppendLine("Player        : " + LocalIncidentReports.Human(report.PlayerName, 40));
            text.AppendLine("Player ID     : " + LocalIncidentReports.Human(report.UserId, 96));
            text.AppendLine("Room          : " + LocalIncidentReports.Human(report.RoomCode, 48));
            text.AppendLine("Report ID     : " + report.ReportId);
            text.AppendLine("Reviewed local: " + report.TimestampLocal);
            text.AppendLine("Reviewed UTC  : " + report.TimestampUtc);
            text.AppendLine("Detected UTC  : " + report.DetectedUtc);
            text.AppendLine("Case type     : " + LocalIncidentReports.Human(report.Kind, 48));
            text.AppendLine("Reason        : " + LocalIncidentReports.Human(report.Reason, 180));
            text.AppendLine("User note     : " + LocalIncidentReports.Human(report.Note, 160));
            if (report.PeakSpeed.HasValue)
            {
                text.AppendLine("Peak horiz.   : " +
                    report.PeakSpeed.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                    " m/s");
            }
            text.AppendLine("Decision      : " + (report.Decision == "confirmed_by_user"
                ? "CONFIRMED BY USER (NOT independent verification)"
                : "REPORTED LOCALLY (manual user assessment)"));
            text.AppendLine("Cheating proof: NOT ESTABLISHED by this record");
            text.AppendLine("Game report   : NOT SENT");
            text.AppendLine("Video         : " +
                (report.ClipStatus == "saved" ? "SAVED" :
                    report.ClipStatus == "capture_failed" ? "CAPTURE FAILED" :
                    "NOT CAPTURED"));
            text.AppendLine("Clip file     : " +
                (string.IsNullOrEmpty(report.ClipFile)
                    ? "(none)" : report.ClipFile));
            if (!string.IsNullOrEmpty(report.ClipError))
            {
                text.AppendLine("Clip error    : " + report.ClipError);
            }
            text.AppendLine("Suggested clip: " + report.SuggestedClipBaseName);
            text.AppendLine("============================================================");
            return text.ToString();
        }
    }
}
