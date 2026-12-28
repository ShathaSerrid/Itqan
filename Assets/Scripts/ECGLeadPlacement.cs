using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// 12-lead ECG with the cart model's own ten lead clips.
/// - Each clip hangs on the cart and can be grabbed. The one you are about to grab is
///   highlighted (halo + lead name) so you can tell the clips apart.
/// - A sagging cable runs from the lead's socket on the cart to the clip and follows it.
/// - When the patient lies down, a ring in the clip's colour marks where it goes. Let go on
///   the ring and the clip stays on the body; let go anywhere else and it returns to the cart.
/// - The cart screen shows a loading state, records once all ten are on, then shows the tracing.
/// </summary>
[DisallowMultipleComponent]
public sealed class ECGLeadPlacement : MonoBehaviour
{
    [SerializeField] private Animator patientRig;
    [SerializeField] private PatientConversationBody patientPose;
    [SerializeField] private Transform equipmentSurface;
    [SerializeField] private Texture2D referenceOutput;
    [Tooltip("How close to its ring a clip must be released to attach, in metres.")]
    [SerializeField, Min(0.02f)] private float snapRadius = 0.07f;
    [Tooltip("Distance from the chest bone to the skin, in metres.")]
    [SerializeField, Min(0f)] private float chestDepth = 0.12f;
    [Tooltip("Seconds the machine spends recording once all ten leads are on.")]
    [SerializeField, Min(0f)] private float recordingSeconds = 3f;
    [Header("Screen style (matches the ITQAN UI)")]
    [SerializeField] private TMP_FontAsset poppinsRegular;
    [SerializeField] private TMP_FontAsset poppinsSemiBold;
    [Tooltip("Height of the screen centre above the lead tray, in metres.")]
    [SerializeField, Min(0f)] private float screenHeight = 0.55f;

    // Model lead names (IEC on the cart) and their clinical names.
    private static readonly (string model, string clinical)[] LeadNames =
    {
        ("R", "RA"), ("L", "LA"), ("N", "RL"), ("F", "LL"),
        ("C1", "V1"), ("C2", "V2"), ("C3", "V3"), ("C4", "V4"), ("C5", "V5"), ("C6", "V6"),
    };
    private static readonly Color CableColor = new Color32(0xC9, 0xCE, 0xD6, 0xB8);

    private sealed class Lead
    {
        public string name;
        public Color color;
        public Transform clip;          // grabbable root holding the model's clip parts
        public Vector3 wireAnchorLocal; // where the cable meets the clip, in clip space
        public Vector3 socket;          // where the cable leaves the cart, in cart space
        public XRGrabInteractable grab;
        public OSCEEquipmentDesktopGrab desktopGrab;
        public LineRenderer cable;
        public Transform target;        // place on the body
        public LineRenderer ring;
        public TextMesh targetLabel;
        public LineRenderer halo;
        public TextMesh clipLabel;
        public bool placed;
        public bool wasHeld;
    }

    private readonly List<Lead> leads = new List<Lead>();
    private Transform chest, pelvis, neck, leftUpperArm, rightUpperArm, leftHand, rightHand, leftFoot, rightFoot;
    private OSCEExaminationLog log;
    private Material lineMaterial;

    private enum Phase { WaitingForPatient, Attaching, Recording, Done }
    private Phase phase = Phase.WaitingForPatient;
    private float recordingStarted;

    // Screen
    private Canvas screenCanvas;
    private TextMeshProUGUI loadingText, statusText;
    private RectTransform spinner, progressFill;
    private GameObject loadingGroup;
    private RawImage tracing;
    private const float ProgressWidth = 420f;

    public bool PatientIsLyingDown => patientPose != null && patientPose.IsLyingDown;
    public string BedsideStatus { get; private set; } = "ECG ready";
    public float BedsideProgress { get; private set; }
    public bool BedsideCompleted { get; private set; }

