using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Small card that floats beside the current examination target and says what to
/// do there, how far along it is, and what was found. Display only: it never
/// starts, completes or scores an examination.
/// </summary>
internal sealed class OSCEExaminationHint
{
    private const float Width = 440f, Height = 168f, BarWidth = 392f;
    private const float MetresWide = 0.30f;

    private readonly GameObject root;
    private readonly TextMeshProUGUI title, body;
    private readonly Image barTrack, barFill;

    public OSCEExaminationHint()
    {
        root = new GameObject("Examination Hint", typeof(RectTransform), typeof(Canvas));
        var rect = (RectTransform)root.transform;
        rect.sizeDelta = new Vector2(Width, Height);
        rect.localScale = Vector3.one * (MetresWide / Width);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 90;

        ITQANUiKit.Panel("Border", rect, new Vector2(Width + 4f, Height + 4f), Vector2.zero, ITQANUiKit.Line, ITQANUiKit.Card);
        ITQANUiKit.Panel("Card", rect, new Vector2(Width, Height), Vector2.zero, ITQANUiKit.Surface, ITQANUiKit.Card);
        title = ITQANUiKit.Text("Title", rect, string.Empty, ITQANUiKit.Poppins(true), 30f, ITQANUiKit.Ink,
            new Vector2(0f, 46f), new Vector2(BarWidth, 48f), TextAlignmentOptions.Center);
        title.enableAutoSizing = true;
        title.fontSizeMin = 18f;
        title.fontSizeMax = 30f;
        body = ITQANUiKit.Text("Body", rect, string.Empty, ITQANUiKit.Poppins(false), 22f, ITQANUiKit.InkSoft,
            new Vector2(0f, -8f), new Vector2(BarWidth, 62f), TextAlignmentOptions.Center);
        body.enableAutoSizing = true;
        body.fontSizeMin = 14f;
        body.fontSizeMax = 22f;
        barTrack = ITQANUiKit.Panel("Track", rect, new Vector2(BarWidth, 14f), new Vector2(0f, -58f), ITQANUiKit.Line, ITQANUiKit.Chip);
        barFill = ITQANUiKit.Panel("Fill", rect, new Vector2(0f, 14f), new Vector2(-BarWidth * 0.5f, -58f), ITQANUiKit.Accent, ITQANUiKit.Chip);
        barFill.rectTransform.pivot = new Vector2(0f, 0.5f);
        barTrack.pixelsPerUnitMultiplier = barFill.pixelsPerUnitMultiplier = 2f;
        root.SetActive(false);
    }

    public void ShowStep(Vector3 target, string action, string how, float progress)
    {
        Present(target, action, how, ITQANUiKit.Ink);
        barTrack.gameObject.SetActive(true);
        barFill.gameObject.SetActive(progress > 0.01f);
        barFill.rectTransform.sizeDelta = new Vector2(Mathf.Max(14f, BarWidth * Mathf.Clamp01(progress)), 14f);
    }

    public void ShowResult(Vector3 target, string heading, string finding)
    {
        Present(target, heading, finding, ITQANUiKit.Sage);
        barTrack.gameObject.SetActive(false);
        barFill.gameObject.SetActive(false);
    }

    private void Present(Vector3 target, string heading, string text, Color headingColor)
    {
        if (root == null) return;
        if (!root.activeSelf) root.SetActive(true);
        if (title.text != heading) title.text = heading;
        if (body.text != text) body.text = text;
        title.color = headingColor;

        Camera viewer = Camera.main;
        Vector3 position = target + Vector3.up * 0.13f;
        if (viewer != null)
        {
            Vector3 towardViewer = viewer.transform.position - position;
            if (towardViewer.sqrMagnitude > 0.01f)
            {
                position += towardViewer.normalized * 0.05f;
                root.transform.rotation = Quaternion.LookRotation(position - viewer.transform.position, Vector3.up);
            }
        }
        root.transform.position = position;
    }

    public void Hide()
    {
        if (root != null && root.activeSelf) root.SetActive(false);
    }

    public void Dispose()
    {
        if (root != null) Object.Destroy(root);
    }
}
