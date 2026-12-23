using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace FuckAllCheatersMenu
{
    // Disk IO is never performed on the Unity render/update thread.
    // A bounded queue and single background worker prevent report floods
    // from causing unbounded allocations or parallel filesystem writes.
    internal sealed class IncidentFileWriter : IDisposable
    {
        private const int MaxQueued = 512;
        private const long RotateAtBytes = 4L * 1024 * 1024;
        private const string TsvHeader = "UTC\tKind\tUserID\tPlayer\tReason\tRoomCode\n";

        private readonly string _tsvPath;
        private readonly string _jsonPath;
        private readonly string _readablePath;
        private readonly ConcurrentQueue<Line> _queue = new();
        // Explicit manual reports have their own non-dropping queue. The
        // regular auto-evidence queue remains bounded to avoid floods.
        private readonly ConcurrentQueue<ReportArchive.Report> _manualReports = new();
        private readonly ConcurrentQueue<ClipArchiveResult> _clipUpdates = new();
        private readonly ReportArchive _archive;
        private readonly AutoResetEvent _signal = new(false);
        private readonly Thread _worker;
        private int _queued;
        private int _manualPending;
        private int _clipPending;
        private int _stopping;
        private int _writtenJson;
        private int _dropped;
        private bool _legacyTsvHeaderChecked;
        private string? _error;

        private enum LineKind
        {
            Tsv,
            Json,
            Readable
        }

        private readonly struct Line
        {
            internal readonly string Text;
            internal readonly LineKind Kind;

            internal Line(string text, LineKind kind)
            {
                Text = text;
                Kind = kind;
            }
        }

        public int WrittenJsonCount => Volatile.Read(ref _writtenJson);
        public int DroppedCount => Volatile.Read(ref _dropped);
        internal Action<ReportArchive.Report>? OnReportArchived;
        internal Action<ClipArchiveResult, bool, string>? OnClipUpdated;

        public IncidentFileWriter(string tsvPath, string jsonPath, string reportsRoot)
        {
            _tsvPath = tsvPath;
            _jsonPath = jsonPath;
            _readablePath = Path.ChangeExtension(jsonPath, ".txt");
            _archive = new ReportArchive(reportsRoot);
            _worker = new Thread(WriteLoop)
            {
                IsBackground = true,
                Name = "FACM Evidence File Writer",
                Priority = ThreadPriority.BelowNormal
            };
            _worker.Start();
        }

        public void EnqueueTsv(string line)
        {
            Add(line, LineKind.Tsv);
        }

        public void EnqueueJson(string line)
        {
            Add(line, LineKind.Json);
        }

        public void EnqueueReadable(string text)
        {
            Add(text, LineKind.Readable);
        }

        public void EnqueueManualReport(ReportArchive.Report report)
        {
            if (Volatile.Read(ref _stopping) != 0)
            {
                return;
            }

            // Never silently discard a manually submitted report when an
            // unrelated automated detector floods the bounded log queue.
            Interlocked.Increment(ref _manualPending);
            _manualReports.Enqueue(report);
            _signal.Set();
        }

        internal void EnqueueClipUpdate(ClipArchiveResult result)
        {
            if (Volatile.Read(ref _stopping) != 0)
            {
                return;
            }

            Interlocked.Increment(ref _clipPending);
            _clipUpdates.Enqueue(result);
            _signal.Set();
        }

        public string? TakeError()
        {
            return Interlocked.Exchange(ref _error, null);
        }

        private void Add(string text, LineKind kind)
        {
            if (Volatile.Read(ref _stopping) != 0 || string.IsNullOrEmpty(text))
            {
                return;
            }

            if (Interlocked.Increment(ref _queued) > MaxQueued)
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.Increment(ref _dropped);
                return;
            }

            _queue.Enqueue(new Line(text, kind));
            _signal.Set();
        }

        private void WriteLoop()
        {
            while (Volatile.Read(ref _stopping) == 0 ||
                Volatile.Read(ref _queued) > 0 || Volatile.Read(ref _manualPending) > 0 ||
                Volatile.Read(ref _clipPending) > 0)
            {
                // Sleep until a real incident is queued or shutdown occurs.
                // The previous 200 ms polling loop created fresh StringBuilders
                // even when no evidence was being written.
                if (Volatile.Read(ref _queued) == 0 &&
                    Volatile.Read(ref _manualPending) == 0 &&
                    Volatile.Read(ref _clipPending) == 0 &&
                    Volatile.Read(ref _stopping) == 0)
                {
                    _signal.WaitOne();
                }

                var tsv = new StringBuilder();
                var json = new StringBuilder();
                var readable = new StringBuilder();
                int jsonCount = 0;
                int processed = 0;

                while (processed++ < 256 && _queue.TryDequeue(out Line next))
                {
                    Interlocked.Decrement(ref _queued);
                    if (next.Kind == LineKind.Json)
                    {
                        json.Append(next.Text);
                        jsonCount++;
                    }
                    else if (next.Kind == LineKind.Readable)
                    {
                        readable.Append(next.Text);
                    }
                    else
                    {
                        tsv.Append(next.Text);
                    }
                }

                if (tsv.Length > 0)
                {
                    try
                    {
                        if (!_legacyTsvHeaderChecked)
                        {
                            if (File.Exists(_tsvPath))
                            {
                                MigrateLegacyEvidenceHeader(_tsvPath);
                            }
                            _legacyTsvHeaderChecked = true;
                        }
                        AppendRotating(_tsvPath, tsv.ToString(), TsvHeader);
                    }
                    catch (Exception error)
                    {
                        Interlocked.CompareExchange(ref _error, error.Message, null);
                    }
                }

                if (json.Length > 0)
                {
                    try
                    {
                        AppendRotating(_jsonPath, json.ToString(), null);
                        Interlocked.Add(ref _writtenJson, jsonCount);
                    }
                    catch (Exception error)
                    {
                        Interlocked.CompareExchange(ref _error, error.Message, null);
                    }
                }

                if (readable.Length > 0)
                {
                    try
                    {
                        AppendRotating(_readablePath, readable.ToString(), null);
                    }
                    catch (Exception error)
                    {
                        Interlocked.CompareExchange(ref _error, error.Message, null);
                    }
                }

                // Directory creation, JSON serialization and atomic index
                // updates happen strictly here, off the VR render thread.
                int archives = 0;
                while (archives++ < 16 &&
                    _manualReports.TryDequeue(out ReportArchive.Report report))
                {
                    Interlocked.Decrement(ref _manualPending);
                    try
                    {
                        _archive.Save(report);
                        // Called after a successful durable folder + index
                        // save, so OBS can safely copy video into the folder.
                        try
                        {
                            OnReportArchived?.Invoke(report);
                        }
                        catch (Exception error)
                        {
                            Interlocked.CompareExchange(ref _error,
                                "OBS dispatch: " + error.Message, null);
                        }
                    }
                    catch (Exception error)
                    {
                        Interlocked.CompareExchange(ref _error,
                            "Manual report archive: " + error.Message, null);
                    }
                }

                int clipUpdates = 0;
                while (clipUpdates++ < 16 &&
                    _clipUpdates.TryDequeue(out ClipArchiveResult update))
                {
                    Interlocked.Decrement(ref _clipPending);
                    bool success = false;
                    string errorText = "";
                    try
                    {
                        _archive.UpdateClip(update);
                        success = true;
                    }
                    catch (Exception error)
                    {
                        errorText = error.Message;
                        Interlocked.CompareExchange(ref _error,
                            "OBS clip archive: " + errorText, null);
                    }

                    try
                    {
                        OnClipUpdated?.Invoke(update, success, errorText);
                    }
                    catch (Exception)
                    {
                        // Diagnostic callback cannot break disk writer.
                    }
                }
            }
        }

        private static void AppendRotating(string path, string text, string? header)
        {
            bool exists = File.Exists(path);
            if (exists && new FileInfo(path).Length >= RotateAtBytes)
            {
                File.Copy(path, path + ".previous", true);
                File.Delete(path);
                exists = false;
            }

            if (!exists && header != null)
            {
                File.AppendAllText(path, header, Encoding.UTF8);
            }

            File.AppendAllText(path, text, Encoding.UTF8);
        }

        private static void MigrateLegacyEvidenceHeader(string path)
        {
            const string oldHeader = "UTC\tKind\tUserID\tPlayer\tReason";
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0 || lines[0].TrimStart('\uFEFF') != oldHeader)
            {
                return;
            }

            var updated = new StringBuilder();
            updated.AppendLine(oldHeader + "\tRoomCode");
            for (int i = 1; i < lines.Length; i++)
            {
                updated.Append(lines[i]);
                if (!string.IsNullOrEmpty(lines[i]))
                {
                    updated.Append('\t');
                }
                updated.Append('\n');
            }

            // Done only once on the writer thread, and only for an existing
            // small rotated evidence log (4 MiB cap).
            File.WriteAllText(path, updated.ToString(), Encoding.UTF8);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopping, 1) != 0)
            {
                return;
            }

            _signal.Set();
            if (_worker.Join(1500))
            {
                _signal.Dispose();
            }
            // On a slow disk the background worker may finish after teardown.
            // It remains a background thread and is never aborted.
        }
    }
}
