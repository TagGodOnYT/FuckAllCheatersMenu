using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using GorillaLocomotion;
using Photon.Pun;

namespace FuckAllCheatersMenu
{
    internal sealed class WristMenu : IDisposable
    {
        private const float PointerRadius = 0.006f;
        private const float FingertipOffset = 0.012f;
        // Opening guard is independent of input activation throttles.
        private const float ButtonCooldown = 0.2f;
        private const float MenuPressCooldown = 0.65f;
        private const float KeyboardPressCooldown = 0.20f;
        private const float MenuFingerReleaseSeconds = 0.10f;
        private const float KeyboardFingerReleaseSeconds = 0.04f;
        private const float PageTransitionReleaseSeconds = 0.15f;
        private const float ProfileRefreshInterval = 0.2f;
        private const int ReviewNoteLimit = 140;
        private const float KeyboardCenterX = 425f;
        private const float KeyboardClearHoldSeconds = 1.0f;
        private readonly GameObject _root;
        private readonly Transform _pointer;
        private readonly Canvas _canvas;
        private readonly Dictionary<Color, Material> _palette = new Dictionary<Color, Material>();
        private readonly Renderer _bodyRenderer;
        private readonly Renderer _rimRenderer;
        private readonly Renderer _headerRenderer;
        private readonly Action<string> _log;
        private Shader? _shader;
        // Anchor the BOTTOM edge of the frame to the wrist, not the
        // middle of the 45.9 cm tall panel. Values are hand-local meters.
        private const float FrameHalfHeight = 0.459f * 0.5f;
        private const float WristSurfaceClearance = 0.026f;
        private const float WristAnchorBehindHand = 0.045f;
        private static readonly Vector3 MountRotation = Vector3.zero;
        private const int PageSize = 8;
        private readonly Text _status;
        private readonly Text _pageLabel;
        private readonly GameObject _sidePanel;
        private readonly Renderer _sideRenderer;
        private readonly Text _sideText;
        private readonly Text _profileStatusText;
        private readonly PhysicalButton[] _buttons;
        private readonly List<PhysicalButton> _keyboardButtons = new List<PhysicalButton>();
        private readonly List<PhysicalButton> _keyboardCharacters = new List<PhysicalButton>();
        private readonly List<PhysicalButton> _keyboardPresets = new List<PhysicalButton>();
        private readonly List<Text> _keyboardLabels = new List<Text>();
        private GameObject _keyboardPanel = null!;
        private Text _keyboardPreview = null!;
        private Text _keyboardCounter = null!;
        private PhysicalButton _keyboardShiftKey = null!;
        private PhysicalButton _keyboardNumbersKey = null!;
        private PhysicalButton _keyboardClearKey = null!;
        private PhysicalButton _keyboardSpaceKey = null!;
        private PhysicalButton _keyboardBackspaceKey = null!;
        private PhysicalButton _keyboardCancelKey = null!;
        private PhysicalButton _keyboardDoneKey = null!;
        private PhysicalButton _keyboardModTab = null!;
        private PhysicalButton _keyboardRacismTab = null!;
        private bool _keyboardOpen;
        private bool _keyboardShift = true;
        private bool _keyboardSymbols;
        private float _keyboardClearHoldStart = -1f;
        private bool _keyboardClearHoldTriggered;
        private int _keyboardPresetCategory;
        private readonly ModuleManager _modules;
        private readonly LocalDiagnostics _diagnostics;
        private readonly LocalMenuSettings _settings;
        private readonly IncidentReviewQueue _reviews;
        private readonly RecentRooms _recentRooms;
        private readonly AntiCheatMonitor _reportMonitor;
        private readonly LocalUserReports _localReports;
        private PlayerTargeting.SelectedPlayer? _activeProfile;
        private float _nextProfileRefresh;
        private float _nextReviewRefresh;
        private bool _reviewSnapshotFrozen;
        private string _reviewLastLiveText = "";
        private MenuEntry[]? _specialEntries;
        private string _specialName = "";
        private IncidentReviewQueue.Case? _reviewCase;
        private string _reviewNote = "";
        private int _reviewSeenRevision = -1;
        private static readonly string[] ModMenuPresets =
        {
            "Tag Gun", "Speed Boost", "Platforms", "Tag All", "Crasher", "Mod Menu"
        };
        private static readonly string[] RacismPresets = { "Slurs", "Hate Speech" };
        private MenuCategory? _category;
        private MenuEntry[] _homeEntries = Array.Empty<MenuEntry>();
        private IReadOnlyList<MenuEntry> Entries => _specialEntries ?? (IReadOnlyList<MenuEntry>?)_category?.Entries ?? _homeEntries;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private int _page;
        private int PageCount => Math.Max(1, (Entries.Count + PageSize - 1) / PageSize);
        private bool _open;
        private int _privacyRevision = -1;
        private bool _latchedOpen;
        private bool _suppressHoldUntilRelease;
        private readonly MenuOpenInput _openInput;
        private bool _touchReady;
        private float _pointerReleasedAt = -1f;
        private bool _awaitingPageRelease;
        private float _pageReleaseStartedAt = -1f;
        private float _openedAt;
        private float _nextPressAt;

        private static readonly Color BodyColor = new Color32(23, 18, 25, 255);
        private static readonly Color RimColor = new Color32(90, 33, 49, 255);
        private static readonly Color HeaderColor = new Color32(193, 48, 75, 255);
        private static readonly Color ButtonColor = new Color32(49, 38, 48, 255);
        private static readonly Color OffColor = new Color32(75, 38, 46, 255);
        private static readonly Color PressedColor = new Color32(202, 52, 78, 255);
        private static readonly Color ActiveColor = new Color32(36, 121, 88, 255);
        private static readonly Color LabelColor = new Color32(244, 233, 239, 255);

        private Color CurrentAccent => _settings.ColorTheme switch
        {
            1 => new Color32(90, 156, 206, 255),
            2 => new Color32(169, 100, 211, 255),
            _ => HeaderColor
        };

        private Color CurrentRim => _settings.ColorTheme switch
        {
            1 => new Color32(47, 78, 105, 255),
            2 => new Color32(84, 44, 111, 255),
            _ => RimColor
        };

        public bool IsAlive => _root != null;

