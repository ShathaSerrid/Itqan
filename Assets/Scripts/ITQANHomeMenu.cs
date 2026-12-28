using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// ITQAN app home (first scene in the build), laid out as one large app
/// window floating in the user's room (passthrough):
///   Welcome and Sign in  - split screen: brand panel left, content right
///   Home, Clinical cases, Case details, Settings - sidebar navigation + page
/// Entering a case loads the VR medical room, which opens on the sponsor thanks
/// and case briefing. Sign-in uses the station's OSCEEvaluatorController
/// account code, so the login is stored on the device and the station
/// recognises it.
/// </summary>
[RequireComponent(typeof(Canvas))]
public sealed class ITQANHomeMenu : MonoBehaviour
{
    [Serializable]
    public sealed class CaseEntry
    {
        public string number = "CASE 01";
        public string title = "Chest discomfort";
        public string specialty = "Cardiology";
        public string patient = "Michael Turner, 58-year-old man";
        [TextArea(2, 5)]
        public string description =
            "Michael has come to the clinic because of chest discomfort. Take a focused history, " +
            "examine him with the bedside tools and explain your impression to the patient.";
        [Tooltip("Resources path of the patient portrait shown on the case card.")]
        public string portrait = "ITQANUI/PatientPortrait";
        public string scene = "Assets/OSCE_Room_Patient.unity";
    }

    [Header("Content")]
    [SerializeField, TextArea(2, 6)] private string appDescription =
        "ITQAN is a virtual-reality OSCE station. Talk naturally with an AI virtual patient, " +
        "examine him with real clinical tools, and receive rubric-based feedback on your history " +
        "taking, examination and communication.";
    [SerializeField] private CaseEntry[] cases = { new CaseEntry() };
    [SerializeField] private string tutorialScene = ITQANWelcomeUI.TutorialScene;

    [Header("Placement")]
    [SerializeField] private float distance = 1.8f;
    [SerializeField] private float heightOffset = -0.05f;
    [Tooltip("Width of the app window in metres.")]
    [SerializeField] private float worldWidth = 1.7f;
    [Tooltip("Re-centre the window in front of the user when they turn or walk away from it.")]
    [SerializeField] private bool followUser = true;
    [Tooltip("How far (degrees) the user can turn away before the window follows.")]
    [SerializeField] private float followAngle = 40f;
    [Tooltip("How far (metres) the user can walk away before the window follows.")]
    [SerializeField] private float followDistance = 0.7f;
    [SerializeField] private float followSpeed = 3f;

    // Window in canvas units (16:10, like a desktop app window).
    private const float W = 1600f, H = 1000f;
    private const float SidebarW = 330f;
    // Content column for sidebar pages: left edge and width.
    private const float ContentLeft = -800f + SidebarW + 90f;      // -380
    private const float ContentW = 800f - 90f - ContentLeft;       // 1090

    private static readonly Color Ink = ITQANUiKit.Ink, InkSoft = ITQANUiKit.InkSoft, Muted = ITQANUiKit.Muted;
    private static readonly Color Accent = ITQANUiKit.Accent, Surface = ITQANUiKit.Surface,
        Raised = ITQANUiKit.SurfaceRaised, Line = ITQANUiKit.Line, Sand = ITQANUiKit.Sand,
        AccentTint = ITQANUiKit.AccentTint, BrandTint = ITQANUiKit.BrandTint;

    private RectTransform root;
    private CanvasGroup rootGroup;
    private GameObject sidebar;
    private GameObject introPage, signInPage, homePage, casesPage, detailPage, loadingPage, settingsPage;
    private readonly HashSet<GameObject> sidebarPages = new HashSet<GameObject>();
    private GameObject current;
    private OSCEEvaluatorController account;
    private bool leaving;
    private static bool introSeen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession() => introSeen = openCases = false;

    private static bool openCases;

    /// <summary>The next time the menu opens, show the case list instead of the home page.</summary>
    internal static void OpenCasesOnNextLoad() => openCases = true;

    // sign-in
    private TextMeshProUGUI signInMessage, signInActionLabel;
    private TMP_InputField usernameField, passwordField, keyboardTarget;
    private GameObject signInFields, keyboard;
    private Button signInAction, skipButton;
    private bool signInRunning;
    private int signInVersion;
    private int keyLayer;
    private readonly List<TextMeshProUGUI> keyLabels = new List<TextMeshProUGUI>();
    private static readonly string[] KeyLayers =
    {
        "1234567890qwertyuiopasdfghjklzxcvbnm@._-",
        "1234567890QWERTYUIOPASDFGHJKLZXCVBNM@._-",
        "!#$%&()*+,/:;<=>?[]^{}~\"'\\`| @._-"
    };

    // sidebar / home / details
    private readonly List<(GameObject page, Button button, TextMeshProUGUI label, Image marker)> navItems =
        new List<(GameObject, Button, TextMeshProUGUI, Image)>();
    private TextMeshProUGUI sidebarName, sidebarRole, homeGreeting, homeAccountNote;
    private TextMeshProUGUI detailTitle, detailMeta, detailPatient, detailBody, loadingText;
    private RawImage detailPortrait;
    private CaseEntry selectedCase;

    private TMP_FontAsset regular, semiBold;

    private IEnumerator Start()
    {
        regular = ITQANUiKit.Resolve(ITQANUiKit.Poppins(false));
        semiBold = ITQANUiKit.Resolve(ITQANUiKit.Poppins(true));
        account = FindFirstObjectByType<OSCEEvaluatorController>(FindObjectsInactive.Include);
        AddMoreCases();
        SetupCanvas();
        BuildAll();
        rootGroup.alpha = 0f;
        yield return new WaitForSeconds(0.3f);   // let headset tracking settle
        PlaceInFrontOfUser();
        // First launch shows the welcome; coming back from a case or the
        // tutorial goes straight to the home page.
        if (openCases) Show(casesPage);
        else if (introSeen) OpenHome();
        else Show(introPage);
        bool returning = introSeen || openCases;
        openCases = false;
        introSeen = true;
        yield return FadeRoot(0f, 1f, 0.5f);
        // Back from a case: this scene has a fresh account object, so restore the saved sign-in.
        if (returning && account != null && account.UsesHostedAccount && account.AccountName == null)
        {
            yield return account.EnsureAccount(_ => { });
            if (current == homePage && !leaving) RefreshHome();
            if (!signingOut) RefreshSidebar();
        }
    }

