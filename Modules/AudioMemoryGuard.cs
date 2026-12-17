using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using Photon.Voice;
using Photon.Voice.Unity;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    internal sealed partial class AntiCrash
    {
        private const long MiB = 1024L * 1024;
        private const long MaxVoiceClipBytes = 8 * MiB;
        private const long MaxVoicePoolBytes = 64 * MiB;
        private const int MaxStreams = 32;
        private const int MaxStreamsPerPlayer = 2;
        private const int MaxQueuedFrames = 128;

        private readonly ConditionalWeakTable<VoiceClient, AdmissionBudget> _voiceAdmission = new();
        private readonly List<ClipReservation> _voiceClips = new();
        private readonly TokenBudget _clipStarts = new TokenBudget(24, 8);
        private readonly object _clipLock = new();
        private FieldInfo? _voiceQueueField;
        private FieldInfo? _playDelayField;
        private volatile bool _voiceMemoryPressure;
        private bool _memorySamplingFailed;
        private float _nextMemoryCheck;
        private long _lastPrivateBytes;
        private long _lastMemoryStamp;
        private long _pressureUntil;

        private void InstallAudioMemoryGuards()
        {
            int before = _installed.Count;

            InstallGuard(typeof(VoiceClient), "onVoiceInfo", method =>
            {
                var p = method.GetParameters();
                return method.ReturnType == typeof(void) && p.Length == 5 &&
                    p[1].ParameterType == typeof(int) && p[2].ParameterType == typeof(byte) &&
                    p[4].ParameterType == typeof(VoiceInfo);
            }, nameof(AdmitVoiceStream), null);

            var remoteVoice = typeof(VoiceClient).Assembly.GetType("Photon.Voice.RemoteVoice");
            if (remoteVoice != null)
            {
                _voiceQueueField = AccessTools.Field(remoteVoice, "frameQueue");
                if (_voiceQueueField != null)
                {
                    InstallGuard(remoteVoice, "receiveFrame", method =>
                    {
                        var p = method.GetParameters();
                        return method.ReturnType == typeof(void) && p.Length == 1 &&
                            p[0].ParameterType == typeof(FrameBuffer).MakeByRefType();
                    }, nameof(LimitVoiceQueue), null);
                }
            }

            InstallGuard(typeof(Speaker), "StartPlaying",
                method => method.ReturnType == typeof(bool) && method.GetParameters().Length == 0,
                nameof(ValidateSpeakerStart), nameof(RecoverRejectedPlayback));

            var delayType = typeof(AudioOutDelayControl<float>);
            _playDelayField = AccessTools.Field(delayType, "playDelayConfig");
            InstallGuard(delayType, "Start", IsThreeIntVoiceMethod, nameof(ValidatePlaybackBuffer), null);
            InstallGuard(typeof(UnityAudioOut), "OutCreate", IsThreeIntVoiceMethod,
                nameof(ReserveVoiceClip), nameof(FinishVoiceClip));
            InstallGuard(typeof(UnityAudioOut), "Stop",
                method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0,
                null, nameof(ReleaseVoiceClip));

            _log($"Audio Memory Guard: {_installed.Count - before} guards installed; 8 MiB per clip, 64 MiB total voice buffers.");
        }

        private static bool IsThreeIntVoiceMethod(MethodInfo method)
        {
            var p = method.GetParameters();
            return method.ReturnType == typeof(void) && p.Length == 3 &&
                p[0].ParameterType == typeof(int) && p[1].ParameterType == typeof(int) &&
                p[2].ParameterType == typeof(int);
        }

        private static bool ValidVoiceInfo(VoiceInfo info)
        {
            int rate = info.SamplingRate;
            int duration = info.FrameDurationUs;
            return info.Codec == Codec.AudioOpus &&
                (rate == 8000 || rate == 12000 || rate == 16000 || rate == 24000 || rate == 48000) &&
                (duration == 2500 || duration == 5000 || duration == 10000 ||
                 duration == 20000 || duration == 40000 || duration == 60000) &&
                info.Channels >= 1 && info.Channels <= 2 &&
                info.Bitrate > 0 && info.Bitrate <= 512000;
        }

        private static bool AdmitVoiceStream(VoiceClient __instance, int __1, byte __2, VoiceInfo __4,
            MethodBase __originalMethod)
        {
            var guard = _instance;
            if (guard == null)
            {
                return true;
            }

            if (__1 <= 0 || __2 == 0 || !ValidVoiceInfo(__4) || guard._voiceMemoryPressure)
            {
                return Reject(__originalMethod, "invalid voice metadata or memory pressure");
            }

            var budget = guard._voiceAdmission.GetValue(__instance, _ => new AdmissionBudget());
            lock (budget)
            {
                if (!budget.TryTake(__1))
                {
                    return Reject(__originalMethod, "voice stream creation rate exceeded");
                }

                int total = 0;
                int playerStreams = 0;
                try
                {
                    foreach (var stream in __instance.RemoteVoiceInfos)
                    {
                        if (++total >= MaxStreams)
                        {
                            return Reject(__originalMethod, "voice stream limit");
                        }

                        if (stream.PlayerId == __1)
                        {
                            if (stream.VoiceId == __2 || ++playerStreams >= MaxStreamsPerPlayer)
                            {
                                return Reject(__originalMethod, "duplicate or excessive player streams");
                            }
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    // A concurrent removal can invalidate the enumeration.
                    return Reject(__originalMethod, "voice stream collection changed");
                }
            }

            return true;
        }

        private static bool LimitVoiceQueue(object __instance, ref FrameBuffer __0, MethodBase __originalMethod)
        {
            var guard = _instance;
            if (guard?._voiceQueueField?.GetValue(__instance) is not ICollection queue)
            {
                return true;
            }

            // Verified receiveFrame retains the buffer only AFTER enqueueing.
            // Rejected frames must not be retained or released here.
            int limit = guard._voiceMemoryPressure ? 32 : MaxQueuedFrames;
            if ((__0.Flags & FrameFlags.EndOfStream) != 0)
            {
                limit++;
            }

            lock (queue)
            {
                return queue.Count < limit || Reject(__originalMethod, "voice decode queue full");
            }
        }

        private static bool ValidateSpeakerStart(Speaker __instance, RemoteVoiceLink ___remoteVoiceLink,
            ref bool __result, MethodBase __originalMethod)
        {
            if (___remoteVoiceLink == null || __instance.PlaybackStarted)
            {
                return true;
            }

            VoiceInfo info = ___remoteVoiceLink.Info;
            if (!ValidVoiceInfo(info) || _instance?._voiceMemoryPressure == true ||
                !ValidPlaybackSize(info.SamplingRate, info.Channels, info.FrameDurationSamples,
                    __instance.PlaybackDelayMinSoft, __instance.PlaybackDelayMaxSoft,
                    __instance.PlaybackDelayMaxHard))
            {
                __result = false;
                return Reject(__originalMethod, "unsafe speaker playback allocation");
            }

            return true;
        }

        private static void ValidatePlaybackBuffer(object __instance, int __0, int __1, int __2,
            MethodBase __originalMethod)
        {
            if (_instance?._voiceMemoryPressure == true || !ValidFrameSize(__0, __1, __2))
            {
                AbortVoiceAllocation(__originalMethod, "unsafe PCM frame allocation");
            }

            // The actual implementation calculates delay samples and allocates
            // frame arrays before OutCreate. Check that arithmetic in 64 bits.
            object? config = _instance?._playDelayField?.GetValue(__instance);
            if (config != null && TryReadDelay(config, "Low", out int low) &&
                TryReadDelay(config, "High", out int high) && TryReadDelay(config, "Max", out int max) &&
                !ValidPlaybackSize(__0, __1, __2, low, high, max))
            {
                AbortVoiceAllocation(__originalMethod, "playback buffer exceeds allocation budget");
            }
        }

        private static bool TryReadDelay(object config, string name, out int value)
        {
            object? raw = config.GetType().GetProperty(name)?.GetValue(config);
            value = raw is int number ? number : 0;
            return raw is int;
        }

        private static bool ValidFrameSize(int rate, int channels, int frameSamples)
        {
            return rate >= 8000 && rate <= 48000 && channels >= 1 && channels <= 2 &&
                frameSamples > 0 && frameSamples <= (long)rate * 120 / 1000;
        }

        private static bool ValidPlaybackSize(int rate, int channels, int frameSamples, int low, int high, int max)
        {
            if (!ValidFrameSize(rate, channels, frameSamples) ||
                low < 0 || high < 0 || max < 0 || low > 10000 || high > 10000 || max > 10000)
            {
                return false;
            }

            long lower = (long)low * rate / 1000 + frameSamples;
            long upper = Math.Max((long)high * rate / 1000 + frameSamples, lower + 2L * frameSamples);
            long buffer = 3L * Math.Max((long)max * rate / 1000, upper);
            return buffer > 0 && buffer * channels * sizeof(float) <= MaxVoiceClipBytes;
        }

        private static void ReserveVoiceClip(UnityAudioOut __instance, int __0, int __1, int __2,
            AudioClip ___clip, out ClipReservation? __state, MethodBase __originalMethod)
        {
            __state = null;
            var guard = _instance;
            if (guard == null)
            {
                return;
            }

            long bytes = (long)__2 * __1 * sizeof(float);
            if (__0 < 8000 || __0 > 48000 || __1 < 1 || __1 > 2 || __2 <= 0 ||
                bytes <= 0 || bytes > MaxVoiceClipBytes || guard._voiceMemoryPressure)
            {
                AbortVoiceAllocation(__originalMethod, "voice clip exceeds allocation budget");
            }

            lock (guard._clipLock)
            {
                guard.PruneVoiceClips();

                // OutCreate replaces its stored clip without destroying it.
                // A normal restart goes through Stop first.
                if (___clip != null)
                {
                    AbortVoiceAllocation(__originalMethod, "duplicate voice clip creation");
                }

                long reserved = 0;
                foreach (var entry in guard._voiceClips)
                {
                    if (entry.Pending && entry.Output.TryGetTarget(out var pending) && ReferenceEquals(pending, __instance))
                    {
                        AbortVoiceAllocation(__originalMethod, "voice clip creation already in progress");
                    }

                    reserved += entry.Bytes;
                }

                if (guard._voiceClips.Count >= 64 || reserved + bytes > MaxVoicePoolBytes ||
                    !guard._clipStarts.TryTake(Stopwatch.GetTimestamp()))
                {
                    AbortVoiceAllocation(__originalMethod, "cumulative voice allocation budget");
                }

                __state = new ClipReservation(__instance, bytes);
                guard._voiceClips.Add(__state);
            }
        }

        private static Exception? FinishVoiceClip(Exception? __exception, ClipReservation? __state, AudioClip ___clip)
        {
            var guard = _instance;
            if (guard == null || __state == null)
            {
                return __exception;
            }

            lock (guard._clipLock)
            {
                __state.Pending = false;
                __state.Clip = ___clip;
                if (___clip == null)
                {
                    guard._voiceClips.Remove(__state);
                }
            }

            return __exception;
        }

        private static Exception? ReleaseVoiceClip(Exception? __exception, UnityAudioOut __instance, AudioClip ___clip)
        {
            var guard = _instance;
            if (guard != null && ___clip == null)
            {
                lock (guard._clipLock)
                {
                    // Stop destroys the clip; Unity may defer destruction until the end of frame.
                    // Keep accounting for it until the Unity object actually becomes invalid.
                    guard.PruneVoiceClips();
                }
            }

            return __exception;
        }

        private void PruneVoiceClips()
        {
            for (int i = _voiceClips.Count - 1; i >= 0; i--)
            {
                var entry = _voiceClips[i];
                if (!entry.Pending && entry.Clip == null)
                {
                    _voiceClips.RemoveAt(i);
                }
            }
        }

        private static void AbortVoiceAllocation(MethodBase method, string reason)
        {
            Reject(method, reason);
            throw new VoiceAllocationRejectedException();
        }

        private static Exception? RecoverRejectedPlayback(Exception? __exception, ref bool __result)
        {
            if (__exception is VoiceAllocationRejectedException)
            {
                __result = false;
                return null;
            }

            return __exception;
        }

        public void TickMemoryPressure()
        {
            if (_memorySamplingFailed || Time.unscaledTime < _nextMemoryCheck)
            {
                return;
            }

            _nextMemoryCheck = Time.unscaledTime + 1f;
            try
            {
                using var process = Process.GetCurrentProcess();
                long privateBytes = process.PrivateMemorySize64;
                long now = Stopwatch.GetTimestamp();
                long physicalBytes = (long)SystemInfo.systemMemorySize * MiB;
                long limit = physicalBytes > 0 ? Math.Max(4096 * MiB, physicalBytes * 3 / 4) : 16384 * MiB;
                double elapsed = (now - _lastMemoryStamp) / (double)Stopwatch.Frequency;
                bool rapidGrowth = _lastMemoryStamp != 0 && elapsed > 0.25 &&
                    privateBytes > 4096 * MiB && PhotonNetwork.InRoom &&
                    (privateBytes - _lastPrivateBytes) / elapsed > 768 * MiB;

                if (rapidGrowth)
                {
                    _pressureUntil = now + 5 * Stopwatch.Frequency;
                }

                bool pressure = privateBytes > limit || now < _pressureUntil;
                if (pressure != _voiceMemoryPressure)
                {
                    _voiceMemoryPressure = pressure;
                    _log($"Audio Memory Guard: {(pressure ? "memory pressure, new voice allocations paused" : "memory pressure cleared")} ({privateBytes / MiB} MiB private bytes).");
                }

                _lastPrivateBytes = privateBytes;
                _lastMemoryStamp = now;
            }
            catch (Exception error)
            {
                _memorySamplingFailed = true;
                _voiceMemoryPressure = false;
                _log("Audio Memory Guard: process monitoring unavailable; allocation limits remain active: " + error.Message);
            }
        }

        private sealed class VoiceAllocationRejectedException : Exception
        {
        }

        private sealed class ClipReservation
        {
            public readonly WeakReference<UnityAudioOut> Output;
            public readonly long Bytes;
            public AudioClip? Clip;
            public bool Pending = true;

            public ClipReservation(UnityAudioOut output, long bytes)
            {
                Output = new WeakReference<UnityAudioOut>(output);
                Bytes = bytes;
            }
        }

        private sealed class AdmissionBudget
        {
            private readonly TokenBudget _global = new TokenBudget(24, 8);
            private readonly Dictionary<int, TokenBudget> _players = new();
            private readonly List<int> _expired = new();

            public bool TryTake(int player)
            {
                long now = Stopwatch.GetTimestamp();
                if (!_players.TryGetValue(player, out var budget))
                {
                    if (_players.Count >= 128)
                    {
                        _expired.Clear();
                        foreach (var entry in _players)
                        {
                            if (now - entry.Value.LastUse > 120 * Stopwatch.Frequency)
                            {
                                _expired.Add(entry.Key);
                            }
                        }

                        foreach (int id in _expired)
                        {
                            _players.Remove(id);
                        }

                        if (_players.Count >= 128)
                        {
                            return false;
                        }
                    }

                    budget = new TokenBudget(4, 1);
                    _players.Add(player, budget);
                }

                return budget.TryTake(now) && _global.TryTake(now);
            }
        }

        private sealed class TokenBudget
        {
            private readonly double _capacity;
            private readonly double _perSecond;
            private double _tokens;
            public long LastUse { get; private set; } = Stopwatch.GetTimestamp();

            public TokenBudget(double capacity, double perSecond)
            {
                _capacity = capacity;
                _perSecond = perSecond;
                _tokens = capacity;
            }

            public bool TryTake(long now)
            {
                _tokens = Math.Min(_capacity, _tokens + (now - LastUse) / (double)Stopwatch.Frequency * _perSecond);
                LastUse = now;
                if (_tokens < 1)
                {
                    return false;
                }

                _tokens--;
                return true;
            }
        }
    }
}
