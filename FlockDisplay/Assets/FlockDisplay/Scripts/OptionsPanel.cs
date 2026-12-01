using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace FlockDisplay
{
    /// <summary>
    /// A gear button in the top-right corner that opens a panel of sliders for <see cref="LiveSettings"/>,
    /// with a button that restarts the run with those settings.
    /// The gear only shows for a few seconds after the mouse moves, so nothing static sits on the display
    /// for weeks. While it is hidden the canvas and the event system are off and cost nothing per frame.
    /// The sliders write straight into the settings object, which the simulation reads every step.
    /// </summary>
    public sealed class OptionsPanel
    {
        const float GearSeconds = 4f;
        const float PanelWidth = 440f;
        const float RowHeight = 25f;
        const float HeaderHeight = 30f;
        const float Pad = 14f;

        static readonly Color PanelColor = new Color(0.04f, 0.04f, 0.06f, 0.88f);
        static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.16f);
        static readonly Color FillColor = new Color(0.55f, 0.75f, 1f, 0.9f);
        static readonly Color TextColor = new Color(1f, 1f, 1f, 0.85f);
        static readonly Color HeaderColor = new Color(0.65f, 0.82f, 1f, 1f);

        readonly LiveSettings settings;
        readonly uint currentSeed;
        readonly Action<uint?> restart;
        readonly bool hideCursorWhenIdle;
        readonly GameObject root;
        readonly Canvas canvas;
        readonly EventSystem eventSystem;
        readonly GameObject panel;
        readonly Font font;
        Text note;
        Toggle enteredToggle;

        // Kept across a restart, which reloads the scene and builds a new panel.
        static int seedMode;        // 0 = same seed, 1 = new seed, 2 = the entered seed
        static string seedText;

        /// <summary>The next panel starts open. Set before a restart so the panel stays where it was.</summary>
        public static bool OpenOnStart;
        float y;
        float sinceMouseMoved = GearSeconds;
        bool dirty;

        public bool IsOpen => panel.activeSelf;

        public OptionsPanel(LiveSettings settings, uint currentSeed, bool hideCursorWhenIdle, Action<uint?> restart)
        {
            this.settings = settings;
            this.currentSeed = currentSeed;
            this.restart = restart;
            this.hideCursorWhenIdle = hideCursorWhenIdle;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            root = new GameObject("Options");
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            root.AddComponent<GraphicRaycaster>();

            var eventGo = new GameObject("EventSystem");
            eventGo.transform.SetParent(root.transform, false);
            eventSystem = eventGo.AddComponent<EventSystem>();
            eventGo.AddComponent<InputSystemUIInputModule>();

            // Gear button.
            var gear = NewRect("Gear", root.transform);
            gear.anchorMin = gear.anchorMax = gear.pivot = Vector2.one;
            gear.anchoredPosition = new Vector2(-20f, -20f);
            gear.sizeDelta = new Vector2(44f, 44f);
            var gearImage = gear.gameObject.AddComponent<Image>();
            gearImage.sprite = GearSprite();
            gearImage.color = new Color(1f, 1f, 1f, 0.7f);
            var gearButton = gear.gameObject.AddComponent<Button>();
            gearButton.targetGraphic = gearImage;
            gearButton.onClick.AddListener(Toggle);

            // Panel.
            var panelRect = NewRect("Panel", root.transform);
            panel = panelRect.gameObject;
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = Vector2.one;
            panelRect.anchoredPosition = new Vector2(-20f, -72f);
            panel.AddComponent<Image>().color = PanelColor;

            y = Pad;
            Header("Attractors");
            IntRow("Number", 0, FlockSim.MaxAttractors, () => settings.attractorCount, v => settings.attractorCount = v);
            Row("Radius", LiveSettings.MinRadius, LiveSettings.MaxRadius, () => settings.attractorRadius, v => settings.attractorRadius = v);
            Row("Strength", LiveSettings.MinStrength, LiveSettings.MaxStrength, () => settings.attractorStrength, v => settings.attractorStrength = v);
            Row("Movement speed", LiveSettings.MinSpeed, LiveSettings.MaxSpeed, () => settings.attractorSpeed, v => settings.attractorSpeed = v);

            Header("Repellers");
            IntRow("Number", 0, FlockSim.MaxRepellers, () => settings.repellerCount, v => settings.repellerCount = v);
            Row("Radius", LiveSettings.MinRadius, LiveSettings.MaxRadius, () => settings.repellerRadius, v => settings.repellerRadius = v);
            Row("Strength", LiveSettings.MinStrength, LiveSettings.MaxStrength, () => settings.repellerStrength, v => settings.repellerStrength = v);
            Row("Movement speed", LiveSettings.MinSpeed, LiveSettings.MaxSpeed, () => settings.repellerSpeed, v => settings.repellerSpeed = v);

            Header("Breakers");
            IntRow("Number", 0, FlockSim.MaxBreakers, () => settings.breakerCount, v => settings.breakerCount = v);
            Row("Radius", LiveSettings.MinRadius, LiveSettings.MaxRadius, () => settings.breakerRadius, v => settings.breakerRadius = v);
            Row("Strength", LiveSettings.MinStrength, LiveSettings.MaxStrength, () => settings.breakerStrength, v => settings.breakerStrength = v);
            Row("Movement speed", LiveSettings.MinSpeed, LiveSettings.MaxSpeed, () => settings.breakerSpeed, v => settings.breakerSpeed = v);

            Header("Boids");
            Row("Base speed", LiveSettings.MinBoidSpeed, LiveSettings.MaxBoidSpeed, () => settings.boidSpeed, v => settings.boidSpeed = v);
            Row("Size, smallest", LiveSettings.MinBoidSize, LiveSettings.MaxBoidSize, () => settings.boidSizeMin, v => settings.boidSizeMin = v);
            Row("Size, largest", LiveSettings.MinBoidSize, LiveSettings.MaxBoidSize, () => settings.boidSizeMax, v => settings.boidSizeMax = v);

            Header("Affinity");
            Row("Same color", LiveSettings.MinAffinity, LiveSettings.MaxAffinity, () => settings.affinitySame, v => settings.affinitySame = v);
            Row("Other colors", LiveSettings.MinAffinity, LiveSettings.MaxAffinity, () => settings.affinityOther, v => settings.affinityOther = v);

            Header("Camera");
            Slider("Distance", LiveSettings.MinCameraDistance, LiveSettings.MaxCameraDistance, false, () => settings.cameraDistance, v => settings.cameraDistance = v, v => v.ToString("0.00", CultureInfo.InvariantCulture) + " x");
            Slider("Field of view", LiveSettings.MinCameraFov, LiveSettings.MaxCameraFov, false, () => settings.cameraFov, v => settings.cameraFov = v, Degrees);
            Slider("Elevation", -LiveSettings.MaxCameraElevation, LiveSettings.MaxCameraElevation, false, () => settings.cameraElevation, v => settings.cameraElevation = v, Degrees);
            Slider("Orbit", 0f, 360f, false, () => settings.cameraOrbit, v => settings.cameraOrbit = v, Degrees);

            Header("Look");
            Slider("Bloom", 0f, 1f, false, () => settings.bloom, v => settings.bloom = v, v => v.ToString("0.00", CultureInfo.InvariantCulture));

            Header("Restart");
            SeedRow();
            y += 6f;
            RestartButton();
            Note(DefaultNote);
            y += Pad;
            panelRect.sizeDelta = new Vector2(PanelWidth, y);

            panel.SetActive(OpenOnStart);
            OpenOnStart = false;
            SetShown(panel.activeSelf);
        }

        /// <summary>Call once a frame. Shows the gear for a few seconds after the mouse moves.</summary>
        public void Tick(float deltaSeconds)
        {
            Mouse mouse = Mouse.current;
            bool moved = mouse != null && (mouse.delta.ReadValue().sqrMagnitude > 0f || mouse.leftButton.isPressed);
            sinceMouseMoved = moved ? 0f : sinceMouseMoved + deltaSeconds;

            bool show = IsOpen || sinceMouseMoved < GearSeconds;
            if (show != canvas.enabled) SetShown(show);
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else panel.SetActive(true);
        }

        /// <summary>Closes the panel and saves the settings if a slider moved.</summary>
        public void Close()
        {
            panel.SetActive(false);
            SaveIfDirty();
        }

        void SaveIfDirty()
        {
            if (!dirty) return;
            dirty = false;
            settings.Save();
            RunLog.Line("settings " + JsonUtility.ToJson(settings));
        }

        void SetShown(bool show)
        {
            canvas.enabled = show;
            eventSystem.enabled = show;
            if (hideCursorWhenIdle) Cursor.visible = show;
        }

        public void Destroy()
        {
            SaveIfDirty();
            if (root != null) UnityEngine.Object.Destroy(root);
        }

        // ------------------------------------------------------------ building

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        // Places a child of the panel at the current row, measured from the top-left corner.
        RectTransform Place(string name, float x, float width, float height)
        {
            RectTransform rect = NewRect(name, panel.transform);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        Text Label(string name, string content, float x, float width, float height, int size, Color color, TextAnchor anchor)
        {
            var text = Place(name, x, width, height).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.text = content;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            return text;
        }

        void Header(string title)
        {
            Label(title, title, Pad, PanelWidth - 2f * Pad, HeaderHeight, 19, HeaderColor, TextAnchor.LowerLeft);
            y += HeaderHeight;
        }

        const string DefaultNote = "Multipliers act on what this run rolled (1.00 x = as rolled). Restart begins a new run with these settings.";

        static string Degrees(float v) => v.ToString("0", CultureInfo.InvariantCulture) + "\u00B0";

        void Note(string content)
        {
            y += 8f;
            Text text = note = Label("Note", content, Pad, PanelWidth - 2f * Pad, 40f, 13, new Color(1f, 1f, 1f, 0.5f), TextAnchor.UpperLeft);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            y += 40f;
        }

        void IntRow(string label, int min, int max, Func<int> get, Action<int> set)
        {
            Slider(label, min, max, true, () => get(), v => set(Mathf.RoundToInt(v)), v => Mathf.RoundToInt(v).ToString(CultureInfo.InvariantCulture));
        }

        void Row(string label, float min, float max, Func<float> get, Action<float> set)
        {
            Slider(label, min, max, false, get, set, v => v.ToString("0.00", CultureInfo.InvariantCulture) + " x");
        }

        void Slider(string label, float min, float max, bool whole, Func<float> get, Action<float> set, Func<float, string> format)
        {
            Label(label, label, Pad + 8f, 150f, RowHeight, 15, TextColor, TextAnchor.MiddleLeft);
            Text value = Label("Value", format(get()), PanelWidth - Pad - 64f, 64f, RowHeight, 15, TextColor, TextAnchor.MiddleRight);

            GameObject go = DefaultControls.CreateSlider(new DefaultControls.Resources());
            go.transform.SetParent(panel.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(Pad + 160f, -(y + 5f));
            rect.sizeDelta = new Vector2(PanelWidth - 2f * Pad - 160f - 72f, RowHeight - 10f);

            foreach (Image image in go.GetComponentsInChildren<Image>(true))
            {
                image.sprite = null;
                if (image.name == "Background") image.color = TrackColor;
                else if (image.name == "Fill") image.color = FillColor;
                else image.color = Color.white;
            }

            var slider = go.GetComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = whole;
            slider.SetValueWithoutNotify(get());
            slider.onValueChanged.AddListener(v =>
            {
                set(v);
                value.text = format(v);
                dirty = true;
            });

            y += RowHeight;
        }

        // Three choices for the seed of the restarted run, and a field for the third.
        void SeedRow()
        {
            var group = panel.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            if (string.IsNullOrEmpty(seedText)) seedText = currentSeed.ToString(CultureInfo.InvariantCulture);

            SeedToggle("Same seed", Pad + 8f, 94f, group, 0);
            SeedToggle("New seed", Pad + 110f, 90f, group, 1);
            enteredToggle = SeedToggle("This seed:", Pad + 206f, 92f, group, 2);

            GameObject go = DefaultControls.CreateInputField(new DefaultControls.Resources());
            go.transform.SetParent(panel.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(Pad + 300f, -(y + 1f));
            rect.sizeDelta = new Vector2(PanelWidth - 2f * Pad - 300f, RowHeight - 2f);
            var image = go.GetComponent<Image>();
            image.sprite = null;
            image.color = TrackColor;
            foreach (Text text in go.GetComponentsInChildren<Text>(true))
            {
                text.font = font;
                text.fontSize = 14;
                text.color = TextColor;
                text.alignment = TextAnchor.MiddleLeft;
                // The stock text area is shorter than one line at this row height and would clip the digits.
                text.verticalOverflow = VerticalWrapMode.Overflow;
                text.rectTransform.offsetMin = new Vector2(6f, 0f);
                text.rectTransform.offsetMax = new Vector2(-6f, 0f);
            }

            var field = go.GetComponent<InputField>();
            field.contentType = InputField.ContentType.IntegerNumber;
            field.characterLimit = 10;
            ((Text)field.placeholder).text = "";
            field.SetTextWithoutNotify(seedText);
            field.onValueChanged.AddListener(v =>
            {
                seedText = v;
                enteredToggle.isOn = true;
            });
            y += RowHeight;
        }

        Toggle SeedToggle(string label, float x, float width, ToggleGroup group, int mode)
        {
            RectTransform rect = Place(label, x, width, RowHeight);
            // An invisible graphic so a click anywhere on the label counts.
            rect.gameObject.AddComponent<Image>().color = Color.clear;

            RectTransform box = NewRect("Box", rect);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0f, 0.5f);
            box.sizeDelta = new Vector2(16f, 16f);
            var boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = TrackColor;

            RectTransform check = NewRect("Check", box);
            check.anchorMin = check.anchorMax = check.pivot = new Vector2(0.5f, 0.5f);
            check.sizeDelta = new Vector2(10f, 10f);
            var checkImage = check.gameObject.AddComponent<Image>();
            checkImage.color = FillColor;

            var text = NewRect("Label", rect).gameObject.AddComponent<Text>();
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(22f, 0f);
            text.rectTransform.offsetMax = Vector2.zero;
            text.font = font;
            text.fontSize = 14;
            text.color = TextColor;
            text.alignment = TextAnchor.MiddleLeft;
            text.text = label;
            text.raycastTarget = false;

            var toggle = rect.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImage;
            toggle.graphic = checkImage;
            toggle.isOn = seedMode == mode;
            toggle.group = group;
            toggle.onValueChanged.AddListener(on => { if (on) seedMode = mode; });
            return toggle;
        }

        void RestartButton()
        {
            RectTransform rect = Place("Restart", Pad, PanelWidth - 2f * Pad, 34f);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = TrackColor;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() =>
            {
                uint? seed = null;
                if (seedMode == 0)
                {
                    seed = currentSeed;
                }
                else if (seedMode == 2)
                {
                    if (!uint.TryParse(seedText, NumberStyles.None, CultureInfo.InvariantCulture, out uint entered))
                    {
                        note.text = "The seed must be a whole number from 0 to 4294967295.";
                        return;
                    }
                    seed = entered;
                }
                SaveIfDirty();
                restart(seed);
            });

            var text = NewRect("Text", rect).gameObject.AddComponent<Text>();
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.sizeDelta = Vector2.zero;
            text.font = font;
            text.fontSize = 15;
            text.color = TextColor;
            text.alignment = TextAnchor.MiddleCenter;
            text.text = "Restart with current";
            text.raycastTarget = false;
            y += 34f;
        }

        // An eight-tooth gear drawn into a small texture, so the project needs no icon asset.
        static Sprite GearSprite()
        {
            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float x = (px + 0.5f) / size * 2f - 1f;
                    float yy = (py + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(x * x + yy * yy);
                    float tooth = Mathf.SmoothStep(-0.25f, 0.25f, Mathf.Cos(8f * Mathf.Atan2(yy, x)));
                    float outer = Mathf.Lerp(0.68f, 0.94f, tooth);
                    float alpha = Mathf.Clamp01((outer - r) * size * 0.5f) * Mathf.Clamp01((r - 0.30f) * size * 0.5f);
                    pixels[py * size + px] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