    /// <summary>The scene-authored ECG cart; individual clips are generated beneath it.</summary>
    public Transform Equipment => transform;

    /// <summary>The patient location used to frame the bedside view.</summary>
    public Transform PatientTarget => chest != null
        ? chest
        : patientRig != null ? patientRig.transform : null;

    /// <summary>
    /// True only when the patient posture controller and all ten physical lead clips are present.
    /// Selecting the menu item never completes or scores the examination.
    /// </summary>
    public bool SupportsInstrumentedAcquisition =>
        patientRig != null && patientPose != null && leads.Count == LeadNames.Length;

    public void BeginExamination()
    {
        BedsideCompleted = phase == Phase.Done;
        if (BedsideCompleted)
        {
            BedsideProgress = 1f;
            BedsideStatus = "COMPLETED — 12-lead ECG";
            return;
        }

        bool requested = patientPose != null &&
                         patientPose.RequestLieDownForExamination();
        BedsideStatus = requested
            ? "Patient repositioning for ECG…"
            : "Unable to move patient to the ECG position";
        BedsideProgress = leads.Count > 0
            ? leads.Count(lead => lead.placed) / (float)leads.Count * 0.85f
            : 0f;
    }

    public void EndExamination()
    {
        patientPose?.RequestSitUpAfterExamination();
    }

    private void Awake()
    {
        if (patientRig == null) return;
        Transform Bone(HumanBodyBones b) => patientRig.GetBoneTransform(b);
        chest = Bone(HumanBodyBones.Chest) ?? Bone(HumanBodyBones.Spine);
        pelvis = Bone(HumanBodyBones.Hips);
        neck = Bone(HumanBodyBones.Neck) ?? Bone(HumanBodyBones.Head);
        leftUpperArm = Bone(HumanBodyBones.LeftUpperArm);
        rightUpperArm = Bone(HumanBodyBones.RightUpperArm);
        leftHand = Bone(HumanBodyBones.LeftHand);
        rightHand = Bone(HumanBodyBones.RightHand);
        leftFoot = Bone(HumanBodyBones.LeftFoot);
        rightFoot = Bone(HumanBodyBones.RightFoot);
        log = FindFirstObjectByType<OSCEExaminationLog>();
        lineMaterial = new Material(Shader.Find("Sprites/Default"));
        CreateScreen();
        BuildLeadsFromModel();
    }

    private void OnDestroy()
    {
        if (lineMaterial != null) Destroy(lineMaterial);
    }

    // ------------------------------------------------------------------ model leads

    private void BuildLeadsFromModel()
    {
        Transform[] parts = GetComponentsInChildren<Transform>(true);
        var wires = new Dictionary<string, Renderer>();
        var sockets = new Dictionary<string, Renderer>();
        var socketColours = new Dictionary<string, Renderer>();
        foreach (var (model, _) in LeadNames)
        {
            wires[model] = FindRenderer(parts, "LeadWire_" + model);
            sockets[model] = FindRenderer(parts, "Socket_" + model);
            socketColours[model] = FindRenderer(parts, "SocketColour_" + model);
        }

        // Clip groups: ClipBody[.n], ClipJaw[.n], ClipLabel[.n], Boot[.n] share a suffix.
        var groups = new List<List<Transform>>();
        foreach (Transform body in parts.Where(p => p.name == "ClipBody" || p.name.StartsWith("ClipBody.")))
        {
            string suffix = body.name.Substring("ClipBody".Length);
            var group = new List<Transform> { body };
            foreach (string piece in new[] { "ClipJaw", "ClipLabel", "Boot" })
            {
                Transform t = parts.FirstOrDefault(p => p.name == piece + suffix);
                if (t != null) group.Add(t);
            }
            groups.Add(group);
        }

        var unassigned = new List<List<Transform>>(groups);
        foreach (var (model, clinical) in LeadNames)
        {
            Renderer wire = wires[model];
            if (wire == null || unassigned.Count == 0) continue;
            // The clip whose boot sits closest to this wire belongs to it.
            List<Transform> best = unassigned.OrderBy(g => wire.bounds.SqrDistance(Center(g))).First();
            unassigned.Remove(best);
            leads.Add(CreateLead(clinical, best, wire, sockets[model], socketColours[model]));
        }
        if (leads.Count < LeadNames.Length)
            Debug.LogWarning($"ECG: found {leads.Count} of {LeadNames.Length} lead clips on the cart model.", this);
    }

