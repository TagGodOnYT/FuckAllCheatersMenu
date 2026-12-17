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

        private void Awake()
        {
            _menu = new WristMenu(() => Logger.LogInfo("Wrist menu test button pressed."));
            Logger.LogInfo("Wrist menu initialized. Click the left thumbstick to toggle.");
        }

        private void LateUpdate()
        {
            _menu?.Tick();
        }

        private void OnDestroy()
        {
            _menu?.Dispose();
            _menu = null;
        }
    }
}
