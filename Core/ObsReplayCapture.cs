using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BepInEx.Configuration;

namespace FuckAllCheatersMenu
{
    // OBS Studio 28+ obs-websocket v5; no video capture happens inside Unity.
    // WebSocket, copy, and wait operations run only on a background thread.
    internal sealed class ObsReplayCapture : ILocalModule, IDisposable
    {
        private const int OutputsSubscription = 64;
        private const int MaxPending = 12;
        private const int MaxMessageBytes = 65536;
        private const int OperationTimeoutSeconds = 16;

        private readonly ConcurrentQueue<Request> _requests = new();
        private readonly ConcurrentQueue<UiMessage> _messages = new();
        private readonly AutoResetEvent _signal = new(false);
        private readonly Thread _worker;
        private readonly ConfigEntry<bool> _enabled;
        private readonly ConfigEntry<int> _port;
        private readonly ConfigEntry<string> _password;
        private readonly string _reportsRoot;
        private readonly Action<ClipArchiveResult> _archiveResult;
        private readonly VrSafetyNotifications _notifications;
        private readonly Action<string> _log;
        private ModuleManager? _manager;
        private int _pending;
        private int _stopping;
        private string _lastStatus = "OBS replay not checked";

        private readonly struct Request
        {
            internal readonly ReportArchive.Report? Report;
            internal Request(ReportArchive.Report? report)
            {
                Report = report;
            }
        }

        private readonly struct UiMessage
        {
            internal readonly string Title;
            internal readonly string Detail;
            internal readonly bool Error;
            internal UiMessage(string title, string detail, bool error)
            {
                Title = title;
                Detail = detail;
                Error = error;
            }
        }

        [DataContract]
        private sealed class Packet
        {
            [DataMember(Name = "op")] public int Op;
            [DataMember(Name = "d")] public PacketData? Data;
        }

        [DataContract]
        private sealed class PacketData
        {
            [DataMember(Name = "authentication")] public AuthData? Authentication;
            [DataMember(Name = "rpcVersion")] public int RpcVersion;
            [DataMember(Name = "requestId")] public string? RequestId;
            [DataMember(Name = "requestType")] public string? RequestType;
            [DataMember(Name = "requestStatus")] public StatusData? RequestStatus;
            [DataMember(Name = "responseData")] public ResponseData? ResponseData;
            [DataMember(Name = "eventType")] public string? EventType;
            [DataMember(Name = "eventData")] public ResponseData? EventData;
        }

        [DataContract]
        private sealed class AuthData
        {
            [DataMember(Name = "challenge")] public string? Challenge;
            [DataMember(Name = "salt")] public string? Salt;
        }

        [DataContract]
        private sealed class StatusData
        {
            [DataMember(Name = "result")] public bool Result;
            [DataMember(Name = "code")] public int Code;
            [DataMember(Name = "comment")] public string? Comment;
        }

        [DataContract]
        private sealed class ResponseData
        {
            [DataMember(Name = "outputActive")] public bool OutputActive;
            [DataMember(Name = "savedReplayPath")] public string? SavedReplayPath;
        }

        internal ObsReplayCapture(ConfigFile config, string reportsRoot,
            VrSafetyNotifications notifications, Action<ClipArchiveResult> archiveResult,
            Action<string> log)
        {
            _reportsRoot = reportsRoot;
            _notifications = notifications;
            _archiveResult = archiveResult;
            _log = log;
            _enabled = config.Bind("OBS", "ClipOnManualDecision", true,
                "Request an OBS Replay Buffer clip after Report Locally or Confirm Detection. " +
                "Does not start OBS or its Replay Buffer.");
            _port = config.Bind("OBS", "WebSocketPort", 4455,
                "OBS Tools > WebSocket Server Settings > port (localhost only).");
            _password = config.Bind("OBS", "WebSocketPassword", "",
                "OBS WebSocket password. IMPORTANT: this config stores plain text! " +
                "Instead set the FACM_OBS_PASSWORD environment variable to avoid storing it here.");
            _worker = new Thread(Worker)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "FACM OBS Replay Capture"
            };
            _worker.Start();
        }

        public void Register(ModuleManager manager)
        {
            _manager = manager;
            manager.Register("Settings", new MenuEntry("OBS Auto Clips", () =>
            {
                _enabled.Value = !_enabled.Value;
                manager.Status = _enabled.Value
                    ? "OBS replay clipping ON" : "OBS replay clipping OFF";
            }, () => _enabled.Value));

            manager.Register("Diagnostics", new MenuEntry("Check OBS Replay", () =>
            {
                Queue(new Request(null));
                manager.Status = "Checking OBS replay buffer...";
            }));

            manager.Register("Diagnostics", new MenuEntry("OBS Clip Status", () =>
            {
                manager.Status = _lastStatus + " | pending: " +
                    Volatile.Read(ref _pending);
            }));
        }

