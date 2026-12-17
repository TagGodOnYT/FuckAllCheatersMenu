using System;
using UnityEngine;
using UnityEngine.UI;

namespace FuckAllCheatersMenu
{
    internal sealed class PlayerNameplate : IDisposable
    {
        private const float BaseScale = 0.0018f;
        private const float ReferenceDistance = 6f;
        private static readonly Color White = new Color32(248, 240, 242, 255);
        private static readonly Color Muted = new Color32(185, 154, 161, 255);
        private static readonly Color Good = new Color32(151, 224, 185, 255);
        private static readonly Color Warn = new Color32(238, 195, 119, 255);
        private static readonly Color Poor = new Color32(241, 127, 139, 255);

        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Artwork _art;
        private readonly Image _panel;
        private readonly Text _name;
        private readonly GameObject _metrics;
        private readonly Text _fps;
        private readonly Text _target;
        private readonly Text _ping;
        private readonly Text _hz;
        private readonly GameObject _report;
        private readonly Text _reportTitle;
        private readonly Text _reportReason;
        private float _nextStatsUpdate;
        private float _scale = BaseScale;
        private bool _positioned;
        private bool _showStats;
        private bool _showReport;
        private bool _layoutReady;

        public PlayerNameplate(Font font, Artwork art)
        {
            _art = art;
            _root = new GameObject("FACM Player Nameplate", typeof(RectTransform), typeof(Canvas));
            _root.SetActive(false);
            _root.transform.localScale = Vector3.one * BaseScale;
            _canvas = _root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)_root.transform).sizeDelta = new Vector2(360f, 280f);

            _panel = AddImage(_root.transform, "Nameplate", Vector2.zero, new Vector2(340f, 92f), art.Full);
            _name = AddText(_panel.transform, font, "Nickname", 30, Vector2.zero,
                new Vector2(286f, 40f), White, FontStyle.Bold, 16);
            _metrics = new GameObject("Performance", typeof(RectTransform));
            SetRect((RectTransform)_metrics.transform, _panel.transform, Vector2.zero, new Vector2(300f, 46f));
            _fps = AddMetric(font, -108f, "FPS");
            _target = AddMetric(font, -36f, "TARGET");
            _ping = AddMetric(font, 36f, "PING");
            _hz = AddMetric(font, 108f, "HZ");

