using BepInEx;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.7.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private WristMenu? _menu;
        private readonly ModuleManager _modules = new ModuleManager();
        private LocalDiagnostics _diagnostics = null!;
        private LocalMenuSettings _settings = null!;
        private AntiCheatMonitor? _reportMonitor;
        private AntiCrash? _antiCrash;
        private PlayerNameplates? _nameplates;
        private Vector3 _mountOffset;
        private Vector3 _mountEuler;

        private void Awake()
        {
            _antiCrash = new AntiCrash(message => Logger.LogInfo(message));
            _mountOffset = new Vector3(
                Config.Bind("WristMount", "OffsetX", 0.095f, "Hand-local X offset in meters.").Value,
                Config.Bind("WristMount", "OffsetY", 0.045f, "Hand-local Y offset in meters.").Value,
                Config.Bind("WristMount", "OffsetZ", -0.065f, "Hand-local Z offset in meters.").Value);
            _mountEuler = new Vector3(
                Config.Bind("WristMount", "RotationX", 0f, "Additional panel-local X rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationY", 0f, "Additional panel-local Y rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationZ", 0f, "Additional panel-local Z rotation in degrees.").Value);
            _diagnostics = new LocalDiagnostics(message => Logger.LogInfo(message));
            _settings = new LocalMenuSettings(Config);
            _modules.AddModule(_diagnostics);
            _modules.AddModule(_settings);
            _reportMonitor = new AntiCheatMonitor(message => Logger.LogInfo(message));
            _nameplates = new PlayerNameplates(_reportMonitor);
            _modules.AddModule(_reportMonitor);
            _modules.AddModule(_nameplates);
            CreateMenu();
            Logger.LogInfo("Wrist menu initialized. Click the left thumbstick to toggle.");
        }

        private void LateUpdate()
        {
            _antiCrash?.TickMemoryPressure();
            _modules.Tick(Time.unscaledDeltaTime);
            if (_menu == null || !_menu.IsAlive)
            {
                _menu?.Dispose();
                CreateMenu();
            }

            _menu?.Tick();
        }

        private void CreateMenu()
        {
            _menu = new WristMenu(_modules, _diagnostics, _settings, _mountOffset, _mountEuler, message => Logger.LogInfo(message));
        }

        private void OnDestroy()
        {
            _menu?.Dispose();
            _menu = null;
            _nameplates?.Dispose();
            _reportMonitor?.Dispose();
            _antiCrash?.Dispose();
        }
    }
}
