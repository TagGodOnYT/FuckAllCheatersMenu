using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.InputSystem;
using XRCommonUsages = UnityEngine.XR.CommonUsages;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.InputSystem.Controls;
using XRController = UnityEngine.InputSystem.XR.XRController;
using XRInputDevice = UnityEngine.XR.InputDevice;

namespace FuckAllCheatersMenu
{
    // Read controller-independent menu input without taking over Gorilla Tag's
    // own actions. Supports legacy XR, Input System OpenXR, and desktop fallback.
    internal sealed class MenuOpenInput
    {
        private const float FallbackHoldSeconds = 1.2f;
        private const int MaxNativeProbes = 2;
        private const float NativeProbeCooldownSeconds = 30f;
        private readonly Action<string> _log;
        private readonly Func<bool> _nativeInputEnabled;
        private readonly List<XRInputDevice> _leftDevices = new();
        private bool _wasStickPressed;
        private bool _holdConsumed;
        private bool _newInputUnavailable;
        private bool _logged;
        private bool _controllerLogged;
        private float _holdBegan = -1f;
        private float _nextSteamProbe;
        private int _nativeProbeCount;
        private bool _nativeEnabledBefore;
        private object? _steamClickAction;
        private MethodInfo? _steamClickGetState;
        private object[]? _steamClickArguments;

        internal MenuOpenInput(Action<string> log, Func<bool> nativeInputEnabled)
        {
            _log = log;
            _nativeInputEnabled = nativeInputEnabled;
        }

        internal bool ConsumeToggle()
        {
            bool clicked = false;
            bool comboPressed = false;
            bool legacyPresent = false;

            // Some SteamVR drivers expose multiple devices at the same XR node.
            _leftDevices.Clear();
            InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, _leftDevices);
            InputDevices.GetDevicesWithCharacteristics(
                InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller, _leftDevices);

            foreach (XRInputDevice device in _leftDevices)
            {
                if (!device.isValid)
                {
                    continue;
                }

                legacyPresent = true;
                clicked |= ReadClick(device);
                comboPressed |= ReadGripTrigger(device);
            }

            // Gorilla Tag uses native SteamVR actions for joystick clicks.
            // Steam Link can expose those while neither Unity XR input API
            // reports a left-hand device. Read the game's own action too.
            clicked |= ReadSteamClick();

            bool gamePollerPresent = false;
            try
            {
                ControllerInputPoller? poller = ControllerInputPoller.instance;
                if (poller != null)
                {
                    gamePollerPresent = true;
                    clicked |= poller.leftControllerDevice.TryGetFeatureValue(
                        XRCommonUsages.primary2DAxisClick, out bool polledClick) && polledClick;
                    comboPressed |= poller.leftGrab &&
                        ControllerInputPoller.TriggerFloat(XRNode.LeftHand) > 0.85f;
                }
            }
            catch (Exception)
            {
                // Poller can be unavailable during scene/bootstrap transitions.
            }

            bool inputSystemPresent = false;
            if (!_newInputUnavailable)
            {
                try
                {
                    XRController? left = XRController.leftHand;
                    if (left != null && left.added)
                    {
                        inputSystemPresent = true;
                        clicked |= Pressed(left, "primary2DAxisClick") ||
                            Pressed(left, "thumbstickClicked") ||
                            Pressed(left, "joystickClicked") ||
                            Pressed(left, "touchpadClicked") ||
                            Pressed(left, "trackpadClicked") ||
                            Pressed(left, "menuButton");

                        bool grip = Pressed(left, "gripPressed") ||
                            AxisPressed(left, "grip");
                        bool trigger = Pressed(left, "triggerPressed") ||
                            AxisPressed(left, "trigger");
                        comboPressed |= grip && trigger;
                    }
                }
                catch (Exception error)
                {
                    _newInputUnavailable = true;
                    _log("FACM Input System fallback unavailable: " + error.GetType().Name);
                }
            }

            bool clickEdge = clicked && !_wasStickPressed;
            _wasStickPressed = clicked;

            // Deliberate emergency gesture for controllers without a thumbstick
            // click binding. A long hold avoids accidental menu toggles in play.
            bool holdEdge = false;
            if (!comboPressed)
            {
                _holdBegan = -1f;
                _holdConsumed = false;
            }
            else if (_holdBegan < 0f)
            {
                _holdBegan = Time.unscaledTime;
            }
            else if (!_holdConsumed && Time.unscaledTime - _holdBegan >= FallbackHoldSeconds)
            {
                _holdConsumed = true;
                holdEdge = true;
            }

            bool keyboardEdge = false;
            try
            {
                keyboardEdge = Input.GetKeyDown(KeyCode.F8);
            }
            catch (InvalidOperationException)
            {
                // Old Input Manager disabled. Try Input System keyboard below.
            }

            try
            {
                keyboardEdge |= Keyboard.current != null &&
                    Keyboard.current.f8Key.wasPressedThisFrame;
            }
            catch (Exception)
            {
                // Keep headset controls available even without keyboard input.
            }

            bool controllerPresent = legacyPresent || inputSystemPresent ||
                gamePollerPresent || _steamClickAction != null;
            if (controllerPresent && !_controllerLogged)
            {
                _controllerLogged = true;
                _log("FACM input source ready: legacy XR=" + legacyPresent +
                    ", Input System=" + inputSystemPresent +
                    ", GorillaTag poller=" + gamePollerPresent +
                    ", SteamVR joystick action=" + (_steamClickAction != null));
            }

