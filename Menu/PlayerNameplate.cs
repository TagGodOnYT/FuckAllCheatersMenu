using System;
using UnityEngine;
using UnityEngine.UI;

namespace FuckAllCheatersMenu
{
    internal sealed class PlayerNameplate : IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Text _name;
        private readonly Text _tag;
        private readonly Text _stats;
        private readonly GameObject _statsBackground;
        private float _nextStatsUpdate;
        private readonly GameObject _tagBackground;

        public PlayerNameplate(Font font)
        {
            _root = new GameObject("FACM Local Player Nameplate", typeof(RectTransform), typeof(Canvas));
            _root.SetActive(false);
            _root.transform.localScale = Vector3.one * 0.001f;
            _canvas = _root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)_root.transform).sizeDelta = new Vector2(310f, 126f);

            var header = AddImage(_root.transform, "Name Background", new Vector2(0f, 41f),
                new Vector2(300f, 40f), new Color32(19, 25, 39, 235));
            AddImage(header.transform, "Accent", new Vector2(-146f, 0f),
                new Vector2(5f, 40f), new Color32(78, 188, 240, 255));
            _name = AddText(header.transform, font, 22, new Vector2(284f, 36f), Color.white);

            _statsBackground = AddImage(_root.transform, "Stats Background", new Vector2(0f, 5f),
                new Vector2(300f, 30f), new Color32(27, 36, 49, 235));
            _stats = AddText(_statsBackground.transform, font, 14, new Vector2(288f, 28f),
                new Color32(183, 222, 242, 255));

            _tagBackground = AddImage(_root.transform, "Report Background", new Vector2(0f, -32f),
                new Vector2(300f, 42f), new Color32(87, 55, 14, 240));
            _tag = AddText(_tagBackground.transform, font, 15, new Vector2(284f, 40f),
                new Color32(255, 219, 145, 255));
            _tagBackground.SetActive(false);
        }

        public void Update(Vector3 position, Camera camera, string nickname, AntiCheatMonitor.ReportInfo? report, bool showStats, PlayerStatsReadonly stats)
        {
            _canvas.worldCamera = camera;
            Vector3 forward = position - camera.transform.position;

            if (forward.sqrMagnitude < 0.000001f)
            {
                forward = camera.transform.forward;
            }

            _root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Vector3.up));

            if (_name.text != nickname)
            {
                _name.text = nickname;
            }

            _statsBackground.SetActive(showStats);
            if (showStats && (Time.unscaledTime >= _nextStatsUpdate || string.IsNullOrEmpty(_stats.text)))
            {
                _nextStatsUpdate = Time.unscaledTime + 0.25f;
                bool available = stats.FPS > 0 || stats.TargetFPS > 0 || stats.Ping > 0;
                string fps = stats.FPS > 0 ? stats.FPS.ToString() : "N/A";
                string target = stats.TargetFPS > 0 ? stats.TargetFPS.ToString() : "N/A";
                string ping = available && stats.Ping >= 0 ? $"{stats.Ping} ms" : "N/A";
                string value = $"FPS {fps}  |  Ping {ping}\nTarget FPS {target}  |  Hz N/A";
                if (_stats.text != value)
                {
                    _stats.text = value;
                }
            }

            _tagBackground.SetActive(report != null);
            _tagBackground.GetComponent<RectTransform>().anchoredPosition =
                new Vector2(0f, showStats ? -32f : -3f);

            if (report != null)
            {
                string tag = $"AC report attempt ×{report.Count}\n{report.LatestReason}";

                if (_tag.text != tag)
                {
                    _tag.text = tag;
                }
            }

            _root.SetActive(true);
        }

        public void Hide()
        {
            _root.SetActive(false);
        }

        private static GameObject AddImage(Transform parent, string name, Vector2 center, Vector2 size, Color color)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
            var image = obj.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return obj;
        }

        private static Text AddText(Transform parent, Font font, int size, Vector2 dimensions, Color color)
        {
            var obj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = dimensions;
            var text = obj.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.supportRichText = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = size;
            text.raycastTarget = false;
            return text;
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
            }
        }
    }
}
