using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    // Local, always-on defense. Nuh-Uh (BreckenG/Nuh-Uh) was consulted for
    // identifying remote deserialization boundaries; these guards are independent.
    internal sealed partial class AntiCrash : IDisposable
    {
        private const string PatchId = "com.nexa.fuckallcheatersmenu.anticrash";
        private static AntiCrash? _instance;
        private readonly Harmony _harmony = new Harmony(PatchId);
        private readonly List<MethodBase> _installed = new();
        private readonly Action<string> _log;
        private long _nextLog;
        private long _nextSafetyForward;
        private int _blocked;
        private readonly bool _quarantineMalformedSignals;
        public Action<string, string?>? OnUnsafeNetworkEvent { get; set; }

        public AntiCrash(Action<string> log, bool quarantineMalformedSignals = true)
        {
            _log = log;
            _quarantineMalformedSignals = quarantineMalformedSignals;
            _instance = this;

            Install("VRRig", "OnSerializeRead");
            Install("VRRigReliableState", "OnSerializeRead");
            Install("RigOwnedTransformView", "OnPhotonSerializeView");
            Install("RigOwnedRigidbodyView", "OnPhotonSerializeView");
            Install("GorillaNetworkTransform", "ReadDataPUN");

            InstallAdditional();
            InstallArcadeSnapshotGuard();
            InstallAudioMemoryGuards();
            _log($"AntiCrash: {_installed.Count} defensive guards installed (always on).");
            if (_installed.Count == 0)
            {
                _log("AntiCrash: no compatible serialization methods were found on this build.");
            }
        }

        private void Install(string typeName, string methodName)
        {
            try
            {
                var type = AccessTools.TypeByName(typeName);
                if (type == null)
                {
                    _log("AntiCrash: unavailable type " + typeName);
                    return;
                }

                MethodInfo? target = null;
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != methodName && !method.Name.EndsWith("." + methodName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    if (method.ReturnType == typeof(void) && parameters.Length == 2 &&
                        parameters[0].ParameterType == typeof(PhotonStream) &&
                        parameters[1].ParameterType == typeof(PhotonMessageInfo))
                    {
                        target = method;
                        break;
                    }
                }

                if (target == null)
                {
                    _log("AntiCrash: incompatible method " + typeName + "." + methodName);
                    return;
                }

                _harmony.Patch(target,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(AntiCrash), nameof(ValidateRemoteState))),
                    finalizer: new HarmonyMethod(AccessTools.Method(typeof(AntiCrash), nameof(RecoverMalformedRead))));
                _installed.Add(target);
            }
            catch (Exception error)
            {
                _log("AntiCrash: could not install " + typeName + "." + methodName + ": " + error.Message);
            }
        }

        private static bool IsRemoteRead(PhotonStream stream, PhotonMessageInfo info)
        {
            return stream != null && stream.IsReading && info.Sender != null && !info.Sender.IsLocal;
        }

        private static bool ValidateRemoteState(PhotonStream __0, PhotonMessageInfo __1, MethodBase __originalMethod)
        {
            if (!IsRemoteRead(__0, __1))
            {
                return true;
            }

            // Inspect without consuming the stream or modifying any network data.
            // Only the specific remote transform/rig readers above are affected.
            object[] values = __0.ToArray();
            if (values == null || values.Length > 4096)
            {
                _instance?.Record(__originalMethod, "missing or oversized state", __1.Sender.UserId);
                return false;
            }

            foreach (object value in values)
            {
                if (InvalidNumber(value))
                {
                    _instance?.Record(__originalMethod, "non-finite state", __1.Sender.UserId);
                    return false;
                }
            }

            return true;
        }

        private static bool InvalidNumber(object value)
        {
            return value switch
            {
                float f => !Finite(f),
                double d => double.IsNaN(d) || double.IsInfinity(d),
                Vector2 v => !Finite(v.x) || !Finite(v.y),
                Vector3 v => !Finite(v.x) || !Finite(v.y) || !Finite(v.z),
                Vector4 v => !Finite(v.x) || !Finite(v.y) || !Finite(v.z) || !Finite(v.w),
                Quaternion q => !Finite(q.x) || !Finite(q.y) || !Finite(q.z) || !Finite(q.w),
                _ => false
            };
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static Exception? RecoverMalformedRead(Exception? __exception, PhotonStream __0,
            PhotonMessageInfo __1, MethodBase __originalMethod)
        {
            if (__exception == null || !IsRemoteRead(__0, __1))
            {
                return __exception;
            }

            // Do not swallow arbitrary game errors, native crashes or local writes.
            if (IsMalformed(__exception))
            {
                _instance?.Record(__originalMethod, __exception.GetType().Name, __1.Sender.UserId);
                return null;
            }

            return __exception;
        }

        private void Record(MethodBase method, string reason, string? senderId = null)
        {
            // Never notify about normal visual effect caps or ordinary voice
            // backpressure. Only recognize actual unsafe network inputs.
            bool networkRejected = reason.Contains("arcade snapshot exceeds") ||
                reason.Contains("oversized state") ||
                reason.Contains("non-finite state") ||
                reason.Contains("invalid remote") ||
                reason.Contains("invalid voice envelope") ||
                reason.Contains("invalid voice frame") ||
                reason.Contains("invalid pooled voice frame") ||
                reason.Contains("invalid voice decode") ||
                reason.Contains("invalid deployment");
            if (networkRejected)
            {
                // SafetyEvidence is only a rate-limited observation log.
                // Never allocate a new observation for every malformed packet
                // during a multi-thousand-event burst.
                long dispatchAt = Stopwatch.GetTimestamp();
                long nextDispatch = Interlocked.Read(ref _nextSafetyForward);
                if (dispatchAt >= nextDispatch &&
                    Interlocked.CompareExchange(ref _nextSafetyForward,
                        dispatchAt + Stopwatch.Frequency / 4, nextDispatch) == nextDispatch)
                {
                    try
                    {
                        OnUnsafeNetworkEvent?.Invoke(reason, senderId);
                    }
                    catch
                    {
                        // Diagnostics can never affect the protected RPC handler.
                    }
                }
            }
            Interlocked.Increment(ref _blocked);
            long now = Stopwatch.GetTimestamp();
            long scheduled = Interlocked.Read(ref _nextLog);
            if (now < scheduled ||
                Interlocked.CompareExchange(ref _nextLog, now + Stopwatch.Frequency * 6, scheduled) != scheduled)
            {
                return;
            }

            int count = Interlocked.Exchange(ref _blocked, 0);
            try
            {
                _log($"AntiCrash: {count} guarded event intervention(s) in the last interval, latest: {method.DeclaringType?.Name}.{method.Name} ({reason}).");
            }
            catch
            {
                // A log failure must not break the guarded code path.
            }
        }

        public void Dispose()
        {
            foreach (var target in _installed)
            {
                _harmony.Unpatch(target, HarmonyPatchType.Prefix, PatchId);
                _harmony.Unpatch(target, HarmonyPatchType.Finalizer, PatchId);
            }

            _installed.Clear();
            lock (_clipLock)
            {
                _voiceClips.Clear();
            }
            if (_instance == this)
            {
                _instance = null;
            }
        }
    }
}
