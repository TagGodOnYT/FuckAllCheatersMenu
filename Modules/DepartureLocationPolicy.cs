using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuckAllCheatersMenu.Modules
{
    // Read-only scene probes. These known paths are not guaranteed to cover
    // every legal exit in every Gorilla Tag map or future build.
    internal sealed class DepartureLocationPolicy
    {
        internal const float ExitAllowanceMeters = 4.5f;
        internal const float ComputerAllowanceMeters = 5.5f;

        private const float RefreshIntervalSeconds = 15f;
        private readonly List<Collider> _exitTriggers = new();
        private readonly List<Transform> _computers = new();
        private float _nextScanAt;
        private string _roomCode = "";
        private bool _hasScanned;
        internal int ExitTriggerCount => _exitTriggers.Count;
        internal int ComputerCount => _computers.Count;

        private static readonly string[] ExitRoots =
        {
            "Environment Objects/TriggerZones_Prefab/JoinRoomTriggers_Prefab",
            "Environment Objects/TriggerZones_Prefab/ZoneTransitions_Prefab",
            "Environment Objects/05Maze_PersistentObjects/GhostReactorElevatorManager"
        };

        private static readonly string[] ComputerRoots =
        {
            "UI/-- PhysicalComputer UI --",
            "goodigloo/PhysicalComputer (2)",
            "skyjungle/UI/-- Clouds PhysicalComputer UI --",
            "BasementComputer/PhysicalComputer (2)",
            "beach/BeachComputer/PhysicalComputer (2)"
        };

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

            foreach (string path in ExitRoots)
            {
                GameObject root = GameObject.Find(path);
                if (root == null)
                {
                    continue;
                }

                bool dedicatedRoot = path.EndsWith("JoinRoomTriggers_Prefab",
                    StringComparison.Ordinal) ||
                    path.EndsWith("ZoneTransitions_Prefab", StringComparison.Ordinal);
                foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
                {
                    if (collider != null && collider.isTrigger &&
                        (dedicatedRoot ||
                         collider.name.IndexOf("JoinRoom", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         collider.name.IndexOf("Transition", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         collider.name.IndexOf("SetZone", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        // Some parent trigger volumes cover entire map areas.
                        // Only use localized, bounded colliders near exits.
                        Vector3 size = collider.bounds.size;
                        if (size.x <= 35f && size.y <= 35f && size.z <= 35f)
                        {
                            _exitTriggers.Add(collider);
                        }
                    }
                }
            }

            foreach (string path in ComputerRoots)
            {
                GameObject root = GameObject.Find(path);
                if (root != null && root.activeInHierarchy)
                {
                    _computers.Add(root.transform);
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

                // ClosestPoint gives distance to the actual trigger volume,
                // not a potentially distant hierarchy pivot.
                float distance = Vector3.Distance(
                    lastPosition, collider.ClosestPoint(lastPosition));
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