    private Lead CreateLead(string clinical, List<Transform> pieces, Renderer wire, Renderer socket, Renderer socketColour)
    {
        var lead = new Lead { name = clinical };
        lead.color = ReadColor(pieces.FirstOrDefault(p => p.name.StartsWith("ClipLabel"))) ??
                     ReadColor(socketColour != null ? socketColour.transform : null) ?? Color.white;

        // Grabbable root at the clip's centre; the model's pieces move with it.
        Vector3 center = Center(pieces);
        var root = new GameObject("ECG Lead " + clinical).transform;
        root.SetPositionAndRotation(center, transform.rotation);
        foreach (Transform piece in pieces) piece.SetParent(root, true);
        lead.clip = root;

        // The cable leaves the top of the boot.
        Transform boot = pieces.FirstOrDefault(p => p.name.StartsWith("Boot"));
        Bounds bootBounds = boot != null ? RendererBounds(boot) : new Bounds(center, Vector3.zero);
        lead.wireAnchorLocal = root.InverseTransformPoint(new Vector3(bootBounds.center.x, bootBounds.max.y, bootBounds.center.z));
        Vector3 socketWorld = socket != null ? socket.bounds.center : wire.bounds.center + Vector3.up * wire.bounds.extents.y;
        lead.socket = transform.InverseTransformPoint(socketWorld);
        wire.enabled = false; // replaced by the live cable below

        var collider = root.gameObject.AddComponent<SphereCollider>();
        collider.radius = 0.022f;
        var body = root.gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        lead.grab = root.gameObject.AddComponent<XRGrabInteractable>();
        lead.grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        lead.grab.throwOnDetach = false;
        lead.desktopGrab = root.gameObject.AddComponent<OSCEEquipmentDesktopGrab>();
        root.gameObject.AddComponent<OSCEReturnToHome>(); // back onto the cart if dropped off target

        lead.cable = NewLine("Cable", root, CableColor, 0.0028f, 24, true);
        lead.halo = NewCircle("Hover Halo", root, lead.color, 0.032f, 0.003f);
        lead.clipLabel = NewLabel("Hover Label", root, clinical, lead.color, 0.006f);
        lead.halo.gameObject.SetActive(false);
        lead.clipLabel.gameObject.SetActive(false);

        lead.target = new GameObject("ECG Position " + clinical).transform;
        lead.target.SetParent(chest != null ? chest : transform, false);
        lead.ring = NewCircle("Placement Ring", lead.target, lead.color, 0.03f, 0.003f, flat: true);
        lead.targetLabel = NewLabel("Label", lead.target, clinical, lead.color, 0.0065f);
        lead.ring.gameObject.SetActive(false);
        lead.targetLabel.gameObject.SetActive(false);
        return lead;
    }

    // ------------------------------------------------------------------ update

