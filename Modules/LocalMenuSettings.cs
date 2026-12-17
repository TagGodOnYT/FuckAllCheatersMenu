using BepInEx.Configuration;

namespace FuckAllCheatersMenu
{
    internal sealed class LocalMenuSettings : ILocalModule
    {
        private readonly ConfigEntry<bool> _pointer;
        private readonly ConfigEntry<bool> _rightHand;
        private readonly ConfigEntry<bool> _holdSecondary;

        public bool ShowPointer => _pointer.Value;
        public bool RightHandMenu => _rightHand.Value;
        public bool HoldSecondaryToOpen => _holdSecondary.Value;

        public LocalMenuSettings(ConfigFile config)
        {
            _pointer = config.Bind("Menu", "ShowPointer", true, "Show the local index fingertip marker.");
            _rightHand = config.Bind("Menu", "RightHand", false, "Attach the menu to your right hand.");
            _holdSecondary = config.Bind("Menu", "HoldSecondaryToOpen", true,
                "Hold Y (or B for right-hand mode) to show the menu; stick click / F8 still toggle.");
        }

        public void Register(ModuleManager manager)
        {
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
        }

        public void Tick(float deltaTime)
        {
        }
    }
}
