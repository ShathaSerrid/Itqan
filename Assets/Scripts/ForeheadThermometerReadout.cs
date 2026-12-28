using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>Simulated non-contact forehead temperature for the OSCE thermometer.</summary>
[DisallowMultipleComponent]
public sealed class ForeheadThermometerReadout : MonoBehaviour, IOSCEHoldInPlace
{
    [SerializeField] private Animator patientRig;
    [SerializeField, Min(0.02f)] private float measurementDistance = 0.16f;
    [SerializeField, Min(0.02f)] private float acquisitionDistance = 0.35f;
    [SerializeField] private Vector3 sensorLocalPosition = new Vector3(0f, 0f, 0.07f);
    [Tooltip("Centre of the device's own LCD, in this object's local space.")]
    [SerializeField] private Vector3 screenLocalPosition = new Vector3(0.335f, 0.43f, 0f);
    [Tooltip("Direction the LCD faces (towards the person holding it), local space.")]
    [SerializeField] private Vector3 screenLocalNormal = Vector3.right;
    [Tooltip("LCD width in this object's local units.")]
    [SerializeField, Min(0.01f)] private float screenLocalWidth = 0.25f;
    [SerializeField, Min(0f)] private float holdReadingSeconds = 2f;
    private float lastMeasuredTime = -100f;

    private Transform forehead;
    private XRBaseInteractable grab;
    private OSCEEquipmentDesktopGrab desktopGrab;
    private OSCEExaminationMarker marker;
    private Canvas display;
    private TextMeshProUGUI readout;
    private TextMeshProUGUI hint;
    private bool measured;
    private bool examinationActive;
    private OSCEExaminationLog examinationLog;
    private string recordedSessionId;
    private bool keepInPlace;

    public bool HoldInPlace => keepInPlace;

    /// <summary>The scene-authored device students grab.</summary>
    public Transform Equipment => transform;

    /// <summary>The patient location used to frame the bedside view.</summary>
    public Transform PatientTarget => forehead != null
        ? forehead
        : patientRig != null ? patientRig.transform : null;

    /// <summary>True when this component can observe real device-to-forehead placement.</summary>
    public bool SupportsInstrumentedTemperature =>
        patientRig != null && grab != null && forehead != null;

    public string BedsideStatus { get; private set; } = "Thermometer ready";
    public float BedsideProgress { get; private set; }
    public bool BedsideCompleted { get; private set; }

    public void BeginExamination()
    {
        examinationActive = true;
        keepInPlace = false;
        SetMeasured(false);
        BedsideCompleted = false;
        BedsideProgress = 0f;
        BedsideStatus = "Aim the thermometer at the forehead target";
    }

    public void EndExamination()
    {
        examinationActive = false;
        keepInPlace = false;
        marker?.Hide();
    }

    private void Awake()
    {
        grab = GetComponent<XRBaseInteractable>();
        desktopGrab = GetComponent<OSCEEquipmentDesktopGrab>();
        if (patientRig != null && patientRig.isHuman)
            forehead = patientRig.GetBoneTransform(HumanBodyBones.Head);
        marker = new OSCEExaminationMarker(transform);
        CreateDisplay();
        SetMeasured(false);
    }

    private void Update()
    {
        if (forehead == null && patientRig != null && patientRig.isHuman)
            forehead = patientRig.GetBoneTransform(HumanBodyBones.Head);
        if (forehead == null) { marker?.Hide(); return; }

        if (!examinationActive)
        {
            marker?.Hide();
            return;
        }

        Vector3 target = ForeheadTargetPosition();
        Vector3 sensor = transform.TransformPoint(sensorLocalPosition);
        if (!UnityEngine.XR.XRSettings.isDeviceActive &&
            (desktopGrab == null || !desktopGrab.IsDragging))
        {
            Camera camera = Camera.main;
            if (camera != null)
            {
                Vector3 sensorScreen = camera.WorldToScreenPoint(sensor);
                Vector3 targetScreen = camera.WorldToScreenPoint(target);
                bool droppedOnTarget = desktopGrab != null &&
                    desktopGrab.WasReleasedNear(camera, target, 110f);
                if (droppedOnTarget ||
                    (sensorScreen.z > 0f && targetScreen.z > 0f &&
                     Vector2.Distance(sensorScreen, targetScreen) <= 90f))
                {
                    transform.position += target - sensor;
                    sensor = transform.TransformPoint(sensorLocalPosition);
                    keepInPlace = true;
                }
            }
        }
        float distance = Vector3.Distance(sensor, forehead.position);
        bool held = (grab != null && grab.isSelected) || (desktopGrab != null && desktopGrab.IsDragging);
        if (held)
            keepInPlace = false;
        bool desktopPlaced = !UnityEngine.XR.XRSettings.isDeviceActive &&
                             distance <= measurementDistance;
        bool engaged = held || desktopPlaced;
        bool acquired = engaged && distance <= acquisitionDistance;
        marker?.Show(target, 0.06f,
            engaged && distance <= measurementDistance, BedsideCompleted);
        BedsideProgress = engaged
            ? 1f - Mathf.InverseLerp(measurementDistance, acquisitionDistance, distance)
            : 0f;
        BedsideStatus = engaged
            ? "Forehead temperature acquisition: " +
              Mathf.RoundToInt(BedsideProgress * 100f) + "%"
            : "Aim the thermometer at the forehead target";
        SetMeasured(acquired && distance <= measurementDistance);
    }

