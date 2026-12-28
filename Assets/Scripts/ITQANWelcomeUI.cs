using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using Unity.XR.CoreUtils;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.UI;
using TMPro;

/// <summary>
/// Attach to the Welcome Canvas (GameObject > XR > UI Canvas).
/// Builds every ITQAN station screen at runtime (welcome, briefing,
/// consultation HUD, examination menu, end confirmation, completion and
/// feedback), sizes each phase for comfortable VR reading, and drives the
/// station timer and session hand-off. Visual design: warm ivory cards,
/// copper accents, rounded geometry, one idea per card.
/// </summary>
[RequireComponent(typeof(Canvas))]
public partial class ITQANWelcomeUI : MonoBehaviour
{
    internal const string TutorialScene = "Assets/Scenes/Tutorial.unity";
    private const string Case01Scene = OSCECaseProfile.Case01Scene;
    private static bool openBriefingOnNextLoad;

    [System.Serializable]
    private sealed class PracticeCase
    {
        public string label = "CASE 01";
        public string scene = Case01Scene;
    }

    [SerializeField] private ITQANTutorialController practiceTutorial;
    [SerializeField] private PracticeCase[] practiceCases = { new PracticeCase() };

    private bool practiceEndAvailable;
    private Button endStationButton;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetNavigation() => openBriefingOnNextLoad = false;

    [Header("Branding")]
    [SerializeField] private Sprite logoSprite;
    [SerializeField] private TMP_FontAsset poppinsRegular;
    [SerializeField] private TMP_FontAsset poppinsSemiBold;
    [Tooltip("Used when the Poppins assets are not assigned (e.g. Inter-Regular SDF).")]
    [SerializeField] private TMP_FontAsset uiFont;
    [SerializeField] private string caseLabel = "CASE NO. 01";

    [Header("When START is pressed")]
    [Tooltip("Leave EMPTY to stay in this scene and just show/hide objects below")]
    [SerializeField] private string consultationScene = "";
    [Tooltip("Objects to turn ON (e.g. the Station Timer canvas)")]
    [SerializeField] private GameObject[] showOnStart;
    [Tooltip("Objects to turn OFF (this welcome canvas always hides itself)")]
    [SerializeField] private GameObject[] hideOnStart;
    public UnityEvent onStart;

    [Header("Move the user when START is pressed (optional)")]
    [Tooltip("Empty object where the user should stand. Its blue (forward) arrow is the direction they will face. Place it on the floor.")]
    [SerializeField] private Transform userStartPoint;
    [Tooltip("Leave empty to find the XR Origin automatically")]
    [SerializeField] private XROrigin xrOrigin;

    [Header("Placement (VR)")]
    [Tooltip("ON: keep the position, rotation, size and scale you set on the canvas in the scene. OFF: the script sizes it and places it in front of the user.")]
    [SerializeField] private bool keepSceneTransform = true;
    [Tooltip("Leave empty to use Camera.main")]
    [SerializeField] private Transform head;
    [SerializeField] private float distance = 1.6f;
    [SerializeField] private float heightOffset = -0.05f;
    [Tooltip("Panel width in meters")]
    [SerializeField] private float worldWidth = 1.4f;
    [Tooltip("Wait for headset tracking before placing the panel")]
    [SerializeField] private float placementDelay = 0.3f;

    [Header("Appearance")]
    [Range(0.1f, 1f)]
    [Tooltip("Card opacity. Kept high: translucent text panels are hard to read in VR.")]
    [SerializeField] private float panelOpacity = 0.97f;
    [Tooltip("Draw ITQAN panels on top of scene geometry so the patient or furniture can never cut through a card or button.")]
    [SerializeField] private bool drawUiOnTopOfScene = true;
    [SerializeField] private float fadeTime = 0.5f;

    [Header("Consultation HUD")]
    [Tooltip("Length of the station countdown in seconds.")]
    [Min(1f)]
    [SerializeField] private float stationDurationSeconds = 900f;
    [Tooltip("World-space distance used when the consultation HUD is anchored at station start.")]
    [Min(0.8f)]
    [SerializeField] private float consultationHudDistance = 1.35f;
    [Tooltip("World width in meters of the 1000-unit layout during the consultation (smaller = more compact HUD).")]
    [Min(0.5f)]
    [SerializeField] private float consultationLayoutWorldWidth = 1.6f;

    [Tooltip("Position of the timer and end confirmation within the consultation layout.")]
    [SerializeField] private Vector2 consultationDockPosition = new Vector2(330f, -10f);
    [Tooltip("Position of the examination menu within the consultation layout.")]
    [SerializeField] private Vector2 examinationMenuPosition = new Vector2(-437f, -10f);

    [Header("Bedside Examination View")]
    [Tooltip("Distance from the patient used for the fixed bedside examination viewpoint.")]
    [Min(0.6f)]
    [SerializeField] private float bedsideCloseDistance = 0.85f;
    [Tooltip("Small height adjustment after centering the view between the patient's chest and head.")]
    [SerializeField] private float bedsideEyeHeightOffset = 0.05f;
    [Tooltip("Distance of the bedside instructions from the student's viewpoint.")]
    [Min(0.45f)]
    [SerializeField] private float bedsideUiDistance = 0.60f;
    [Tooltip("Vertical offset of the bedside controls from eye height. Negative keeps them below the examination area.")]
    [SerializeField] private float bedsideUiHeightOffset = -0.05f;
    [Tooltip("World width of the bedside controls layout. Kept compact so it remains clear of the patient.")]
    [Min(0.65f)]
    [SerializeField] private float bedsideLayoutWorldWidth = 0.92f;

    [Header("Post-station UI")]
    [Tooltip("Distance from the headset captured once when the station ends. The panel remains fixed in the room after placement.")]
    [Min(0.5f)]
    [SerializeField] private float postStationUiDistance = 0.85f;
    [Tooltip("Vertical offset from headset height for the completion and feedback panels.")]
    [SerializeField] private float postStationUiHeightOffset = 0.05f;
    [Tooltip("World width in meters of the 1000-unit layout for completion and feedback screens.")]
    [Min(0.5f)]
    [SerializeField] private float postStationLayoutWorldWidth = 0.97f;

    [Header("Conversation Panel")]
    [Tooltip("The Convai world-space transcript canvas. Leave empty to find it automatically. It is shown only during the consultation.")]
    [SerializeField] private GameObject conversationPanel;
    [Tooltip("Show Convai developer controls (settings shortcut on the transcript panel). Keep OFF for student sessions. Patient communication is unaffected.")]
    [SerializeField] private bool showConvaiDebugControls;
    [Tooltip("At station start, move the transcript to the left of the student's view (mirroring the timer dock) so it never overlaps the patient.")]
    [SerializeField] private bool anchorConversationPanelBesideHud = true;
    [Tooltip("Horizontal offset in meters from the consultation anchor (negative = student's left).")]
    [SerializeField] private float conversationPanelOffset = -0.70f;
    [Tooltip("Vertical drop in metres when the transcript is docked beside the consultation HUD.")]
    [SerializeField] private float conversationPanelDrop = 0.06f;
    [Tooltip("Width in meters of the transcript panel when anchored.")]
    [Min(0.2f)]
    [SerializeField] private float conversationPanelWorldWidth = 0.55f;
    [Tooltip("Restyle the Convai transcript panel in ITQAN colours and VR-readable text sizes.")]
    [SerializeField] private bool themeConversationPanel = true;

    [Header("Station Completion")]
    [Tooltip("Invoked once when the student confirms END STATION or the timer reaches 00:00. Connect the evaluator here without coupling it to this UI.")]
    public UnityEvent onStationCompleted = new UnityEvent();

    [Header("Examination Menu Integration")]
    [Tooltip("Optional fixed anchor for the examination board beside the bed.")]
    [SerializeField] private Transform examinationBoardAnchor;
    [SerializeField] private bool vitalSignsAvailable;
    [SerializeField] private bool cardiovascularExaminationAvailable;
    [SerializeField] private bool respiratoryExaminationAvailable;
    [SerializeField] private StethoscopeContactSensor stethoscope;
    [SerializeField] private PulseOximeterPatientReadout pulseOximeter;
    [Tooltip("Authored visual used by the runtime blood-pressure controller. The functional collider remains on the generated root.")]
    [SerializeField] private GameObject bloodPressureCuffVisualPrefab;
    private ForeheadThermometerReadout thermometer;
    private ECGLeadPlacement ecg;
    private bool temperatureAvailable;
    private bool ecgAvailable;
    public UnityEvent onVitalSignsRequested = new UnityEvent();
    public UnityEvent onCardiovascularExaminationRequested = new UnityEvent();
    public UnityEvent onRespiratoryExaminationRequested = new UnityEvent();

#if UNITY_EDITOR
    [Header("Editor-only Feedback Testing")]
    [Tooltip("Allows explicitly labelled placeholder items to be loaded from the component context menu for layout testing. Never used in a player build.")]
    [SerializeField] private bool enableEditorOnlyFeedbackTestData;
#endif

    // ------------------------------------------------------------ design tokens

    private const float CanvasW = 1000f;
    private const float CanvasH = 600f;

    // Official ITQAN palette (see brand/tokens.json in the web project). Cream
    // surfaces, brown type and brand marks, teal only for interactive, selected
    // and progress states. Status colours (sage, terracotta, amber) are unchanged.
    private static readonly Color Ink = Hex("#552D18");             // brand brown, 10.8:1 on cream
    private static readonly Color InkSoft = Hex("#6B4733");         // brown-700
    private static readonly Color Muted = Hex("#7A5A47");           // brown-600, 5.7:1 on cream
    private static readonly Color Brand = Ink;
    private static readonly Color BrandTint = Hex("#F0E5D8");
    private static readonly Color Accent = Hex("#1E797B");          // brand teal
    private static readonly Color AccentHover = Hex("#186567");
    private static readonly Color AccentPressed = Hex("#145658");
    private static readonly Color AccentText = Hex("#17676A");      // teal text on tints, 5.6:1
    private static readonly Color AccentTint = Hex("#E3EFED");
    private static readonly Color AccentTintHover = Hex("#D2E6E3");
    private static readonly Color AccentTintPressed = Hex("#C2DDD9");
    private static readonly Color Surface = Hex("#F9F4EC");         // brand cream
    private static readonly Color SurfaceRaised = Hex("#FFFDF9");
    private static readonly Color Sand = Hex("#EFE5D8");            // also the baked instrument-icon plate
    private static readonly Color Line = Hex("#D9C8B4");
    private static readonly Color Ivory = Hex("#FFFDF9");           // label on teal, 5.1:1
    private static readonly Color Sage = Hex("#5E7D5A");
    private static readonly Color SageTint = Hex("#E3ECDD");
    private static readonly Color Terracotta = Hex("#A64A35");
    private static readonly Color TerracottaHover = Hex("#BD5B44");
    private static readonly Color TerracottaPressed = Hex("#86392A");
    private static readonly Color TerracottaTint = Hex("#F6E0D8");
    private static readonly Color Amber = Hex("#A8772F");
    private static readonly Color AmberTint = Hex("#F6EAD3");

    private enum ButtonStyle { Primary, Secondary, Ghost, Danger }
    private enum IconKind
    {
        Check, Alert, ChevronRight, ChevronLeft, Close,
        Clock, Person, Plus, List, Mic, Pulse, Gauge, Hand, Target
    }
    private enum FeedbackTab { Overview = 0, Strengths = 1, Mistakes = 2, Recommendations = 3 }

    // ------------------------------------------------------------------ state

    private Sprite panelShape;      // 28 px rounded card
    private Sprite smallShape;      // 14 px rounded chip / tile
    private Sprite buttonShape;     // pill
    private Sprite circleShape;     // full circle (Simple)
    private Sprite shadowShape;     // soft feathered shadow
    private Sprite ringShape;       // 270-degree arc for the loading spinner
    private CanvasGroup group;
    private RectTransform generatedRoot;
    private Vector3 preStationRootScale = Vector3.one;
    private Button startButton;
    private Button beginStationButton;
    private GameObject welcomePage;
    private GameObject briefingPage;
    private GameObject consultationHudPage;
    private GameObject examinationBoard;
    private GameObject examinationMenuPage;
    private GameObject endConfirmationPage;
    private GameObject completionPage;
    private GameObject feedbackPage;
    private GameObject serializedWelcomePanel;
    private GameObject settingsButtonObject;
    private GameObject settingsPanelObject;
    private CanvasGroup settingsBackdropGroup;
    private CanvasGroup settingsTriggerGroup;
    private bool settingsModalOpen;
    private TextMeshProUGUI timerText;
    private TextMeshProUGUI timerWarningText;
    private Image timerPanelImage;
    private Image timerBarFill;
    private float timerBarWidth;
    private OSCEExaminationLog examinationLog;
    private OSCEExaminationRuntimeBridge examinationBridge;
    private OSCEPhysicalExaminationController physicalExaminationController;
    private OSCEEvaluationSessionData evaluationSessionData;
    private Coroutine timerRoutine;
    private float remainingStationSeconds;
    private float stationElapsedSeconds;
    private bool stationActive;
    private bool stationCompleted;
    private bool starting;
    private bool exitedToEmptyRoom;
    private OSCEFeedbackDisplayState feedbackState = OSCEFeedbackDisplayState.Unavailable;
    private OSCEFeedbackData feedbackData;
    private string feedbackErrorMessage;
    private bool showingEditorOnlyTestData;
    private TMP_FontAsset runtimeFallbackFont;
    private Material overlayImageMaterial;
    private readonly Dictionary<Material, Material> overlayFontMaterials =
        new Dictionary<Material, Material>();
    private bool examMenuHidTranscript;
    private TextMeshProUGUI bedsideStatusText;
    private Image bedsideProgressFill;
    private const float BedsideProgressWidth = 340f;
    private BedsideExam? activeBedsideExam;
    private Pose bloodPressureDeskPose;
    private Pose thermometerDeskPose;
    private Pose ecgDeskPose;
    private bool bedsideViewActive;
    private RectTransform transcriptContent;
    private GameObject bedsideControls;
    private TextMeshProUGUI bedsideInstructions;
    private int styledTranscriptChildren = -1;

    // completion page
    private TextMeshProUGUI completionMetaText;
    private Transform bedsideTool;
    private Pose bedsideToolRestPose;
    private Pose stethoscopeDeskPose;
    private Pose oximeterDeskPose;

    // feedback page
    private TextMeshProUGUI feedbackEditorTestBanner;
    private Image feedbackBannerPill;
    private bool bedsideHidTranscript;
    private GameObject feedbackStateRoot;
    private Pose consultationOriginPose;
    private Pose consultationCanvasPose;
    private Quaternion consultationCameraRotation;
    private RectTransform feedbackSpinner;
    private GameObject feedbackErrorIcon;
    private TextMeshProUGUI feedbackStateTitle;
    private TextMeshProUGUI feedbackStateText;
    private GameObject feedbackBrowseRoot;
    private readonly Button[] tabButtons = new Button[4];
    private readonly TextMeshProUGUI[] tabLabels = new TextMeshProUGUI[4];
    private RectTransform overviewRoot;
    private GameObject cardRoot;
    private Image cardAccent;
    private Image cardBadge;
    private readonly GameObject[] cardGlyphs = new GameObject[3];
    private TextMeshProUGUI cardEyebrow;
    private TextMeshProUGUI cardTitle;
    private TextMeshProUGUI cardBody;
    private Button prevButton;
    private Image cardTypePill;
    private TextMeshProUGUI cardTypeLabel;
    private int currentCardPage;
    private int currentCardPageCount = 1;
    private TextMeshProUGUI examinationInstruction;
    private Button nextButton;
    private TextMeshProUGUI nextLabel;
    private TextMeshProUGUI counterText;
    private RectTransform dotsRoot;
    private readonly List<Image> dots = new List<Image>();
    private FeedbackTab currentTab = FeedbackTab.Overview;
    private int currentCardIndex;

    private const int MaxDots = 10;

    // ---------------------------------------------------------------- setup

    private IEnumerator Start()
    {
        examinationLog = FindFirstObjectByType<OSCEExaminationLog>(FindObjectsInactive.Include);
        examinationBridge = OSCEExaminationRuntimeBridge.Attach(examinationLog);
        physicalExaminationController = OSCEPhysicalExaminationController.Attach(
            examinationLog, examinationBridge, bloodPressureCuffVisualPrefab);
        if (physicalExaminationController != null)
            physicalExaminationController.InstructionChanged += UpdateBedsideInstruction;
        evaluationSessionData =
            FindFirstObjectByType<OSCEEvaluationSessionData>(FindObjectsInactive.Include);
        DetectRuntimeExaminationAvailability();
        if (stethoscope && stethoscope.Equipment)
            stethoscopeDeskPose = new Pose(
                stethoscope.Equipment.position, stethoscope.Equipment.rotation);
        if (pulseOximeter)
            oximeterDeskPose = new Pose(
                pulseOximeter.transform.position, pulseOximeter.transform.rotation);
        if (thermometer)
            thermometerDeskPose = new Pose(
                thermometer.transform.position, thermometer.transform.rotation);
        if (ecg)
            ecgDeskPose = new Pose(ecg.transform.position, ecg.transform.rotation);
        SetExaminationToolsActive(false);
        SetupCanvas();
        BuildUI();
        ITQANFeedback.AudioQuietRequested = IsClinicalAudioActive;

        // Before the station: no conversation panel, no device readouts.
        ApplyConvaiDebugVisibility();
        SetConversationPanelVisible(false);
        SetExaminationReadoutsSuppressed(true);

        group.alpha = 0f;

        // Headset tracking needs a moment before head.position is valid.
        yield return new WaitForSeconds(placementDelay);

        if (!UnityEngine.XR.XRSettings.isDeviceActive)
            FitToDesktopView();
        else if (!keepSceneTransform)
            PlaceInFrontOfUser();

        if (practiceTutorial)
        {
            welcomePage.SetActive(false);
            SetPreStationSceneUiActive(false);
            AnchorConsultationCanvasInWorld();
            group.alpha = 1f;
            practiceTutorial.Begin(this, generatedRoot, xrOrigin, userStartPoint, stethoscope, ResolveFontAsset(false));
            yield break;
        }

        if (openBriefingOnNextLoad)
        {
            // Arrived from the ITQAN home menu: sponsors, then the case briefing.
            openBriefingOnNextLoad = false;
            enteredFromHome = true;
            ShowSponsorThanksThen(ShowBriefing);
        }
        else
        {
            ShowSponsorThanksThen(() =>
            {
                welcomePage.SetActive(true);
                if (settingsButtonObject != null) settingsButtonObject.SetActive(true);
                PlayWelcomeIntro();
            });
        }

        yield return Fade(0f, 1f, fadeTime);
    }

