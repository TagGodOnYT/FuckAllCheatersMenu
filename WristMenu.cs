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
        private const int PageSize = 4;
        private readonly Text _status;
        private readonly Text _pageLabel;
        private readonly PhysicalButton[] _buttons;
        private readonly MenuEntry[] _entries;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private int _page;
        private bool _showPointer = true;
        private int PageCount => Math.Max(1, (_entries.Length + PageSize - 1) / PageSize);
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
            labelObject.transform.localPosition = new Vector3(0f, 0f, -0.0015f);
            labelObject.transform.localScale = Vector3.one * 0.001f;
            ((RectTransform)labelObject.transform).sizeDelta = new Vector2(222f, 282f);
            _canvas = labelObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            AddText("FACM", 116f, 22, font);
            _pageLabel = AddText("Page 1 / 1", 90f, 13, font);
            _status = AddText("Ready", -130f, 11, font);
            _status.rectTransform.sizeDelta = new Vector2(204f, 18f);

            _entries = new[]
            {
                new MenuEntry("Test Log", () =>
                {
                    logTest();
                    _status.text = "Test button pressed";
                }),
                new MenuEntry("Show FPS", ToggleFps, () => _showFps),
                new MenuEntry("Show Pointer", () => _showPointer = !_showPointer, () => _showPointer),
                new MenuEntry("Clear Status", () => _status.text = "Ready"),
                new MenuEntry("Log FPS", () => _log(_smoothedDelta > 0f
                    ? $"Local FPS: {1f / _smoothedDelta:F0}" : "FPS unavailable")),
                new MenuEntry("Close Menu", () => SetOpen(false))
            };

            _buttons = new PhysicalButton[PageSize + 2];

            for (int i = 0; i < PageSize; i++)
            {
                _buttons[i] = CreateButton(0f, 54f - i * 40f, 198f, 32f, font);
            }

            _buttons[PageSize] = CreateButton(-52f, -104f, 94f, 27f, font);
            _buttons[PageSize + 1] = CreateButton(52f, -104f, 94f, 27f, font);
            RefreshPage();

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
            _pointer.gameObject.SetActive(hasPointer && _showPointer);

            if (hasPointer)
            {
                _pointer.position = tip;
                float nearest = float.PositiveInfinity;

                for (int i = 0; i < _buttons.Length; i++)
                {
                    if (_buttons[i].Entry != null && _buttons[i].Touches(tip, PointerRadius, out float distance) && distance < nearest)
                    {
                        touch = i;
                        nearest = distance;
                    }
                }
            }

            for (int i = 0; i < _buttons.Length; i++)
            {
                var button = _buttons[i];
                var entry = button.Entry;

                if (entry == null)
                {
                    continue;
                }

                bool touching = i == touch;
                bool? toggle = entry.IsEnabled?.Invoke();
                Color color = touching ? PressedColor
                    : toggle.HasValue ? (toggle.Value ? ActiveColor : PressedColor) : ButtonColor;

                button.MoveCap(touching);
                Paint(button.Renderer, color);
                button.Label.color = touching || toggle == false ? Color.white : Color.black;
                button.SetLabel(entry.Name + (toggle.HasValue ? (toggle.Value ? ": ON" : ": OFF") : ""));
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
                _buttons[selected].Entry?.Action();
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
            _status.text = _showFps ? "Measuring FPS..." : "Ready";
        }

        private void RefreshPage()
        {
            _pageLabel.text = $"Page {_page + 1} / {PageCount}";

            for (int i = 0; i < PageSize; i++)
            {
                int index = _page * PageSize + i;
                _buttons[i].Bind(index < _entries.Length ? _entries[index] : null);
            }

            _buttons[PageSize].Bind(PageCount > 1 ? new MenuEntry("< Prev", () => ChangePage(-1)) : null);
            _buttons[PageSize + 1].Bind(PageCount > 1 ? new MenuEntry("Next >", () => ChangePage(1)) : null);
        }

        private void ChangePage(int direction)
        {
            _page = (_page + direction + PageCount) % PageCount;
            _touchReady = false;
            _openedAt = Time.unscaledTime;
            RefreshPage();
        }

        private PhysicalButton CreateButton(float x, float y, float width, float height, Font font)
        {
            var cap = CreateCube("Physical Button",
                new Vector3(x * 0.001f, y * 0.001f, -0.010f),
                new Vector3(width * 0.001f, height * 0.001f, 0.020f));
            var text = AddText("", y, width < 100f ? 14 : 17, font);
            text.rectTransform.anchoredPosition = new Vector2(x, y);
            text.rectTransform.sizeDelta = new Vector2(width - 8f, height - 4f);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = text.fontSize;
            text.color = Color.black;
            return new PhysicalButton(cap, text);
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
            // Preserve the primitive's box collider as the local hit volume.
            var mesh = RoundedBox.Create(size, name == "Body" ? 0.005f : 0.0035f);
            cube.GetComponent<MeshFilter>().sharedMesh = mesh;
            _meshes.Add(mesh);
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
                Paint(_buttons[i].Renderer, ButtonColor);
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

            foreach (Mesh mesh in _meshes)
            {
                UnityEngine.Object.Destroy(mesh);
            }

            _meshes.Clear();
        }

        private sealed class MenuEntry
        {
            public string Name { get; }
            public Action Action { get; }
            public Func<bool>? IsEnabled { get; }

            public MenuEntry(string name, Action action, Func<bool>? isEnabled = null)
            {
                Name = name;
                Action = action;
                IsEnabled = isEnabled;
            }
        }

        private sealed class PhysicalButton
        {
            private readonly Transform _cap;
            private readonly BoxCollider _volume;
            private readonly Vector3 _restPosition;

            public Renderer Renderer { get; }
            public Text Label { get; }
            public MenuEntry? Entry { get; private set; }

            public PhysicalButton(GameObject cap, Text label)
            {
                _cap = cap.transform;
                _volume = cap.GetComponent<BoxCollider>();
                _restPosition = _cap.localPosition;
                Renderer = cap.GetComponent<Renderer>();
                Label = label;
                MoveLabel();
            }

            public void Bind(MenuEntry? entry)
            {
                Entry = entry;
                _cap.localPosition = _restPosition;
                MoveLabel();
                _cap.gameObject.SetActive(entry != null);
                Label.gameObject.SetActive(entry != null);
                SetLabel(entry?.Name ?? "");
            }

            public void SetLabel(string value)
            {
                if (Label.text != value)
                {
                    Label.text = value;
                }
            }

            public bool Touches(Vector3 worldPoint, float radius, out float distance)
            {
                // Use the resting hit volume, so the animated cap cannot lose contact
                // and retrigger while a finger is stationary.
                Transform parent = _cap.parent;
                Vector3 local = parent.InverseTransformPoint(worldPoint) - _restPosition;
                Vector3 scale = _cap.localScale;
                local = new Vector3(local.x / scale.x, local.y / scale.y, local.z / scale.z) - _volume.center;
                Vector3 half = _volume.size * 0.5f;
                Vector3 closest = new Vector3(
                    Mathf.Clamp(local.x, -half.x, half.x),
                    Mathf.Clamp(local.y, -half.y, half.y),
                    Mathf.Clamp(local.z, -half.z, half.z));
                Vector3 closestWorld = parent.TransformPoint(_restPosition + Vector3.Scale(closest + _volume.center, scale));
                distance = (closestWorld - worldPoint).sqrMagnitude;
                return local.z <= 0f && distance <= radius * radius;
            }

            public void MoveCap(bool pressed)
            {
                Vector3 target = _restPosition + (pressed ? Vector3.forward * 0.003f : Vector3.zero);
                float alpha = 1f - Mathf.Exp(-24f * Time.unscaledDeltaTime);
                _cap.localPosition = Vector3.Lerp(_cap.localPosition, target, alpha);
                MoveLabel();
            }

            private void MoveLabel()
            {
                var rect = Label.rectTransform;
                Vector3 position = rect.localPosition;
                // Labels sit 1.5 mm in front of their own moving cap.
                position.z = (_cap.localPosition.z - _cap.localScale.z * 0.5f) / 0.001f;
                rect.localPosition = position;
            }
        }

        private static class RoundedBox
        {
            public static Mesh Create(Vector3 size, float radius)
            {
                Vector3 half = size * 0.5f;
                radius = Mathf.Min(radius, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * 0.9f);
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var uv = new List<Vector2>();
                var triangles = new List<int>();

                // Sample all six cube faces, then round their edges in physical units.
                Face(Vector3.right, Vector3.up, Vector3.forward);
                Face(Vector3.left, Vector3.up, Vector3.back);
                Face(Vector3.up, Vector3.forward, Vector3.right);
                Face(Vector3.down, Vector3.forward, Vector3.left);
                Face(Vector3.forward, Vector3.right, Vector3.up);
                Face(Vector3.back, Vector3.left, Vector3.up);

                var mesh = new Mesh { name = "FACM Rounded Primitive" };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                return mesh;

                void Face(Vector3 normal, Vector3 u, Vector3 v)
                {
                    float hn = Extent(normal);
                    float hu = Extent(u);
                    float hv = Extent(v);
                    float[] xs = Samples(hu);
                    float[] ys = Samples(hv);
                    int offset = vertices.Count;
                    Vector3 inner = half - Vector3.one * radius;

                    for (int y = 0; y < ys.Length; y++)
                    {
                        for (int x = 0; x < xs.Length; x++)
                        {
                            Vector3 point = normal * hn + u * xs[x] + v * ys[y];
                            Vector3 center = new Vector3(
                                Mathf.Clamp(point.x, -inner.x, inner.x),
                                Mathf.Clamp(point.y, -inner.y, inner.y),
                                Mathf.Clamp(point.z, -inner.z, inner.z));
                            Vector3 n = (point - center).normalized;
                            Vector3 rounded = center + n * radius;
                            vertices.Add(new Vector3(rounded.x / size.x, rounded.y / size.y, rounded.z / size.z));
                            normals.Add(Vector3.Scale(n, size).normalized);
                            uv.Add(new Vector2((xs[x] / hu + 1f) * 0.5f, (ys[y] / hv + 1f) * 0.5f));
                        }
                    }

                    for (int y = 0; y < ys.Length - 1; y++)
                    {
                        for (int x = 0; x < xs.Length - 1; x++)
                        {
                            int i = offset + y * xs.Length + x;
                            int j = i + xs.Length;
                            triangles.Add(i);
                            triangles.Add(i + 1);
                            triangles.Add(j);
                            triangles.Add(i + 1);
                            triangles.Add(j + 1);
                            triangles.Add(j);
                        }
                    }
                }

                float Extent(Vector3 axis)
                {
                    return Mathf.Abs(axis.x) * half.x + Mathf.Abs(axis.y) * half.y + Mathf.Abs(axis.z) * half.z;
                }

                float[] Samples(float extent)
                {
                    return new[] { -extent, -extent + radius * 0.25f, -extent + radius * 0.5f,
                        -extent + radius * 0.75f, -extent + radius, extent - radius,
                        extent - radius * 0.75f, extent - radius * 0.5f, extent - radius * 0.25f, extent };
                }
            }
        }
    }
}
