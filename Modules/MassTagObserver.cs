using System;
using System.Collections.Generic;
using UnityEngine;
using GorillaGameModes;
using Photon.Pun;

namespace FuckAllCheatersMenu.Modules
{
    internal sealed class MassTagObserver : ILocalModule
    {
        private readonly HashSet<string> _previousInfected = new();
        private float _nextSampleTime;
        private bool _hasBaseline;

        private object? _lastRoom;
        private GorillaTagManager? _lastTagManager;


        public void Tick(float deltaTime)
        {
            object? currentRoom = PhotonNetwork.CurrentRoom;

            GorillaTagManager? tagManager =
                GorillaGameManager.instance as GorillaTagManager;

            if (!ReferenceEquals(currentRoom, _lastRoom) ||
                !ReferenceEquals(tagManager, _lastTagManager))
            {
                _previousInfected.Clear();
                _hasBaseline = false;

                _lastRoom = currentRoom;
                _lastTagManager = tagManager;
            }

            if (currentRoom == null ||
                tagManager == null ||
                tagManager.isCurrentlyTag)
            {
                _previousInfected.Clear();
                _hasBaseline = false;
                return;
            }

            if (Time.unscaledTime < _nextSampleTime)
            {
                return;
            }

            _nextSampleTime = Time.unscaledTime + 0.1f;

            HashSet<string> currentInfected = new();

            foreach (NetPlayer player in tagManager.currentInfected)
            {
                if (player == null || string.IsNullOrEmpty(player.UserId))
                {
                    continue;
                }

                currentInfected.Add(player.UserId);
            }

            if (!_hasBaseline)
            {
                _previousInfected.UnionWith(currentInfected);
                _hasBaseline = true;
                return;
            }

            HashSet<string> newlyInfected = new(currentInfected);

            newlyInfected.ExceptWith(_previousInfected);

            foreach (string userId in newlyInfected)
            {
                Debug.Log($"$[FACM] Newly Infected Player: {userId}");
            }

            _previousInfected.Clear();
            _previousInfected.UnionWith(currentInfected);
        }


        public void Register(ModuleManager manager)
        {
            
        }
    }
}