        public WristMenu(ModuleManager modules, LocalDiagnostics diagnostics, LocalMenuSettings settings,
            IncidentReviewQueue reviews, RecentRooms recentRooms,
            AntiCheatMonitor reportMonitor, LocalUserReports localReports, Action<string> log)
        {
            _log = log;
            _openInput = new MenuOpenInput(log, () => _settings.NativeSteamVRInput);
            _modules = modules;
            _diagnostics = diagnostics;
            _settings = settings;
            _reviews = reviews;
            _recentRooms = recentRooms;
            _reportMonitor = reportMonitor;
            _localReports = localReports;

            // Template-inspired layout: a larger 8-row grid, persistent geometry,
            // per-category navigation, configurable handedness and menu palette.
            _root = new GameObject("FACM Template-Style Menu");
            _root.SetActive(false);

            _rimRenderer = CreateCube("Frame Rim", new Vector3(0f, 0f, 0.011f),
                new Vector3(0.287f, 0.459f, 0.013f)).GetComponent<Renderer>();
            _bodyRenderer = CreateCube("Menu Background", new Vector3(0f, 0f, 0.007f),
                new Vector3(0.277f, 0.450f, 0.014f)).GetComponent<Renderer>();
            _headerRenderer = CreateCube("Header Accent", new Vector3(0f, 0.217f, -0.002f),
                new Vector3(0.253f, 0.003f, 0.002f)).GetComponent<Renderer>();

            var labelObject = new GameObject("Labels", typeof(RectTransform), typeof(Canvas));
            labelObject.transform.SetParent(_root.transform, false);
            labelObject.transform.localPosition = new Vector3(0f, 0f, -0.0015f);
            labelObject.transform.localScale = Vector3.one * 0.001f;
            ((RectTransform)labelObject.transform).sizeDelta = new Vector2(277f, 450f);
            _canvas = labelObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Text heading = AddText("F A C M", 194f, 25, font);
            heading.fontStyle = FontStyle.Bold;
            heading.color = LabelColor;
            heading.rectTransform.sizeDelta = new Vector2(252f, 38f);
            _pageLabel = AddText("HOME    1 / 1", 162f, 14, font);
            _pageLabel.color = new Color32(205, 141, 157, 255);
            _pageLabel.rectTransform.sizeDelta = new Vector2(254f, 23f);
            _status = AddText("Ready", -208f, 12, font);
            _status.color = new Color32(189, 161, 173, 255);
            _status.rectTransform.sizeDelta = new Vector2(254f, 23f);

            // Side page follows the same wrist transform as the main menu;
            // it is allocated once, not recreated every frame.
            _sidePanel = CreateCube("FACM Side Page",
                new Vector3(0.306f, 0f, 0.006f),
                new Vector3(0.275f, 0.450f, 0.013f));
            _sideRenderer = _sidePanel.GetComponent<Renderer>();
            _sideText = AddText("", 0f, 14, font);
            _sideText.rectTransform.anchoredPosition = new Vector2(306f, 0f);
            _sideText.rectTransform.sizeDelta = new Vector2(246f, 402f);
            _sideText.alignment = TextAnchor.UpperLeft;
            _sideText.supportRichText = false;
            _sideText.resizeTextForBestFit = true;
            _sideText.resizeTextMinSize = 10;

            // Separate status text keeps PLAYER LEFT red without enabling
            // rich-text markup in player names or incident details.
            _profileStatusText = AddText("PLAYER LEFT", -139f, 14, font);
            _profileStatusText.rectTransform.anchoredPosition = new Vector2(306f, -139f);
            _profileStatusText.rectTransform.sizeDelta = new Vector2(246f, 29f);
            _profileStatusText.alignment = TextAnchor.MiddleLeft;
            _profileStatusText.fontStyle = FontStyle.Bold;
            _profileStatusText.color = new Color32(255, 75, 88, 255);
            _profileStatusText.gameObject.SetActive(false);

            _sidePanel.SetActive(false);
            _sideText.gameObject.SetActive(false);

            BuildHome();

            // The final button belongs to the side page, not menu pagination.
            _buttons = new PhysicalButton[PageSize + 4];

            for (int i = 0; i < PageSize; i++)
            {
                _buttons[i] = CreateButton(0f, 135f - i * 36f, 249f, 31f, font);
            }

            _buttons[PageSize] = CreateButton(-91f, -171f, 73f, 27f, font);
            _buttons[PageSize + 1] = CreateButton(91f, -171f, 73f, 27f, font);
            _buttons[PageSize + 2] = CreateButton(0f, -171f, 91f, 27f, font);
            _buttons[PageSize + 3] = CreateButton(427f, 190f, 28f, 28f, font);
            _buttons[PageSize + 3].Bind(null);
            RefreshPage();

            var pointer = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pointer.name = "Opposite Index Fingertip Pointer";
            pointer.transform.SetParent(_root.transform, false);
            pointer.transform.localScale = Vector3.one * (PointerRadius * 2f);
            pointer.GetComponent<Collider>().enabled = false;
            _pointer = pointer.transform;
            pointer.SetActive(false);

            BuildReviewKeyboard(font);
        }

        public void Tick()
        {
            // A mode change also scrubs frozen inspector/review snapshots.
            if (_privacyRevision != StreamerPrivacy.Revision)
            {
                _privacyRevision = StreamerPrivacy.Revision;
                if (StreamerPrivacy.Enabled)
                {
                    _sideText.text = StreamerPrivacy.SafeText(_sideText.text);
                    _status.text = StreamerPrivacy.SafeText(_status.text);
                    _pageLabel.text = StreamerPrivacy.SafeText(_pageLabel.text);
                    _keyboardPreview.text = StreamerPrivacy.SafeText(_keyboardPreview.text);
                    foreach (PhysicalButton button in _buttons)
                    {
                        button.RefreshPrivacy();
                    }

                    foreach (PhysicalButton button in _keyboardButtons)
                    {
                        button.RefreshPrivacy();
                    }
                }
                }

                // Also update the persistent STREAMER ON page indicator.
                RefreshPage();
            }

            bool rightHandMenu = _settings.RightHandMenu;
            var pointerController = InputDevices.GetDeviceAtXRNode(rightHandMenu ? XRNode.LeftHand : XRNode.RightHand);

            if (_openInput.ConsumeToggle())
            {
                _latchedOpen = !_latchedOpen;
                _log("FACM wrist menu toggle received: " + (_latchedOpen ? "OPEN" : "CLOSED"));
            }

            bool heldSecondary = _settings.HoldSecondaryToOpen && IsSecondaryHeld(rightHandMenu);
            if (!heldSecondary)
            {
                _suppressHoldUntilRelease = false;
            }
            bool requestedOpen = _latchedOpen || (heldSecondary && !_suppressHoldUntilRelease);
            if (requestedOpen != _open)
            {
                SetOpen(requestedOpen);
                if (requestedOpen && _reviews.Latest != null &&
                    _reviewSeenRevision != _reviews.Revision)
                {
                    _reviewSeenRevision = _reviews.Revision;
                    OpenReviewCase(_reviews.Latest);
                }
            }
            if (!_open)
            {
                return;
            }

            if (_keyboardOpen && _reviewCase != null)
            {
                PollDesktopNoteInput();
            }

            var tagger = GorillaTagger.Instance;
            Transform? wrist = tagger == null ? null :
                (rightHandMenu ? tagger.rightHandTransform : tagger.leftHandTransform);

            if (wrist == null)
            {
                _root.SetActive(false);
                _touchReady = false;
                _pointerReleasedAt = -1f;
                return;
            }

            Transform panel = _root.transform;
            if (panel.parent != wrist)
            {
                panel.SetParent(wrist, false);
            }

            // Preserve physical size relative to the gorilla, including
            // in-game shrinking/growth. The hand may already inherit some
            // or all of the avatar's scale: avoid multiplying it twice.
            float playerScale = GetPlayerScale();
            float parentScale = Mathf.Abs(wrist.lossyScale.x);
            if (parentScale < 0.0001f || float.IsNaN(parentScale) ||
                float.IsInfinity(parentScale))
            {
                parentScale = 1f;
            }

            float localScale = playerScale / parentScale;
            Quaternion rotation = Quaternion.LookRotation(
                rightHandMenu ? Vector3.right : Vector3.left, Vector3.forward)
                * Quaternion.Euler(MountRotation);

