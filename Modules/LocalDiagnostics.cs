using System;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    internal sealed class LocalDiagnostics : ILocalModule
    {
        private readonly Action<string> _log;
        private float _smoothedDelta;

        public bool ShowFps { get; private set; }
        public float Fps => _smoothedDelta > 0f ? 1f / _smoothedDelta : 0f;

        public LocalDiagnostics(Action<string> log)
        {
            _log = log;
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Diagnostics", new MenuEntry("Show FPS", () =>
            {
                ShowFps = !ShowFps;
            }, () => ShowFps));
        }

        public void Tick(float deltaTime)
        {
            if (deltaTime > 0f)
            {
                _smoothedDelta = _smoothedDelta > 0f
                    ? Mathf.Lerp(_smoothedDelta, deltaTime, 1f - Mathf.Exp(-8f * deltaTime))
                    : deltaTime;
            }
        }
    }
}
