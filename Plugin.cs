using System.IO;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.8.20")]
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
        private PlayerTargeting? _playerTargeting;
        private LocalUserReports? _localUserReports;
        private RecentRooms? _recentRooms;
        private Vector3 _mountOffset;
        private Vector3 _mountEuler;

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
                saveEvidence);
            _antiCrash = new AntiCrash(message => Logger.LogInfo(message));
            _antiCrash.OnUnsafeNetworkEvent = (reason, sender) => _safety?.NetworkGuard(reason, sender);
            _mountOffset = new Vector3(
                Config.Bind("WristMount", "PivotX", 0.125f, "Wrist hover clearance along the panel normal in meters.").Value,
                Config.Bind("WristMount", "PivotY", 0.025f, "Wrist pivot hand-local Y offset in meters.").Value,
                Config.Bind("WristMount", "PivotZ", -0.125f, "Wrist pivot back toward the forearm in meters.").Value);
            _mountEuler = new Vector3(
                Config.Bind("WristMount", "RotationX", 0f, "Additional panel-local X rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationY", 0f, "Additional panel-local Y rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationZ", 0f, "Additional panel-local Z rotation in degrees.").Value);
            _diagnostics = new LocalDiagnostics(message => Logger.LogInfo(message));
            _settings = new LocalMenuSettings(Config);
            _modules.AddModule(_diagnostics);
            _modules.AddModule(_settings);
            _modules.AddModule(_safety!);
            _localUserReports = new LocalUserReports(Config);
            _safety!.Reviews.OnUserReported = id => _localUserReports.Mark(id);
            _modules.AddModule(_localUserReports);
            _reportMonitor = new AntiCheatMonitor(message => Logger.LogInfo(message));
            _reportMonitor.OnAntiCheatSignal = (id, name, reason, count) =>
                _safety?.AntiCheatSignal(id, name, reason, count);
            _nameplates = new PlayerNameplates(_reportMonitor, _localUserReports);
            _modules.AddModule(_reportMonitor);
            _modules.AddModule(_nameplates);
            _playerTargeting = new PlayerTargeting(_settings);
            _playerTargeting.OnProfileSelected = player => _menu?.OpenProfile(player);
            _playerTargeting.OnReportSelected = player => _menu?.OpenReportDraft(player);
            _modules.AddModule(_playerTargeting);
            _recentRooms = new RecentRooms(Config);
            _modules.AddModule(_recentRooms);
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
            Logger.LogInfo("FACM 0.8.16 review/room tools active; local incident file capture is " +
                (saveEvidence.Value ? "ON" : "OFF") + "; protection remains on.");
        }

        private void LateUpdate()
        {
            _watchdog?.Beat("FACM memory guard");
            _antiCrash?.TickMemoryPressure();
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
            _menu = new WristMenu(_modules, _diagnostics, _settings, _safety!.Reviews, _recentRooms!, _mountOffset, _mountEuler, message => Logger.LogInfo(message));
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
            _recentRooms?.Dispose();
            _recentRooms = null;
            _reportMonitor?.Dispose();
            _antiCrash?.Dispose();
            _safety?.Dispose();
            _safety = null;
            _alerts = null;
        }
    }
}