    private void Update()
    {
        if (feedbackSpinner != null && feedbackSpinner.gameObject.activeInHierarchy)
            feedbackSpinner.Rotate(0f, 0f, -240f * Time.unscaledDeltaTime);

        if (stationActive && !UsesSubtitles)
            StyleNewTranscriptMessages();
        if (bedsideViewActive)
            RefreshBedsideProgress();
        UpdateRedesignedUi();
    }

    private void SetupCanvas(bool editorPreview = false)
    {
        Canvas canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        if (head == null && Camera.main != null)
            head = Camera.main.transform;

        if (canvas.worldCamera == null)
            canvas.worldCamera = Camera.main;

        // 1000 x 600 canvas units -> worldWidth meters
        if (!keepSceneTransform)
        {
            RectTransform rt = (RectTransform)transform;
            rt.sizeDelta = new Vector2(CanvasW, CanvasH);
            rt.localScale = Vector3.one * (worldWidth / CanvasW);
        }

        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();

        if (editorPreview)
            return;

        // VR pointer raycasting instead of the mouse raycaster
        GraphicRaycaster normal = GetComponent<GraphicRaycaster>();
        if (normal == null) normal = gameObject.AddComponent<GraphicRaycaster>();
        normal.enabled = !UnityEngine.XR.XRSettings.isDeviceActive;

        if (GetComponent<TrackedDeviceGraphicRaycaster>() == null)
            gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();

        if (FindFirstObjectByType<XRUIInputModule>() == null)
        {
            Debug.LogWarning(
                "No XR UI Input Module found. Buttons won't respond to VR " +
                "controllers. Select the EventSystem and replace the " +
                "Standard Input Module with XR UI Input Module.");
        }
    }

    /// <summary>
    /// Without a headset nobody can look down at a panel fixed in the room, so
    /// centre it in the Game view, far enough away that all of it fits with room
    /// to spare (also when the Game view is zoomed to 1.5x). Headset unaffected.
    /// </summary>
    private void FitToDesktopView()
    {
        Camera view = Camera.main;
        if (view == null || generatedRoot == null) return;

        const float share = 0.62f; // part of the view the layout may fill
        float unit = Mathf.Abs(generatedRoot.lossyScale.x);
        float halfHeight = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float fitHeight = CanvasH * unit / (2f * halfHeight * share);
        float fitWidth = CanvasW * unit / (2f * halfHeight * Mathf.Max(view.aspect, 0.1f) * share);
        Transform eye = view.transform;
        transform.SetPositionAndRotation(
            eye.position + eye.forward * Mathf.Max(fitHeight, fitWidth), eye.rotation);
    }

    private void PlaceInFrontOfUser()
    {
        if (head == null) return;

        // Flatten to the horizontal plane so the panel stays upright
        Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 pos = head.position + fwd * distance;
        pos.y = head.position.y + heightOffset;

        transform.position = pos;
        transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
    }

