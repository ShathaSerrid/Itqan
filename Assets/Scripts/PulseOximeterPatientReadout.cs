using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Shows a clearly simulated pulse-oximeter readout as a small world-space
/// display floating above the device. It appears only when relevant: while
/// the station is running AND the device is held or placed on the patient.
/// (A Screen Space Overlay canvas is not rendered inside a VR headset.)
/// </summary>
[DefaultExecutionOrder(19400)]
[DisallowMultipleComponent]
public sealed class PulseOximeterPatientReadout : MonoBehaviour, IOSCEHoldInPlace
{
    [SerializeField, Min(0.05f)] private float patientRange = 0.35f;
    [SerializeField, Min(0.1f)] private float rescanSeconds = 1f;

    [Header("Finger placement")]
    [SerializeField] private Animator fingerPatientRig;
    [SerializeField] private Vector3 clipPoint = new Vector3(0f, 0f, -0.4f);
    [SerializeField, Min(0.01f)] private float placementRadius = 0.035f;
    [Tooltip("The finger clip opens slightly while the patient presents a finger, preventing the model from cutting through it.")]
    [SerializeField, Range(0f, 25f)] private float clipOpenAngle = 12f;
    [SerializeField, Min(1f)] private float clipOpenSpeed = 14f;

    [Header("Display")]
    [Tooltip("Height of the readout above the device, in meters.")]
    [SerializeField, Min(0.02f)] private float heightAboveDevice = 0.13f;
    [Tooltip("Readout width in meters.")]
    [SerializeField, Min(0.05f)] private float worldWidth = 0.17f;
    [Tooltip("Optional. Leave empty to use the ITQAN brand font.")]
    [SerializeField] private TMP_FontAsset font;

    // Official ITQAN palette, matching ITQANUiKit.
    private static readonly Color Surface = new Color32(0xF9, 0xF4, 0xEC, 0xF8);
    private static readonly Color Line = new Color32(0xD9, 0xC8, 0xB4, 0xFF);
    private static readonly Color Ink = new Color32(0x55, 0x2D, 0x18, 0xFF);
    private static readonly Color Muted = new Color32(0x7A, 0x5A, 0x47, 0xFF);
    private static readonly Color Accent = new Color32(0x1E, 0x79, 0x7B, 0xFF);
    private static readonly Color InkSoft = new Color32(0x6B, 0x47, 0x33, 0xFF);
    private static readonly Color Sage = new Color32(0x5E, 0x7D, 0x5A, 0xFF);

    private const float CanvasWidth = 340f;
    private const float CanvasHeight = 150f;

    private Transform patient;
    private Canvas canvas;
    private Transform readoutRoot;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI valueText;
    private TextMeshProUGUI hintText;
    private Image statusDot;
    private Sprite roundedSprite;
    private float nextScan;
    private bool nearPatient;
    private bool suppressed;
    private PulseOximeterFingerPose fingerPose;
    private Rigidbody body;
    private OSCEExaminationMarker fingerMarker;
    private float contactTime;
    private bool clipped;

    /// <summary>Stay on the finger instead of returning to the table.</summary>
    public bool HoldInPlace => clipped;
    private bool evaluationAttemptActive;
    private bool evaluationMeasurementCompleted;
    private bool previouslyHeld;
    private float incorrectPlacementSeconds;
    private Transform clipTop;
    private Quaternion clipTopRestRotation;
    private bool hasClipTopRestRotation;

    private bool rightHand;
    private bool lowering;
    private bool? queuedRightHand;
    private float readyForNextPoseAt;

    public bool IsReturningToIdle => lowering || queuedRightHand.HasValue;
    public bool IsPresentingFinger => fingerPose != null && !lowering;
    /// <summary>The student is holding or using the device, so "raise your hand" means a finger for it.</summary>
    public bool IsDeviceInUse => IsPresentingFinger || clipped || IsHeld();
    public bool SupportsInstrumentedFingerPlacement => fingerPatientRig != null;
    public string BedsideStatus { get; private set; } = "Pulse oximeter ready";
    public float BedsideProgress { get; private set; }
    public bool BedsideCompleted { get; private set; }

