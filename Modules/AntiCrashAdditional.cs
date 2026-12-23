using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    internal sealed partial class AntiCrash
    {
        private int _impactFrame = -1;
        private int _impactCount;

        // GTSignalRelay previously spent CPU throwing thousands of exceptions
        // before the finalizer could recover. Repeated MALFORMED events from
        // the same sender+event code get a short, reversible local quarantine.
        // No in-game reports, sanctions, or network disconnects are triggered.
        private const int SignalFailureThreshold = 8;
        private const int SignalFailureWindowSeconds = 2;
        private const int SignalQuarantineSeconds = 3;
        private readonly object _signalGate = new();
        private readonly Dictionary<long, SignalFailureState> _signalFailureRates = new();
        private object? _signalRoom;
        private long _nextSignalDropLog;
        private int _signalQuarantinedEvents;

        private sealed class SignalFailureState
        {
            internal int Failures;
            internal long WindowStart;
            internal long QuarantineUntil;
        }

        // The uploaded AntiCrash reference files identify additional defensive
        // boundaries. Implementations below are independent, with conservative
        // validation and no room-authority, disconnect, or report overrides.
        private void InstallAdditional()
        {
            InstallGuard("DeployedChild", "Deploy", method =>
            {
                var p = method.GetParameters();
                return method.ReturnType == typeof(void) && p.Length == 5 &&
                    p[1].ParameterType == typeof(Vector3) && p[2].ParameterType == typeof(Quaternion) &&
                    p[3].ParameterType == typeof(Vector3) && p[4].ParameterType == typeof(bool);
            }, nameof(ValidateDeployment));

            InstallGuard("SlingshotProjectile", "SpawnImpactEffect",
                method => method.ReturnType == typeof(void), nameof(LimitImpactEffects));

            InstallGuard("GTSignalRelay", "OnEvent", method =>
            {
                var p = method.GetParameters();
                return method.ReturnType == typeof(void) && p.Length == 1 &&
                    p[0].ParameterType == typeof(EventData);
            }, nameof(BlockRepeatedMalformedSignal), nameof(RecoverSignalRead));

            InstallGuard("Photon.Voice.PhotonTransportProtocol", "onVoiceEvent",
                HasObjectPayload, nameof(ValidateVoiceEnvelope));
            InstallGuard("Photon.Voice.LoadBalancingTransport2", "onVoiceFrameEvent",
                HasObjectPayload, nameof(ValidateVoiceFrame));

            try
            {
                var generic = AccessTools.TypeByName("POpusCodec.OpusDecoder\u00601");
                if (generic == null || !generic.IsGenericTypeDefinition)
                {
                    _log("AntiCrash: Opus decoder unavailable.");
                }
                else
                {
                    InstallGuard(generic.MakeGenericType(typeof(float)), "DecodePacket",
                        method => method.ReturnType == typeof(float[]), null, nameof(RecoverVoiceDecode));
                }
            }
            catch (Exception error)
            {
                _log("AntiCrash: Opus guard unavailable: " + error.Message);
            }
        }

        private static bool HasObjectPayload(MethodInfo method)
        {
            ParameterInfo[] p = method.GetParameters();
            return method.ReturnType == typeof(void) && p.Length > 0 && p[0].ParameterType == typeof(object);
        }

        private void InstallGuard(string typeName, string name, Func<MethodInfo, bool> match,
            string? prefix = null, string? finalizer = null)
        {
            try
            {
                var type = AccessTools.TypeByName(typeName);
                if (type == null)
                {
                    _log("AntiCrash: unavailable type " + typeName);
                    return;
                }

                InstallGuard(type, name, match, prefix, finalizer);
            }
            catch (Exception error)
            {
                _log("AntiCrash: could not install " + typeName + "." + name + ": " + error.Message);
            }
        }

        private void InstallGuard(Type type, string name, Func<MethodInfo, bool> match,
            string? prefix, string? finalizer)
        {
            int count = 0;
            foreach (var target in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if ((target.Name != name && !target.Name.EndsWith("." + name, StringComparison.Ordinal)) ||
                    !match(target) || _installed.Contains(target))
                {
                    continue;
                }

                try
                {
                    _harmony.Patch(target,
                        prefix: prefix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(AntiCrash), prefix)),
                        finalizer: finalizer == null ? null : new HarmonyMethod(AccessTools.Method(typeof(AntiCrash), finalizer)));
                    _installed.Add(target);
                    count++;
                }
                catch (Exception error)
                {
                    _log("AntiCrash: could not patch " + target.Name + ": " + error.Message);
                }
            }

            if (count == 0)
            {
                _log("AntiCrash: incompatible method " + type.Name + "." + name);
            }
        }

        private static bool ValidateDeployment(Vector3 __1, Quaternion __2, Vector3 __3, bool __4,
            MethodBase __originalMethod)
        {
            // Only incoming deployment state; never limit legitimate local movement.
            return !__4 || (!InvalidNumber(__1) && !InvalidNumber(__2) && !InvalidNumber(__3)) ||
                Reject(__originalMethod, "invalid deployment transform");
        }

        private static bool LimitImpactEffects(MethodBase __originalMethod)
        {
            var instance = _instance;
            if (instance == null)
            {
                return true;
            }

            int frame = Time.frameCount;
            if (instance._impactFrame != frame)
            {
                instance._impactFrame = frame;
                instance._impactCount = 0;
            }

            // Limit only visual impact creation, not collision or gameplay callbacks.
            if (instance._impactCount < 12)
            {
                instance._impactCount++;
                return true;
            }

            return Reject(__originalMethod, "effect budget exceeded");
        }

        // Early prefix: once a source/event-code has repeatedly produced a
        // malformed-data exception, skip only this handler for that exact
        // actor+code for three seconds. Other Photon handlers still run.
        private static bool BlockRepeatedMalformedSignal(EventData __0)
        {
            AntiCrash? instance = _instance;
            if (instance == null || !instance._quarantineMalformedSignals ||
                __0 == null || __0.Sender <= 0)
            {
                return true;
            }

            var local = PhotonNetwork.LocalPlayer;
            if (local == null || __0.Sender == local.ActorNumber)
            {
                return true;
            }

            long key = ((long)__0.Sender << 8) | __0.Code;
            long now = Stopwatch.GetTimestamp();
            lock (instance._signalGate)
            {
                if (instance._signalFailureRates.TryGetValue(key,
                    out SignalFailureState? state) &&
                    now < state.QuarantineUntil)
                {
                    Interlocked.Increment(ref instance._signalQuarantinedEvents);
                    return false;
                }
            }

            return true;
        }

        private static Exception? RecoverSignalRead(Exception? __exception,
            EventData __0, MethodBase __originalMethod)
        {
            var local = PhotonNetwork.LocalPlayer;
            if (__exception != null && __0 != null && local != null &&
                __0.Sender > 0 && __0.Sender != local.ActorNumber &&
                IsMalformed(__exception))
            {
                _instance?.RegisterMalformedSignal(__0.Sender, __0.Code);
                Reject(__originalMethod, "invalid remote signal");
                return null;
            }

            return __exception;
        }

        private void RegisterMalformedSignal(int actor, byte code)
        {
            if (!_quarantineMalformedSignals)
            {
                return;
            }

            long now = Stopwatch.GetTimestamp();
            long key = ((long)actor << 8) | code;
            bool quarantineStarted = false;
            lock (_signalGate)
            {
                if (!_signalFailureRates.TryGetValue(key, out SignalFailureState? state))
                {
                    if (_signalFailureRates.Count >= 4096)
                    {
                        // Bounded even when sender IDs/codes churn.
                        _signalFailureRates.Clear();
                    }

                    state = new SignalFailureState { WindowStart = now };
                    _signalFailureRates.Add(key, state);
                }

                if (now - state.WindowStart >
                    Stopwatch.Frequency * SignalFailureWindowSeconds)
                {
                    state.WindowStart = now;
                    state.Failures = 0;
                }

                state.Failures++;
                if (state.Failures >= SignalFailureThreshold)
                {
                    state.Failures = 0;
                    state.WindowStart = now;
                    state.QuarantineUntil = now +
                        Stopwatch.Frequency * SignalQuarantineSeconds;
                    quarantineStarted = true;
                }
            }

            if (quarantineStarted)
            {
                _log("AntiCrash: quarantined malformed signal (actor " + actor +
                    ", event code " + code + ") for " + SignalQuarantineSeconds +
                    "s after repeated exceptions. Sender not yet independently attributed.");
            }
        }

        // Called on the Unity update thread, not inside the Photon event hook.
        // Reset actor-specific states between rooms and rate-limit summary IO.
        internal void TickSignalQuarantine()
        {
            object? room = PhotonNetwork.CurrentRoom;
            if (!ReferenceEquals(_signalRoom, room))
            {
                lock (_signalGate)
                {
                    _signalFailureRates.Clear();
                }

                _signalRoom = room;
            }

            long now = Stopwatch.GetTimestamp();
            if (now < _nextSignalDropLog)
            {
                return;
            }

            _nextSignalDropLog = now + Stopwatch.Frequency * 6;
            int dropped = Interlocked.Exchange(ref _signalQuarantinedEvents, 0);
            if (dropped > 0)
            {
                _log("AntiCrash: skipped " + dropped +
                    " previously identified malformed signal(s) before GTSignalRelay.OnEvent.");
            }
        }

        private static bool ValidateVoiceEnvelope(object __0, MethodBase __originalMethod)
        {
            // Enforce the outer shape and bound payload sizes without consuming the data.
            if (__0 is object[] envelope && envelope.Length >= 3 && envelope.Length <= 4 &&
                envelope[0] is byte && envelope[1] is byte)
            {
                object payload = envelope[2];
                if (payload is byte[] bytes && bytes.Length <= 4096)
                {
                    return true;
                }

                if (payload is object[] entries && entries.Length <= 8)
                {
                    return true;
                }
            }

            return Reject(__originalMethod, "invalid voice envelope");
        }

        private static bool ValidateVoiceFrame(object __0, MethodBase __originalMethod)
        {
            if (__0 is byte[] direct)
            {
                return ValidFrameBounds(direct, 0, direct.Length) ||
                    Reject(__originalMethod, "invalid voice frame");
            }

            if (__0 is ByteArraySlice slice)
            {
                if (ValidFrameBounds(slice.Buffer, slice.Offset, slice.Count))
                {
                    return true;
                }

                // The transport normally releases pooled slices. Release rejected
                // slices here because the original method will not be invoked.
                try
                {
                    slice.Release();
                }
                catch (Exception)
                {
                    // Do not throw from the cleanup path.
                }

                return Reject(__originalMethod, "invalid pooled voice frame");
            }

            return Reject(__originalMethod, "unsupported voice frame buffer");
        }

        private static bool ValidFrameBounds(byte[]? buffer, int offset, int count)
        {
            return buffer != null && offset >= 0 && count >= 4 && count <= 4096 &&
                count <= buffer.Length && offset <= buffer.Length - count;
        }

        private static Exception? RecoverVoiceDecode(Exception? __exception, ref float[] __result,
            MethodBase __originalMethod)
        {
            if (__exception != null && IsMalformed(__exception))
            {
                __result = Array.Empty<float>();
                Reject(__originalMethod, "invalid voice decode");
                return null;
            }

            return __exception;
        }

        private static bool IsMalformed(Exception error)
        {
            return error is InvalidCastException || error is IndexOutOfRangeException ||
                error is ArgumentOutOfRangeException || error is FormatException ||
                error is OverflowException || error is System.IO.EndOfStreamException;
        }

        private static bool Reject(MethodBase method, string reason)
        {
            _instance?.Record(method, reason);
            return false;
        }
    }
}