    private void AnchorConsultationCanvasInWorld(Transform facing = null)
    {
        if (head == null && Camera.main != null)
            head = Camera.main.transform;
        if (head == null)
            return;

        // Capture the student's forward direction once. The consultation UI
        // then remains stable in the room instead of following every head turn.
        Vector3 forward = Vector3.ProjectOnPlane(facing ? facing.forward : head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.forward;
        forward.Normalize();

        Vector3 hudPosition = head.position + forward * consultationHudDistance;
        hudPosition.y = head.position.y;

        // Reuse the existing XR-enabled world-space canvas. Detaching it avoids
        // both a duplicate canvas and a distracting head-locked consultation UI.
        transform.SetParent(null, true);
        transform.position = hudPosition;
        transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        ApplyLayoutWorldWidth(consultationLayoutWorldWidth);
    }

    private void AnchorBedsideCanvasInWorld()
    {
        if (head == null && Camera.main != null)
            head = Camera.main.transform;
        if (head == null)
            return;

        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.forward;
        forward.Normalize();

        transform.SetParent(null, true);
        Vector3 position = head.position + forward * bedsideUiDistance;
        position.y = head.position.y + bedsideUiHeightOffset;
        transform.SetPositionAndRotation(position,
            Quaternion.LookRotation(forward, Vector3.up));
        ApplyLayoutWorldWidth(bedsideLayoutWorldWidth);
    }

    private void AnchorPostStationCanvasInWorld()
    {
        if (head == null && Camera.main != null)
            head = Camera.main.transform;
        if (head == null)
            return;

        // Capture the current headset pose once. The opaque card sits in front
        // of the patient without turning into a head-locked display.
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.forward;
        forward.Normalize();

        transform.SetParent(null, true);
        Vector3 headPosition = head.position;
        transform.position = headPosition + forward * postStationUiDistance;
        transform.position = new Vector3(
            transform.position.x,
            headPosition.y + postStationUiHeightOffset,
            transform.position.z);
        transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        ApplyLayoutWorldWidth(postStationLayoutWorldWidth);

        Canvas canvas = GetComponent<Canvas>();
        if (canvas != null)
        {
            canvas.overrideSorting = true;
            canvas.sortingOrder = 100;
        }
    }

    /// <summary>Scales the generated 1000-unit layout to a target width in meters.</summary>
    private void ApplyLayoutWorldWidth(float meters)
    {
        if (generatedRoot == null)
            return;

        float canvasScale = Mathf.Abs(transform.lossyScale.x);
        if (canvasScale < 1e-6f || meters <= 0f)
            return;

        generatedRoot.localScale = Vector3.one * (meters / (CanvasW * canvasScale));
    }

    // ------------------------------------------------------------- building

    private void BuildUI()
    {
        // These serialized controls belong only to the pre-station screens.
        // Cache them so the canvas can stay alive for the consultation HUD.
        serializedWelcomePanel = FindDirectChild("Welcome Panel");
        settingsButtonObject = FindDirectChild("SettingsButton");
        settingsPanelObject = FindDirectChild("Setting panel");

        // Remove any previously generated UI
        Transform old = transform.Find("Generated Welcome UI");
        if (old != null)
        {
            old.gameObject.SetActive(false);
            Destroy(old.gameObject);
        }

        panelShape = MakeRoundedSprite(28);
        smallShape = MakeRoundedSprite(14);
        buttonShape = MakeRoundedSprite(32);
        circleShape = MakeRoundedSprite(64);
        shadowShape = MakeRoundedSprite(44, 30f);
        ringShape = MakeRingSprite();
        fullRingShape = MakeFullRingSprite();

        if (drawUiOnTopOfScene)
        {
            Shader uiShader = Shader.Find("UI/Default");
            if (uiShader != null)
            {
                overlayImageMaterial = new Material(uiShader) { name = "ITQAN UI Overlay" };
                overlayImageMaterial.SetInt("unity_GUIZTestMode",
                    (int)UnityEngine.Rendering.CompareFunction.Always);
            }
        }

        RectTransform root = AddRect(
            "Generated Welcome UI", transform,
            new Vector2(CanvasW, CanvasH), Vector2.zero);
        generatedRoot = root;

        // Keep serialized controls (Settings button and modal) above the
        // generated cards so they are never hidden behind them.
        root.SetAsFirstSibling();

        // If you sized the canvas yourself (e.g. 2000 x 1200), scale the
        // generated UI up to fill it so it keeps its proportions.
        if (keepSceneTransform)
        {
            Rect r = ((RectTransform)transform).rect;
            float fit = Mathf.Min(r.width / CanvasW, r.height / CanvasH);
            if (fit > 0.01f) root.localScale = Vector3.one * fit;
        }
        preStationRootScale = root.localScale;

        // The generated welcome card replaces the old serialized backdrop,
        // which otherwise shows as a second translucent frame.
        if (serializedWelcomePanel != null)
            serializedWelcomePanel.SetActive(false);

        welcomePage = AddRect(
            "Welcome Page", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        briefingPage = AddRect(
            "Student Briefing Page", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        consultationHudPage = AddRect(
            "Consultation HUD", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        examinationMenuPage = AddRect(
            "Examination Menu", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        endConfirmationPage = AddRect(
            "End Station Confirmation", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        completionPage = AddRect(
            "Station Completion Page", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        feedbackPage = AddRect(
            "Performance Feedback Page", root, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;

        BuildWelcomePage(welcomePage.transform);
        BuildBriefingPage(briefingPage.transform);
        BuildConsultationHud(consultationHudPage.transform);
        BuildExaminationBoard();
        BuildExaminationMenu(examinationMenuPage.transform);
        BuildEndConfirmationPage(endConfirmationPage.transform);
        BuildCompletionPage(completionPage.transform);
        BuildFeedbackPage(feedbackPage.transform);

        StyleSerializedSettingsButton(root.localScale.x);
        if (settingsPanelObject != null && settingsPanelObject.TryGetComponent(out SettingsManager settings))
        {
            // An independent group keeps page animation and navigation state intact.
            settingsBackdropGroup = root.gameObject.AddComponent<CanvasGroup>();
            if (settingsButtonObject != null)
            {
                settingsTriggerGroup = settingsButtonObject.GetComponent<CanvasGroup>();
                if (settingsTriggerGroup == null) settingsTriggerGroup = settingsButtonObject.AddComponent<CanvasGroup>();
            }
            settings.BindWelcomeModal(SetSettingsModalOpen);
        }

        remainingStationSeconds = stationDurationSeconds;
        UpdateTimerDisplay();

        briefingPage.SetActive(false);
        consultationHudPage.SetActive(false);
        examinationMenuPage.SetActive(false);
        endConfirmationPage.SetActive(false);
        completionPage.SetActive(false);
        feedbackPage.SetActive(false);
    }

    private void BuildWelcomePage(Transform page)
    {
        BuildRedesignedWelcome(page);
    }

    private void BuildBriefingPage(Transform page)
    {
        BuildCaseBriefingAndInstructions(page);
    }

    private void BuildConsultationHud(Transform page)
    {
        BuildRedesignedConsultationHud(page);
    }

    private void BuildExaminationBoard()
    {
        if (examinationBoardAnchor == null)
            return;

        Vector2 size = new Vector2(640f, 430f);
        examinationBoard = new GameObject("Physical Examination Board", typeof(RectTransform), typeof(Canvas));
        examinationBoard.layer = gameObject.layer;
        RectTransform board = (RectTransform)examinationBoard.transform;
        board.SetParent(examinationBoardAnchor, false);
        board.sizeDelta = size;
        board.localScale = Vector3.one * 0.001f;

        Canvas canvas = examinationBoard.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = GetComponent<Canvas>().worldCamera;
        examinationBoard.AddComponent<GraphicRaycaster>().enabled = !UnityEngine.XR.XRSettings.isDeviceActive;
        examinationBoard.AddComponent<TrackedDeviceGraphicRaycaster>();

        Image panel = AddCard("Board", board, size, Vector2.zero, SurfaceRaised);
        AddText("Title", panel.transform, "Physical Examination", 38f,
            new Vector2(550f, 58f), new Vector2(0f, 158f), Ink, true);
        AddImage("Divider", panel.transform, new Vector2(544f, 3f), new Vector2(0f, 112f), Line);

        AddLeftControllerIcon(panel.transform, new Vector2(-191f, 5f));
        AddText("Grip Instructions", panel.transform, "SQUEEZE LEFT GRIP", 29f,
            new Vector2(360f, 42f), new Vector2(-76f, 64f), Ink, true, TextAlignmentOptions.MidlineLeft)
            .rectTransform.pivot = new Vector2(0f, 0.5f);
        AddText("Tool Instructions", panel.transform,
            "Hold to grab either tool.\nHand tracking: pinch and hold.\nMove the tool to the blue ring.", 22f,
            new Vector2(360f, 108f), new Vector2(-76f, -16f), InkSoft, false, TextAlignmentOptions.MidlineLeft)
            .rectTransform.pivot = new Vector2(0f, 0.5f);

        AddButton("Open Examination Menu", panel.transform, "EXAMINATION MENU",
            new Vector2(285f, 64f), new Vector2(0f, -156f), ButtonStyle.Secondary,
            ShowExaminationMenu, 20f);

        // Let room geometry occlude this fixed board.
        foreach (Image image in board.GetComponentsInChildren<Image>())
            image.material = null;
        foreach (TextMeshProUGUI text in board.GetComponentsInChildren<TextMeshProUGUI>())
            if (text.font != null) text.fontSharedMaterial = text.font.material;
        examinationBoard.SetActive(false);
    }

    private void AddLeftControllerIcon(Transform parent, Vector2 position)
    {
        RectTransform icon = AddRect("Left Controller", parent, new Vector2(195f, 182f), position);
        AddImage("Controller Background", icon, new Vector2(195f, 182f), Vector2.zero, BrandTint, smallShape);
        AddImage("Tracking Ring", icon, new Vector2(90f, 90f), new Vector2(-19f, 38f), Ink, ringShape);
        Image handle = AddImage("Handle", icon, new Vector2(44f, 99f), new Vector2(-17f, -21f), Ink, buttonShape);
        handle.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -17f);
        Color gripBlue = Hex("#186BC2");
        AddImage("Grip Button", handle.transform, new Vector2(16f, 40f), new Vector2(20f, -4f),
            gripBlue, buttonShape);
        AddImage("Grip Callout Line", icon, new Vector2(30f, 4f), new Vector2(27f, -21f), gripBlue);
        AddText("Grip Callout", icon, "GRIP", 20f, new Vector2(60f, 30f), new Vector2(63f, -21f), gripBlue, true);
        AddImage("Thumbstick", icon, new Vector2(23f, 23f), new Vector2(-23f, 39f), Ink, circleShape);
        AddText("Left Label", icon, "L", 19f, new Vector2(28f, 26f), new Vector2(-19f, -40f), Ivory, true);
    }

    private void BuildExaminationMenu(Transform page)
    {
        if (UsesV3Layout)
        {
            BuildV3ExaminationMenu(page);
            return;
        }
        // Opens on the student's left, in the transcript's slot (the transcript
        // steps aside while the menu is open), mirroring the timer dock.
        Vector2 panelPosition = examinationMenuPosition;
        Image panel = AddCard("Examination Menu Panel", page, new Vector2(370f, 590f),
            panelPosition, WithAlpha(Surface, 0.99f));

        AddEyebrow("Examination Menu Eyebrow", panel.transform, "PHYSICAL EXAMINATION",
            new Vector2(320f, 20f), new Vector2(0f, 265f));

        // Heading area doubles as the instruction shown after a selection.
        AddImage("Examination Instruction Box", panel.transform, new Vector2(330f, 70f),
            new Vector2(0f, 222f), BrandTint, smallShape);
        examinationInstruction = AddText("Examination Instruction", panel.transform,
            DefaultExaminationPrompt, 20, new Vector2(310f, 62f), new Vector2(0f, 222f), Ink, true);
        examinationInstruction.textWrappingMode = TextWrappingModes.Normal;
        examinationInstruction.enableAutoSizing = true;
        examinationInstruction.fontSizeMin = 12f;
        examinationInstruction.fontSizeMax = 20f;
        examinationInstruction.overflowMode = TextOverflowModes.Ellipsis;

        // Only instruments the scene can actually observe are offered as available.
        ExaminationAvailability pulse = vitalSignsAvailable
            ? ExaminationAvailability.Available : ExaminationAvailability.Unavailable;
        ExaminationAvailability lungs = respiratoryExaminationAvailable
            ? ExaminationAvailability.Available : ExaminationAvailability.Unavailable;
        ExaminationAvailability heart = cardiovascularExaminationAvailable
            ? ExaminationAvailability.Available : ExaminationAvailability.Unavailable;

        bool guidedSupported = physicalExaminationController != null;
        foreach (string criterionId in new[] { "P01", "P02", "P03", "P05", "P06", "P07", "P08", "P11" })
            guidedSupported &= physicalExaminationController != null &&
                               physicalExaminationController.SupportsCriterion(criterionId);
        ExaminationAvailability guided = guidedSupported
            ? ExaminationAvailability.Available
            : ExaminationAvailability.Unavailable;

        AddExaminationOption(panel.transform, 1, "Guided physical exam", guided,
            new Vector2(0f, 153f), () => SelectExamination(
                "Guided Physical Examination", guided == ExaminationAvailability.Available,
                null,
                guided == ExaminationAvailability.Available
                    ? "Follow the highlighted anatomical targets for inspection, peripheral, pulse, neck, precordial and ankle examinations."
                    : NotAvailableInstruction,
                BedsideExam.Guided));

        AddExaminationOption(panel.transform, 2, "Pulse oximetry", pulse,
            new Vector2(0f, 99f), () => SelectExamination(
                "Pulse Oximetry", pulse == ExaminationAvailability.Available, onVitalSignsRequested,
                pulse == ExaminationAvailability.Available
                    ? "Ask the patient to hold out a finger, then grip the oximeter and clip it onto the raised fingertip."
                    : NotAvailableInstruction,
                BedsideExam.Vitals));
        AddExaminationOption(panel.transform, 3, "Lung auscultation", lungs,
            new Vector2(0f, 45f), () => SelectExamination(
                "Lung Auscultation", lungs == ExaminationAvailability.Available,
                onRespiratoryExaminationRequested,
                lungs == ExaminationAvailability.Available
                    ? "Grip the stethoscope and hold it on the left, then the right lung zone for 2 seconds each."
                    : NotAvailableInstruction,
                BedsideExam.Lungs));
        AddExaminationOption(panel.transform, 4, "Heart auscultation", heart,
            new Vector2(0f, -9f), () => SelectExamination(
                "Heart Auscultation", heart == ExaminationAvailability.Available,
                onCardiovascularExaminationRequested,
                heart == ExaminationAvailability.Available
                    ? "Hold the stethoscope for 2 seconds at each highlighted aortic, pulmonary, tricuspid and mitral area."
                    : NotAvailableInstruction,
                BedsideExam.Heart));
        ExaminationAvailability bloodPressure = physicalExaminationController != null &&
            physicalExaminationController.SupportsCriterion("P04")
                ? ExaminationAvailability.Available
                : ExaminationAvailability.Unavailable;
        AddExaminationOption(panel.transform, 5, "Blood pressure", bloodPressure,
            new Vector2(0f, -63f), () => SelectExamination(
                "Blood Pressure", bloodPressure == ExaminationAvailability.Available, null,
                bloodPressure == ExaminationAvailability.Available
                    ? "Grip the cuff, place it on the highlighted left upper arm, and hold steady for 2 seconds."
                    : NotAvailableInstruction,
                BedsideExam.BloodPressure));

        ExaminationAvailability temperature = temperatureAvailable
            ? ExaminationAvailability.Limited
            : ExaminationAvailability.Unavailable;
        AddExaminationOption(panel.transform, 6, "Temperature", temperature,
            new Vector2(0f, -117f), () => SelectExamination(
                "Temperature", temperature != ExaminationAvailability.Unavailable, null,
                temperature != ExaminationAvailability.Unavailable
                    ? "Grip the thermometer and hold its sensor close to the highlighted forehead until the reading appears. This contextual test is not scored."
                    : NotAvailableInstruction,
                BedsideExam.Temperature));

        ExaminationAvailability electrocardiogram = ecgAvailable
            ? ExaminationAvailability.Limited
            : ExaminationAvailability.Unavailable;
        AddExaminationOption(panel.transform, 7, "12-lead ECG", electrocardiogram,
            new Vector2(0f, -171f), () => SelectExamination(
                "12-lead ECG", electrocardiogram != ExaminationAvailability.Unavailable, null,
                electrocardiogram != ExaminationAvailability.Unavailable
                    ? "Ask the patient to lie down, then attach every labelled lead to its matching highlighted position. This contextual test is not scored."
                    : NotAvailableInstruction,
                BedsideExam.Ecg));

        AddButton("Close Examination Menu Button", panel.transform, "CLOSE",
            new Vector2(200f, 44f), new Vector2(0f, -260f), ButtonStyle.Secondary,
            CloseExaminationMenu, 19f);
    }

    private enum ExaminationAvailability { Available, Limited, Unavailable }

    private const string DefaultExaminationPrompt = "Choose an examination";
    private const string NotAvailableInstruction = "Not available in this station.";

    private void BuildEndConfirmationPage(Transform page)
    {
        // The confirmation takes the timer dock's place (the dock hides while
        // it is open), so it stays beside the patient instead of over them.
        Vector2 panelPosition = UsesV3Layout ? V3ConsultationDockPosition : consultationDockPosition;
        Image panel = AddCard("Confirmation Panel", page, new Vector2(250f, 340f),
            panelPosition, WithAlpha(Surface, 0.99f));
        Transform p = panel.transform;

        AddIconBadge("Confirmation Icon", p, 56f, new Vector2(0f, 126f),
            AmberTint, Amber, IconKind.Alert);
        AddText("Confirmation Title", p, UsesV3Layout ? "Finish consultation?" : "End station?", 25,
            new Vector2(220f, 38f), new Vector2(0f, 76f), Ink, true);
        TextMeshProUGUI message = AddText("Confirmation Message", p,
            UsesV3Station ? "Continue to the two-minute clinical reasoning stage." :
                practiceTutorial ? "The practice consultation will finish." :
                "The consultation will finish and the station timer will stop.", 17,
            new Vector2(210f, 84f), new Vector2(0f, 14f), InkSoft);
        message.textWrappingMode = TextWrappingModes.Normal;
        message.lineSpacing = 6f;

        AddButton("Confirm End Station Button", p, UsesV3Layout ? "FINISH" : "END STATION",
            new Vector2(210f, 58f), new Vector2(0f, -68f), ButtonStyle.Danger,
            ConfirmEndStation, 18f);
        AddButton("Cancel End Station Button", p, "KEEP GOING",
            new Vector2(210f, 58f), new Vector2(0f, -134f), ButtonStyle.Secondary,
            CancelEndConfirmation, 18f);
    }

    private void BuildCompletionPage(Transform page)
    {
        BuildEvaluationStatusPage(page);
    }

    private void BuildFeedbackPage(Transform page)
    {
        Image card = AddCard("Feedback Card", page, new Vector2(880f, 540f), Vector2.zero,
            WithAlpha(Surface, 0.99f));
        Transform c = card.transform;

        // Header
        AddLogo("Feedback ITQAN Logo", c, new Vector2(130f, 38f), new Vector2(-352f, 232f), 24f);
        AddText("Feedback Heading", c, "Your results", 30,
            new Vector2(480f, 42f), new Vector2(0f, 238f), Ink, true);
        AddText("Feedback Case", c, caseLabel, 14,
            new Vector2(480f, 20f), new Vector2(0f, 210f), Muted, true).characterSpacing = 4f;
        AddCloseButton("Feedback Exit Button", c, new Vector2(400f, 232f));

        feedbackBannerPill = AddImage("Feedback Status Banner", c,
            new Vector2(600f, 30f), new Vector2(0f, 176f), AmberTint, buttonShape);
        feedbackEditorTestBanner = AddText(
            "Feedback Editor Test Banner", feedbackBannerPill.transform,
            "EDITOR-ONLY TEST DATA — NOT AN EVALUATION", 14,
            new Vector2(610f, 26f), Vector2.zero, Amber, true);
        feedbackEditorTestBanner.characterSpacing = 2f;
        // The banner is a short label only; long explanations go in the
        // wrapping notice on the Overview tab, so it can never overflow.
        feedbackEditorTestBanner.enableAutoSizing = true;
        feedbackEditorTestBanner.fontSizeMin = 10f;
        feedbackEditorTestBanner.fontSizeMax = 14f;
        feedbackEditorTestBanner.overflowMode = TextOverflowModes.Ellipsis;
        feedbackBannerPill.gameObject.SetActive(false);

        // Loading / error / unavailable state
        feedbackStateRoot = AddRect("Feedback State", c, new Vector2(800f, 300f),
            new Vector2(0f, -10f)).gameObject;
        Image spinner = AddImage("Loading Spinner", feedbackStateRoot.transform,
            new Vector2(72f, 72f), new Vector2(0f, 70f), Accent, ringShape);
        spinner.type = Image.Type.Simple;
        feedbackSpinner = spinner.rectTransform;
        feedbackErrorIcon = AddIconBadge("Error Icon", feedbackStateRoot.transform, 72f,
            new Vector2(0f, 70f), TerracottaTint, Terracotta, IconKind.Alert).gameObject;
        feedbackStateTitle = AddText("Feedback State Title", feedbackStateRoot.transform,
            "Feedback is not yet available", 27, new Vector2(700f, 40f), new Vector2(0f, 2f),
            Ink, true);
        feedbackStateText = AddText(
            "Feedback State Message", feedbackStateRoot.transform, string.Empty, 19,
            new Vector2(620f, 90f), new Vector2(0f, -66f), InkSoft, false, TextAlignmentOptions.Top);
        feedbackStateText.textWrappingMode = TextWrappingModes.Normal;
        feedbackStateText.overflowMode = TextOverflowModes.Ellipsis;
        feedbackStateText.lineSpacing = 6f;
        AddButton("Feedback State Back Button", feedbackStateRoot.transform, "BACK",
            new Vector2(200f, 56f), new Vector2(0f, -150f), ButtonStyle.Secondary, ShowCompletion, 18f);

        // Browsing UI (tabs + overview/card + navigation)
        feedbackBrowseRoot = AddRect("Feedback Browser", c, new Vector2(880f, 540f),
            Vector2.zero).gameObject;
        Transform b = feedbackBrowseRoot.transform;

        // Detail tabs are shown only for the secondary (detail) screens; the
        // overview stays concise and links into them with section buttons.
        feedbackTabTrack = AddRect("Detail Tabs", b, new Vector2(808f, 60f), new Vector2(0f, 115f)).gameObject;
        AddImage("Tab Track", feedbackTabTrack.transform, new Vector2(808f, 60f), Vector2.zero, Sand, buttonShape);
        string[] tabNames = { "Overview", ITQANWording.StrengthsTitle, ITQANWording.ImprovementsTitle, ITQANWording.RecommendationsTitle };
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            Button tab = AddButton("Tab " + tabNames[i], feedbackTabTrack.transform, tabNames[i],
                new Vector2(196f, 48f), new Vector2(-300f + i * 200f, 0f),
                ButtonStyle.Ghost, () => OpenTab((FeedbackTab)index), 17f);
            tabButtons[i] = tab;
            tabLabels[i] = tab.GetComponentInChildren<TextMeshProUGUI>();
            tabLabels[i].richText = true;
            tabLabels[i].characterSpacing = 0f;
            tabLabels[i].enableAutoSizing = true;
            tabLabels[i].fontSizeMin = 11f;
            tabLabels[i].fontSizeMax = 16f;
            tabLabels[i].rectTransform.sizeDelta = new Vector2(180f, 40f);
        }

        overviewRoot = AddRect("Overview", b, new Vector2(840f, 430f), new Vector2(0f, -28f));

        BuildFeedbackCard(b);

        // Navigation row (detail screens): returns to the concise overview.
        feedbackDetailBackButton = AddButton("Feedback Back Button", b, "OVERVIEW",
            new Vector2(170f, 58f), new Vector2(-340f, -212f), ButtonStyle.Secondary,
            () => OpenTab(FeedbackTab.Overview), 16f).gameObject;

        dotsRoot = AddRect("Progress Dots", b, new Vector2(300f, 14f), new Vector2(0f, -200f));
        for (int i = 0; i < MaxDots; i++)
        {
            Image dot = AddImage("Dot " + i, dotsRoot, new Vector2(10f, 10f), Vector2.zero, Line,
                circleShape);
            dot.type = Image.Type.Simple;
            dots.Add(dot);
        }
        counterText = AddText("Progress Counter", b, string.Empty, 15,
            new Vector2(200f, 22f), new Vector2(0f, -226f), Muted, true);

        prevButton = AddButton("Previous Card Button", b, string.Empty,
            new Vector2(58f, 58f), new Vector2(222f, -212f), ButtonStyle.Secondary, ShowPreviousCard);
        AddGlyph(prevButton.transform, 58f, AccentText, IconKind.ChevronLeft);
        nextButton = AddButton("Next Card Button", b, "NEXT",
            new Vector2(170f, 58f), new Vector2(345f, -212f), ButtonStyle.Primary, ShowNextCard, 18f);
        nextLabel = nextButton.GetComponentInChildren<TextMeshProUGUI>();

        AddButton("Feedback Home Button", page, "BACK TO CASES", new Vector2(260f, 52f),
            new Vector2(0f, -306f), ButtonStyle.Secondary, LeaveStation, 17f);

        RefreshFeedbackView();
    }

    private void BuildFeedbackCard(Transform parent)
    {
        Vector2 size = new Vector2(808f, 232f);
        Vector2 position = new Vector2(0f, -48f);
        // Border is the root so the whole card (border included) toggles together.
        Image border = AddImage("Feedback Card Item", parent, size + new Vector2(3f, 3f), position,
            Line, panelShape);
        Image card = AddImage("Card Surface", border.transform, size, Vector2.zero, SurfaceRaised,
            panelShape);
        cardRoot = border.gameObject;
        Transform t = card.transform;

        cardAccent = AddImage("Accent", t, new Vector2(8f, 180f), new Vector2(-392f, 0f), Sage,
            buttonShape);

        cardBadge = AddImage("Badge", t, new Vector2(50f, 50f), new Vector2(-350f, 76f), SageTint,
            circleShape);
        cardBadge.type = Image.Type.Simple;
        cardGlyphs[0] = AddGlyph(cardBadge.transform, 50f, Sage, IconKind.Check);
        cardGlyphs[1] = AddGlyph(cardBadge.transform, 50f, Terracotta, IconKind.Alert);
        cardGlyphs[2] = AddGlyph(cardBadge.transform, 50f, Amber, IconKind.ChevronRight);

        cardEyebrow = AddText("Eyebrow", t, string.Empty, 14,
            new Vector2(300f, 20f), new Vector2(-160f, 92f), Sage, true, TextAlignmentOptions.Left);
        cardEyebrow.characterSpacing = 5f;

        // Finding type and priority live in their own label, never in the title.
        cardTypePill = AddImage("Finding Type", t, new Vector2(340f, 26f), new Vector2(205f, 92f),
            Sand, buttonShape);
        cardTypeLabel = AddText("Finding Type Label", cardTypePill.transform, string.Empty, 12,
            new Vector2(320f, 22f), Vector2.zero, InkSoft, true);
        cardTypeLabel.characterSpacing = 3f;
        cardTypeLabel.enableAutoSizing = true;
        cardTypeLabel.fontSizeMin = 9f;
        cardTypeLabel.fontSizeMax = 12f;
        cardTypeLabel.overflowMode = TextOverflowModes.Ellipsis;

        cardTitle = AddText("Title", t, string.Empty, 23,
            new Vector2(700f, 50f), new Vector2(35f, 56f), Ink, true, TextAlignmentOptions.Left);
        cardTitle.textWrappingMode = TextWrappingModes.Normal;
        cardTitle.enableAutoSizing = true;
        cardTitle.fontSizeMin = 16f;
        cardTitle.fontSizeMax = 23f;
        cardTitle.overflowMode = TextOverflowModes.Ellipsis;

        // Long explanations, evidence quotes and recommendations are split into
        // pages that Next/Previous step through, so nothing is cut off.
        cardBody = AddText("Body", t, string.Empty, 18,
            new Vector2(760f, 140f), new Vector2(8f, -42f), InkSoft, false, TextAlignmentOptions.TopLeft);
        cardBody.textWrappingMode = TextWrappingModes.Normal;
        cardBody.overflowMode = TextOverflowModes.Page;
        cardBody.richText = true;
        cardBody.lineSpacing = 4f;
    }

    private struct CardContent
    {
        public string Type;
        public string Title;
        public string Body;
    }

    private CardContent BuildCardContent(FeedbackTab tab, int index, string legacyText)
    {
        // Prefer the evaluator's structured items when they line up one-to-one
        // with the displayed list; otherwise parse the legacy text.
        List<OSCEStructuredFeedbackItem> structured = feedbackData == null || feedbackData.editorOnlyTestData
            ? null
            : tab == FeedbackTab.Strengths ? feedbackData.leadingStrengths
            : feedbackData.priorityImprovements;
        if (structured != null && structured.Count == ItemsFor(tab).Count &&
            index >= 0 && index < structured.Count && structured[index] != null)
            return StructuredCardContent(tab, structured[index]);

        return LegacyCardContent(legacyText);
    }

    private static CardContent StructuredCardContent(FeedbackTab tab, OSCEStructuredFeedbackItem item)
    {
        string priority = PriorityLabel(item.priority);
        string title = StudentTitle(item.title);
        if (tab == FeedbackTab.Recommendations)
        {
            string original = string.IsNullOrWhiteSpace(item.recommendation)
                ? null : item.recommendation.Trim();
            string body = original == null ? "No recommendation was provided for this item." : StudentBody(original, false);
            if (!string.IsNullOrWhiteSpace(item.suggestedWording))
                body += CardSection(ITQANWording.SuggestedWordingHeading, "“" + item.suggestedWording.Trim() + "”");
            body += OriginalSection(original, body);
            return new CardContent
            {
                Type = ITQANWording.IsNotCounted(item) ? ITQANWording.FindingKind(item)
                    : string.IsNullOrEmpty(priority) ? "HOW TO IMPROVE" : "HOW TO IMPROVE  /  " + priority,
                Title = title,
                Body = body
            };
        }

        string observedOriginal = string.IsNullOrWhiteSpace(item.observedBehavior)
            ? null : item.observedBehavior.Trim();
        string observed = observedOriginal == null
            ? "No explanation was provided for this item."
            : StudentBody(observedOriginal, true);
        // Evidence quotes are shown exactly as validated; only the heading is friendlier.
        if (!string.IsNullOrWhiteSpace(item.evidenceQuote))
            observed += CardSection(ITQANWording.EvidenceHeading(item.evidenceSource),
                "“" + item.evidenceQuote.Trim() + "”");
        observed += OriginalSection(observedOriginal, observed);

        string kind = ITQANWording.FindingKind(item);
        return new CardContent
        {
            Type = tab == FeedbackTab.Strengths || string.IsNullOrEmpty(priority) || ITQANWording.IsNotCounted(item)
                ? kind
                : kind + "  /  " + priority,
            Title = title,
            Body = observed
        };
    }

    private static string StudentTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title;
        return title.Trim() == "Manual safety review" ? "Safety review" : title.Trim();
    }

    /// <summary>Second-person, scannable presentation of one evaluator explanation.</summary>
    private static string StudentBody(string original, bool formatParts)
    {
        string text = ITQANWording.ToStudent(original);
        return formatParts ? ITQANWording.FormatParts(text, ColorUtility.ToHtmlStringRGB(Ink)) : text;
    }

    /// <summary>Keeps the evaluator's exact wording reachable (last card page) whenever it was rephrased.</summary>
    private static string OriginalSection(string original, string shown)
    {
        if (string.IsNullOrWhiteSpace(original)) return string.Empty;
        if (ITQANWording.ToStudent(original) == original.Trim()) return string.Empty;
        return "\n\n<size=72%><color=#" + ColorUtility.ToHtmlStringRGB(Muted) + "><b>" +
               ITQANWording.OriginalHeading + "</b>\n" + original + "</color></size>";
    }

    private static CardContent LegacyCardContent(string text)
    {
        string type = null;
        string remaining = text ?? string.Empty;
        Match tag = Regex.Match(remaining, @"^\[(?<kind>[^\]]{1,60})\]\s*");
        if (tag.Success)
        {
            type = tag.Groups["kind"].Value.Replace("•", "/").Trim().ToUpperInvariant();
            remaining = remaining.Substring(tag.Length);
        }

        SplitFeedbackItem(remaining, out string title, out string body);
        string evidence = null, wording = null;
        body = TakeSection(body, " Suggested wording (not transcript evidence): ", out wording);
        body = TakeSection(body, " Evidence: ", out evidence);
        string original = body;
        body = StudentBody(body, true);
        if (!string.IsNullOrEmpty(evidence)) body += CardSection("EVIDENCE", evidence);
        if (!string.IsNullOrEmpty(wording)) body += CardSection(ITQANWording.SuggestedWordingHeading, wording);
        body += OriginalSection(original, body);
        return new CardContent { Type = type, Title = StudentTitle(title), Body = body };
    }

    /// <summary>Splits a trailing labelled section off verbatim (never rephrased).</summary>
    private static string TakeSection(string body, string marker, out string section)
    {
        section = null;
        int at = body.IndexOf(marker, System.StringComparison.Ordinal);
        if (at < 0) return body;
        section = body.Substring(at + marker.Length).Trim();
        return body.Substring(0, at).Trim();
    }

    private static string CardSection(string heading, string content)
    {
        return "\n\n<size=80%><b><color=#" + ColorUtility.ToHtmlStringRGB(Brand) + ">" +
               heading + "</color></b></size>\n" + content;
    }
    private static string PriorityLabel(string priority)
    {
        switch ((priority ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "critical": return "CRITICAL PRIORITY";
            case "high": return "HIGH PRIORITY";
            case "medium": return "MEDIUM PRIORITY";
            case "low": return "LOW PRIORITY";
            default: return string.Empty;
        }
    }

    // ------------------------------------------------------- feedback views

    private void RefreshFeedbackView()
    {
        if (feedbackStateRoot == null || feedbackBrowseRoot == null)
            return;

        RefreshCompletionStatus();

        bool ready = feedbackState == OSCEFeedbackDisplayState.Ready &&
                     feedbackData != null && feedbackData.HasAnyItems();

        feedbackBrowseRoot.SetActive(ready);
        feedbackStateRoot.SetActive(!ready);

        bool incomplete = ready && IsIncompleteAssessment(feedbackData);
        bool showStatusBanner = ready &&
            (showingEditorOnlyTestData || incomplete ||
             !string.IsNullOrWhiteSpace(feedbackData?.statusMessage));
        feedbackBannerPill.gameObject.SetActive(showStatusBanner);
        if (showStatusBanner)
        {
            feedbackEditorTestBanner.text = showingEditorOnlyTestData
                ? "EDITOR-ONLY TEST DATA — NOT AN EVALUATION"
                : incomplete
                    ? IncompleteBannerLabel
                    : ShortBannerLabel(feedbackData.statusMessage);
            feedbackBannerPill.color = showingEditorOnlyTestData ? TerracottaTint : AmberTint;
            feedbackEditorTestBanner.color = showingEditorOnlyTestData ? Terracotta : Amber;
        }

        if (!ready)
        {
            bool loading = feedbackState == OSCEFeedbackDisplayState.Loading;
            bool error = feedbackState == OSCEFeedbackDisplayState.Error;
            feedbackSpinner.gameObject.SetActive(loading);
            feedbackErrorIcon.SetActive(error);

            switch (feedbackState)
            {
                case OSCEFeedbackDisplayState.Loading:
                    feedbackStateTitle.text = "Evaluating your consultation";
                    feedbackStateText.text =
                        "Your consultation is saved and being reviewed.";
                    break;
                case OSCEFeedbackDisplayState.Error:
                    feedbackStateTitle.text = "Evaluation failed";
                    feedbackStateText.text = string.IsNullOrWhiteSpace(feedbackErrorMessage)
                        ? "Your consultation is saved. Return and select Retry Evaluation."
                        : feedbackErrorMessage;
                    break;
                default:
                    feedbackStateTitle.text = "Feedback is not yet available";
                    feedbackStateText.text =
                        "Your results will appear here once the evaluation is complete.";
                    break;
            }

            return;
        }

        UpdateTabLabels();
        currentTab = FeedbackTab.Overview;
        currentCardIndex = 0;
        currentCardPage = 0;
        BuildOverview();
        ShowCurrentFeedbackView();
    }

    private void UpdateTabLabels()
    {
        SetTabLabel(FeedbackTab.Overview, "Overview", -1);
        SetTabLabel(FeedbackTab.Strengths, ITQANWording.StrengthsTitle, ItemsFor(FeedbackTab.Strengths).Count);
        SetTabLabel(FeedbackTab.Mistakes, ITQANWording.ImprovementsTitle, ItemsFor(FeedbackTab.Mistakes).Count);
        SetTabLabel(FeedbackTab.Recommendations, ITQANWording.RecommendationsTitle,
            ItemsFor(FeedbackTab.Recommendations).Count);
    }

    private void SetTabLabel(FeedbackTab tab, string label, int count)
    {
        TextMeshProUGUI text = tabLabels[(int)tab];
        if (text == null) return;
        text.text = count < 0
            ? label
            : label + "  <size=85%><color=#" + ColorUtility.ToHtmlStringRGB(Muted) + ">" +
              count + "</color></size>";
    }

    private void BuildOverview()
    {
        for (int i = overviewRoot.childCount - 1; i >= 0; i--)
        {
            GameObject child = overviewRoot.GetChild(i).gameObject;
            child.SetActive(false);
            DestroyGeneratedObject(child);
        }
        BuildResultsOverview();
    }

    private const string IncompleteBannerLabel = "ASSESSMENT INCOMPLETE — NO OFFICIAL GRADE";
    private const string ReviewOnlyBannerLabel = "EVIDENCE REVIEW ONLY — NO OFFICIAL GRADE";
    private const string NoticeBannerLabel = "PLEASE READ THE NOTE BELOW";
    private const string NoGradeNoticeLead = "<b>Why there is no official grade:</b> ";
    // Longer status messages never go in the one-line banner; their full
    // text is shown in the wrapping Overview notice instead.
    private const int MaxBannerChars = 44;

    private static string ShortBannerLabel(string statusMessage)
    {
        string message = (statusMessage ?? string.Empty).Trim();
        if (message.Length <= MaxBannerChars)
            return message;
        return message.IndexOf("NO FINAL GRADE", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               message.IndexOf("NO OFFICIAL", System.StringComparison.OrdinalIgnoreCase) >= 0
            ? ReviewOnlyBannerLabel
            : NoticeBannerLabel;
    }

    private static bool IsIncompleteAssessment(OSCEFeedbackData data)
    {
        if (data == null || data.hasValidatedFinalScore)
            return false;
        if (data.assessmentStatus == "INCOMPLETE")
            return true;
        if (data.technicalLimitations == null)
            return false;
        foreach (string limitation in data.technicalLimitations)
            if (!string.IsNullOrWhiteSpace(limitation))
                return true;
        return false;
    }

    /// <summary>Full explanatory text for the Overview notice, or null when none is needed.</summary>
    private static string OverviewNoticeText(OSCEFeedbackData data)
    {
        if (data == null)
            return null;

        var parts = new List<string>();
        if (data.technicalLimitations != null)
            foreach (string limitation in data.technicalLimitations)
                if (!string.IsNullOrWhiteSpace(limitation))
                    parts.Add(limitation.Trim());

        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(data.statusMessage) &&
            (IsIncompleteAssessment(data) || data.statusMessage.Trim().Length > MaxBannerChars))
            parts.Add(data.statusMessage.Trim());

        if (parts.Count == 0)
            return null;
        string text = string.Join("\n", parts);
        return IsIncompleteAssessment(data) ? NoGradeNoticeLead + text : text;
    }

    private List<string> ItemsFor(FeedbackTab tab)
    {
        var result = new List<string>();
        if (feedbackData == null) return result;

        List<string> source = tab == FeedbackTab.Strengths ? feedbackData.whatYouDidWell
            : tab == FeedbackTab.Mistakes ? feedbackData.whatNeedsImprovement
            : tab == FeedbackTab.Recommendations ? feedbackData.recommendations
            : null;
        if (source == null) return result;

        for (int i = 0; i < source.Count; i++)
            if (!string.IsNullOrWhiteSpace(source[i]))
                result.Add(source[i].Trim());
        return result;
    }

    private void OpenTab(FeedbackTab tab)
    {
        currentTab = tab;
        currentCardIndex = 0;
        currentCardPage = 0;
        ShowCurrentFeedbackView();
    }

    private void ShowNextCard()
    {
        if (currentTab == FeedbackTab.Overview)
        {
            OpenTab(FeedbackTab.Strengths);
            return;
        }

        // Finish the current card's remaining pages before moving on.
        if (currentCardPage < currentCardPageCount - 1)
        {
            currentCardPage++;
            ShowCurrentFeedbackView();
            return;
        }

        int count = ItemsFor(currentTab).Count;
        if (currentCardIndex < count - 1)
        {
            currentCardIndex++;
            currentCardPage = 0;
            ShowCurrentFeedbackView();
        }
        else if (currentTab != FeedbackTab.Recommendations)
        {
            OpenTab(currentTab + 1);
        }
        else
        {
            OpenTab(FeedbackTab.Overview);
        }
    }

    private void ShowPreviousCard()
    {
        if (currentTab == FeedbackTab.Overview)
            return;

        if (currentCardPage > 0)
        {
            currentCardPage--;
            ShowCurrentFeedbackView();
            return;
        }

        currentCardPage = 0;
        if (currentCardIndex > 0)
        {
            currentCardIndex--;
            ShowCurrentFeedbackView();
            return;
        }

        FeedbackTab previous = currentTab - 1;
        currentTab = previous;
        currentCardIndex = previous == FeedbackTab.Overview
            ? 0
            : Mathf.Max(0, ItemsFor(previous).Count - 1);
        ShowCurrentFeedbackView();
    }

    private void ShowCurrentFeedbackView()
    {
        for (int i = 0; i < tabButtons.Length; i++)
            StyleTab(tabButtons[i], tabLabels[i], i == (int)currentTab);

        bool overview = currentTab == FeedbackTab.Overview;
        overviewRoot.gameObject.SetActive(overview);
        cardRoot.SetActive(!overview);
        prevButton.gameObject.SetActive(!overview);
        nextButton.gameObject.SetActive(!overview);
        if (feedbackTabTrack != null) feedbackTabTrack.SetActive(!overview);
        if (feedbackDetailBackButton != null) feedbackDetailBackButton.SetActive(!overview);

        if (overview)
        {
            SetDots(0, 0);
            counterText.text = string.Empty;
            return;
        }
        PlayPageIn(cardRoot);

        List<string> items = ItemsFor(currentTab);
        Color accent = currentTab == FeedbackTab.Strengths ? Sage
            : currentTab == FeedbackTab.Mistakes ? Terracotta : Amber;
        Color tint = currentTab == FeedbackTab.Strengths ? SageTint
            : currentTab == FeedbackTab.Mistakes ? TerracottaTint : AmberTint;
        string kind = currentTab == FeedbackTab.Strengths ? "DONE WELL"
            : currentTab == FeedbackTab.Mistakes ? "TO IMPROVE" : "TIP";

        cardAccent.color = accent;
        cardBadge.color = tint;
        for (int i = 0; i < cardGlyphs.Length; i++)
            cardGlyphs[i].SetActive(i == (int)currentTab - 1);
        cardEyebrow.color = accent;

        if (items.Count == 0)
        {
            cardEyebrow.text = kind;
            SetCardType(null);
            cardTitle.text = "Nothing listed here";
            cardBody.text = currentTab == FeedbackTab.Mistakes
                ? "No areas for improvement were reported for this station."
                : "No items were provided for this section.";
            currentCardPage = 0;
            currentCardPageCount = 1;
            cardBody.pageToDisplay = 1;
            counterText.text = "0 of 0";
            SetDots(0, 0);
        }
        else
        {
            currentCardIndex = Mathf.Clamp(currentCardIndex, 0, items.Count - 1);
            CardContent content = BuildCardContent(currentTab, currentCardIndex, items[currentCardIndex]);
            cardEyebrow.text = $"{kind} {currentCardIndex + 1} OF {items.Count}";
            SetCardType(content.Type);
            cardTitle.text = string.IsNullOrWhiteSpace(content.Title)
                ? (currentTab == FeedbackTab.Strengths ? ITQANWording.StrengthsTitle
                    : currentTab == FeedbackTab.Mistakes ? ITQANWording.ImprovementsTitle
                    : ITQANWording.RecommendationsTitle)
                : content.Title.Trim();
            cardBody.text = content.Body;
            cardBody.pageToDisplay = 1;
            cardBody.ForceMeshUpdate();
            currentCardPageCount = Mathf.Max(1, cardBody.textInfo.pageCount);
            currentCardPage = Mathf.Clamp(currentCardPage, 0, currentCardPageCount - 1);
            cardBody.pageToDisplay = currentCardPage + 1;
            counterText.text = currentCardPageCount > 1
                ? $"{currentCardIndex + 1} of {items.Count}   |   part {currentCardPage + 1} of {currentCardPageCount}"
                : $"{currentCardIndex + 1} of {items.Count}";
            SetDots(items.Count, currentCardIndex);
        }

        bool morePages = currentCardPage < currentCardPageCount - 1;
        bool lastInSection = !morePages && currentCardIndex >= items.Count - 1;
        nextLabel.text = morePages ? "MORE"
            : !lastInSection ? "NEXT"
            : currentTab == FeedbackTab.Recommendations ? "OVERVIEW"
            : "NEXT SECTION";
        TMPResize(nextLabel, lastInSection && currentTab != FeedbackTab.Recommendations ? 15f : 18f);
    }

    private static void TMPResize(TextMeshProUGUI text, float size)
    {
        if (text != null) text.fontSize = size;
    }

    /// <summary>
    /// Evaluator items are formatted "Criterion: explanation". Present the
    /// criterion as the card title and the explanation as its body.
    /// </summary>
    private static void SplitFeedbackItem(string item, out string title, out string body)
    {
        title = null;
        body = item ?? string.Empty;
        int split = body.IndexOf(": ", System.StringComparison.Ordinal);
        if (split > 0 && split <= 90)
        {
            title = body.Substring(0, split).Trim();
            body = body.Substring(split + 2).Trim();
        }
    }

    private void SetDots(int count, int active)
    {
        int visible = count <= MaxDots ? count : 0;
        float spacing = 20f;
        float start = -(visible - 1) * spacing * 0.5f;
        for (int i = 0; i < dots.Count; i++)
        {
            bool on = i < visible;
            dots[i].gameObject.SetActive(on);
            if (!on) continue;
            bool current = i == active;
            dots[i].rectTransform.anchoredPosition = new Vector2(start + i * spacing, 0f);
            dots[i].rectTransform.sizeDelta = current ? new Vector2(12f, 12f) : new Vector2(9f, 9f);
            dots[i].color = current ? Accent : Line;
        }
    }

    private void StyleTab(Button tab, TextMeshProUGUI label, bool selected)
    {
        if (tab == null) return;
        ColorBlock colors = tab.colors;
        colors.normalColor = selected ? SurfaceRaised : new Color(1f, 1f, 1f, 0f);
        colors.selectedColor = colors.normalColor;
        colors.highlightedColor = selected ? SurfaceRaised : AccentTint;
        colors.pressedColor = AccentTintPressed;
        tab.colors = colors;
        if (label != null)
            label.color = selected ? Ink : InkSoft;
    }

    private void RefreshCompletionStatus()
    {
        RefreshEvaluationStatusPage();
    }

    // -------------------------------------------------------- UI components

    private Image AddCard(string name, Transform parent, Vector2 size, Vector2 position, Color fill)
    {
        AddImage(name + " Shadow", parent, size + new Vector2(44f, 44f),
            position + new Vector2(0f, -14f), new Color(0.33f, 0.18f, 0.09f, 0.26f), shadowShape);
        AddImage(name + " Border", parent, size + new Vector2(4f, 4f), position,
            WithAlpha(Line, fill.a), panelShape);
        return AddImage(name, parent, size, position, fill, panelShape);
    }

    // Official ITQAN primary logo (stacked mark and name). It replaces the scene's
    // legacy logo reference without editing any scene; logoSprite stays as a fallback.
    private const string BrandWordmarkResource = "ITQANBrand/ITQAN_Wordmark";
    private const string BrandMarkResource = "ITQANBrand/ITQAN_Mark";

    private void AddLogo(string name, Transform parent, Vector2 size, Vector2 position, float fallbackSize)
    {
        // Wide, short slots (card headers) get the horizontal lockup used in the
        // web navigation: the official mark beside the name set in brand brown.
        // The stacked primary logo would be unreadably small there.
        Sprite brandMark = size.x > size.y * 1.6f ? Resources.Load<Sprite>(BrandMarkResource) : null;
        if (brandMark != null)
        {
            RectTransform lockup = AddRect(name, parent, size, position);
            float markH = size.y * 0.92f;
            float markW = markH * brandMark.rect.width / brandMark.rect.height;
            Image mark = AddImage(name + " Mark", lockup, new Vector2(markW, markH),
                new Vector2(-size.x * 0.5f + markW * 0.5f, 0f), Color.white);
            mark.sprite = brandMark;
            mark.type = Image.Type.Simple;
            mark.preserveAspect = true;
            float gap = size.y * 0.2f;
            TextMeshProUGUI word = AddText(name + " Name", lockup, "ITQAN", size.y * 0.5f,
                new Vector2(size.x - markW - gap, size.y), new Vector2((markW + gap) * 0.5f, 0f), Brand, true,
                TextAlignmentOptions.Left);
            word.characterSpacing = 10f;
            return;
        }

        Sprite brandLogo = Resources.Load<Sprite>(BrandWordmarkResource);
        if (brandLogo == null) brandLogo = logoSprite;
        if (brandLogo != null)
        {
            Image logo = AddImage(name, parent, size, position, Color.white);
            logo.sprite = brandLogo;
            logo.type = Image.Type.Simple;
            logo.preserveAspect = true;
        }
        else
        {
            AddText(name + " Placeholder", parent, "ITQAN", fallbackSize, size, position, Brand, true);
            Debug.LogWarning("Assign your ITQAN logo to Logo Sprite.");
        }
    }

    private TextMeshProUGUI AddEyebrow(string name, Transform parent, string content,
                                       Vector2 size, Vector2 position,
                                       TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        TextMeshProUGUI text = AddText(name, parent, content, 14, size, position, InkSoft, true, align);
        text.characterSpacing = 6f;
        return text;
    }

    private void SetCardType(string type)
    {
        bool show = !string.IsNullOrWhiteSpace(type);
        cardTypePill.gameObject.SetActive(show);
        if (show)
        {
            cardTypeLabel.text = type;
            // Technical issues and unassessable items are visibly neutral so
            // they never read as the student's mistake.
            bool notCounted = type.IndexOf("NOT COUNTED", System.StringComparison.Ordinal) >= 0;
            cardTypePill.color = notCounted ? Sand : currentTab == FeedbackTab.Strengths ? SageTint
                : currentTab == FeedbackTab.Mistakes ? TerracottaTint : AmberTint;
            cardTypeLabel.color = notCounted ? InkSoft : currentTab == FeedbackTab.Strengths ? Sage
                : currentTab == FeedbackTab.Mistakes ? Terracotta : Amber;
        }
    }

    private Button AddExaminationOption(
        Transform parent, int number, string label, ExaminationAvailability availability,
        Vector2 position, UnityAction onClick)
    {
        bool available = availability == ExaminationAvailability.Available;
        bool limited = availability == ExaminationAvailability.Limited;
        Vector2 size = new Vector2(324f, 60f);
        Button button = AddButton(label + " Button", parent, string.Empty, size, position,
            ButtonStyle.Secondary, onClick);
        Image image = (Image)button.targetGraphic;
        image.sprite = smallShape;
        ColorBlock colors = button.colors;
        colors.normalColor = SurfaceRaised;
        colors.highlightedColor = AccentTint;
        colors.selectedColor = SurfaceRaised;
        colors.pressedColor = AccentTintPressed;
        button.colors = colors;
        AddImage(label + " Border", parent, size + new Vector2(3f, 3f), position, Line, smallShape)
            .transform.SetSiblingIndex(button.transform.GetSiblingIndex());

        Image badge = AddImage("Number", button.transform, new Vector2(34f, 34f),
            new Vector2(-130f, 0f), available ? Accent : limited ? Amber : Sand, circleShape);
        badge.type = Image.Type.Simple;
        AddText("Number Label", badge.transform, number.ToString(), 16, new Vector2(34f, 34f),
            Vector2.zero, available || limited ? Ivory : Muted, true);

        TextMeshProUGUI title = AddText("Title", button.transform, label, 17, new Vector2(244f, 24f),
            new Vector2(16f, 10f), available || limited ? Ink : Muted, true, TextAlignmentOptions.Left);
        title.enableAutoSizing = true;
        title.fontSizeMin = 13f;
        title.fontSizeMax = 17f;
        title.overflowMode = TextOverflowModes.Ellipsis;
        TextMeshProUGUI status = AddText(label + " Availability", button.transform,
            available ? "AVAILABLE" : limited ? "PRACTICE ONLY - NOT ASSESSED" : "NOT AVAILABLE", 12,
            new Vector2(244f, 18f), new Vector2(16f, -13f),
            available ? Sage : limited ? Amber : Muted, true, TextAlignmentOptions.Left);
        status.characterSpacing = 3f;
        return button;
    }

    private Button AddCloseButton(string name, Transform parent, Vector2 position)
    {
        Button button = AddButton(name, parent, string.Empty, new Vector2(56f, 56f), position,
            ButtonStyle.Secondary, LeaveStation);
        AddGlyph(button.transform, 56f, AccentText, IconKind.Close);
        return button;
    }

    private Button AddButton(string name, Transform parent, string label, Vector2 size,
                             Vector2 position, ButtonStyle style, UnityAction onClick,
                             float fontSize = 20f)
    {
        if (style == ButtonStyle.Primary || style == ButtonStyle.Danger)
        {
            AddImage(name + " Shadow", parent, size + new Vector2(24f, 24f),
                position + new Vector2(0f, -7f), new Color(0.33f, 0.18f, 0.09f, 0.24f), shadowShape);
        }

        RectTransform buttonRect = AddRect(name, parent, size, position);
        Image buttonImage = buttonRect.gameObject.AddComponent<Image>();
        buttonImage.sprite = buttonShape;
        buttonImage.type = Image.Type.Sliced;
        buttonImage.color = Color.white;
        buttonImage.raycastTarget = true;
        if (overlayImageMaterial != null)
            buttonImage.material = overlayImageMaterial;

        Button button = buttonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        button.transition = Selectable.Transition.ColorTint;
        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;

        ColorBlock colors = button.colors;
        switch (style)
        {
            case ButtonStyle.Primary:
                colors.normalColor = Accent;
                colors.highlightedColor = AccentHover;
                colors.pressedColor = AccentPressed;
                colors.selectedColor = Accent;
                break;
            case ButtonStyle.Danger:
                colors.normalColor = Terracotta;
                colors.highlightedColor = TerracottaHover;
                colors.pressedColor = TerracottaPressed;
                colors.selectedColor = Terracotta;
                break;
            case ButtonStyle.Ghost:
                colors.normalColor = new Color(1f, 1f, 1f, 0f);
                colors.highlightedColor = AccentTint;
                colors.pressedColor = AccentTintPressed;
                colors.selectedColor = new Color(1f, 1f, 1f, 0f);
                break;
            default:
                colors.normalColor = AccentTint;
                colors.highlightedColor = AccentTintHover;
                colors.pressedColor = AccentTintPressed;
                colors.selectedColor = AccentTint;
                break;
        }
        colors.disabledColor = Hex("#CFC5BA");
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.1f;
        button.colors = colors;
        button.onClick.AddListener(onClick);
        buttonRect.gameObject.AddComponent<ITQANUIButtonFeedback>();

        if (!string.IsNullOrEmpty(label))
        {
            Color labelColor = style == ButtonStyle.Primary || style == ButtonStyle.Danger
                ? Ivory : AccentText;
            TextMeshProUGUI text = AddText("Button Label", buttonRect, label, fontSize,
                size - new Vector2(24f, 8f), Vector2.zero, labelColor, true);
            text.characterSpacing = 3f;
        }
        return button;
    }

    private Image AddIconBadge(string name, Transform parent, float diameter, Vector2 position,
                               Color fill, Color glyph, IconKind kind)
    {
        Image badge = AddImage(name, parent, new Vector2(diameter, diameter), position, fill, circleShape);
        badge.type = Image.Type.Simple;
        AddGlyph(badge.transform, diameter, glyph, kind);
        return badge;
    }

    /// <summary>Draws a simple icon from rounded bars so no font glyphs are required.</summary>
    private GameObject AddGlyph(Transform parent, float d, Color color, IconKind kind)
    {
        RectTransform root = AddRect("Glyph " + kind, parent, new Vector2(d, d), Vector2.zero);
        float th = Mathf.Max(3f, d * 0.085f);
        switch (kind)
        {
            case IconKind.Check:
                AddBar(root, new Vector2(-0.12f, -0.05f) * d, 0.25f * d, th, 45f, color);
                AddBar(root, new Vector2(0.08f, 0.03f) * d, 0.44f * d, th, -40f, color);
                break;
            case IconKind.Alert:
                AddBar(root, new Vector2(0f, 0.07f) * d, 0.30f * d, th * 1.1f, 0f, color);
                Image dot = AddImage("Dot", root, new Vector2(th * 1.25f, th * 1.25f),
                    new Vector2(0f, -0.19f) * d, color, circleShape);
                dot.type = Image.Type.Simple;
                break;
            case IconKind.ChevronRight:
                AddBar(root, new Vector2(0.03f, 0.085f) * d, 0.28f * d, th, 45f, color);
                AddBar(root, new Vector2(0.03f, -0.085f) * d, 0.28f * d, th, -45f, color);
                break;
            case IconKind.ChevronLeft:
                AddBar(root, new Vector2(-0.03f, 0.085f) * d, 0.28f * d, th, -45f, color);
                AddBar(root, new Vector2(-0.03f, -0.085f) * d, 0.28f * d, th, 45f, color);
                break;
            case IconKind.Close:
                AddBar(root, Vector2.zero, 0.40f * d, th, 45f, color);
                AddBar(root, Vector2.zero, 0.40f * d, th, -45f, color);
                break;
            default:
                AddExtendedGlyph(root, d, th, color, kind);
                break;
        }
        return root.gameObject;
    }

    private void AddBar(Transform parent, Vector2 center, float length, float thickness,
                        float angle, Color color)
    {
        Image bar = AddImage("Bar", parent, new Vector2(thickness, length), center, color, buttonShape);
        bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    private void SetSettingsModalOpen(bool open)
    {
        settingsModalOpen = open;
        SetModalBackgroundVisibility(settingsBackdropGroup, !open);
        RefreshSettingsTriggerVisibility();
    }

    private void RefreshSettingsTriggerVisibility()
    {
        bool accountOpen = accountModal != null && accountModal.activeSelf;
        SetModalBackgroundVisibility(settingsTriggerGroup, !settingsModalOpen && !accountOpen);
    }

    private static void SetModalBackgroundVisibility(CanvasGroup group, bool visible)
    {
        if (group == null) return;
        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }

    private void StyleSerializedSettingsButton(float rootScale)
    {
        if (settingsButtonObject == null) return;

        // Place the Settings control inside the welcome card's top-right
        // corner so it never overlaps the card edge.
        RectTransform rect = settingsButtonObject.GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(128f, 44f) * rootScale;
            rect.anchoredPosition = WelcomeSettingsPosition * rootScale;
        }

        Image image = settingsButtonObject.GetComponent<Image>();
        if (image != null)
        {
            image.sprite = buttonShape;
            image.type = Image.Type.Sliced;
            // 32 px sprite corner -> exactly half the button height (pill).
            image.pixelsPerUnitMultiplier = 32f / Mathf.Max(1f, 22f * rootScale);
            image.color = Color.white;
        }

        Button button = settingsButtonObject.GetComponent<Button>();
        if (button != null)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = AccentTint;
            colors.highlightedColor = AccentTintHover;
            colors.pressedColor = AccentTintPressed;
            colors.selectedColor = AccentTint;
            button.colors = colors;
            if (button.GetComponent<ITQANUIButtonFeedback>() == null)
                button.gameObject.AddComponent<ITQANUIButtonFeedback>();
        }

        TextMeshProUGUI label = settingsButtonObject.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            TMP_FontAsset font = ResolveFontAsset(true);
            if (font != null) label.font = font;
            label.text = "SETTINGS";
            label.fontSize = 15f * rootScale;
            label.fontStyle = FontStyles.Bold;
            label.characterSpacing = 4f;
            label.color = AccentText;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            RectTransform labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;
        }
    }

    // ------------------------------------------------ scene UI coordination

    private GameObject ResolveConversationPanel()
    {
        if (conversationPanel != null)
            return conversationPanel;

        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i].GetComponent("ChatTranscriptUI") != null)
            {
                conversationPanel = canvases[i].gameObject;
                break;
            }
        }
        return conversationPanel;
    }

    /// <summary>
    /// Hides or shows the transcript by toggling its Canvas only. The
    /// GameObject (and the Convai transcript/microphone scripts on it) stays
    /// active, so the patient conversation keeps working underneath.
    /// </summary>
    private void SetConversationPanelVisible(bool visible)
    {
        GameObject panel = ResolveConversationPanel();
        Canvas canvas = panel != null ? panel.GetComponent<Canvas>() : null;

        // The station shows game-style subtitles instead of the chat transcript.
        // Only the Convai canvas rendering is switched off: its transcript,
        // microphone and capture components stay active underneath.
        if (UsesSubtitles)
        {
            if (canvas != null) canvas.enabled = false;
            SetSubtitlesVisible(visible);
            return;
        }

        if (canvas != null) canvas.enabled = visible;
    }

    /// <summary>
    /// Places the transcript beside the consultation anchor, opposite the
    /// timer dock, at the same depth and orientation. Only its transform is
    /// changed; Convai components are untouched.
    /// </summary>
    private void AnchorConversationPanelBesideHud()
    {
        if (!anchorConversationPanelBesideHud) return;
        GameObject panelRoot = ResolveConversationPanel();
        if (panelRoot == null) return;

        Transform canvasTransform = panelRoot.transform;
        RectTransform panel = canvasTransform.Find("Panel") as RectTransform;
        if (panel == null) return;

        float panelWidth = Mathf.Max(1f, panel.rect.width);
        canvasTransform.SetParent(null, true);
        canvasTransform.rotation = transform.rotation;
        canvasTransform.localScale = Vector3.one * (conversationPanelWorldWidth / panelWidth);

        Vector3 target = transform.position + transform.right * conversationPanelOffset +
                         Vector3.up * -conversationPanelDrop;
        Vector3 panelCenter = panel.TransformPoint(panel.rect.center);
        canvasTransform.position += target - panelCenter;

        // Turn and tilt the transcript to face the student, pivoting about its centre.
        if (head != null && (target - head.position).sqrMagnitude > 0.0001f)
        {
            canvasTransform.rotation = Quaternion.LookRotation(target - head.position, Vector3.up);
            panelCenter = panel.TransformPoint(panel.rect.center);
            canvasTransform.position += target - panelCenter;
        }
    }

    /// <summary>
    /// The scene's transcript Viewport carries a stray 180-degree Y rotation, so chat
    /// messages face away from the student (mirrored, or culled by back-face-culling
    /// fonts). Restore the identity rotation; the content anchoring already spans the
    /// viewport either way.
    /// </summary>
    private void RepairTranscriptOrientation()
    {
        GameObject panelRoot = ResolveConversationPanel();
        if (panelRoot == null) return;

        Transform viewport = panelRoot.transform.Find("Panel/Chat Scroll View/Viewport");
        if (viewport != null && Quaternion.Angle(viewport.localRotation, Quaternion.identity) > 1f)
        {
            viewport.localRotation = Quaternion.identity;
            Debug.Log("ITQAN_UI: transcript viewport orientation corrected so messages face the student.");
        }
    }

    /// <summary>Restyles message bubbles Convai has added since the last check.</summary>
    private void StyleNewTranscriptMessages()
    {
        if (!themeConversationPanel || transcriptContent == null) return;
        int count = transcriptContent.childCount;

        // Convai keeps updating the newest bubble while it streams, and may reset its
        // sender colour, so the last bubble is re-checked every frame; older bubbles
        // only when new ones arrive.
        int first = count == styledTranscriptChildren ? Mathf.Max(0, count - 1) : 0;
        styledTranscriptChildren = count;

        TMP_FontAsset font = ResolveFontAsset(false);
        for (int i = first; i < count; i++)
        {
            Transform box = transcriptContent.GetChild(i);
            bool character = box.name.StartsWith("MessageBoxCharacter");
            bool player = box.name.StartsWith("MessageBoxPlayer");
            if (!character && !player) continue;

            foreach (TextMeshProUGUI text in box.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (text.name == "Sender")
                    StyleTmp(text, font, character ? Brand : Sage, 16f, true);
                else if (text.name == "Message")
                    StyleTmp(text, font, Ink, 22f);
            }
        }
    }

    private void ApplyConversationPanelTheme()
    {
        if (!themeConversationPanel) return;
        GameObject panelRoot = ResolveConversationPanel();
        if (panelRoot == null) return;

        Transform root = panelRoot.transform;
        TMP_FontAsset font = ResolveFontAsset(false);
        ScrollRect chatScroll = root.GetComponentInChildren<ScrollRect>(true);
        transcriptContent = chatScroll != null ? chatScroll.content : null;
        styledTranscriptChildren = -1;

        Image panel = FindGraphic<Image>(root, "Panel");
        if (panel != null)
        {
            panel.sprite = panelShape;
            panel.type = Image.Type.Sliced;
            panel.color = WithAlpha(Surface, panelOpacity);
        }

        Image input = FindGraphic<Image>(root, "Panel/BottomBar/InputField (TMP)");
        if (input != null)
        {
            input.sprite = buttonShape;
            input.type = Image.Type.Sliced;
            input.pixelsPerUnitMultiplier = 32f / 14f;
            input.color = Sand;
        }
        StyleTmp(FindGraphic<TextMeshProUGUI>(root, "Panel/BottomBar/InputField (TMP)/Text Area/Placeholder"),
            font, Muted, 13f);
        StyleTmp(FindGraphic<TextMeshProUGUI>(root, "Panel/BottomBar/InputField (TMP)/Text Area/Text"),
            font, Ink, 14f);
        Image attribution = FindGraphic<Image>(root, "Panel/BottomBar/Convai Attribute");
        if (attribution != null) attribution.color = Muted;

        Image mic = FindGraphic<Image>(root, "Panel/Convai Microphone Button");
        if (mic != null)
        {
            mic.sprite = buttonShape;
            mic.type = Image.Type.Sliced;
            mic.color = Color.white;
            Button micButton = mic.GetComponent<Button>();
            if (micButton != null)
            {
                ColorBlock colors = micButton.colors;
                colors.normalColor = Accent;
                colors.highlightedColor = AccentHover;
                colors.pressedColor = AccentPressed;
                colors.selectedColor = Accent;
                colors.disabledColor = Hex("#CFC5BA");
                micButton.colors = colors;
                if (micButton.GetComponent<ITQANUIButtonFeedback>() == null)
                    micButton.gameObject.AddComponent<ITQANUIButtonFeedback>();
            }
        }
        StyleTmp(FindGraphic<TextMeshProUGUI>(root, "Panel/Convai Microphone Button/Label"),
            font, Ivory, 22f, true);
        StyleTmp(FindGraphic<TextMeshProUGUI>(root, "Panel/Convai Microphone Button/Microphone Feedback"),
            font, Terracotta, 16f);
        StyleTmp(FindGraphic<TextMeshProUGUI>(root, "StatusContainer/StatusText"), font, InkSoft, 12f, true);

        // Message templates: clones inherit these styles.
        TextMeshProUGUI[] texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            Transform t = texts[i].transform;
            bool character = HasAncestorNamed(t, "MessageBoxCharacter");
            bool player = HasAncestorNamed(t, "MessageBoxPlayer");
            if (!character && !player) continue;

            if (t.name == "Sender")
                StyleTmp(texts[i], font, character ? Brand : Sage, 16f, true);
            else if (t.name == "Message")
                StyleTmp(texts[i], font, Ink, 22f);
        }
    }