    private void Update()
    {
        if (leads.Count == 0 || chest == null) return;
        bool lying = patientPose != null && patientPose.IsLyingDown;
        if (!BodyAxes(out Vector3 up, out Vector3 right, out Vector3 outward)) return;
        UpdateTargets(up, right, outward);

        Lead highlighted = PickHighlighted();
        bool anyHeld = leads.Any(IsHeld);
        float pulse = 1f + 0.15f * Mathf.Sin(Time.time * 6f);

        foreach (Lead lead in leads)
        {
            bool held = IsHeld(lead);
            bool desktopReleased = !UnityEngine.XR.XRSettings.isDeviceActive &&
                lead.desktopGrab != null &&
                Time.time - lead.desktopGrab.LastReleaseTime <= 0.65f;

            // Release: attach if on the ring (and the patient is lying down), otherwise it returns home.
            // The explicit desktop release event avoids a script-order race in
            // which this component can miss the single frame where the shared
            // mouse grab reports held. XR continues to use the normal held edge.
            if (((lead.wasHeld && !held) || desktopReleased) && !lead.placed && lying)
            {
                if (!UnityEngine.XR.XRSettings.isDeviceActive)
                {
                    Camera camera = Camera.main;
                    if (camera != null)
                    {
                        Vector3 clipScreen = camera.WorldToScreenPoint(lead.clip.position);
                        Vector3 targetScreen = camera.WorldToScreenPoint(lead.target.position);
                        bool droppedOnTarget = lead.desktopGrab != null &&
                            lead.desktopGrab.WasReleasedNear(
                                camera, lead.target.position, 90f);
                        if (droppedOnTarget ||
                            (clipScreen.z > 0f && targetScreen.z > 0f &&
                             Vector2.Distance(clipScreen, targetScreen) <= 70f))
                            lead.clip.position = lead.target.position;
                    }
                }
                if (Vector3.Distance(lead.clip.position, lead.target.position) <= snapRadius)
                    Attach(lead);
            }
            lead.wasHeld = held;

            if (lead.placed)
                lead.clip.position = lead.target.position + outward * 0.008f;

            // Hover / hold highlight on the clip itself.
            bool focus = (lead == highlighted || held) && !lead.placed;
            SetActive(lead.halo, focus);
            SetActive(lead.clipLabel, focus);
            if (focus)
            {
                Billboard(lead.halo.transform);
                Billboard(lead.clipLabel.transform);
                lead.halo.transform.localScale = Vector3.one * pulse;
            }

            // Target ring on the body.
            bool showRing = lying && !lead.placed;
            bool active = held || lead == highlighted;
            SetActive(lead.ring, showRing);
            // All labels stay visible in desktop and headset modes so the next
            // placement is discoverable before the student grabs a clip.
            SetActive(lead.targetLabel, showRing);
            if (showRing)
            {
                Color c = lead.color;
                c.a = active || !anyHeld ? 1f : 0.35f;
                lead.ring.startColor = lead.ring.endColor = c;
                lead.ring.widthMultiplier = active ? 2f : 1f;
                lead.ring.transform.localScale = Vector3.one * (active ? 1.4f * pulse : 1f);
                Billboard(lead.targetLabel.transform);
            }

            DrawCable(lead);
        }

        UpdateScreen(lying);
    }

    private void Attach(Lead lead)
    {
        OSCEExaminationRuntimeBridge.Active?.BeginEcgAttempt();
        lead.placed = true;
        var returnHome = lead.clip.GetComponent<OSCEReturnToHome>();
        if (returnHome != null) Destroy(returnHome); // a placed clip stays on the body
        lead.grab.enabled = false;
        lead.desktopGrab.enabled = false;
        if (phase == Phase.Attaching && leads.All(l => l.placed))
        {
            phase = Phase.Recording;
            recordingStarted = Time.time;
        }
    }

    /// <summary>The clip a hand would grab next: the closest one it is hovering.</summary>
    private Lead PickHighlighted()
    {
        Lead best = null;
        float bestDistance = float.MaxValue;
        foreach (Lead lead in leads)
        {
            if (lead.placed || lead.grab == null || !lead.grab.isHovered) continue;
            foreach (var interactor in lead.grab.interactorsHovering)
            {
                float d = (interactor.transform.position - lead.clip.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = lead; }
            }
        }
        return best;
    }

