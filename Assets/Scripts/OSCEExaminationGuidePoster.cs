using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Physical examination guide beside the bedside table, styled like the ITQAN
/// station screens. The steps scroll: drag the list or the teal slider with
/// the controller ray. The panel faces this GameObject's forward (blue) axis.
/// Visible in edit mode so it can be positioned in the Scene view.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class OSCEExaminationGuidePoster : MonoBehaviour
{
    private const string GeneratedName = "Examination Guide (generated)";

    [SerializeField] private TMP_FontAsset poppinsRegular;
    [SerializeField] private TMP_FontAsset poppinsSemiBold;
    [SerializeField] private string eyebrow = "OSCE STATION";
    [SerializeField] private string title = "Physical Examination";
    [SerializeField] private string subtitle = "Point at a tool and squeeze the grip to grab it. It goes back to the table when you let go.";
    [SerializeField] private string footer = "Before you start, wash your hands, introduce yourself and ask for consent.";
    [Tooltip("Picture of the tool for each step, in order. Filled in by ITQAN > Set Up Bedside Examination Station.")]
    [SerializeField] private Sprite[] toolIcons = new Sprite[5];
    [Tooltip("Panel width in metres.")]
    [SerializeField, Min(0.2f)] private float widthMetres = 0.7f;

    private static readonly (string exam, string tool, string how)[] Steps =
    {
        ("Vital signs", "Pulse oximeter", "Grab the pulse oximeter and clip it onto the patient's index finger. Read SpO<sub>2</sub> and pulse."),
        ("Heart", "Stethoscope", "Grab the stethoscope and hold it over the heart. Listen for S1 and S2."),
        ("Lungs", "Stethoscope", "Grab the stethoscope and listen over the left lung and the right lung."),
        ("Temperature", "Thermometer", "Grab the thermometer and aim it at the forehead from close range."),
        ("12-lead ECG", "ECG cart leads", "Ask the patient to lie down. Grab each coloured lead from the ECG cart and place it on the ring of the same colour."),
        ("Blood pressure", "Pressure cuff", "Grab the cuff and hold it still on the ring on the patient's left upper arm until the reading appears."),
    };

    private const float Width = 760f;
    private const float Height = 620f;
    private const float HeaderHeight = 176f;
    private const float RowHeight = 150f;
    private const float RowGap = 14f;
    private const float ScrollbarWidth = 34f;

    private void OnEnable()
    {
#if UNITY_EDITOR
        // Do not rebuild while the editor is switching into Play mode; Play mode builds it fresh.
        if (!Application.isPlaying && UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
#endif
        Build();
    }

    private void OnDisable()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying && UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
#endif
        Clear();
    }

#if UNITY_EDITOR
    // Redraw when a value is changed in the Inspector.
    private void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null && isActiveAndEnabled && !UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) Build();
        };
    }