    /// <summary>
    /// Resets the bedside attempt when the UI presents this instrument. The
    /// runtime bridge owns all records; selecting or opening the examination
    /// therefore cannot be mistaken for a completed measurement.
    /// </summary>
    public void BeginExamination(OSCEExaminationLog _)
    {
        FinishPulseEvaluationAttempt();
        evaluationAttemptActive = false;
        evaluationMeasurementCompleted = false;
        previouslyHeld = false;
        incorrectPlacementSeconds = 0f;
        BedsideStatus = "Patient presenting the left index finger…";
        BedsideProgress = 0f;
        BedsideCompleted = false;
    }

    public bool RequestFinger(bool? requestedRightHand)
    {
        if (suppressed || body == null || fingerPatientRig == null || !fingerPatientRig.gameObject.activeInHierarchy)
            return false;
        bool useRightHand = requestedRightHand ?? queuedRightHand ?? (fingerPose != null && rightHand);
        if (fingerPose != null)
        {
            // A duplicate transcript correction for the same pose is harmless.
            if (rightHand == useRightHand && !lowering)
                return true;

            BeginLowering();
            queuedRightHand = useRightHand;
            return true;
        }

        if (queuedRightHand.HasValue)
        {
            queuedRightHand = useRightHand;
            return true;
        }

        return BeginFingerPose(useRightHand);
    }

    private bool BeginFingerPose(bool useRightHand)
    {
        if (!fingerPatientRig.isHuman || fingerPatientRig.avatar == null || !fingerPatientRig.avatar.isValid)
            return false;

        var pose = new PulseOximeterFingerPose(fingerPatientRig, useRightHand);
        if (!pose.IsValid)
        {
            Debug.LogWarning("Pulse oximeter requires a humanoid rig with index finger bones on the requested hand.", this);
            return false;
        }

        ResetFingerPlacement();
        rightHand = useRightHand;
        fingerPose = pose;
        BedsideStatus = "Place the oximeter on the highlighted index finger";
        BedsideProgress = 0f;
        UpdateLabel(false);
        return true;
    }

    public void LowerRequestedHand()
    {
        queuedRightHand = null;
        BeginLowering();
    }

    private void BeginLowering()
    {
        if (fingerPose == null)
            return;

        FinishPulseEvaluationAttempt();
        lowering = true;
        fingerMarker?.Hide();
        clipped = false;
        contactTime = 0f;
        nearPatient = false;
        UpdateLabel(false);
        RefreshVisibility();
    }

    private void ResetFingerPlacement()
    {
        FinishPulseEvaluationAttempt();
        fingerMarker?.Hide();
        fingerPose?.Restore();
        fingerPose = null;
        lowering = false;
        queuedRightHand = null;
        readyForNextPoseAt = 0f;
        contactTime = 0f;
        clipped = false;
        nearPatient = false;
        evaluationMeasurementCompleted = false;
        previouslyHeld = false;
        incorrectPlacementSeconds = 0f;
        SetClipOpen(false, true);
        UpdateLabel(false);
    }

