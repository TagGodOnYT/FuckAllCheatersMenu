using UnityEngine;
using UnityEngine.UI;

namespace FuckAllCheatersMenu
{
    internal sealed class PhysicalButton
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
}
