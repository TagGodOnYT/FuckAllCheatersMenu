using BepInEx;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.4.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private WristMenu? _menu;
        private Vector3 _mountOffset;
        private Vector3 _mountEuler;

        private void Awake()
        {
            _mountOffset = new Vector3(
                Config.Bind("WristMount", "OffsetX", 0.095f, "Hand-local X offset in meters.").Value,
                Config.Bind("WristMount", "OffsetY", 0.045f, "Hand-local Y offset in meters.").Value,
                Config.Bind("WristMount", "OffsetZ", -0.065f, "Hand-local Z offset in meters.").Value);
            _mountEuler = new Vector3(
                Config.Bind("WristMount", "RotationX", 0f, "Additional panel-local X rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationY", 0f, "Additional panel-local Y rotation in degrees.").Value,
                Config.Bind("WristMount", "RotationZ", 0f, "Additional panel-local Z rotation in degrees.").Value);
            CreateMenu();
            Logger.LogInfo("Wrist menu initialized. Click the left thumbstick to toggle.");
        }

        private void LateUpdate()
        {
            if (_menu == null || !_menu.IsAlive)
            {
                _menu?.Dispose();
                CreateMenu();
            }

            _menu?.Tick();
        }

        private void CreateMenu()
        {
            _menu = new WristMenu(() => Logger.LogInfo("Wrist menu test button pressed."), _mountOffset, _mountEuler, message => Logger.LogInfo(message));
        }

        private void OnDestroy()
        {
            _menu?.Dispose();
            _menu = null;
        }
    }
}