    private void UpdateFingerPlacement()
    {
        if (!fingerPatientRig.gameObject.activeInHierarchy || suppressed)
        {
            if (fingerPose != null || queuedRightHand.HasValue)
                ResetFingerPlacement();
            return;
        }

        if (fingerPose == null)
        {
            if (queuedRightHand is bool nextHand && Time.time >= readyForNextPoseAt)
            {
                queuedRightHand = null;
                BeginFingerPose(nextHand);
            }
            return;
        }

        fingerPose.Update(!lowering);
        SetClipOpen(!lowering, false);
        if (lowering)
        {
            if (fingerPose.IsRelaxed)
            {
                bool? nextHand = queuedRightHand;
                ResetFingerPlacement();
                queuedRightHand = nextHand;
                readyForNextPoseAt = Time.time + 0.15f;
            }
            return;
        }

        Vector3 anchor = fingerPose.FingerPosition;
        bool held = IsHeld();
        if (!UnityEngine.XR.XRSettings.isDeviceActive && !held)
        {
            Camera camera = Camera.main;
            Vector3 clipWorld = transform.TransformPoint(clipPoint);
            if (camera != null)
            {
                Vector3 clipScreen = camera.WorldToScreenPoint(clipWorld);
                Vector3 targetScreen = camera.WorldToScreenPoint(anchor);
                if (clipScreen.z > 0f && targetScreen.z > 0f &&
                    Vector2.Distance(clipScreen, targetScreen) <= 65f)
                    SnapToPresentedFinger(anchor);
            }
        }
        if (held) clipped = false;
        bool aligned = fingerPose.IsReady &&
                       (transform.TransformPoint(clipPoint) - anchor).sqrMagnitude <= placementRadius * placementRadius;
        bool engaged = held || (!UnityEngine.XR.XRSettings.isDeviceActive && aligned);
        if (aligned && engaged)
            contactTime += Time.deltaTime;
        else if (!clipped)
            contactTime = 0f;

        bool measured = contactTime >= 0.25f;
        bool nearFinger = (transform.TransformPoint(clipPoint) - anchor).sqrMagnitude <= 0.12f * 0.12f;
        if (!BedsideCompleted)
        {
            BedsideProgress = Mathf.Clamp01(contactTime / 0.25f);
            BedsideStatus = aligned
                ? "Pulse oximeter acquiring: " +
                  Mathf.RoundToInt(BedsideProgress * 100f) + "%"
                : held && nearFinger
                    ? "Align the clip channel with the highlighted fingertip"
                    : "Place the oximeter on the highlighted index finger";
        }

        string examinationLocation = rightHand
            ? "right_index_finger"
            : "left_index_finger";
        bool observableAttempt = engaged && nearFinger && fingerPose.IsReady;
        if (observableAttempt && !evaluationMeasurementCompleted && !evaluationAttemptActive)
        {
            evaluationAttemptActive = !string.IsNullOrEmpty(
                OSCEExaminationRuntimeBridge.Active?.BeginPulseOximeterAttempt(
                    examinationLocation));
        }

        if (evaluationAttemptActive)
        {
            if (observableAttempt && !aligned)
                incorrectPlacementSeconds += Time.deltaTime;
            else if (aligned)
                incorrectPlacementSeconds = 0f;

            if (measured)
            {
                evaluationMeasurementCompleted =
                    OSCEExaminationRuntimeBridge.Active?.CompletePulseOximeterAttempt(
                        examinationLocation) == true;
                if (evaluationMeasurementCompleted)
                {
                    evaluationAttemptActive = false;
                    BedsideCompleted = true;
                    BedsideProgress = 1f;
                    BedsideStatus = "COMPLETED — SpO2 " + OSCEPatientVitals.SpO2Percent +
                                     "% · pulse " + OSCEPatientVitals.HeartRateBpm + " bpm";
                }
            }
            else if (previouslyHeld && !held && !clipped)
            {
                FinishPulseEvaluationAttempt();
            }
        }
        previouslyHeld = held;
        if (fingerPose.IsReady)
        {
            Camera viewer = Camera.main;
            Vector3 offset = viewer != null ? (viewer.transform.position - anchor).normalized * 0.009f : Vector3.zero;
            fingerMarker?.Show(anchor + offset, 0.023f,
                aligned || measured, BedsideCompleted);
        }
        else
            fingerMarker?.Hide();
        if (measured && !held)
        {
            clipped = true;
            SnapToPresentedFinger(anchor);
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        if (measured != nearPatient)
        {
            nearPatient = measured;
            UpdateLabel(measured);
        }
    }

    private XRBaseInteractable grabInteractable;
    private PulseOximeterDesktopGrab desktopGrab;

    /// <summary>Hide the readout entirely (e.g. before the station or after it ends).</summary>
    public void SetSuppressed(bool value)
    {
        suppressed = value;
        if (suppressed && fingerPatientRig != null) ResetFingerPlacement();
        RefreshVisibility();
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        clipTop = transform.Find("Model/Empty/Top");
        if (clipTop != null)
        {
            clipTopRestRotation = clipTop.localRotation;
            hasClipTopRestRotation = true;
        }
        if (fingerPatientRig != null) fingerMarker = new OSCEExaminationMarker(transform);
        grabInteractable = GetComponent<XRBaseInteractable>();
        desktopGrab = GetComponent<PulseOximeterDesktopGrab>();
        CreateReadout();
        UpdateLabel(false);
        RefreshVisibility();
    }

    private void OnDestroy()
    {
        fingerMarker?.Dispose();
        if (readoutRoot != null) Destroy(readoutRoot.gameObject);
        if (roundedSprite != null)
        {
            Destroy(roundedSprite.texture);
            Destroy(roundedSprite);
        }
    }

    private void OnDisable()
    {
        if (fingerPatientRig != null) ResetFingerPlacement();
        if (readoutRoot != null) readoutRoot.gameObject.SetActive(false);
    }

    private void OnEnable() => RefreshVisibility();

    private void Update()
    {
        if (fingerPatientRig != null) return;
        if (Time.time >= nextScan || patient == null)
        {
            patient = FindPatient();
            nextScan = Time.time + rescanSeconds;
        }

        bool nowNear = patient != null && DistanceToPatient(patient) <= patientRange;
        if (nowNear != nearPatient)
        {
            nearPatient = nowNear;
            UpdateLabel(nearPatient);
        }

        RefreshVisibility();
    }

    private void LateUpdate()
    {
        if (fingerPatientRig != null)
        {
            UpdateFingerPlacement();
            RefreshVisibility();
        }
        if (readoutRoot == null || !readoutRoot.gameObject.activeSelf) return;

        // Float above the device and turn to face the viewer, staying upright.
        readoutRoot.position = transform.position + Vector3.up * heightAboveDevice;
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 toViewer = readoutRoot.position - cam.transform.position;
            Vector3 flat = Vector3.ProjectOnPlane(toViewer, Vector3.up);
            if (flat.sqrMagnitude > 0.0001f)
                readoutRoot.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        }
    }