    private static bool IsHeld(Lead lead) =>
        (lead.grab != null && lead.grab.isSelected) || (lead.desktopGrab != null && lead.desktopGrab.IsDragging);

    // ------------------------------------------------------------------ body

    /// <summary>Anatomical directions from the skeleton itself (bone axes differ between rigs).</summary>
    private bool BodyAxes(out Vector3 up, out Vector3 patientRight, out Vector3 outward)
    {
        up = patientRight = outward = Vector3.zero;
        if (neck == null || pelvis == null || leftUpperArm == null || rightUpperArm == null) return false;
        up = (neck.position - pelvis.position).normalized;
        patientRight = Vector3.ProjectOnPlane(rightUpperArm.position - leftUpperArm.position, up).normalized;
        outward = Vector3.Cross(up, patientRight).normalized; // out of the chest (up when supine)
        return up.sqrMagnitude > 0.5f && patientRight.sqrMagnitude > 0.5f;
    }

    private void UpdateTargets(Vector3 up, Vector3 right, Vector3 outward)
    {
        // Chest leads along the 4th-5th intercostal spaces, wrapping around the left side.
        float[] across = { 0.04f, -0.04f, -0.085f, -0.13f, -0.175f, -0.21f };
        float[] down = { 0f, 0f, -0.02f, -0.045f, -0.045f, -0.045f };
        float[] depth = { 1f, 1f, 0.97f, 0.9f, 0.7f, 0.4f };
        Quaternion flat = Quaternion.FromToRotation(Vector3.up, outward);
        foreach (Lead lead in leads)
        {
            Vector3 position;
            switch (lead.name)
            {
                case "RA": position = (rightHand != null ? rightHand.position : chest.position + right * 0.25f) + outward * 0.04f; break;
                case "LA": position = (leftHand != null ? leftHand.position : chest.position - right * 0.25f) + outward * 0.04f; break;
                case "RL": position = (rightFoot != null ? rightFoot.position : pelvis.position + right * 0.1f) + outward * 0.04f; break;
                case "LL": position = (leftFoot != null ? leftFoot.position : pelvis.position - right * 0.1f) + outward * 0.04f; break;
                default:
                    int i = lead.name[1] - '1';
                    position = chest.position + outward * (chestDepth * depth[i]) + right * across[i] + up * down[i];
                    break;
            }
            lead.target.SetPositionAndRotation(position, flat);
        }
    }

    // ------------------------------------------------------------------ cable

    private void DrawCable(Lead lead)
    {
        Vector3 start = transform.TransformPoint(lead.socket);
        Vector3 end = lead.clip.TransformPoint(lead.wireAnchorLocal);
        float length = Vector3.Distance(start, end);
        float sag = Mathf.Clamp(length * 0.35f, 0.05f, 0.45f);
        Vector3 c1 = start + Vector3.down * sag * 0.6f;
        Vector3 c2 = end + Vector3.up * 0.06f + Vector3.down * sag * 0.6f;
        int count = lead.cable.positionCount;
        for (int i = 0; i < count; i++)
        {
            float t = i / (count - 1f);
            float u = 1f - t;
            lead.cable.SetPosition(i, u * u * u * start + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * end);
        }
    }

    // ------------------------------------------------------------------ screen