        internal void QueueReport(ReportArchive.Report report)
        {
            if (Volatile.Read(ref _stopping) != 0)
            {
                return;
            }

            if (!_enabled.Value)
            {
                _messages.Enqueue(new UiMessage("OBS CLIPS OFF",
                    "Enable Settings > OBS Auto Clips to save replay video", true));
                return;
            }

            _messages.Enqueue(new UiMessage("OBS CLIP REQUESTED",
                report.PlayerName + " | requesting replay", false));
            Queue(new Request(report));
        }

        private void Queue(Request request)
        {
            if (Volatile.Read(ref _stopping) != 0)
            {
                return;
            }

            if (Interlocked.Increment(ref _pending) > MaxPending)
            {
                Interlocked.Decrement(ref _pending);
                _messages.Enqueue(new UiMessage("OBS CLIP FAILED",
                    "Clip queue full; report preserved", true));
                if (request.Report != null)
                {
                    _archiveResult(new ClipArchiveResult(request.Report.ReportId,
                        "capture_failed", "", "OBS clip queue full"));
                }
                return;
            }

            _requests.Enqueue(request);
            _signal.Set();
        }

        public void Tick(float deltaTime)
        {
            while (_messages.TryDequeue(out UiMessage next))
            {
                _lastStatus = next.Title + ": " + next.Detail;
                if (_manager != null)
                {
                    _manager.Status = _lastStatus;
                }
                _notifications.ShowCritical(next.Title, next.Detail, next.Error);
            }
        }

        // Called only after the archive writer confirms Info.json + Index.json
        // were updated, so "SAVED" is never shown for an unindexed copy.
        internal void ArchiveCompleted(ClipArchiveResult result, bool success, string error)
        {
            string label = success && result.Status == "saved"
                ? "OBS CLIP SAVED" : "OBS CLIP FAILED";
            // The archived filename deliberately contains the complete
            // player ID for offline reports. Never send a filename, path,
            // exception text, or player identity to the VR notification or
            // wrist-menu status. Detailed failures remain in private logs.
            string detail = success && result.Status == "saved"
                ? "Replay archived to private case folder"
                : success
                    ? "Replay capture failed; check private logs"
                    : "Report index update failed; check private logs";
            _messages.Enqueue(new UiMessage(label, detail,
                label == "OBS CLIP FAILED"));
        }

        private void Worker()
        {
            while (Volatile.Read(ref _stopping) == 0 ||
                Volatile.Read(ref _pending) > 0)
            {
                if (_requests.IsEmpty && Volatile.Read(ref _stopping) == 0)
                {
                    _signal.WaitOne();
                }

                if (!_requests.TryDequeue(out Request next))
                {
                    continue;
                }

                Interlocked.Decrement(ref _pending);
                ReportArchive.Report? report = next.Report;
                try
                {
                    string? path = Capture(report != null);
                    if (report == null)
                    {
                        _messages.Enqueue(new UiMessage("OBS READY",
                            "WebSocket connected; Replay Buffer running", false));
                        continue;
                    }

                    if (string.IsNullOrEmpty(path))
                    {
                        throw new IOException("OBS gave no saved replay path");
                    }

                    string filename = CopyToArchive(path, report);
                    _archiveResult(new ClipArchiveResult(report.ReportId,
                        "saved", filename));
                }
                catch (Exception error)
                {
                    string message = Explain(error);
                    _log("FACM OBS replay: " + message);
                    if (report == null)
                    {
                        _messages.Enqueue(new UiMessage("OBS NOT READY",
                            message, true));
                    }
                    else
                    {
                        _archiveResult(new ClipArchiveResult(report.ReportId,
                            "capture_failed", "", message));
                    }
                }
            }
        }

        private string? Capture(bool save)
        {
            int port = _port.Value;
            if (port < 1 || port > 65535)
            {
                throw new InvalidOperationException("Invalid OBS port in FACM config");
            }

            // Fixed loopback address, never user-controlled remote endpoints.
            using var socket = new ClientWebSocket();
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(OperationTimeoutSeconds));
            var token = timeout.Token;
            socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/"), token)
                .GetAwaiter().GetResult();

            Packet hello = Receive(socket, token);
            if (hello.Op != 0 || hello.Data == null)
            {
                throw new IOException("OBS WebSocket v5 hello not received");
            }

            string authentication = "";
            if (hello.Data.Authentication != null)
            {
                string pass = Environment.GetEnvironmentVariable("FACM_OBS_PASSWORD") ??
                    _password.Value;
                if (string.IsNullOrEmpty(pass))
                {
                    throw new InvalidOperationException(
                        "Set OBS WebSocket password in FACM config or FACM_OBS_PASSWORD");
                }

                string challenge = hello.Data.Authentication.Challenge ?? "";
                string salt = hello.Data.Authentication.Salt ?? "";
                using SHA256 sha = SHA256.Create();
                string secret = Convert.ToBase64String(sha.ComputeHash(
                    Encoding.UTF8.GetBytes(pass + salt)));
                authentication = Convert.ToBase64String(sha.ComputeHash(
                    Encoding.UTF8.GetBytes(secret + challenge)));
            }