            // The bottom frame edge is -FrameHalfHeight along panel-local Y.
            // Translate the center so THAT edge is beside the wrist/forearm.
            // This prevents moving the menu center down when the mount
            // should follow the bottom edge.
            Vector3 wristBottom = new Vector3(
                rightHandMenu ? -WristSurfaceClearance : WristSurfaceClearance,
                0f,
                -WristAnchorBehindHand);
            Vector3 centerFromBottom = rotation * (Vector3.up * FrameHalfHeight);
            panel.localPosition = (wristBottom + centerFromBottom) * localScale;
            panel.localRotation = rotation;
            panel.localScale = Vector3.one * localScale;

            if (_shader == null)
            {
                InitializeMaterials();
            }
            else
            {
                // Theme changes only swap shared materials. Geometry persists.
                Paint(_rimRenderer, CurrentRim);
                Paint(_headerRenderer, CurrentAccent);
                if (_sidePanel.activeSelf)
                {
                    Paint(_sideRenderer, BodyColor);
                }
            }

            _canvas.worldCamera = Camera.main;
            _root.SetActive(true);

            // The inspector is a live view of the selected rig, never a
            // snapshot frozen at the instant the Profile Gun was fired.
            if (_activeProfile != null && _sidePanel.activeSelf &&
                Time.unscaledTime >= _nextProfileRefresh)
            {
                RefreshLiveProfile();
            }
            if (_specialName == "REVIEW" && _reviewCase != null &&
                !_reviewSnapshotFrozen && _sidePanel.activeSelf &&
                Time.unscaledTime >= _nextReviewRefresh)
            {
                RefreshLiveReview();
            }

            string status = _specialName == "KEYBOARD" ?
                "NOTE: " + Clip(_reviewNote, 27) :
                _specialName == "REVIEW" && _reviewCase != null ?
                    Clip(_reviewCase.Player + " | " + _reviewCase.Kind, 31) :
                _diagnostics.ShowFps && _diagnostics.Fps > 0f
                    ? $"FPS: {_diagnostics.Fps:F0}" : _modules.Status;
            status = StreamerPrivacy.SafeText(status);
            if (_status.text != status)
            {
                _status.text = status;
            }

            PhysicalButton? hovered = null;
            bool hasPointer = TryGetIndexTip(tagger, rightHandMenu, playerScale, out Vector3 tip);
            _pointer.gameObject.SetActive(hasPointer && _settings.ShowPointer);

            if (hasPointer)
            {
                _pointer.position = tip;
                float nearest = float.PositiveInfinity;
                float touchRadius = PointerRadius * playerScale;

                foreach (PhysicalButton button in _buttons)
                {
                    if (button.Entry != null &&
                        button.Touches(tip, touchRadius, out float distance) &&
                        distance < nearest)
                    {
                        hovered = button;
                        nearest = distance;
                    }
                }

                if (_keyboardOpen)
                {
                    foreach (PhysicalButton button in _keyboardButtons)
                    {
                        if (button.Entry != null &&
                            button.Touches(tip, touchRadius, out float distance) &&
                            distance < nearest)
                        {
                            hovered = button;
                            nearest = distance;
                        }
                    }
                }
            }

            foreach (PhysicalButton button in _buttons)
            {
                MenuEntry? entry = button.Entry;
                if (entry == null)
                {
                    continue;
                }

                bool touching = ReferenceEquals(button, hovered);
                bool? toggle = entry.IsEnabled?.Invoke();
                Color color = touching ? CurrentAccent
                    : toggle.HasValue ? (toggle.Value ? ActiveColor : OffColor) : ButtonColor;
                button.MoveCap(touching);
                Paint(button.Renderer, color);
                button.Label.color = LabelColor;
                button.SetLabel(entry.Name + (toggle.HasValue ? (toggle.Value ? ": ON" : ": OFF") : ""));
            }

            if (_keyboardOpen)
            {
                foreach (PhysicalButton button in _keyboardButtons)
                {
                    MenuEntry? entry = button.Entry;
                    if (entry == null)
                    {
                        continue;
                    }

                    bool touching = ReferenceEquals(button, hovered);
                    bool? toggle = entry.IsEnabled?.Invoke();
                    Color color = touching ? CurrentAccent
                        : toggle.HasValue ? (toggle.Value ? ActiveColor : OffColor) : ButtonColor;
                    button.MoveCap(touching);
                    Paint(button.Renderer, color);
                    button.Label.color = LabelColor;
                    // Keyboard key labels are rebound only when the layout changes.
                }
            }

            // Tap deletes one character, holding the same physical key
            // for a second erases the whole draft. No second tap required.
            if (_keyboardOpen && _keyboardClearHoldStart >= 0f &&
                ReferenceEquals(hovered, _keyboardClearKey))
            {
                if (!_keyboardClearHoldTriggered &&
                    Time.unscaledTime - _keyboardClearHoldStart >= KeyboardClearHoldSeconds)
                {
                    _reviewNote = "";
                    _keyboardClearHoldTriggered = true;
                    RefreshKeyboardPreview();
                    if (pointerController.isValid)
                    {
                        pointerController.SendHapticImpulse(0, 0.5f, 0.10f);
                    }
                }
            }
            else
            {
                _keyboardClearHoldStart = -1f;
                _keyboardClearHoldTriggered = false;
            }

            if (!hasPointer)
            {
                // Losing tracking is NOT a release. It cannot unlock the
                // new page while a hand remains over a button.
                _touchReady = false;
                _pointerReleasedAt = -1f;
                _pageReleaseStartedAt = -1f;
                return;
            }

            float now = Time.unscaledTime;
            if (_awaitingPageRelease)
            {
                // Include unbound button surfaces: a newly opened page may
                // have swapped the action or hidden a key beneath the finger.
                // The user must leave the entire interactive area, not just
                // let one frame of tracking jitter change the hovered key.
                if (TouchesAnyButton(tip, PointerRadius * playerScale))
                {
                    _pageReleaseStartedAt = -1f;
                }
                else
                {
                    if (_pageReleaseStartedAt < 0f)
                    {
                        _pageReleaseStartedAt = now;
                    }

                    if (now - _pageReleaseStartedAt >= PageTransitionReleaseSeconds)
                    {
                        _awaitingPageRelease = false;
                        _pageReleaseStartedAt = -1f;
                        _touchReady = true;
                    }
                }

                // Never invoke an entry in the same frame as unlocking.
                return;
            }
            if (hovered == null)
            {
                if (_pointerReleasedAt < 0f)
                {
                    _pointerReleasedAt = now;
                }

                // A single-frame touch gap from tracking jitter cannot
                // re-arm a toggle or destructive menu action.
                float releaseRequired = _keyboardOpen
                    ? KeyboardFingerReleaseSeconds : MenuFingerReleaseSeconds;
                if (now - _pointerReleasedAt >= releaseRequired)
                {
                    _touchReady = true;
                }
            }
            else
            {
                _pointerReleasedAt = -1f;
            }

            if (now - _openedAt < ButtonCooldown)
            {
                return;
            }

            if (hovered != null && _touchReady && now >= _nextPressAt)
            {
                _touchReady = false;
                _pointerReleasedAt = -1f;
                _nextPressAt = now + (_keyboardOpen
                    ? KeyboardPressCooldown : MenuPressCooldown);
                if (pointerController.isValid)
                {
                    pointerController.SendHapticImpulse(0, 0.18f, 0.04f);
                }

                try
                {
                    hovered.Entry?.Action();
                }
                catch (Exception error)
                {
                    _modules.Status = "Action failed; see log";
                    _log(error.ToString());
                }
            }
        }

