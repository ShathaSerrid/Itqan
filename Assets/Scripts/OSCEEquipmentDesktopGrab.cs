using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Mouse drag fallback for testing the XR grab object in the desktop Game view.</summary>
[RequireComponent(typeof(Collider), typeof(Rigidbody))]
public class OSCEEquipmentDesktopGrab : MonoBehaviour
{
    [SerializeField] private bool allowDepthAdjustment;

    private Rigidbody body;
    private Camera activeCamera;
    private Plane dragPlane;
    private Vector3 grabOffset;
    private bool isDragging;
    private bool clickCarryActive;
    private bool movedWhilePressed;
    private Vector2 pressPosition;
    private bool wasKinematic;

    public Vector2 LastReleaseScreenPosition { get; private set; }
    public float LastReleaseTime { get; private set; } = -100f;
    private Ray lastReleaseRay;
    private bool hasLastReleaseRay;

    /// <summary>True while the desktop mouse fallback is holding the device.</summary>
    public bool IsDragging => isDragging;

    protected void Awake() => body = GetComponent<Rigidbody>();

    protected void Update()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || UnityEngine.XR.XRSettings.isDeviceActive) return;

        if (clickCarryActive)
        {
            AdjustDepth(mouse);
            DragTo(mouse.position.ReadValue());
            if (mouse.leftButton.wasPressedThisFrame)
            {
                RecordRelease(mouse);
                clickCarryActive = false;
                EndDrag();
            }
            return;
        }

        if (mouse.leftButton.wasPressedThisFrame)
        {
            pressPosition = mouse.position.ReadValue();
            movedWhilePressed = false;
            TryBeginDrag(mouse.position.ReadValue());
        }

        if (isDragging && mouse.leftButton.isPressed)
        {
            movedWhilePressed |= Vector2.Distance(
                pressPosition, mouse.position.ReadValue()) > 3f;
            AdjustDepth(mouse);
            DragTo(mouse.position.ReadValue());
        }

        if (isDragging && mouse.leftButton.wasReleasedThisFrame)
        {
            DragTo(mouse.position.ReadValue());
            if (movedWhilePressed)
            {
                RecordRelease(mouse);
                EndDrag();
            }
            else
                clickCarryActive = true;
        }
    }

    /// <summary>
    /// True immediately after a desktop drop over a visible world target. This
    /// lets a device resolve depth to the authored anatomical target before its
    /// return-to-home behaviour starts.
    /// </summary>
    public bool WasReleasedNear(Camera camera, Vector3 worldTarget,
        float maxPixels, float maxAgeSeconds = 0.6f)
    {
        if (camera == null || Time.time - LastReleaseTime > maxAgeSeconds)
            return false;

        // In an Editor Game view rendered at a scale (for example Full HD at
        // 0.67x), InputSystem mouse pixels and Camera.WorldToScreenPoint pixels
        // can be in different coordinate spaces. The ray used by the actual
        // drag remains authoritative in both Editor and player builds.
        if (hasLastReleaseRay)
        {
            Vector3 toTarget = worldTarget - lastReleaseRay.origin;
            float depth = Vector3.Dot(toTarget, lastReleaseRay.direction);
            if (depth > 0f)
            {
                Vector3 closestPoint = lastReleaseRay.GetPoint(depth);
                float worldPerPixel = 2f * depth *
                    Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) /
                    Mathf.Max(1f, camera.pixelHeight);
                if (Vector3.Distance(closestPoint, worldTarget) <= maxPixels * worldPerPixel)
                    return true;
            }
        }

        Vector3 targetScreen = camera.WorldToScreenPoint(worldTarget);
        return targetScreen.z > 0f &&
               Vector2.Distance(LastReleaseScreenPosition, targetScreen) <= maxPixels;
    }

    private void RecordRelease(Mouse mouse)
    {
        LastReleaseScreenPosition = mouse.position.ReadValue();
        LastReleaseTime = Time.time;
        Camera camera = activeCamera != null ? activeCamera : Camera.main;
        hasLastReleaseRay = camera != null;
        if (hasLastReleaseRay)
            lastReleaseRay = camera.ScreenPointToRay(LastReleaseScreenPosition);
    }

    private void TryBeginDrag(Vector2 screenPosition)
    {
        activeCamera = Camera.main;
        if (activeCamera == null) return;

        Ray ray = activeCamera.ScreenPointToRay(screenPosition);
        // Tool contact sensors (notably the stethoscope chest piece) are trigger
        // colliders. Accept them when they belong to this rigidbody so desktop
        // users can grab the same visible part that a Quest controller grabs.
        if (!Physics.Raycast(ray, out RaycastHit hit, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide) ||
            hit.collider.attachedRigidbody != body)
            return;

        dragPlane = new Plane(-activeCamera.transform.forward, transform.position);
        if (!dragPlane.Raycast(ray, out float enter)) return;

        grabOffset = transform.position - ray.GetPoint(enter);
        wasKinematic = body.isKinematic;
        body.isKinematic = true;
        isDragging = true;
    }

    private void DragTo(Vector2 screenPosition)
    {
        if (activeCamera == null) return;
        Ray ray = activeCamera.ScreenPointToRay(screenPosition);
        if (dragPlane.Raycast(ray, out float enter))
            body.position = ray.GetPoint(enter) + grabOffset;
    }

    private void AdjustDepth(Mouse mouse)
    {
        if (!allowDepthAdjustment || activeCamera == null)
            return;
        float scroll = mouse.scroll.ReadValue().y;
        if (scroll != 0f)
            dragPlane.Translate(activeCamera.transform.forward *
                                (Mathf.Sign(scroll) * 0.02f));
    }

    protected void OnDisable()
    {
        clickCarryActive = false;
        if (isDragging) EndDrag();
    }

    private void EndDrag()
    {
        body.isKinematic = wasKinematic;
        if (!body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        isDragging = false;
        clickCarryActive = false;
        activeCamera = null;
    }
}
