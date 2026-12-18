using System;
using Photon.Pun;
using UnityEngine;
using UnityEngine.XR;

namespace FuckAllCheatersMenu
{
    // Explicit local targeting for profile inspection. This is not a
    // networked gun, RPC, weapon, or automatic reporting feature.
    internal sealed class PlayerTargeting : ILocalModule
    {
        internal sealed class SelectedPlayer
        {
            internal readonly string UserId;
            internal readonly string Name;
            internal readonly string RoomCode;
            internal readonly int ActorNumber;
            internal readonly int PlayerCount;
            internal readonly float DistanceMeters;
            internal readonly int Ping;
            internal readonly int Fps;

            internal SelectedPlayer(string id, string name, string room, int actor,
                int playerCount, float distance, int ping, int fps)
            {
                UserId = id;
                Name = name;
                RoomCode = room;
                ActorNumber = actor;
                PlayerCount = playerCount;
                DistanceMeters = distance;
                Ping = ping;
                Fps = fps;
            }
        }

        private const float MaxAimDistance = 45f;
        private const float AimRadiusAtOneMeter = 0.5f;
        private bool _profileMode;
        private bool _triggerHeld;
        private readonly LocalMenuSettings _settings;
        private ModuleManager? _menu;

        internal Action<SelectedPlayer>? OnProfileSelected;
        internal bool ProfileEnabled => _profileMode;

        internal PlayerTargeting(LocalMenuSettings settings)
        {
            _settings = settings;
        }

        public void Register(ModuleManager manager)
        {
            _menu = manager;
            manager.Register("Player Tools", new MenuEntry("Profile Gun", () =>
            {
                _profileMode = !_profileMode;
                _triggerHeld = true;
                manager.Status = _profileMode ? "Profile Gun: point and press opposite trigger"
                    : "Profile Gun disabled";
            }, () => _profileMode));
        }

        public void Tick(float deltaTime)
        {
            if (!_profileMode || !PhotonNetwork.InRoom)
            {
                _triggerHeld = false;
                return;
            }

            bool triggerDown;
            try
            {
                triggerDown = ControllerInputPoller.TriggerFloat(
                    _settings.RightHandMenu ? XRNode.LeftHand : XRNode.RightHand) > 0.85f;
            }
            catch (Exception)
            {
                return;
            }

            bool newPress = triggerDown && !_triggerHeld;
            _triggerHeld = triggerDown;
            if (!newPress)
            {
                return;
            }

            var tagger = GorillaTagger.Instance;
            Transform? hand = tagger == null ? null :
                (_settings.RightHandMenu ? tagger.leftHandTransform : tagger.rightHandTransform);
            if (hand == null)
            {
                return;
            }

            SelectedPlayer? player = FindAimTarget(hand.position, hand.forward);
            if (player == null)
            {
                _menu!.Status = "Profile Gun: no player under pointer";
                return;
            }

            OnProfileSelected?.Invoke(player);
            _menu!.Status = "Selected " + player.Name + " | " + player.UserId;
        }

        internal static SelectedPlayer? FindAimTarget(Vector3 origin, Vector3 forward)
        {
            if (forward.sqrMagnitude < 0.1f || VRRigCache.Instance == null)
            {
                return null;
            }

            Vector3 dir = forward.normalized;
            float nearest = MaxAimDistance;
            SelectedPlayer? selected = null;

            // Only perform rig scans on an explicit trigger press, not every
            // rendered frame; select the closest plausible head to the ray.
            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container == null || !container.Initialized)
                {
                    continue;
                }

                VRRig rig = container.Rig;
                if (rig == null || rig.isLocal || !rig.gameObject.activeInHierarchy ||
                    rig.headMesh == null || rig.IsPlayerMeshHidden)
                {
                    continue;
                }

                var player = rig.Creator;
                if (player == null || player.IsLocal || string.IsNullOrEmpty(player.UserId))
                {
                    continue;
                }

                Vector3 head = rig.headMesh.transform.position;
                Vector3 delta = head - origin;
                float along = Vector3.Dot(delta, dir);
                if (along < 0.2f || along > nearest || float.IsNaN(along))
                {
                    continue;
                }

                Vector3 nearestOnRay = origin + dir * along;
                float radius = AimRadiusAtOneMeter + along * 0.02f;
                if ((head - nearestOnRay).sqrMagnitude > radius * radius)
                {
                    continue;
                }

                // If static level geometry blocks the view, don't select a
                // player on the other side of a wall.
                if (Physics.Linecast(origin, head, out RaycastHit hit,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                    hit.collider != null &&
                    hit.collider.GetComponentInParent<VRRig>() == null)
                {
                    continue;
                }

                nearest = along;
                selected = new SelectedPlayer(player.UserId,
                    AntiCheatMonitor.Clean(player.SanitizedNickName ?? player.NickName ?? "Player", 32),
                    PhotonNetwork.CurrentRoom?.Name ?? "", player.ActorNumber,
                    PhotonNetwork.CurrentRoom?.PlayerCount ?? 0, along,
                    container.PlayerStats.Ping, container.PlayerStats.FPS);
            }

            return selected;
        }
    }
}
