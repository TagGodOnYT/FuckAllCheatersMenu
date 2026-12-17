using BepInEx;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.2.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private WristMenu? _menu;
        private Vector3 _mountOffset;
        private Vector3 _mountEuler;

        private void Awake()
        {
            _mountOffset = new Vector3(
                Config.Bind("PhysicalMenu", "OffsetX", 0.135f, "Hand-local X offset in meters.").Value,
                Config.Bind("PhysicalMenu", "OffsetY", 0f, "Hand-local Y offset in meters.").Value,
                Config.Bind("PhysicalMenu", "OffsetZ", -0.025f, "Hand-local Z offset in meters.").Value);
            _mountEuler = new Vector3(
                Config.Bind("PhysicalMenu", "RotationX", 0f, "Additional panel-local X rotation in degrees.").Value,
                Config.Bind("PhysicalMenu", "RotationY", 0f, "Additional panel-local Y rotation in degrees.").Value,
                Config.Bind("PhysicalMenu", "RotationZ", 0f, "Additional panel-local Z rotation in degrees.").Value);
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
            _menu = new WristMenu(() => Logger.LogInfo("Wrist menu test button pressed."), _mountOffset, _mountEuler);
        }

        private void OnDestroy()
        {
            _menu?.Dispose();
            _menu = null;
        }
    }
}