    private bool IsHeld()
    {
        return (grabInteractable != null && grabInteractable.isSelected) ||
               (desktopGrab != null && desktopGrab.IsDragging);
    }

    private void SnapToPresentedFinger(Vector3 anchor)
    {
        if (fingerPose == null || body == null)
            return;

        Vector3 forward = fingerPose.FingerDirection;
        Vector3 up = Vector3.ProjectOnPlane(fingerPose.PalmNormal, forward);
        if (up.sqrMagnitude < 0.000001f)
            up = Vector3.ProjectOnPlane(Vector3.up, forward);
        if (up.sqrMagnitude < 0.000001f)
            up = Vector3.right;

        Quaternion snappedRotation = Quaternion.LookRotation(forward, up.normalized);
        Vector3 localScale = transform.lossyScale;
        Vector3 scaledClipOffset = Vector3.Scale(clipPoint, localScale);
        body.rotation = snappedRotation;
        body.position = anchor - snappedRotation * scaledClipOffset;
    }

    private void SetClipOpen(bool open, bool immediate)
    {
        if (!hasClipTopRestRotation || clipTop == null)
            return;

        Quaternion target = clipTopRestRotation *
                            Quaternion.AngleAxis(open ? -clipOpenAngle : 0f, Vector3.right);
        if (immediate)
        {
            clipTop.localRotation = target;
            return;
        }

        float t = 1f - Mathf.Exp(-clipOpenSpeed * Time.deltaTime);
        clipTop.localRotation = Quaternion.Slerp(clipTop.localRotation, target, t);
    }

    private void FinishPulseEvaluationAttempt()
    {
        if (!evaluationAttemptActive)
            return;

        string examinationLocation = rightHand
            ? "right_index_finger"
            : "left_index_finger";
        OSCEExaminationRuntimeBridge.Active?.EndPulseOximeterAttempt(
            examinationLocation,
            incorrectPlacementSeconds >= 0.25f);
        evaluationAttemptActive = false;
        incorrectPlacementSeconds = 0f;
    }

    private void RefreshVisibility()
    {
        if (readoutRoot == null) return;
        bool relevant = !suppressed && isActiveAndEnabled &&
                        (IsPresentingFinger || nearPatient || IsHeld());
        if (readoutRoot.gameObject.activeSelf != relevant)
            readoutRoot.gameObject.SetActive(relevant);
    }

