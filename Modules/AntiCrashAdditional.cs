using System;
using System.Reflection;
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
            }, finalizer: nameof(RecoverSignalRead));

            InstallGuard("Photon.Voice.PhotonTransportProtocol", "onVoiceEvent",
                HasObjectPayload, nameof(ValidateVoiceEnvelope));
            InstallGuard("Photon.Voice.LoadBalancingTransport2", "onVoiceFrameEvent",
                HasObjectPayload, nameof(ValidateVoiceFrame));
            InstallGuard("Photon.Voice.VoiceClient", "onVoiceInfo", method =>
            {
                if (method.ReturnType != typeof(void))
                {
                    return false;
                }

                foreach (var p in method.GetParameters())
                {
                    if (p.ParameterType.FullName == "Photon.Voice.VoiceInfo")
                    {
                        return true;
                    }
                }

                return false;
            }, nameof(ValidateVoiceInfo));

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

        private static Exception? RecoverSignalRead(Exception? __exception, EventData __0, MethodBase __originalMethod)
        {
            var local = PhotonNetwork.LocalPlayer;
            if (__exception != null && __0 != null && local != null &&
                __0.Sender > 0 && __0.Sender != local.ActorNumber && IsMalformed(__exception))
            {
                Reject(__originalMethod, "invalid remote signal");
                return null;
            }

            return __exception;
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

        private static bool ValidateVoiceInfo(object[] __args, MethodBase __originalMethod)
        {
            // VoiceInfo lives in the voice assembly; isolate optional dependencies.
            // If the runtime layout changes, do not guess or reject legal metadata.
            try
            {
                foreach (object info in __args)
                {
                    if (info == null || info.GetType().FullName != "Photon.Voice.VoiceInfo")
                    {
                        continue;
                    }

                    if (ReadMember(info, "Codec")?.ToString() != "AudioOpus")
                    {
                        return true;
                    }

                    if (ReadMember(info, "SamplingRate") is not int rate ||
                        ReadMember(info, "Channels") is not int channels ||
                        ReadMember(info, "Bitrate") is not int bitrate ||
                        ReadMember(info, "FrameDurationUs") is not int duration)
                    {
                        return true;
                    }

                    bool validRate = rate == 8000 || rate == 12000 || rate == 16000 ||
                        rate == 24000 || rate == 48000;
                    bool validDuration = duration == 2500 || duration == 5000 ||
                        duration == 10000 || duration == 20000 || duration == 40000 || duration == 60000;
                    if (!validRate || !validDuration || channels < 1 || channels > 2 ||
                        bitrate <= 0 || bitrate > 512000)
                    {
                        return Reject(__originalMethod, "unsupported Opus metadata");
                    }
                }
            }
            catch (Exception)
            {
                // Missing/incompatible metadata members are a version mismatch.
            }

            return true;
        }

        private static object? ReadMember(object instance, string name)
        {
            Type type = instance.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            PropertyInfo? property = type.GetProperty(name, flags);
            if (property != null)
            {
                return property.GetValue(instance);
            }

            return type.GetField(name, flags)?.GetValue(instance);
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
