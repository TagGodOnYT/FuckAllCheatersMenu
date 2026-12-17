using BepInEx;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace FuckAllCheatersMenu
{
    [BepInPlugin("com.nexa.fuckallcheatersmenu", "FuckAllCheatersMenu", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private WristMenu? _menu;
        private Vector3 _mountOffset;
        private Vector3 _mountEuler;

        private void Awake()
        {
            _mountOffset = new Vector3(
                Config.Bind("WristMenu", "OffsetX", -0.02f, "Hand-local X offset in meters.").Value,
                Config.Bind("WristMenu", "OffsetY", 0.10f, "Hand-local Y offset in meters.").Value,
                Config.Bind("WristMenu", "OffsetZ", -0.04f, "Hand-local Z offset in meters.").Value);
            _mountEuler = new Vector3(
                Config.Bind("WristMenu", "RotationX", 0f, "Hand-local X rotation in degrees.").Value,
                Config.Bind("WristMenu", "RotationY", 0f, "Hand-local Y rotation in degrees.").Value,
                Config.Bind("WristMenu", "RotationZ", 0f, "Hand-local Z rotation in degrees.").Value);
            CreateMenu();
            Logger.LogInfo("Wrist menu initialized. Click the left thumbstick to toggle.");
        }

        private void LateUpdate()
        {
            if (_menu == null || !_menu.IsAlive)
            {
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
