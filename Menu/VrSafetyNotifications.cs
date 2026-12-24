using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace FuckAllCheatersMenu
{
    // Headset-friendly world-space UI, anchored to the center-eye camera.
    // This never sends data, changes game state, or adds physics colliders.
    internal sealed class VrSafetyNotifications : IDisposable
    {
        private const int VisibleCards = 3;
        private const float CardLifetime = 6.2f;
        private float _forceShowUntil;
        private int _privacyRevision = -1;
        // Camera-local meters. Keep alerts at a comfortable focal distance,
        // in the center-left reading area instead of the lower-left periphery.
        private static readonly Vector3 HudOffset = new Vector3(-0.25f, 0.015f, 1.20f);
        private const float HudScale = 0.00155f;
        private readonly Queue<Notice> _waiting = new();
        private readonly Card[] _cards = new Card[VisibleCards];
        private GameObject? _root;
        private Transform? _cameraTransform;
        private Canvas? _canvas;
        private Font? _font;
        private Sprite? _capsule;
        private Material? _overlay;

        private readonly struct Notice
        {
            internal readonly string Title;
            internal readonly string Detail;
            internal readonly bool Danger;

            internal Notice(string title, string detail, bool danger)
            {
                Title = title;
                Detail = detail;
                Danger = danger;
            }
        }

        private sealed class Card
        {
            internal readonly RectTransform Rect;
            internal readonly CanvasGroup Group;
            internal readonly Image Accent;
            internal readonly Text Title;
            internal readonly Text Detail;
            internal readonly float Y;
            internal float Age;
            internal bool Active;

            internal Card(RectTransform rect, CanvasGroup group, Image accent,
                Text title, Text detail, float y)
            {
                Rect = rect;
                Group = group;
                Accent = accent;
                Title = title;
                Detail = detail;
                Y = y;
            }

            internal void Begin(string title, string detail, bool danger)
            {
                Title.text = StreamerPrivacy.SafeText(title);
                Detail.text = StreamerPrivacy.SafeText(detail);
                Accent.color = danger ? new Color32(255, 68, 86, 255) :
                    new Color32(116, 202, 247, 255);
                Age = 0f;
                Active = true;
                Group.alpha = 0f;
                Rect.gameObject.SetActive(true);
            }

            internal void Tick(float dt)
            {
                if (!Active)
                {
                    return;
                }

                Age += Mathf.Clamp(dt, 0f, 0.15f);
                float entry = Mathf.Clamp01(Age / 0.36f);
                float smooth = 1f - Mathf.Pow(1f - entry, 3f);
                float fade = Mathf.Clamp01((CardLifetime - Age) / 0.40f);

                Rect.anchoredPosition = new Vector2(85f * (1f - smooth), Y);
                Group.alpha = Mathf.Min(smooth, fade);

                if (Age >= CardLifetime)
                {
                    Active = false;
                    Rect.gameObject.SetActive(false);
                }
            }
        }

        public void Show(string title, string detail, bool danger)
        {
            if (_waiting.Count >= 12)
            {
                return;
            }

            _waiting.Enqueue(new Notice(
                StreamerPrivacy.SafeText(Truncate(title, 46)),
                StreamerPrivacy.SafeText(Truncate(detail, 105)), danger));
        }

        // Report clip completion is an explicit user-requested action.
        // Surface its result even if passive safety-alert notifications
        // have been disabled in the wrist menu.
        internal void ShowCritical(string title, string detail, bool danger)
        {
            _forceShowUntil = Time.unscaledTime + CardLifetime + 0.5f;
            if (_waiting.Count >= 12)
            {
                _waiting.Dequeue();
            }

            Show(title, detail, danger);
        }

        public void Tick(float dt, bool enabled)
        {
            // Scrub notices already displayed before Streamer Mode was toggled.
            if (_privacyRevision != StreamerPrivacy.Revision)
            {
                _privacyRevision = StreamerPrivacy.Revision;
                if (StreamerPrivacy.Enabled)
                {
                    foreach (Card card in _cards)
                    {
                        if (card != null && card.Active)
                        {
                            card.Title.text = StreamerPrivacy.SafeText(card.Title.text);
                            card.Detail.text = StreamerPrivacy.SafeText(card.Detail.text);
                        }
                    }
                }
            }

            if (!enabled && Time.unscaledTime >= _forceShowUntil)
            {
                if (_root != null)
                {
                    _root.SetActive(false);
                }
                _waiting.Clear();
                for (int i = 0; i < _cards.Length; i++)
                {
                    if (_cards[i] != null)
                    {
                        _cards[i].Active = false;
                        _cards[i].Rect.gameObject.SetActive(false);
                    }
                }
                return;
            }

            Camera? camera = Camera.main;
            if (camera == null || !camera.gameObject.activeInHierarchy)
            {
                if (_root != null)
                {
                    _root.SetActive(false);
                }
                return;
            }

            if (_root == null || _cameraTransform != camera.transform)
            {
                Rebuild(camera);
            }

            if (_root == null)
            {
                return;
            }

            _canvas!.worldCamera = camera;
            if (!_root.activeSelf)
            {
                _root.SetActive(true);
            }

            for (int i = 0; i < _cards.Length; i++)
            {
                Card card = _cards[i];
                card.Tick(dt);
                if (!card.Active && _waiting.Count > 0)
                {
                    Notice next = _waiting.Dequeue();
                    card.Begin(next.Title, next.Detail, next.Danger);
                }
            }
        }

        private void Rebuild(Camera camera)
        {
            DisposeVisuals();

            try
            {
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _capsule = MakeCapsule();
                Shader? shader = Shader.Find("GUI/Text Shader");
                _overlay = shader != null && shader.isSupported ?
                    new Material(shader) : new Material(Graphic.defaultGraphicMaterial);
                _overlay.name = "FACM Safety HUD Overlay";
                _overlay.renderQueue = 4999;
                _overlay.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                if (_overlay.HasProperty("_ZTest"))
                {
                    _overlay.SetInt("_ZTest", (int)CompareFunction.Always);
                }

                _root = new GameObject("FACM VR Safety Notifications",
                    typeof(RectTransform), typeof(Canvas));
                _root.SetActive(false);
                _cameraTransform = camera.transform;
                _root.transform.SetParent(_cameraTransform, false);
                _root.transform.localPosition = HudOffset;
                _root.transform.localRotation = Quaternion.identity;
                _root.transform.localScale = Vector3.one * HudScale;
                ((RectTransform)_root.transform).sizeDelta = new Vector2(440f, 320f);

                _canvas = _root.GetComponent<Canvas>();
                _canvas.renderMode = RenderMode.WorldSpace;
                _canvas.overrideSorting = true;
                _canvas.sortingOrder = 32001;
                _canvas.worldCamera = camera;

                for (int i = 0; i < VisibleCards; i++)
                {
                    _cards[i] = CreateCard(i);
                }
            }
            catch (Exception)
            {
                DisposeVisuals();
                // A visual error cannot be allowed to affect VR or network calls.
            }
        }

        private Card CreateCard(int index)
        {
            float y = -85f + index * 100f;
            GameObject obj = new GameObject("FACM Alert " + index,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
            RectTransform rect = (RectTransform)obj.transform;
            SetRect(rect, _root!.transform, new Vector2(0f, y), new Vector2(410f, 87f));

            Image panel = obj.GetComponent<Image>();
            panel.sprite = _capsule;
            panel.color = new Color32(16, 19, 30, 245);
            panel.material = _overlay;
            panel.raycastTarget = false;

            CanvasGroup group = obj.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            group.alpha = 0f;

            Image accent = CreateImage(rect, "Status", new Vector2(-186f, 0f),
                new Vector2(5f, 44f), new Color32(255, 68, 86, 255));
            Text title = CreateText(rect, "Title", new Vector2(9f, 17f),
                new Vector2(350f, 33f), 25, new Color32(250, 249, 255, 255), true);
            Text detail = CreateText(rect, "Description", new Vector2(9f, -18f),
                new Vector2(350f, 38f), 18, new Color32(225, 231, 244, 255), false);
            obj.SetActive(false);
            return new Card(rect, group, accent, title, detail, y);
        }

        private Image CreateImage(Transform parent, string name, Vector2 position,
            Vector2 size, Color color)
        {
            GameObject obj = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            SetRect((RectTransform)obj.transform, parent, position, size);
            Image image = obj.GetComponent<Image>();
            image.color = color;
            image.material = _overlay;
            image.raycastTarget = false;
            return image;
        }

        private Text CreateText(Transform parent, string name, Vector2 position,
            Vector2 size, int fontSize, Color color, bool bold)
        {
            GameObject obj = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            SetRect((RectTransform)obj.transform, parent, position, size);
            Text text = obj.GetComponent<Text>();
            text.font = _font;
            text.fontSize = fontSize;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.alignment = TextAnchor.MiddleLeft;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = fontSize;
            text.color = color;
            text.supportRichText = false;
            text.material = _overlay;
            text.raycastTarget = false;
            return text;
        }

        private static void SetRect(RectTransform rect, Transform parent,
            Vector2 position, Vector2 size)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static Sprite MakeCapsule()
        {
            const int width = 410;
            const int height = 87;
            const float radius = 17f;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "FACM HUD rounded card",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[width * height];
            float dx = width * 0.5f - radius;
            float dy = height * 0.5f - radius;

            for (int y = 0; y < height; y++)
            {
                float py = Mathf.Max(0f, Mathf.Abs(y + 0.5f - height * 0.5f) - dy);
                for (int x = 0; x < width; x++)
                {
                    float px = Mathf.Max(0f, Mathf.Abs(x + 0.5f - width * 0.5f) - dx);
                    float signed = Mathf.Sqrt(px * px + py * py) - radius;
                    byte a = (byte)(255f * Mathf.Clamp01(0.5f - signed));
                    pixels[y * width + x] = new Color32(255, 255, 255, a);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, width, height),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        private static string Truncate(string text, int maxLength)
        {
            return text.Length <= maxLength ? text : text.Substring(0, maxLength - 1) + "…";
        }

        private void DisposeVisuals()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
            }

            if (_capsule != null)
            {
                UnityEngine.Object.Destroy(_capsule.texture);
                UnityEngine.Object.Destroy(_capsule);
                _capsule = null;
            }

            if (_overlay != null)
            {
                UnityEngine.Object.Destroy(_overlay);
                _overlay = null;
            }

            _cameraTransform = null;
            _canvas = null;
        }

        public void Dispose()
        {
            _waiting.Clear();
            DisposeVisuals();
        }
    }
}