    /// <summary>Adds every finished case from Resources/OSCECases after the ones set in this scene.</summary>
    private void AddMoreCases()
    {
        var list = new List<CaseEntry>(cases);
        foreach (OSCECaseProfile profile in OSCECaseProfile.All)
        {
            // Unfinished cases show on the laptop for testing, never in the headset app.
            if (!profile.ready && !Application.isEditor) continue;
            if (list.Exists(entry => entry.scene == profile.scene)) continue;
            list.Add(new CaseEntry
            {
                number = profile.number, title = profile.title, specialty = profile.specialty,
                patient = profile.patient, description = profile.description,
                portrait = profile.portrait, scene = profile.scene
            });
        }
        cases = list.ToArray();
    }

    // ------------------------------------------------------------------ setup

    private void SetupCanvas()
    {
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        if (canvas.worldCamera == null) canvas.worldCamera = Camera.main;
        var rt = (RectTransform)transform;
        rt.sizeDelta = new Vector2(W, H);
        rt.localScale = Vector3.one * (worldWidth / W);
        if (!GetComponent<TrackedDeviceGraphicRaycaster>()) gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
        var raycaster = GetComponent<GraphicRaycaster>();
        if (raycaster == null) raycaster = gameObject.AddComponent<GraphicRaycaster>();
        raycaster.enabled = !UnityEngine.XR.XRSettings.isDeviceActive;

        root = (RectTransform)ITQANUiKit.NewUiObject("ITQAN Home UI", transform, new Vector2(W, H), Vector2.zero,
            typeof(CanvasGroup)).transform;
        rootGroup = root.GetComponent<CanvasGroup>();
    }

    private void PlaceInFrontOfUser()
    {
        if (!TryGetPoseInFront(out Vector3 position, out Quaternion rotation)) return;
        transform.SetPositionAndRotation(position, rotation);
        placed = true;
    }

    private bool TryGetPoseInFront(out Vector3 position, out Quaternion rotation)
    {
        position = transform.position;
        rotation = transform.rotation;
        Camera cam = Camera.main;
        if (cam == null) return false;
        Transform head = cam.transform;
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();
        position = head.position + forward * distance + Vector3.up * heightOffset;
        rotation = Quaternion.LookRotation(forward, Vector3.up);
        return true;
    }

    // ------------------------------------------------------------ follow user

