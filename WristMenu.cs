using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace FuckAllCheatersMenu
{
    internal sealed class WristMenu : IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Text _status;
        private readonly Text _fpsLabel;
        private readonly MenuButton[] _buttons;
        private bool _open;
        private bool _leftWasPressed;
        private bool _rightWasPressed;
        private bool _showFps;
        private int _previousTouch = -1;
        private float _openedAt;
        private float _smoothedDelta;
        private readonly Color _normal = new Color32(39, 44, 55, 255);
        private readonly Color _highlight = new Color32(53, 111, 143, 255);

        public WristMenu(Action logTest)
        {
            _root = new GameObject("FACM Local Wrist Menu", typeof(RectTransform), typeof(Canvas));
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _canvas = _root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)_root.transform;
            rect.sizeDelta = new Vector2(260f, 280f);
            rect.localScale = Vector3.one * 0.001f;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            AddImage("Background", Vector2.zero, new Vector2(260f, 280f), new Color32(17, 20, 27, 245));
            AddText("Title", "FACM", new Vector2(0f, 112f), new Vector2(240f, 32f), 24, font);
            AddText("Subtitle", "LOCAL WRIST MENU", new Vector2(0f, 86f), new Vector2(240f, 20f), 13, font);
            _buttons = new[]
            {
                AddButton("Test Log", 42f, font, () =>
                {
                    logTest();
                    _status.text = "Test button pressed.";
                }),
                AddButton("Show FPS: OFF", -6f, font, ToggleFps),
                AddButton("Close Menu", -54f, font, () => SetOpen(false))
            };
            _fpsLabel = _buttons[1].Label;
            _status = AddText("Status", "Ready", new Vector2(0f, -94f), new Vector2(240f, 22f), 13, font);
            AddText("Help", "Right hand: touch or trigger", new Vector2(0f, -120f), new Vector2(248f, 20f), 12, font);
            _root.SetActive(false);
        }

        public void Tick()
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            var camera = Camera.main;

            bool leftPressed = left.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool l) && l;
            bool rightPressed = right.TryGetFeatureValue(CommonUsages.triggerButton, out bool r) && r;

            if (leftPressed && !_leftWasPressed)
            {
                SetOpen(!_open);
            }

            bool rightClicked = rightPressed && !_rightWasPressed;
            _leftWasPressed = leftPressed;
            _rightWasPressed = rightPressed;
            _smoothedDelta = _smoothedDelta > 0f
                ? Mathf.Lerp(_smoothedDelta, Time.unscaledDeltaTime, 0.1f)
                : Time.unscaledDeltaTime;

            if (!_open)
            {
                return;
            }

            if (camera == null ||
                !TryPose(left, out Vector3 leftPosition, out Quaternion leftRotation) ||
                !TryHeadPose(head, out Vector3 headPosition, out Quaternion headRotation))
            {
                _root.SetActive(false);
                _previousTouch = -1;
                return;
            }

            // Convert tracking-space controller poses to the current world-space camera rig.
            Quaternion trackingRotation = camera.transform.rotation * Quaternion.Inverse(headRotation);
            Vector3 trackingPosition = camera.transform.position - trackingRotation * headPosition;
            Vector3 handPosition = trackingPosition + trackingRotation * leftPosition;
            Quaternion handRotation = trackingRotation * leftRotation;
            Vector3 menuPosition = handPosition + handRotation * new Vector3(0f, 0f, -0.065f)
                + camera.transform.up * 0.13f;
            Vector3 facing = menuPosition - camera.transform.position;

            if (facing.sqrMagnitude < 0.0001f)
            {
                _root.SetActive(false);
                return;
            }

            _root.transform.SetPositionAndRotation(menuPosition, Quaternion.LookRotation(facing, camera.transform.up));
            _canvas.worldCamera = camera;
            _root.SetActive(true);

            if (_showFps && _smoothedDelta > 0f)
            {
                _status.text = $"FPS: {1f / _smoothedDelta:F0}";
            }

            int touch = -1;
            int aim = -1;

            if (TryPose(right, out Vector3 rightPosition, out Quaternion rightRotation))
            {
                Vector3 origin = trackingPosition + trackingRotation * rightPosition;
                Vector3 forward = trackingRotation * rightRotation * Vector3.forward;
                Vector3 tip = origin + forward * 0.055f;
                Vector3 localTip = _root.transform.InverseTransformPoint(tip);

                if (Mathf.Abs(localTip.z) <= 18f)
                {
                    touch = HitButton(localTip);
                }

                var plane = new Plane(_root.transform.forward, _root.transform.position);
                var ray = new Ray(origin, forward);

                if (plane.Raycast(ray, out float distance) && distance <= 0.8f)
                {
                    aim = HitButton(_root.transform.InverseTransformPoint(ray.GetPoint(distance)));
                }
            }

            for (int i = 0; i < _buttons.Length; i++)
            {
                _buttons[i].Background.color = i == touch || i == aim ? _highlight : _normal;
            }

            if (Time.unscaledTime - _openedAt >= 0.25f)
            {
                int selected = touch >= 0 && touch != _previousTouch
                    ? touch
                    : rightClicked ? aim : -1;

                if (selected >= 0)
                {
                    _buttons[selected].Action();
                }
            }

            _previousTouch = touch;
        }

        private static bool TryPose(InputDevice device, out Vector3 position, out Quaternion rotation)
        {
            bool hasPosition = device.TryGetFeatureValue(CommonUsages.devicePosition, out position);
            bool hasRotation = device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
            return device.isValid && hasPosition && hasRotation;
        }

        private static bool TryHeadPose(InputDevice device, out Vector3 position, out Quaternion rotation)
        {
            if (TryPose(device, out position, out rotation))
            {
                return true;
            }

            bool hasPosition = device.TryGetFeatureValue(CommonUsages.centerEyePosition, out position);
            bool hasRotation = device.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rotation);
            return device.isValid && hasPosition && hasRotation;
        }

        private void SetOpen(bool open)
        {
            _open = open;
            _root.SetActive(false);
            _previousTouch = -1;
            _openedAt = Time.unscaledTime;
        }

        private void ToggleFps()
        {
            _showFps = !_showFps;
            _fpsLabel.text = _showFps ? "Show FPS: ON" : "Show FPS: OFF";
            _status.text = _showFps ? "Measuring FPS..." : "Ready";
        }

        private int HitButton(Vector3 position)
        {
            for (int i = 0; i < _buttons.Length; i++)
            {
                var rect = _buttons[i].Background.rectTransform;

                if (Mathf.Abs(position.x - rect.anchoredPosition.x) <= rect.sizeDelta.x * 0.5f &&
                    Mathf.Abs(position.y - rect.anchoredPosition.y) <= rect.sizeDelta.y * 0.5f)
                {
                    return i;
                }
            }

            return -1;
        }

        private MenuButton AddButton(string label, float y, Font font, Action action)
        {
            Vector2 position = new Vector2(0f, y);
            var background = AddImage(label + " Background", position, new Vector2(226f, 40f), _normal);
            var text = AddText(label + " Label", label, position, new Vector2(220f, 36f), 18, font);
            return new MenuButton(background, text, action);
        }

        private Image AddImage(string name, Vector2 position, Vector2 size, Color color)
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            Place(child, position, size);
            var image = child.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Text AddText(string name, string value, Vector2 position, Vector2 size, int fontSize, Font font)
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            Place(child, position, size);
            var text = child.GetComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        private void Place(GameObject child, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)child.transform;
            rect.SetParent(_root.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(_root);
        }

        private sealed class MenuButton
        {
            public Image Background { get; }
            public Text Label { get; }
            public Action Action { get; }

            public MenuButton(Image background, Text label, Action action)
            {
                Background = background;
                Label = label;
                Action = action;
            }
        }
    }
}
