using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Hover, press and release feedback for ITQAN world-space buttons. The XR UI
/// Input Module sends the same pointer events as a mouse, so controller rays
/// and the desktop cursor share one behaviour. Scale changes are eased and
/// interruptible (hover ~150 ms, press ~120 ms); a deliberate click adds a
/// short haptic pulse on the pressing controller and a quiet tap sound.
/// The click itself is handled by the Button and is never delayed.
/// </summary>
[DisallowMultipleComponent]
public sealed class ITQANUIButtonFeedback : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    [SerializeField] private float hoverScale = 1.03f;
    [SerializeField] private float pressScale = 0.965f;
    [SerializeField] private float hoverSeconds = 0.15f;
    [SerializeField] private float pressSeconds = 0.12f;
    [Tooltip("Haptic strength for a deliberate click.")]
    [SerializeField] private ITQANFeedback.Strength clickStrength = ITQANFeedback.Strength.Tap;

    private Selectable selectable;
    private Vector3 baseScale = Vector3.one;
    private bool hovered;
    private bool pressed;
    private float current = 1f;

    private void Awake()
    {
        selectable = GetComponent<Selectable>();
        baseScale = transform.localScale;
    }

    private void OnDisable()
    {
        hovered = false;
        pressed = false;
        current = 1f;
        transform.localScale = baseScale;
    }

    private void Update()
    {
        bool interactable = selectable == null || selectable.IsInteractable();
        float target = !interactable ? 1f : pressed ? pressScale : hovered ? hoverScale : 1f;
        if (Mathf.Approximately(current, target)) return;
        if (ITQANFeedback.ReducedMotion)
        {
            current = target;
        }
        else
        {
            // Exponential approach reaching ~95% within the state's duration.
            float seconds = pressed ? pressSeconds : hoverSeconds;
            current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime / seconds));
            if (Mathf.Abs(current - target) < 0.0005f) current = target;
        }
        transform.localScale = baseScale * current;
    }

    public void OnPointerEnter(PointerEventData eventData) => hovered = true;
    public void OnPointerExit(PointerEventData eventData) { hovered = false; pressed = false; }
    public void OnPointerDown(PointerEventData eventData) => pressed = true;
    public void OnPointerUp(PointerEventData eventData) => pressed = false;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (selectable != null && !selectable.IsInteractable()) return;
        ITQANFeedback.Pulse(eventData, clickStrength);
        ITQANFeedback.PlayTap();
    }

    /// <summary>Lets generated UI choose a stronger pulse for primary actions.</summary>
    public void SetClickStrength(ITQANFeedback.Strength strength) => clickStrength = strength;
}