    private bool placed, following;

    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null || !placed) return;
        Transform head = cam.transform;

        // Lazy follow: the window stays still while the user reads it, and glides
        // back in front of them only after they turn or walk clearly away.
        if (followUser && TryGetPoseInFront(out Vector3 target, out Quaternion targetRotation))
        {
            Vector3 toMenu = Vector3.ProjectOnPlane(transform.position - head.position, Vector3.up);
            Vector3 look = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            float angle = toMenu.sqrMagnitude > 0.0001f && look.sqrMagnitude > 0.0001f
                ? Vector3.Angle(look, toMenu) : 0f;
            float offset = Vector3.Distance(transform.position, target);
            if (!following && (angle > followAngle || offset > followDistance)) following = true;
            if (following)
            {
                float k = 1f - Mathf.Exp(-followSpeed * Time.unscaledDeltaTime);
                transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, k),
                    Quaternion.Slerp(transform.rotation, targetRotation, k));
                if (Vector3.Distance(transform.position, target) < 0.02f &&
                    Quaternion.Angle(transform.rotation, targetRotation) < 1f) following = false;
            }
        }

        // The keyboard tilts so its face always points at the user's eyes.
        if (keyboard != null && keyboard.activeInHierarchy)
        {
            var rect = (RectTransform)keyboard.transform;
            Vector3 toHead = rect.parent.InverseTransformPoint(head.position) - rect.localPosition;
            float pitch = Mathf.Atan2(toHead.y, -toHead.z) * Mathf.Rad2Deg;
            rect.localRotation = Quaternion.Euler(Mathf.Clamp(pitch, 0f, 70f), 0f, 0f);
        }
    }

    // ---------------------------------------------------------------- building

    private void BuildAll()
    {
        // The app window itself: one large rounded panel.
        ITQANUiKit.CardPanel("App Window", root, new Vector2(W, H), Vector2.zero, WithAlpha(Surface, 0.985f));

        introPage = BuildIntro();
        signInPage = BuildSignIn();
        loadingPage = BuildLoading();

        sidebar = BuildSidebarFrame();
        homePage = BuildHome();
        casesPage = BuildCaseList();
        detailPage = BuildDetail();
        settingsPage = BuildSettings();
        sidebarPages.UnionWith(new[] { homePage, casesPage, detailPage, settingsPage });
        AddNavItem("Home", homePage, OpenHome, 0);
        AddNavItem("Clinical cases", casesPage, () => Show(casesPage), 1);
        AddNavItem("Settings", settingsPage, OpenSettings, 2);

        foreach (var page in new[] { introPage, signInPage, homePage, casesPage, detailPage, loadingPage, settingsPage })
            page.SetActive(false);
        sidebar.SetActive(false);
    }

    // Brand panel used by the Welcome, Sign in and Loading screens.
    private void BrandPanel(Transform page, string tagline)
    {
        var panel = ITQANUiKit.Panel("Brand Panel", page, new Vector2(600f, 920f), new Vector2(-460f, 0f),
            Sand, ITQANUiKit.Card);
        Logo(panel.transform, new Vector2(360f, 260f), new Vector2(0f, 90f));
        Label(panel.transform, tagline, 24f, InkSoft, new Vector2(0f, -110f), new Vector2(480f, 80f), false);
        Label(panel.transform, "VR OSCE  ·  VIRTUAL PATIENT", 15f, Accent, new Vector2(0f, -380f),
            new Vector2(480f, 24f), true).characterSpacing = 6f;
    }

    private GameObject BuildIntro()
    {
        var page = Page("Welcome");
        BrandPanel(page, "Practise clinical examinations with a virtual patient.");

        const float left = -60f, width = 760f;
        LabelLeft(page, "WELCOME", 16f, Accent, left, 330f, width, 26f, true).characterSpacing = 6f;
        LabelLeft(page, "Train for your OSCE in a real clinical room", 50f, Ink, left, 240f, width, 140f, true)
            .lineSpacing = -8f;
        var body = LabelLeft(page, appDescription, 22f, InkSoft, left, 80f, width, 140f, false);
        body.lineSpacing = 8f;

        Feature(page, 0, "Talk", "Speak naturally with an AI patient who answers in his own voice.", "Icon_Stethoscope", left);
        Feature(page, 1, "Examine", "Use the stethoscope, pulse oximeter, ECG and more at the bedside.", "Icon_PulseOximeter", left);
        Feature(page, 2, "Get feedback", "See how you did on history, examination and communication.", "Icon_ECGCart", left);

        MakeButton(page, "GET STARTED", new Vector2(340f, 78f), new Vector2(left + 170f, -390f), Style.Primary,
            OpenSignIn, 24f);
        return page.gameObject;
    }

    private void Feature(Transform page, int index, string title, string text, string icon, float left)
    {
        float y = -60f - index * 92f;
        var plate = ITQANUiKit.Panel(title + " Icon", page, new Vector2(68f, 68f), new Vector2(left + 34f, y),
            Sand, ITQANUiKit.Chip);
        Icon(plate.transform, icon, 60f);
        LabelLeft(page, title, 22f, Ink, left + 96f, y + 16f, 640f, 32f, true);
        LabelLeft(page, text, 18f, Muted, left + 96f, y - 16f, 640f, 30f, false);
    }

    private GameObject BuildSignIn()
    {
        var page = Page("Sign In");
        BrandPanel(page, "Sign in with the account you use on itqanvr.com.");

        const float left = -60f, width = 760f;
        LabelLeft(page, "ACCOUNT", 16f, Accent, left, 330f, width, 26f, true).characterSpacing = 6f;
        LabelLeft(page, "Sign in", 54f, Ink, left, 262f, width, 72f, true);
        signInMessage = LabelLeft(page, "", 21f, InkSoft, left, 190f, width, 60f, false);
        signInMessage.richText = false;

        signInFields = ITQANUiKit.NewUiObject("Fields", page, new Vector2(width, 260f), new Vector2(left + width / 2f, 30f));
        LabelLeft(signInFields.transform, "Username", 17f, Muted, -width / 2f, 104f, 300f, 26f, true);
        usernameField = MakeInput(signInFields.transform, "Your ITQAN username", new Vector2(0f, 58f), false, width);
        LabelLeft(signInFields.transform, "Password", 17f, Muted, -width / 2f, -6f, 300f, 26f, true);
        passwordField = MakeInput(signInFields.transform, "Password", new Vector2(0f, -52f), true, width);
        usernameField.onSelect.AddListener(_ => keyboardTarget = usernameField);
        passwordField.onSelect.AddListener(_ => keyboardTarget = passwordField);
        keyboardTarget = usernameField;

        signInAction = MakeButton(page, "SIGN IN", new Vector2(300f, 76f), new Vector2(left + 150f, -200f),
            Style.Primary, SubmitSignIn, 23f);
        signInActionLabel = signInAction.GetComponentInChildren<TextMeshProUGUI>();
        skipButton = MakeButton(page, "SKIP FOR NOW", new Vector2(260f, 76f), new Vector2(left + 460f, -200f),
            Style.Secondary, () =>
            {
                CancelSignIn();
                OpenHome();
            }, 20f);
        LabelLeft(page, "Skipping is fine for the tutorial. A graded case asks you to sign in before it starts.",
            17f, Muted, left, -300f, width, 50f, false);

        BuildKeyboard(page);
        return page.gameObject;
    }

    private GameObject BuildLoading()
    {
        var page = Page("Loading");
        Logo(page, new Vector2(380f, 270f), new Vector2(0f, 70f));
        loadingText = Label(page, "Loading...", 26f, InkSoft, new Vector2(0f, -140f), new Vector2(900f, 40f), false);
        return page.gameObject;
    }

    // ------------------------------------------------------------- sidebar

    private GameObject BuildSidebarFrame()
    {
        var bar = (RectTransform)ITQANUiKit.NewUiObject("Sidebar", root, new Vector2(SidebarW, H),
            new Vector2(-800f + SidebarW / 2f, 0f), typeof(CanvasGroup)).transform;
        ITQANUiKit.Panel("Sidebar Fill", bar, new Vector2(SidebarW - 20f, H - 20f), new Vector2(0f, 0f),
            Sand, ITQANUiKit.Card);
        Logo(bar, new Vector2(220f, 64f), new Vector2(-10f, 400f));

        // Account box at the bottom.
        ITQANUiKit.Panel("Account Box", bar, new Vector2(270f, 170f), new Vector2(0f, -385f), Raised, ITQANUiKit.Chip);
        sidebarName = Label(bar, "", 21f, Ink, new Vector2(0f, -330f), new Vector2(240f, 32f), true);
        sidebarRole = Label(bar, "", 16f, Muted, new Vector2(0f, -360f), new Vector2(240f, 26f), false);
        accountButton = MakeButton(bar, "SIGN IN", new Vector2(220f, 52f), new Vector2(0f, -420f), Style.Secondary,
            PressAccount, 17f);
        accountButtonLabel = accountButton.GetComponentInChildren<TextMeshProUGUI>();
        accountButtonLabel.enableAutoSizing = true;
        accountButtonLabel.fontSizeMin = 12f;
        accountButtonLabel.fontSizeMax = 17f;
        return bar.gameObject;
    }

    private Button accountButton;
    private TextMeshProUGUI accountButtonLabel;
    private bool signingOut;
    private float signOutConfirmUntil;

    private bool CanSignOut => account != null && account.UsesHostedAccount && account.AccountRemembered;

    private void PressAccount()
    {
        if (signingOut || leaving) return;
        if (!CanSignOut)
        {
            OpenSignIn();
            return;
        }
        // Typing a password in VR is slow, so one stray press must not sign anyone out.
        if (Time.unscaledTime > signOutConfirmUntil)
        {
            signOutConfirmUntil = Time.unscaledTime + 5f;
            accountButtonLabel.text = "CONFIRM SIGN OUT";
            StartCoroutine(ResetSignOutLabel());
            return;
        }
        StartCoroutine(SignOutRoutine());
    }

    private IEnumerator ResetSignOutLabel()
    {
        while (Time.unscaledTime <= signOutConfirmUntil) yield return null;
        if (!signingOut) RefreshSidebar();
    }

    private IEnumerator SignOutRoutine()
    {
        signingOut = true;
        signOutConfirmUntil = 0f;
        accountButton.interactable = false;
        accountButtonLabel.text = "SIGNING OUT...";
        while (account.AccountBusy) yield return null;
        string warning = null;
        yield return account.SignOutAccount(m => warning = m);
        signingOut = false;
        signedInShownOnce = false;
        accountButton.interactable = true;
        if (leaving) yield break;
        usernameField.SetTextWithoutNotify(string.Empty);
        passwordField.SetTextWithoutNotify(string.Empty);
        keyboardTarget = usernameField;
        signInAction.interactable = true;
        Show(signInPage);
        RefreshSignInForm(warning ?? "You are signed out. Sign in to use another account.");
    }

    private void AddNavItem(string text, GameObject page, Action open, int index)
    {
        Vector2 pos = new Vector2(0f, 270f - index * 84f);
        var obj = ITQANUiKit.NewUiObject(text + " Nav", sidebar.transform, new Vector2(270f, 68f), pos,
            typeof(Image), typeof(Button));
        var image = obj.GetComponent<Image>();
        image.sprite = ITQANUiKit.Chip;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
        image.raycastTarget = true;
        var button = obj.GetComponent<Button>();
        button.onClick.AddListener(() => open());
        var marker = ITQANUiKit.Panel("Marker", obj.transform, new Vector2(6f, 34f), new Vector2(-122f, 0f),
            Accent, ITQANUiKit.Pill);
        FitPill(marker, 6f);
        var label = Label(obj.transform, text, 21f, Ink, new Vector2(20f, 0f), new Vector2(210f, 40f), true,
            TextAlignmentOptions.Left);
        navItems.Add((page, button, label, marker));
    }

    private void RefreshSidebar()
    {
        bool signedIn = account != null && account.AccountName != null;
        sidebarName.text = signedIn ? account.AccountName : "Not signed in";
        sidebarRole.text = signedIn ? Capitalise(account.AccountRole) : "Guest";
        if (!signingOut && Time.unscaledTime > signOutConfirmUntil)
            accountButtonLabel.text = CanSignOut ? "SIGN OUT" : "SIGN IN";
        foreach (var item in navItems)
        {
            bool active = item.page == current || (item.page == casesPage && current == detailPage);
            ColorBlock colors = item.button.colors;
            colors.normalColor = colors.selectedColor = active ? AccentTint : WithAlpha(Sand, 0f);
            colors.highlightedColor = active ? AccentTint : WithAlpha(Raised, 0.9f);
            colors.pressedColor = Hex("#CFE3E0");
            colors.fadeDuration = 0.08f;
            item.button.colors = colors;
            item.label.color = active ? ITQANUiKit.AccentText : InkSoft;
            item.marker.enabled = active;
        }
    }

    private static string Capitalise(string text) =>
        string.IsNullOrEmpty(text) ? string.Empty : char.ToUpperInvariant(text[0]) + text.Substring(1);

    // ---------------------------------------------------------- sidebar pages

    private GameObject BuildHome()
    {
        var page = Page("Home");
        LabelLeft(page, "HOME", 16f, Accent, ContentLeft, 400f, ContentW, 26f, true).characterSpacing = 6f;
        homeGreeting = LabelLeft(page, "Welcome", 54f, Ink, ContentLeft, 335f, ContentW, 76f, true);
        homeAccountNote = LabelLeft(page, "", 21f, InkSoft, ContentLeft, 268f, ContentW, 34f, false);

        float cardW = (ContentW - 40f) / 2f;
        HomeCard(page, new Vector2(ContentLeft + cardW / 2f, -40f), cardW, "Icon_Stethoscope", "Tutorial",
            "About 8 minutes  ·  not graded",
            "Practise on the real station: talk to the patient, use the tools, order an ECG and finish the consultation.",
            "START TUTORIAL", Style.Secondary, () => LoadScene(tutorialScene, false));
        HomeCard(page, new Vector2(ContentLeft + cardW * 1.5f + 40f, -40f), cardW, "Icon_ECGCart", "Clinical cases",
            cases.Length + (cases.Length == 1 ? " case available" : " cases available") + "  ·  graded",
            "Choose an OSCE case, read the description, then enter the station. Your consultation is evaluated.",
            "BROWSE CASES", Style.Primary, () => Show(casesPage));
        return page.gameObject;
    }

    private void HomeCard(Transform parent, Vector2 position, float width, string icon, string title, string meta,
        string body, string action, Style style, Action onClick)
    {
        const float height = 520f;
        var card = ITQANUiKit.NewUiObject(title + " Card", parent, new Vector2(width, height), position).transform;
        ITQANUiKit.Panel("Border", card, new Vector2(width + 4f, height + 4f), Vector2.zero, Line, ITQANUiKit.Card);
        ITQANUiKit.Panel("Fill", card, new Vector2(width, height), Vector2.zero, Raised, ITQANUiKit.Card);
        float left = -width / 2f + 44f, textW = width - 88f;
        var plate = ITQANUiKit.Panel("Icon Plate", card, new Vector2(96f, 96f), new Vector2(left + 48f, 170f),
            Sand, ITQANUiKit.Chip);
        Icon(plate.transform, icon, 86f);
        LabelLeft(card, title, 36f, Ink, left, 72f, textW, 50f, true);
        LabelLeft(card, meta, 17f, Accent, left, 30f, textW, 28f, true);
        var text = LabelLeft(card, body, 20f, InkSoft, left, -55f, textW, 130f, false);
        text.lineSpacing = 6f;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableAutoSizing = true; text.fontSizeMin = 15f; text.fontSizeMax = 20f;
        MakeButton(card, action, new Vector2(300f, 70f), new Vector2(left + 150f, -190f), style, onClick, 20f);
    }

    private GameObject BuildCaseList()
    {
        var page = Page("Clinical Cases");
        LabelLeft(page, "CLINICAL CASES", 16f, Accent, ContentLeft, 400f, ContentW, 26f, true).characterSpacing = 6f;
        LabelLeft(page, "Case library", 54f, Ink, ContentLeft, 335f, ContentW, 76f, true);
        LabelLeft(page, "Choose a case to read its description before you enter the station.", 21f, InkSoft,
            ContentLeft, 268f, ContentW, 34f, false);

        // One wide row per case (two fit on the page).
        for (int i = 0; i < cases.Length; i++)
            CaseCard(page, cases[i], new Vector2(ContentLeft + ContentW / 2f, 60f - i * 340f), ContentW);
        return page.gameObject;
    }

    private void CaseCard(Transform parent, CaseEntry entry, Vector2 position, float width)
    {
        const float height = 300f;
        var card = ITQANUiKit.NewUiObject(entry.number + " Card", parent, new Vector2(width, height), position).transform;
        ITQANUiKit.Panel("Border", card, new Vector2(width + 4f, height + 4f), Vector2.zero, Line, ITQANUiKit.Card);
        ITQANUiKit.Panel("Fill", card, new Vector2(width, height), Vector2.zero, Raised, ITQANUiKit.Card);
        float left = -width / 2f + 30f;
        Portrait(card, entry.portrait, new Vector2(180f, 240f), new Vector2(left + 90f, 0f));
        float textLeft = left + 220f, textW = width - 220f - 60f - 280f;
        LabelLeft(card, entry.number + "  ·  " + entry.specialty.ToUpperInvariant(), 16f, Accent, textLeft, 92f,
            textW, 26f, true).characterSpacing = 4f;
        LabelLeft(card, entry.title, 36f, Ink, textLeft, 50f, textW, 50f, true);
        LabelLeft(card, entry.patient, 19f, InkSoft, textLeft, 8f, textW, 30f, false);
        var body = LabelLeft(card, entry.description, 17f, Muted, textLeft, -62f, textW, 84f, false);
        body.alignment = TextAlignmentOptions.TopLeft;
        body.enableAutoSizing = true; body.fontSizeMin = 13f; body.fontSizeMax = 17f;
        MakeButton(card, "VIEW CASE", new Vector2(230f, 66f), new Vector2(width / 2f - 30f - 125f, 0f), Style.Primary,
            () => OpenDetail(entry), 20f);
    }

    private GameObject BuildDetail()
    {
        var page = Page("Case Details");
        MakeButton(page, "BACK TO CASES", new Vector2(220f, 54f), new Vector2(ContentLeft + 110f, 400f),
            Style.Secondary, () => Show(casesPage), 17f);

        detailPortrait = Portrait(page, null, new Vector2(360f, 480f), new Vector2(ContentLeft + 180f, 20f));

        float left = ContentLeft + 420f, width = ContentW - 420f;
        detailMeta = LabelLeft(page, "", 16f, Accent, left, 250f, width, 26f, true);
        detailMeta.characterSpacing = 4f;
        detailTitle = LabelLeft(page, "", 52f, Ink, left, 190f, width, 72f, true);
        FitPill(ITQANUiKit.Panel("Divider", page, new Vector2(120f, 5f), new Vector2(left + 60f, 140f),
            Accent, ITQANUiKit.Pill), 5f);
        detailPatient = LabelLeft(page, "", 22f, Ink, left, 100f, width, 34f, true);
        detailBody = LabelLeft(page, "", 21f, InkSoft, left, 10f, width, 130f, false);
        detailBody.alignment = TextAlignmentOptions.TopLeft;
        detailBody.lineSpacing = 8f;
        LabelLeft(page, "Before the station starts you will see a short briefing and the assessment instructions.",
            17f, Muted, left, -110f, width, 50f, false);
        MakeButton(page, "ENTER CASE", new Vector2(340f, 80f), new Vector2(left + 170f, -210f), Style.Primary, () =>
        {
            if (selectedCase != null) LoadScene(selectedCase.scene, true);
        }, 25f);
        return page.gameObject;
    }

    // --------------------------------------------------------------- settings

    private Slider masterSlider, patientSlider;
    private TextMeshProUGUI masterValue, patientValue, subtitlesLabel;
    private Button subtitlesButton;

    private GameObject BuildSettings()
    {
        var page = Page("Settings");
        LabelLeft(page, "SETTINGS", 16f, Accent, ContentLeft, 400f, ContentW, 26f, true).characterSpacing = 6f;
        LabelLeft(page, "Settings", 54f, Ink, ContentLeft, 335f, ContentW, 76f, true);
        LabelLeft(page, "Saved on this headset and used in every scene, including the station.", 21f, InkSoft,
            ContentLeft, 268f, ContentW, 34f, false);

        float centerX = ContentLeft + ContentW / 2f;
        ITQANUiKit.Panel("Settings Group Border", page, new Vector2(ContentW + 4f, 484f), new Vector2(centerX, -30f),
            Line, ITQANUiKit.Card);
        ITQANUiKit.Panel("Settings Group", page, new Vector2(ContentW, 480f), new Vector2(centerX, -30f),
            Raised, ITQANUiKit.Card);

        float rowLeft = ContentLeft + 50f, controlX = ContentLeft + ContentW - 330f;
        SettingRow(page, rowLeft, 130f, "Master volume", "Everything you hear in ITQAN.");
        masterSlider = MakeSlider(page, new Vector2(controlX, 130f), 400f,
            v => { ITQANSettings.MasterVolume = v; RefreshSettings(); });
        masterValue = Label(page, "", 20f, InkSoft, new Vector2(controlX + 250f, 130f), new Vector2(80f, 32f), true);

        ITQANUiKit.Panel("Row Divider", page, new Vector2(ContentW - 100f, 2f), new Vector2(centerX, 50f), Line, null);
        SettingRow(page, rowLeft, -30f, "Patient voice", "How loud the virtual patient speaks.");
        patientSlider = MakeSlider(page, new Vector2(controlX, -30f), 400f,
            v => { ITQANSettings.PatientVoice = v; RefreshSettings(); });
        patientValue = Label(page, "", 20f, InkSoft, new Vector2(controlX + 250f, -30f), new Vector2(80f, 32f), true);

        ITQANUiKit.Panel("Row Divider", page, new Vector2(ContentW - 100f, 2f), new Vector2(centerX, -110f), Line, null);
        SettingRow(page, rowLeft, -190f, "Subtitles", "Show what you and the patient say during the consultation.");
        subtitlesButton = MakeButton(page, "ON", new Vector2(160f, 60f), new Vector2(controlX + 120f, -190f),
            Style.Primary, () =>
            {
                ITQANSettings.Subtitles = !ITQANSettings.Subtitles;
                RefreshSettings();
            }, 20f);
        subtitlesLabel = subtitlesButton.GetComponentInChildren<TextMeshProUGUI>();
        return page.gameObject;
    }

    private void SettingRow(Transform page, float left, float y, string title, string help)
    {
        LabelLeft(page, title, 25f, Ink, left, y + 18f, 520f, 36f, true);
        LabelLeft(page, help, 17f, Muted, left, y - 18f, 560f, 28f, false);
    }

    private void OpenSettings()
    {
        RefreshSettings();
        Show(settingsPage);
    }

    private void RefreshSettings()
    {
        masterSlider.SetValueWithoutNotify(ITQANSettings.MasterVolume);
        patientSlider.SetValueWithoutNotify(ITQANSettings.PatientVoice);
        masterValue.text = Mathf.RoundToInt(ITQANSettings.MasterVolume * 100f) + "%";
        patientValue.text = Mathf.RoundToInt(ITQANSettings.PatientVoice * 100f) + "%";
        bool on = ITQANSettings.Subtitles;
        subtitlesLabel.text = on ? "ON" : "OFF";
        subtitlesLabel.color = on ? Color.white : Ink;
        ColorBlock colors = subtitlesButton.colors;
        colors.normalColor = colors.selectedColor = on ? Accent : Raised;
        colors.highlightedColor = on ? ITQANUiKit.AccentText : AccentTint;
        subtitlesButton.colors = colors;
    }

    private Slider MakeSlider(Transform parent, Vector2 position, float width, Action<float> onChange)
    {
        var obj = ITQANUiKit.NewUiObject("Slider", parent, new Vector2(width, 44f), position, typeof(Slider));
        var track = ITQANUiKit.Panel("Track", obj.transform, new Vector2(width, 12f), Vector2.zero,
            WithAlpha(Muted, 0.3f), ITQANUiKit.Pill);
        FitPill(track, 12f);
        track.raycastTarget = true;

        var fillArea = (RectTransform)ITQANUiKit.NewUiObject("Fill Area", obj.transform, new Vector2(width, 12f), Vector2.zero).transform;
        var fill = FitPill(ITQANUiKit.Panel("Fill", fillArea, Vector2.zero, Vector2.zero, Accent, ITQANUiKit.Pill), 12f);
        Stretch(fill.rectTransform);

        var handleArea = (RectTransform)ITQANUiKit.NewUiObject("Handle Area", obj.transform, new Vector2(width - 36f, 44f), Vector2.zero).transform;
        // Handle: hairline ring, white knob, teal centre - all children of the moving handle.
        var handle = FitPill(ITQANUiKit.Panel("Handle", handleArea, new Vector2(40f, 40f), Vector2.zero, Line, ITQANUiKit.Pill), 40f);
        handle.raycastTarget = true;
        FitPill(ITQANUiKit.Panel("Handle Knob", handle.transform, new Vector2(35f, 35f), Vector2.zero, Color.white, ITQANUiKit.Pill), 35f);
        FitPill(ITQANUiKit.Panel("Handle Dot", handle.transform, new Vector2(14f, 14f), Vector2.zero, Accent, ITQANUiKit.Pill), 14f);

        var slider = obj.GetComponent<Slider>();
        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        // The slider stretches the handle to the full height of its area; this keeps it a 40-unit circle.
        handle.rectTransform.sizeDelta = new Vector2(40f, -4f);
        slider.onValueChanged.AddListener(v => onChange(v));
        return slider;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    // ------------------------------------------------------------- navigation

    private void Show(GameObject page)
    {
        if (leaving || page == null) return;
        if (current != null && current != page) current.SetActive(false);
        current = page;
        page.SetActive(true);
        bool withSidebar = sidebarPages.Contains(page);
        if (sidebar != null)
        {
            sidebar.SetActive(withSidebar);
            if (withSidebar) RefreshSidebar();
        }
        var group = page.GetComponent<CanvasGroup>();
        StartCoroutine(PageIn(page.transform as RectTransform, group));
    }

    private IEnumerator PageIn(RectTransform rect, CanvasGroup group)
    {
        float t = 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.unscaledDeltaTime / 0.28f);
            float k = 1f - Mathf.Pow(1f - t, 3f);
            group.alpha = k;
            rect.anchoredPosition = new Vector2(0f, Mathf.Lerp(-18f, 0f, k));
            yield return null;
        }
    }

    private void OpenSignIn()
    {
        Show(signInPage);
        if (account == null || !account.UsesHostedAccount)
        {
            signInFields.SetActive(false);
            if (keyboard) keyboard.SetActive(false);
            signInAction.gameObject.SetActive(false);
            signInMessage.text = "Online sign-in is not configured in this build. You can continue; " +
                                 "the station will ask you to sign in before a graded case starts.";
            return;
        }
        RefreshSignInForm("Checking your saved sign-in...");
        signInAction.interactable = false;
        StartCoroutine(account.EnsureAccount(error =>
        {
            signInAction.interactable = true;
            if (error == null && account.AccountName != null)
            {
                RefreshSignInForm(null);
                if (current == signInPage && !signedInShownOnce)
                {
                    signedInShownOnce = true;
                    OpenHome();
                }
            }
            else RefreshSignInForm(account.AccountRemembered ? error : null);
        }));
    }

    private bool signedInShownOnce;

    private void OpenHome()
    {
        RefreshHome();
        Show(homePage);
    }

    private void RefreshHome()
    {
        bool signedIn = account != null && account.AccountName != null;
        homeGreeting.text = signedIn ? "Welcome back, " + account.AccountName : "Welcome to ITQAN";
        homeAccountNote.text = signedIn
            ? "Start with the tutorial if this is your first time, or go straight to a case."
            : "You are not signed in. A graded case will ask you to sign in before it starts.";
    }

    private void OpenDetail(CaseEntry entry)
    {
        selectedCase = entry;
        int minutes = 10;
        try { minutes = Mathf.Max(1, OSCEV3Configuration.Load().rubric.consultationSeconds / 60); }
        catch (Exception) { }
        detailMeta.text = entry.number + "  ·  " + entry.specialty.ToUpperInvariant() + "  ·  " + minutes + " MIN";
        detailTitle.text = entry.title;
        detailPatient.text = entry.patient;
        detailBody.text = entry.description;
        Texture2D portrait = string.IsNullOrEmpty(entry.portrait) ? null : Resources.Load<Texture2D>(entry.portrait);
        detailPortrait.texture = portrait;
        detailPortrait.enabled = portrait != null;
        Show(detailPage);
    }

    private void LoadScene(string scene, bool openBriefing)
    {
        if (leaving) return;
        if (!Application.CanStreamedLevelBeLoaded(scene))
        {
            Debug.LogError("ITQAN scene is missing from the build scene list: " + scene, this);
            return;
        }
        CancelSignIn();
        loadingText.text = openBriefing ? "Preparing the station..." : "Opening the tutorial...";
        Show(loadingPage);
        leaving = true;
        if (openBriefing) ITQANWelcomeUI.RequestBriefingOnNextLoad();
        StartCoroutine(LoadRoutine(scene));
    }

    private IEnumerator LoadRoutine(string scene)
    {
        yield return new WaitForSecondsRealtime(0.6f);
        yield return FadeRoot(1f, 0f, 0.35f);
        SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
    }

    private IEnumerator FadeRoot(float from, float to, float time)
    {
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / time)
        {
            rootGroup.alpha = Mathf.Lerp(from, to, t);
            yield return null;
        }
        rootGroup.alpha = to;
    }

    // ---------------------------------------------------------------- sign-in

    private void RefreshSignInForm(string message)
    {
        if (account == null) return;
        bool remembered = account.AccountRemembered;
        bool signedIn = account.AccountName != null;
        signInMessage.text = message ?? (signedIn
            ? "Signed in as " + account.AccountName + " (" + account.AccountRole + ")."
            : remembered ? "You can sign out to switch accounts."
            : "Enter your ITQAN username and password.");
        signInFields.SetActive(!remembered);
        signInAction.gameObject.SetActive(true);
        if (keyboard) keyboard.SetActive(!remembered);
        signInActionLabel.text = remembered ? (signedIn ? "CONTINUE" : "SIGN OUT") : "SIGN IN";
        skipButton.GetComponentInChildren<TextMeshProUGUI>().text = signedIn ? "BACK TO HOME" : "SKIP FOR NOW";
    }

    private void SubmitSignIn()
    {
        if (account == null || account.AccountBusy || signInRunning) return;
        if (account.AccountRemembered && account.AccountName != null && signInActionLabel.text == "CONTINUE")
        {
            OpenHome();
            return;
        }
        if (!account.AccountRemembered &&
            (string.IsNullOrWhiteSpace(usernameField.text) || string.IsNullOrEmpty(passwordField.text)))
        {
            RefreshSignInForm("Enter both your username and password.");
            return;
        }
        StartCoroutine(SignInRoutine());
    }

    private IEnumerator SignInRoutine()
    {
        signInRunning = true;
        signInAction.interactable = false;
        string error = null;
        if (account.AccountRemembered)
        {
            yield return account.SignOutAccount(m => error = m);
            usernameField.SetTextWithoutNotify(string.Empty);
        }
        else
        {
            signInMessage.text = "Signing in...";
            string password = passwordField.text;
            passwordField.SetTextWithoutNotify(string.Empty);
            yield return account.SignInAccount(usernameField.text.Trim(), password, m => error = m);
        }
        signInRunning = false;
        signInAction.interactable = true;
        if (leaving) yield break;
        if (error == null && account.AccountName != null)
        {
            OpenHome();
            yield break;
        }
        RefreshSignInForm(error);
    }

    private void CancelSignIn() => signInVersion++;

    /// <summary>
    /// The keyboard is its own floating panel below the app window, a little
    /// closer to the user, tilted so it always faces the user's eyes.
    /// </summary>
    private void BuildKeyboard(Transform parent)
    {
        keyboard = ITQANUiKit.NewUiObject("Keyboard Panel", parent, new Vector2(760f, 340f), Vector2.zero);
        var rect = (RectTransform)keyboard.transform;
        rect.anchoredPosition3D = new Vector3(0f, -720f, -150f);
        rect.localRotation = Quaternion.Euler(28f, 0f, 0f);   // updated every frame to face the user
        ITQANUiKit.CardPanel("Keyboard Card", keyboard.transform, new Vector2(760f, 340f), Vector2.zero,
            WithAlpha(Surface, 0.98f));

        for (int i = 0; i < KeyLayers[0].Length; i++)
        {
            int index = i;
            var key = MakeButton(keyboard.transform, KeyLayers[0][i].ToString(), new Vector2(64f, 54f),
                new Vector2(-319.5f + i % 10 * 71f, 122f - i / 10 * 61f), Style.Secondary, () =>
                {
                    string layer = KeyLayers[keyLayer];
                    if (index < layer.Length && keyboardTarget.text.Length < keyboardTarget.characterLimit)
                        keyboardTarget.text += layer[index];
                }, 22f, roundedSquare: true);
            keyLabels.Add(key.GetComponentInChildren<TextMeshProUGUI>());
        }
        MakeButton(keyboard.transform, "ABC / abc", new Vector2(160f, 50f), new Vector2(-255f, -128f), Style.Secondary,
            () => SetKeyLayer(keyLayer == 1 ? 0 : 1), 18f);
        MakeButton(keyboard.transform, "SYMBOLS", new Vector2(160f, 50f), new Vector2(-85f, -128f), Style.Secondary,
            () => SetKeyLayer(keyLayer == 2 ? 0 : 2), 18f);
        MakeButton(keyboard.transform, "NEXT", new Vector2(160f, 50f), new Vector2(85f, -128f), Style.Secondary, () =>
        {
            keyboardTarget = keyboardTarget == usernameField ? passwordField : usernameField;
            keyboardTarget.ActivateInputField();
        }, 18f);
        MakeButton(keyboard.transform, "DELETE", new Vector2(160f, 50f), new Vector2(255f, -128f), Style.Secondary, () =>
        {
            string text = keyboardTarget.text;
            if (text.Length > 0) keyboardTarget.text = text.Substring(0, text.Length - 1);
        }, 18f);
    }

    private void SetKeyLayer(int layer)
    {
        keyLayer = layer;
        string keys = KeyLayers[layer];
        for (int i = 0; i < keyLabels.Count; i++)
        {
            keyLabels[i].transform.parent.gameObject.SetActive(i < keys.Length);
            if (i < keys.Length) keyLabels[i].text = keys[i].ToString();
        }
    }

    // ---------------------------------------------------------------- widgets

    private enum Style { Primary, Secondary }

    private RectTransform Page(string name)
    {
        var page = (RectTransform)ITQANUiKit.NewUiObject(name + " Page", root, new Vector2(W, H), Vector2.zero,
            typeof(CanvasGroup)).transform;
        return page;
    }

    private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

    private TextMeshProUGUI Label(Transform parent, string text, float size, Color color, Vector2 position,
        Vector2 box, bool bold, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var label = ITQANUiKit.Text("Text", parent, text, bold ? semiBold : regular, size, color, position, box,
            alignment);
        return label;
    }

    /// <summary>Left-aligned text whose box starts at <paramref name="left"/>.</summary>
    private TextMeshProUGUI LabelLeft(Transform parent, string text, float size, Color color, float left, float y,
        float width, float height, bool bold)
    {
        var label = Label(parent, text, size, color, new Vector2(left + width / 2f, y), new Vector2(width, height),
            bold, TextAlignmentOptions.Left);
        label.textWrappingMode = TextWrappingModes.Normal;
        return label;
    }

    private void Icon(Transform plate, string resource, float size)
    {
        Texture2D texture = string.IsNullOrEmpty(resource) ? null : Resources.Load<Texture2D>("ITQANUI/" + resource);
        if (texture == null) return;
        var icon = ITQANUiKit.NewUiObject("Icon", plate, new Vector2(size, size), Vector2.zero, typeof(RawImage))
            .GetComponent<RawImage>();
        icon.texture = texture;
        icon.uvRect = new Rect(0.08f, 0.08f, 0.84f, 0.84f);
        icon.raycastTarget = false;
    }

    private RawImage Portrait(Transform parent, string resource, Vector2 size, Vector2 position)
    {
        ITQANUiKit.Panel("Portrait Frame", parent, size + new Vector2(10f, 10f), position, Line, ITQANUiKit.Chip);
        var holder = ITQANUiKit.NewUiObject("Portrait", parent, size, position, typeof(RectMask2D)).transform;
        ITQANUiKit.Panel("Portrait Back", holder, size, Vector2.zero, BrandTint, null);
        var image = ITQANUiKit.NewUiObject("Portrait Image", holder, size, Vector2.zero, typeof(RawImage))
            .GetComponent<RawImage>();
        image.raycastTarget = false;
        Texture2D texture = string.IsNullOrEmpty(resource) ? null : Resources.Load<Texture2D>(resource);
        image.texture = texture;
        image.enabled = texture != null;
        if (texture != null)
        {
            // Crop to fill the frame without stretching.
            float frameAspect = size.x / size.y, texAspect = (float)texture.width / texture.height;
            image.uvRect = texAspect > frameAspect
                ? new Rect((1f - frameAspect / texAspect) / 2f, 0f, frameAspect / texAspect, 1f)
                : new Rect(0f, (1f - texAspect / frameAspect) / 2f, 1f, texAspect / frameAspect);
        }
        return image;
    }

    private void Logo(Transform parent, Vector2 size, Vector2 position)
    {
        // Official ITQAN logo files (Resources/ITQANBrand), the same ones the station UI uses:
        // the stacked primary logo for big slots, the mark + name lockup for header bars.
        Sprite sprite = LoadBrandSprite(size.x > size.y * 1.6f ? "ITQANBrand/ITQAN_Mark" : "ITQANBrand/ITQAN_Wordmark");
        if (sprite != null && size.x > size.y * 1.6f)
        {
            // Horizontal lockup: mark + name.
            float markH = size.y;
            float markW = markH * sprite.rect.width / sprite.rect.height;
            var mark = ITQANUiKit.NewUiObject("Logo Mark", parent, new Vector2(markW, markH),
                position + new Vector2(-size.x * 0.5f + markW * 0.5f, 0f), typeof(Image)).GetComponent<Image>();
            mark.sprite = sprite; mark.preserveAspect = true; mark.raycastTarget = false;
            var word = Label(parent, "ITQAN", size.y * 0.55f, Ink,
                position + new Vector2(markW * 0.5f + 6f, 0f), new Vector2(size.x - markW, size.y), true,
                TextAlignmentOptions.Left);
            word.characterSpacing = 10f;
            return;
        }
        if (sprite != null)
        {
            var img = ITQANUiKit.NewUiObject("Logo", parent, size, position, typeof(Image)).GetComponent<Image>();
            img.sprite = sprite; img.preserveAspect = true; img.raycastTarget = false;
            return;
        }
        Label(parent, "ITQAN", size.y * 0.45f, Ink, position, size, true).characterSpacing = 12f;
    }

    private static Sprite LoadBrandSprite(string path)
    {
        Sprite sprite = Resources.Load<Sprite>(path);
        if (sprite != null) return sprite;
        Texture2D texture = Resources.Load<Texture2D>(path);
        return texture == null ? null
            : Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>
    /// The pill sprite has 64-pixel rounded corners; on shapes shorter than
    /// 128 units they would overlap and squash. Scaling the border down keeps
    /// the ends perfectly round at any height.
    /// </summary>
    private static Image FitPill(Image image, float height)
    {
        image.pixelsPerUnitMultiplier = height < 128f ? 128f / Mathf.Max(1f, height) : 1f;
        return image;
    }

    private Button MakeButton(Transform parent, string text, Vector2 size, Vector2 position, Style style,
        Action onClick, float fontSize, bool roundedSquare = false)
    {
        var obj = ITQANUiKit.NewUiObject(text + " Button", parent, size, position, typeof(Image), typeof(Button));
        var image = obj.GetComponent<Image>();
        image.sprite = roundedSquare ? ITQANUiKit.Chip : ITQANUiKit.Pill;
        image.type = Image.Type.Sliced;
        if (!roundedSquare) FitPill(image, size.y);
        image.raycastTarget = true;
        bool primary = style == Style.Primary;
        image.color = Color.white;
        var button = obj.GetComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = primary ? Accent : Raised;
        colors.highlightedColor = primary ? ITQANUiKit.AccentText : AccentTint;
        colors.selectedColor = colors.normalColor;
        colors.pressedColor = primary ? Hex("#11585A") : Hex("#CFE3E0");
        colors.disabledColor = primary ? Hex("#9BBFBF") : Hex("#E7DED3");
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        if (!primary)
        {
            var border = ITQANUiKit.Panel(text + " Border", parent, size + new Vector2(3f, 3f), position, Line,
                roundedSquare ? ITQANUiKit.Chip : ITQANUiKit.Pill);
            if (!roundedSquare) FitPill(border, size.y + 3f);
            border.transform.SetSiblingIndex(obj.transform.GetSiblingIndex());
        }
        var label = Label(obj.transform, text, fontSize, primary ? Color.white : Ink, Vector2.zero,
            size - new Vector2(12f, 4f), true);
        label.enableAutoSizing = true; label.fontSizeMin = 9f; label.fontSizeMax = fontSize;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        button.onClick.AddListener(() => onClick?.Invoke());
        return button;
    }

    private TMP_InputField MakeInput(Transform parent, string placeholder, Vector2 position, bool password, float width)
    {
        const float height = 66f;
        var bg = ITQANUiKit.Panel(placeholder + " Input", parent, new Vector2(width, height), position, Raised,
            ITQANUiKit.Chip);
        bg.raycastTarget = true;
        ITQANUiKit.Panel(placeholder + " Input Border", parent, new Vector2(width + 3f, height + 3f), position, Line,
            ITQANUiKit.Chip).transform.SetSiblingIndex(bg.transform.GetSiblingIndex());
        var input = bg.gameObject.AddComponent<TMP_InputField>();
        var viewport = (RectTransform)ITQANUiKit.NewUiObject("Text Area", bg.transform, new Vector2(width - 40f, 50f),
            Vector2.zero, typeof(RectMask2D)).transform;
        input.textViewport = viewport;
        input.textComponent = Label(viewport, "", 24f, Ink, Vector2.zero, new Vector2(width - 50f, 44f), false,
            TextAlignmentOptions.Left);
        input.textComponent.richText = false;
        input.textComponent.textWrappingMode = TextWrappingModes.NoWrap;
        input.placeholder = Label(viewport, placeholder, 24f, Muted, Vector2.zero, new Vector2(width - 50f, 44f), false,
            TextAlignmentOptions.Left);
        input.contentType = password ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = password ? 128 : 64;
        input.shouldHideMobileInput = true;
        input.shouldHideSoftKeyboard = Application.platform == RuntimePlatform.Android;
        return input;
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }
}
