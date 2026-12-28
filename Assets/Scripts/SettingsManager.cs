using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class SettingsManager : MonoBehaviour
{
    public TMP_Text subtitleText;

    [Header("Welcome screen modal")]
    [Tooltip("Reformats this panel as a centered modal above the generated welcome UI.")]
    [SerializeField] private bool useWelcomeModalLayout;

    private Sprite roundedPanelSprite;
    private System.Action<bool> welcomeModalChanged;

    internal void BindWelcomeModal(System.Action<bool> onChanged)
    {
        welcomeModalChanged = onChanged;
        if (useWelcomeModalLayout) onChanged(isActiveAndEnabled);
    }

    // Official ITQAN palette: cream panel, brown type, teal controls.
    private static readonly Color DimColor = new Color(0.16f, 0.09f, 0.05f, 0.68f);
    private static readonly Color PanelColor = Hex("#F9F4EC");
    private static readonly Color TextColor = Hex("#552D18");
    private static readonly Color MutedTextColor = Hex("#7A5A47");
    private static readonly Color HeadingColor = Hex("#552D18");
    private static readonly Color LineColor = Hex("#D9C8B4");
    private static readonly Color AccentColor = Hex("#1E797B");
    private static readonly Color AccentHighlightColor = Hex("#2A8F91");

    private bool controlsWired;

    private void Awake() => WireControls();

    /// <summary>
    /// Connects the panel's sliders and toggle to ITQANSettings (saved on the
    /// device, applied in every scene). Safe to call more than once.
    /// </summary>
    private void WireControls()
    {
        Slider master = FindComponent<Slider>(transform, "MasterVolumeSlider");
        Slider patient = FindComponent<Slider>(transform, "PatientVoiceSlider");
        Toggle subtitles = FindComponent<Toggle>(transform, "SubtitlesToggle");

        if (!controlsWired)
        {
            controlsWired = true;
            if (master != null)
            {
                master.minValue = 0f; master.maxValue = 1f; master.wholeNumbers = false;
                master.onValueChanged.AddListener(value => ITQANSettings.MasterVolume = value);
            }
            if (patient != null)
            {
                patient.minValue = 0f; patient.maxValue = 1f; patient.wholeNumbers = false;
                patient.onValueChanged.AddListener(value => ITQANSettings.PatientVoice = value);
            }
            if (subtitles != null) subtitles.onValueChanged.AddListener(SetSubtitles);
        }

        // Show the saved values.
        if (master != null) master.SetValueWithoutNotify(ITQANSettings.MasterVolume);
        if (patient != null) patient.SetValueWithoutNotify(ITQANSettings.PatientVoice);
        if (subtitles != null) subtitles.SetIsOnWithoutNotify(ITQANSettings.Subtitles);
    }

    private static T FindComponent<T>(Transform root, string objectName) where T : Component
    {
        Transform target = FindDescendant(root, objectName);
        return target != null ? target.GetComponent<T>() : null;
    }

    private void OnEnable()
    {
        WireControls();
        if (!useWelcomeModalLayout)
            return;

        // The welcome UI is generated at runtime and appended last. Keep this
        // modal above it for both rendering and XR pointer input.
        transform.SetAsLastSibling();
        BuildModalLayout();
        welcomeModalChanged?.Invoke(true);
    }

    private void OnDisable()
    {
        if (useWelcomeModalLayout) welcomeModalChanged?.Invoke(false);
    }

    private void BuildModalLayout()
    {
        RectTransform overlay = transform as RectTransform;
        if (overlay == null)
            return;

        overlay.anchorMin = Vector2.zero;
        overlay.anchorMax = Vector2.one;
        overlay.pivot = new Vector2(0.5f, 0.5f);
        overlay.offsetMin = Vector2.zero;
        overlay.offsetMax = Vector2.zero;
        overlay.localScale = Vector3.one;

        Image dimmer = GetComponent<Image>();
        if (dimmer != null)
        {
            dimmer.sprite = null;
            dimmer.type = Image.Type.Simple;
            dimmer.color = DimColor;
            dimmer.raycastTarget = true;
        }

        RectTransform card = transform.Find("Settings Card") as RectTransform;
        if (card == null)
        {
            // Capture the serialized controls before adding the card, then move
            // them under it so their positions are relative to the centered card.
            Transform[] controls = new Transform[transform.childCount];
            for (int i = 0; i < controls.Length; i++)
                controls[i] = transform.GetChild(i);

            GameObject cardObject = new GameObject(
                "Settings Card", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            card = cardObject.GetComponent<RectTransform>();
            card.SetParent(transform, false);

            for (int i = 0; i < controls.Length; i++)
                controls[i].SetParent(card, false);

            roundedPanelSprite = MakeRoundedSprite(24);
            Image cardImage = cardObject.GetComponent<Image>();
            cardImage.sprite = roundedPanelSprite;
            cardImage.type = Image.Type.Sliced;
            cardImage.color = PanelColor;
            cardImage.raycastTarget = true;

            Shadow shadow = cardObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.33f, 0.18f, 0.09f, 0.32f);
            shadow.effectDistance = new Vector2(10f, -10f);

            Outline outline = cardObject.AddComponent<Outline>();
            outline.effectColor = LineColor; // warm hairline, like the other ITQAN cards
            outline.effectDistance = new Vector2(2f, -2f);

            AddAccent(card);
        }

        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.anchoredPosition = Vector2.zero;
        card.sizeDelta = new Vector2(1100f, 850f);
        card.localScale = Vector3.one;
        card.SetAsLastSibling();

        LayoutControl(card, "SettingsTitle", new Vector2(0f, 330f), new Vector2(940f, 80f));
        LayoutControl(card, "AudioHeading", new Vector2(0f, 230f), new Vector2(940f, 50f));
        LayoutControl(card, "MasterVolumeLable", new Vector2(-280f, 145f), new Vector2(350f, 52f));
        LayoutControl(card, "MasterVolumeSlider", new Vector2(205f, 145f), new Vector2(480f, 52f));
        LayoutControl(card, "PatientVoiceLable", new Vector2(-280f, 65f), new Vector2(350f, 52f));
        LayoutControl(card, "PatientVoiceSlider", new Vector2(205f, 65f), new Vector2(480f, 52f));
        LayoutControl(card, "SimulationHeading", new Vector2(0f, -45f), new Vector2(940f, 50f));
        LayoutControl(card, "SubtitlesToggle", new Vector2(0f, -135f), new Vector2(600f, 60f));
        LayoutControl(card, "BackButton", new Vector2(0f, -315f), new Vector2(340f, 76f));

        StyleText(card, "SettingsTitle", 52f, TextColor);
        StyleText(card, "AudioHeading", 29f, HeadingColor);
        StyleText(card, "MasterVolumeLable", 26f, TextColor);
        StyleText(card, "PatientVoiceLable", 26f, TextColor);
        StyleText(card, "SimulationHeading", 29f, HeadingColor);
        StyleText(card, "Back", 27f, Color.white);

        ConfigureSlider(card, "MasterVolumeSlider");
        ConfigureSlider(card, "PatientVoiceSlider");
        ConfigureToggle(card);
        ConfigureBackButton(card);
    }

    private static void LayoutControl(Transform root, string objectName, Vector2 position, Vector2 size)
    {
        RectTransform rect = FindDescendant(root, objectName) as RectTransform;
        if (rect == null)
            return;

        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one;
    }

    private static void StyleText(Transform root, string objectName, float fontSize, Color color)
    {
        Transform target = FindDescendant(root, objectName);
        TMP_Text text = target != null ? target.GetComponent<TMP_Text>() : null;
        if (text == null)
            return;

        TMP_FontAsset poppins = ITQANUiKit.Poppins(fontSize >= 27f);
        if (poppins != null) text.font = poppins;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
    }

    private static void ConfigureSlider(Transform root, string objectName)
    {
        Transform target = FindDescendant(root, objectName);
        Slider slider = target != null ? target.GetComponent<Slider>() : null;
        if (slider == null)
            return;

        if (slider.fillRect != null)
        {
            Image fill = slider.fillRect.GetComponent<Image>();
            if (fill != null)
                fill.color = AccentColor;
        }

        if (slider.handleRect != null)
        {
            Image handle = slider.handleRect.GetComponent<Image>();
            if (handle != null)
                handle.color = AccentHighlightColor;
        }

        Transform backgroundTransform = target.Find("Background");
        Image background = backgroundTransform != null ? backgroundTransform.GetComponent<Image>() : null;
        if (background != null)
            background.color = new Color(MutedTextColor.r, MutedTextColor.g, MutedTextColor.b, 0.34f);
    }

    private static void ConfigureToggle(Transform root)
    {
        Transform target = FindDescendant(root, "SubtitlesToggle");
        if (target == null)
            return;

        Transform background = target.Find("Background");
        RectTransform backgroundRect = background as RectTransform;
        if (backgroundRect != null)
        {
            backgroundRect.anchorMin = backgroundRect.anchorMax = backgroundRect.pivot = new Vector2(0.5f, 0.5f);
            backgroundRect.anchoredPosition = new Vector2(-245f, 0f);
            backgroundRect.sizeDelta = new Vector2(48f, 48f);
        }

        Image backgroundImage = background != null ? background.GetComponent<Image>() : null;
        if (backgroundImage != null)
            backgroundImage.color = new Color(1f, 0.98f, 0.94f, 1f);

        Transform checkmark = background != null ? background.Find("Checkmark") : null;
        Image checkmarkImage = checkmark != null ? checkmark.GetComponent<Image>() : null;
        if (checkmarkImage != null)
            checkmarkImage.color = AccentColor;

        Transform labelTransform = target.Find("Label");
        RectTransform labelRect = labelTransform as RectTransform;
        if (labelRect != null)
        {
            labelRect.anchorMin = labelRect.anchorMax = labelRect.pivot = new Vector2(0.5f, 0.5f);
            labelRect.anchoredPosition = new Vector2(45f, 0f);
            labelRect.sizeDelta = new Vector2(500f, 60f);
        }

        Text legacyLabel = labelTransform != null ? labelTransform.GetComponent<Text>() : null;
        if (legacyLabel != null)
        {
            Font poppins = ITQANUiKit.PoppinsSource(false);
            if (poppins != null) legacyLabel.font = poppins;
            legacyLabel.text = "SUBTITLES";
            legacyLabel.fontSize = 26;
            legacyLabel.alignment = TextAnchor.MiddleLeft;
            legacyLabel.color = TextColor;
        }
    }

    private void ConfigureBackButton(Transform root)
    {
        Transform target = FindDescendant(root, "BackButton");
        if (target == null)
            return;

        Image image = target.GetComponent<Image>();
        if (image != null)
        {
            image.sprite = roundedPanelSprite;
            image.type = Image.Type.Sliced;
            image.color = AccentColor;
        }

        Button button = target.GetComponent<Button>();
        if (button != null)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.selectedColor = Color.white;
            colors.fadeDuration = 0.12f;
            button.colors = colors;
        }
    }

    private static void AddAccent(RectTransform card)
    {
        GameObject accentObject = new GameObject(
            "Settings Accent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform accent = accentObject.GetComponent<RectTransform>();
        accent.SetParent(card, false);
        accent.anchorMin = accent.anchorMax = accent.pivot = new Vector2(0.5f, 0.5f);
        accent.anchoredPosition = new Vector2(0f, 282f);
        accent.sizeDelta = new Vector2(380f, 4f);
        Image accentImage = accentObject.GetComponent<Image>();
        accentImage.color = AccentColor;
        accentImage.raycastTarget = false;
        accent.SetAsFirstSibling();
    }

    private static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform result = FindDescendant(root.GetChild(i), objectName);
            if (result != null)
                return result;
        }

        return null;
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color color);
        return color;
    }

    private static Sprite MakeRoundedSprite(int radius)
    {
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            name = "Settings Rounded Panel"
        };

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x - 0.5f, 0f, x - (size - radius) + 0.5f);
                float dy = Mathf.Max(radius - y - 0.5f, 0f, y - (size - radius) + 0.5f);
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = 1f - Mathf.SmoothStep(radius - 0.5f, radius + 0.5f, distance);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(
            texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }

    public void SetSubtitles(bool isEnabled)
    {
        ITQANSettings.Subtitles = isEnabled;
        if (subtitleText != null)
            subtitleText.enabled = isEnabled;
    }

    public void CloseSettings()
    {
        gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (roundedPanelSprite != null)
        {
            Destroy(roundedPanelSprite.texture);
            Destroy(roundedPanelSprite);
        }
    }
}
