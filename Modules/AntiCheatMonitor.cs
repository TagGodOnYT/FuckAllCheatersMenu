using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;

namespace FuckAllCheatersMenu
{
    internal sealed class AntiCheatMonitor : ILocalModule, IDisposable
    {
        private const string PatchId = "com.nexa.fuckallcheatersmenu.reportobserver";
        private const int QuestScoreReviewThreshold = 4;
        private static AntiCheatMonitor? _instance;
        private readonly ConcurrentQueue<(string Id, string Reason, string Name)> _pending = new();
        private readonly Dictionary<string, ReportInfo> _reports = new();
        private readonly Action<string> _log;
        private readonly Harmony _harmony = new Harmony(PatchId);
        private MethodInfo? _target;
        private object? _room;
        private ModuleManager? _manager;
        public Action<string, string, string, int, int, bool>? OnAntiCheatSignal { get; set; }
        public bool ShowReports { get; private set; } = true;
        public bool Available => _target != null;

        public AntiCheatMonitor(Action<string> log)
        {
            _log = log;
        }

        public void Register(ModuleManager manager)
        {
            _manager = manager;
            manager.Register("Player Inspector", new MenuEntry("AC Report Tags", () =>
            {
                ShowReports = !ShowReports;
                manager.Status = Available ? "Report tags updated" : "Report observer unavailable";
            }, () => ShowReports));
            manager.Register("Player Inspector", new MenuEntry("Clear Report Tags", () =>
            {
                Clear();
                manager.Status = "Local report history cleared";
            }));

            try
            {
                var target = AccessTools.Method(typeof(MonkeAgent), "SendReport",
                    new[] { typeof(string), typeof(string), typeof(string) });
                var postfix = AccessTools.Method(typeof(AntiCheatMonitor), nameof(ObserveReport));

                if (target == null || postfix == null)
                {
                    throw new MissingMethodException("MonkeAgent.SendReport");
                }

                _instance = this;
                _harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                _target = target;
                _log("Read-only anti-cheat report observer initialized.");
            }
            catch (Exception error)
            {
                _instance = null;
                _log("Report observer unavailable: " + error.Message);
            }
        }

        private static void ObserveReport(string __0, string __1, string __2)
        {
            // Observation only. No return value, argument changes or report suppression.
            try
            {
                if (_instance != null && !string.IsNullOrEmpty(__1) && _instance._pending.Count < 256)
                {
                    _instance._pending.Enqueue((__1, __0 ?? "Unspecified", __2 ?? ""));
                }
            }
            catch
            {
                // Observer failures must never interfere with the game's reporting.
            }
        }

        public void Tick(float deltaTime)
        {
            object? room = PhotonNetwork.CurrentRoom;

            if (!ReferenceEquals(room, _room))
            {
                _room = room;
                Clear();
            }

            // Bound work per Unity frame. A flood of SendReport calls must
            // not keep the main thread draining the observer indefinitely.
            int processed = 0;
            while (processed++ < 48 && _pending.TryDequeue(out var report))
            {
                if (room == null)
                {
                    continue;
                }

                // Ignore this noisy game's report reason in FACM's local
                // AC indicators and review cases. The game's actual
                // MonkeAgent.SendReport call still executes unchanged.
                // Filter before allocating ReportInfo or raising a signal.
                string cleanReason = Clean(report.Reason, 80);
                if (cleanReason.IndexOf("SetOwnershipFromMasterClient",
                    StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (!_reports.TryGetValue(report.Id, out var info))
                {
                    if (_reports.Count >= 128)
                    {
                        continue;
                    }

                    info = new ReportInfo();
                    _reports.Add(report.Id, info);
                }

                DateTime now = DateTime.UtcNow;
                info.Count++;
                info.LatestReason = cleanReason;
                info.LastSeenUtc = now;

                // Track local SendReport observations with this exact reason
                // separately. It does not expose actual QuestScore RPC volume.
                bool isQuestScore = cleanReason.IndexOf("UpdateQuestScore",
                    StringComparison.OrdinalIgnoreCase) >= 0;
                if (isQuestScore)
                {
                    info.QuestScoreReports++;
                }

                // Normal reasons retain the existing baseline and throttle.
                // QuestScore needs four observed reports for its own reason,
                // independent of other reports from the same user.
                bool increased = isQuestScore
                    ? info.QuestScoreReports >= QuestScoreReviewThreshold &&
                        info.QuestScoreReports > info.LastQuestScoreEvidenceCount
                    : info.Count > 1 && info.Count > info.LastEvidenceCount;
                bool evidenceDue = isQuestScore
                    ? now - info.LastQuestScoreEvidenceUtc >= TimeSpan.FromSeconds(15)
                    : now - info.LastEvidenceUtc >= TimeSpan.FromSeconds(15);

                if (increased && evidenceDue)
                {
                    int observedCount;
                    if (isQuestScore)
                    {
                        info.LastQuestScoreEvidenceCount = info.QuestScoreReports;
                        info.LastQuestScoreEvidenceUtc = now;
                        observedCount = info.QuestScoreReports;
                    }
                    else
                    {
                        info.LastEvidenceCount = info.Count;
                        info.LastEvidenceUtc = now;
                        observedCount = info.Count;
                    }

                    try
                    {
                        OnAntiCheatSignal?.Invoke(report.Id, report.Name,
                            cleanReason, observedCount, info.Count, isQuestScore);
                    }
                    catch (Exception error)
                    {
                        _log("Local anti-cheat observation failed: " + error.Message);
                    }
                }
            }
        }

        public ReportInfo? GetReport(string id)
        {
            return ShowReports ? GetObservedReport(id) : null;
        }

        // Inspector data is available even when AC nameplate tags are hidden.
        public ReportInfo? GetObservedReport(string id)
        {
            return _reports.TryGetValue(id, out var info) ? info : null;
        }

        private void Clear()
        {
            _reports.Clear();

            while (_pending.TryDequeue(out _))
            {
            }
        }

        internal static string Clean(string value, int limit)
        {
            var result = new System.Text.StringBuilder();

            foreach (char ch in value)
            {
                if (result.Length >= limit)
                {
                    break;
                }

                if (!char.IsControl(ch))
                {
                    result.Append(ch);
                }
            }

            return result.ToString().Trim();
        }

        public void Dispose()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            if (_target != null)
            {
                _harmony.Unpatch(_target, HarmonyPatchType.Postfix, PatchId);
                _target = null;
            }

            Clear();
        }

        internal sealed class ReportInfo
        {
            public int Count;
            public string LatestReason = "";
            public DateTime LastSeenUtc;
            public DateTime LastEvidenceUtc;
            public int LastEvidenceCount;
            public int QuestScoreReports;
            public DateTime LastQuestScoreEvidenceUtc;
            public int LastQuestScoreEvidenceCount;
        }
    }
}
