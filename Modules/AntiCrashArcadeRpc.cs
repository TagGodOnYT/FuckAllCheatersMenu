using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Photon.Pun;

namespace FuckAllCheatersMenu
{
    internal sealed partial class AntiCrash
    {
        private FieldInfo? _arcadeRollbackEngine;
        private FieldInfo? _arcadeFrameDuration;
        private FieldInfo? _arcadeAnchorInterval;
        private int _arcadeInspectionWarning;

        private void InstallArcadeSnapshotGuard()
        {
            try
            {
                // Bind only the concrete simulator on the verified game assembly.
                // This is downstream of the RPC's own authority and AC accounting.
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var simulator = typeof(VRRig).Assembly.GetType("PaddleballSimulator", false);
                var target = simulator?.GetMethod("JoinGameInProgress", fields, null,
                    new[] { typeof(double), typeof(int), typeof(object[]) }, null);
                var engine = simulator?.GetField("rollbackEngine", fields);
                var duration = engine?.FieldType.GetField("frameDuration", fields);
                var anchorInterval = engine?.FieldType.GetField("anchorStateFrameInterval", fields);

                if (target == null || target.ReturnType != typeof(void) || target.IsStatic ||
                    engine == null || duration?.FieldType != typeof(float) ||
                    anchorInterval?.FieldType != typeof(int))
                {
                    _log("AntiCrash: arcade snapshot guard unavailable on this game build.");
                    return;
                }

                _arcadeRollbackEngine = engine;
                _arcadeFrameDuration = duration;
                _arcadeAnchorInterval = anchorInterval;

                _harmony.Patch(target, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(AntiCrash), nameof(ValidateArcadeSnapshot))));
                _installed.Add(target);
                _log("AntiCrash: arcade snapshot catch-up guard installed (always on).");
            }
            catch (Exception error)
            {
                _log("AntiCrash: arcade snapshot guard unavailable: " + error.Message);
            }
        }

        private static bool ValidateArcadeSnapshot(object __instance, double __0, int __1,
            MethodBase __originalMethod)
        {
            var guard = _instance;
            if (guard == null || !PhotonNetwork.InRoom)
            {
                return true;
            }

            try
            {
                // Snapshot reception is infrequent. Read the actual local simulator
                // settings rather than assuming a protocol-wide frame rate.
                var engine = guard._arcadeRollbackEngine?.GetValue(__instance);
                if (engine == null)
                {
                    return Reject(__originalMethod, "arcade simulator not ready");
                }

                if (guard._arcadeFrameDuration?.GetValue(engine) is not float duration ||
                    guard._arcadeAnchorInterval?.GetValue(engine) is not int anchorInterval)
                {
                    guard.WarnArcadeInspection();
                    return true;
                }

                // A rejected snapshot never enters the state-mutating catch-up loop.
                // No removal of players, reports, RPC authorization, or game state.
                return ArcadeSnapshotBudget.Allows(PhotonNetwork.Time, __0, __1, duration, anchorInterval) ||
                    Reject(__originalMethod, "arcade snapshot exceeds safe simulation bounds");
            }
            catch (Exception)
            {
                // An incompatible field layout must never break ordinary arcade play.
                guard.WarnArcadeInspection();
                return true;
            }
        }

        private void WarnArcadeInspection()
        {
            if (Interlocked.Exchange(ref _arcadeInspectionWarning, 1) != 0)
            {
                return;
            }

            try
            {
                _log("AntiCrash: arcade snapshot inspection unavailable; passing through to original simulator.");
            }
            catch (Exception)
            {
                // Diagnostics must not interfere with the incoming call.
            }
        }
    }
}
