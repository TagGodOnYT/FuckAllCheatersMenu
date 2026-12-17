using System;
using System.Collections.Generic;

namespace FuckAllCheatersMenu
{
    internal sealed class MenuCategory
    {
        private readonly List<MenuEntry> _entries = new List<MenuEntry>();

        public string Name { get; }
        public IReadOnlyList<MenuEntry> Entries => _entries;

        public MenuCategory(string name)
        {
            Name = name;
        }

        public void Add(MenuEntry entry)
        {
            _entries.Add(entry);
        }
    }

    internal interface ILocalModule
    {
        void Register(ModuleManager manager);
        void Tick(float deltaTime);
    }

    internal sealed class ModuleManager
    {
        private readonly List<MenuCategory> _categories = new List<MenuCategory>();
        private readonly List<ILocalModule> _modules = new List<ILocalModule>();

        public IReadOnlyList<MenuCategory> Categories => _categories;
        public string Status { get; set; } = "Ready";

        public void AddModule(ILocalModule module)
        {
            module.Register(this);
            _modules.Add(module);
        }

        public void Register(string category, MenuEntry entry)
        {
            var target = _categories.Find(c => c.Name == category);

            if (target == null)
            {
                target = new MenuCategory(category);
                _categories.Add(target);
            }

            target.Add(entry);
        }

        public void Tick(float deltaTime)
        {
            foreach (var module in _modules)
            {
                module.Tick(deltaTime);
            }
        }
    }
}
