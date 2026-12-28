using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ConvaiManagerRef = Convai.Runtime.Components.ConvaiManager;
using ConvaiTranscriptsRef = Convai.Runtime.Facades.ConvaiTranscripts;
using TranscriptTurnRef = Convai.Domain.Models.TranscriptTurn;
using TranscriptSpeakerTypeRef = Convai.Domain.Models.TranscriptSpeakerType;

/// <summary>
/// Final VR presentation layer for the ITQAN station: welcome, case briefing,
/// paged assessment instructions, game-style subtitles, compact consultation
/// dock, bedside examination panel, evaluation/pairing status and the results
/// overview. This partial changes presentation only. Transcript capture,
/// examination logging, scoring, authentication and evaluator behaviour are
/// owned by their existing components and are not altered here.
/// </summary>
public partial class ITQANWelcomeUI
{
    [Header("Case Briefing (student-facing only)")]
    [Tooltip("Essential patient details shown on the briefing. Do not add findings the student should discover.")]
    [SerializeField] private string briefingPatient = "58-year-old man";
    [SerializeField] private string briefingComplaint = "Chest discomfort";
    [SerializeField] private string briefingObjective =
        "Take a focused history, examine the patient and explain your impression.";

    private const string PortraitResource = "ITQANUI/PatientPortrait";
    private static readonly Vector2 WelcomeSettingsPosition = new Vector2(226f, 200f);
    private const float SubtitleHeight = 96f;
    private const float SubtitleMaxDistance = 0.72f;
    private static readonly Color SubtitlePlate = new Color(0.12f, 0.08f, 0.06f, 0.84f);
    private static readonly Color SubtitlePatient = Hex("#8CC9C6");   // light brand teal, 9:1 on the plate
    private static readonly Color SubtitleStudent = Hex("#BCD6B3");

    private Sprite fullRingShape;

    // welcome
    private CanvasGroup welcomeLogoGroup, welcomeActionsGroup;
    private RectTransform welcomeLogoRect, welcomeAccent;

    // briefing + instructions
    private readonly List<GameObject> briefingSteps = new List<GameObject>();

    // consultation dock
    private ConvaiMicrophoneButton hudMic;
    private Button hudMicButton;
    private GameObject hudDockGroup;
    private TextMeshProUGUI bedsideTimer;

    // subtitles
    private bool UsesSubtitles => UsesV3Layout;
    private GameObject subtitleRoot;
    private RectTransform subtitleRect;
    private CanvasGroup subtitleCurrentGroup, subtitlePreviousGroup;
    private RectTransform subtitleCurrentRect, subtitlePreviousRect;
    private TextMeshProUGUI subtitleSpeaker, subtitleCurrent, subtitlePrevious;
    private string subtitleCurrentTurnId;
    private string subtitleCurrentLine, subtitleCurrentSpeakerName;
    private Color subtitleCurrentSpeakerColor;
    private float subtitleTransition = 1f, nextSubtitlePoll;
    private DateTime subtitleSessionStartUtc;
    private bool subtitleWantedVisible, subtitleFixture;
    private Canvas conversationCanvas;

    // bedside
    private TextMeshProUGUI bedsideTitle, bedsideResult;
    private GameObject bedsideDoneBadge;
    private string activeGuidedCriterion;
    private const float BedsideTrackWidth = 300f;

    // evaluation status / pairing
    private bool retryAvailable, pairingActive, pairingCheck, showingFixture;
    private string pairingCode, evaluationStage;
    private double pairingExpiresAt;
    private RectTransform evalSpinner;
    private Image evalHalo;
    private GameObject evalContent;
    private string evalStateKey;
    private bool pairingWasShown, approvalReceived;
    private GameObject evalDoneBadge, evalErrorBadge, evalLockBadge, evalCodeBox, evalFixtureTag;
    private TextMeshProUGUI evalTitle, evalMessage, evalCode, evalExpiry;
    private Button evalPrimary;
    private TextMeshProUGUI evalPrimaryLabel;
    private TextMeshProUGUI evalHomeLabel;
    private float evalLeaveConfirmUntil;
    private Action evalPrimaryAction;
    private float nextEvalRefresh;

    // feedback detail navigation
    private GameObject feedbackTabTrack, feedbackDetailBackButton;

    private static readonly Dictionary<string, string> GuidedTitles = new Dictionary<string, string>
    {
        { "P02", "Hands & capillary refill" }, { "P03", "Radial pulse" }, { "P05", "Carotid pulse" },
        { "P06", "Jugular venous pressure" }, { "P07", "Apex beat" }, { "P08", "Heaves & thrills" },
        { "P11", "Ankle oedema" }
    };

    // ================================================================ welcome

    private GameObject welcomeGlow;
    private const float WelcomeLogoY = 112f;
    private readonly List<GameObject> welcomeActionRows = new List<GameObject>();

    private void BuildRedesignedWelcome(Transform page)
    {
        AddCard("Welcome Card", page, new Vector2(640f, 500f), Vector2.zero, WithAlpha(Surface, panelOpacity));

        // Soft warm glow behind the logo: a single feathered sprite, no blur.
        // The official primary logo is stacked (portrait), so its slot is taller and
        // narrower than the old landscape logo; it stays clear of the corner buttons.
        welcomeGlow = AddImage("Logo Glow", page, new Vector2(420f, 300f), new Vector2(0f, WelcomeLogoY),
            WithAlpha(BrandTint, 0.9f), shadowShape).gameObject;
        welcomeLogoRect = AddRect("Logo Group", page, new Vector2(240f, 214f), new Vector2(0f, WelcomeLogoY));
        welcomeLogoGroup = welcomeLogoRect.gameObject.AddComponent<CanvasGroup>();
        AddLogo("ITQAN Logo", welcomeLogoRect, new Vector2(240f, 208f), Vector2.zero, 72f);

        welcomeAccent = AddImage("Welcome Accent", page, new Vector2(120f, 4f), new Vector2(0f, -4f),
            Accent, buttonShape).rectTransform;

        RectTransform actions = AddRect("Welcome Actions", page, new Vector2(600f, 240f), new Vector2(0f, -150f));
        welcomeActionsGroup = actions.gameObject.AddComponent<CanvasGroup>();
        welcomeActionRows.Clear();

        RectTransform startRow = AddRect("Start Row", actions, new Vector2(400f, 100f), new Vector2(0f, 55f));
        startButton = AddButton("Start Session Button", startRow, "START SESSION",
            new Vector2(330f, 72f), Vector2.zero, ButtonStyle.Primary, ShowBriefing, 23f);
        startButton.GetComponent<ITQANUIButtonFeedback>()?.SetClickStrength(ITQANFeedback.Strength.Confirm);
        welcomeActionRows.Add(startRow.gameObject);

        RectTransform tutorialRow = AddRect("Tutorial Row", actions, new Vector2(300f, 60f), new Vector2(0f, -15f));
        AddButton("Tutorial Button", tutorialRow, "TUTORIAL", new Vector2(240f, 50f), Vector2.zero,
            ButtonStyle.Secondary, () => LoadPracticeDestination(TutorialScene), 17f);
        welcomeActionRows.Add(tutorialRow.gameObject);

        var evaluator = Application.isPlaying ? FindFirstObjectByType<OSCEEvaluatorController>() : null;
        if (UsesV3Station && evaluator != null && (evaluator.UsesHostedAccount || evaluator.HasSavedV3Session()))
        {
            RectTransform resumeRow = AddRect("Resume Row", actions, new Vector2(340f, 40f), new Vector2(0f, -66f));
            AddButton("Saved Evaluation Button", resumeRow, "RESUME SAVED EVALUATION", new Vector2(320f, 36f),
                Vector2.zero, ButtonStyle.Ghost, () =>
                {
                    if (evaluator.UsesHostedAccount && !evaluator.HasSavedV3Session()) return;
                    stationCompleted = true;
                    welcomePage.SetActive(false);
                    briefingPage.SetActive(false);
                    if (settingsButtonObject != null) settingsButtonObject.SetActive(false);
                    completionPage.SetActive(true);
                    PlayPageIn(completionPage);
                    evaluator.RetryV3Evaluation();
                }, 13f);
            welcomeActionRows.Add(resumeRow.gameObject);
            if (evaluator.UsesHostedAccount) accountResumeRow = resumeRow.gameObject;
        }
        if (UsesV3Station && evaluator != null && evaluator.UsesHostedAccount)
            BuildAccountWelcome(page, evaluator);
    }