            _report = AddImage(_root.transform, "Report Tag", new Vector2(0f, 25f),
                new Vector2(320f, 50f), art.Report).gameObject;
            _reportTitle = AddText(_report.transform, font, "Report Status", 14,
                new Vector2(0f, 10f), new Vector2(274f, 19f), new Color32(245, 171, 181, 255), FontStyle.Bold, 11);
            _reportReason = AddText(_report.transform, font, "Reason", 15,
                new Vector2(0f, -9f), new Vector2(274f, 22f), White, FontStyle.Normal, 10);
            _report.SetActive(false);
        }

        private Text AddMetric(Font font, float x, string label)
        {
            AddText(_metrics.transform, font, label, 12, new Vector2(x, -28f),
                new Vector2(70f, 16f), Muted, FontStyle.Bold, 10);
            return AddText(_metrics.transform, font, label + " Value", 20,
                new Vector2(x, -9f), new Vector2(70f, 24f), White, FontStyle.Bold, 12);
        }

        public void Update(Vector3 position, Camera camera, string nickname,
            AntiCheatMonitor.ReportInfo? report, bool refreshReport, bool showStats, PlayerStatsReadonly stats, float deltaTime, float depthRatio)
        {
            _canvas.worldCamera = camera;
            Vector3 forward = position - camera.transform.position;
            float distance = forward.magnitude;
            if (distance < 0.001f)
            {
                forward = camera.transform.forward;
            }

            // Maintain a readable angular size in the distance while keeping nearby plates compact.
            float desiredScale = BaseScale * Mathf.Max(1f, distance / ReferenceDistance);
            _scale = _positioned
                ? Mathf.Lerp(_scale, desiredScale, 1f - Mathf.Exp(-12f * deltaTime))
                : desiredScale;
            _positioned = true;
            // Scale about the camera to preserve the original apparent position and size.
            depthRatio = Mathf.Clamp01(depthRatio);
            Vector3 renderPosition = Vector3.Lerp(camera.transform.position, position, depthRatio);
            _root.transform.localScale = Vector3.one * (_scale * depthRatio);
            _root.transform.SetPositionAndRotation(renderPosition, Quaternion.LookRotation(forward, Vector3.up));

            SetText(_name, nickname);

            bool hasReport = refreshReport ? report != null : _showReport;
            if (!_layoutReady || _showStats != showStats || _showReport != hasReport)
            {
                ApplyLayout(showStats, hasReport);
            }

            if (showStats && (Time.unscaledTime >= _nextStatsUpdate || string.IsNullOrEmpty(_fps.text)))
            {
                _nextStatsUpdate = Time.unscaledTime + 0.25f;
                bool available = stats.FPS > 0 || stats.TargetFPS > 0 || stats.Ping > 0;
                SetMetric(_fps, stats.FPS > 0 ? stats.FPS.ToString() : "—",
                    stats.FPS <= 0 ? Muted : stats.FPS >= 72 ? Good : stats.FPS >= 45 ? Warn : Poor);
                SetMetric(_target, stats.TargetFPS > 0 ? stats.TargetFPS.ToString() : "—", White);
                SetMetric(_ping, available && stats.Ping >= 0 ? stats.Ping + " ms" : "—",
                    !available || stats.Ping < 0 ? Muted : stats.Ping < 90 ? Good : stats.Ping < 160 ? Warn : Poor);
                SetMetric(_hz, "N/A", Muted);
            }

            if (refreshReport && report != null)
            {
                SetText(_reportTitle, "AC REPORT OBSERVED  ×" + report.Count + "  ·  UNVERIFIED");
                SetText(_reportReason, report.LatestReason);
            }

            if (!_root.activeSelf)
            {
                _root.SetActive(true);
            }
        }

        private void ApplyLayout(bool showStats, bool showReport)
        {
            _showStats = showStats;
            _showReport = showReport;
            _layoutReady = true;
            float height = showStats ? 92f : 56f;
            _panel.sprite = showStats ? _art.Full : _art.Compact;
            _panel.rectTransform.sizeDelta = new Vector2(340f, height);
            _panel.rectTransform.anchoredPosition = new Vector2(0f, height * 0.5f + (showReport ? 59f : 0f));
            _name.rectTransform.anchoredPosition = new Vector2(0f, showStats ? 22f : 0f);
            _metrics.SetActive(showStats);
            _report.SetActive(showReport);
            _nextStatsUpdate = 0f;
        }

        private static void SetMetric(Text text, string value, Color color)
        {
            SetText(text, value);
            if (text.color != color)
            {
                text.color = color;
            }
        }

        private static void SetText(Text text, string value)
        {
            if (text.text != value)
            {
                text.text = value;
            }
        }

        private static void SetRect(RectTransform rect, Transform parent, Vector2 center, Vector2 size)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
        }

        private static Image AddImage(Transform parent, string name, Vector2 center, Vector2 size, Sprite sprite)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            SetRect((RectTransform)obj.transform, parent, center, size);
            var image = obj.GetComponent<Image>();
            image.sprite = sprite;
            image.color = Color.white;
            image.raycastTarget = false;
            return image;
        }

        private static Text AddText(Transform parent, Font font, string name, int size, Vector2 center,
            Vector2 dimensions, Color color, FontStyle style, int minimumSize)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            SetRect((RectTransform)obj.transform, parent, center, dimensions);
            var text = obj.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.supportRichText = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = minimumSize;
            text.resizeTextMaxSize = size;
            text.raycastTarget = false;
            return text;
        }

        public void Dispose()
        {
            if (_root != null)
            {
                _root.SetActive(false);
                UnityEngine.Object.Destroy(_root);
            }
        }

        // Shared artwork for every plate; no texture allocation per player or frame.
        internal sealed class Artwork : IDisposable
        {
            public Sprite Full { get; }
            public Sprite Compact { get; }
            public Sprite Report { get; }

            public Artwork()
            {
                Full = CreateCapsule(340, 92, false);
                Compact = CreateCapsule(340, 56, false);
                Report = CreateCapsule(320, 50, true);
            }

            private static Sprite CreateCapsule(int width, int height, bool report)
            {
                const float border = 2.6f;
                const float padding = 1.5f;
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                {
                    name = "FACM Crimson Capsule",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                var pixels = new Color32[width * height];
                float radius = height * 0.5f - padding;
                float segment = width * 0.5f - height * 0.5f;
                Color bottom = report ? new Color32(25, 12, 16, 248) : new Color32(10, 8, 11, 248);
                Color top = report ? new Color32(42, 19, 24, 248) : new Color32(30, 20, 25, 248);
                Color rimBottom = new Color32(78, 15, 26, 255);
                Color rimTop = new Color32(136, 32, 48, 255);

                for (int y = 0; y < height; y++)
                {
                    float t = (y + 0.5f) / height;
                    Color fill = Color.Lerp(bottom, top, t);
                    Color rim = Color.Lerp(rimBottom, rimTop, t);
                    float py = y + 0.5f - height * 0.5f;

                    for (int x = 0; x < width; x++)
                    {
                        float px = Mathf.Max(0f, Mathf.Abs(x + 0.5f - width * 0.5f) - segment);
                        float distance = Mathf.Sqrt(px * px + py * py) - radius;
                        float coverage = Mathf.Clamp01(0.5f - distance);
                        float edge = Mathf.Clamp01(distance + border + 0.5f);
                        Color color = Color.Lerp(fill, rim, edge);
                        color.a *= coverage;
                        pixels[y * width + x] = color;
                    }
                }

                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f),
                    100f, 0, SpriteMeshType.FullRect);
            }

            public void Dispose()
            {
                DestroyArtwork(Full);
                DestroyArtwork(Compact);
                DestroyArtwork(Report);
            }

            private static void DestroyArtwork(Sprite sprite)
            {
                if (sprite != null)
                {
                    UnityEngine.Object.Destroy(sprite.texture);
                    UnityEngine.Object.Destroy(sprite);
                }
            }
        }
    }
}
