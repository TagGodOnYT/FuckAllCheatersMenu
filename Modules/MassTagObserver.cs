using System;
using System.Collections.Generic;
using System.Text;

namespace FuckAllCheatersMenu.Modules
{
    public class MassTagObserver : ILocalModule
    {
        public void Register(ModuleManager manager)
        {
            manager.Register("MassTag", new MenuEntry("Mass Tag Observer", () =>
            {
                manager.Status = "Mass Tag Observer is not implemented yet.";
            }, () => false));
        }

        public void Tick(float deltaTime)
        {
            throw new NotImplementedException();
        }
    }
}