#endif

    [ContextMenu("Rebuild Poster")]
    public void Build()
    {
        Clear();

        var root = new GameObject(GeneratedName, typeof(RectTransform), typeof(Canvas));
        root.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        root.layer = gameObject.layer;
        var rect = (RectTransform)root.transform;
        rect.SetParent(transform, false);
        rect.sizeDelta = new Vector2(Width, Height);
        rect.localScale = Vector3.one * (widthMetres / Width);
        rect.localRotation = Quaternion.Euler(0f, 180f, 0f); // readable from the room side
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        if (Application.isPlaying)
        {
            canvas.worldCamera = Camera.main;
            root.AddComponent<GraphicRaycaster>().enabled = !UnityEngine.XR.XRSettings.isDeviceActive;
            root.AddComponent<TrackedDeviceGraphicRaycaster>();
        }

        ITQANUiKit.CardPanel("Poster", rect, new Vector2(Width - 48f, Height - 48f), Vector2.zero, ITQANUiKit.Surface);

        float inner = Width - 120f;
        float top = Height * 0.5f - 24f;
        ITQANUiKit.Text("Eyebrow", rect, eyebrow, poppinsSemiBold, 16f, ITQANUiKit.InkSoft,
            new Vector2(0f, top - 44f), new Vector2(inner, 24f), TextAlignmentOptions.Left, FontStyles.Bold);
        ITQANUiKit.Text("Title", rect, title, poppinsSemiBold, 42f, ITQANUiKit.Ink,
            new Vector2(0f, top - 86f), new Vector2(inner, 54f), TextAlignmentOptions.Left);
        ITQANUiKit.Text("Subtitle", rect, subtitle, poppinsRegular, 19f, ITQANUiKit.InkSoft,
            new Vector2(0f, top - 140f), new Vector2(inner, 50f), TextAlignmentOptions.TopLeft);

        // ---- Scroll view: list on the left, slider on the right
        float viewHeight = Height - 48f - HeaderHeight - 30f;
        float viewWidth = inner - ScrollbarWidth - 14f;
        float viewCenterY = top - HeaderHeight - viewHeight * 0.5f;
        float viewCenterX = -inner * 0.5f + viewWidth * 0.5f;

        var scrollObject = ITQANUiKit.NewUiObject("Steps Scroll View", rect, new Vector2(viewWidth, viewHeight),
            new Vector2(viewCenterX, viewCenterY), typeof(ScrollRect));
        var viewport = ITQANUiKit.Panel("Viewport", scrollObject.transform, new Vector2(viewWidth, viewHeight),
            Vector2.zero, new Color(1f, 1f, 1f, 0f), null);
        viewport.raycastTarget = true; // catches the controller ray so the list can be dragged
        viewport.gameObject.AddComponent<RectMask2D>();

        float contentHeight = Steps.Length * (RowHeight + RowGap) + 96f;
        var content = (RectTransform)ITQANUiKit.NewUiObject("Content", viewport.transform,
            new Vector2(0f, contentHeight), Vector2.zero).transform;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, contentHeight);

        float y = -RowHeight * 0.5f;
        for (int i = 0; i < Steps.Length; i++)
        {
            BuildRow(content, i, viewWidth, y);
            y -= RowHeight + RowGap;
        }
        float footerY = y + RowHeight * 0.5f - 44f;
        TopAnchor(ITQANUiKit.Panel("Footer", content, new Vector2(viewWidth, 76f), new Vector2(0f, footerY),
            ITQANUiKit.SageTint, ITQANUiKit.Chip).rectTransform);
        TopAnchor(ITQANUiKit.Text("Footer Text", content, footer, poppinsRegular, 18f, ITQANUiKit.Sage,
            new Vector2(0f, footerY), new Vector2(viewWidth - 40f, 66f), TextAlignmentOptions.Center).rectTransform);

        // Slider (scrollbar), wide enough to grab with a controller ray.
        float barX = inner * 0.5f - ScrollbarWidth * 0.5f;
        var track = ITQANUiKit.Panel("Slider Track", rect, new Vector2(ScrollbarWidth, viewHeight), new Vector2(barX, viewCenterY),
            ITQANUiKit.Sand, ITQANUiKit.Pill);
        track.raycastTarget = true;
        var slideArea = (RectTransform)ITQANUiKit.NewUiObject("Sliding Area", track.transform, Vector2.zero, Vector2.zero).transform;
        slideArea.anchorMin = Vector2.zero;
        slideArea.anchorMax = Vector2.one;
        slideArea.sizeDelta = new Vector2(-6f, -6f);
        var handle = ITQANUiKit.Panel("Slider Handle", slideArea, Vector2.zero, Vector2.zero, ITQANUiKit.Accent, ITQANUiKit.Pill);
        handle.raycastTarget = true;
        var scrollbar = track.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handle.rectTransform;
        scrollbar.targetGraphic = handle;

        var scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewport.rectTransform;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        scroll.verticalNormalizedPosition = 1f;
    }

    private void BuildRow(RectTransform content, int i, float width, float y)
    {
        var step = Steps[i];
        TopAnchor(ITQANUiKit.Panel(step.exam + " Border", content, new Vector2(width, RowHeight + 2f), new Vector2(0f, y),
            ITQANUiKit.Line, ITQANUiKit.Chip).rectTransform);
        var row = ITQANUiKit.Panel(step.exam, content, new Vector2(width - 2f, RowHeight), new Vector2(0f, y),
            ITQANUiKit.SurfaceRaised, ITQANUiKit.Chip).rectTransform;
        TopAnchor(row);

        float left = -width * 0.5f;
        const float tile = 124f;
        Vector2 tilePos = new Vector2(left + 13f + tile * 0.5f, 0f);
        Sprite icon = toolIcons != null && i < toolIcons.Length ? toolIcons[i] : null;
        if (icon != null)
        {
            ITQANUiKit.Panel("Tool Picture Border", row, new Vector2(tile + 2f, tile + 2f), tilePos, ITQANUiKit.Line, ITQANUiKit.Chip);
            ITQANUiKit.Panel("Tool Picture Tile", row, new Vector2(tile, tile), tilePos, ITQANUiKit.Sand, ITQANUiKit.Chip);
            var picture = ITQANUiKit.Panel("Tool Picture", row, new Vector2(tile - 10f, tile - 10f), tilePos, Color.white, null);
            picture.sprite = icon;
            picture.preserveAspect = true;
        }
        Vector2 badgePos = icon != null ? tilePos + new Vector2(-tile * 0.5f + 6f, tile * 0.5f - 6f) : tilePos;
        float badge = icon != null ? 32f : 46f;
        ITQANUiKit.Panel("Number", row, new Vector2(badge, badge), badgePos, ITQANUiKit.BrandTint, ITQANUiKit.Pill);
        ITQANUiKit.Text("Number Label", row, (i + 1).ToString(), poppinsSemiBold, icon != null ? 16f : 21f, ITQANUiKit.Brand,
            badgePos, new Vector2(badge, badge), TextAlignmentOptions.Center);

        float textLeft = left + 13f + tile + 18f;
        float textWidth = width * 0.5f - 16f - textLeft;
        float textX = textLeft + textWidth * 0.5f;
        ITQANUiKit.Text("Exam", row, step.exam, poppinsSemiBold, 26f, ITQANUiKit.Ink,
            new Vector2(textX, 44f), new Vector2(textWidth, 36f), TextAlignmentOptions.Left);
        ITQANUiKit.Text("How", row, step.how, poppinsRegular, 19f, ITQANUiKit.InkSoft,
            new Vector2(textX, -14f), new Vector2(textWidth, 84f), TextAlignmentOptions.TopLeft);

        const float tagWidth = 168f;
        float tagX = width * 0.5f - 14f - tagWidth * 0.5f;
        ITQANUiKit.Panel("Tool Tag", row, new Vector2(tagWidth, 30f), new Vector2(tagX, 46f), ITQANUiKit.BrandTint, ITQANUiKit.Pill);
        ITQANUiKit.Text("Tool", row, step.tool.ToUpperInvariant(), poppinsSemiBold, 12f, ITQANUiKit.InkSoft,
            new Vector2(tagX, 46f), new Vector2(tagWidth, 30f), TextAlignmentOptions.Center, FontStyles.Bold);
    }

    /// <summary>Anchors a content item to the top centre; its y becomes the offset from the top.</summary>
    private static void TopAnchor(RectTransform item)
    {
        Vector2 position = item.anchoredPosition;
        item.anchorMin = item.anchorMax = new Vector2(0.5f, 1f);
        item.anchoredPosition = position;
    }

    private void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            GameObject child = transform.GetChild(i).gameObject;
            if (child.name != GeneratedName) continue;
            if (Application.isPlaying) Destroy(child);
            else DestroyImmediate(child);
        }
    }
}