    private Transform FindPatient()
    {
        Renderer[] renderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        Transform best = null;
        float bestDistance = float.PositiveInfinity;
        foreach (Renderer candidate in renderers)
        {
            Transform current = candidate.transform;
            bool isPatient = false;
            for (Transform parent = current; parent != null; parent = parent.parent)
            {
                string objectName = parent.name;
                if (objectName.IndexOf("patient", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    isPatient = true;
                    current = parent;
                }
            }

            if (!isPatient || current == transform || current.IsChildOf(transform)) continue;
            float distance = (candidate.bounds.center - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = current;
            }
        }
        return best;
    }

    private float DistanceToPatient(Transform target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return Vector3.Distance(transform.position, target.position);

        float closest = float.PositiveInfinity;
        foreach (Renderer renderer in renderers)
            closest = Mathf.Min(closest, Vector3.Distance(transform.position, renderer.bounds.ClosestPoint(transform.position)));
        return closest;
    }

    private void CreateReadout()
    {
        roundedSprite = MakeRoundedSprite(24);

        // Separate root object so the readout is not scaled or rotated with the device.
        GameObject canvasObject = new GameObject("Pulse Oximeter Readout",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasObject.layer = LayerMask.NameToLayer("UI") >= 0 ? LayerMask.NameToLayer("UI") : 0;
        readoutRoot = canvasObject.transform;
        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvas.sortingOrder = 80;

        RectTransform canvasRect = (RectTransform)canvasObject.transform;
        canvasRect.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
        canvasRect.localScale = Vector3.one * (worldWidth / CanvasWidth);

        Image border = AddImage("Border", canvasRect, new Vector2(CanvasWidth, CanvasHeight), Line);
        Image panel = AddImage("Readout Panel", canvasRect,
            new Vector2(CanvasWidth - 4f, CanvasHeight - 4f), Surface);

        titleText = AddText("Title", panel.transform, "PULSE OXIMETER", 15f, InkSoft, true,
            new Vector2(0f, 48f), new Vector2(300f, 22f));
        titleText.characterSpacing = 6f;

        valueText = AddText("Reading", panel.transform, string.Empty, 30f, Ink, true,
            new Vector2(0f, 4f), new Vector2(310f, 49f));
        valueText.richText = true;

        statusDot = AddImage("Status Dot", panel.transform, new Vector2(10f, 10f), Sage);
        statusDot.rectTransform.anchoredPosition = new Vector2(-122f, -46f);

        hintText = AddText("Hint", panel.transform, string.Empty, 14f, Muted, true,
            new Vector2(8f, -46f), new Vector2(260f, 22f));
        hintText.characterSpacing = 4f;

        border.raycastTarget = false;
        panel.raycastTarget = false;
    }

    private void UpdateLabel(bool active)
    {
        if (valueText == null) return;

        if (active)
        {
            valueText.text = $"SpO<size=60%>2</size> {OSCEPatientVitals.SpO2Percent}%  <color=#9A8574>|</color>  {OSCEPatientVitals.HeartRateBpm} <size=55%>bpm</size>";
            valueText.fontSize = 30f;
            hintText.text = fingerPatientRig != null ? "FINGER CONTACT" : "SIMULATED READING";
            statusDot.gameObject.SetActive(true);
            hintText.rectTransform.anchoredPosition = new Vector2(8f, -46f);
        }
        else
        {
            valueText.text = fingerPatientRig != null && fingerPose == null
                ? "Ask the patient for an index finger" : "Place on the index finger";
            valueText.fontSize = 19f;
            hintText.text = fingerPatientRig == null ? "MOVE CLOSER FOR A READING" :
                UnityEngine.XR.XRSettings.isDeviceActive ? "LEFT GRIP / PINCH" : "DRAG OR CLICK TO MOVE";
            statusDot.gameObject.SetActive(false);
            hintText.rectTransform.anchoredPosition = new Vector2(0f, -46f);
        }
    }

    private Image AddImage(string name, Transform parent, Vector2 size, Color color)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
        obj.layer = parent.gameObject.layer;
        obj.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)obj.transform;
        rect.sizeDelta = size;
        Image image = obj.GetComponent<Image>();
        image.sprite = roundedSprite;
        image.type = Image.Type.Sliced;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private TextMeshProUGUI AddText(string name, Transform parent, string content, float size,
                                    Color color, bool bold, Vector2 position, Vector2 rectSize)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.layer = parent.gameObject.layer;
        obj.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)obj.transform;
        rect.sizeDelta = rectSize;
        rect.anchoredPosition = position;

        TextMeshProUGUI text = obj.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset branded = font == null ? ITQANUiKit.Poppins(bold) : null;
        TMP_FontAsset resolved = font != null ? font : branded ?? TMP_Settings.defaultFontAsset;
        if (resolved != null) text.font = resolved;
        text.text = content;
        text.fontSize = size;
        text.color = color;
        if (bold && branded == null) text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        return text;
    }

    private static Sprite MakeRoundedSprite(int radius)
    {
        const int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x - 0.5f, 0f, x - (size - radius) + 0.5f);
                float dy = Mathf.Max(radius - y - 0.5f, 0f, y - (size - radius) + 0.5f);
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float t = Mathf.Clamp01(d - (radius - 0.5f));
                float alpha = 1f - t * t * (3f - 2f * t);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }
}
