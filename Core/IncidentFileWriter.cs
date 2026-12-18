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
        private readonly ConcurrentQueue<Line> _queue = new();
        private readonly AutoResetEvent _signal = new(false);
        private readonly Thread _worker;
        private int _queued;
        private int _stopping;
        private int _writtenJson;
        private int _dropped;
        private string? _error;

        private readonly struct Line
        {
            internal readonly string Text;
            internal readonly bool Json;

            internal Line(string text, bool json)
            {
                Text = text;
                Json = json;
            }
        }

        public int WrittenJsonCount => Volatile.Read(ref _writtenJson);
        public int DroppedCount => Volatile.Read(ref _dropped);

        public IncidentFileWriter(string tsvPath, string jsonPath)
        {
            _tsvPath = tsvPath;
            _jsonPath = jsonPath;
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
            Add(line, false);
        }

        public void EnqueueJson(string line)
        {
            Add(line, true);
        }

        public string? TakeError()
        {
            return Interlocked.Exchange(ref _error, null);
        }

        private void Add(string text, bool json)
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

            _queue.Enqueue(new Line(text, json));
            _signal.Set();
        }

        private void WriteLoop()
        {
            while (Volatile.Read(ref _stopping) == 0 || Volatile.Read(ref _queued) > 0)
            {
                // Sleep until a real incident is queued or shutdown occurs.
                // The previous 200 ms polling loop created fresh StringBuilders
                // even when no evidence was being written.
                if (Volatile.Read(ref _queued) == 0 && Volatile.Read(ref _stopping) == 0)
                {
                    _signal.WaitOne();
                }

                var tsv = new StringBuilder();
                var json = new StringBuilder();
                int jsonCount = 0;
                int processed = 0;

                while (processed++ < 256 && _queue.TryDequeue(out Line next))
                {
                    Interlocked.Decrement(ref _queued);
                    if (next.Json)
                    {
                        json.Append(next.Text);
                        jsonCount++;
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
