using System;

namespace FuckAllCheatersMenu
{
    internal sealed class MenuEntry
    {
        public string Name { get; }
        public Action Action { get; }
        public Func<bool>? IsEnabled { get; }

        public MenuEntry(string name, Action action, Func<bool>? isEnabled = null)
        {
            Name = name;
            Action = action;
            IsEnabled = isEnabled;
        }
    }
}
