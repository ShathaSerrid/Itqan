using TMPro;
using UnityEngine;

/// <summary>
/// Labelled slots drawn flat on the bedside table, one per tool, so each tool has
/// its own clear place. Lies in this GameObject's XY plane, facing down its forward
/// axis (set forward = down and up = away from the student). Visible in edit mode.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class OSCEToolSlots : MonoBehaviour
{
    private const string GeneratedName = "Tool Slots (generated)";

    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private string[] labels = { "STETHOSCOPE", "PULSE OXIMETER", "THERMOMETER" };
    [Tooltip("Distance between slot centres, in metres.")]
    [SerializeField, Min(0.05f)] private float pitch = 0.25f;
    [Tooltip("Slot depth (front to back), in metres.")]
    [SerializeField, Min(0.05f)] private float depth = 0.32f;

    public float Pitch => pitch;
    public float Depth => depth;
    public int Count => labels.Length;

    /// <summary>Same style and slot size as another slot set, with its own labels.</summary>
    public void ConfigureLabels(OSCEToolSlots style, params string[] slotLabels)
    {
        font = style.font;
        pitch = style.pitch;
        depth = style.depth;
        labels = slotLabels;
    }

    /// <summary>World position of a slot's centre.</summary>
    public Vector3 SlotCenter(int index) =>
        transform.position + transform.right * ((index - (labels.Length - 1) * 0.5f) * pitch);

    public void Configure(TMP_FontAsset uiFont, float slotPitch, float slotDepth)
    {
        font = uiFont;
        pitch = slotPitch;
        depth = slotDepth;
        Build();
    }

    private void OnEnable()
    {
#if UNITY_EDITOR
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

    [ContextMenu("Rebuild Slots")]
    public void Build()
    {
        Clear();
        const float unitsPerMetre = 1000f;
        float width = labels.Length * pitch * unitsPerMetre;
        float height = depth * unitsPerMetre;

        var root = new GameObject(GeneratedName, typeof(RectTransform), typeof(Canvas));
        root.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        root.layer = gameObject.layer;
        var rect = (RectTransform)root.transform;
        rect.SetParent(transform, false);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one / unitsPerMetre;
        root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;

        for (int i = 0; i < labels.Length; i++)
        {
            float x = (i - (labels.Length - 1) * 0.5f) * pitch * unitsPerMetre;
            Vector2 size = new Vector2(pitch * unitsPerMetre - 18f, height);
            ITQANUiKit.Panel(labels[i] + " Slot Border", rect, size + new Vector2(4f, 4f), new Vector2(x, 0f), ITQANUiKit.Line, ITQANUiKit.Chip);
            ITQANUiKit.Panel(labels[i] + " Slot", rect, size, new Vector2(x, 0f), ITQANUiKit.Sand, ITQANUiKit.Chip);
            // Label along the front edge (nearest the student).
            ITQANUiKit.Panel(labels[i] + " Tag", rect, new Vector2(size.x - 24f, 34f), new Vector2(x, -height * 0.5f + 28f),
                ITQANUiKit.BrandTint, ITQANUiKit.Pill);
            ITQANUiKit.Text(labels[i] + " Label", rect, labels[i], font, 15f, ITQANUiKit.Brand,
                new Vector2(x, -height * 0.5f + 28f), new Vector2(size.x - 30f, 34f), TextAlignmentOptions.Center, FontStyles.Bold);
        }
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
