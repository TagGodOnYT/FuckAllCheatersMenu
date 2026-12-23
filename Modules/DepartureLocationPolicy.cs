using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace FuckAllCheatersMenu.Modules
{
    // Read-only runtime component discovery: never rely on a fragile scene
    // path to decide whether a departing player was near a computer or exit.
    // Location is context only. A remote exit's cause is not observable here.
    internal sealed class DepartureLocationPolicy
    {
        internal const float ExitAllowanceMeters = 5.5f;
        internal const float ComputerAllowanceMeters = 6.5f;

        private const float RefreshIntervalSeconds = 15f;
        private const float MaximumLocalizedTriggerAxisMeters = 35f;
        private readonly List<Collider> _exitTriggers = new();
        private readonly List<Transform> _computers = new();
        private float _nextScanAt;
        private string _roomCode = "";
        private bool _hasScanned;
        private bool _typesResolved;
        private Type? _terminalType;
        private Type? _joinTriggerType;
        private Type? _leaveTriggerType;
        private Type? _disconnectTriggerType;

        internal int ExitTriggerCount => _exitTriggers.Count;
        internal int ComputerCount => _computers.Count;
        internal bool ComputerComponentAvailable => _terminalType != null;
        internal bool ExitComponentAvailable => _leaveTriggerType != null ||
            _disconnectTriggerType != null || _joinTriggerType != null;

        internal void Reset()
        {
            _exitTriggers.Clear();
            _computers.Clear();
            _roomCode = "";
            _nextScanAt = 0f;
            _hasScanned = false;
        }

        internal void Refresh(string roomCode, float now)
        {
            if (_hasScanned && _roomCode == roomCode && now < _nextScanAt)
            {
                return;
            }

            _roomCode = roomCode;
            _nextScanAt = now + RefreshIntervalSeconds;
            _hasScanned = true;
            _exitTriggers.Clear();
            _computers.Clear();

            ResolveTypes();

            // These are component instances at the real terminal locations,
            // unlike the network/computer manager's potentially distant pivot.
            if (_terminalType != null)
            {
                foreach (UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(_terminalType))
                {
                    if (obj is Component terminal && terminal.gameObject.activeInHierarchy &&
                        !_computers.Contains(terminal.transform))
                    {
                        _computers.Add(terminal.transform);
                    }
                }
            }

            // A room exit may be driven by any of these existing Gorilla Tag
            // network triggers. Never equate an entire scene root with an exit.
            AddTriggerComponents(_leaveTriggerType);
            AddTriggerComponents(_disconnectTriggerType);
            AddTriggerComponents(_joinTriggerType);
        }

        private void ResolveTypes()
        {
            if (_typesResolved)
            {
                return;
            }

            _typesResolved = true;
            Assembly game = typeof(VRRig).Assembly;
            _terminalType = ResolveComponent(game, "GorillaComputerTerminal");
            _joinTriggerType = ResolveComponent(game, "GorillaNetworkJoinTrigger");
            _leaveTriggerType = ResolveComponent(game, "GorillaNetworkLeaveRoomTrigger");
            _disconnectTriggerType = ResolveComponent(game, "GorillaNetworkDisconnectTrigger");
        }

        private static Type? ResolveComponent(Assembly game, string name)
        {
            // The current game assembly uses simple names for these types;
            // tolerate a namespace move without a compile-time type binding.
            Type? type = game.GetType(name, false) ??
                game.GetType("GorillaNetworking." + name, false);
            if (type == null)
            {
                return null;
            }

            return typeof(Component).IsAssignableFrom(type) ? type : null;
        }

        private void AddTriggerComponents(Type? type)
        {
            if (type == null)
            {
                return;
            }

            foreach (UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(type))
            {
                if (obj is not Component trigger || !trigger.gameObject.activeInHierarchy)
                {
                    continue;
                }

                // Search only trigger-owned colliders, not arbitrary map roots.
                foreach (Collider collider in trigger.GetComponentsInChildren<Collider>(true))
                {
                    if (collider == null || !collider.enabled || !collider.isTrigger ||
                        !collider.gameObject.activeInHierarchy ||
                        _exitTriggers.Contains(collider))
                    {
                        continue;
                    }

                    Vector3 size = collider.bounds.size;
                    if (size.x > 0f && size.y > 0f && size.z > 0f &&
                        size.x <= MaximumLocalizedTriggerAxisMeters &&
                        size.y <= MaximumLocalizedTriggerAxisMeters &&
                        size.z <= MaximumLocalizedTriggerAxisMeters)
                    {
                        _exitTriggers.Add(collider);
                    }
                }
            }
        }

        internal LocationCheck Assess(Vector3 lastPosition)
        {
            float nearestExit = float.PositiveInfinity;
            float nearestComputer = float.PositiveInfinity;
            int validExits = 0;
            int validComputers = 0;

            foreach (Collider collider in _exitTriggers)
            {
                if (collider == null || !collider.enabled ||
                    !collider.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 point = collider.ClosestPoint(lastPosition);
                float distance = Vector3.Distance(lastPosition, point);
                if (!float.IsNaN(distance) && !float.IsInfinity(distance))
                {
                    validExits++;
                    nearestExit = Mathf.Min(nearestExit, distance);
                }
            }

            foreach (Transform computer in _computers)
            {
                if (computer == null || !computer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                float distance = Vector3.Distance(lastPosition, computer.position);
                if (!float.IsNaN(distance) && !float.IsInfinity(distance))
                {
                    validComputers++;
                    nearestComputer = Mathf.Min(nearestComputer, distance);
                }
            }

            return new LocationCheck(
                validExits > 0 && validComputers > 0,
                validExits, validComputers,
                nearestExit, nearestComputer,
                nearestExit <= ExitAllowanceMeters,
                nearestComputer <= ComputerAllowanceMeters);
        }
    }

    internal readonly struct LocationCheck
    {
        internal readonly bool HasCoverage;
        internal readonly int ExitTriggerCount;
        internal readonly int ComputerCount;
        internal readonly float DistanceToExitMeters;
        internal readonly float DistanceToComputerMeters;
        internal readonly bool NearExit;
        internal readonly bool NearComputer;

        internal LocationCheck(bool hasCoverage, int exitTriggerCount,
            int computerCount, float distanceToExitMeters,
            float distanceToComputerMeters, bool nearExit, bool nearComputer)
        {
            HasCoverage = hasCoverage;
            ExitTriggerCount = exitTriggerCount;
            ComputerCount = computerCount;
            DistanceToExitMeters = distanceToExitMeters;
            DistanceToComputerMeters = distanceToComputerMeters;
            NearExit = nearExit;
            NearComputer = nearComputer;
        }
    }
}
