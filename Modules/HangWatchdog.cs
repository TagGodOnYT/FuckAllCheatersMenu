using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using Photon.Voice;
using Photon.Voice.Unity;

namespace FuckAllCheatersMenu
{
    // Diagnostic only: observe execution boundaries without changing game state.
    internal sealed class HangWatchdog : IDisposable
    {
        private const string PatchId = "com.nexa.fuckallcheatersmenu.hangwatchdog";
        private static HangWatchdog? _instance;
        private readonly Harmony _harmony = new Harmony(PatchId);
        private readonly List<MethodBase> _patched = new();
        private readonly object _traceLock = new();
        private readonly TraceEvent[] _mainHistory = new TraceEvent[96];
        private readonly TraceEvent[] _workerHistory = new TraceEvent[48];
        private readonly TraceEvent[] _mainStack = new TraceEvent[32];
        private readonly ManualResetEvent _stop = new(false);
        private readonly Thread _watcher;
        private readonly int _mainThreadId;
        private readonly string _logPath;
        private long _heartbeat;
        private string _phase = "Waiting for first frame";
        private int _mainHistoryIndex;
        private int _mainHistoryCount;
        private int _workerHistoryIndex;
        private int _workerHistoryCount;
        private int _mainDepth;

        public HangWatchdog(string logPath, Action<string> log)
        {
            _logPath = logPath;
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _instance = this;

            // Coarse method boundaries; no payload inspection, IDs or packet contents.
            Watch(typeof(PhotonNetwork).Assembly.GetType("Photon.Pun.PhotonHandler"), "Dispatch", log);
            Watch(typeof(PhotonNetwork), "ExecuteRpc", log);
            Watch(typeof(PhotonNetwork), "OnSerializeRead", log);
            Watch(typeof(LoadBalancingClient), "OnEvent", log);
            Watch(typeof(VRRig), "RemoteRigUpdate", log);
            Watch(typeof(VRRig).Assembly.GetType("RoomSystem"), "OnEvent", log);
            Watch(typeof(VoiceClient), "onVoiceInfo", log);
            Watch(typeof(Speaker), "StartPlaying", log);
            Watch(typeof(AudioOutDelayControl<float>), "Start", log);
            Watch(typeof(UnityAudioOut), "OutCreate", log);
            WatchRpcHandlers(log);

            _watcher = new Thread(WatchLoop)
            {
                Name = "FACM Hang Watchdog",
                IsBackground = true
            };
            _watcher.Start();
            log($"Hang Watchdog: {_patched.Count} diagnostic boundaries installed; output: {_logPath}");
        }

        public void Beat(string phase)
        {
            Volatile.Write(ref _phase, phase);
            Interlocked.Exchange(ref _heartbeat, Stopwatch.GetTimestamp());
        }

        private void Watch(Type? type, string methodName, Action<string> log)
        {
            if (type == null)
            {
                return;
            }

            MethodInfo[] methods;
            try
            {
                methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            }
            catch (Exception error)
            {
                log($"Hang Watchdog: could not enumerate {type.Name}: {error.Message}");
                return;
            }

            foreach (var method in methods)
            {
                if ((method.Name != methodName && !method.Name.EndsWith("." + methodName, StringComparison.Ordinal)) ||
                    method.IsAbstract || method.ContainsGenericParameters || _patched.Contains(method))
                {
                    continue;
                }

                WatchMethod(method, log);
            }
        }

        private void WatchRpcHandlers(Action<string> log)
        {
            int startCount = _patched.Count;
            int inspected = 0;
            int skippedTypes = 0;
            var assemblies = new HashSet<Assembly>
            {
                typeof(VRRig).Assembly,
                typeof(PhotonNetwork).Assembly
            };

            // Include game-specific and Photon game assemblies, not arbitrary runtime,
            // mod, or unrelated XR assemblies. Discover actual attributed handlers.
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name ?? "";
                if (name.StartsWith("Assembly-CSharp", StringComparison.Ordinal) ||
                    name.StartsWith("GorillaTag", StringComparison.Ordinal) ||
                    name.StartsWith("Photon", StringComparison.Ordinal))
                {
                    assemblies.Add(assembly);
                }
            }