    private void SetMeasured(bool value)
    {
        measured = value;
        if (measured)
        {
            lastMeasuredTime = Time.time;
            RecordTemperature();
            BedsideProgress = 1f;
            BedsideCompleted = true;
            BedsideStatus = "COMPLETED — forehead temperature " +
                             OSCEPatientVitals.TemperatureC + " °C";
        }
        if (display == null) return;
        // The LCD stays dark until the nozzle is at the forehead, then shows the reading
        // (held for a moment after moving away, like a real device).
        bool showReading = measured || Time.time - lastMeasuredTime < holdReadingSeconds;
        backlight.color = showReading ? LcdLit : LcdOff;
        readout.text = showReading ? OSCEPatientVitals.TemperatureC + "<size=55%>°C</size>" : string.Empty;
        hint.text = showReading ? "FOREHEAD" : string.Empty;
    }

    private Vector3 ForeheadTargetPosition()
    {
        Vector3 target = forehead.position + Vector3.up * 0.035f;
        Camera camera = Camera.main;
        if (camera != null)
        {
            Vector3 towardViewer = camera.transform.position - target;
            if (towardViewer.sqrMagnitude > 0.0001f)
                target += towardViewer.normalized * 0.08f;
        }
        return target;
    }

    private void RecordTemperature()
    {
        if (examinationLog == null)
            examinationLog = FindFirstObjectByType<OSCEExaminationLog>(FindObjectsInactive.Include);
        var session = examinationLog != null ? examinationLog.CurrentSession : null;
        if (session == null || !string.IsNullOrEmpty(session.endedAtUtc) || recordedSessionId == session.sessionId)
            return;
        string finding =
            "Forehead temperature " + OSCEPatientVitals.TemperatureC + " °C";
        OSCEExaminationRuntimeBridge bridge = OSCEExaminationRuntimeBridge.Active;
        if (bridge != null)
        {
            bridge.BeginTemperatureAttempt();
            if (bridge.CompleteTemperatureAttempt(finding))
            {
                recordedSessionId = session.sessionId;
                return;
            }
        }

        // Compatibility fallback for a scene that has not attached the runtime
        // bridge. The normal station flow uses the structured path above.
        recordedSessionId = session.sessionId;
        examinationLog.RecordExaminationCompleted("Temperature", finding);
    }

    private static readonly Color LcdOff = new Color32(46, 58, 50, 255);
    private static readonly Color LcdLit = new Color32(168, 214, 160, 255);
    private UnityEngine.UI.Image backlight;

    /// <summary>A small LCD laid on the device's own screen.</summary>
    private void CreateDisplay()
    {
        var canvasObject = new GameObject("Thermometer LCD", typeof(RectTransform), typeof(Canvas));
        canvasObject.layer = gameObject.layer;
        canvasObject.transform.SetParent(transform, false);
        display = canvasObject.GetComponent<Canvas>();
        display.renderMode = RenderMode.WorldSpace;
        var rect = (RectTransform)canvasObject.transform;
        rect.sizeDelta = new Vector2(300f, 210f);
        Vector3 normal = screenLocalNormal.sqrMagnitude > 0.0001f ? screenLocalNormal.normalized : Vector3.right;
        // Slightly proud of the glass; the canvas faces into the device so it reads from outside.
        rect.localPosition = screenLocalPosition + normal * 0.006f;
        rect.localRotation = Quaternion.LookRotation(-normal, Vector3.up);
        rect.localScale = Vector3.one * (screenLocalWidth / 300f);

        var panelObject = new GameObject("Backlight", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        panelObject.layer = canvasObject.layer;
        panelObject.transform.SetParent(canvasObject.transform, false);
        backlight = panelObject.GetComponent<UnityEngine.UI.Image>();
        backlight.color = LcdOff;
        backlight.raycastTarget = false;
        ((RectTransform)backlight.transform).sizeDelta = rect.sizeDelta;
        readout = AddText("Temperature", string.Empty, 92f, new Vector2(0f, 18f));
        hint = AddText("Status", string.Empty, 26f, new Vector2(0f, -66f));
        TextMeshProUGUI AddText(string name, string text, float size, Vector2 pos)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.layer = canvasObject.layer;
            obj.transform.SetParent(backlight.transform, false);
            var r = (RectTransform)obj.transform;
            r.sizeDelta = new Vector2(290f, 110f);
            r.anchoredPosition = pos;
            var t = obj.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.fontStyle = FontStyles.Bold;
            t.color = new Color32(24, 40, 28, 255);
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }
    }

    private void OnDestroy() => marker?.Dispose();
}