    private static bool HasAncestorNamed(Transform t, string name)
    {
        for (Transform p = t; p != null; p = p.parent)
            if (p.name.StartsWith(name)) return true;
        return false;
    }

    private static T FindGraphic<T>(Transform root, string path) where T : Component
    {
        Transform t = root.Find(path);
        return t != null ? t.GetComponent<T>() : null;
    }

    private static void StyleTmp(TextMeshProUGUI text, TMP_FontAsset font, Color color, float size,
                                 bool bold = false)
    {
        if (text == null) return;
        if (font != null && text.font != font) text.font = font;
        if (text.color != color) text.color = color;
        if (!Mathf.Approximately(text.fontSize, size)) text.fontSize = size;
        if (bold && (text.fontStyle & FontStyles.Bold) == 0) text.fontStyle |= FontStyles.Bold;
    }

    private void ApplyConvaiDebugVisibility()
    {
        GameObject panel = ResolveConversationPanel();
        if (panel == null) return;

        MonoBehaviour[] behaviours = panel.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            if (behaviours[i] != null && behaviours[i].GetType().Name == "ConvaiSettingsClickArea")
                behaviours[i].gameObject.SetActive(showConvaiDebugControls);
        }
    }

    private void SetExaminationToolsActive(bool active)
    {
        if (stethoscope && stethoscope.Equipment)
            stethoscope.Equipment.gameObject.SetActive(active);
        if (pulseOximeter)
            pulseOximeter.gameObject.SetActive(active);
        physicalExaminationController?.SetEquipmentActive(active);
    }

    private static void SetExaminationReadoutsSuppressed(bool suppressed)
    {
        PulseOximeterPatientReadout[] readouts = FindObjectsByType<PulseOximeterPatientReadout>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < readouts.Length; i++)
            readouts[i].SetSuppressed(suppressed);

        foreach (StethoscopeContactSensor sensor in FindObjectsByType<StethoscopeContactSensor>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            sensor.SetSuppressed(suppressed);
    }

    // ---------------------------------------------------------- interaction

    private void ShowBriefing()
    {
        if (starting || welcomePage == null || briefingPage == null)
            return;

        welcomePage.SetActive(false);
        briefingPage.SetActive(true);
        ShowBriefingStep(0);
        if (settingsButtonObject != null) settingsButtonObject.SetActive(false);
        if (settingsPanelObject != null) settingsPanelObject.SetActive(false);
    }

    private void ShowWelcome()
    {
        // Opened from the ITQAN home menu: "back" means back to that menu.
        if (enteredFromHome) { ReturnHome(); return; }
        if (starting || welcomePage == null || briefingPage == null)
            return;

        briefingPage.SetActive(false);
        welcomePage.SetActive(true);
        PlayPageIn(welcomePage);
        if (settingsButtonObject != null) settingsButtonObject.SetActive(true);
    }

    private void ShowEndConfirmation()
    {
        if (!stationActive || stationCompleted || (practiceTutorial && !practiceEndAvailable))
            return;

        CloseBedsideView();
        CloseExaminationMenu();
        consultationHudPage.SetActive(false);
        endConfirmationPage.SetActive(true);
    }

    private void CancelEndConfirmation()
    {
        if (!stationActive || stationCompleted)
            return;

        endConfirmationPage.SetActive(false);
        consultationHudPage.SetActive(true);
    }

    private void ShowExaminationMenu()
    {
        if (!stationActive || stationCompleted || examinationMenuPage == null || examinationMenuPage.activeSelf)
            return;

        CloseBedsideView();
        endConfirmationPage.SetActive(false);
        examinationMenuPage.SetActive(true);
        if (UsesV3Layout) ShowV3ExamChoices(false);
        if (examinationInstruction != null)
        {
            examinationInstruction.text = DefaultExaminationPrompt;
            examinationInstruction.fontStyle = FontStyles.Bold;
            examinationInstruction.color = Ink;
        }

        // The menu shares the transcript's slot; step the transcript aside
        // (rendering only - the conversation keeps running).
        GameObject transcript = ResolveConversationPanel();
        Canvas transcriptCanvas = transcript != null ? transcript.GetComponent<Canvas>() : null;
        examMenuHidTranscript = transcriptCanvas != null && transcriptCanvas.enabled;
        if (examMenuHidTranscript)
        {
            // Never hide an open microphone: send the student's question first so it
            // is answered instead of being left recording under a hidden button.
            if (transcript != null)
                foreach (ConvaiMicrophoneButton mic in
                         transcript.GetComponentsInChildren<ConvaiMicrophoneButton>(true))
                    mic.SendIfListening();
            SetConversationPanelVisible(false);
        }
    }

    private void CloseExaminationMenu()
    {
        if (examinationMenuPage != null)
            examinationMenuPage.SetActive(false);

        if (examMenuHidTranscript)
        {
            examMenuHidTranscript = false;
            if (stationActive && !stationCompleted)
                SetConversationPanelVisible(true);
        }
    }

    private enum BedsideExam
    {
        Guided, Vitals, BloodPressure, Heart, Lungs, Temperature, Ecg
    }

    private void DetectRuntimeExaminationAvailability()
    {
        foreach (PulseOximeterPatientReadout readout in
                 FindObjectsByType<PulseOximeterPatientReadout>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!pulseOximeter && readout != null)
                pulseOximeter = readout;
            vitalSignsAvailable |= readout != null &&
                                   readout.SupportsInstrumentedFingerPlacement;
        }

        foreach (StethoscopeContactSensor sensor in
                 FindObjectsByType<StethoscopeContactSensor>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (sensor == null)
                continue;
            if (!stethoscope)
                stethoscope = sensor;
            cardiovascularExaminationAvailable |= sensor.SupportsFourAreaCardiacExamination;
            respiratoryExaminationAvailable |= sensor.SupportsBilateralLungExamination;
        }

        foreach (ForeheadThermometerReadout readout in
                 FindObjectsByType<ForeheadThermometerReadout>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!thermometer && readout != null)
                thermometer = readout;
            temperatureAvailable |= readout != null &&
                                    readout.SupportsInstrumentedTemperature;
        }

        foreach (ECGLeadPlacement placement in
                 FindObjectsByType<ECGLeadPlacement>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!ecg && placement != null)
                ecg = placement;
            ecgAvailable |= placement != null &&
                            placement.SupportsInstrumentedAcquisition;
        }
    }

    private void PlaceGeneratedBloodPressureCuff()
    {
        if (physicalExaminationController == null ||
            physicalExaminationController.BloodPressureEquipment == null)
            return;

        Transform cuff = physicalExaminationController.BloodPressureEquipment;
        Transform trolley = FindInstrumentTrolley();
        OSCEToolSlots slots = FindFirstObjectByType<OSCEToolSlots>();
        if (slots != null)
        {
            Transform patient = physicalExaminationController.PatientTarget;
            Vector3 spot = OSCETableExtension.AddSlot(slots, "BLOOD PRESSURE",
                userStartPoint != null ? userStartPoint.position.y : 0f,
                patient != null ? patient.position : Vector3.zero);
            physicalExaminationController.PlaceCuffOnSurface(spot,
                Quaternion.Euler(90f, trolley != null ? trolley.eulerAngles.y : 0f, 0f));
        }
        else if (trolley != null && TryGetCombinedRendererBounds(trolley, out Bounds trolleyBounds))
        {
            Vector3 position = trolleyBounds.center + new Vector3(0.13f, 0f, 0.22f);
            position.y = trolleyBounds.max.y + 0.085f;
            Quaternion rotation = Quaternion.Euler(90f, trolley.eulerAngles.y, 0f);
            cuff.SetPositionAndRotation(position, rotation);
        }
        else
        {
            Vector3 position = (stethoscopeDeskPose.position + oximeterDeskPose.position) * 0.5f;
            position += new Vector3(0.16f, 0.04f, 0.18f);
            cuff.SetPositionAndRotation(position, oximeterDeskPose.rotation);
        }
        bloodPressureDeskPose = new Pose(cuff.position, cuff.rotation);
    }

    private static Transform FindInstrumentTrolley()
    {
        foreach (Transform candidate in FindObjectsByType<Transform>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (candidate == null)
                continue;
            string name = candidate.name;
            if (name.IndexOf("trolley", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("trolly", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return candidate;
        }
        return null;
    }

    private static bool TryGetCombinedRendererBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        Renderer[] renderers = root != null
            ? root.GetComponentsInChildren<Renderer>(true)
            : null;
        if (renderers == null || renderers.Length == 0)
            return false;

        bool initialized = false;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null)
                continue;
            if (!initialized)
            {
                bounds = renderer.bounds;
                initialized = true;
            }
            else
                bounds.Encapsulate(renderer.bounds);
        }
        return initialized;
    }

    private void UpdateBedsideInstruction(string message)
    {
        if (bedsideInstructions != null && !string.IsNullOrWhiteSpace(message))
            bedsideInstructions.text = ShortenInstruction(message);
    }

    private void OpenBedsideView(BedsideExam examination, string guidedCriterion = null)
    {
        CloseBedsideView();
        if (!CanOpenBedsideView(examination))
            return;

        activeBedsideExam = examination;
        if (examination == BedsideExam.Ecg)
            ecg.BeginExamination();

        consultationOriginPose = new Pose(xrOrigin.transform.position, xrOrigin.transform.rotation);
        consultationCanvasPose = new Pose(transform.position, transform.rotation);
        consultationCameraRotation = head.localRotation;
        bedsideViewActive = true;

        Transform target = examination == BedsideExam.BloodPressure ||
                           examination == BedsideExam.Guided
            ? physicalExaminationController.PatientTarget
            : examination == BedsideExam.Temperature
                ? thermometer.PatientTarget
                : examination == BedsideExam.Ecg
                    ? ecg.PatientTarget
                    : stethoscope.PatientTarget;
        Animator patientAnimator = ResolvePatientAnimator(target);
        Vector3 outward = patientAnimator != null
            ? Vector3.ProjectOnPlane(patientAnimator.transform.forward, Vector3.up).normalized
            : Vector3.ProjectOnPlane(target.forward, Vector3.up).normalized;
        Vector3 towardStudent = Vector3.ProjectOnPlane(
            head.position - target.position, Vector3.up).normalized;
        if (outward.sqrMagnitude > 0.001f && towardStudent.sqrMagnitude > 0.001f &&
            Vector3.Dot(outward, towardStudent) < 0f)
            outward = -outward;
        if (outward.sqrMagnitude < 0.001f)
            outward = towardStudent;
        if (outward.sqrMagnitude < 0.001f)
            outward = Vector3.forward;

        Vector3 viewCenter = ResolveBedsideViewCenter(target, patientAnimator);
        float viewDistance = bedsideCloseDistance;
        if (examination == BedsideExam.Guided && patientAnimator != null &&
            TryGetCombinedRendererBounds(patientAnimator.transform, out Bounds patientBounds))
        {
            // P11 is an ankle examination. Frame the complete seated patient
            // for the guided sequence so distal targets never fall below the
            // desktop or headset viewport.
            viewCenter = patientBounds.center;
            viewDistance = Mathf.Max(bedsideCloseDistance, 1.65f);
        }
        Vector3 eye = viewCenter + outward * viewDistance +
                      Vector3.up * bedsideEyeHeightOffset;
        bool inHeadset = UnityEngine.XR.XRSettings.isDeviceActive;
        xrOrigin.MatchOriginUpCameraForward(Vector3.up, -outward);
        xrOrigin.MoveCameraToWorldLocation(eye);
        if (!inHeadset)
            head.rotation = Quaternion.LookRotation(viewCenter - head.position, Vector3.up);

        AnchorBedsideCanvasInWorld();
        GameObject transcript = ResolveConversationPanel();
        Canvas transcriptCanvas = transcript != null ? transcript.GetComponent<Canvas>() : null;
        bedsideHidTranscript = transcriptCanvas != null && transcriptCanvas.enabled;
        if (bedsideHidTranscript)
        {
            foreach (ConvaiMicrophoneButton mic in
                     transcript.GetComponentsInChildren<ConvaiMicrophoneButton>(true))
                mic.SendIfListening();
            SetConversationPanelVisible(false);
        }

        bedsideControls.SetActive(true);
        bool guided = examination == BedsideExam.Guided;
        bool vitals = examination == BedsideExam.Vitals;
        bool bloodPressure = examination == BedsideExam.BloodPressure;
        bool temperature = examination == BedsideExam.Temperature;
        bool electrocardiogram = examination == BedsideExam.Ecg;
        bedsideInstructions.text = guided
            ? "Point at the blue dot and hold the trigger."
            : vitals
            ? "Clip the oximeter onto the raised fingertip."
            : bloodPressure
                ? "Take the cuff from the table and hold it on the blue ring."
            : temperature
                ? "Hold the thermometer near the highlighted forehead."
            : electrocardiogram
                ? "Attach each lead to its highlighted position."
            : examination == BedsideExam.Heart
                ? "Hold the stethoscope on each highlighted area."
                : "Hold the stethoscope on each lung zone.";
        if (!inHeadset)
            bedsideInstructions.text += "\n<size=80%><color=#9A8574>Drag to move · scroll for depth</color></size>";
        SetBedsideTitle(examination, guidedCriterion);

        bedsideTool = guided
            ? null
            : vitals
            ? pulseOximeter.transform
            : bloodPressure
                ? physicalExaminationController.BloodPressureEquipment
            : temperature
                ? thermometer.Equipment
            : electrocardiogram
                ? ecg.Equipment
                : stethoscope.Equipment;
        if (bedsideTool)
        {
            bedsideToolRestPose = vitals
                ? oximeterDeskPose
                : bloodPressure
                    ? bloodPressureDeskPose
                : temperature
                    ? thermometerDeskPose
                : electrocardiogram
                    ? ecgDeskPose
                    : stethoscopeDeskPose;
            // In the headset the tools stay on the table; only the lead cart is brought over.
            if (!inHeadset || electrocardiogram)
            {
                bedsideTool.gameObject.SetActive(false);
                float bedsideSideOffset = bloodPressure
                    ? 0.34f
                    : (vitals || temperature ? -0.19f : 0.19f);
                Vector3 toolPosition = electrocardiogram
                    ? head.position + head.forward * 0.70f + head.right * 0.52f -
                      Vector3.up * 0.34f
                    : head.position + head.forward * 0.54f
                      + head.right * bedsideSideOffset -
                      Vector3.up * 0.10f;
                bedsideTool.SetPositionAndRotation(toolPosition,
                    Quaternion.LookRotation(-outward, Vector3.up));
                bedsideTool.gameObject.SetActive(true);
            }
        }

        if (guided)
        {
            physicalExaminationController.BeginGuidedExamination(guidedCriterion);
        }
        else if (vitals)
        {
            pulseOximeter.BeginExamination(examinationLog);
            pulseOximeter.RequestFinger(false);
        }
        else if (bloodPressure)
        {
            physicalExaminationController.BeginBloodPressureExamination();
        }
        else if (temperature || electrocardiogram)
        {
            if (temperature)
                thermometer.BeginExamination();
            if (electrocardiogram)
                StartCoroutine(ReframeEcgWhenReady());
        }
        else
        {
            stethoscope.BeginExamination(examinationLog, examination == BedsideExam.Heart);
        }
    }

    private void CloseBedsideView()
    {
        BedsideExam? closingExamination = activeBedsideExam;
        activeBedsideExam = null;
        if (closingExamination == BedsideExam.Vitals)
            pulseOximeter?.LowerRequestedHand();
        else if (closingExamination == BedsideExam.Temperature)
            thermometer?.EndExamination();
        else if (closingExamination == BedsideExam.Ecg)
            ecg?.EndExamination();
        physicalExaminationController?.CancelActiveExamination();
        if (!bedsideViewActive)
        {
            if (bedsideControls)
                bedsideControls.SetActive(false);
            return;
        }
        if (bedsideTool)
        {
            bedsideTool.gameObject.SetActive(false);
            bedsideTool.SetPositionAndRotation(
                bedsideToolRestPose.position, bedsideToolRestPose.rotation);
            bedsideTool.gameObject.SetActive(stationActive && !stationCompleted);
        }
        bedsideTool = null;
        if (bedsideControls)
            bedsideControls.SetActive(false);

        if (xrOrigin)
            xrOrigin.transform.SetPositionAndRotation(
                consultationOriginPose.position, consultationOriginPose.rotation);
        if (head)
            head.localRotation = consultationCameraRotation;
        transform.SetPositionAndRotation(consultationCanvasPose.position, consultationCanvasPose.rotation);
        ApplyLayoutWorldWidth(consultationLayoutWorldWidth); // the bedside view uses a smaller layout
        if (bedsideHidTranscript && stationActive && !stationCompleted &&
            (examinationMenuPage == null || !examinationMenuPage.activeSelf))
            SetConversationPanelVisible(true);
        bedsideHidTranscript = false;
        bedsideViewActive = false;
    }

    private void ConfirmEndStation()
    {
        if (!practiceTutorial)
        {
            CompleteStation(false);
            return;
        }

        if (!stationActive || !practiceEndAvailable || !endConfirmationPage.activeSelf)
            return;

        practiceEndAvailable = false;
        stationActive = false;
        stationCompleted = true;
        examinationBridge?.EndStation();
        examinationLog?.EndSession("tutorial_completed");
        endConfirmationPage.SetActive(false);
        consultationHudPage.SetActive(false);
        SetConversationPanelVisible(false);
        SetExaminationToolsActive(false);
        SetExaminationReadoutsSuppressed(true);
        GetComponent<OSCESimulationFlow>().StopConversation();
        practiceTutorial.ConfirmEnd();
    }

    internal void ShowTutorialCompleted()
    {
        AnchorPostStationCanvasInWorld();
        RectTransform page = AddRect("Tutorial Completed", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero);
        AddCard("Tutorial Completion Card", page, new Vector2(680f, 480f), Vector2.zero, Surface);
        AddText("Tutorial Completion Title", page, "Tutorial Completed", 43,
            new Vector2(620f, 62f), new Vector2(0f, 168f), Sage, true);
        TextMeshProUGUI message = AddText("Tutorial Completion Message", page,
            "You are ready for a real case. There, you will also answer a few diagnosis questions and then see your results.",
            25, new Vector2(580f, 105f), new Vector2(0f, 78f), Ink);
        message.textWrappingMode = TextWrappingModes.Normal;
        AddButton("Choose a Case Button", page, "CHOOSE A CASE", new Vector2(330f, 64f),
            new Vector2(0f, -28f), ButtonStyle.Primary, () => ShowPracticeCases(page.gameObject), 23f);
        AddButton("Replay Tutorial Button", page, "REPLAY TUTORIAL", new Vector2(330f, 56f),
            new Vector2(0f, -100f), ButtonStyle.Secondary, () => LoadPracticeDestination(TutorialScene), 19f);
        AddButton("Home Button", page, "BACK TO HOME", new Vector2(330f, 56f),
            new Vector2(0f, -168f), ButtonStyle.Secondary, ReturnHome, 19f);
    }

    private void SelectExamination(string action, bool available, UnityEvent requestEvent,
                                   string instruction = null, BedsideExam? examination = null)
    {

        // Selection is intent only. Completion must come from the real
        // examination interaction after the student actually performs it.
        examinationLog?.RecordExaminationSelected(action);

        if (examinationInstruction != null && !string.IsNullOrEmpty(instruction))
        {
            examinationInstruction.text = instruction;
            examinationInstruction.fontStyle = FontStyles.Normal;
            examinationInstruction.color = available ? Ink : InkSoft;
        }

        if (available)
        {
            if (examination.HasValue && CanOpenBedsideView(examination.Value))
            {
                CloseExaminationMenu();
                OpenBedsideView(examination.Value);
            }
            requestEvent?.Invoke();
        }
        else
        {
            Debug.Log("OSCE_EXAMINATION_UNAVAILABLE: " + action);
        }
    }

    private bool CanOpenBedsideView(BedsideExam examination)
    {
        bool hasInstrument;
        Transform patientTarget;
        if (examination == BedsideExam.Guided)
        {
            hasInstrument = physicalExaminationController != null;
            patientTarget = physicalExaminationController != null
                ? physicalExaminationController.PatientTarget
                : null;
        }
        else if (examination == BedsideExam.Vitals)
        {
            hasInstrument = pulseOximeter != null;
            patientTarget = stethoscope != null ? stethoscope.PatientTarget : null;
        }
        else if (examination == BedsideExam.BloodPressure)
        {
            hasInstrument = physicalExaminationController != null &&
                            physicalExaminationController.BloodPressureEquipment != null;
            patientTarget = physicalExaminationController != null
                ? physicalExaminationController.PatientTarget
                : null;
        }
        else if (examination == BedsideExam.Temperature)
        {
            hasInstrument = thermometer != null && thermometer.Equipment != null;
            patientTarget = thermometer != null ? thermometer.PatientTarget : null;
        }
        else if (examination == BedsideExam.Ecg)
        {
            hasInstrument = ecg != null && ecg.SupportsInstrumentedAcquisition;
            patientTarget = ecg != null ? ecg.PatientTarget : null;
        }
        else
        {
            hasInstrument = stethoscope != null && stethoscope.Equipment != null;
            patientTarget = stethoscope != null ? stethoscope.PatientTarget : null;
        }
        return hasInstrument && xrOrigin && head && bedsideControls && patientTarget;
    }

    private void ShowPracticeCases(GameObject previous)
    {
        previous.SetActive(false);
        RectTransform page = AddRect("Choose a Case", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero);
        float height = 210f + 73f * practiceCases.Length;
        AddCard("Case Selection Card", page, new Vector2(590f, height), Vector2.zero, Surface);
        AddText("Case Selection Title", page, "Choose a Case", 43, new Vector2(520f, 60f),
            new Vector2(0f, height / 2f - 62f), Ink, true);
        for (int i = 0; i < practiceCases.Length; i++)
        {
            PracticeCase clinicalCase = practiceCases[i];
            AddButton($"Case {i + 1} Button", page, clinicalCase.label, new Vector2(360f, 60f),
                new Vector2(0f, height / 2f - 141f - i * 73f), ButtonStyle.Primary,
                () => LoadPracticeDestination(clinicalCase.scene, true), 22f);
        }
        AddButton("Back to Tutorial Completion Button", page, "BACK", new Vector2(220f, 52f),
            new Vector2(0f, -height / 2f + 48f), ButtonStyle.Secondary, () =>
            {
                page.gameObject.SetActive(false);
                Destroy(page.gameObject);
                previous.SetActive(true);
            }, 18f);
    }

    private static Animator ResolvePatientAnimator(Transform target)
    {
        Animator direct = target != null ? target.GetComponentInParent<Animator>() : null;
        if (direct != null && direct.isHuman)
            return direct;

        Animator nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (Animator candidate in FindObjectsByType<Animator>(
                     FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (candidate == null || !candidate.isHuman || target == null)
                continue;
            float distance = (candidate.transform.position - target.position).sqrMagnitude;
            if (distance >= nearestDistance)
                continue;
            nearest = candidate;
            nearestDistance = distance;
        }
        return nearest;
    }

    private static Vector3 ResolveBedsideViewCenter(
        Transform fallback, Animator patientAnimator)
    {
        if (patientAnimator == null)
            return fallback.position;

        Transform chest = patientAnimator.GetBoneTransform(HumanBodyBones.Chest) ??
                          patientAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
        Transform headBone = patientAnimator.GetBoneTransform(HumanBodyBones.Head);
        if (chest != null && headBone != null)
            return Vector3.Lerp(chest.position, headBone.position, 0.42f);
        if (headBone != null)
            return Vector3.Lerp(fallback.position, headBone.position, 0.55f);
        return fallback.position;
    }

    private void LoadPracticeDestination(string scene, bool openBriefing = false)
    {
        if (starting) return;
        if (!Application.CanStreamedLevelBeLoaded(scene))
        {
            Debug.LogError("ITQAN scene is missing from the build scene list: " + scene, this);
            return;
        }

        starting = true;
        StartCoroutine(LoadPracticeDestinationRoutine(scene, openBriefing));
    }

    private IEnumerator ReframeEcgWhenReady()
    {
        float deadline = Time.unscaledTime + 6f;
        while (bedsideViewActive && activeBedsideExam == BedsideExam.Ecg &&
               ecg != null && !ecg.PatientIsLyingDown && Time.unscaledTime < deadline)
            yield return null;

        if (bedsideViewActive && activeBedsideExam == BedsideExam.Ecg && ecg != null)
            PositionEcgCamera(ecg.PatientTarget);
    }

    private void PositionEcgCamera(Transform target)
    {
        if (target == null || xrOrigin == null || head == null)
            return;

        Animator patientAnimator = ResolvePatientAnimator(target);
        Vector3 viewCenter = target.position;
        if (patientAnimator != null &&
            TryGetCombinedRendererBounds(patientAnimator.transform, out Bounds patientBounds))
            viewCenter = patientBounds.center + Vector3.up * 0.04f;

        // Once the patient is supine, the rig's forward vector is not a safe
        // bedside direction. Preserve the side from which the student was
        // already viewing the patient and raise/pull back for the whole body.
        Vector3 towardStudent = Vector3.ProjectOnPlane(
            head.position - viewCenter, Vector3.up).normalized;
        if (towardStudent.sqrMagnitude < 0.001f && patientAnimator != null)
            towardStudent = Vector3.ProjectOnPlane(
                patientAnimator.transform.forward, Vector3.up).normalized;
        if (towardStudent.sqrMagnitude < 0.001f)
            towardStudent = Vector3.forward;

        Vector3 eye = viewCenter + towardStudent * 1.75f + Vector3.up * 0.58f;
        xrOrigin.MatchOriginUpCameraForward(Vector3.up, -towardStudent);
        xrOrigin.MoveCameraToWorldLocation(eye);
        if (!UnityEngine.XR.XRSettings.isDeviceActive)
            head.rotation = Quaternion.LookRotation(viewCenter - head.position, Vector3.up);

        if (bedsideTool != null && ecg != null && bedsideTool == ecg.Equipment)
        {
            Vector3 cartPosition = head.position + head.forward * 1.0f +
                                   head.right * 0.90f - Vector3.up * 0.55f;
            bedsideTool.SetPositionAndRotation(
                cartPosition, Quaternion.LookRotation(towardStudent, Vector3.up));
            foreach (OSCEReturnToHome returnHome in
                     bedsideTool.GetComponentsInChildren<OSCEReturnToHome>(true))
                returnHome.SetHomeToCurrent();
        }
        AnchorBedsideCanvasInWorld();
        transform.position += Vector3.down * 0.22f;
    }

    private void PositionBedsideCamera(Transform target)
    {
        if (target == null || xrOrigin == null || head == null)
            return;
        Animator patientAnimator = ResolvePatientAnimator(target);
        Vector3 outward = patientAnimator != null
            ? Vector3.ProjectOnPlane(patientAnimator.transform.forward, Vector3.up).normalized
            : Vector3.ProjectOnPlane(target.forward, Vector3.up).normalized;
        Vector3 towardStudent = Vector3.ProjectOnPlane(
            head.position - target.position, Vector3.up).normalized;
        if (outward.sqrMagnitude > 0.001f && towardStudent.sqrMagnitude > 0.001f &&
            Vector3.Dot(outward, towardStudent) < 0f)
            outward = -outward;
        if (outward.sqrMagnitude < 0.001f)
            outward = towardStudent.sqrMagnitude > 0.001f ? towardStudent : Vector3.forward;

        Vector3 viewCenter = ResolveBedsideViewCenter(target, patientAnimator);
        Vector3 eye = viewCenter + outward * bedsideCloseDistance +
                      Vector3.up * bedsideEyeHeightOffset;
        xrOrigin.MatchOriginUpCameraForward(Vector3.up, -outward);
        xrOrigin.MoveCameraToWorldLocation(eye);
        if (!UnityEngine.XR.XRSettings.isDeviceActive)
            head.rotation = Quaternion.LookRotation(viewCenter - head.position, Vector3.up);
        AnchorBedsideCanvasInWorld();
    }

    private void RefreshBedsideProgress()
    {
        if (!activeBedsideExam.HasValue || bedsideStatusText == null ||
            bedsideProgressFill == null)
            return;

        string status = "Ready";
        float progress = 0f;
        bool completed = false;
        switch (activeBedsideExam.Value)
        {
            case BedsideExam.Guided:
            case BedsideExam.BloodPressure:
                if (physicalExaminationController != null)
                {
                    status = physicalExaminationController.BedsideStatus;
                    progress = physicalExaminationController.BedsideProgress;
                    completed = physicalExaminationController.BedsideCompleted;
                }
                break;
            case BedsideExam.Heart:
            case BedsideExam.Lungs:
                if (stethoscope != null)
                {
                    status = stethoscope.BedsideStatus;
                    progress = stethoscope.BedsideProgress;
                    completed = stethoscope.BedsideCompleted;
                }
                break;
            case BedsideExam.Vitals:
                if (pulseOximeter != null)
                {
                    status = pulseOximeter.BedsideStatus;
                    progress = pulseOximeter.BedsideProgress;
                    completed = pulseOximeter.BedsideCompleted;
                }
                break;
            case BedsideExam.Temperature:
                if (thermometer != null)
                {
                    status = thermometer.BedsideStatus;
                    progress = thermometer.BedsideProgress;
                    completed = thermometer.BedsideCompleted;
                }
                break;
            case BedsideExam.Ecg:
                if (ecg != null)
                {
                    status = ecg.BedsideStatus;
                    progress = ecg.BedsideProgress;
                    completed = ecg.BedsideCompleted;
                }
                break;
        }

        ApplyBedsideProgress(status, progress, completed);
    }

    private IEnumerator LoadPracticeDestinationRoutine(string scene, bool openBriefing)
    {
        OSCESimulationFlow flow = GetComponent<OSCESimulationFlow>();
        if (practiceTutorial || flow != null)
        {
            if (practiceTutorial) practiceTutorial.PrepareToLeave();
            var shutdown = flow != null ? flow.ConversationShutdown : null;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (shutdown != null && !shutdown.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        openBriefingOnNextLoad = openBriefing;
        SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
    }

    private void ShowFeedback()
    {
        if (!stationCompleted || completionPage == null || feedbackPage == null)
            return;

        completionPage.SetActive(false);
        feedbackPage.SetActive(true);
        RefreshFeedbackView();
    }

    private void ShowCompletion()
    {
        if (!stationCompleted || completionPage == null || feedbackPage == null)
            return;

        feedbackPage.SetActive(false);
        completionPage.SetActive(true);
        RefreshCompletionStatus();
    }

    /// <summary>Leaves a finished station for the case list in the ITQAN menu.</summary>
    private void LeaveStation()
    {
        if (starting) return;
        if (!Application.CanStreamedLevelBeLoaded(HomeScene))
        {
            ExitToEmptyRoom();
            return;
        }
        examinationLog?.SaveNow();
        evaluationSessionData?.SaveNow();
        OSCESimulationFlow flow = GetComponent<OSCESimulationFlow>();
        if (flow != null) flow.StopConversation();
        evalLeaveConfirmUntil = 0f;
        if (evalHomeLabel != null) evalHomeLabel.text = "OPENING CASES...";
        ReturnHome();
    }

    private void ExitToEmptyRoom()
    {
        if (exitedToEmptyRoom)
            return;
        CloseBedsideView();
        exitedToEmptyRoom = true;

        // Stop timing without clearing the completed duration or feedback data.
        stationActive = false;
        if (timerRoutine != null)
        {
            StopCoroutine(timerRoutine);
            timerRoutine = null;
        }

        examinationLog?.SaveNow();
        evaluationSessionData?.SaveNow();

        OSCESimulationFlow simulationFlow = GetComponent<OSCESimulationFlow>();
        if (simulationFlow != null)
            simulationFlow.EndSimulation();

        // The patient is also listed here in this scene. This fallback keeps
        // the empty-room result safe if the scene flow is reconfigured later.
        SetAllActive(showOnStart, false);
        SetAllActive(hideOnStart, false);

        welcomePage.SetActive(false);
        briefingPage.SetActive(false);
        consultationHudPage.SetActive(false);
        examinationMenuPage.SetActive(false);
        endConfirmationPage.SetActive(false);
        completionPage.SetActive(false);
        feedbackPage.SetActive(false);
        SetExaminationToolsActive(false);
        SetExaminationReadoutsSuppressed(true);

        if (examinationBoard != null) examinationBoard.SetActive(false);

        // Hide the consultation/debug UI without unloading the room. Reusing
        // the current scene keeps the hospital environment and all completed
        // in-memory session/evaluator data intact.
        Canvas[] sceneCanvases = FindObjectsByType<Canvas>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < sceneCanvases.Length; i++)
            sceneCanvases[i].gameObject.SetActive(false);

        Debug.Log(
            "OSCE_RETURNED_TO_EMPTY_ROOM: patient, consultation controls, timers, debug panels and UI hidden; scene data preserved.");
    }

    /// <summary>
    /// Call while the future evaluator is preparing a result.
    /// </summary>
    public void SetFeedbackLoading()
    {
        ResetEvaluationPresentation(OSCEFeedbackDisplayState.Loading);
        feedbackState = OSCEFeedbackDisplayState.Loading;
        feedbackData = null;
        feedbackErrorMessage = null;
        showingEditorOnlyTestData = false;
        RefreshFeedbackViewIfVisible();
    }

    /// <summary>
    /// Call when no evaluator result exists for this station.
    /// </summary>
    public void SetFeedbackUnavailable()
    {
        ResetEvaluationPresentation(OSCEFeedbackDisplayState.Unavailable);
        feedbackState = OSCEFeedbackDisplayState.Unavailable;
        feedbackData = null;
        feedbackErrorMessage = null;
        showingEditorOnlyTestData = false;
        RefreshFeedbackViewIfVisible();
    }

    /// <summary>
    /// Call when feedback retrieval fails. The message should be a short,
    /// student-safe explanation rather than an exception or stack trace.
    /// </summary>
    public void SetFeedbackError(string message)
    {
        ResetEvaluationPresentation(OSCEFeedbackDisplayState.Error);
        feedbackState = OSCEFeedbackDisplayState.Error;
        feedbackData = null;
        feedbackErrorMessage = message;
        showingEditorOnlyTestData = false;
        RefreshFeedbackViewIfVisible();
    }

    /// <summary>
    /// Future evaluator integration point. No scores or inferred content are
    /// created here; only the evaluator-provided lists are displayed.
    /// </summary>
    public void ReceiveEvaluationResults(OSCEFeedbackData results)
    {
        if (results == null || !results.HasAnyItems())
        {
            SetFeedbackUnavailable();
            return;
        }

        // Diagnostic/editor and incomplete results may retain an internal
        // total for audit purposes, but must never appear as an official
        // student grade.
        bool suppressDiagnosticGrade = results.editorOnlyTestData ||
            results.assessmentStatus == "DRAFT_REVIEW_ONLY" ||
            results.assessmentStatus == "INCOMPLETE" ||
            (!string.IsNullOrWhiteSpace(results.statusMessage) &&
             results.statusMessage.IndexOf(
                 "NO FINAL GRADE", System.StringComparison.OrdinalIgnoreCase) >= 0);
        if (suppressDiagnosticGrade)
        {
            results.hasValidatedFinalScore = false;
            results.totalScore = 0f;
            results.passFail = null;
            results.categoryScores?.Clear();
        }

        ResetEvaluationPresentation(OSCEFeedbackDisplayState.Ready);
        feedbackData = results;
        feedbackState = OSCEFeedbackDisplayState.Ready;
        feedbackErrorMessage = null;
        showingEditorOnlyTestData = results.editorOnlyTestData;
        RefreshFeedbackViewIfVisible();
    }

    private void RefreshFeedbackViewIfVisible()
    {
        // Evaluator results normally arrive while the completion page is
        // showing and the feedback page is inactive. Store the result now and
        // build the feedback views after VIEW FEEDBACK activates the page.
        RefreshCompletionStatus();
        if (feedbackPage == null || feedbackPage.activeInHierarchy)
            RefreshFeedbackView();
    }

#if UNITY_EDITOR
    [ContextMenu("Feedback/Editor Test: Loading State")]
    private void LoadEditorOnlyFeedbackLoadingState()
    {
        SetFeedbackLoading();
    }

    [ContextMenu("Feedback/Editor Test: Error State")]
    private void LoadEditorOnlyFeedbackErrorState()
    {
        SetFeedbackError("Editor-only test error.");
    }

    [ContextMenu("Feedback/Editor Test: Scrollable Sample")]
    private void LoadEditorOnlyFeedbackTestData()
    {
        if (!enableEditorOnlyFeedbackTestData)
        {
            Debug.LogWarning(
                "Enable 'Editor Only Feedback Test Data' before loading the explicitly labelled test sample.");
            return;
        }

        OSCEFeedbackData testData = new OSCEFeedbackData();
        testData.editorOnlyTestData = true;
        testData.whatYouDidWell.Add("[EDITOR TEST] Example strength item used only to verify list spacing.");
        testData.whatYouDidWell.Add("[EDITOR TEST] A second example item used to verify wrapped text at VR-readable sizes.");
        testData.whatYouDidWell.Add("[EDITOR TEST] A third example item used to exercise vertical scrolling.");
        testData.whatNeedsImprovement.Add("[EDITOR TEST] Example improvement item used only for layout testing.");
        testData.whatNeedsImprovement.Add("[EDITOR TEST] Another non-evaluative placeholder used to test multiple rows.");
        testData.whatNeedsImprovement.Add("[EDITOR TEST] A longer placeholder that verifies the panel can wrap feedback without clipping or overlapping the next item.");
        testData.recommendations.Add("[EDITOR TEST] Example recommendation item used only for layout testing.");
        testData.recommendations.Add("[EDITOR TEST] Another placeholder recommendation used to test the scroll area.");
        testData.recommendations.Add("[EDITOR TEST] Final placeholder item; this is not student feedback.");

        feedbackData = testData;
        feedbackState = OSCEFeedbackDisplayState.Ready;
        feedbackErrorMessage = null;
        showingEditorOnlyTestData = true;
        RefreshFeedbackView();
    }
#endif

    private void OnBeginStationPressed()
    {
        if (starting) return;
        var evaluator = UsesV3Station ? FindFirstObjectByType<OSCEEvaluatorController>() : null;
        if (evaluator != null && evaluator.UsesHostedAccount)
        {
            if (!evaluator.AccountBusy) StartCoroutine(AuthorizeStation(evaluator));
            return;
        }
        StartAuthorizedStation();
    }

    private void StartAuthorizedStation()
    {
        if (starting) return;
        bool loadScene = !string.IsNullOrEmpty(consultationScene);

        if (loadScene && !Application.CanStreamedLevelBeLoaded(consultationScene))
        {
            Debug.LogError(
                "Scene not found: " + consultationScene +
                ". Add it to Build Profiles > Scene List.");
            return;
        }

        starting = true;
        StartCoroutine(StartRoutine(loadScene));
    }

    private IEnumerator StartRoutine(bool loadScene)
    {
        if (startButton != null) startButton.interactable = false;
        if (beginStationButton != null) beginStationButton.interactable = false;
        yield return Fade(group.alpha, 0f, fadeTime * 0.7f);

        if (loadScene)
        {
            SceneManager.LoadSceneAsync(consultationScene);
            yield break;
        }

        // Same-scene mode: move the user, start the existing consultation flow,
        // then swap only the pre-station screens for the compact HUD.
        MoveUserTo(userStartPoint);
        LetUserStepCloser();
        SetAllActive(hideOnStart, false);
        SetAllActive(showOnStart, true);
        if (UsesV3Station && ecg && ecg.Equipment) ecg.Equipment.gameObject.SetActive(false);
        onStart?.Invoke();
        AnchorConsultationCanvasInWorld();

        SetPreStationSceneUiActive(false);
        welcomePage.SetActive(false);
        briefingPage.SetActive(false);
        examinationMenuPage.SetActive(false);
        endConfirmationPage.SetActive(false);
        completionPage.SetActive(false);
        feedbackPage.SetActive(false);
        consultationHudPage.SetActive(false);

        ApplyConvaiDebugVisibility();
        RepairTranscriptOrientation();
        ApplyConversationPanelTheme();
        AnchorConversationPanelBesideHud();
        SetConversationPanelVisible(false);

        // Nothing starts, the timer included, until the patient is connected.
        ShowConnecting();
        yield return Fade(0f, 1f, fadeTime);
        yield return WaitForPatient();
        if (stationLeft) yield break;

        if (UsesV3Station)
            GetComponent<OSCESimulationFlow>()?.EnableV3PatientConcern();
        consultationHudPage.SetActive(true);
        PlayPageIn(consultationHudPage);
        SetConversationPanelVisible(true);
        PlaceGeneratedBloodPressureCuff();
        SetExaminationToolsActive(true);
        AttachGrabHighlights();
        SetExaminationReadoutsSuppressed(false);

        if (examinationBoard != null) examinationBoard.SetActive(true);
        StartStationTimer();
        starting = false;
    }

    private void StartStationTimer()
    {
        if (timerRoutine != null)
            StopCoroutine(timerRoutine);

        remainingStationSeconds = Mathf.Max(1f, stationDurationSeconds);
        stationElapsedSeconds = 0f;
        stationActive = true;
        stationCompleted = false;
        BeginSubtitleSession();
        SetFeedbackUnavailable();
        examinationLog?.BeginSession(caseLabel);
        examinationBridge = examinationBridge ??
                            OSCEExaminationRuntimeBridge.Attach(examinationLog);
        examinationBridge?.BeginStation(UsesV3Station);
        bool hasObservedInstrumentPath = examinationBridge != null &&
            (examinationBridge.PulseOximetryAvailable ||
             examinationBridge.CardiacContextAvailable ||
             examinationBridge.RespiratoryAuscultationAvailable);
        string examinationSystemStatus = examinationBridge != null &&
            examinationBridge.AllRubricPhysicalCriteriaAvailable
                ? "instrumented"
                : hasObservedInstrumentPath || vitalSignsAvailable ||
                  cardiovascularExaminationAvailable || respiratoryExaminationAvailable
                    ? "partially_instrumented"
                    : "not_instrumented";
        evaluationSessionData?.BeginSession(
            examinationLog?.CurrentSession, caseLabel, examinationSystemStatus, stationAccountScope);
        UpdateTimerDisplay();
        timerRoutine = StartCoroutine(StationTimerRoutine());
    }

    private IEnumerator StationTimerRoutine()
    {
        while (stationActive && remainingStationSeconds > 0f)
        {
            yield return null;
            if (stationPaused) continue;
            remainingStationSeconds = Mathf.Max(
                0f, remainingStationSeconds - Time.unscaledDeltaTime);
            UpdateTimerDisplay();
        }

        timerRoutine = null;

        if (stationActive)
            CompleteStation(true);
    }

    private void UpdateTimerDisplay()
    {
        if (timerText == null)
            return;

        int totalSeconds = Mathf.CeilToInt(Mathf.Max(0f, remainingStationSeconds));
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;
        timerText.text = $"{minutes:00}:{seconds:00}";

        // Final minute: a calm colour blend over ~0.6 s. No flashing or pulsing.
        bool warning = stationActive && remainingStationSeconds <= 60f;
        float goal = warning ? 1f : 0f;
        timerWarningBlend = ITQANFeedback.ReducedMotion || !Application.isPlaying
            ? goal
            : Mathf.MoveTowards(timerWarningBlend, goal, Time.unscaledDeltaTime / 0.6f);
        float w = timerWarningBlend;
        timerText.color = Color.Lerp(Ink, Terracotta, w);

        if (timerWarningText != null)
        {
            bool show = w > 0.001f;
            if (timerWarningText.gameObject.activeSelf != show) timerWarningText.gameObject.SetActive(show);
            timerWarningText.color = WithAlpha(Terracotta, w);
        }

        if (timerBarFill != null)
        {
            float fraction = stationDurationSeconds > 0f
                ? Mathf.Clamp01(remainingStationSeconds / stationDurationSeconds)
                : 0f;
            float height = timerBarFill.rectTransform.sizeDelta.y;
            timerBarFill.rectTransform.sizeDelta =
                new Vector2(Mathf.Max(height, timerBarWidth * fraction), height);
            timerBarFill.color = Color.Lerp(Accent, Terracotta, w);
        }

        if (timerPanelImage != null)
        {
            Color panelColor = Color.Lerp(Surface, TimerWarningSurface, w);
            panelColor.a = panelOpacity;
            timerPanelImage.color = panelColor;
        }
    }

    private void CompleteStation(bool timerExpired)
    {
        if (!stationActive || stationCompleted)
            return;

        CloseBedsideView();
        stationActive = false;
        stationCompleted = true;

        if (timerRoutine != null)
        {
            StopCoroutine(timerRoutine);
            timerRoutine = null;
        }

        if (timerExpired)
        {
            remainingStationSeconds = 0f;
            UpdateTimerDisplay();
        }

        stationElapsedSeconds = Mathf.Max(0f,
            Mathf.Max(1f, stationDurationSeconds) - remainingStationSeconds);
        if (completionMetaText != null)
            completionMetaText.text = caseLabel + "   |   Time used " +
                                      FormatClock(stationElapsedSeconds) +
                                      (timerExpired ? "   |   Time expired" : string.Empty);

        AnchorPostStationCanvasInWorld();

        if (examinationBoard != null) examinationBoard.SetActive(false);
        // The consultation is over: remove its panels and examination equipment.
        SetConversationPanelVisible(false);
        SetExaminationToolsActive(false);
        SetExaminationReadoutsSuppressed(true);

        consultationHudPage.SetActive(false);
        examinationMenuPage.SetActive(false);
        endConfirmationPage.SetActive(false);
        feedbackPage.SetActive(false);
        completionPage.SetActive(!UsesV3Station);
        RefreshCompletionStatus();

        string completionStatus =
            timerExpired ? "completed_timer_expired" : "completed_by_student";
        string completionReason =
            timerExpired ? "timer_expired" : "student_ended_station";

        if (UsesV3Station && !ecgViewed && !string.IsNullOrEmpty(ecgOrderId))
            examinationLog?.MarkInstrumentExaminationNotCompleted(ecgOrderId, "The ECG result was not viewed.");
        examinationBridge?.EndStation();
        examinationLog?.EndSession(completionStatus);
        evaluationSessionData?.CompleteSession(
            examinationLog?.CurrentSession,
            completionStatus,
            completionReason,
            deferEvaluation: UsesV3Station);

        // The transcript snapshot is taken above. Now close the conversation so the
        // patient cannot keep listening or replying after the station has ended
        // (the patient stays visible until the student exits the room).
        OSCESimulationFlow simulationFlow = GetComponent<OSCESimulationFlow>();
        if (simulationFlow != null)
            simulationFlow.StopConversation();

        if (UsesV3Station)
        {
            BeginV3Reasoning();
            return;
        }
        onStationCompleted?.Invoke();
        Debug.Log(timerExpired
            ? "OSCE_STATION_COMPLETED: station timer reached 00:00."
            : "OSCE_STATION_COMPLETED: student confirmed END STATION.");
    }

    private void SetPreStationSceneUiActive(bool active)
    {
        if (serializedWelcomePanel != null)
            serializedWelcomePanel.SetActive(false);
        if (settingsButtonObject != null)
            settingsButtonObject.SetActive(active);

        // Never carry an open Settings modal into the consultation.
        if (!active && settingsPanelObject != null)
            settingsPanelObject.SetActive(false);
    }

    /// <summary>
    /// In VR you move the XR Origin (the rig), not the camera itself.
    /// This turns the user to face the point's forward direction and puts
    /// their head above the point, with their feet at the point's height.
    /// </summary>
    private void MoveUserTo(Transform point)
    {
        if (point == null) return;

        if (xrOrigin == null)
            xrOrigin = FindFirstObjectByType<XROrigin>();

        if (xrOrigin == null)
        {
            Debug.LogWarning("No XR Origin found, so the user was not moved.");
            return;
        }

        // 1) Rotate the rig around the head so the user faces the point's forward
        Vector3 forward = Vector3.ProjectOnPlane(point.forward, Vector3.up);
        if (forward.sqrMagnitude > 0.001f)
            xrOrigin.MatchOriginUpCameraForward(Vector3.up, forward.normalized);

        // 2) Slide the rig so the head is above the point
        xrOrigin.MoveCameraToWorldLocation(point.position);

        // 3) Put the floor at the point's height
        Vector3 p = xrOrigin.transform.position;
        p.y = point.position.y;
        xrOrigin.transform.position = p;
    }

    private static void SetAllActive(GameObject[] objects, bool active)
    {
        if (objects == null) return;

        foreach (GameObject go in objects)
        {
            if (go != null) go.SetActive(active);
        }
    }

    private IEnumerator Fade(float from, float to, float time)
    {
        float t = 0f;
        while (t < time)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(from, to, Mathf.Clamp01(t / time));
            yield return null;
        }
        group.alpha = to;
    }

    // -------------------------------------------------------------- helpers

    private float timerWarningBlend;
    private static readonly Color TimerWarningSurface = Hex("#F7E6DC");

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }

    private static Color WithAlpha(Color color, float alpha)
    {
        color.a = alpha;
        return color;
    }

    private static string FormatClock(float seconds)
    {
        int total = Mathf.Max(0, Mathf.RoundToInt(seconds));
        return $"{total / 60:00}:{total % 60:00}";
    }

    private static string FormatMinutes(float seconds)
    {
        int minutes = Mathf.Max(1, Mathf.RoundToInt(seconds / 60f));
        return minutes + " MIN";
    }

    private static string FormatMinutesLong(float seconds)
    {
        int minutes = Mathf.Max(1, Mathf.RoundToInt(seconds / 60f));
        return minutes + "<size=45%><color=#" + ColorUtility.ToHtmlStringRGB(InkSoft) + "> " +
               (minutes == 1 ? "minute" : "minutes") + "</color></size>";
    }

    /// <summary>
    /// Anti-aliased rounded-rectangle sprite, 9-sliced. A feather above 1
    /// produces a soft edge (used for shadows).
    /// </summary>
    private Sprite MakeRoundedSprite(int radius, float feather = 1f)
    {
        const int size = 128;
        radius = Mathf.Clamp(radius, 1, size / 2);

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
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = feather <= 1f
                    ? 1f - EdgeStep(radius - 0.5f, radius + 0.5f, dist)
                    : 1f - EdgeStep(radius - feather, radius, dist);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();

        float border = Mathf.Min(radius, size / 2 - 1);
        return Sprite.Create(
            tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect,
            new Vector4(border, border, border, border));
    }

    /// <summary>GLSL-style smoothstep: 0 below edge0, 1 above edge1.</summary>
    private static float EdgeStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private Sprite MakeRingSprite()
    {
        const int size = 128;
        const float outer = 60f;
        const float inner = 50f;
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
                float px = x + 0.5f - size * 0.5f;
                float py = y + 0.5f - size * 0.5f;
                float r = Mathf.Sqrt(px * px + py * py);
                float ring = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - inner + 0.5f);
                float angle = (Mathf.Atan2(py, px) * Mathf.Rad2Deg + 360f) % 360f;
                float arc = Mathf.Clamp01(angle / 270f);
                float alpha = angle <= 270f ? ring * Mathf.Lerp(0.15f, 1f, arc) : 0f;
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private GameObject FindDirectChild(string childName)
    {
        Transform child = transform.Find(childName);
        return child != null ? child.gameObject : null;
    }

    private RectTransform AddRect(string name, Transform parent,
                                  Vector2 size, Vector2 position)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.layer = gameObject.layer;
        obj.transform.SetParent(parent, false);

        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return rect;
    }

    private Image AddImage(string name, Transform parent, Vector2 size,
                           Vector2 position, Color color, Sprite sprite = null)
    {
        RectTransform rect = AddRect(name, parent, size, position);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (overlayImageMaterial != null)
            image.material = overlayImageMaterial;

        if (sprite != null)
        {
            image.sprite = sprite;
            image.type = Image.Type.Sliced;

            // Thin pills (progress bars, glyph strokes): shrink the corner
            // radius to half the short side so ends stay round, not tapered.
            float halfShort = Mathf.Min(size.x, size.y) * 0.5f;
            if (sprite == buttonShape && halfShort > 0f && halfShort < 32f)
                image.pixelsPerUnitMultiplier = 32f / halfShort;
        }
        return image;
    }

    private TextMeshProUGUI AddText(string name, Transform parent, string content,
                                    float fontSize, Vector2 size, Vector2 position,
                                    Color color, bool semiBold = false,
                                    TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        RectTransform rect = AddRect(name, parent, size, position);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();

        TMP_FontAsset font = ResolveFontAsset(semiBold);
        if (font != null)
        {
            // Assigning the font before the string forces TMP to initialise
            // both m_fontAsset and m_sharedMaterial even under an inactive page.
            text.font = font;
            if (text.fontSharedMaterial == null && font.material != null)
                text.fontSharedMaterial = font.material;
            Material overlay = GetOverlayFontMaterial(font.material);
            if (overlay != null)
                text.fontSharedMaterial = overlay;
        }
        else
        {
            Debug.LogError("No valid TextMesh Pro font asset is available for " + name + ".");
        }

        text.text = content;
        if (semiBold && poppinsSemiBold == null)
            text.fontStyle = FontStyles.Bold;

        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private Material GetOverlayFontMaterial(Material source)
    {
        if (!drawUiOnTopOfScene || source == null)
            return null;

        if (!overlayFontMaterials.TryGetValue(source, out Material overlay) || overlay == null)
        {
            overlay = new Material(source) { name = source.name + " (ITQAN Overlay)" };
            overlay.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
            overlayFontMaterials[source] = overlay;
        }
        return overlay;
    }

    private TMP_FontAsset ResolveFontAsset(bool semiBold)
    {
        TMP_FontAsset preferred = semiBold ? poppinsSemiBold : poppinsRegular;
        if (preferred != null && preferred.material != null && preferred.faceInfo.familyName == "Poppins")
            return preferred;

        TMP_FontAsset branded = ITQANUiKit.Poppins(semiBold);
        if (branded != null) return branded;
        if (preferred != null && preferred.material != null)
            return preferred;

        TMP_FontAsset alternate = semiBold ? poppinsRegular : poppinsSemiBold;
        if (alternate != null && alternate.material != null)
            return alternate;

        if (uiFont != null && uiFont.material != null)
            return uiFont;

        if (runtimeFallbackFont == null)
            runtimeFallbackFont = TMP_Settings.defaultFontAsset;
        if (runtimeFallbackFont == null)
            runtimeFallbackFont = Resources.Load<TMP_FontAsset>(
                "Fonts & Materials/LiberationSans SDF");

        return runtimeFallbackFont != null && runtimeFallbackFont.material != null
            ? runtimeFallbackFont
            : null;
    }

#if UNITY_EDITOR
    public enum EditorPreviewPage { Consultation, ExaminationMenu, EndConfirmation, Welcome, Briefing, Completion, Feedback }

    // The editor window calls these methods only on a disposable copy of this component.
    public void BuildEditorPreview()
    {
        // Keep the preview board under the disposable canvas.
        examinationBoardAnchor = examinationBoardAnchor != null ? transform : null;
        head = new GameObject("Preview Head").transform;
        head.SetParent(transform, false);
        SetupCanvas(editorPreview: true);
        BuildUI();
    }

    public void SyncEditorPreview(ITQANWelcomeUI source, EditorPreviewPage page)
    {
        Transform start = source.userStartPoint;
        bool preStation = page is EditorPreviewPage.Welcome or EditorPreviewPage.Briefing;
        Transform pose = preStation || start == null ? source.head : start;
        Vector3 eyePosition = pose != null ? pose.position : source.transform.position;
        if (pose == start && start != null) eyePosition += Vector3.up * 1.65f;
        Quaternion eyeRotation = pose != null ? pose.rotation : source.transform.rotation;
        head.SetPositionAndRotation(eyePosition, eyeRotation);

        if (preStation)
        {
            transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            transform.localScale = source.transform.lossyScale;
            generatedRoot.localScale = preStationRootScale;
            if (!keepSceneTransform) PlaceInFrontOfUser();
        }
        else if (page is EditorPreviewPage.Completion or EditorPreviewPage.Feedback)
            AnchorPostStationCanvasInWorld();
        else
            AnchorConsultationCanvasInWorld();

        welcomePage.SetActive(page == EditorPreviewPage.Welcome);
        briefingPage.SetActive(page == EditorPreviewPage.Briefing);
        consultationHudPage.SetActive(page is EditorPreviewPage.Consultation or EditorPreviewPage.ExaminationMenu);
        examinationMenuPage.SetActive(page == EditorPreviewPage.ExaminationMenu);
        endConfirmationPage.SetActive(page == EditorPreviewPage.EndConfirmation);
        completionPage.SetActive(page == EditorPreviewPage.Completion);
        feedbackPage.SetActive(page == EditorPreviewPage.Feedback);

        if (examinationBoard != null && source.examinationBoardAnchor != null)
        {
            Transform anchor = source.examinationBoardAnchor;
            examinationBoard.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            examinationBoard.transform.localScale = anchor.lossyScale * (0.001f / Mathf.Abs(transform.lossyScale.x));
            examinationBoard.SetActive(page is EditorPreviewPage.Consultation or EditorPreviewPage.ExaminationMenu);
        }
    }

#endif

    private static void DestroyGeneratedObject(Object generated)
    {
        if (Application.isPlaying) Destroy(generated);
        else DestroyImmediate(generated);
    }

    private void OnDestroy()
    {
        ITQANSettings.Changed -= ApplySubtitleSetting;
        if (physicalExaminationController != null)
            physicalExaminationController.InstructionChanged -= UpdateBedsideInstruction;
        if (ITQANFeedback.AudioQuietRequested == (System.Func<bool>)IsClinicalAudioActive)
            ITQANFeedback.AudioQuietRequested = null;
        if (Application.isPlaying && examinationBoard != null) Destroy(examinationBoard);
        DestroySprite(panelShape);
        DestroySprite(smallShape);
        DestroySprite(buttonShape);
        DestroySprite(circleShape);
        DestroySprite(shadowShape);
        DestroySprite(ringShape);
        DestroySprite(fullRingShape);
        if (overlayImageMaterial != null) DestroyGeneratedObject(overlayImageMaterial);
        foreach (Material material in overlayFontMaterials.Values)
            if (material != null) DestroyGeneratedObject(material);
    }

    private static void DestroySprite(Sprite sprite)
    {
        if (sprite == null) return;
        DestroyGeneratedObject(sprite.texture);
        DestroyGeneratedObject(sprite);
    }
}