            foreach (Assembly assembly in assemblies)
            {
                Type?[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException partial)
                {
                    types = partial.Types;
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (Type? type in types)
                {
                    if (type == null || type.ContainsGenericParameters)
                    {
                        continue;
                    }

                    try
                    {
                        if (!typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(type))
                        {
                            continue;
                        }

                        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                            BindingFlags.Instance | BindingFlags.DeclaredOnly))
                        {
                            // PUN only invokes handlers on components with this attribute.
                            // Inspect the attribute without constructing it or reading arguments.
                            if (method.IsAbstract || method.ContainsGenericParameters ||
                                !method.IsDefined(typeof(PunRPC), false))
                            {
                                continue;
                            }

                            inspected++;
                            WatchMethod(method, log);
                        }
                    }
                    catch (Exception)
                    {
                        skippedTypes++;
                    }
                }
            }

            log($"Hang Watchdog: {_patched.Count - startCount} RPC handler boundaries installed " +
                $"({inspected} attributed methods discovered; {skippedTypes} unavailable types).");
        }

        private void WatchMethod(MethodInfo method, Action<string> log)
        {
            if (_patched.Contains(method))
            {
                return;
            }

            try
            {
                var enter = new HarmonyMethod(AccessTools.Method(typeof(HangWatchdog), nameof(Enter)))
                {
                    priority = Priority.First
                };
                var leave = new HarmonyMethod(AccessTools.Method(typeof(HangWatchdog), nameof(Leave)))
                {
                    priority = Priority.Last
                };

                _harmony.Patch(method, prefix: enter, finalizer: leave);
                _patched.Add(method);
            }
            catch (Exception error)
            {
                log($"Hang Watchdog: could not observe {method.DeclaringType?.Name}.{method.Name}: {error.Message}");
            }
        }

        private static void Enter(MethodBase __originalMethod, out TraceEvent __state)
        {
            __state = default;
            var instance = _instance;
            if (instance == null)
            {
                return;
            }

            var entry = new TraceEvent(__originalMethod, Stopwatch.GetTimestamp(),
                Thread.CurrentThread.ManagedThreadId, true);

            lock (instance._traceLock)
            {
                instance.Append(entry);

                if (entry.ThreadId == instance._mainThreadId)
                {
                    if (instance._mainDepth < instance._mainStack.Length)
                    {
                        instance._mainStack[instance._mainDepth] = entry;
                    }

                    instance._mainDepth++;
                }
            }

            __state = entry;
        }

        private static Exception? Leave(Exception? __exception, TraceEvent __state)
        {
            var instance = _instance;
            if (instance != null && __state.Method != null)
            {
                var entry = new TraceEvent(__state.Method, Stopwatch.GetTimestamp(), __state.ThreadId, false);

                lock (instance._traceLock)
                {
                    instance.Append(entry);
                    if (entry.ThreadId == instance._mainThreadId && instance._mainDepth > 0)
                    {
                        instance._mainDepth--;
                        if (instance._mainDepth < instance._mainStack.Length)
                        {
                            instance._mainStack[instance._mainDepth] = default;
                        }
                    }
                }
            }

            // Preserve the original result and every original exception.
            return __exception;
        }

        private void Append(TraceEvent entry)
        {
            if (entry.ThreadId == _mainThreadId)
            {
                _mainHistory[_mainHistoryIndex] = entry;
                _mainHistoryIndex = (_mainHistoryIndex + 1) % _mainHistory.Length;
                _mainHistoryCount = Math.Min(_mainHistoryCount + 1, _mainHistory.Length);
            }
            else
            {
                _workerHistory[_workerHistoryIndex] = entry;
                _workerHistoryIndex = (_workerHistoryIndex + 1) % _workerHistory.Length;
                _workerHistoryCount = Math.Min(_workerHistoryCount + 1, _workerHistory.Length);
            }
        }

        private void WatchLoop()
        {
            long reportedBeat = 0;
            long lastReport = 0;

            while (!_stop.WaitOne(500))
            {
                long beat = Interlocked.Read(ref _heartbeat);
                long now = Stopwatch.GetTimestamp();

                if (beat == 0 || now - beat < 3 * Stopwatch.Frequency)
                {
                    continue;
                }

                if (reportedBeat == beat && now - lastReport < 10 * Stopwatch.Frequency)
                {
                    continue;
                }

                reportedBeat = beat;
                lastReport = now;

                try
                {
                    WriteReport(now, beat);
                }
                catch (Exception)
                {
                    // Never call Unity, BepInEx logging or network APIs from this worker.
                }
            }
        }

        private void WriteReport(long now, long beat)
        {
            var text = new StringBuilder(8192);
            text.AppendLine();
            text.AppendLine($"=== FACM possible hang {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ===");
            text.AppendLine($"No Unity heartbeat for {(now - beat) / (double)Stopwatch.Frequency:F1}s");
            text.AppendLine($"Last phase: {Volatile.Read(ref _phase)}; main managed thread: {_mainThreadId}");
            text.AppendLine("Open main-thread diagnostic scopes:");

            if (Monitor.TryEnter(_traceLock, 50))
            {
                try
                {
                    int depth = Math.Min(_mainDepth, _mainStack.Length);
                    if (depth == 0)
                    {
                        text.AppendLine("  None (hang may be outside monitored methods).");
                    }

                    for (int i = 0; i < depth; i++)
                    {
                        Format(text, _mainStack[i], now);
                    }

                    text.AppendLine("Recent main-thread boundaries:");
                    AppendHistory(text, _mainHistory, _mainHistoryIndex, _mainHistoryCount, now);
                    text.AppendLine("Recent worker-thread boundaries:");
                    AppendHistory(text, _workerHistory, _workerHistoryIndex, _workerHistoryCount, now);
                }
                finally
                {
                    Monitor.Exit(_traceLock);
                }
            }
            else
            {
                text.AppendLine("  Trace lock busy; snapshot deferred to next report.");
            }

            // Bounded disk usage, including repeated reports during a long freeze.
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 256 * 1024)
            {
                File.WriteAllText(_logPath, text.ToString());
            }
            else
            {
                File.AppendAllText(_logPath, text.ToString());
            }
        }

        private static void AppendHistory(StringBuilder text, TraceEvent[] history, int next, int count, long now)
        {
            int start = (next - count + history.Length) % history.Length;
            for (int i = 0; i < count; i++)
            {
                Format(text, history[(start + i) % history.Length], now);
            }
        }

        private static void Format(StringBuilder text, TraceEvent entry, long now)
        {
            if (entry.Method == null)
            {
                return;
            }

            double secondsAgo = (now - entry.Stamp) / (double)Stopwatch.Frequency;
            text.AppendLine($"  -{secondsAgo:F3}s T{entry.ThreadId} {(entry.Entered ? "ENTER" : "EXIT")} {entry.Method.DeclaringType?.FullName}.{entry.Method.Name}");
        }

        public void Dispose()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            _stop.Set();
            if (_watcher.Join(1000))
            {
                _stop.Dispose();
            }

            foreach (var method in _patched)
            {
                _harmony.Unpatch(method, HarmonyPatchType.Prefix, PatchId);
                _harmony.Unpatch(method, HarmonyPatchType.Finalizer, PatchId);
            }
        }

        private readonly struct TraceEvent
        {
            public readonly MethodBase? Method;
            public readonly long Stamp;
            public readonly int ThreadId;
            public readonly bool Entered;

            public TraceEvent(MethodBase method, long stamp, int threadId, bool entered)
            {
                Method = method;
                Stamp = stamp;
                ThreadId = threadId;
                Entered = entered;
            }
        }
    }
}