        private bool TouchesAnyButton(Vector3 tip, float radius)
        {
            foreach (PhysicalButton button in _buttons)
            {
                if (button.Touches(tip, radius, out _))
                {
                    return true;
                }
            }

            if (_keyboardOpen)
            {
                foreach (PhysicalButton button in _keyboardButtons)
                {
                    if (button.Touches(tip, radius, out _))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static float GetPlayerScale()
        {
            // GTPlayer.scale includes both the current game scale multiplier
            // and native size-changer scale, unlike a config/visual-only size.
            GTPlayer? player = GTPlayer.Instance;
            float scale = player != null ? player.scale : 1f;
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f)
            {
                return 1f;
            }

            // Guard against broken transforms without overruling ordinary
            // in-game shrinking or growing.
            return Mathf.Clamp(scale, 0.02f, 5f);
        }

        private static bool TryGetIndexTip(GorillaTagger tagger, bool menuOnRight,
            float playerScale, out Vector3 tip)
        {
            tip = Vector3.zero;
            var rig = tagger.offlineVRRig;
            if (rig == null)
            {
                return false;
            }

            Transform? distal = null;
            Transform? middle = null;
            if (menuOnRight && rig.leftIndex != null)
            {
                distal = rig.leftIndex.fingerBone3;
                middle = rig.leftIndex.fingerBone2;
            }
            else if (!menuOnRight && rig.rightIndex != null)
            {
                distal = rig.rightIndex.fingerBone3;
                middle = rig.rightIndex.fingerBone2;
            }

            if (distal == null || middle == null)
            {
                return false;
            }

            Vector3 direction = distal.position - middle.position;
            tip = distal.position;
            if (direction.sqrMagnitude > 0.000001f)
            {
                tip += direction.normalized * (FingertipOffset * playerScale);
            }
            return true;
        }

        private static bool IsSecondaryHeld(bool rightHandMenu)
        {
            try
            {
                ControllerInputPoller? poller = ControllerInputPoller.instance;
                return poller != null && (rightHandMenu ?
                    poller.rightControllerSecondaryButton : poller.leftControllerSecondaryButton);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void SetOpen(bool open)
        {
            _open = open;
            _root.SetActive(false);
            ResetNavigationTouch();
        }

        private void CloseMenu()
        {
            _latchedOpen = false;
            _suppressHoldUntilRelease = true;
            SetOpen(false);
        }

        private void BuildHome()
        {
            var entries = new List<MenuEntry>();

            foreach (var category in _modules.Categories)
            {
                var selected = category;
                entries.Add(new MenuEntry(category.Name, () => OpenCategory(selected)));
            }

            entries.Add(new MenuEntry("Incident Review", OpenReviewList));
            entries.Add(new MenuEntry("Recent Rooms", OpenRecentRooms));
            entries.Add(new MenuEntry("Close Menu", CloseMenu));
            _homeEntries = entries.ToArray();
        }

        private void OpenCategory(MenuCategory? category)
        {
            HideReviewKeyboard();
            _specialEntries = null;
            _specialName = "";
            _category = category;
            _page = 0;
            ResetNavigationTouch();
            RefreshPage();
        }

        private void ResetNavigationTouch()
        {
            _touchReady = false;
            _pointerReleasedAt = -1f;
            _awaitingPageRelease = true;
            _pageReleaseStartedAt = -1f;
            _openedAt = Time.unscaledTime;
        }

        private void RefreshPage()
        {
            var entries = Entries;
            _page = Mathf.Clamp(_page, 0, PageCount - 1);
            string pageHeading = (_specialEntries != null
                ? _specialName : _category?.Name ?? "HOME").ToUpperInvariant();
            _pageLabel.text = StreamerPrivacy.Enabled
                ? "STREAMER ON  |  " + pageHeading + "  " + (_page + 1) + "/" + PageCount
                : pageHeading + "    " + (_page + 1) + " / " + PageCount;

            for (int i = 0; i < PageSize; i++)
            {
                int index = _page * PageSize + i;
                _buttons[i].Bind(index < entries.Count ? entries[index] : null);
            }

            _buttons[PageSize].Bind(PageCount > 1 ? new MenuEntry("< PREV", () => ChangePage(-1)) : null);
            _buttons[PageSize + 1].Bind(PageCount > 1 ? new MenuEntry("NEXT >", () => ChangePage(1)) : null);
            _buttons[PageSize + 2].Bind(_specialEntries != null ?
                new MenuEntry(_specialName == "KEYBOARD" ? "DONE" : _specialName == "REVIEW" ||
                    _specialName == "DECISION" ? "BACK" : "HOME",
                    () =>
                    {
                        if (_specialName == "KEYBOARD")
                        {
                            OpenReviewCase(_reviewCase);
                        }
                        else if (_specialName == "REVIEW" || _specialName == "DECISION")
                        {
                            OpenReviewList();
                        }
                        else
                        {
                            OpenCategory(null);
                        }
                    }) :
                _category != null ? new MenuEntry("HOME", () => OpenCategory(null)) : null);
        }

        private static string Clip(string value, int length)
        {
            return value.Length <= length ? value : value.Substring(0, length - 1) + "...";
        }

        private void OpenSpecial(string title, List<MenuEntry> entries)
        {
            if (title != "KEYBOARD")
            {
                HideReviewKeyboard();
            }

            _specialName = title;
            _specialEntries = entries.ToArray();
            _category = null;
            _page = 0;
            ResetNavigationTouch();
            RefreshPage();
        }

        public void OpenProfile(PlayerTargeting.SelectedPlayer player)
        {
            // A different side-page (review, room, etc.) clears this selection.
            ShowSidePanel("PLAYER INSPECTOR\nLoading live player data...");
            // Keep the rest of FACM's side pages at their original size.
            // The inspector has a deliberately denser, fixed-size layout.
            _sideText.fontSize = 12;
            _sideText.resizeTextForBestFit = false;
            _sideText.lineSpacing = 1.08f;
            _activeProfile = player;
            _nextProfileRefresh = 0f;
            RefreshLiveProfile();
            _latchedOpen = true;
            if (!_open)
            {
                SetOpen(true);
            }
        }

        private void RefreshLiveProfile()
        {
            _nextProfileRefresh = Time.unscaledTime + ProfileRefreshInterval;
            PlayerTargeting.SelectedPlayer? selected = _activeProfile;
            if (selected == null)
            {
                return;
            }

            // Check Photon room membership independently from avatar presence:
            // a temporarily hidden/destroyed rig is not a player disconnect.
            bool sameRoom = PhotonNetwork.InRoom &&
                PhotonNetwork.CurrentRoom != null &&
                PhotonNetwork.CurrentRoom.Name == selected.RoomCode;
            if (!sameRoom)
            {
                FreezeProfile("ROOM LEFT");
                return;
            }

            bool stillConnected = false;
            foreach (var member in PhotonNetwork.PlayerList)
            {
                if (member != null && member.UserId == selected.UserId)
                {
                    stillConnected = true;
                    break;
                }
            }

            if (!stillConnected)
            {
                FreezeProfile("PLAYER LEFT");
                return;
            }

            VRRig? rig = selected.Rig;
            if (rig == null || !rig.gameObject.activeInHierarchy ||
                rig.isLocal || rig.Creator == null ||
                rig.Creator.UserId != selected.UserId)
            {
                // Keep the last known snapshot while remote rig data is missing.
                // The player remains in the Photon room, so do NOT mark them left.
                return;
            }

            string name = AntiCheatMonitor.Clean(
                rig.Creator.SanitizedNickName ?? rig.Creator.NickName ?? selected.Name, 32);
            int ping = selected.Ping;
            int fps = selected.Fps;
            if (VRRigCache.Instance != null)
            {
                foreach (RigContainer container in VRRigCache.ActiveRigContainers)
                {
                    if (container != null && container.Initialized && container.Rig == rig)
                    {
                        ping = container.PlayerStats.Ping;
                        fps = container.PlayerStats.FPS;
                        break;
                    }
                }
            }

            Camera? camera = Camera.main;
            float distance = camera != null && rig.headMesh != null
                ? Vector3.Distance(camera.transform.position, rig.headMesh.transform.position)
                : selected.DistanceMeters;
            AntiCheatMonitor.ReportInfo? ac = _reportMonitor.GetObservedReport(selected.UserId);
            int total = ac?.Count ?? 0;
            int questScore = ac?.QuestScoreReports ?? 0;
            string latest = ac?.LatestReason ?? "None";
            const string rpcPrefix = "too many rpc calls! ";
            if (latest.StartsWith(rpcPrefix, StringComparison.OrdinalIgnoreCase))
            {
                latest = latest.Substring(rpcPrefix.Length);
            }
            bool reported = _localReports.IsReported(selected.UserId);

            // Short, grouped fields work better than a paragraph squeezed
            // into a narrow VR side panel. Show current totals, not deltas.
            string info = "PLAYER INSPECTOR [LIVE]\n" +
                "------------------------\n" +
                "IDENTITY\n" +
                Clip(name, 31) + "\n" +
                "ID: " + StreamerPrivacy.UserId(selected.UserId) + "\n" +
                "Room: " + StreamerPrivacy.RoomCode(PhotonNetwork.CurrentRoom.Name) +
                    "   Actor: " + rig.Creator.ActorNumber + "\n\n" +
                "LIVE METRICS\n" +
                "Players: " + PhotonNetwork.CurrentRoom.PlayerCount +
                    "   Range: " + distance.ToString("F1") + "m\n" +
                "Ping: " + (ping >= 0 ? ping + "ms" : "N/A") +
                    "   FPS: " + (fps > 0 ? fps.ToString() : "N/A") + "\n\n" +
                "AC OBSERVATIONS\n" +
                "Total: " + total + "   QuestScore: " + questScore + "\n" +
                "Latest: " + Clip(latest, 30) + "\n\n" +
                "Local report: " + (reported ? "YES" : "NO") + "\n\n" +
                "Observed calls, not proof.";

            // Do not dirty Unity's text layout when nothing changed.
            string displayInfo = StreamerPrivacy.SafeText(info);
            if (_sideText.text != displayInfo)
            {
                _sideText.text = displayInfo;
            }
        }

        private void FreezeProfile(string status)
        {
            // Preserve name, ID, room, ping, FPS and *both* AC totals at
            // their last live values. Only the heading and status change.
            _sideText.text = _sideText.text.Replace("[LIVE]", "[LAST SEEN]");
            _profileStatusText.text = status;
            _profileStatusText.gameObject.SetActive(true);
            _activeProfile = null;
        }

        public void OpenReportDraft(PlayerTargeting.SelectedPlayer player)
        {
            _reviews.Offer("MANUAL_SELECTION", player.UserId,
                player.Name, "Player manually selected with Report Gun", null, player.RoomCode);
            IncidentReviewQueue.Case? item = null;
            foreach (IncidentReviewQueue.Case candidate in _reviews.Pending)
            {
                if (candidate.UserId == player.UserId &&
                    candidate.Kind == "MANUAL_SELECTION")
                {
                    item = candidate;
                    break;
                }
            }

            if (item == null)
            {
                _modules.Status = "Review queue full or this player already reviewed";
                return;
            }

            _reviewNote = "";
            _reviewSeenRevision = _reviews.Revision;
            _latchedOpen = true;
            if (!_open)
            {
                SetOpen(true);
            }
            OpenReviewCase(item);
        }

        private void ShowSidePanel(string info)
        {
            HideReviewKeyboard();
            _activeProfile = null;
            _profileStatusText.gameObject.SetActive(false);
            _sideText.fontSize = 14;
            _sideText.resizeTextForBestFit = true;
            _sideText.lineSpacing = 1f;
            _sideText.text = StreamerPrivacy.SafeText(info);
            _sidePanel.SetActive(true);
            _sideText.gameObject.SetActive(true);
            _buttons[PageSize + 3].Bind(new MenuEntry("X", HideSidePanel));
        }

        public void HideSidePanel()
        {
            HideReviewKeyboard();
            _activeProfile = null;
            _profileStatusText.gameObject.SetActive(false);
            _sidePanel.SetActive(false);
            _sideText.gameObject.SetActive(false);
            _buttons[PageSize + 3].Bind(null);
        }

        public void OpenRecentRooms()
        {
            var entries = new List<MenuEntry>();
            if (_recentRooms.History.Count == 0)
            {
                entries.Add(new MenuEntry("No recent rooms yet", () =>
                    _modules.Status = "Join rooms normally to populate history"));
            }
            else
            {
                foreach (RecentRooms.Entry saved in _recentRooms.History)
                {
                    RecentRooms.Entry item = saved;
                    int? live = _recentRooms.CurrentPlayerCount(item.Code);
                    string countLabel = live.HasValue
                        ? live.Value + " LIVE" : item.LastKnownPlayers + " last";
                    entries.Add(new MenuEntry(Clip(StreamerPrivacy.RoomCode(item.Code), 15) +
                        " [" + countLabel + "]",
                        () => OpenRecentRoomDetails(item)));
                }
            }

            OpenSpecial("RECENT ROOMS", entries);
        }

        private void OpenRecentRoomDetails(RecentRooms.Entry item)
        {
            int? live = _recentRooms.CurrentPlayerCount(item.Code);
            ShowSidePanel("RECENT ROOM\n\nCode: " + StreamerPrivacy.RoomCode(item.Code) +
                "\nPlayers: " + (live.HasValue ? live.Value + " live" :
                    item.LastKnownPlayers + " last observed") +
                "\nLast visited UTC: " + item.LastVisitUtc.ToString("u") +
                "\n\nPopulation is not checked remotely.");
            OpenSpecial("ROOM DETAILS", new List<MenuEntry>
            {
                new MenuEntry("Room Code", () => _modules.Status =
                    StreamerPrivacy.RoomCode(item.Code)),
                new MenuEntry("Quick Join (No Create)", () =>
                {
                    if (_recentRooms.QuickJoin(item.Code))
                    {
                        HideSidePanel();
                        CloseMenu();
                    }
                }),
                new MenuEntry("Delete History Entry", () =>
                {
                    _recentRooms.Remove(item.Code);
                    HideSidePanel();
                    OpenRecentRooms();
                }),
                new MenuEntry("Back to Recent Rooms", OpenRecentRooms)
            });
        }

        public void OpenReviewList()
        {
            HideSidePanel();
            var entries = new List<MenuEntry>();
            if (_reviews.Pending.Count == 0)
            {
                entries.Add(new MenuEntry("No pending reviews", () =>
                    _modules.Status = "No pending reviews"));
            }
            else
            {
                foreach (IncidentReviewQueue.Case item in _reviews.Pending)
                {
                    var candidate = item;
                    entries.Add(new MenuEntry("#" + candidate.Number + " " +
                        Clip(candidate.Player, 14), () => OpenReviewCase(candidate)));
                }
            }

            OpenSpecial("REVIEW QUEUE", entries);
        }

        public void OpenReviewCase(IncidentReviewQueue.Case? item)
        {
            if (item == null || !_reviews.Contains(item))
            {
                OpenReviewList();
                return;
            }

            if (!ReferenceEquals(_reviewCase, item))
            {
                // Never reuse the previous player's note on a new case.
                _reviewNote = "";
                _reviewLastLiveText = "";
            }

            _reviewCase = item;
            _reviewSnapshotFrozen = false;
            _nextReviewRefresh = 0f;

            string note = _reviewNote.Length == 0 ? "(empty)" : Clip(_reviewNote, 105);
            string last = _reviewLastLiveText;
            int noteStart = last.IndexOf("NOTE: ", StringComparison.Ordinal);
            if (noteStart >= 0)
            {
                // Preserve the last measured values across note-editor reopens.
                last = last.Substring(0, noteStart) +
                    "NOTE: " + note + "\nLocal report: " +
                    (_localReports.IsReported(item.UserId) ? "YES" : "NO");
            }

            ShowSidePanel(last.Length > 0
                ? last.Replace("[LIVE]", "[LAST SEEN]")
                : "REVIEW #" + item.Number + " [LAST SEEN]\n" +
                    "ID: " + StreamerPrivacy.UserId(item.UserId) + "\n" +
                    "Player: " + item.Player + "\n" +
                    "Room: " + StreamerPrivacy.RoomCode(item.RoomCode) + "\n\n" +
                    "CASE\n" + Clip(item.Kind, 30) + "\n" +
                    Clip(item.Reason, 115) + "\n\n" +
                    "NOTE: " + note);
            _sideText.fontSize = 12;
            _sideText.resizeTextForBestFit = false;
            _sideText.lineSpacing = 1.08f;
            RefreshLiveReview();
            var entries = new List<MenuEntry>
            {
                new MenuEntry("Type Review Note", OpenReviewKeyboard),
                new MenuEntry("Report Locally", () => OpenReviewDecision(true, true)),
                new MenuEntry("Dismiss", () => OpenReviewDecision(false)),
                new MenuEntry("Return to Queue", OpenReviewList)
            };
            if (item.Kind != "MANUAL_SELECTION")
            {
                // Confirm means the user reviewed a detector observation,
                // not that FACM or Gorilla Tag verified cheating.
                entries.Insert(1, new MenuEntry("Confirm Detection",
                    () => OpenReviewDecision(true)));
            }
            OpenSpecial("REVIEW", entries);
        }

        private void RefreshLiveReview()
        {
            _nextReviewRefresh = Time.unscaledTime + ProfileRefreshInterval;
            IncidentReviewQueue.Case? item = _reviewCase;
            if (item == null || !_reviews.Contains(item))
            {
                return;
            }

            bool sameRoom = PhotonNetwork.InRoom &&
                PhotonNetwork.CurrentRoom != null &&
                PhotonNetwork.CurrentRoom.Name == item.RoomCode;

            Photon.Realtime.Player? target = null;
            if (sameRoom)
            {
                foreach (var member in PhotonNetwork.PlayerList)
                {
                    if (member != null && member.UserId == item.UserId)
                    {
                        target = member;
                        break;
                    }
                }
            }

            if (target == null)
            {
                // Preserve last complete case and metrics snapshot on departure.
                _sideText.text = _sideText.text.Replace("[LIVE]", "[LAST SEEN]");
                _profileStatusText.text = sameRoom ? "PLAYER LEFT" : "ROOM LEFT";
                _profileStatusText.gameObject.SetActive(true);
                _reviewSnapshotFrozen = true;
                return;
            }

            int ping = -1;
            int fps = -1;
            float distance = -1f;
            if (VRRigCache.Instance != null)
            {
                foreach (RigContainer container in VRRigCache.ActiveRigContainers)
                {
                    VRRig rig = container?.Rig;
                    if (rig == null || !container.Initialized ||
                        rig.Creator == null || rig.Creator.UserId != item.UserId)
                    {
                        continue;
                    }

                    ping = container.PlayerStats.Ping;
                    fps = container.PlayerStats.FPS;
                    Camera? camera = Camera.main;
                    if (camera != null && rig.headMesh != null)
                    {
                        distance = Vector3.Distance(camera.transform.position,
                            rig.headMesh.transform.position);
                    }
                    break;
                }
            }

            AntiCheatMonitor.ReportInfo? report = _reportMonitor.GetObservedReport(item.UserId);
            string last = report?.LatestReason ?? "None";
            const string prefix = "too many rpc calls! ";
            if (last.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                last = last.Substring(prefix.Length);
            }

            string info = "REVIEW #" + item.Number + " [LIVE]\n" +
                "------------------------\n" +
                "IDENTITY\n" +
                Clip(AntiCheatMonitor.Clean(target.NickName ?? item.Player, 32), 31) + "\n" +
                "ID: " + StreamerPrivacy.UserId(item.UserId) + "\n" +
                "Room: " + StreamerPrivacy.RoomCode(item.RoomCode) +
                    "   Actor: " + target.ActorNumber + "\n\n" +
                "LIVE METRICS\n" +
                "Players: " + PhotonNetwork.CurrentRoom.PlayerCount + "   Range: " +
                (distance < 0f ? "N/A" : distance.ToString("F1") + "m") + "\n" +
                "Ping: " + (ping < 0 ? "N/A" : ping + "ms") +
                "   FPS: " + (fps < 1 ? "N/A" : fps.ToString()) + "\n\n" +
                "AC OBSERVATIONS\n" +
                "Total: " + (report?.Count ?? 0) +
                "   QuestScore: " + (report?.QuestScoreReports ?? 0) + "\n" +
                "Latest: " + Clip(last, 25) + "\n\n" +
                "CASE: " + Clip(item.Kind, 29) + "\n" +
                Clip(item.Reason, 85) + "\n\n" +
                "NOTE: " + (_reviewNote.Length == 0 ? "(empty)" : Clip(_reviewNote, 105)) +
                "\nLocal report: " + (_localReports.IsReported(item.UserId) ? "YES" : "NO");

            _reviewLastLiveText = info;
            string displayInfo = StreamerPrivacy.SafeText(info);
            if (_sideText.text != displayInfo)
            {
                _sideText.text = displayInfo;
            }
        }

        // The physical keyboard is created once, but only becomes interactive
        // while the review editor is open. All geometry scales with the wrist.
        private void BuildReviewKeyboard(Font font)
        {
            _keyboardPanel = CreateCube("FACM QWERTY Note Keyboard",
                new Vector3(KeyboardCenterX * 0.001f, 0f, 0.006f),
                new Vector3(0.480f, 0.545f, 0.013f));
            _keyboardPanel.SetActive(false);

            Text title = AddText("REVIEW NOTE", 240f, 18, font);
            title.rectTransform.anchoredPosition = new Vector2(KeyboardCenterX - 80f, 240f);
            title.rectTransform.sizeDelta = new Vector2(275f, 27f);
            title.fontStyle = FontStyle.Bold;
            _keyboardLabels.Add(title);

            _keyboardCounter = AddText("0 / 140", 240f, 13, font);
            _keyboardCounter.rectTransform.anchoredPosition =
                new Vector2(KeyboardCenterX + 177f, 240f);
            _keyboardCounter.rectTransform.sizeDelta = new Vector2(100f, 26f);
            _keyboardCounter.alignment = TextAnchor.MiddleRight;
            _keyboardLabels.Add(_keyboardCounter);

            _keyboardPreview = AddText("", 184f, 14, font);
            _keyboardPreview.rectTransform.anchoredPosition =
                new Vector2(KeyboardCenterX, 185f);
            _keyboardPreview.rectTransform.sizeDelta = new Vector2(440f, 74f);
            _keyboardPreview.alignment = TextAnchor.UpperLeft;
            _keyboardPreview.resizeTextForBestFit = true;
            _keyboardPreview.resizeTextMinSize = 10;
            _keyboardPreview.resizeTextMaxSize = 14;
            _keyboardLabels.Add(_keyboardPreview);

            Text hint = AddText("Presets append | Tap DEL = backspace | Hold = erase", -213f, 12, font);
            hint.rectTransform.anchoredPosition = new Vector2(KeyboardCenterX, -213f);
            hint.rectTransform.sizeDelta = new Vector2(440f, 22f);
            hint.color = new Color32(190, 165, 181, 255);
            _keyboardLabels.Add(hint);

            _keyboardModTab = CreateKeyboardButton(KeyboardCenterX - 111f, 123f,
                211f, 28f, font);
            _keyboardRacismTab = CreateKeyboardButton(KeyboardCenterX + 111f, 123f,
                211f, 28f, font);

            for (int index = 0; index < 6; index++)
            {
                int row = index / 3;
                int column = index % 3;
                _keyboardPresets.Add(CreateKeyboardButton(
                    KeyboardCenterX + (column - 1) * 144f,
                    row == 0 ? 84f : 49f, 136f, 29f, font));
            }

            AddKeyboardRow("QWERTYUIOP", 0f, 36f, 7f, font);
            AddKeyboardRow("ASDFGHJKL", -38f, 40f, 7f, font);
            AddKeyboardRow("ZXCVBNM", -76f, 48f, 9f, font);

            _keyboardShiftKey = CreateKeyboardButton(KeyboardCenterX - 184f,
                -119f, 72f, 32f, font);
            _keyboardNumbersKey = CreateKeyboardButton(KeyboardCenterX - 106f,
                -119f, 68f, 32f, font);
            _keyboardSpaceKey = CreateKeyboardButton(KeyboardCenterX + 24f,
                -119f, 171f, 32f, font);
            _keyboardBackspaceKey = CreateKeyboardButton(KeyboardCenterX + 169f,
                -119f, 97f, 32f, font);

            _keyboardClearKey = CreateKeyboardButton(KeyboardCenterX - 147f,
                -164f, 138f, 34f, font);
            _keyboardCancelKey = CreateKeyboardButton(KeyboardCenterX,
                -164f, 138f, 34f, font);
            _keyboardDoneKey = CreateKeyboardButton(KeyboardCenterX + 147f,
                -164f, 138f, 34f, font);

            _keyboardShiftKey.Bind(new MenuEntry("SHIFT", () =>
            {
                _keyboardShift = !_keyboardShift;
                    RefreshKeyboardCharacters();
                RefreshKeyboardPreview();
            }, () => _keyboardShift));

            _keyboardNumbersKey.Bind(new MenuEntry("123", () =>
            {
                _keyboardSymbols = !_keyboardSymbols;
                    RefreshKeyboardCharacters();
                RefreshKeyboardPreview();
            }, () => _keyboardSymbols));

            _keyboardSpaceKey.Bind(new MenuEntry("SPACE", () => AppendNoteCharacter(' ')));
            _keyboardBackspaceKey.Bind(new MenuEntry("PERIOD", () => AppendNoteCharacter('.')));
            _keyboardClearKey.Bind(new MenuEntry("DEL / HOLD", PressDeleteReviewNote));
            _keyboardCancelKey.Bind(new MenuEntry("CANCEL", CloseReviewKeyboard));
            _keyboardDoneKey.Bind(new MenuEntry("DONE", CloseReviewKeyboard));

            // Hide the keys until an actual review note is being edited.
            HideReviewKeyboard();
        }

        private PhysicalButton CreateKeyboardButton(float x, float y,
            float width, float height, Font font)
        {
            PhysicalButton button = CreateButton(x, y, width, height, font);
            _keyboardButtons.Add(button);
            button.Bind(null);
            return button;
        }

        private void AddKeyboardRow(string keys, float y,
            float width, float spacing, Font font)
        {
            float totalWidth = keys.Length * width + (keys.Length - 1) * spacing;
            float firstX = KeyboardCenterX - totalWidth * 0.5f + width * 0.5f;
            for (int i = 0; i < keys.Length; i++)
            {
                _keyboardCharacters.Add(CreateKeyboardButton(
                    firstX + i * (width + spacing), y, width, 31f, font));
            }
        }

        private void RefreshKeyboardCharacters()
        {
            // Preserve the QWERTY row lengths when switching to numbers.
            string keys = _keyboardSymbols
                ? "1234567890@#$%&-+()?!/:'.,"
                : "QWERTYUIOPASDFGHJKLZXCVBNM";
            for (int i = 0; i < _keyboardCharacters.Count; i++)
            {
                char character = keys[i];
                if (!_keyboardSymbols && !_keyboardShift)
                {
                    character = char.ToLowerInvariant(character);
                }

                char typed = character;
                _keyboardCharacters[i].Bind(new MenuEntry(
                    typed.ToString(), () => AppendNoteCharacter(typed)));
            }

            _keyboardShiftKey.SetLabel(_keyboardShift ? "SHIFT ON" : "SHIFT");
            _keyboardNumbersKey.SetLabel(_keyboardSymbols ? "ABC" : "123");
        }

        private void RefreshKeyboardPresets()
        {
            _keyboardModTab.Bind(new MenuEntry("MOD MENU", () =>
            {
                _keyboardPresetCategory = 0;
                    RefreshKeyboardPresets();
                RefreshKeyboardPreview();
            }, () => _keyboardPresetCategory == 0));

            _keyboardRacismTab.Bind(new MenuEntry("RACISM", () =>
            {
                _keyboardPresetCategory = 1;
                    RefreshKeyboardPresets();
                RefreshKeyboardPreview();
            }, () => _keyboardPresetCategory == 1));

            string[] values = _keyboardPresetCategory == 0
                ? ModMenuPresets : RacismPresets;
            for (int i = 0; i < _keyboardPresets.Count; i++)
            {
                if (i >= values.Length)
                {
                    _keyboardPresets[i].Bind(null);
                    continue;
                }

                string value = values[i];
                string note = _keyboardPresetCategory == 0
                    ? (value == "Mod Menu" ? "Mod Menu" : "Mod Menu: " + value)
                    : "Racism: " + value;
                _keyboardPresets[i].Bind(new MenuEntry(value, () => AppendNotePreset(note)));
            }
        }

        private void AppendNoteCharacter(char character)
        {
            if (_reviewNote.Length >= ReviewNoteLimit)
            {
                _modules.Status = "Review notes limited to 140 characters";
                return;
            }

            _reviewNote += character;
            RefreshKeyboardPreview();
        }

        private void AppendNotePreset(string note)
        {
            string separator = _reviewNote.Length == 0 ||
                _reviewNote.EndsWith(" ", StringComparison.Ordinal) ? "" : "; ";
            if (_reviewNote.Length + separator.Length + note.Length > ReviewNoteLimit)
            {
                _modules.Status = "Not enough room for note preset";
                return;
            }

            _reviewNote += separator + note;
            RefreshKeyboardPreview();
        }

        private void BackspaceReviewNote()
        {
            if (_reviewNote.Length > 0)
            {
                _reviewNote = _reviewNote.Substring(0, _reviewNote.Length - 1);
            }

            RefreshKeyboardPreview();
        }

        private void PressDeleteReviewNote()
        {
            BackspaceReviewNote();
            _keyboardClearHoldStart = Time.unscaledTime;
            _keyboardClearHoldTriggered = false;
        }

        private void RefreshKeyboardPreview()
        {
            if (!_keyboardOpen)
            {
                return;
            }

            _keyboardCounter.text = _reviewNote.Length + " / " + ReviewNoteLimit;
            _keyboardPreview.text = StreamerPrivacy.SafeText(_reviewNote.Length == 0
                ? "(Empty note)\nTap a preset or type a custom note."
                : _reviewNote);
            _sideText.text = StreamerPrivacy.SafeText("REVIEW NOTE\n\n" +
                (_reviewNote.Length == 0 ? "(empty)" : _reviewNote));
            _keyboardClearKey.SetLabel("DEL / HOLD");
        }

        private void CloseReviewKeyboard()
        {
            HideReviewKeyboard();
            OpenReviewCase(_reviewCase);
        }

        private void HideReviewKeyboard()
        {
            _keyboardOpen = false;
            _keyboardClearHoldStart = -1f;
            _keyboardClearHoldTriggered = false;
            if (_keyboardPanel == null)
            {
                return;
            }

            _keyboardPanel.SetActive(false);
            foreach (Text label in _keyboardLabels)
            {
                label.gameObject.SetActive(false);
            }

            foreach (PhysicalButton button in _keyboardButtons)
            {
                button.Bind(null);
            }

        }

        // Optional PC typing is available only while the note editor is open.
        private void PollDesktopNoteInput()
        {
            string typed;
            try
            {
                typed = Input.inputString;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (string.IsNullOrEmpty(typed))
            {
                return;
            }

            foreach (char character in typed)
            {
                if (character == '\b')
                {
                    BackspaceReviewNote();
                }
                else if (character == '\r' || character == '\n')
                {
                    CloseReviewKeyboard();
                    return;
                }
                else if (!char.IsControl(character))
                {
                    AppendNoteCharacter(character);
                }
            }
        }

        private void OpenReviewKeyboard()
        {
            if (_reviewCase == null || !_reviews.Contains(_reviewCase))
            {
                OpenReviewList();
                return;
            }

            _keyboardSymbols = false;
            _keyboardShift = true;
            _keyboardPresetCategory = 0;

            // Replace the side page while editing so the keys remain
            // within comfortable reach of the opposite-hand fingertip.
            HideSidePanel();
            OpenSpecial("KEYBOARD", new List<MenuEntry>
            {
                new MenuEntry("Close QWERTY", CloseReviewKeyboard)
            });

            _keyboardOpen = true;
            _keyboardPanel.SetActive(true);
            foreach (Text label in _keyboardLabels)
            {
                label.gameObject.SetActive(true);
            }

            _keyboardShiftKey.Bind(new MenuEntry("SHIFT", () =>
            {
                _keyboardShift = !_keyboardShift;
                    RefreshKeyboardCharacters();
                RefreshKeyboardPreview();
            }, () => _keyboardShift));

            _keyboardNumbersKey.Bind(new MenuEntry("123", () =>
            {
                _keyboardSymbols = !_keyboardSymbols;
                    RefreshKeyboardCharacters();
                RefreshKeyboardPreview();
            }, () => _keyboardSymbols));

            // Keyboard action buttons remain bound when rebuilding the modal.
            // Rebinding here avoids retaining stale delegates after closing.
            BindKeyboardActions();
            RefreshKeyboardCharacters();
            RefreshKeyboardPresets();
            RefreshKeyboardPreview();
        }

        private void BindKeyboardActions()
        {
            // Reuse existing key objects on every editor reopen.
            _keyboardSpaceKey.Bind(new MenuEntry("SPACE", () => AppendNoteCharacter(' ')));
            _keyboardBackspaceKey.Bind(new MenuEntry("PERIOD", () => AppendNoteCharacter('.')));
            _keyboardClearKey.Bind(new MenuEntry("DEL / HOLD", PressDeleteReviewNote));
            _keyboardCancelKey.Bind(new MenuEntry("CANCEL", CloseReviewKeyboard));
            _keyboardDoneKey.Bind(new MenuEntry("DONE", CloseReviewKeyboard));
        }

        private void OpenReviewDecision(bool confirmed, bool reportLocally = false)
        {
            if (_reviewCase == null || !_reviews.Contains(_reviewCase))
            {
                OpenReviewList();
                return;
            }

            var item = _reviewCase;
            OpenSpecial("DECISION", new List<MenuEntry>
            {
                new MenuEntry(reportLocally ? "YES: Local Report" : confirmed ? "YES: Confirm" : "YES: Dismiss", () =>
                {
                    if (_reviews.Complete(item, confirmed, _reviewNote, reportLocally))
                    {
                        _modules.Status = reportLocally
                            ? "Local report queued for " + item.Player
                            : confirmed
                                ? "Confirmed case archive queued for " + item.Player
                                : "Saved local dismissal for " + item.Player;
                    }
                    _reviewCase = null;
                    _reviewNote = "";
                    HideSidePanel();
                    OpenReviewList();
                }),
                new MenuEntry("NO: Return", () => OpenReviewCase(item))
            });
        }

        private void ChangePage(int direction)
        {
            _page = (_page + direction + PageCount) % PageCount;
            ResetNavigationTouch();
            RefreshPage();
        }

        private PhysicalButton CreateButton(float x, float y, float width, float height, Font font)
        {
            var cap = CreateCube("Physical Button",
                new Vector3(x * 0.001f, y * 0.001f, -0.010f),
                new Vector3(width * 0.001f, height * 0.001f, 0.020f));
            var text = AddText("", y, width < 110f ? 13 : 17, font);
            text.rectTransform.anchoredPosition = new Vector2(x, y);
            text.rectTransform.sizeDelta = new Vector2(width - 8f, height - 4f);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = text.fontSize;
            text.color = LabelColor;
            return new PhysicalButton(cap, text);
        }

        private GameObject CreateCube(string name, Vector3 position, Vector3 size)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(_root.transform, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = size;

            // Geometry is touch-tested locally. Never feed the physical
            // collision system with menu meshes.
            cube.GetComponent<BoxCollider>().enabled = false;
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

            Paint(_rimRenderer, CurrentRim);
            Paint(_bodyRenderer, BodyColor);
            Paint(_headerRenderer, CurrentAccent);
            Paint(_sideRenderer, BodyColor);
            Paint(_keyboardPanel.GetComponent<Renderer>(), BodyColor);
            Paint(_pointer.GetComponent<Renderer>(), LabelColor);

            for (int i = 0; i < _buttons.Length; i++)
            {
                Paint(_buttons[i].Renderer, ButtonColor);
            }

            foreach (PhysicalButton button in _keyboardButtons)
            {
                Paint(button.Renderer, ButtonColor);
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
    }
}
