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
        private readonly GameObject _tagBackground;

        public PlayerNameplate(Font font)
        {
            _root = new GameObject("FACM Local Player Nameplate", typeof(RectTransform), typeof(Canvas));
            _root.SetActive(false);
            _root.transform.localScale = Vector3.one * 0.001f;
            _canvas = _root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)_root.transform).sizeDelta = new Vector2(290f, 100f);

            var header = AddImage(_root.transform, "Name Background", new Vector2(0f, 17f),
                new Vector2(280f, 42f), new Color32(19, 25, 39, 235));
            AddImage(header.transform, "Accent", new Vector2(-136f, 0f),
                new Vector2(5f, 42f), new Color32(78, 188, 240, 255));
            _name = AddText(header.transform, font, 22, new Vector2(264f, 38f), Color.white);

            _tagBackground = AddImage(_root.transform, "Report Background", new Vector2(0f, -24f),
                new Vector2(280f, 42f), new Color32(87, 55, 14, 240));
            _tag = AddText(_tagBackground.transform, font, 15, new Vector2(264f, 40f),
                new Color32(255, 219, 145, 255));
            _tagBackground.SetActive(false);
        }

        public void Update(Vector3 position, Camera camera, string nickname, AntiCheatMonitor.ReportInfo? report)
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

            _tagBackground.SetActive(report != null);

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