            // Do not print this before VR initialization. The old 3-second
            // diagnostic produced false negatives on Steam Link startup.
            if (!_logged && Time.unscaledTime > 18f)
            {
                _logged = true;
                _log("FACM menu inputs (late): legacy XR=" + legacyPresent +
                    ", Input System=" + inputSystemPresent +
                    ", GorillaTag poller=" + gamePollerPresent +
                    ", SteamVR joystick action=" + (_steamClickAction != null) +
                    ". Toggle: left stick click, hold left grip+trigger, or F8.");
            }

            return clickEdge || holdEdge || keyboardEdge;
        }

        private bool ReadSteamClick()
        {
            // This is only needed for SteamVR/Steam Link users whose stick
            // click is absent from Unity XR input. Oculus PC never needs it.
            if (!_nativeInputEnabled())
            {
                _nativeEnabledBefore = false;
                return false;
            }

            if (!_nativeEnabledBefore)
            {
                _nativeEnabledBefore = true;
                _nativeProbeCount = 0;
                _nextSteamProbe = Time.unscaledTime;
            }

            if (_steamClickAction == null && _nativeProbeCount < MaxNativeProbes &&
                Time.unscaledTime >= _nextSteamProbe)
            {
                _nativeProbeCount++;
                _nextSteamProbe = Time.unscaledTime + NativeProbeCooldownSeconds;
                try
                {
                    Type? actions = FindSteamType("Valve.VR.SteamVR_Actions", "SteamVR_Actions");
                    Type? source = FindSteamType("Valve.VR.SteamVR_Input_Sources", "SteamVR_Input_Sources");
                    if (actions != null && source != null && source.IsEnum)
                    {
                        const BindingFlags flags = BindingFlags.Public |
                            BindingFlags.NonPublic | BindingFlags.Static;
                        var field = actions.GetField("gorillaTag_LeftJoystickClick", flags);
                        var property = actions.GetProperty("gorillaTag_LeftJoystickClick", flags);
                        object? action = field?.GetValue(null) ?? property?.GetValue(null);
                        if (action != null)
                        {
                            MethodInfo? getState = action.GetType().GetMethod("GetState",
                                BindingFlags.Instance | BindingFlags.Public,
                                null, new[] { source }, null);
                            if (getState != null && getState.ReturnType == typeof(bool))
                            {
                                _steamClickAction = action;
                                _steamClickGetState = getState;
                                _steamClickArguments = new[] { Enum.Parse(source, "LeftHand") };
                                _log("FACM: native SteamVR left joystick click bound.");
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Native actions may not exist until the SteamVR runtime
                    // finishes initializing. Retry without disrupting gameplay.
                }
            }

            if (_steamClickAction == null || _steamClickGetState == null ||
                _steamClickArguments == null)
            {
                return false;
            }

            try
            {
                return _steamClickGetState.Invoke(_steamClickAction, _steamClickArguments)
                    is bool pressed && pressed;
            }
            catch (Exception)
            {
                _steamClickAction = null;
                _steamClickGetState = null;
                _steamClickArguments = null;
                _nativeProbeCount = 0;
                _nextSteamProbe = Time.unscaledTime + NativeProbeCooldownSeconds;
                return false;
            }
        }

        private static Type? FindSteamType(string fullName, string simpleName)
        {
            // Exact-name resolution avoids the Assembly.GetTypes() scans
            // performed by Harmony AccessTools.TypeByName.
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string assemblyName = assembly.GetName().Name ?? string.Empty;
                if (assemblyName != "Assembly-CSharp" &&
                    assemblyName != "SteamVR" &&
                    assemblyName != "SteamVR_Actions")
                {
                    continue;
                }

                try
                {
                    Type? type = assembly.GetType(fullName, false) ??
                        assembly.GetType(simpleName, false);
                    if (type != null)
                    {
                        return type;
                    }
                }
                catch (Exception)
                {
                    // An unresolvable optional SteamVR assembly is fine.
                }
            }

            return null;
        }

        private static bool ReadClick(XRInputDevice device)
        {
            if (device.TryGetFeatureValue(XRCommonUsages.primary2DAxisClick, out bool axis) && axis)
            {
                return true;
            }

            // Vive application/menu button and similar left-hand mappings.
            return device.TryGetFeatureValue(XRCommonUsages.menuButton, out bool menu) && menu;
        }

        private static bool ReadGripTrigger(XRInputDevice device)
        {
            bool grip = (device.TryGetFeatureValue(XRCommonUsages.gripButton, out bool gp) && gp) ||
                (device.TryGetFeatureValue(XRCommonUsages.grip, out float ga) && ga > 0.85f);
            bool trigger = (device.TryGetFeatureValue(XRCommonUsages.triggerButton, out bool tp) && tp) ||
                (device.TryGetFeatureValue(XRCommonUsages.trigger, out float ta) && ta > 0.85f);
            return grip && trigger;
        }

        private static bool Pressed(XRController device, string control)
        {
            ButtonControl? button = device.TryGetChildControl<ButtonControl>(control);
            return button != null && button.isPressed;
        }

        private static bool AxisPressed(XRController device, string control)
        {
            AxisControl? axis = device.TryGetChildControl<AxisControl>(control);
            return axis != null && axis.ReadValue() > 0.85f;
        }
    }
}