    /// <summary>
    /// Opening sequence: card settles, the logo reveals (0.8 s) with a soft glow,
    /// the accent line draws, then the actions rise in with a small offset so
    /// they do not move in lockstep. Buttons accept input as soon as they appear.
    /// </summary>
    private void PlayWelcomeIntro()
    {
        if (welcomeLogoGroup == null) return;
        PlayPageIn(welcomePage);

        CanvasGroup glow = GroupOf(welcomeGlow);
        Tween(welcomeLogoGroup, MotionLogo, k =>
        {
            welcomeLogoGroup.alpha = k;
            welcomeLogoRect.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, k);
            welcomeLogoRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(WelcomeLogoY - 14f, WelcomeLogoY, k));
            glow.alpha = Mathf.Lerp(0f, 0.28f, k);
        }, EaseOut, 0.12f);
        Tween(welcomeAccent, 0.45f, k => welcomeAccent.sizeDelta = new Vector2(120f * k, 4f), EaseInOut, 0.7f);

        welcomeActionsGroup.alpha = 1f;
        welcomeActionsGroup.interactable = false;
        welcomeActionsGroup.blocksRaycasts = false;
        PlayStagger(welcomeActionRows, 0.95f);
        Tween(welcomeActionsGroup, 0.01f, _ => { }, null, 0.95f, () =>
        {
            welcomeActionsGroup.interactable = true;
            welcomeActionsGroup.blocksRaycasts = true;
        });
    }
    // ===================================================== briefing + instructions

    private void BuildCaseBriefingAndInstructions(Transform page)
    {
        OSCEV3Configuration config = OSCEV3Configuration.Load();
        if (UsesV3Station) stationDurationSeconds = config.rubric.consultationSeconds;

        AddCard("Briefing Card", page, new Vector2(820f, 500f), Vector2.zero, WithAlpha(Surface, panelOpacity));
        briefingSteps.Clear();
        briefingSteps.Add(BuildCaseBriefingStep(page));
        briefingSteps.Add(BuildInstructionStep(page, 1, "Station process", BuildProcessContent));
        briefingSteps.Add(BuildInstructionStep(page, 2, "Clinical guidance", BuildGuidanceContent));
        briefingSteps.Add(BuildInstructionStep(page, 3, "How you will be scored", BuildAssessmentContent));
        briefingSteps.Add(BuildInstructionStep(page, 4, "Completing the station", BuildCompletionContent));
        ShowBriefingStep(0, false);
    }

    private int currentBriefingStep;
    private readonly List<GameObject> briefingReveal = new List<GameObject>();

    private void ShowBriefingStep(int index, bool animate = true)
    {
        int direction = index > currentBriefingStep ? 1 : index < currentBriefingStep ? -1 : 0;
        currentBriefingStep = index;
        for (int i = 0; i < briefingSteps.Count; i++)
            briefingSteps[i].SetActive(i == index);
        if (!animate || index < 0 || index >= briefingSteps.Count) return;
        PlayPageIn(briefingSteps[index], direction);
        if (index == 0) PlayStagger(briefingReveal, 0.12f);
    }

    private GameObject BuildCaseBriefingStep(Transform page)
    {
        Transform step = AddRect("Case Briefing", page, new Vector2(820f, 500f), Vector2.zero);
        AddEyebrow("Case Number", step, caseLabel, new Vector2(600f, 22f), new Vector2(0f, 206f));
        AddText("Title", step, "Case briefing", 34f, new Vector2(600f, 48f), new Vector2(0f, 168f), Ink, true);

        briefingReveal.Clear();
        Transform portraitGroup = AddRect("Portrait Group", step, new Vector2(240f, 280f), new Vector2(-240f, -12f));
        briefingReveal.Add(portraitGroup.gameObject);
        Vector2 portraitPos = Vector2.zero;
        AddImage("Portrait Frame", portraitGroup, new Vector2(236f, 276f), portraitPos, Line, panelShape);
        AddImage("Portrait Surface", portraitGroup, new Vector2(230f, 270f), portraitPos, SurfaceRaised, panelShape);
        OSCECaseProfile patientCase = OSCECaseProfile.Current;
        Texture2D portrait = Resources.Load<Texture2D>(
            string.IsNullOrEmpty(patientCase.portrait) ? PortraitResource : patientCase.portrait);
        if (portrait != null)
        {
            RawImage photo = AddRect("Patient Portrait", portraitGroup, new Vector2(214f, 254f), portraitPos)
                .gameObject.AddComponent<RawImage>();
            photo.texture = portrait;
            photo.raycastTarget = false;
            if (overlayImageMaterial != null) photo.material = overlayImageMaterial;
            float aspect = portrait.width / (float)Mathf.Max(1, portrait.height);
            float frameAspect = 214f / 254f;
            photo.uvRect = aspect > frameAspect
                ? new Rect((1f - frameAspect / aspect) * 0.5f, 0f, frameAspect / aspect, 1f)
                : new Rect(0f, (1f - aspect / frameAspect) * 0.5f, 1f, aspect / frameAspect);
        }
        else
        {
            AddImage("Portrait Placeholder", portraitGroup, new Vector2(214f, 254f), portraitPos, Sand, smallShape);
            AddIconBadge("Portrait Glyph", portraitGroup, 120f, portraitPos, BrandTint, Brand, IconKind.Person);
        }

        float x = 135f;
        briefingReveal.Add(AddBriefingFact(step, "PATIENT",
            string.IsNullOrEmpty(patientCase.briefingPatient) ? briefingPatient : patientCase.briefingPatient, new Vector2(x, 100f), 26f));
        briefingReveal.Add(AddBriefingFact(step, "PRESENTING COMPLAINT",
            string.IsNullOrEmpty(patientCase.briefingComplaint) ? briefingComplaint : patientCase.briefingComplaint, new Vector2(x, 18f), 26f));
        Transform taskGroup = AddRect("Task Group", step, new Vector2(440f, 110f), new Vector2(x, -85f));
        briefingReveal.Add(taskGroup.gameObject);
        AddEyebrow("Objective Label", taskGroup, "YOUR TASK", new Vector2(440f, 20f), new Vector2(0f, 21f),
            TextAlignmentOptions.Left);
        TextMeshProUGUI objective = AddText("Objective", taskGroup, briefingObjective, 19f,
            new Vector2(440f, 62f), new Vector2(0f, -21f), InkSoft, false, TextAlignmentOptions.TopLeft);
        objective.textWrappingMode = TextWrappingModes.Normal;
        objective.enableAutoSizing = true;
        objective.fontSizeMin = 15f;
        objective.fontSizeMax = 19f;
        objective.overflowMode = TextOverflowModes.Ellipsis;

        AddButton("Back", step, "BACK", new Vector2(170f, 56f), new Vector2(-300f, -200f),
            ButtonStyle.Secondary, ShowWelcome, 17f);
        AddButton("Continue", step, "CONTINUE", new Vector2(220f, 60f), new Vector2(285f, -200f),
            ButtonStyle.Primary, () => ShowBriefingStep(1), 19f);
        return step.gameObject;
    }

    private GameObject AddBriefingFact(Transform parent, string label, string value, Vector2 position, float size)
    {
        Transform group = AddRect(label + " Group", parent, new Vector2(440f, 70f), position + new Vector2(0f, -16f));
        AddEyebrow(label + " Label", group, label, new Vector2(440f, 20f), new Vector2(0f, 16f), TextAlignmentOptions.Left);
        TextMeshProUGUI text = AddText(label + " Value", group, value, size, new Vector2(440f, 38f),
            new Vector2(0f, -16f), Ink, true, TextAlignmentOptions.Left);
        text.enableAutoSizing = true;
        text.fontSizeMin = 18f;
        text.fontSizeMax = size;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return group.gameObject;
    }

    private GameObject BuildInstructionStep(Transform page, int number, string title, Action<Transform> content)
    {
        Transform step = AddRect("Instructions " + number, page, new Vector2(820f, 500f), Vector2.zero);
        AddEyebrow("Eyebrow", step, "INSTRUCTIONS", new Vector2(600f, 22f), new Vector2(0f, 206f));
        AddText("Title", step, title, 34f, new Vector2(700f, 48f), new Vector2(0f, 168f), Ink, true);
        content(step);

        // Page indicator
        for (int i = 1; i <= 4; i++)
        {
            bool current = i == number;
            Image dot = AddImage("Page Dot " + i, step, current ? new Vector2(26f, 10f) : new Vector2(10f, 10f),
                new Vector2(-45f + (i - 1) * 30f + (current ? 0f : 0f), -200f), current ? Accent : Line,
                current ? buttonShape : circleShape);
            if (!current) dot.type = Image.Type.Simple;
        }

        AddButton("Back", step, "BACK", new Vector2(170f, 56f), new Vector2(-300f, -200f),
            ButtonStyle.Secondary, () => ShowBriefingStep(number - 1), 17f);
        if (number < 4)
            AddButton("Next", step, "NEXT", new Vector2(190f, 60f), new Vector2(295f, -200f),
                ButtonStyle.Primary, () => ShowBriefingStep(number + 1), 19f);
        else
            beginStationButton = AddButton("Begin Consultation", step, "BEGIN CONSULTATION",
                new Vector2(300f, 60f), new Vector2(240f, -200f), ButtonStyle.Primary, OnBeginStationPressed, 17f);
        return step.gameObject;
    }

    private void BuildProcessContent(Transform step)
    {
        OSCEV3Configuration config = OSCEV3Configuration.Load();
        int consultation = Mathf.RoundToInt(config.rubric.consultationSeconds / 60f);
        int reasoning = Mathf.RoundToInt(config.rubric.reasoningSeconds / 60f);
        AddProcessTile(step, new Vector2(-175f, -10f), IconKind.Clock, consultation, "Consultation");
        AddIconBadge("Then", step, 44f, new Vector2(0f, -10f), BrandTint, Brand, IconKind.ChevronRight);
        AddProcessTile(step, new Vector2(175f, -10f), IconKind.List, reasoning, "Clinical reasoning");
    }

    private void AddProcessTile(Transform parent, Vector2 position, IconKind icon, int minutes, string label)
    {
        Vector2 size = new Vector2(290f, 230f);
        AddImage(label + " Border", parent, size + new Vector2(3f, 3f), position, Line, panelShape);
        Transform tile = AddImage(label + " Tile", parent, size, position, SurfaceRaised, panelShape).transform;
        AddIconBadge("Icon", tile, 64f, new Vector2(0f, 62f), BrandTint, Brand, icon);
        AddText("Minutes", tile, minutes + "<size=45%> min</size>", 54f, new Vector2(260f, 70f),
            new Vector2(0f, -8f), Ink, true).richText = true;
        AddText("Label", tile, label, 20f, new Vector2(260f, 30f), new Vector2(0f, -68f), InkSoft, true);
    }

    private void BuildGuidanceContent(Transform step)
    {
        var rows = new (IconKind icon, string texture, string text)[]
        {
            (IconKind.Person, null, "Ask relevant questions"),
            (IconKind.Check, null, "Obtain consent before examining"),
            (IconKind.Alert, null, "Identify red flags"),
            (IconKind.Hand, null, "Select appropriate examinations"),
            (IconKind.Plus, null, "Give emergency advice"),
            (IconKind.Mic, null, "Communicate clearly and with empathy")
        };
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 112f - i * 46f;
            AddIconOrTexture(step, "Guidance Icon " + i, 40f, new Vector2(-230f, y), rows[i].icon, rows[i].texture);
            AddText("Guidance " + i, step, rows[i].text, 22f, new Vector2(500f, 32f),
                new Vector2(65f, y), Ink, false, TextAlignmentOptions.Left);
        }
    }

    private void BuildAssessmentContent(Transform step)
    {
        OSCEV3Configuration config = OSCEV3Configuration.Load();
        // Display names requested for students; points come from the V3 rubric.
        string[] names = { "History", "Physical examination", "Clinical reasoning", "Patient safety", "Communication" };
        float maxPoints = 30f;
        foreach (var category in config.rubric.categories) maxPoints = Mathf.Max(maxPoints, (float)category.points);
        for (int i = 0; i < names.Length && i < config.rubric.categories.Length; i++)
        {
            float y = 104f - i * 42f;
            float points = (float)config.rubric.categories[i].points;
            bool communication = i == names.Length - 1;
            AddText("Category " + i, step, names[i], 19f, new Vector2(250f, 28f), new Vector2(-215f, y),
                Ink, communication, TextAlignmentOptions.Left);
            AddImage("Track " + i, step, new Vector2(300f, 12f), new Vector2(95f, y), Sand, buttonShape);
            Image fill = AddImage("Fill " + i, step, new Vector2(300f * points / maxPoints, 12f),
                new Vector2(-55f, y), communication ? Sage : Accent, buttonShape);
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            AddText("Points " + i, step, points.ToString("0"), 21f, new Vector2(60f, 28f),
                new Vector2(285f, y), Ink, true, TextAlignmentOptions.Right);
        }

        Image note = AddImage("Irrelevant Note", step, new Vector2(520f, 44f), new Vector2(0f, -128f), AmberTint, buttonShape);
        AddIconBadge("Irrelevant Icon", note.transform, 26f, new Vector2(-232f, 0f), Amber, Ivory, IconKind.Alert);
        AddText("Irrelevant", note.transform, "Unnecessary examinations can lower your score.", 17f,
            new Vector2(450f, 28f), new Vector2(18f, 0f), Ink, false, TextAlignmentOptions.Left);
    }

    private void BuildCompletionContent(Transform step)
    {
        string[] steps = { "Finish consultation", "Answer diagnosis & reasoning questions", "Submit and receive feedback" };
        for (int i = 0; i < steps.Length; i++)
        {
            Vector2 position = new Vector2(-250f + i * 250f, -5f);
            Vector2 size = new Vector2(214f, 210f);
            AddImage("Step Border " + i, step, size + new Vector2(3f, 3f), position, Line, panelShape);
            Transform tile = AddImage("Step " + i, step, size, position, SurfaceRaised, panelShape).transform;
            Image number = AddImage("Number", tile, new Vector2(54f, 54f), new Vector2(0f, 52f), Brand, circleShape);
            number.type = Image.Type.Simple;
            AddText("Digit", number.transform, (i + 1).ToString(), 24f, new Vector2(54f, 54f), Vector2.zero, Ivory, true);
            TextMeshProUGUI label = AddText("Label", tile, steps[i], 19f, new Vector2(186f, 84f),
                new Vector2(0f, -36f), Ink, true);
            label.textWrappingMode = TextWrappingModes.Normal;
            if (i < steps.Length - 1)
                AddIconBadge("Arrow " + i, step, 30f, new Vector2(position.x + 125f, -5f), BrandTint, Brand,
                    IconKind.ChevronRight);
        }
    }

    private void AddIconOrTexture(Transform parent, string name, float diameter, Vector2 position,
        IconKind glyph, string texture)
    {
        Texture2D image = string.IsNullOrEmpty(texture) ? null : Resources.Load<Texture2D>("ITQANUI/" + texture);
        if (image == null)
        {
            AddIconBadge(name, parent, diameter, position, BrandTint, Brand, glyph);
            return;
        }
        AddImage(name + " Plate", parent, new Vector2(diameter, diameter), position, Hex("#EFE5D8"), circleShape)
            .type = Image.Type.Simple;
        RawImage raw = AddRect(name, parent, new Vector2(diameter, diameter), position).gameObject.AddComponent<RawImage>();
        raw.texture = image;
        raw.raycastTarget = false;
        if (overlayImageMaterial != null) raw.material = overlayImageMaterial;
    }

    // ===================================================== consultation dock

    private void BuildRedesignedConsultationHud(Transform page)
    {
        bool withMic = UsesSubtitles;
        Vector2 dockPos = UsesV3Layout ? V3ConsultationDockPosition : consultationDockPosition;
        Vector2 dockSize = withMic ? new Vector2(230f, 386f) : new Vector2(230f, 336f);
        dockPos.y -= 18f; // grows downward: the timer and microphone stay where they were
        hudDockGroup = AddRect("Dock Group", page, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        timerPanelImage = AddCard("Station Dock", hudDockGroup.transform, dockSize, dockPos, WithAlpha(Surface, panelOpacity));
        Transform dock = timerPanelImage.transform;
        float top = dockSize.y * 0.5f;

        AddEyebrow("Station Timer Label", dock, "TIME LEFT", new Vector2(200f, 18f), new Vector2(0f, top - 26f))
            .fontSize = 12f;
        timerText = AddText("Station Timer Value", dock, "10:00", 46f, new Vector2(200f, 56f),
            new Vector2(0f, top - 58f), Ink, true);
        timerBarWidth = 180f;
        Image track = AddImage("Station Timer Track", dock, new Vector2(timerBarWidth, 6f),
            new Vector2(0f, top - 90f), Sand, buttonShape);
        timerBarFill = AddImage("Station Timer Fill", track.transform, new Vector2(timerBarWidth, 6f),
            Vector2.zero, Accent, buttonShape);
        RectTransform fillRect = timerBarFill.rectTransform;
        fillRect.anchorMin = fillRect.anchorMax = new Vector2(0f, 0.5f);
        fillRect.pivot = new Vector2(0f, 0.5f);
        fillRect.anchoredPosition = Vector2.zero;
        timerWarningText = AddText("Station Timer Warning", dock, "1 MINUTE LEFT", 11f,
            new Vector2(200f, 18f), new Vector2(0f, top - 106f), Terracotta, true);
        timerWarningText.characterSpacing = 3f;
        timerWarningText.gameObject.SetActive(false);

        float y = top - 140f;
        if (withMic)
        {
            dockMic = BuildMicView(dock, new Vector2(-58f, y - 8f), 66f, true);
            hudMicButton = dockMic.Button;
            y -= 62f;
        }
        else
        {
            y += 10f;
        }

        AddImage("Dock Divider", dock, new Vector2(190f, 2f), new Vector2(0f, y), Line);
        examinationHudButton = AddButton("Examination HUD Button", dock, "EXAMINATION", new Vector2(200f, 48f),
            new Vector2(0f, y - 36f), ButtonStyle.Secondary, ShowExaminationMenu, 16f);
        endStationButton = AddButton("End Station HUD Button", dock,
            UsesV3Layout ? "FINISH CONSULTATION" : "END STATION", new Vector2(200f, 48f),
            new Vector2(0f, y - 91f), ButtonStyle.Danger, ShowEndConfirmation, UsesV3Layout ? 13f : 16f);
        endStationButton.GetComponentInChildren<TextMeshProUGUI>().characterSpacing = 1.5f;
        AddButton("Pause HUD Button", dock, "PAUSE / EXIT", new Vector2(200f, 48f),
            new Vector2(0f, y - 146f), ButtonStyle.Secondary, OpenPauseMenu, 15f);

        if (withMic) BuildSubtitles(page);
        BuildBedsidePanel(page);
    }

    private void ToggleHudMicrophone()
    {
        if (hudMic == null) ResolveHudMicrophone();
        if (hudMic != null) hudMic.ToggleRecording();
    }

    private void ResolveHudMicrophone()
    {
        GameObject panel = ResolveConversationPanel();
        hudMic = panel != null ? panel.GetComponentInChildren<ConvaiMicrophoneButton>(true) : null;
        if (hudMic == null)
            hudMic = FindFirstObjectByType<ConvaiMicrophoneButton>(FindObjectsInactive.Include);
    }

    /// <summary>One microphone control; the dock and the bedside card each own one.</summary>
    private sealed class MicView
    {
        public Button Button;
        public Image Halo, Arc, Dot;
        public TextMeshProUGUI Status, Hint;
        public float HaloAlpha, ArcAlpha;
    }

    private enum MicState { Ready, Listening, Processing, Unavailable }

    private MicView dockMic, bedsideMic;
    private static readonly Color MicProcessingFill = Hex("#C2DDD9");
    private static readonly Color MicUnavailableFill = new Color(0.81f, 0.77f, 0.73f, 1f);

    private MicView BuildMicView(Transform parent, Vector2 position, float diameter, bool withLabels)
    {
        var view = new MicView();
        view.Halo = AddImage("Microphone Halo", parent, Vector2.one * (diameter * 1.28f), position,
            WithAlpha(Terracotta, 0f), fullRingShape);
        view.Halo.type = Image.Type.Simple;
        view.Arc = AddImage("Microphone Activity", parent, Vector2.one * (diameter * 1.22f), position,
            WithAlpha(Amber, 0f), ringShape);
        view.Arc.type = Image.Type.Simple;
        view.Button = AddButton("Microphone Button", parent, string.Empty, Vector2.one * diameter, position,
            ButtonStyle.Primary, ToggleHudMicrophone);
        view.Button.GetComponent<ITQANUIButtonFeedback>()?.SetClickStrength(ITQANFeedback.Strength.Confirm);
        Image fill = (Image)view.Button.targetGraphic;
        fill.sprite = circleShape;
        fill.type = Image.Type.Simple;
        MoveShadow(view.Button, position);
        AddGlyph(view.Button.transform, diameter, Ivory, IconKind.Mic);
        if (!withLabels) return view;

        view.Dot = AddImage("Microphone State", parent, new Vector2(9f, 9f), position + new Vector2(50f, 10f),
            Muted, circleShape);
        view.Dot.type = Image.Type.Simple;
        view.Status = AddText("Microphone Status", parent, "Connecting", 15f, new Vector2(104f, 22f),
            position + new Vector2(110f, 10f), Ink, true, TextAlignmentOptions.Left);
        view.Status.enableAutoSizing = true;
        view.Status.fontSizeMin = 11f;
        view.Status.fontSizeMax = 15f;
        view.Hint = AddText("Microphone Hint", parent, string.Empty, 12f, new Vector2(118f, 18f),
            position + new Vector2(102f, -10f), Muted, false, TextAlignmentOptions.Left);
        return view;
    }

    private void UpdateHudMicrophone()
    {
        if (hudMic == null) ResolveHudMicrophone();
        var status = hudMic != null ? hudMic.Status : ConvaiMicrophoneButton.ConversationStatus.Unavailable;
        string label, hint;
        MicState state;
        switch (status)
        {
            case ConvaiMicrophoneButton.ConversationStatus.Connected:
                state = MicState.Ready; label = "Ready"; hint = "Tap to speak"; break;
            case ConvaiMicrophoneButton.ConversationStatus.Listening:
                state = MicState.Listening; label = "Listening"; hint = "Tap to send"; break;
            case ConvaiMicrophoneButton.ConversationStatus.Sending:
                state = MicState.Processing; label = "Sending"; hint = string.Empty; break;
            case ConvaiMicrophoneButton.ConversationStatus.Processing:
                state = MicState.Processing; label = "Patient replying"; hint = string.Empty; break;
            case ConvaiMicrophoneButton.ConversationStatus.PatientSpeaking:
                state = MicState.Processing; label = "Patient speaking"; hint = string.Empty; break;
            case ConvaiMicrophoneButton.ConversationStatus.Connecting:
                state = MicState.Unavailable; label = "Connecting"; hint = string.Empty; break;
            case ConvaiMicrophoneButton.ConversationStatus.Closed:
                state = MicState.Unavailable; label = "Ended"; hint = string.Empty; break;
            default:
                state = MicState.Unavailable; label = "Unavailable"; hint = string.Empty; break;
        }
        ApplyMicView(dockMic, state, label, hint);
        ApplyMicView(bedsideMic, state, label, hint);
    }

    private void ApplyMicView(MicView view, MicState state, string label, string hint)
    {
        if (view == null || view.Button == null || !view.Button.gameObject.activeInHierarchy) return;
        bool interactable = state == MicState.Ready || state == MicState.Listening;
        view.Button.interactable = interactable;

        ColorBlock colors = view.Button.colors;
        Color normal = state == MicState.Listening ? Terracotta : Accent;
        Color disabled = state == MicState.Processing ? MicProcessingFill : MicUnavailableFill;
        if (colors.normalColor != normal || colors.disabledColor != disabled)
        {
            colors.normalColor = normal;
            colors.selectedColor = normal;
            colors.highlightedColor = state == MicState.Listening ? TerracottaHover : AccentHover;
            colors.pressedColor = state == MicState.Listening ? TerracottaPressed : AccentPressed;
            colors.disabledColor = disabled;
            colors.fadeDuration = 0.15f;
            view.Button.colors = colors;
        }

        // Indicators ease in and out (~150 ms) instead of switching abruptly.
        float k = 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime);
        view.HaloAlpha = Mathf.Lerp(view.HaloAlpha, state == MicState.Listening ? 1f : 0f, k);
        view.ArcAlpha = Mathf.Lerp(view.ArcAlpha, state == MicState.Processing ? 1f : 0f, k);
        float breath = ITQANFeedback.ReducedMotion ? 0.5f : 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.2f);
        view.Halo.color = WithAlpha(Terracotta, view.HaloAlpha * (0.25f + 0.35f * breath));
        view.Halo.rectTransform.localScale = Vector3.one * (1f + 0.05f * breath * view.HaloAlpha);
        view.Arc.color = WithAlpha(Amber, view.ArcAlpha * 0.85f);
        if (view.ArcAlpha > 0.01f && !ITQANFeedback.ReducedMotion)
            view.Arc.rectTransform.Rotate(0f, 0f, -150f * Time.unscaledDeltaTime);

        if (view.Status == null) return;
        Color tone = state == MicState.Ready ? Sage : state == MicState.Listening ? Terracotta
            : state == MicState.Processing ? Amber : Muted;
        if (view.Status.text != label) view.Status.text = label;
        view.Status.color = tone;
        view.Dot.color = tone;
        if (view.Hint.text != hint) view.Hint.text = hint;
    }
    // ================================================================ subtitles

    private void BuildSubtitles(Transform page)
    {
        subtitleRect = AddRect("Subtitles", page, new Vector2(560f, SubtitleHeight), SubtitleTarget(out _));
        subtitleRoot = subtitleRect.gameObject;
        Image plate = AddImage("Subtitle Plate", subtitleRect, new Vector2(560f, SubtitleHeight), Vector2.zero,
            SubtitlePlate, panelShape);
        Stretch(plate.rectTransform, 0f);

        RectTransform previous = AddRect("Previous Line", subtitleRect, new Vector2(520f, 24f), new Vector2(0f, 29f));
        Stretch(previous, 40f);
        subtitlePreviousRect = previous;
        subtitlePreviousGroup = previous.gameObject.AddComponent<CanvasGroup>();
        subtitlePrevious = AddText("Previous Text", previous, string.Empty, 15f, new Vector2(520f, 24f),
            Vector2.zero, Ivory, false);
        Stretch(subtitlePrevious.rectTransform, 0f);
        subtitlePrevious.richText = true;
        subtitlePrevious.overflowMode = TextOverflowModes.Ellipsis;

        subtitleCurrentRect = AddRect("Current Line", subtitleRect, new Vector2(520f, 66f), new Vector2(0f, -12f));
        Stretch(subtitleCurrentRect, 40f);
        subtitleCurrentGroup = subtitleCurrentRect.gameObject.AddComponent<CanvasGroup>();
        subtitleSpeaker = AddText("Current Speaker", subtitleCurrentRect, string.Empty, 12f,
            new Vector2(520f, 16f), new Vector2(0f, 21f), SubtitlePatient, true);
        Stretch(subtitleSpeaker.rectTransform, 0f);
        subtitleSpeaker.characterSpacing = 5f;
        subtitleCurrent = AddText("Current Text", subtitleCurrentRect, string.Empty, 21f,
            new Vector2(520f, 46f), new Vector2(0f, -9f), Ivory, true);
        Stretch(subtitleCurrent.rectTransform, 0f);
        subtitleCurrent.textWrappingMode = TextWrappingModes.Normal;
        subtitleCurrent.enableAutoSizing = true;
        subtitleCurrent.fontSizeMin = 15f;
        subtitleCurrent.fontSizeMax = 20f;
        subtitleCurrent.overflowMode = TextOverflowModes.Ellipsis;
        subtitleCurrent.lineSpacing = -6f;

        ShowSubtitleHint();
        subtitleRoot.SetActive(false);
    }

    private static void Stretch(RectTransform rect, float horizontalPadding)
    {
        Vector2 position = rect.anchoredPosition;
        float height = rect.sizeDelta.y;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(-horizontalPadding, height);
        rect.anchoredPosition = new Vector2(0f, position.y);
    }

    private Vector2 SubtitleTarget(out float width)
    {
        if (bedsideViewActive)
        {
            width = 480f;
            return new Vector2(150f, -248f);
        }
        if (examinationMenuPage != null && examinationMenuPage.activeSelf)
        {
            width = 480f;
            return new Vector2(90f, -250f);
        }
        width = 560f;
        return new Vector2(-30f, -250f);
    }

    private bool subtitleSettingsHooked;

    private void SetSubtitlesVisible(bool visible)
    {
        subtitleWantedVisible = visible;
        if (!subtitleSettingsHooked)
        {
            subtitleSettingsHooked = true;
            ITQANSettings.Changed += ApplySubtitleSetting;
        }
        // The Subtitles switch in Settings can hide them at any time.
        if (subtitleRoot != null) subtitleRoot.SetActive(visible && ITQANSettings.Subtitles);
    }

    private void ApplySubtitleSetting()
    {
        if (this != null) SetSubtitlesVisible(subtitleWantedVisible);
    }

    private void BeginSubtitleSession()
    {
        if (!UsesSubtitles) return;
        subtitleSessionStartUtc = DateTime.UtcNow;
        subtitleCurrentTurnId = null;
        subtitleFixture = false;
        ResolveHudMicrophone();
        // Same treatment the post-station panels already use: draw this canvas
        // after the patient's transparent materials so subtitles stay legible.
        Canvas hudCanvas = GetComponent<Canvas>();
        if (hudCanvas != null && drawUiOnTopOfScene)
        {
            hudCanvas.overrideSorting = true;
            hudCanvas.sortingOrder = 100;
        }
        GameObject panel = ResolveConversationPanel();
        conversationCanvas = panel != null ? panel.GetComponent<Canvas>() : null;
        ShowSubtitleHint();
    }

    private void ShowSubtitleHint()
    {
        if (subtitleCurrent == null) return;
        subtitlePrevious.text = string.Empty;
        subtitlePreviousGroup.alpha = 0f;
        subtitleSpeaker.text = string.Empty;
        subtitleCurrent.text = "Tap the microphone to speak";
        subtitleCurrent.color = WithAlpha(Ivory, 0.7f);
        subtitleCurrent.fontStyle = FontStyles.Normal;
        subtitleCurrentLine = null;
    }

    private void UpdateSubtitles()
    {
        if (!UsesSubtitles || subtitleRoot == null) return;

        // Keep the chat transcript hidden; only its rendering is affected.
        if (stationActive && conversationCanvas != null && conversationCanvas.enabled)
            conversationCanvas.enabled = false;
        if (!subtitleRoot.activeInHierarchy) return;

        Vector2 target = SubtitleTarget(out float width);
        float k = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);

        // The seated patient can sit almost on the HUD plane, so the subtitle
        // layer is brought forward (toward the student) and scaled back down so
        // it keeps the same apparent size and screen position.
        float depthRatio = 1f, depthUnits = 0f;
        float unitsToMeters = generatedRoot != null ? Mathf.Abs(generatedRoot.lossyScale.x) : 0f;
        if (head != null && unitsToMeters > 1e-6f)
        {
            float planeDistance = Vector3.Dot(transform.position - head.position, transform.forward);
            float subtitleDistance = Mathf.Min(planeDistance - 0.05f, SubtitleMaxDistance);
            if (planeDistance > 0.2f && subtitleDistance > 0.15f)
            {
                depthRatio = subtitleDistance / planeDistance;
                depthUnits = (planeDistance - subtitleDistance) / unitsToMeters;
            }
        }
        subtitleRect.localScale = Vector3.one * depthRatio;
        Vector2 current = subtitleRect.anchoredPosition;
        Vector2 next = Vector2.Lerp(current, target * depthRatio, k);
        subtitleRect.anchoredPosition3D = new Vector3(next.x, next.y, -depthUnits);
        subtitleRect.sizeDelta = new Vector2(Mathf.Lerp(subtitleRect.sizeDelta.x, width, k), SubtitleHeight);

        if (subtitleTransition < 1f)
        {
            subtitleTransition = ITQANFeedback.ReducedMotion ? 1f
                : Mathf.Min(1f, subtitleTransition + Time.unscaledDeltaTime / MotionSubtitle);
            float e = EaseOut(subtitleTransition);
            subtitleCurrentGroup.alpha = e;
            subtitleCurrentRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(-18f, -12f, e));
            // The line that was just spoken settles upward into the secondary row.
            subtitlePreviousRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(20f, 29f, e));
            if (!string.IsNullOrEmpty(subtitlePrevious.text)) subtitlePreviousGroup.alpha = 0.55f * e;
        }

        if (subtitleFixture || Time.unscaledTime < nextSubtitlePoll) return;
        nextSubtitlePoll = Time.unscaledTime + 0.1f;

        ConvaiManagerRef manager = ConvaiManagerRef.ActiveManager;
        if (manager == null || !manager.TryGetTranscripts(out ConvaiTranscriptsRef transcripts) || transcripts == null)
            return;

        TranscriptTurnRef latest = null, before = null;
        try
        {
            IReadOnlyList<TranscriptTurnRef> turns = transcripts.CurrentTimeline.Turns;
            for (int i = 0; i < turns.Count; i++)
            {
                TranscriptTurnRef turn = turns[i];
                if (turn == null || !turn.HasText || turn.Speaker == null) continue;
                if (turn.Speaker.Type != TranscriptSpeakerTypeRef.Player &&
                    turn.Speaker.Type != TranscriptSpeakerTypeRef.Character) continue;
                if (turn.StartedAtUtc.ToUniversalTime() < subtitleSessionStartUtc) continue;
                if (latest == null || IsLater(turn, latest))
                {
                    before = latest;
                    latest = turn;
                }
                else if (before == null || IsLater(turn, before))
                {
                    before = turn;
                }
            }
        }
        catch (Exception)
        {
            return; // presentation only: never interfere with Convai or capture
        }

        if (latest == null) return;
        bool patient = latest.Speaker.Type == TranscriptSpeakerTypeRef.Character;
        string speaker = patient ? "PATIENT" : "YOU";
        Color speakerColor = patient ? SubtitlePatient : SubtitleStudent;
        string line = TailForSubtitle(latest.DisplayText);

        string turnId = string.IsNullOrEmpty(latest.Id) ? latest.RoomSequence.ToString() : latest.Id;
        if (turnId != subtitleCurrentTurnId)
        {
            subtitleCurrentTurnId = turnId;
            subtitlePrevious.text = before != null ? PreviousLine(before) : string.Empty;
            subtitleTransition = 0f;
            subtitleCurrentGroup.alpha = 0f;
            subtitlePreviousGroup.alpha = 0f;
        }
        ApplyCurrentSubtitle(speaker, speakerColor, line, !latest.IsCommitted);
    }

    /// <summary>active: the speaker is still talking (turn not yet committed) — label at full strength.</summary>
    private void ApplyCurrentSubtitle(string speaker, Color speakerColor, string line, bool active = false)
    {
        if (active) speakerColor.a = 1f;
        else speakerColor = WithAlpha(speakerColor, 0.72f);
        if (line == subtitleCurrentLine && speaker == subtitleCurrentSpeakerName &&
            speakerColor == subtitleCurrentSpeakerColor) return;
        subtitleCurrentLine = line;
        subtitleCurrentSpeakerName = speaker;
        subtitleCurrentSpeakerColor = speakerColor;
        subtitleSpeaker.text = speaker;
        subtitleSpeaker.color = speakerColor;
        subtitleCurrent.text = line;
        subtitleCurrent.color = Ivory;
        subtitleCurrent.fontStyle = FontStyles.Bold;
    }

    private static bool IsLater(TranscriptTurnRef a, TranscriptTurnRef b)
    {
        int byTime = a.StartedAtUtc.ToUniversalTime().CompareTo(b.StartedAtUtc.ToUniversalTime());
        return byTime != 0 ? byTime > 0 : a.RoomSequence > b.RoomSequence;
    }

    private static string PreviousLine(TranscriptTurnRef turn)
    {
        bool patient = turn.Speaker.Type == TranscriptSpeakerTypeRef.Character;
        string color = ColorUtility.ToHtmlStringRGB(patient ? SubtitlePatient : SubtitleStudent);
        string text = (turn.DisplayText ?? string.Empty).Replace("\n", " ").Trim();
        return "<color=#" + color + "><b>" + (patient ? "Patient" : "You") + "</b></color>   " + EscapeRichText(text);
    }

    private static string TailForSubtitle(string text)
    {
        const int MaxChars = 150;
        string clean = (text ?? string.Empty).Replace("\n", " ").Trim();
        if (clean.Length <= MaxChars) return EscapeRichText(clean);
        string tail = clean.Substring(clean.Length - MaxChars);
        int space = tail.IndexOf(' ');
        if (space > 0 && space < 30) tail = tail.Substring(space + 1);
        return "…" + EscapeRichText(tail);
    }

    private static string EscapeRichText(string text) =>
        (text ?? string.Empty).Replace("<", "<​");

    // ================================================================ bedside

    private void BuildBedsidePanel(Transform page)
    {
        bedsideControls = AddRect("Bedside Controls", page, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        Transform b = bedsideControls.transform;
        Vector2 center = new Vector2(-300f, 118f);
        AddCard("Bedside Card", b, new Vector2(410f, 236f), center, WithAlpha(Surface, 0.99f));

        bedsideTitle = AddText("Examination Title", b, "EXAMINATION", 14f, new Vector2(320f, 22f),
            center + new Vector2(-20f, 90f), Accent, true, TextAlignmentOptions.Left);
        bedsideTitle.characterSpacing = 4f;
        bedsideTitle.overflowMode = TextOverflowModes.Ellipsis;
        bedsideDoneBadge = AddIconBadge("Examination Done", b, 30f, center + new Vector2(88f, 90f),
            Sage, Ivory, IconKind.Check).gameObject;
        bedsideDoneBadge.SetActive(false);
        bedsideTimer = AddText("Bedside Timer", b, "10:00", 15f, new Vector2(80f, 22f), center + new Vector2(150f, 90f), InkSoft, true, TextAlignmentOptions.Right);

        bedsideInstructions = AddText("Examination Instructions", b, string.Empty, 19f,
            new Vector2(360f, 72f), center + new Vector2(0f, 38f), Ink, false, TextAlignmentOptions.TopLeft);
        bedsideInstructions.textWrappingMode = TextWrappingModes.Normal;
        bedsideInstructions.enableAutoSizing = true;
        bedsideInstructions.fontSizeMin = 13f;
        bedsideInstructions.fontSizeMax = 19f;
        bedsideInstructions.overflowMode = TextOverflowModes.Ellipsis;
        bedsideInstructions.richText = true;

        bedsideResult = AddText("Examination Result", b, string.Empty, 32f, new Vector2(360f, 64f),
            center + new Vector2(0f, 34f), Sage, true, TextAlignmentOptions.Left);
        bedsideResult.textWrappingMode = TextWrappingModes.Normal;
        bedsideResult.enableAutoSizing = true;
        bedsideResult.fontSizeMin = 17f;
        bedsideResult.fontSizeMax = 32f;
        bedsideResult.overflowMode = TextOverflowModes.Ellipsis;
        bedsideResult.gameObject.SetActive(false);

        Vector2 track = center + new Vector2(-30f, -30f);
        AddImage("Examination Progress Track", b, new Vector2(BedsideTrackWidth, 10f), track, Line, buttonShape);
        bedsideProgressFill = AddImage("Examination Progress Fill", b, new Vector2(10f, 10f),
            track - new Vector2(BedsideTrackWidth * 0.5f, 0f), Accent, buttonShape);
        bedsideProgressFill.rectTransform.pivot = new Vector2(0f, 0.5f);
        bedsideStatusText = AddText("Examination Status", b, "Ready", 14f, new Vector2(BedsideTrackWidth, 22f),
            track + new Vector2(0f, -27f), InkSoft, false, TextAlignmentOptions.Left);
        bedsideStatusText.overflowMode = TextOverflowModes.Ellipsis;

        // The microphone stays reachable during examinations (consent,
        // explanations) without a second floating panel over the instruments.
        if (UsesSubtitles)
            bedsideMic = BuildMicView(b, center + new Vector2(165f, -40f), 46f, false);

        AddButton("Leave Bedside Button", b, "BACK TO CONSULTATION", new Vector2(300f, 56f),
            center + new Vector2(0f, -158f), ButtonStyle.Secondary, CloseBedsideView, 15f);
        bedsideControls.SetActive(false);
    }

    private void SetBedsideTitle(BedsideExam examination, string guidedCriterion)
    {
        activeGuidedCriterion = guidedCriterion;
        string title = examination switch
        {
            BedsideExam.Guided => guidedCriterion != null && GuidedTitles.TryGetValue(guidedCriterion, out string g)
                ? g : "Physical examination",
            BedsideExam.Vitals => "Pulse oximetry",
            BedsideExam.BloodPressure => "Blood pressure",
            BedsideExam.Heart => "Heart sounds",
            BedsideExam.Lungs => "Lung sounds",
            BedsideExam.Temperature => "Temperature",
            BedsideExam.Ecg => "12-lead ECG",
            _ => "Examination"
        };
        if (bedsideTitle != null) bedsideTitle.text = title.ToUpperInvariant();
        if (bedsideResult != null) bedsideResult.gameObject.SetActive(false);
        if (bedsideDoneBadge != null) bedsideDoneBadge.SetActive(false);
        if (bedsideInstructions != null) bedsideInstructions.gameObject.SetActive(true);
        bedsideWasCompleted = false;
        bedsideShownProgress = 0f;
        if (bedsideControls != null) PlayPageIn(bedsideControls, 0, MotionMenu);
    }

    private void ApplyBedsideProgress(string status, float progress, bool completed)
    {
        string clean = SanitizeExamStatus(status);
        string result = completed ? ExtractExamResult(clean, bedsideInstructions != null ? bedsideInstructions.text : null) : null;
        bool showResult = !string.IsNullOrEmpty(result);

        string statusLine = completed ? "Completed" : clean;
        if (bedsideStatusText.text != statusLine) bedsideStatusText.text = statusLine;
        bedsideStatusText.color = completed ? Sage : InkSoft;
        bedsideProgressFill.color = completed ? Sage : Accent;

        // Displayed progress eases toward the instrument's reported value;
        // it never runs ahead of it and it drops back immediately on reset.
        float target = Mathf.Clamp01(progress);
        bedsideShownProgress = target < bedsideShownProgress || ITQANFeedback.ReducedMotion
            ? target
            : Mathf.Lerp(bedsideShownProgress, target, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
        bedsideProgressFill.rectTransform.sizeDelta =
            new Vector2(Mathf.Max(10f, BedsideTrackWidth * bedsideShownProgress), 10f);

        if (bedsideDoneBadge.activeSelf != completed) bedsideDoneBadge.SetActive(completed);
        if (bedsideResult.gameObject.activeSelf != showResult)
        {
            bedsideResult.gameObject.SetActive(showResult);
            bedsideInstructions.gameObject.SetActive(!showResult);
            if (showResult) PlayStagger(new[] { bedsideResult.gameObject }, 0f);
        }
        if (showResult && bedsideResult.text != result) bedsideResult.text = result;

        // Completion feedback fires once, only when the examination system
        // itself reports completion.
        if (completed && !bedsideWasCompleted)
            PlayExamCompletedFeedback();
        bedsideWasCompleted = completed;

        if (completed && activeBedsideExam.HasValue)
            v3CompletedExams.Add(BedsideCompletionKey(activeBedsideExam.Value, activeGuidedCriterion));
    }

    private bool bedsideWasCompleted;
    private float bedsideShownProgress;

    private void PlayExamCompletedFeedback()
    {
        PlayPop(bedsideDoneBadge);
        ITQANFeedback.PulseBothHands(ITQANFeedback.Strength.Success);
        // No chime after auscultation: heart and lung sounds may still be audible.
        bool auscultation = activeBedsideExam == BedsideExam.Heart || activeBedsideExam == BedsideExam.Lungs;
        if (!auscultation) ITQANFeedback.PlaySuccess();
    }

    /// <summary>
    /// Display-only shortening of instrument instructions. The controllers and
    /// their messages are unchanged; findings ("Finding: ...") are kept intact.
    /// </summary>
    private static string ShortenInstruction(string message)
    {
        string text = (message ?? string.Empty).Trim();
        if (text.IndexOf("Finding:", StringComparison.OrdinalIgnoreCase) >= 0) return text;
        Match bp = Regex.Match(text, @"^Blood pressure completed:\s*(.+?)\s*mmHg", RegexOptions.IgnoreCase);
        if (bp.Success) return "Blood pressure: " + bp.Groups[1].Value + " mmHg";
        if (text.StartsWith("Grip the blood-pressure cuff", StringComparison.OrdinalIgnoreCase))
            return "Take the cuff from the table and hold it on the blue ring.";
        if (text.StartsWith("Measuring blood pressure", StringComparison.OrdinalIgnoreCase))
            return "Measuring… keep the cuff still.";
        if (text.StartsWith("Cuff placement was not valid", StringComparison.OrdinalIgnoreCase))
            return "Move the cuff onto the highlighted upper arm.";
        if (text.IndexOf("was interrupted", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Interrupted. Restart at the first highlighted target.";
        text = Regex.Replace(text, @"^[^:]{3,60}\(\d+/\d+\):\s*", string.Empty);
        text = Regex.Replace(text, @"\s*Return to the examination menu[^.]*\.", string.Empty, RegexOptions.IgnoreCase);
        return text.Trim();
    }

    /// <summary>Removes internal rubric codes (e.g. "P04") from instrument status lines.</summary>
    private static string SanitizeExamStatus(string status)
    {
        string text = (status ?? string.Empty).Trim();
        text = Regex.Replace(text, @"^COMPLETED\s*[—–-]\s*", string.Empty, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b[PR]\d{2}\b\s*", string.Empty);
        text = text.Trim(' ', ':', '—', '-');
        if (text.Length > 0) text = char.ToUpperInvariant(text[0]) + text.Substring(1);
        return text;
    }

    /// <summary>The measurement or finding to show prominently once an examination completes.</summary>
    private static string ExtractExamResult(string cleanStatus, string instructions)
    {
        if (!string.IsNullOrEmpty(instructions))
        {
            int finding = instructions.IndexOf("Finding:", StringComparison.OrdinalIgnoreCase);
            if (finding >= 0) return instructions.Substring(finding + 8).Trim();
        }
        if (string.IsNullOrEmpty(cleanStatus) || !Regex.IsMatch(cleanStatus, @"\d")) return null;
        Match temperature = Regex.Match(cleanStatus, @"\d+(\.\d+)?\s*°C");
        if (temperature.Success) return temperature.Value;
        int colon = cleanStatus.LastIndexOf(": ", StringComparison.Ordinal);
        if (colon >= 0) return cleanStatus.Substring(colon + 2).Trim();
        if (cleanStatus.StartsWith("12-lead ECG, ", StringComparison.OrdinalIgnoreCase))
            return cleanStatus.Substring(13).Trim();
        return cleanStatus;
    }

    // ===================================================== evaluation status

    private void BuildEvaluationStatusPage(Transform page)
    {
        Image card = AddCard("Evaluation Card", page, new Vector2(620f, 470f), Vector2.zero, WithAlpha(Surface, 0.99f));
        Transform c = card.transform;
        AddCloseButton("Completion Exit Button", c, new Vector2(262f, 187f));

        evalFixtureTag = AddImage("Fixture Tag", c, new Vector2(170f, 28f), new Vector2(0f, 200f),
            TerracottaTint, buttonShape).gameObject;
        AddText("Fixture Label", evalFixtureTag.transform, "TEST FIXTURE", 12f, new Vector2(160f, 22f),
            Vector2.zero, Terracotta, true).characterSpacing = 3f;
        evalFixtureTag.SetActive(false);

        Image spinner = AddImage("Evaluation Spinner", c, new Vector2(86f, 86f), new Vector2(0f, 110f), Accent, ringShape);
        spinner.type = Image.Type.Simple;
        evalSpinner = spinner.rectTransform;
        evalDoneBadge = AddIconBadge("Done Badge", c, 86f, new Vector2(0f, 110f), SageTint, Sage, IconKind.Check).gameObject;
        evalErrorBadge = AddIconBadge("Error Badge", c, 86f, new Vector2(0f, 110f), TerracottaTint, Terracotta, IconKind.Alert).gameObject;
        evalLockBadge = AddIconBadge("Approval Badge", c, 86f, new Vector2(0f, 110f), BrandTint, Brand, IconKind.Person).gameObject;

        evalTitle = AddText("Evaluation Title", c, string.Empty, 30f, new Vector2(560f, 42f), new Vector2(0f, 36f), Ink, true);
        evalTitle.enableAutoSizing = true;
        evalTitle.fontSizeMin = 22f;
        evalTitle.fontSizeMax = 30f;
        evalMessage = AddText("Evaluation Message", c, string.Empty, 17f, new Vector2(520f, 48f),
            new Vector2(0f, -10f), InkSoft);
        evalMessage.textWrappingMode = TextWrappingModes.Normal;
        evalMessage.enableAutoSizing = true;
        evalMessage.fontSizeMin = 13f;
        evalMessage.fontSizeMax = 17f;
        evalMessage.overflowMode = TextOverflowModes.Ellipsis;

        completionMetaText = AddText("Completion Case Number", c, caseLabel, 14f, new Vector2(520f, 22f),
            new Vector2(0f, -58f), Muted);

        evalCodeBox = AddImage("Pairing Code Box", c, new Vector2(380f, 78f), new Vector2(0f, -74f), Sand, smallShape).gameObject;
        evalCode = AddText("Pairing Code", evalCodeBox.transform, string.Empty, 44f, new Vector2(360f, 64f),
            Vector2.zero, Ink, true);
        evalCode.characterSpacing = 10f;
        evalExpiry = AddText("Pairing Expiry", c, string.Empty, 15f, new Vector2(420f, 22f), new Vector2(0f, -128f), Muted);

        evalExpiry.fontSize = 17f;
        // Calm loading treatment: the arc turns while a soft halo breathes.
        evalHalo = AddImage("Evaluation Halo", c, new Vector2(118f, 118f), new Vector2(0f, 110f),
            WithAlpha(AccentTint, 0f), circleShape);
        evalHalo.type = Image.Type.Simple;
        evalHalo.transform.SetSiblingIndex(spinner.transform.GetSiblingIndex());

        // Text that changes with the state lives in one group so each state
        // change reads as a single, gentle cross-fade.
        evalContent = AddRect("Evaluation Content", c, new Vector2(600f, 260f), Vector2.zero).gameObject;
        foreach (Component part in new Component[] { evalTitle, evalMessage, completionMetaText, evalExpiry })
            part.transform.SetParent(evalContent.transform, true);
        evalCodeBox.transform.SetParent(evalContent.transform, true);

        evalPrimary = AddButton("Evaluation Primary Button", c, "VIEW FEEDBACK", new Vector2(260f, 62f),
            new Vector2(0f, -186f), ButtonStyle.Primary, () => evalPrimaryAction?.Invoke(), 19f);
        evalPrimaryLabel = evalPrimary.GetComponentInChildren<TextMeshProUGUI>();
        retryEvaluation = AddButton("Retry Evaluation", c, "RETRY EVALUATION", new Vector2(240f, 56f),
            new Vector2(0f, -186f), ButtonStyle.Secondary, RetryEvaluationFromUi, 15f);
        evalHomeLabel = AddButton("Evaluation Home Button", page, "BACK TO CASES", new Vector2(360f, 52f),
            new Vector2(0f, -275f), ButtonStyle.Secondary, LeaveFromEvaluation, 17f)
            .GetComponentInChildren<TextMeshProUGUI>();

        RefreshEvaluationStatusPage();
    }

    /// <summary>Leaving while the result is still on its way needs a second press.</summary>
    private void LeaveFromEvaluation()
    {
        bool waiting = !pairingActive && feedbackState == OSCEFeedbackDisplayState.Loading;
        if (waiting && Time.unscaledTime > evalLeaveConfirmUntil)
        {
            evalLeaveConfirmUntil = Time.unscaledTime + 5f;
            evalHomeLabel.text = "LEAVE WITHOUT RESULTS?";
            return;
        }
        LeaveStation();
    }

    private static void RetryEvaluationFromUi() =>
        FindFirstObjectByType<OSCEEvaluatorController>()?.RetryV3Evaluation();

    private void CheckPairingApproval()
    {
        pairingCheck = true;
        RefreshEvaluationStatusPage();
        RetryEvaluationFromUi();
    }

    /// <summary>Instructor approval is required before the hosted evaluator can be used.</summary>
    internal void ShowPairingRequired(string code, double secondsRemaining)
    {
        pairingActive = true;
        pairingCheck = false;
        pairingCode = code;
        pairingExpiresAt = Time.realtimeSinceStartupAsDouble + Math.Max(0d, secondsRemaining);
        feedbackState = OSCEFeedbackDisplayState.Unavailable;
        feedbackData = null;
        feedbackErrorMessage = null;
        RefreshFeedbackViewIfVisible();
    }

    /// <summary>Short evaluation stage for the status screen: connecting, retrying or processing.</summary>
    internal void SetEvaluationStage(string stage)
    {
        evaluationStage = stage;
        if (stage == "processing")
        {
            // Reaching processing after a pairing code means the instructor approved it.
            approvalReceived = pairingWasShown;
            pairingCheck = false;
        }
        RefreshEvaluationStatusPage();
    }

    /// <summary>Called by the feedback state setters before they change state.</summary>
    private void ResetEvaluationPresentation(OSCEFeedbackDisplayState next)
    {
        pairingActive = false;
        if (next != OSCEFeedbackDisplayState.Loading) pairingCheck = false;
        if (next == OSCEFeedbackDisplayState.Ready || next == OSCEFeedbackDisplayState.Error)
            pairingWasShown = approvalReceived = false;
        evaluationStage = null;
        if (next == OSCEFeedbackDisplayState.Ready) showingFixture = false;
    }

    private void RefreshEvaluationStatusPage()
    {
        if (evalTitle == null) return;

        bool ready = feedbackState == OSCEFeedbackDisplayState.Ready && feedbackData != null;
        bool loading = feedbackState == OSCEFeedbackDisplayState.Loading;
        bool error = feedbackState == OSCEFeedbackDisplayState.Error;
        bool expired = pairingActive && Time.realtimeSinceStartupAsDouble >= pairingExpiresAt;
        bool waiting = !pairingActive && !ready && !error && (loading || UsesV3Station);

        evalSpinner.gameObject.SetActive(waiting);
        evalDoneBadge.SetActive(ready);
        evalErrorBadge.SetActive(error && !pairingActive);
        evalLockBadge.SetActive(pairingActive);
        evalCodeBox.SetActive(pairingActive);
        evalExpiry.gameObject.SetActive(pairingActive);
        evalFixtureTag.SetActive(showingFixture);
        completionMetaText.gameObject.SetActive(!pairingActive);

        if (pairingActive) pairingWasShown = true;
        bool showPrimary = false, showRetry = false;
        if (pairingActive)
        {
            evalTitle.text = expired ? "Code expired" : "Instructor approval required";
            evalMessage.text = expired
                ? "Request a new code to continue."
                : "Ask your instructor to approve this code, then check approval.";
            evalCode.text = FormatPairingCode(pairingCode);
            evalCode.color = expired ? Muted : Ink;
            double remaining = Math.Max(0d, pairingExpiresAt - Time.realtimeSinceStartupAsDouble);
            evalExpiry.text = expired ? "This code is no longer valid" : "Expires in " + FormatClock((float)remaining);
            evalExpiry.color = expired ? Terracotta : Muted;
            SetPrimary(expired ? "GET NEW CODE" : "CHECK APPROVAL", CheckPairingApproval);
            showPrimary = true;
        }
        else if (ready)
        {
            bool validated = feedbackData.hasValidatedFinalScore;
            evalTitle.text = validated ? "Feedback ready" : "Provisional feedback ready";
            evalMessage.text = validated
                ? "Your evaluation is complete."
                : "Some evidence is incomplete. You can retry the evaluation.";
            SetPrimary("VIEW FEEDBACK", ShowFeedback);
            showPrimary = true;
            showRetry = retryAvailable;
        }
        else if (error)
        {
            evalTitle.text = "Evaluation failed";
            evalMessage.text = ITQANWording.EvaluationError(feedbackErrorMessage) + "\nYour consultation is saved.";
            if (retryAvailable)
            {
                SetPrimary("RETRY EVALUATION", RetryEvaluationFromUi);
                showPrimary = true;
            }
        }
        else if (loading)
        {
            evalTitle.text = pairingCheck ? "Checking approval"
                : evaluationStage == "retrying" ? "Retrying evaluation"
                : evaluationStage == "connecting" ? "Connecting to evaluator"
                : "Evaluating your consultation";
            evalMessage.text = pairingCheck ? "One moment…"
                : approvalReceived ? "Instructor approval received. Your consultation is saved."
                : "Your consultation is saved.";
        }
        else
        {
            evalTitle.text = UsesV3Station ? "Saving your consultation" : "Feedback not available yet";
            evalMessage.text = UsesV3Station ? "Evaluation will start automatically." :
                "Your results will appear here once the evaluation is complete.";
        }

        string key = pairingActive ? (expired ? "expired" : "pairing")
            : ready ? (feedbackData.hasValidatedFinalScore ? "ready" : "provisional")
            : error ? "error" : loading ? "loading:" + evaluationStage + pairingCheck + approvalReceived : "idle";
        if (key != evalStateKey)
        {
            bool firstState = evalStateKey == null;
            bool becameReady = ready && evalStateKey != null && !evalStateKey.StartsWith("ready") &&
                               !evalStateKey.StartsWith("provisional");
            evalStateKey = key;
            if (!firstState && completionPage != null && completionPage.activeInHierarchy)
            {
                PlayFadeIn(evalContent, MotionMenu);
                PlayPop(ready ? evalDoneBadge : error ? evalErrorBadge : pairingActive ? evalLockBadge : null);
                if (becameReady)
                {
                    ITQANFeedback.PulseBothHands(ITQANFeedback.Strength.Success);
                    ITQANFeedback.PlaySuccess();
                }
            }
        }

        evalPrimary.gameObject.SetActive(showPrimary);
        retryEvaluation.gameObject.SetActive(showRetry);
        RectTransform primaryRect = (RectTransform)evalPrimary.transform;
        RectTransform retryRect = (RectTransform)retryEvaluation.transform;
        primaryRect.anchoredPosition = new Vector2(showRetry ? -135f : 0f, -186f);
        retryRect.anchoredPosition = new Vector2(showPrimary ? 135f : 0f, -186f);
        MoveShadow(evalPrimary, primaryRect.anchoredPosition);
    }

    private void SetPrimary(string label, Action action)
    {
        if (evalPrimaryLabel.text != label) evalPrimaryLabel.text = label;
        evalPrimaryAction = action;
    }

    /// <summary>Primary buttons have a separate soft shadow sibling; keep it under the button.</summary>
    private static void MoveShadow(Button button, Vector2 position)
    {
        Transform parent = button.transform.parent;
        Transform shadow = parent != null ? parent.Find(button.name + " Shadow") : null;
        if (shadow != null)
        {
            ((RectTransform)shadow).anchoredPosition = position + new Vector2(0f, -7f);
            shadow.gameObject.SetActive(button.gameObject.activeSelf);
        }
    }

    private static string FormatPairingCode(string code)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;
        return code.Length == 8 ? code.Substring(0, 4) + " " + code.Substring(4) : code;
    }

    // ===================================================== results overview

    private void BuildResultsOverview()
    {
        if (feedbackData == null) return;
        Transform o = overviewRoot;
        bool validated = feedbackData.hasValidatedFinalScore;
        List<OSCEFeedbackCategoryScore> categories = (feedbackData.categoryScores ??
            new List<OSCEFeedbackCategoryScore>()).Where(c => c != null).ToList();
        bool provisional = !validated && categories.Any(c => c.scored);
        bool showScore = validated || (provisional && feedbackData.totalScore > 0f);
        float score = showScore ? feedbackData.totalScore : 0f;

        string verdict = validated
            ? (string.IsNullOrWhiteSpace(feedbackData.passFail) ? "RESULT PENDING" : feedbackData.passFail.Trim().ToUpperInvariant())
            : provisional ? "PROVISIONAL"
            : showingEditorOnlyTestData ? "TEST DATA — NO GRADE"
            : "NO OFFICIAL GRADE";
        bool pass = validated && verdict.Contains("PASS");
        bool fail = validated && verdict.Contains("FAIL");
        Color accent = pass ? Sage : fail ? Terracotta : provisional ? Amber : Accent;

        // ---- score ring (left)
        Vector2 ringPos = new Vector2(-290f, 66f);
        Image ringTrack = AddImage("Score Ring Track", o, new Vector2(176f, 176f), ringPos, Sand, fullRingShape);
        ringTrack.type = Image.Type.Simple;
        Image ring = AddImage("Score Ring", o, new Vector2(176f, 176f), ringPos, accent, fullRingShape);
        ring.type = Image.Type.Filled;
        ring.fillMethod = Image.FillMethod.Radial360;
        ring.fillOrigin = (int)Image.Origin360.Top;
        ring.fillClockwise = true;
        ring.fillAmount = 0f;
        TextMeshProUGUI scoreText = AddText("Score Value", o, showScore ? "0" : "—", 54f, new Vector2(160f, 64f),
            ringPos + new Vector2(0f, 10f), Ink, true);
        AddText("Score Max", o, "/ 100", 16f, new Vector2(120f, 22f), ringPos + new Vector2(0f, -32f), Muted, true);

        Image pill = AddImage("Verdict Pill", o, new Vector2(196f, 40f), new Vector2(-290f, -52f),
            pass ? SageTint : fail ? TerracottaTint : provisional ? AmberTint : Sand, buttonShape);
        TextMeshProUGUI verdictText = AddText("Verdict", pill.transform, verdict, 16f, new Vector2(184f, 28f),
            Vector2.zero, pass ? Sage : fail ? Terracotta : provisional ? Amber : InkSoft, true);
        verdictText.characterSpacing = 4f;
        verdictText.enableAutoSizing = true;
        verdictText.fontSizeMin = 10f;
        verdictText.fontSizeMax = 16f;

        float leftY = -92f;
        bool safety = feedbackData.criterionFeedback != null &&
                      feedbackData.criterionFeedback.Any(item => item != null && item.rating == "review_required");
        if (safety)
        {
            Image flag = AddImage("Safety Pill", o, new Vector2(196f, 32f), new Vector2(-290f, leftY),
                TerracottaTint, buttonShape);
            AddIconBadge("Safety Icon", flag.transform, 22f, new Vector2(-76f, 0f), Terracotta, Ivory, IconKind.Alert);
            AddText("Safety Label", flag.transform, "SAFETY REVIEW", 12f, new Vector2(150f, 22f),
                new Vector2(14f, 0f), Terracotta, true).characterSpacing = 3f;
            leftY -= 40f;
        }

        string notice = ITQANWording.Notice(OverviewNoticeText(feedbackData));
        bool hasCategories = categories.Count > 0;
        if (!string.IsNullOrEmpty(notice) && hasCategories)
            AddNoticeText(o, notice, new Vector2(-290f, leftY - 18f), new Vector2(250f, 52f), 13f);

        // ---- category breakdown (right)
        var fills = new List<(Image fill, float width, float fraction)>();
        if (hasCategories)
        {
            float commEarned = 0f, commMax = 0f, clinEarned = 0f, clinMax = 0f;
            int commTotal = 0, commScored = 0, clinTotal = 0, clinScored = 0;
            foreach (OSCEFeedbackCategoryScore category in categories)
            {
                bool communication = (category.label ?? string.Empty)
                    .IndexOf("communication", StringComparison.OrdinalIgnoreCase) >= 0;
                if (communication)
                {
                    commTotal++;
                    if (category.scored) { commScored++; commEarned += category.earnedPoints; commMax += category.maxPoints; }
                }
                else
                {
                    clinTotal++;
                    if (category.scored) { clinScored++; clinEarned += category.earnedPoints; clinMax += category.maxPoints; }
                }
            }
            AddCompositeRow(o, "Clinical competence", clinEarned, clinMax, clinScored, clinTotal, 172f, Accent, fills);
            AddCompositeRow(o, "Communication", commEarned, commMax, commScored, commTotal, 110f, Sage, fills);
            AddImage("Breakdown Divider", o, new Vector2(540f, 2f), new Vector2(140f, 62f), Line);

            for (int i = 0; i < categories.Count && i < 5; i++)
            {
                OSCEFeedbackCategoryScore category = categories[i];
                float y = 36f - i * 38f;
                string name = string.IsNullOrWhiteSpace(category.label) ? "Category " + (i + 1) : category.label;
                // Tall enough for Poppins' line height, and no ellipsis mode: TMP drops the whole
                // line when it does not fit vertically, which left these rows blank.
                TextMeshProUGUI nameText = AddText("Category " + i, o, name, 16f, new Vector2(380f, 30f),
                    new Vector2(60f, y), category.scored ? Ink : InkSoft, false, TextAlignmentOptions.Left);
                nameText.enableAutoSizing = true;
                nameText.fontSizeMin = 12f;
                nameText.fontSizeMax = 16f;
                string value = category.scored
                    ? FormatScore(category.earnedPoints) + " / " + FormatScore(category.maxPoints)
                    : $"<size=85%>Not scored</size><color=#{ColorUtility.ToHtmlStringRGB(Muted)}> · / " +
                      FormatScore(category.maxPoints) + "</color>";
                TextMeshProUGUI valueText = AddText("Category Value " + i, o, value, 15f,
                    new Vector2(200f, 30f), new Vector2(310f, y), category.scored ? InkSoft : Amber, true,
                    TextAlignmentOptions.Right);
                valueText.richText = true;
                float fraction = category.scored && category.maxPoints > 0f
                    ? Mathf.Clamp01(category.earnedPoints / category.maxPoints) : 0f;
                fills.Add((AddMeter(o, new Vector2(140f, y - 17f), 540f, 6f, category.scored ? Accent : Line), 540f, fraction));
            }
        }
        else
        {
            AddText("No Breakdown", o, "Category scores are not available for this assessment.", 18f,
                new Vector2(520f, 28f), new Vector2(140f, 150f), InkSoft, true);
            if (!string.IsNullOrEmpty(notice))
                AddNoticeText(o, notice, new Vector2(140f, 40f), new Vector2(520f, 150f), 16f);
        }

        // ---- sections (secondary detail screens)
        AddSectionButton(o, FeedbackTab.Strengths, ITQANWording.StrengthsTitle, new Vector2(-192f, -190f), SageTint, Sage, IconKind.Check);
        AddSectionButton(o, FeedbackTab.Mistakes, ITQANWording.ImprovementsTitle, new Vector2(62f, -190f), TerracottaTint, Terracotta, IconKind.Alert);
        AddSectionButton(o, FeedbackTab.Recommendations, ITQANWording.RecommendationsTitle, new Vector2(316f, -190f), AmberTint, Amber,
            IconKind.ChevronRight);
        Button back = AddButton("Overview Back", o, string.Empty, new Vector2(52f, 52f), new Vector2(-388f, -190f),
            ButtonStyle.Secondary, ShowCompletion);
        AddGlyph(back.transform, 52f, AccentText, IconKind.ChevronLeft);

        // Score reveal: the ring and number count up together and always land
        // on the authoritative value (exact formatting at the final frame).
        float target = Mathf.Clamp01(score / 100f);
        Tween(ring, MotionScore, k =>
        {
            if (ring == null) return;
            ring.fillAmount = target * k;
            if (showScore) scoreText.text = k >= 1f ? FormatScore(score) : (score * k).ToString("0");
        }, EaseOut, 0.15f);
        // Bars follow with a slight offset so they never move in lockstep.
        for (int i = 0; i < fills.Count; i++)
        {
            var (fill, width, fraction) = fills[i];
            if (fill == null) continue;
            float height = fill.rectTransform.sizeDelta.y;
            Tween(fill, MotionScore * 0.8f, k =>
            {
                if (fill != null)
                    fill.rectTransform.sizeDelta = new Vector2(Mathf.Max(height, width * fraction * k), height);
            }, EaseOut, 0.25f + i * 0.04f);
        }
    }

    /// <summary>Exact display of an authoritative score (no rounding to one decimal).</summary>
    private static string FormatScore(float value) => value.ToString("0.##");

    private void AddCompositeRow(Transform parent, string label, float earned, float max, int scoredCount,
        int totalCount, float y, Color color, List<(Image, float, float)> fills)
    {
        AddText(label, parent, label, 19f, new Vector2(360f, 30f), new Vector2(50f, y), Ink, true,
            TextAlignmentOptions.Left);
        string muted = ColorUtility.ToHtmlStringRGB(Muted);
        string value;
        if (totalCount == 0 || scoredCount == 0)
            value = $"<size=70%><color=#{ColorUtility.ToHtmlStringRGB(Amber)}>Not scored</color></size>";
        else
        {
            value = FormatScore(earned) + $"<size=70%><color=#{muted}> / " + FormatScore(max) + "</color></size>";
            if (scoredCount < totalCount)
                value = $"<size=60%><color=#{muted}>partial · </color></size>" + value;
        }
        AddText(label + " Value", parent, value, 22f, new Vector2(220f, 32f), new Vector2(300f, y), Ink, true,
            TextAlignmentOptions.Right).richText = true;
        float fraction = scoredCount > 0 && max > 0f ? Mathf.Clamp01(earned / max) : 0f;
        fills.Add((AddMeter(parent, new Vector2(140f, y - 26f), 540f, 14f, scoredCount > 0 ? color : Line), 540f, fraction));
    }

    private Image AddMeter(Transform parent, Vector2 center, float width, float height, Color color)
    {
        AddImage("Meter Track", parent, new Vector2(width, height), center, Sand, buttonShape);
        Image fill = AddImage("Meter Fill", parent, new Vector2(height, height),
            center - new Vector2(width * 0.5f, 0f), color, buttonShape);
        fill.rectTransform.pivot = new Vector2(0f, 0.5f);
        return fill;
    }

    private void AddNoticeText(Transform parent, string notice, Vector2 position, Vector2 size, float fontSize)
    {
        TextMeshProUGUI text = AddText("Assessment Notice", parent, notice, fontSize, size, position, InkSoft,
            false, TextAlignmentOptions.Top);
        text.textWrappingMode = TextWrappingModes.Normal;
        text.richText = true;
        text.enableAutoSizing = true;
        text.fontSizeMin = 10f;
        text.fontSizeMax = fontSize;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void AddSectionButton(Transform parent, FeedbackTab tab, string label, Vector2 position,
        Color tint, Color accent, IconKind icon)
    {
        Vector2 size = new Vector2(246f, 56f);
        AddImage(tab + " Border", parent, size + new Vector2(3f, 3f), position, Line, buttonShape);
        Button button = AddButton(tab + " Section", parent, string.Empty, size, position,
            ButtonStyle.Secondary, () => OpenTab(tab));
        ColorBlock colors = button.colors;
        colors.normalColor = SurfaceRaised;
        colors.selectedColor = SurfaceRaised;
        colors.highlightedColor = tint;
        colors.pressedColor = Color.Lerp(tint, accent, 0.2f);
        button.colors = colors;
        AddIconBadge("Icon", button.transform, 32f, new Vector2(-98f, 0f), tint, accent, icon);
        TextMeshProUGUI text = AddText("Label", button.transform, label, 15f, new Vector2(156f, 44f),
            new Vector2(-4f, 0f), Ink, true, TextAlignmentOptions.Left);
        text.characterSpacing = 0f;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.lineSpacing = -14f;
        text.enableAutoSizing = true;
        text.fontSizeMin = 13f;
        text.fontSizeMax = 15f;
        AddText("Count", button.transform, ItemsFor(tab).Count.ToString(), 19f, new Vector2(28f, 28f),
            new Vector2(104f, 0f), accent, true);
    }

    /// <summary>
    /// True while speech or clinical audio matters: the patient is speaking or
    /// replying, the microphone is open, or heart/lung sounds may be playing.
    /// UI sounds are skipped then; haptics are unaffected.
    /// </summary>
    private bool IsClinicalAudioActive()
    {
        if (this == null) return false;
        if (bedsideViewActive && (activeBedsideExam == BedsideExam.Heart || activeBedsideExam == BedsideExam.Lungs))
            return true;
        if (!stationActive || hudMic == null) return false;
        var status = hudMic.Status;
        return status == ConvaiMicrophoneButton.ConversationStatus.Listening ||
               status == ConvaiMicrophoneButton.ConversationStatus.Sending ||
               status == ConvaiMicrophoneButton.ConversationStatus.Processing ||
               status == ConvaiMicrophoneButton.ConversationStatus.PatientSpeaking;
    }

    /// <summary>Adds the visual-only hover cue to the station's grabbable instruments.</summary>
    private void AttachGrabHighlights()
    {
        if (stethoscope != null) ITQANGrabHighlight.AttachTo(stethoscope.Equipment);
        if (pulseOximeter != null) ITQANGrabHighlight.AttachTo(pulseOximeter.transform);
        if (thermometer != null) ITQANGrabHighlight.AttachTo(thermometer.Equipment);
        if (physicalExaminationController != null)
            ITQANGrabHighlight.AttachTo(physicalExaminationController.BloodPressureEquipment);
    }

    // ================================================================ per frame

    private void UpdateRedesignedUi()
    {
        if (UsesV3Layout) UpdateEcgScreen();
        if (evalSpinner != null && evalSpinner.gameObject.activeInHierarchy)
        {
            if (!ITQANFeedback.ReducedMotion) evalSpinner.Rotate(0f, 0f, -200f * Time.unscaledDeltaTime);
            float breath = ITQANFeedback.ReducedMotion ? 0.5f : 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.2f);
            evalHalo.color = WithAlpha(AccentTint, 0.35f + 0.45f * breath);
            evalHalo.rectTransform.localScale = Vector3.one * (0.92f + 0.08f * breath);
        }
        else if (evalHalo != null && evalHalo.color.a > 0f)
        {
            evalHalo.color = WithAlpha(AccentTint, 0f);
        }

        if (pairingActive && completionPage != null && completionPage.activeInHierarchy &&
            Time.unscaledTime >= nextEvalRefresh)
        {
            nextEvalRefresh = Time.unscaledTime + 0.25f;
            RefreshEvaluationStatusPage();
        }

        if (evalLeaveConfirmUntil > 0f && (Time.unscaledTime > evalLeaveConfirmUntil ||
            feedbackState != OSCEFeedbackDisplayState.Loading))
        {
            evalLeaveConfirmUntil = 0f;
            evalHomeLabel.text = "BACK TO CASES";
        }

        if (hudDockGroup != null)
        {
            bool showDock = !bedsideViewActive;
            if (hudDockGroup.activeSelf != showDock) hudDockGroup.SetActive(showDock);
            if (bedsideViewActive && bedsideTimer != null && timerText != null)
            {
                bedsideTimer.text = timerText.text;
                bedsideTimer.color = timerText.color == Ink ? InkSoft : timerText.color;
            }
        }

        if (UsesSubtitles && stationActive)
        {
            UpdateHudMicrophone();
            UpdateSubtitles();
        }
    }

    // ================================================================ sprites + glyphs

    private Sprite MakeFullRingSprite()
    {
        const int size = 128;
        const float outer = 60f, inner = 47f;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float px = x + 0.5f - size * 0.5f, py = y + 0.5f - size * 0.5f;
            float r = Mathf.Sqrt(px * px + py * py);
            float a = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - inner + 0.5f);
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private void AddSegment(Transform parent, Vector2 a, Vector2 b, float thickness, Color color)
    {
        Vector2 delta = b - a;
        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg - 90f;
        AddBar(parent, (a + b) * 0.5f, delta.magnitude + thickness * 0.6f, thickness, angle, color);
    }

    private Image AddRing(Transform parent, float diameter, Vector2 position, Color color)
    {
        Image ring = AddImage("Ring", parent, new Vector2(diameter, diameter), position, color, fullRingShape);
        ring.type = Image.Type.Simple;
        return ring;
    }

    private Image AddCircle(Transform parent, float diameter, Vector2 position, Color color)
    {
        Image dot = AddImage("Circle", parent, new Vector2(diameter, diameter), position, color, circleShape);
        dot.type = Image.Type.Simple;
        return dot;
    }

    private void AddExtendedGlyph(Transform root, float d, float th, Color color, IconKind kind)
    {
        switch (kind)
        {
            case IconKind.Clock:
                AddRing(root, 0.58f * d, Vector2.zero, color);
                AddSegment(root, Vector2.zero, new Vector2(0f, 0.16f * d), th, color);
                AddSegment(root, Vector2.zero, new Vector2(0.11f * d, 0f), th, color);
                break;
            case IconKind.Person:
                AddCircle(root, 0.22f * d, new Vector2(0f, 0.12f * d), color);
                AddImage("Body", root, new Vector2(0.42f * d, 0.2f * d), new Vector2(0f, -0.13f * d), color, buttonShape);
                break;
            case IconKind.Plus:
                AddBar(root, Vector2.zero, 0.42f * d, th * 1.3f, 0f, color);
                AddBar(root, Vector2.zero, 0.42f * d, th * 1.3f, 90f, color);
                break;
            case IconKind.List:
                for (int i = -1; i <= 1; i++)
                {
                    AddCircle(root, 0.08f * d, new Vector2(-0.17f * d, i * 0.13f * d), color);
                    AddBar(root, new Vector2(0.05f * d, i * 0.13f * d), 0.28f * d, th, 90f, color);
                }
                break;
            case IconKind.Mic:
                AddImage("Capsule", root, new Vector2(0.17f * d, 0.3f * d), new Vector2(0f, 0.08f * d), color, buttonShape);
                AddSegment(root, new Vector2(-0.14f * d, 0.06f * d), new Vector2(-0.1f * d, -0.07f * d), th * 0.8f, color);
                AddSegment(root, new Vector2(0.14f * d, 0.06f * d), new Vector2(0.1f * d, -0.07f * d), th * 0.8f, color);
                AddSegment(root, new Vector2(-0.1f * d, -0.08f * d), new Vector2(0.1f * d, -0.08f * d), th * 0.8f, color);
                AddBar(root, new Vector2(0f, -0.14f * d), 0.1f * d, th * 0.8f, 0f, color);
                AddBar(root, new Vector2(0f, -0.2f * d), 0.18f * d, th * 0.8f, 90f, color);
                break;
            case IconKind.Pulse:
                Vector2[] p =
                {
                    new Vector2(-0.3f, 0f), new Vector2(-0.12f, 0f), new Vector2(-0.05f, 0.2f),
                    new Vector2(0.05f, -0.2f), new Vector2(0.12f, 0f), new Vector2(0.3f, 0f)
                };
                for (int i = 0; i < p.Length - 1; i++) AddSegment(root, p[i] * d, p[i + 1] * d, th, color);
                break;
            case IconKind.Gauge:
                AddRing(root, 0.58f * d, Vector2.zero, color);
                AddSegment(root, Vector2.zero, new Vector2(0.12f * d, 0.12f * d), th, color);
                AddCircle(root, 0.1f * d, Vector2.zero, color);
                break;
            case IconKind.Hand:
                AddImage("Palm", root, new Vector2(0.26f * d, 0.22f * d), new Vector2(0.01f * d, -0.1f * d), color, smallShape);
                for (int i = 0; i < 4; i++)
                    AddBar(root, new Vector2((-0.09f + i * 0.06f) * d, 0.06f * d), 0.2f * d, th, 0f, color);
                AddSegment(root, new Vector2(-0.12f * d, -0.09f * d), new Vector2(-0.21f * d, 0.01f * d), th, color);
                break;
            case IconKind.Target:
                AddRing(root, 0.5f * d, Vector2.zero, color);
                AddCircle(root, 0.13f * d, Vector2.zero, color);
                break;
        }
    }

#if UNITY_EDITOR
    // ============================================ editor-only verification fixtures
    // Used only from the ITQAN > UI Verification menu. Every fixture is visibly
    // tagged "TEST FIXTURE" and never touches saved sessions or the evaluator.

    internal void EditorGoTo(string screen, int step = 0)
    {
        switch (screen)
        {
            case "welcome":
                completionPage.SetActive(false);
                feedbackPage.SetActive(false);
                briefingPage.SetActive(false);
                welcomePage.SetActive(true);
                PlayWelcomeIntro();
                break;
            case "briefing":
                if (!briefingPage.activeSelf) ShowBriefing();
                ShowBriefingStep(step);
                break;
            case "exam":
                ShowExaminationMenu();
                break;
            case "ecg":
                if (!examinationMenuPage.activeSelf) ShowExaminationMenu();
                if (UsesV3Layout) ShowV3Ecg();
                break;
            case "more":
                if (!examinationMenuPage.activeSelf) ShowExaminationMenu();
                if (UsesV3Layout) ShowV3ExamChoices(true);
                break;
            case "end":
                ShowEndConfirmation();
                break;
            case "feedback":
                ShowFeedback();
                break;
            case "completion":
                EditorShowCompletion();
                break;
        }
    }

    internal void EditorShowCompletion()
    {
        stationCompleted = true;
        SetPreStationSceneUiActive(false);
        stationActive = false;
        AnchorPostStationCanvasInWorld();
        welcomePage.SetActive(false);
        briefingPage.SetActive(false);
        consultationHudPage.SetActive(false);
        examinationMenuPage.SetActive(false);
        endConfirmationPage.SetActive(false);
        feedbackPage.SetActive(false);
        if (v3ReasoningPage != null) v3ReasoningPage.SetActive(false);
        completionPage.SetActive(true);
        RefreshCompletionStatus();
    }

    internal void EditorEvaluationFixture(string state)
    {
        EditorShowCompletion();
        switch (state)
        {
            case "pairing": ShowPairingRequired("AB12CD34", 540d); break;
            case "expired": ShowPairingRequired("AB12CD34", 0d); break;
            case "connecting": SetFeedbackLoading(); SetEvaluationStage("connecting"); break;
            case "processing": SetFeedbackLoading(); SetEvaluationStage("processing"); break;
            case "retrying": SetFeedbackLoading(); SetEvaluationStage("retrying"); break;
            case "checking": SetFeedbackLoading(); pairingCheck = true; break;
            case "failed":
                retryAvailable = true;
                SetFeedbackError("Test fixture: the evaluator could not be reached.");
                break;
        }
        showingFixture = true;
        RefreshEvaluationStatusPage();
    }

    internal void EditorSubtitleFixture()
    {
        if (subtitleRoot == null) return;
        subtitleFixture = true;
        subtitleRoot.SetActive(true);
        subtitlePrevious.text = "<color=#" + ColorUtility.ToHtmlStringRGB(SubtitleStudent) +
                                "><b>You</b></color>   [TEST FIXTURE] Can you tell me what brought you in today?";
        subtitlePreviousGroup.alpha = 0.55f;
        ApplyCurrentSubtitle("PATIENT  ·  TEST FIXTURE", SubtitlePatient,
            "[TEST FIXTURE] Sample subtitle line used only to check layout and readability.");
        subtitleTransition = 0f;
    }
#endif
}
