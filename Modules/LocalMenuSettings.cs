using BepInEx.Configuration;

namespace FuckAllCheatersMenu
{
    internal sealed class LocalMenuSettings : ILocalModule
    {
        private readonly ConfigEntry<bool> _pointer;

        public bool ShowPointer => _pointer.Value;

        public LocalMenuSettings(ConfigFile config)
        {
            _pointer = config.Bind("Menu", "ShowPointer", true, "Show the local index fingertip marker.");
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Settings", new MenuEntry("Show Pointer", () =>
            {
                _pointer.Value = !_pointer.Value;
            }, () => ShowPointer));
            manager.Register("Utility", new MenuEntry("Clear Status", () => manager.Status = "Ready"));
        }

        public void Tick(float deltaTime)
        {
        }
    }
}
