using System;
using System.Collections.Generic;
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
        private readonly Action<string> _log;
        private readonly List<XRInputDevice> _leftDevices = new();
        private bool _wasStickPressed;
        private bool _holdConsumed;
        private bool _newInputUnavailable;
        private bool _logged;
        private float _holdBegan = -1f;

        internal MenuOpenInput(Action<string> log)
        {
            _log = log;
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
                // Some game installations enable only the new Input System.
                // The VR controller paths above remain usable.
            }

            if (!_logged && Time.unscaledTime > 3f)
            {
                _logged = true;
                _log("FACM menu inputs: legacy XR left device=" + legacyPresent +
                    ", Input System left device=" + inputSystemPresent +
                    ". Open with left stick/trackpad click, 1.2s left grip+trigger, or F8.");
            }

            return clickEdge || holdEdge || keyboardEdge;
        }

        private static bool ReadClick(XRInputDevice device)
        {
            if (device.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool axis) && axis)
            {
                return true;
            }

            // Vive application/menu button and similar left-hand mappings.
            return device.TryGetFeatureValue(CommonUsages.menuButton, out bool menu) && menu;
        }

        private static bool ReadGripTrigger(XRInputDevice device)
        {
            bool grip = (device.TryGetFeatureValue(CommonUsages.gripButton, out bool gp) && gp) ||
                (device.TryGetFeatureValue(CommonUsages.grip, out float ga) && ga > 0.85f);
            bool trigger = (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool tp) && tp) ||
                (device.TryGetFeatureValue(CommonUsages.trigger, out float ta) && ta > 0.85f);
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
