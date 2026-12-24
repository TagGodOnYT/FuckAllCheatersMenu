using BepInEx.Configuration;

namespace FuckAllCheatersMenu
{
    internal sealed class LocalMenuSettings : ILocalModule
    {
        private readonly ConfigEntry<bool> _pointer;
        private readonly ConfigEntry<bool> _rightHand;
        private readonly ConfigEntry<bool> _holdSecondary;
        private readonly ConfigEntry<int> _colorTheme;
        private readonly ConfigEntry<bool> _nativeSteamInput;
        private readonly ConfigEntry<bool> _streamerMode;

        public bool ShowPointer => _pointer.Value;
        public bool RightHandMenu => _rightHand.Value;
        public bool HoldSecondaryToOpen => _holdSecondary.Value;
        public int ColorTheme => _colorTheme.Value;
        public bool NativeSteamVRInput => _nativeSteamInput.Value;
        public bool StreamerMode => _streamerMode.Value;

        public LocalMenuSettings(ConfigFile config)
        {
            _pointer = config.Bind("Menu", "ShowPointer", true, "Show the local index fingertip marker.");
            _rightHand = config.Bind("Menu", "RightHand", false, "Attach the menu to your right hand.");
            _holdSecondary = config.Bind("Menu", "HoldSecondaryToOpen", true,
                "Hold Y (or B for right-hand mode) to show the menu; stick click / F8 still toggle.");
            _colorTheme = config.Bind("Menu", "ColorTheme", 0,
                "Menu theme: 0=Crimson, 1=Steel, 2=Violet.");
            _nativeSteamInput = config.Bind("Input", "EnableNativeSteamVRInput", false,
                "Enable optional SteamVR joystick-click input fallback; keep OFF for Oculus PC.");
            _streamerMode = config.Bind("Privacy", "StreamerMode", false,
                "Redact player IDs and room codes from FACM's visible VR UI. " +
                "Original IDs remain in private evidence files for offline review.");
            StreamerPrivacy.Enabled = _streamerMode.Value;
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Settings", new MenuEntry("Streamer Mode", () =>
            {
                _streamerMode.Value = !_streamerMode.Value;
                StreamerPrivacy.Enabled = _streamerMode.Value;
                manager.Status = _streamerMode.Value
                    ? "Streamer Mode ON: player IDs/rooms hidden"
                    : "Streamer Mode OFF: identifiers visible";
            }, () => StreamerMode));
            manager.Register("Settings", new MenuEntry("Show Pointer", () =>
            {
                _pointer.Value = !_pointer.Value;
            }, () => ShowPointer));
            manager.Register("Settings", new MenuEntry("Right Hand Menu", () =>
            {
                _rightHand.Value = !_rightHand.Value;
            }, () => RightHandMenu));
            manager.Register("Settings", new MenuEntry("Hold Y/B to Open", () =>
            {
                _holdSecondary.Value = !_holdSecondary.Value;
            }, () => HoldSecondaryToOpen));
            manager.Register("Settings", new MenuEntry("Native SteamVR Input", () =>
            {
                _nativeSteamInput.Value = !_nativeSteamInput.Value;
                manager.Status = _nativeSteamInput.Value
                    ? "SteamVR native input enabled" : "SteamVR native input disabled";
            }, () => NativeSteamVRInput));

            manager.Register("Settings", new MenuEntry("Cycle Color Theme", () =>
            {
                _colorTheme.Value = (_colorTheme.Value + 1) % 3;
                manager.Status = "Menu theme: " + (_colorTheme.Value switch
                {
                    1 => "Steel",
                    2 => "Violet",
                    _ => "Crimson"
                });
            }));
        }

        public void Tick(float deltaTime)
        {
        }
    }
}