    private void CreateScreen()
    {
        const float paperWidth = 640f, paperHeight = 452f; // A4 landscape printout
        var go = new GameObject("ECG Screen", typeof(RectTransform), typeof(Canvas));
        screenCanvas = go.GetComponent<Canvas>();
        screenCanvas.renderMode = RenderMode.WorldSpace;
        var root = (RectTransform)go.transform;
        root.sizeDelta = new Vector2(paperWidth + 100f, paperHeight + 200f);
        root.localScale = Vector3.one * 0.0009f;

        float cardHeight = paperHeight + 152f;
        ITQANUiKit.CardPanel("Screen", root, new Vector2(paperWidth + 48f, cardHeight), Vector2.zero, ITQANUiKit.Surface);
        float top = cardHeight * 0.5f;
        ITQANUiKit.Text("Eyebrow", root, "ECG", poppinsSemiBold, 14f, ITQANUiKit.InkSoft,
            new Vector2(0f, top - 30f), new Vector2(paperWidth, 22f), TextAlignmentOptions.Left, FontStyles.Bold);
        ITQANUiKit.Text("Title", root, "12-Lead ECG", poppinsSemiBold, 26f, ITQANUiKit.Ink,
            new Vector2(0f, top - 60f), new Vector2(paperWidth, 36f), TextAlignmentOptions.Left);

        Vector2 paperPos = new Vector2(0f, -6f);
        ITQANUiKit.Panel("Paper Border", root, new Vector2(paperWidth + 4f, paperHeight + 4f), paperPos, ITQANUiKit.Line, ITQANUiKit.Chip);
        ITQANUiKit.Panel("Paper", root, new Vector2(paperWidth, paperHeight), paperPos, ITQANUiKit.SurfaceRaised, ITQANUiKit.Chip);

        // Loading state: spinner, progress bar, message.
        loadingGroup = ITQANUiKit.NewUiObject("Loading", root, new Vector2(paperWidth, paperHeight), paperPos);
        spinner = (RectTransform)ITQANUiKit.NewUiObject("Spinner", loadingGroup.transform, new Vector2(80f, 80f), new Vector2(0f, 60f)).transform;
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.PI * 2f / 12f;
            var dot = ITQANUiKit.Panel("Dot", spinner, new Vector2(12f, 12f), new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 32f,
                ITQANUiKit.Accent, ITQANUiKit.Pill);
            Color c = ITQANUiKit.Accent;
            c.a = 0.15f + 0.85f * (1f - i / 12f);
            dot.color = c;
        }
        loadingText = ITQANUiKit.Text("Loading Text", loadingGroup.transform, "", poppinsRegular, 20f, ITQANUiKit.InkSoft,
            new Vector2(0f, -20f), new Vector2(paperWidth - 80f, 60f), TextAlignmentOptions.Center);
        ITQANUiKit.Panel("Progress Track", loadingGroup.transform, new Vector2(ProgressWidth, 10f), new Vector2(0f, -80f),
            ITQANUiKit.Sand, ITQANUiKit.Pill);
        progressFill = ITQANUiKit.Panel("Progress Fill", loadingGroup.transform, new Vector2(0f, 10f),
            new Vector2(-ProgressWidth * 0.5f, -80f), ITQANUiKit.Accent, ITQANUiKit.Pill).rectTransform;
        progressFill.pivot = new Vector2(0f, 0.5f);

        var image = ITQANUiKit.NewUiObject("12 Lead ECG Output", root, new Vector2(paperWidth - 8f, paperHeight - 8f), paperPos, typeof(RawImage));
        tracing = image.GetComponent<RawImage>();
        string picture = OSCECaseProfile.Current.ecgTracing;
        Texture2D own = string.IsNullOrEmpty(picture) ? null : Resources.Load<Texture2D>(picture);
        tracing.texture = own != null ? own : referenceOutput;
        tracing.raycastTarget = false;
        tracing.gameObject.SetActive(false);

        statusText = ITQANUiKit.Text("ECG Status", root, "", poppinsRegular, 16f, ITQANUiKit.InkSoft,
            new Vector2(0f, -top + 36f), new Vector2(paperWidth, 40f), TextAlignmentOptions.Center);

        foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
            child.gameObject.hideFlags = HideFlags.None; // runtime only
        PlaceScreen();
    }

    private void UpdateScreen(bool lying)
    {
        int attached = leads.Count(l => l.placed);
        int total = leads.Count;
        if (phase == Phase.WaitingForPatient && lying) phase = Phase.Attaching;
        if (phase == Phase.Recording && Time.time - recordingStarted >= recordingSeconds)
        {
            phase = Phase.Done;
            loadingGroup.SetActive(false);
            tracing.gameObject.SetActive(true);
            string finding = "12-lead ECG acquired; ventricular rate " +
                OSCEPatientVitals.HeartRateBpm +
                " bpm; " + OSCECaseProfile.Current.ecgIntervals.Replace("  ·  ", "; ") + ". " +
                OSCECaseProfile.Current.ecgReport;
            bool structured = OSCEExaminationRuntimeBridge.Active?.CompleteEcgAttempt(
                finding) == true;
            if (!structured)
                log?.RecordExaminationCompleted("ECG", finding);
            BedsideStatus = "COMPLETED — 12-lead ECG, " + OSCECaseProfile.Current.ecgRhythm + ", " +
                             OSCEPatientVitals.HeartRateBpm + " bpm";
            BedsideProgress = 1f;
            BedsideCompleted = true;
        }

        float progress;
        switch (phase)
        {
            case Phase.WaitingForPatient:
                loadingText.text = "Ask the patient to lie down to begin.";
                statusText.text = "Waiting for patient";
                progress = 0f;
                BedsideStatus = "Patient repositioning for ECG…";
                BedsideProgress = 0f;
                spinner.Rotate(0f, 0f, -90f * Time.deltaTime);
                break;
            case Phase.Attaching:
                loadingText.text = $"Attach all {total} leads to start recording.";
                statusText.text = $"Leads attached: {attached} of {total}";
                progress = total > 0 ? attached / (float)total : 0f;
                BedsideStatus = "ECG leads attached: " + attached + "/" + total;
                BedsideProgress = progress * 0.85f;
                spinner.Rotate(0f, 0f, -120f * Time.deltaTime);
                break;
            case Phase.Recording:
                loadingText.text = "Recording 12-lead ECG…";
                statusText.text = "All leads attached";
                progress = Mathf.Clamp01((Time.time - recordingStarted) / Mathf.Max(recordingSeconds, 0.01f));
                BedsideStatus = "Recording 12-lead ECG: " +
                                 Mathf.RoundToInt(progress * 100f) + "%";
                BedsideProgress = 0.85f + progress * 0.15f;
                spinner.Rotate(0f, 0f, -360f * Time.deltaTime);
                break;
            default:
                statusText.text = OSCEPatientVitals.HeartRateBpm + " bpm  ·  " + OSCECaseProfile.Current.ecgIntervals;
                progress = 1f;
                BedsideStatus = "COMPLETED — 12-lead ECG";
                BedsideProgress = 1f;
                BedsideCompleted = true;
                break;
        }
        progressFill.sizeDelta = new Vector2(ProgressWidth * progress, 10f);
    }

    /// <summary>
    /// The case orders the ECG from the menu. The big screen then shows the recording
    /// and, once the student opens the result, the tracing.
    /// </summary>
    public void ShowOrdered(bool ordered, bool ready, bool viewed, float progress, string finding)
    {
        if (screenCanvas == null) return;
        PlaceScreen();
        screenCanvas.transform.localScale = Vector3.one * (viewed ? 0.0012f : 0.0009f);
        if (loadingGroup.activeSelf == viewed) loadingGroup.SetActive(!viewed);
        if (tracing.gameObject.activeSelf != viewed) tracing.gameObject.SetActive(viewed);
        spinner.gameObject.SetActive(ordered && !ready);
        if (viewed)
        {
            statusText.text = OSCEPatientVitals.HeartRateBpm +
                " bpm  ·  " + OSCECaseProfile.Current.ecgIntervals + "\n" + finding;
            return;
        }
        loadingText.text = ready ? "Result ready. Press VIEW RESULT in the examination menu."
            : ordered ? "Recording 12-lead ECG…" : "Order the ECG from the examination menu.";
        statusText.text = ready ? "Recording complete" : ordered ? "Please wait" : "Ready";
        spinner.Rotate(0f, 0f, -300f * Time.deltaTime);
        progressFill.sizeDelta = new Vector2(ProgressWidth * (ready ? 1f : ordered ? Mathf.Clamp01(progress) : 0f), 10f);
    }

    private void PlaceScreen()
    {
        if (screenCanvas == null) return;
        Transform anchor = equipmentSurface != null ? equipmentSurface : transform;
        screenCanvas.transform.position = anchor.position + Vector3.up * screenHeight;
        Camera camera = Camera.main;
        if (camera == null) return;
        Vector3 away = screenCanvas.transform.position - camera.transform.position;
        away.y = 0f;
        if (away.sqrMagnitude > 0.0001f)
            screenCanvas.transform.rotation = Quaternion.LookRotation(away, Vector3.up);
    }

    private void LateUpdate() => PlaceScreen();

    // ------------------------------------------------------------------ helpers

    private LineRenderer NewLine(string name, Transform parent, Color color, float width, int points, bool world)
    {
        var line = new GameObject(name).AddComponent<LineRenderer>();
        line.transform.SetParent(parent, false);
        line.useWorldSpace = world;
        line.positionCount = points;
        line.sharedMaterial = lineMaterial;
        line.startColor = line.endColor = color;
        line.startWidth = line.endWidth = width;
        line.numCapVertices = 2;
        return line;
    }

    private LineRenderer NewCircle(string name, Transform parent, Color color, float radius, float width, bool flat = false)
    {
        var line = NewLine(name, parent, color, width, 36, false);
        line.loop = true;
        for (int i = 0; i < 36; i++)
        {
            float a = i * Mathf.PI * 2f / 36f;
            line.SetPosition(i, flat ? new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius
                                     : new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius);
        }
        return line;
    }

    private static TextMesh NewLabel(string name, Transform parent, string text, Color color, float height)
    {
        var go = new GameObject(name, typeof(TextMesh));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.045f;
        go.transform.localScale = Vector3.one * height;
        var label = go.GetComponent<TextMesh>();
        label.text = text;
        label.anchor = TextAnchor.MiddleCenter;
        label.fontSize = 48;
        label.fontStyle = FontStyle.Bold;
        label.color = Color.Lerp(color, Color.white, 0.2f);
        return label;
    }

    private static void Billboard(Transform t)
    {
        Camera camera = Camera.main;
        if (camera != null) t.rotation = Quaternion.LookRotation(t.position - camera.transform.position, camera.transform.up);
    }

    private static void SetActive(Component c, bool active)
    {
        if (c != null && c.gameObject.activeSelf != active) c.gameObject.SetActive(active);
    }

    private static Renderer FindRenderer(Transform[] parts, string name)
    {
        Transform t = parts.FirstOrDefault(p => p.name == name);
        return t != null ? t.GetComponent<Renderer>() : null;
    }

    private static Vector3 Center(List<Transform> pieces)
    {
        bool any = false;
        Bounds b = default;
        foreach (Transform piece in pieces)
        {
            Bounds pb = RendererBounds(piece);
            if (!any) { b = pb; any = true; } else b.Encapsulate(pb);
        }
        return any ? b.center : Vector3.zero;
    }

    private static Bounds RendererBounds(Transform t)
    {
        var r = t.GetComponent<Renderer>();
        return r != null ? r.bounds : new Bounds(t.position, Vector3.zero);
    }

    private static Color? ReadColor(Transform t)
    {
        var r = t != null ? t.GetComponent<Renderer>() : null;
        if (r == null || r.sharedMaterial == null) return null;
        Material m = r.sharedMaterial;
        foreach (string property in new[] { "baseColorFactor", "_BaseColor", "_Color" })
            if (m.HasProperty(property)) return m.GetColor(property);
        return null;
    }
}
