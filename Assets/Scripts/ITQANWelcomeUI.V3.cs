using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class ITQANWelcomeUI
{
    private bool UsesV3Station => Application.isPlaying && !practiceTutorial &&
        OSCECaseProfile.ForScene(gameObject.scene.path) != null;
    // Compact dock at the student's right, clear of the patient and the subtitles.
    private Vector2 V3ConsultationDockPosition => new Vector2(340f, 10f);

    private GameObject v3ExamChoices, v3OtherChoices, v3EcgPage, v3ReasoningPage;
    private TextMeshProUGUI v3EcgStatus, v3ReasoningTimer;
    private Button orderEcg, viewEcg, retryEvaluation;
    private string ecgOrderId;
    private float ecgReadyAt, ecgOrderedAt;
    private bool ecgResultReady, ecgViewed, submittingReasoning;
    private readonly Dictionary<string, string> v3Answers = new Dictionary<string, string>();
    private readonly List<GameObject> v3QuestionPages = new List<GameObject>();
    private Coroutine v3ReasoningTimerRoutine;

    // Examination menu presentation only. Handlers, availability checks and
    // examination-log calls are unchanged from the verified V3 menu.
    private readonly Dictionary<string, GameObject> v3TileChecks = new Dictionary<string, GameObject>();
    private readonly HashSet<string> v3CompletedExams = new HashSet<string>();
    private GameObject ecgIdleState, ecgProcessingState, ecgReadyState, ecgResultState;
    private Image ecgProcessingFill;
    private static readonly Vector2 EcgNarrowSize = new Vector2(380f, 580f);
    private Vector2 EcgNarrowPosition => examinationMenuPosition + new Vector2(90f, 0f);
    private const float EcgProcessingWidth = 360f;
    private const int ExamTileColumns = 2;
    private static readonly Vector2 ExamTileSize = new Vector2(164f, 100f);


    private void BuildV3ExaminationMenu(Transform page)
    {
        v3ExamChoices = BuildV3ExamPanel(page, "Examination", "Choose an examination").gameObject;
        v3OtherChoices = BuildV3ExamPanel(page, "More examinations", "Choose an examination").gameObject;

        AddV3BedsideChoice(v3ExamChoices.transform, 0, "Radial pulse", IconKind.Pulse, null,
            BedsideExam.Guided, OSCEInstrumentId.ManualExamination, OSCEExaminationType.RadialPulse, "P03");
        AddV3BedsideChoice(v3ExamChoices.transform, 1, "Blood pressure", IconKind.Gauge, null,
            BedsideExam.BloodPressure, OSCEInstrumentId.BloodPressureMonitor, OSCEExaminationType.BloodPressure);
        AddV3BedsideChoice(v3ExamChoices.transform, 2, "Heart sounds", IconKind.Check, "Icon_Stethoscope",
            BedsideExam.Heart, OSCEInstrumentId.Stethoscope, OSCEExaminationType.CardiacAuscultation);
        AddV3BedsideChoice(v3ExamChoices.transform, 3, "Lung sounds", IconKind.Check, "Icon_Stethoscope",
            BedsideExam.Lungs, OSCEInstrumentId.Stethoscope, OSCEExaminationType.RespiratoryAuscultation);
        AddV3ExamTile(v3ExamChoices.transform, 4, "12-lead ECG", IconKind.Pulse, "Icon_ECGCart", "ecg", ShowV3Ecg);
        AddV3BedsideChoice(v3ExamChoices.transform, 5, "Pulse oximetry", IconKind.Check, "Icon_PulseOximeter",
            BedsideExam.Vitals, OSCEInstrumentId.PulseOximeter, OSCEExaminationType.PulseOximetry);
        AddV3BedsideChoice(v3ExamChoices.transform, 6, "Temperature", IconKind.Check, "Icon_Thermometer",
            BedsideExam.Temperature, OSCEInstrumentId.Thermometer, OSCEExaminationType.Temperature);
        AddV3ExamTile(v3ExamChoices.transform, 7, "More", IconKind.List, null, null,
            () => ShowV3ExamChoices(true));
        AddButton("Close", v3ExamChoices.transform, "CLOSE", new Vector2(200f, 46f),
            new Vector2(0f, -252f), ButtonStyle.Secondary, CloseExaminationMenu, 17f);

        AddV3GuidedOption(0, "Hands & capillary refill", IconKind.Hand, "P02");
        AddV3GuidedOption(1, "Carotid pulse", IconKind.Pulse, "P05");
        AddV3GuidedOption(2, "Jugular venous pressure", IconKind.Target, "P06");
        AddV3GuidedOption(3, "Apex beat", IconKind.Target, "P07");
        AddV3GuidedOption(4, "Heaves & thrills", IconKind.Hand, "P08");
        AddV3GuidedOption(5, "Ankle oedema", IconKind.Hand, "P11");
        AddButton("Back", v3OtherChoices.transform, "BACK", new Vector2(200f, 46f),
            new Vector2(0f, -252f), ButtonStyle.Secondary, () => ShowV3ExamChoices(false), 17f);

        BuildV3EcgPage(page);
        ShowV3ExamChoices(false);
    }

    private Transform BuildV3ExamPanel(Transform page, string title, string hint)
    {
        Transform root = AddRect(title + " Page", page, new Vector2(CanvasW, CanvasH), Vector2.zero);
        Transform panel = AddCard(title, root, new Vector2(380f, 580f),
            examinationMenuPosition + new Vector2(90f, 0f), WithAlpha(Surface, 0.99f)).transform;
        AddText("Heading", panel, title, 26f, new Vector2(340f, 40f), new Vector2(0f, 252f), Ink, true);
        AddText("Hint", panel, hint, 15f, new Vector2(340f, 24f), new Vector2(0f, 222f), Muted);
        return panel;
    }

    private static void SetV3ExamPanel(GameObject panel, bool visible) =>
        panel.transform.parent.gameObject.SetActive(visible);

    private static Vector2 ExamTilePosition(int index)
    {
        int column = index % ExamTileColumns;
        int row = index / ExamTileColumns;
        return new Vector2(column == 0 ? -86f : 86f, 150f - row * 106f);
    }

    private Button AddV3ExamTile(Transform parent, int index, string label, IconKind glyph,
        string iconTexture, string completionKey, Action action)
    {
        Vector2 position = ExamTilePosition(index);
        Button tile = AddButton(label + " Tile", parent, string.Empty, ExamTileSize, position,
            ButtonStyle.Secondary, () => action());
        Image surface = (Image)tile.targetGraphic;
        surface.sprite = smallShape;
        ColorBlock colors = tile.colors;
        colors.normalColor = SurfaceRaised;
        colors.highlightedColor = AccentTint;
        colors.selectedColor = SurfaceRaised;
        colors.pressedColor = AccentTintPressed;
        colors.disabledColor = Hex("#E7DED3");
        tile.colors = colors;
        AddImage(label + " Tile Border", parent, ExamTileSize + new Vector2(3f, 3f), position, Line, smallShape)
            .transform.SetSiblingIndex(tile.transform.GetSiblingIndex());

        Texture2D texture = string.IsNullOrEmpty(iconTexture)
            ? null : Resources.Load<Texture2D>("ITQANUI/" + iconTexture);
        // Every tile icon sits on the same rounded plate; the instrument images
        // share this plate colour, so their edges disappear into it.
        Image plate = AddImage("Icon Plate", tile.transform, new Vector2(62f, 62f), new Vector2(0f, 14f),
            Hex("#EFE5D8"), smallShape);
        if (texture != null)
        {
            RawImage icon = AddRect("Icon", tile.transform, new Vector2(58f, 58f), new Vector2(0f, 14f))
                .gameObject.AddComponent<RawImage>();
            icon.texture = texture;
            icon.uvRect = new Rect(0.08f, 0.08f, 0.84f, 0.84f);
            icon.raycastTarget = false;
            if (overlayImageMaterial != null) icon.material = overlayImageMaterial;
        }
        else
        {
            AddGlyph(plate.transform, 62f, Brand, glyph);
        }

        TextMeshProUGUI text = AddText("Label", tile.transform, label, 15f, new Vector2(150f, 34f),
            new Vector2(0f, -32f), Ink, true);
        text.textWrappingMode = TextWrappingModes.Normal;
        text.enableAutoSizing = true;
        text.fontSizeMin = 11f;
        text.fontSizeMax = 15f;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.lineSpacing = -12f;

        if (!string.IsNullOrEmpty(completionKey))
        {
            GameObject check = AddIconBadge("Done", tile.transform, 26f, new Vector2(62f, 32f),
                Sage, Ivory, IconKind.Check).gameObject;
            check.SetActive(v3CompletedExams.Contains(completionKey));
            v3TileChecks[completionKey] = check;
        }
        return tile;
    }

    private void ShowV3ExamChoices(bool other)
    {
        SetV3ExamPanel(v3ExamChoices, !other);
        SetV3ExamPanel(v3OtherChoices, other);
        SetV3ExamPanel(v3EcgPage, false);
        RefreshV3ExamTiles();
        PlayPageIn((other ? v3OtherChoices : v3ExamChoices).transform.parent.gameObject);
    }

    private readonly HashSet<string> v3ShownChecks = new HashSet<string>();

    private void RefreshV3ExamTiles()
    {
        if (ecgViewed) v3CompletedExams.Add("ecg");
        foreach (KeyValuePair<string, GameObject> check in v3TileChecks)
        {
            if (check.Value == null) continue;
            bool done = v3CompletedExams.Contains(check.Key);
            check.Value.SetActive(done);
            // A tick that is new since the menu was last open pops in once.
            if (done && v3ShownChecks.Add(check.Key)) PlayPop(check.Value);
        }
    }

    private void AddV3GuidedOption(int index, string label, IconKind glyph, string criterionId)
    {
        if (!OSCEExaminationRubricMap.TryGetPath(criterionId, out string instrument,
                out string type, out _)) return;
        AddV3BedsideChoice(v3OtherChoices.transform, index, label, glyph, null, BedsideExam.Guided,
            instrument, type, criterionId);
    }

    private void AddV3BedsideChoice(Transform parent, int index, string label, IconKind glyph,
        string iconTexture, BedsideExam bedside, string instrument, string type, string guidedCriterion = null)
    {
        Button button = AddV3ExamTile(parent, index, label, glyph, iconTexture,
            BedsideCompletionKey(bedside, guidedCriterion), () =>
        {
            if (!stationActive || !CanOpenBedsideView(bedside)) return;
            examinationLog?.RecordProcedureSelection(instrument, type);
            CloseExaminationMenu();
            OpenBedsideView(bedside, guidedCriterion);
        });
        bool supported = guidedCriterion != null
            ? physicalExaminationController != null && physicalExaminationController.SupportsCriterion(guidedCriterion)
            : CanOpenBedsideView(bedside);
        if (bedside == BedsideExam.Heart) supported &= cardiovascularExaminationAvailable;
        if (bedside == BedsideExam.Lungs) supported &= respiratoryExaminationAvailable;
        if (bedside == BedsideExam.Temperature) supported &= temperatureAvailable;
        button.interactable = supported;
    }

    private static string BedsideCompletionKey(BedsideExam bedside, string guidedCriterion) =>
        bedside == BedsideExam.Guided && !string.IsNullOrEmpty(guidedCriterion)
            ? "guided:" + guidedCriterion
            : bedside.ToString();

    private void BuildV3EcgPage(Transform page)
    {
        Transform root = AddRect("12-lead ECG Page", page, new Vector2(CanvasW, CanvasH), Vector2.zero);
        Transform panel = AddCard("12-lead ECG", root, EcgNarrowSize, EcgNarrowPosition,
            WithAlpha(Surface, 0.99f)).transform;
        v3EcgPage = panel.gameObject;
        AddText("Heading", panel, "12-lead ECG", 26f, new Vector2(340f, 40f), new Vector2(0f, 252f), Ink, true);

        // Not yet ordered
        ecgIdleState = AddRect("Order", panel, new Vector2(340f, 400f), new Vector2(0f, 10f)).gameObject;
        Texture2D cart = Resources.Load<Texture2D>("ITQANUI/Icon_ECGCart");
        if (cart != null)
        {
            RawImage icon = AddRect("ECG Icon", ecgIdleState.transform, new Vector2(150f, 150f),
                new Vector2(0f, 70f)).gameObject.AddComponent<RawImage>();
            icon.texture = cart;
            icon.raycastTarget = false;
            if (overlayImageMaterial != null) icon.material = overlayImageMaterial;
        }
        AddText("Order Text", ecgIdleState.transform, "Order the patient's ECG", 21f,
            new Vector2(330f, 34f), new Vector2(0f, -30f), Ink, true);
        orderEcg = AddButton("Order ECG", ecgIdleState.transform, "ORDER ECG", new Vector2(260f, 62f),
            new Vector2(0f, -110f), ButtonStyle.Primary, OrderV3Ecg, 20f);

        // Recording
        ecgProcessingState = AddRect("Processing", panel, new Vector2(340f, 400f), new Vector2(0f, 10f)).gameObject;
        AddText("Processing Title", ecgProcessingState.transform, "Recording ECG…", 24f,
            new Vector2(330f, 36f), new Vector2(0f, 40f), Ink, true);
        AddImage("Processing Track", ecgProcessingState.transform, new Vector2(EcgProcessingWidth, 10f),
            new Vector2(0f, -10f), Sand, buttonShape);
        ecgProcessingFill = AddImage("Processing Fill", ecgProcessingState.transform, new Vector2(10f, 10f),
            new Vector2(-EcgProcessingWidth * 0.5f, -10f), Accent, buttonShape);
        ecgProcessingFill.rectTransform.pivot = new Vector2(0f, 0.5f);

        // Ready to view
        ecgReadyState = AddRect("Ready", panel, new Vector2(340f, 400f), new Vector2(0f, 10f)).gameObject;
        AddIconBadge("Ready Icon", ecgReadyState.transform, 76f, new Vector2(0f, 70f), SageTint, Sage, IconKind.Check);
        AddText("Ready Title", ecgReadyState.transform, "Result ready", 26f,
            new Vector2(330f, 38f), new Vector2(0f, -5f), Ink, true);
        viewEcg = AddButton("View result", ecgReadyState.transform, "VIEW RESULT", new Vector2(260f, 62f),
            new Vector2(0f, -90f), ButtonStyle.Primary, ViewV3Ecg, 20f);

        // Result: the tracing itself is on the big ECG screen beside the bed.
        ecgResultState = AddRect("Result", panel, new Vector2(340f, 400f), new Vector2(0f, 10f)).gameObject;
        AddIconBadge("Result Icon", ecgResultState.transform, 76f, new Vector2(0f, 70f), SageTint, Sage, IconKind.Check);
        v3EcgStatus = AddText("ECG Result", ecgResultState.transform, string.Empty, 20f,
            new Vector2(320f, 110f), new Vector2(0f, -40f), Ink, true);
        v3EcgStatus.textWrappingMode = TextWrappingModes.Normal;

        AddButton("Back", panel, "BACK", new Vector2(160f, 44f), new Vector2(0f, -262f),
            ButtonStyle.Secondary, () => ShowV3ExamChoices(false), 16f);
        v3EcgPage.transform.parent.gameObject.SetActive(false);
    }

    /// <summary>Drives the big ECG screen from the order placed in the menu.</summary>
    private void UpdateEcgScreen()
    {
        if (!stationActive || ecg == null || ecg.Equipment.gameObject.activeSelf) return;
        bool ordered = !string.IsNullOrEmpty(ecgOrderId);
        ecg.ShowOrdered(ordered, ecgResultReady, ecgViewed,
            ordered ? Mathf.InverseLerp(ecgOrderedAt, ecgReadyAt, Time.realtimeSinceStartup) : 0f,
            OSCEV3Configuration.Load().station.ecgFinding);
    }

    private void ShowV3Ecg()
    {
        SetV3ExamPanel(v3ExamChoices, false);
        SetV3ExamPanel(v3OtherChoices, false);
        SetV3ExamPanel(v3EcgPage, true);
        PlayPageIn(v3EcgPage.transform.parent.gameObject);
        RefreshV3Ecg();
    }

    private void OrderV3Ecg()
    {
        if (!stationActive || !string.IsNullOrEmpty(ecgOrderId) || examinationLog == null) return;
        examinationLog.RecordProcedureSelection(OSCEInstrumentId.Ecg, OSCEExaminationType.Electrocardiogram);
        ecgOrderId = examinationLog.BeginInstrumentExamination(OSCEInstrumentId.Ecg,
            OSCEExaminationType.Electrocardiogram, "chest_and_limbs");
        if (string.IsNullOrEmpty(ecgOrderId))
        {
            v3EcgStatus.text = "The ECG order could not be recorded.";
            ecgIdleState.SetActive(false);
            ecgResultState.SetActive(true);
            return;
        }
        ecgOrderedAt = Time.realtimeSinceStartup;
        ecgReadyAt = ecgOrderedAt + 3f;
        RefreshV3Ecg();
        StartCoroutine(WaitForV3Ecg());
    }

    private IEnumerator WaitForV3Ecg()
    {
        while (stationActive && Time.realtimeSinceStartup < ecgReadyAt)
        {
            if (ecgProcessingFill != null)
            {
                float progress = Mathf.InverseLerp(ecgOrderedAt, ecgReadyAt, Time.realtimeSinceStartup);
                ecgProcessingFill.rectTransform.sizeDelta =
                    new Vector2(Mathf.Max(10f, EcgProcessingWidth * progress), 10f);
            }
            yield return null;
        }
        if (!stationActive) yield break;
        ecgResultReady = examinationLog.RecordProcedureFinding(ecgOrderId,
            OSCEV3Configuration.Load().station.ecgFinding);
        RefreshV3Ecg();
    }

    private void ViewV3Ecg()
    {
        if (!stationActive || !ecgResultReady || ecgViewed) return;
        string finding = OSCEV3Configuration.Load().station.ecgFinding;
        ecgViewed = examinationLog.CompleteInstrumentExamination(ecgOrderId, finding, true, true);
        RefreshV3Ecg();
        if (ecgViewed) CloseExaminationMenu(); // clear the view of the big screen
    }

    private void RefreshV3Ecg()
    {
        orderEcg.interactable = string.IsNullOrEmpty(ecgOrderId);
        viewEcg.interactable = ecgResultReady && !ecgViewed;
        bool ordered = !orderEcg.interactable;
        ecgIdleState.SetActive(!ordered);
        ecgProcessingState.SetActive(ordered && !ecgResultReady && !ecgViewed);
        ecgReadyState.SetActive(ecgResultReady && !ecgViewed);
        ecgResultState.SetActive(ecgViewed);
        if (ecgViewed)
        {
            v3EcgStatus.text = "The tracing is on the big ECG screen beside the bed.";
            v3CompletedExams.Add("ecg");
        }
    }

    private void BeginV3Reasoning()
    {
        var config = OSCEV3Configuration.Load();
        v3ReasoningPage = AddRect("Clinical Reasoning Page", generatedRoot,
            new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        Transform panel = AddCard("Clinical Reasoning Card", v3ReasoningPage.transform,
            new Vector2(880, 560), Vector2.zero, Surface).transform;
        AddText("Title", panel, "Clinical reasoning", 37, new Vector2(740, 52),
            new Vector2(0, 230), Ink, true);
        v3ReasoningTimer = AddText("Reasoning time", panel, "", 22, new Vector2(750, 32),
            new Vector2(0, 180), Ink);
        AddButton("Pause Reasoning", panel, "PAUSE / EXIT", new Vector2(150, 46),
            new Vector2(345, 232), ButtonStyle.Secondary, OpenPauseMenu, 13);
        for (int i = 0; i < config.station.reasoning.Length; i++)
        {
            int index = i;
            var question = config.station.reasoning[i];
            Transform row = AddRect(question.id, panel, new Vector2(800, 400), Vector2.zero);
            v3QuestionPages.Add(row.gameObject);
            AddV3Body("Question", row, question.prompt, new Vector2(740, 62), new Vector2(0, 123), 24);
            var choices = new List<Button>();
            var options = question.options.OrderBy(_ => Guid.NewGuid()).ToArray();
            for (int j = 0; j < options.Length; j++)
            {
                int optionIndex = j;
                var option = options[j];
                Button button = AddButton(option.id, row, option.label, new Vector2(755, 50),
                    new Vector2(0, 55 - j * 56), ButtonStyle.Secondary, () =>
                    {
                        v3Answers[question.id] = option.id;
                        for (int k = 0; k < choices.Count; k++) choices[k].interactable = k != optionIndex;
                    }, 18);
                var text = button.GetComponentInChildren<TextMeshProUGUI>();
                text.characterSpacing = 0;
                text.textWrappingMode = TextWrappingModes.Normal;
                text.enableAutoSizing = true;
                text.fontSizeMin = 14;
                text.fontSizeMax = 18;
                text.overflowMode = TextOverflowModes.Ellipsis;
                choices.Add(button);
            }
            if (i > 0)
                AddButton("Previous", row, "BACK", new Vector2(175, 49), new Vector2(-258, -202),
                    ButtonStyle.Secondary, () => ShowV3Question(index - 1), 18);
            if (i + 1 < config.station.reasoning.Length)
                AddButton("Next", row, "NEXT", new Vector2(175, 49), new Vector2(258, -202),
                    ButtonStyle.Primary, () => ShowV3Question(index + 1), 18);
            else
                AddButton("Submit", row, "SUBMIT", new Vector2(175, 49), new Vector2(258, -202),
                    ButtonStyle.Primary, () => SubmitV3Reasoning(false), 18);
        }
        currentV3Question = 0;
        ShowV3Question(0);
        PlayPageIn(v3ReasoningPage);
        v3ReasoningTimerRoutine = StartCoroutine(RunV3ReasoningTimer(config.rubric.reasoningSeconds));
    }

    private TextMeshProUGUI AddV3Body(string name, Transform parent, string value, Vector2 size,
        Vector2 position, float fontSize)
    {
        var label = AddText(name, parent, value, fontSize, size, position, Ink, false,
            TextAlignmentOptions.TopLeft);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.enableAutoSizing = true;
        label.fontSizeMin = fontSize * 0.72f;
        label.fontSizeMax = fontSize;
        label.overflowMode = TextOverflowModes.Ellipsis;
        return label;
    }

    private int currentV3Question;

    private void ShowV3Question(int index)
    {
        int direction = index > currentV3Question ? 1 : index < currentV3Question ? -1 : 0;
        currentV3Question = index;
        for (int i = 0; i < v3QuestionPages.Count; i++) v3QuestionPages[i].SetActive(i == index);
        // Transition only: layout, answer order, selection and timing are unchanged.
        if (index >= 0 && index < v3QuestionPages.Count) PlayPageIn(v3QuestionPages[index], direction);
    }

    private IEnumerator RunV3ReasoningTimer(int seconds)
    {
        float remaining = seconds;
        while (remaining > 0f)
        {
            v3ReasoningTimer.text = "Time left  " + FormatClock(remaining);
            yield return null;
            if (!stationPaused) remaining -= Time.unscaledDeltaTime;
        }
        v3ReasoningTimerRoutine = null;
        SubmitV3Reasoning(true);
    }

    private void SubmitV3Reasoning(bool timeout)
    {
        if (submittingReasoning) return;
        submittingReasoning = true;
        if (v3ReasoningTimerRoutine != null)
        {
            StopCoroutine(v3ReasoningTimerRoutine);
            v3ReasoningTimerRoutine = null;
        }
        var answers = v3Answers.Select(a => new OSCEReasoningAnswer
            { questionId = a.Key, optionId = a.Value }).ToList();
        if (evaluationSessionData == null || !evaluationSessionData.SubmitReasoning(answers, timeout))
        {
            v3ReasoningTimer.text = "Could not save answers. Select Submit to try again.";
            ShowV3Question(v3QuestionPages.Count - 1);
            submittingReasoning = false;
            return;
        }
        v3ReasoningPage.SetActive(false);
        completionPage.SetActive(true);
        PlayPageIn(completionPage);
        RefreshCompletionStatus();
        onStationCompleted?.Invoke();
    }

    internal void ShowV3Retry(bool visible)
    {
        retryAvailable = visible;
        RefreshCompletionStatus();
    }
}
