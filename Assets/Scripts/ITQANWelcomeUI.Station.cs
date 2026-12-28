using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// Station lifecycle screens shared by the case and the tutorial: the loading
/// card shown until the patient is connected, the pause menu with its exit, and
/// the hooks the tutorial uses to run on the real consultation panel.
/// </summary>
public partial class ITQANWelcomeUI
{
    private const float SlowConnectionSeconds = 20f;

    // ------------------------------------------------------------- connecting

    private GameObject connectingPage;
    private RectTransform connectingSpinner;
    private TextMeshProUGUI connectingMessage;
    private GameObject connectingSkip;
    private bool connectingSkipped, stationLeft;

    private void ShowConnecting()
    {
        if (connectingPage == null)
        {
            connectingPage = AddRect("Connecting Page", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
            Transform card = AddCard("Connecting Card", connectingPage.transform, new Vector2(520f, 400f),
                Vector2.zero, WithAlpha(Surface, 0.99f)).transform;
            AddImage("Connecting Track", card, new Vector2(92f, 92f), new Vector2(0f, 110f), Sand, fullRingShape)
                .type = Image.Type.Simple;
            Image spinner = AddImage("Connecting Spinner", card, new Vector2(92f, 92f), new Vector2(0f, 110f), Accent, ringShape);
            spinner.type = Image.Type.Simple;
            connectingSpinner = spinner.rectTransform;
            AddText("Connecting Title", card, "Connecting to the patient", 30f, new Vector2(470f, 42f),
                new Vector2(0f, 26f), Ink, true);
            connectingMessage = AddText("Connecting Message", card, string.Empty, 18f, new Vector2(440f, 60f),
                new Vector2(0f, -28f), InkSoft);
            connectingMessage.textWrappingMode = TextWrappingModes.Normal;
            connectingSkip = AddButton("Start Anyway", card, "START ANYWAY", new Vector2(210f, 54f),
                new Vector2(-115f, -138f), ButtonStyle.Secondary, () => connectingSkipped = true, 16f).gameObject;
            AddButton("Leave Connecting", card, "EXIT", new Vector2(210f, 54f),
                new Vector2(115f, -138f), ButtonStyle.Secondary, ExitStation, 16f);
        }
        connectingSkipped = false;
        connectingSkip.SetActive(false);
        connectingMessage.text = practiceTutorial
            ? "This usually takes a few seconds."
            : "This usually takes a few seconds. Your time has not started yet.";
        connectingPage.transform.SetAsLastSibling();
        connectingPage.SetActive(true);
    }

    /// <summary>Keeps the loading card up until the patient can really hear the student.</summary>
    private IEnumerator WaitForPatient()
    {
        OSCESimulationFlow flow = GetComponent<OSCESimulationFlow>();
        float started = Time.unscaledTime, readySince = -1f;
        while (!connectingSkipped && !stationLeft)
        {
            connectingSpinner.Rotate(0f, 0f, -220f * Time.unscaledDeltaTime);
            float now = Time.unscaledTime;
            bool ready = flow == null || flow.PatientReady;
            if (!ready) readySince = -1f;
            else if (readySince < 0f) readySince = now;
            // Stable for a moment, and never just a flash of the card.
            if (ready && now - readySince >= 0.3f && now - started >= 1f) break;

            if (!connectingSkip.activeSelf && now - started >= SlowConnectionSeconds)
            {
                connectingSkip.SetActive(true);
                connectingMessage.text = "This is taking longer than usual. Check the headset's Wi-Fi. It will keep trying.";
            }
            if (!ready && ITQANConvaiAccess.Problem != null) connectingMessage.text = ITQANConvaiAccess.Problem;
            yield return null;
        }
        if (!stationLeft) connectingPage.SetActive(false);
    }

    /// <summary>A slimmer body for the student, so they can walk right up to the patient.</summary>
    private void LetUserStepCloser()
    {
        CharacterController body = xrOrigin != null ? xrOrigin.GetComponentInChildren<CharacterController>() : null;
        if (body != null) body.radius = Mathf.Min(body.radius, 0.1f);
    }

    // ------------------------------------------------------------ pause + exit

    private GameObject pausePage;
    private TextMeshProUGUI pauseExitLabel;
    private readonly List<GameObject> pausedPages = new List<GameObject>();
    private bool stationPaused, pausedToolsActive;

    internal bool IsPaused => stationPaused;

    internal void OpenPauseMenu()
    {
        if (stationPaused || starting || stationLeft) return;
        CloseBedsideView();
        CloseExaminationMenu();
        if (hudMic == null) ResolveHudMicrophone();
        if (hudMic != null) hudMic.SendIfListening(); // never leave the microphone open behind the menu

        stationPaused = true;
        pausedPages.Clear();
        foreach (GameObject page in new[] { consultationHudPage, endConfirmationPage, v3ReasoningPage,
                     practiceTutorial ? practiceTutorial.Panel : null })
        {
            if (page == null || !page.activeSelf) continue;
            pausedPages.Add(page);
            page.SetActive(false);
        }
        pausedToolsActive = stethoscope && stethoscope.Equipment && stethoscope.Equipment.gameObject.activeSelf;
        if (pausedToolsActive) SetExaminationToolsActive(false);

        if (pausePage == null) BuildPauseMenu();
        pausePage.transform.SetAsLastSibling();
        pausePage.SetActive(true);
        PlayPageIn(pausePage);
    }

    private void BuildPauseMenu()
    {
        pausePage = AddRect("Pause Page", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero).gameObject;
        Transform card = AddCard("Pause Card", pausePage.transform, new Vector2(440f, 360f), Vector2.zero,
            WithAlpha(Surface, 0.99f)).transform;
        AddText("Pause Title", card, "Paused", 34f, new Vector2(380f, 48f), new Vector2(0f, 122f), Ink, true);
        TextMeshProUGUI message = AddText("Pause Message", card, practiceTutorial
                ? "You can leave the tutorial and start it again at any time."
                : "The timer is stopped. If you exit now, this case will not be marked.",
            18f, new Vector2(360f, 70f), new Vector2(0f, 58f), InkSoft);
        message.textWrappingMode = TextWrappingModes.Normal;
        AddButton("Resume Button", card, "RESUME", new Vector2(300f, 62f), new Vector2(0f, -28f),
            ButtonStyle.Primary, ResumeStation, 20f);
        pauseExitLabel = AddButton("Exit Button", card, practiceTutorial ? "EXIT TUTORIAL" : "EXIT CASE",
            new Vector2(300f, 58f), new Vector2(0f, -110f), ButtonStyle.Danger, ExitStation, 18f)
            .GetComponentInChildren<TextMeshProUGUI>();
    }

    private void ResumeStation()
    {
        if (!stationPaused || stationLeft) return;
        pausePage.SetActive(false);
        if (pausedToolsActive)
        {
            // A tool remembers where it is switched on as its place, so put each one back first.
            stethoscope.Equipment.SetPositionAndRotation(stethoscopeDeskPose.position, stethoscopeDeskPose.rotation);
            if (pulseOximeter)
                pulseOximeter.transform.SetPositionAndRotation(oximeterDeskPose.position, oximeterDeskPose.rotation);
            Transform cuff = physicalExaminationController != null
                ? physicalExaminationController.BloodPressureEquipment : null;
            if (cuff) cuff.SetPositionAndRotation(bloodPressureDeskPose.position, bloodPressureDeskPose.rotation);
            SetExaminationToolsActive(true);
        }
        foreach (GameObject page in pausedPages)
            if (page != null) page.SetActive(true);
        pausedPages.Clear();
        stationPaused = false;
    }

    /// <summary>Leaves before the end. The attempt is saved as exited and is never marked.</summary>
    private void ExitStation()
    {
        if (stationLeft) return;
        stationLeft = true;
        starting = false;
        stationActive = false;
        if (pauseExitLabel != null) pauseExitLabel.text = "LEAVING...";
        if (timerRoutine != null) StopCoroutine(timerRoutine);
        if (v3ReasoningTimerRoutine != null) StopCoroutine(v3ReasoningTimerRoutine);
        timerRoutine = v3ReasoningTimerRoutine = null;

        examinationBridge?.EndStation();
        if (examinationLog?.CurrentSession != null && string.IsNullOrEmpty(examinationLog.CurrentSession.endedAtUtc))
            examinationLog.EndSession("exited_by_student");
        evaluationSessionData?.AbandonSession("exited_by_student");
        SetExaminationToolsActive(false);
        SetExaminationReadoutsSuppressed(true);
        OSCESimulationFlow flow = GetComponent<OSCESimulationFlow>();
        if (flow != null) flow.StopConversation();

        if (Application.CanStreamedLevelBeLoaded(HomeScene)) ReturnHome();
        else ExitToEmptyRoom();
    }

    // --------------------------------------------------------------- tutorial

    private Button examinationHudButton;

    internal bool PracticeBedsideOpen => bedsideViewActive;
    internal bool PracticeEcgViewed => ecgViewed;
    internal bool IsPracticeExamDone(string criterionId) =>
        examinationBridge != null && examinationBridge.IsCriterionCompleted(criterionId);

    internal Button AddPracticeButton(Transform parent, string label, Vector2 size, Vector2 position, UnityAction action) =>
        AddButton(label + " Button", parent, label, size, position, ButtonStyle.Secondary, action, 14f);

    internal void MovePracticeUserToBedside() => MoveUserTo(userStartPoint);

    /// <summary>Starts the patient exactly as a case does: loading card first, then the real panel.</summary>
    internal ConvaiMicrophoneButton StartPracticeConversation()
    {
        SetAllActive(showOnStart, true);
        onStart.Invoke();
        stationActive = true;
        if (ecg && ecg.Equipment) ecg.Equipment.gameObject.SetActive(false); // ordered from the menu, as in a case
        LetUserStepCloser();
        AnchorConsultationCanvasInWorld(userStartPoint);
        RepairTranscriptOrientation();
        ApplyConversationPanelTheme();
        AnchorConversationPanelBesideHud();
        SetConversationPanelVisible(false);
        StartCoroutine(PracticeConnectRoutine());
        return ResolveConversationPanel()?.GetComponentInChildren<ConvaiMicrophoneButton>(true);
    }

    private IEnumerator PracticeConnectRoutine()
    {
        practiceTutorial.Panel.SetActive(false);
        ShowConnecting();
        yield return WaitForPatient();
        if (stationLeft) yield break;
        examinationHudButton.interactable = false;
        endStationButton.interactable = false;
        consultationHudPage.SetActive(true);
        BeginSubtitleSession();
        SetConversationPanelVisible(true);
        PlayPageIn(consultationHudPage);
        practiceTutorial.Panel.SetActive(true);
    }

    /// <summary>Puts every tool on the table and records the practice in its own unmarked session.</summary>
    internal void EnablePracticeTools()
    {
        PlaceGeneratedBloodPressureCuff();
        SetExaminationToolsActive(true);
        AttachGrabHighlights();
        SetExaminationReadoutsSuppressed(false);
        examinationLog?.BeginSession("TUTORIAL");
        examinationBridge?.BeginStation(true);
    }

    internal void EnablePracticeExaminations() => examinationHudButton.interactable = true;

    internal void EnablePracticeEnd()
    {
        practiceEndAvailable = true;
        endStationButton.interactable = true;
    }
}
