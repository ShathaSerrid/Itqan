using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>Lets a tool stay where it is after release (e.g. the oximeter clipped on a finger).</summary>
public interface IOSCEHoldInPlace
{
    bool HoldInPlace { get; }
}

/// <summary>
/// When the student lets go of a tool, it glides back to where it started
/// (the bedside table, the ECG cart) instead of dropping on the floor.
/// Its home is captured whenever it is enabled, so code that moves a hidden tool
/// (e.g. the desktop bedside view) sets a new home automatically.
/// </summary>
[DisallowMultipleComponent]
public sealed class OSCEReturnToHome : MonoBehaviour
{
    [Tooltip("Pause after release before the tool returns, in seconds.")]
    [SerializeField, Min(0f)] private float delay = 0.35f;
    [Tooltip("How long the glide home takes, in seconds.")]
    [SerializeField, Min(0.05f)] private float duration = 0.45f;
    [Tooltip("Also return a tool that was knocked or fell while nobody held it.")]
    [SerializeField] private bool returnIfDisplaced = true;

    private XRBaseInteractable grab;
    private OSCEEquipmentDesktopGrab desktopGrab;
    private Rigidbody body;
    private IOSCEHoldInPlace holdInPlace;

    private Vector3 homePosition;
    private Quaternion homeRotation;
    private bool wasHeld;
    private float releasedAt = -1f;
    private float displacedSince = -1f;
    private bool returning;
    private float returnStarted;
    private Vector3 startPosition;
    private Quaternion startRotation;
    private bool restoreKinematic;

    public bool IsReturning => returning;

    private void Awake()
    {
        grab = GetComponent<XRBaseInteractable>();
        desktopGrab = GetComponent<OSCEEquipmentDesktopGrab>();
        body = GetComponent<Rigidbody>();
        holdInPlace = GetComponent<IOSCEHoldInPlace>() ??
                      GetComponentInChildren<IOSCEHoldInPlace>(true);
    }

    private void OnEnable() => SetHomeToCurrent();

    /// <summary>Makes the current pose the place this tool returns to.</summary>
    public void SetHomeToCurrent()
    {
        homePosition = transform.position;
        homeRotation = transform.rotation;
        returning = false;
        releasedAt = -1f;
        displacedSince = -1f;
        wasHeld = IsHeld();
    }

    private bool IsHeld() => (grab != null && grab.isSelected) || (desktopGrab != null && desktopGrab.IsDragging);

    private bool IsHome() =>
        (transform.position - homePosition).sqrMagnitude < 0.0004f &&
        Quaternion.Angle(transform.rotation, homeRotation) < 2f;

    private void Update()
    {
        bool held = IsHeld();
        if (held)
        {
            if (returning) StopReturn();
            wasHeld = true;
            releasedAt = -1f;
            displacedSince = -1f;
            return;
        }

        if (wasHeld)
        {
            wasHeld = false;
            releasedAt = Time.time;
        }

        if (returning)
        {
            float t = Mathf.Clamp01((Time.time - returnStarted) / duration);
            float eased = t * t * (3f - 2f * t);
            Vector3 position = Vector3.Lerp(startPosition, homePosition, eased);
            Quaternion rotation = Quaternion.Slerp(startRotation, homeRotation, eased);
            if (body != null) { body.position = position; body.rotation = rotation; }
            transform.SetPositionAndRotation(position, rotation);
            if (t >= 1f) StopReturn();
            return;
        }

        bool keep = holdInPlace != null && holdInPlace.HoldInPlace;
        if (keep || IsHome())
        {
            releasedAt = -1f;
            displacedSince = -1f;
            return;
        }

        if (releasedAt >= 0f && Time.time - releasedAt >= delay)
        {
            BeginReturn();
            return;
        }

        if (returnIfDisplaced && releasedAt < 0f)
        {
            if (displacedSince < 0f) displacedSince = Time.time;
            else if (Time.time - displacedSince > 1.5f) BeginReturn();
        }
    }

    private void BeginReturn()
    {
        returning = true;
        returnStarted = Time.time;
        startPosition = transform.position;
        startRotation = transform.rotation;
        releasedAt = -1f;
        displacedSince = -1f;
        if (body != null)
        {
            restoreKinematic = body.isKinematic;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
        }
    }

    private void StopReturn()
    {
        returning = false;
        if (body == null) return;
        body.isKinematic = restoreKinematic;
        if (!body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
    }
}