            // Outputs bitmask subscribes to ReplayBufferSaved events.
            Send(socket, "{\"op\":1,\"d\":{\"rpcVersion\":1," +
                "\"eventSubscriptions\":" + OutputsSubscription +
                (authentication.Length == 0 ? "" :
                    ",\"authentication\":\"" + authentication + "\"") +
                "}}", token);
            Packet identified;
            try
            {
                identified = Receive(socket, token);
            }
            catch (IOException)
            {
                throw new IOException("OBS rejected WebSocket identification; check the password");
            }

            if (identified.Op != 2)
            {
                throw new IOException("OBS WebSocket authentication failed");
            }

            string? replayPath = null;
            PacketData status = RequestResponse(socket, "GetReplayBufferStatus",
                token, ref replayPath);
            if (status.ResponseData == null || !status.ResponseData.OutputActive)
            {
                throw new InvalidOperationException(
                    "OBS Replay Buffer is OFF; start it in OBS first");
            }

            if (!save)
            {
                return null;
            }

            // Ignore any ReplayBufferSaved event seen during the preliminary
            // status check. Only associate an event after OUR save request.
            replayPath = null;
            RequestResponse(socket, "SaveReplayBuffer", token, ref replayPath);
            while (string.IsNullOrEmpty(replayPath))
            {
                Packet packet = Receive(socket, token);
                TrackReplaySaved(packet, ref replayPath);
            }

            return replayPath;
        }

        private static PacketData RequestResponse(ClientWebSocket socket, string type,
            CancellationToken token, ref string? replayPath)
        {
            string id = Guid.NewGuid().ToString("N");
            Send(socket, "{\"op\":6,\"d\":{\"requestType\":\"" + type +
                "\",\"requestId\":\"" + id + "\"}}", token);
            while (true)
            {
                Packet packet = Receive(socket, token);
                TrackReplaySaved(packet, ref replayPath);
                if (packet.Op != 7 || packet.Data?.RequestId != id)
                {
                    continue;
                }

                if (packet.Data.RequestStatus == null ||
                    !packet.Data.RequestStatus.Result)
                {
                    string comment = packet.Data.RequestStatus?.Comment ?? "";
                    throw new IOException("OBS " + type + " rejected (" +
                        (packet.Data.RequestStatus?.Code.ToString() ?? "unknown") +
                        "): " + comment);
                }

                return packet.Data;
            }
        }

        private static void TrackReplaySaved(Packet packet, ref string? path)
        {
            if (packet.Op == 5 &&
                packet.Data?.EventType == "ReplayBufferSaved" &&
                !string.IsNullOrWhiteSpace(packet.Data.EventData?.SavedReplayPath))
            {
                path = packet.Data.EventData!.SavedReplayPath;
            }
        }

        private static void Send(ClientWebSocket socket, string json,
            CancellationToken token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            socket.SendAsync(new ArraySegment<byte>(bytes),
                WebSocketMessageType.Text, true, token).GetAwaiter().GetResult();
        }

        private static Packet Receive(ClientWebSocket socket, CancellationToken token)
        {
            byte[] buffer = new byte[8192];
            using var stream = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = socket.ReceiveAsync(new ArraySegment<byte>(buffer), token)
                    .GetAwaiter().GetResult();
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new IOException("OBS closed the WebSocket connection");
                }
                if (result.MessageType != WebSocketMessageType.Text ||
                    stream.Length + result.Count > MaxMessageBytes)
                {
                    throw new IOException("Unexpected OBS WebSocket message");
                }
                stream.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            stream.Position = 0;
            var json = new DataContractJsonSerializer(typeof(Packet));
            return (Packet)(json.ReadObject(stream) ??
                throw new IOException("OBS returned empty JSON"));
        }

        private string CopyToArchive(string path, ReportArchive.Report report)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("OBS replay file not found");
            }

            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".mp4" && ext != ".mkv" && ext != ".mov" &&
                ext != ".flv" && ext != ".ts" && ext != ".webm")
            {
                throw new IOException("Unexpected OBS replay file type");
            }

            string directory = Path.GetFullPath(Path.Combine(_reportsRoot,
                report.RelativeDirectory.Replace('/', Path.DirectorySeparatorChar)));
            string root = Path.GetFullPath(_reportsRoot)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!directory.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Invalid report archive directory");
            }
            string targetName = report.SuggestedClipBaseName + ext;
            string target = Path.Combine(directory, targetName);
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
            if (!File.Exists(Path.Combine(directory, "Info.json")) ||
                File.Exists(target))
            {
                throw new IOException("Report missing or clip already exists");
            }

            try
            {
                File.Copy(path, temporary, false);
                if (new FileInfo(temporary).Length == 0L)
                {
                    throw new IOException("OBS replay file is empty");
                }

                File.Move(temporary, target);
                return targetName;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        private static string Explain(Exception error)
        {
            if (error is OperationCanceledException)
            {
                return "OBS timeout; check WebSocket and Replay Buffer";
            }
            if (error is WebSocketException)
            {
                return "Cannot connect to OBS on localhost; check WebSocket server";
            }

            string message = error.Message;
            return message.Length > 130 ? message.Substring(0, 130) : message;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopping, 1) != 0)
            {
                return;
            }

            _signal.Set();
            if (_worker.Join(400))
            {
                _signal.Dispose();
            }
        }
    }
}
