using System.IO;
using BepInEx;
using BepInEx.Configuration;
using FuckAllCheatersMenu.Modules;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.8.34")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private WristMenu? _menu;
        private readonly ModuleManager _modules = new ModuleManager();
        private LocalDiagnostics _diagnostics = null!;
        private LocalMenuSettings _settings = null!;
        private AntiCheatMonitor? _reportMonitor;
        private AntiCrash? _antiCrash;
        private HangWatchdog? _watchdog;
        private SafetyEvidence? _safety;
        private VrSafetyNotifications? _alerts;
        private PlayerNameplates? _nameplates;
        private StaffCosmeticObserver? _staffCosmetics;
        private PlayerTargeting? _playerTargeting;
        private LocalUserReports? _localUserReports;
        private RecentRooms? _recentRooms;
        private DisconnectObserver? _disconnectObserver;
        private ObsReplayCapture? _obsCapture;

        private void Awake()
        {
            _alerts = new VrSafetyNotifications();

            // TEMPORARY A/B isolation for v0.8.1+ stutters. Disabling
            // file capture preserves all anti-crash guards and alerts.
            ConfigEntry<bool> saveEvidence = Config.Bind("Evidence", "SaveLocalEvidence", false,
                "Save local TSV and JSONL incident files. Disabled by default for performance isolation; toggle in VR menu.");
            _safety = new SafetyEvidence(_alerts, message => Logger.LogInfo(message),
                Path.Combine(Paths.BepInExRootPath, "FACM-Evidence.tsv"),
                Path.Combine(Paths.BepInExRootPath, "FACM-Reports.jsonl"),
                Path.Combine(Paths.GameRootPath, "Reports"),
                saveEvidence);
            bool signalQuarantine = Config.Bind("Protection",
                "QuarantineMalformedSignalFloods", true,
                "Temporarily skip GTSignalRelay event codes from a remote actor only " +
                "after 8 malformed-data exceptions in 2 seconds. " +
                "Quarantine lasts 3 seconds; affects only that event handler. " +
                "Disable if it interferes with legitimate room features. Restart to apply.").Value;
            _antiCrash = new AntiCrash(message => Logger.LogInfo(message),
                signalQuarantine);
            _antiCrash.OnUnsafeNetworkEvent = (reason, sender) => _safety?.NetworkGuard(reason, sender);
            _diagnostics = new LocalDiagnostics(message => Logger.LogInfo(message));
            _settings = new LocalMenuSettings(Config);
            _modules.AddModule(_diagnostics);
            _modules.AddModule(_settings);
            _modules.AddModule(_safety!);
            _localUserReports = new LocalUserReports(Config);
            _safety!.Reviews.OnUserReported = id => _localUserReports.Mark(id);
            _modules.AddModule(_localUserReports);
            // OBS runs only when a user confirms a local report or a
            // detector observation. All WebSocket and video IO is off-thread.
            _obsCapture = new ObsReplayCapture(Config,
                Path.Combine(Paths.GameRootPath, "Reports"), _alerts,
                result => _safety?.QueueClipUpdate(result),
                message => Logger.LogInfo(message));
            _safety.OnReportArchived = report => _obsCapture?.QueueReport(report);
            _safety.OnClipUpdated = (result, success, error) =>
                _obsCapture?.ArchiveCompleted(result, success, error);
            _modules.AddModule(_obsCapture);
            _reportMonitor = new AntiCheatMonitor(message => Logger.LogInfo(message));
            _reportMonitor.OnAntiCheatSignal = (id, name, reason, count, totalCount, reasonSpecific) =>
                _safety?.AntiCheatSignal(id, name, reason, count, totalCount, reasonSpecific);
            _nameplates = new PlayerNameplates(_reportMonitor, _localUserReports);
            _modules.AddModule(_reportMonitor);
            _modules.AddModule(_nameplates);
            _staffCosmetics = new StaffCosmeticObserver(Config, _alerts,
                message => Logger.LogInfo(message));
            _modules.AddModule(_staffCosmetics);
            _playerTargeting = new PlayerTargeting(_settings);
            _playerTargeting.OnProfileSelected = player => _menu?.OpenProfile(player);
            _playerTargeting.OnReportSelected = player => _menu?.OpenReportDraft(player);
            _modules.AddModule(_playerTargeting);
            _recentRooms = new RecentRooms(Config);
            _modules.AddModule(_recentRooms);
            var massTagObserver = new MassTagObserver();
            massTagObserver.OnRoomAnomaly = incident => _safety?.RoomMassTagAnomaly(incident);
            _modules.AddModule(massTagObserver);
            // Only IDs independently verified and entered locally can trigger
            // the staff-arrival correlation. Never trust nicknames or cosmetics.
            ConfigEntry<string> verifiedStaff = Config.Bind("Safety",
                "VerifiedStaffUserIds", "",
                "Comma-separated verified Gorilla Tag user IDs for staff-arrival correlation. " +
                "Empty by default; do not use nicknames or unverified cosmetics. Restart to reload.");
            _disconnectObserver = new DisconnectObserver(
                message => Logger.LogInfo(message), verifiedStaff);
            _disconnectObserver.OnDeparture = eventSnapshot =>
                _safety?.RemotePlayerDeparted(eventSnapshot);
            _modules.AddModule(_disconnectObserver);
            CreateMenu();
            // The hang watchdog instruments every RPC it observes and takes
            // synchronization locks on those hot paths. It's diagnostic,
            // not a protective guard, so leave it disabled in normal VR play.
            bool enableWatchdog = Config.Bind("Diagnostics", "EnableHangWatchdog", false,
                "Extra RPC/Photon hang tracing (costs CPU). Restart Gorilla Tag to change.").Value;
            if (enableWatchdog)
            {
                _watchdog = new HangWatchdog(Path.Combine(Paths.BepInExRootPath, "FACM-Hang.log"),
                    message => Logger.LogInfo(message));
            }
            Logger.LogInfo("FACM 0.8.34 targeted malformed-signal flood quarantine " +
                (signalQuarantine ? "ON" : "OFF") +
                "; automatic incident files " + (saveEvidence.Value ? "ON" : "OFF") +
                "; OBS replay integration available.");
        }

        private void LateUpdate()
        {
            _watchdog?.Beat("FACM memory guard");
            _antiCrash?.TickMemoryPressure();
            _antiCrash?.TickSignalQuarantine();
            _watchdog?.Beat("FACM module updates");
            _modules.Tick(Time.unscaledDeltaTime);
            if (_menu == null || !_menu.IsAlive)
            {
                _menu?.Dispose();
                CreateMenu();
            }

            _watchdog?.Beat("FACM wrist menu");
            _menu?.Tick();
            _watchdog?.Beat("Outside FACM LateUpdate");
        }

        private void CreateMenu()
        {
            _menu = new WristMenu(_modules, _diagnostics, _settings, _safety!.Reviews,
                _recentRooms!, _reportMonitor!, _localUserReports!, message => Logger.LogInfo(message));
        }

        private void OnDestroy()
        {
            _watchdog?.Dispose();
            _watchdog = null;
            _menu?.Dispose();
            _menu = null;
            _playerTargeting?.Dispose();
            _playerTargeting = null;
            _nameplates?.Dispose();
            _staffCosmetics?.Dispose();
            _staffCosmetics = null;
            _recentRooms?.Dispose();
            _recentRooms = null;
            _reportMonitor?.Dispose();
            _disconnectObserver?.Dispose();
            _disconnectObserver = null;
            _antiCrash?.Dispose();
            // Clip worker may still be copying; prevent new captures while
            // the writer is draining its last archived reports.
            if (_safety != null)
            {
                _safety.OnReportArchived = null;
                _safety.OnClipUpdated = null;
            }
            _obsCapture?.Dispose();
            _obsCapture = null;
            _safety?.Dispose();
            _safety = null;
            _alerts = null;
        }
    }
}
