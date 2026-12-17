using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace FuckAllCheatersMenu
{
    internal sealed class WristMenu : IDisposable
    {
        private const float PointerRadius = 0.006f;
        private const float FingertipOffset = 0.012f;
        private readonly GameObject _root;
        private readonly Transform _pointer;
        private readonly Canvas _canvas;
        private readonly Dictionary<Color, Material> _palette = new Dictionary<Color, Material>();
        private readonly Renderer _bodyRenderer;
        private readonly Action<string> _log;
        private Shader? _shader;
        private readonly Vector3 _mountOffset;
        private readonly Quaternion _mountRotation;
        private readonly Text _status;
        private readonly PhysicalButton[] _buttons;
        private bool _open;
        private bool _leftWasPressed;
        private bool _touchReady;
        private bool _showFps;
        private float _openedAt;
        private float _smoothedDelta;

        private static readonly Color BodyColor = Color.black;
        private static readonly Color ButtonColor = Color.white;
        private static readonly Color PressedColor = new Color32(220, 35, 35, 255);
        private static readonly Color ActiveColor = new Color32(25, 200, 65, 255);

        public bool IsAlive => _root != null;

        public WristMenu(Action logTest, Vector3 mountOffset, Vector3 mountEuler, Action<string> log)
        {
            _log = log;
            _mountOffset = mountOffset;
            // The panel face points along the hand's +X axis; its top points along +Z.
            _mountRotation = Quaternion.LookRotation(Vector3.left, Vector3.forward)
                * Quaternion.Euler(mountEuler);

            _root = new GameObject("FACM Physical Menu");
            _root.SetActive(false);

            _bodyRenderer = CreateCube("Body", new Vector3(0f, 0f, 0.007f),
                new Vector3(0.222f, 0.282f, 0.014f)).GetComponent<Renderer>();

            var labelObject = new GameObject("Labels", typeof(RectTransform), typeof(Canvas));
            labelObject.transform.SetParent(_root.transform, false);
            labelObject.transform.localPosition = new Vector3(0f, 0f, -0.031f);
            labelObject.transform.localScale = Vector3.one * 0.001f;
            ((RectTransform)labelObject.transform).sizeDelta = new Vector2(222f, 282f);
            _canvas = labelObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            AddText("FACM", 112f, 22, font);
            AddText("LOCAL MENU", 87f, 12, font);
            _status = AddText("Ready", -102f, 13, font);
            AddText("Touch with right index", -123f, 11, font);

            _buttons = new[]
            {
                CreateButton("Test Log", 42f, font, () =>
                {
                    logTest();
                    _status.text = "Test button pressed";
                }),
                CreateButton("Show FPS: OFF", -5f, font, ToggleFps),
                CreateButton("Close Menu", -52f, font, () => SetOpen(false))
            };

            var pointer = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pointer.name = "Right Index Fingertip Pointer";
            pointer.transform.SetParent(_root.transform, false);
            pointer.transform.localScale = Vector3.one * (PointerRadius * 2f);
            pointer.GetComponent<Collider>().enabled = false;
            _pointer = pointer.transform;
            pointer.SetActive(false);
        }

        public void Tick()
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            bool leftPressed = left.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool l) && l;

            if (leftPressed && !_leftWasPressed)
            {
                SetOpen(!_open);
            }

            _leftWasPressed = leftPressed;
            _smoothedDelta = _smoothedDelta > 0f
                ? Mathf.Lerp(_smoothedDelta, Time.unscaledDeltaTime, 0.1f)
                : Time.unscaledDeltaTime;

            if (!_open)
            {
                return;
            }

            var tagger = GorillaTagger.Instance;

            if (tagger == null || tagger.leftHandTransform == null)
            {
                _root.SetActive(false);
                _touchReady = false;
                return;
            }

            Transform wrist = tagger.leftHandTransform;
            Transform panel = _root.transform;

            if (panel.parent != wrist)
            {
                panel.SetParent(wrist, false);
                panel.localPosition = _mountOffset;
                panel.localRotation = _mountRotation;
                panel.localScale = Vector3.one;
            }

            if (_shader == null)
            {
                InitializeMaterials();
            }

            _canvas.worldCamera = Camera.main;
            _root.SetActive(true);

            if (_showFps && _smoothedDelta > 0f)
            {
                _status.text = $"FPS: {1f / _smoothedDelta:F0}";
            }

            int touch = -1;
            bool hasPointer = TryGetIndexTip(tagger, out Vector3 tip);
            _pointer.gameObject.SetActive(hasPointer);

            if (hasPointer)
            {
                _pointer.position = tip;
                float nearest = float.PositiveInfinity;

                for (int i = 0; i < _buttons.Length; i++)
                {
                    if (_buttons[i].Touches(tip, PointerRadius, out float distance) && distance < nearest)
                    {
                        touch = i;
                        nearest = distance;
                    }
                }
            }

            for (int i = 0; i < _buttons.Length; i++)
            {
                bool touching = i == touch;
                bool toggle = i == 1;
                Color color = touching ? PressedColor
                    : toggle ? (_showFps ? ActiveColor : PressedColor) : ButtonColor;

                _buttons[i].MoveCap(touching);
                Paint(_buttons[i].Renderer, color);
                _buttons[i].Label.color = touching || (toggle && !_showFps)
                    ? Color.white : Color.black;
            }

            if (!hasPointer)
            {
                _touchReady = false;
                return;
            }

            if (touch < 0)
            {
                _touchReady = true;
            }

            if (Time.unscaledTime - _openedAt < 0.25f)
            {
                return;
            }

            int selected = touch >= 0 && _touchReady ? touch : -1;

            if (selected >= 0)
            {
                _touchReady = false;
                if (right.isValid)
                {
                    right.SendHapticImpulse(0, 0.18f, 0.04f);
                }
                _buttons[selected].Action();
            }
        }

        private static bool TryGetIndexTip(GorillaTagger tagger, out Vector3 tip)
        {
            tip = Vector3.zero;
            var rig = tagger.offlineVRRig;

            if (rig == null || rig.rightIndex == null)
            {
                return false;
            }

            Transform distal = rig.rightIndex.fingerBone3;
            Transform middle = rig.rightIndex.fingerBone2;

            if (distal == null || middle == null)
            {
                return false;
            }

            Vector3 direction = distal.position - middle.position;
            tip = distal.position;

            if (direction.sqrMagnitude > 0.000001f)
            {
                tip += direction.normalized * FingertipOffset;
            }

            return true;
        }

        private void SetOpen(bool open)
        {
            _open = open;
            _root.SetActive(false);
            _touchReady = false;
            _openedAt = Time.unscaledTime;
        }

        private void ToggleFps()
        {
            _showFps = !_showFps;
            _buttons[1].Label.text = _showFps ? "Show FPS: ON" : "Show FPS: OFF";
            _status.text = _showFps ? "Measuring FPS..." : "Ready";
        }

        private PhysicalButton CreateButton(string label, float y, Font font, Action action)
        {
            var cap = CreateCube(label + " Button",
                new Vector3(0f, y * 0.001f, -0.014f),
                new Vector3(0.198f, 0.037f, 0.028f));
            var text = AddText(label, y, 17, font);
            text.color = Color.black;
            return new PhysicalButton(cap, text, action);
        }

        private GameObject CreateCube(string name, Vector3 position, Vector3 size)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(_root.transform, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = size;

            // Retain the box as a geometric hit volume, but do not let it
            // collide with locomotion or any other game object.
            cube.GetComponent<BoxCollider>().enabled = false;
            var renderer = cube.GetComponent<Renderer>();
            renderer.enabled = true;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return cube;
        }

        private Text AddText(string value, float y, int fontSize, Font font)
        {
            var child = new GameObject(value + " Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            var rect = (RectTransform)child.transform;
            rect.SetParent(_canvas.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(204f, 32f);
            var text = child.GetComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        private void InitializeMaterials()
        {
            // Select a shader only after the game's scene and renderer are loaded.
            foreach (string name in new[] { "GorillaTag/UberShader", "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit" })
            {
                Shader candidate = Shader.Find(name);

                if (candidate != null && candidate.isSupported)
                {
                    _shader = candidate;
                    break;
                }
            }

            if (_shader == null)
            {
                throw new InvalidOperationException("FACM could not find a supported URP mesh shader.");
            }

            Paint(_bodyRenderer, BodyColor);
            Paint(_pointer.GetComponent<Renderer>(), Color.white);

            for (int i = 0; i < _buttons.Length; i++)
            {
                Paint(_buttons[i].Renderer, i == 1 ? (_showFps ? ActiveColor : PressedColor) : ButtonColor);
            }

            var mesh = _bodyRenderer.GetComponent<MeshFilter>().sharedMesh;
            _log($"FACM mesh shader: {_shader.name}; supported={_shader.isSupported}; body mesh vertices={mesh.vertexCount}; renderer enabled={_bodyRenderer.enabled}; layer={_bodyRenderer.gameObject.layer}");
        }

        private void Paint(Renderer renderer, Color color)
        {
            if (!_palette.TryGetValue(color, out Material material))
            {
                material = new Material(_shader);
                material.name = "FACM Solid " + ColorUtility.ToHtmlStringRGBA(color);

                if (material.HasProperty("_BaseColor"))
                {
                    material.SetColor("_BaseColor", color);
                }

                if (material.HasProperty("_Color"))
                {
                    material.SetColor("_Color", color);
                }

                if (material.HasProperty("_BaseMap"))
                {
                    material.SetTexture("_BaseMap", Texture2D.whiteTexture);
                }

                if (material.HasProperty("_MainTex"))
                {
                    material.SetTexture("_MainTex", Texture2D.whiteTexture);
                }

                // Keep these local menu meshes opaque.
                if (material.HasProperty("_ColorSource"))
                {
                    material.SetFloat("_ColorSource", 0f);
                }

                if (material.HasProperty("_TransparencyMode"))
                {
                    material.SetFloat("_TransparencyMode", 0f);
                }

                _palette.Add(color, material);
            }

            if (renderer.sharedMaterial != material)
            {
                renderer.sharedMaterial = material;
            }
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
            }

            foreach (Material material in _palette.Values)
            {
                UnityEngine.Object.Destroy(material);
            }

            _palette.Clear();
        }

        private sealed class PhysicalButton
        {
            private readonly Transform _cap;
            private readonly BoxCollider _volume;
            private readonly Vector3 _restPosition;

            public Renderer Renderer { get; }
            public Text Label { get; }
            public Action Action { get; }

            public PhysicalButton(GameObject cap, Text label, Action action)
            {
                _cap = cap.transform;
                _volume = cap.GetComponent<BoxCollider>();
                _restPosition = _cap.localPosition;
                Renderer = cap.GetComponent<Renderer>();
                Label = label;
                Action = action;
            }

            public bool Touches(Vector3 worldPoint, float radius, out float distance)
            {
                // Test the actual cube's oriented box against the pointer sphere.
                Vector3 local = _cap.InverseTransformPoint(worldPoint) - _volume.center;
                Vector3 half = _volume.size * 0.5f;
                Vector3 closest = new Vector3(
                    Mathf.Clamp(local.x, -half.x, half.x),
                    Mathf.Clamp(local.y, -half.y, half.y),
                    Mathf.Clamp(local.z, -half.z, half.z));
                Vector3 closestWorld = _cap.TransformPoint(closest + _volume.center);
                distance = (closestWorld - worldPoint).sqrMagnitude;
                return local.z <= 0f && distance <= radius * radius;
            }

            public void MoveCap(bool pressed)
            {
                Vector3 target = _restPosition + (pressed ? Vector3.forward * 0.003f : Vector3.zero);
                _cap.localPosition = Vector3.Lerp(_cap.localPosition, target, 0.35f);
            }
        }
    }
}
