using System;
using System.Collections.Generic;
using Convai.Domain.Models;
using Convai.Runtime.Components;
using Convai.Runtime.Facades;
using Convai.Runtime.Room;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using Site = StethoscopeContactSensor.Site;

[DisallowMultipleComponent]
public sealed class ITQANTutorialController : MonoBehaviour
{
    public enum Step 
    {
        Movement, PatientConversation, GrabTool, UseTool, BloodPressure, PressExam, Ecg, EndSession, Completed
    }
    public Step CurrentStep { get; private set; }

    private static readonly string[] Titles =
    {
        "Walk to the bed", "Talk to the patient", "Pick up the stethoscope", "Listen to the heart and lungs",
        "Measure the blood pressure", "Feel the pulse", "Order an ECG", "Finish the consultation"
    };

    private static readonly string[] Instructions =
    {
        "Use your left thumbstick to move toward the patient's bedside. To teleport, push the right thumbstick forward, aim at the floor, then release.",
        "Tap the microphone on the panel with the trigger and ask, \"How are you feeling today?\" Tap again to send, or just stop talking and it sends by itself.",
        "Point at the stethoscope on the bedside table and hold the grip button. Every tool goes back to the table when you let go.",
        "Bring the chest piece to the highlighted ring. It stays on his chest by itself while you listen. Pick it up again to move to the next ring.",
        "Put the stethoscope down. Pick up the cuff from the table and hold it on the blue ring on his left arm until the reading appears.",
        "Press EXAMINATION on the panel and choose Radial pulse. Point at the blue dot and hold the trigger until the bar is full.",
        "Press BACK TO CONSULTATION, then EXAMINATION and 12-lead ECG. Press ORDER ECG, wait, then press VIEW RESULT.",
        "Press FINISH CONSULTATION on the panel, then FINISH. In a real case, short diagnosis questions come next."
    };

    private const float DestinationRadius = 0.95f;
    private const float MinimumTravel = 0.65f;

    private ITQANWelcomeUI welcome;
    private OSCESimulationFlow simulation;
    private XROrigin origin;
    private Transform destination;
    private StethoscopeContactSensor sensor;
    private XRGrabInteractable grab;
    private ContinuousMoveProvider move;
    private TeleportationProvider teleport;
    private ConvaiMicrophoneButton microphone;
    private ConvaiPushToTalkController pushToTalk;
    private ConvaiCharacter patient;
    private ConvaiTranscripts transcripts;
    private readonly HashSet<string> priorTurnIds = new();
    private TranscriptTurn playerTurn;
    private TranscriptTurn patientTurn;
    private string responseId;
    private string characterSession;
    private DateTime recordingStartedAt;
    private float exchangeDeadline;
    private bool recordingSent;
    private float lastSpeechTime;
    private string retryMessage;
    private bool initialized;
    private bool leaving;
    private bool movingSample;
    private Vector3 lastOrigin;
    private Quaternion lastOriginRotation;
    private Vector3 movementStart;
    private bool reachedDestination;
    private int sitesCompleted;
    private bool siteConfirmed;
    private float nextSiteTime;
    private float stepDoneAt = -1f;
    private Button skipButton;
    private RectTransform panelRect;

    internal GameObject Panel => panel;

    private GameObject panel;
    private TextMeshProUGUI progress;
    private TextMeshProUGUI title;
    private TextMeshProUGUI instruction;
    private TextMeshProUGUI status;
    private TextMeshProUGUI success;
    private readonly Image[] progressMarks = new Image[8];
    private LineRenderer destinationRing;
    private Material destinationMaterial;
    private OSCEExaminationMarker targetMarker;

    internal void Begin(ITQANWelcomeUI owner, RectTransform root, XROrigin rig, Transform bedside,
        StethoscopeContactSensor stethoscope, TMP_FontAsset font)
    {
        welcome = owner;
        simulation = GetComponent<OSCESimulationFlow>();
        origin = rig;
        destination = bedside;
        sensor = stethoscope;
        patient = simulation ? simulation.character : null;
        grab = sensor ? sensor.GetComponentInParent<XRGrabInteractable>(true) : null;
        move = origin ? origin.GetComponentInChildren<ContinuousMoveProvider>(true) : null;
        teleport = origin ? origin.GetComponentInChildren<TeleportationProvider>(true) : null;

        BuildPanel(root, font);
        if (!origin || !origin.Camera || !destination || !sensor || !grab || !patient || !move || !teleport)
        {
            title.text = "Tutorial unavailable";
            status.text = "The room setup is incomplete.";
            Debug.LogError("ITQAN tutorial requires the room XR rig, locomotion providers, bedside target, patient and stethoscope.", this);
            return;
        }

        // Subscribe after scene placement. Measure only frames where a move or teleport
        // provider actually queued a transformation, using the rig root as the baseline.
        movementStart = origin.transform.position;
        SetLocomotionListeners(move, true);
        SetLocomotionListeners(teleport, true);
        targetMarker = new OSCEExaminationMarker(transform);
        CreateDestinationRing();
        initialized = true;
        PresentStep(Step.Movement, "", "Waiting for you at the floor ring by the bedside.");
    }

    private void SetLocomotionListeners(LocomotionProvider provider, bool listen)
    {
        if (!provider) return;
        if (listen)
        {
            provider.beforeStepLocomotion += BeforeLocomotion;
            provider.afterStepLocomotion += AfterLocomotion;
        }
        else
        {
            provider.beforeStepLocomotion -= BeforeLocomotion;
            provider.afterStepLocomotion -= AfterLocomotion;
        }
    }

    private void BeforeLocomotion(LocomotionProvider provider)
    {
        if (CurrentStep != Step.Movement) return;
        lastOrigin = origin.transform.position;
        lastOriginRotation = origin.transform.rotation;
        movingSample = true;
    }

    private void AfterLocomotion(LocomotionProvider provider)
    {
        if (CurrentStep != Step.Movement || !movingSample) return;

        // A simultaneous snap turn can translate the rig around the head pivot.
        // Sample continuous movement again after that turn has settled.
        if (provider == move && Quaternion.Angle(lastOriginRotation, origin.transform.rotation) > 0.01f)
            return;
        movingSample = false;
        Vector3 position = origin.transform.position;
        if (HorizontalDistance(lastOrigin, position) < 0.001f) return;

        // XRI teleports the body (including the student's room-scale offset).
        reachedDestination = HorizontalDistance(movementStart, position) >= MinimumTravel &&
            HorizontalDistance(destination.position, origin.Camera.transform.position) <= DestinationRadius;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b) =>
        Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

    private void LateUpdate()
    {
        if (!initialized || leaving || welcome.IsPaused) return;
        PlacePanel();

        switch (CurrentStep)
        {
            case Step.Movement when reachedDestination:
                EnterConversation();
                break;
            case Step.PatientConversation:
                UpdateConversation();
                break;
            case Step.GrabTool:
                status.text = grab.isSelected
                    ? "Release the stethoscope, then grip it again."
                    : "Waiting for a controller grip.";
                if (grab.isSelected)
                    targetMarker.Hide();
                else
                    targetMarker.Show(grab.attachTransform.position + Vector3.up * 0.055f, 0.095f, false);
                break;
            case Step.UseTool:
                UpdateExamination();
                break;
            case Step.BloodPressure:
                UpdateTask(welcome.IsPracticeExamDone("P04"), "Waiting for a blood pressure reading.",
                    "Blood pressure measured", EnterPressExam);
                break;
            case Step.PressExam:
                UpdateTask(welcome.IsPracticeExamDone("P03"), welcome.PracticeBedsideOpen
                        ? "Hold the trigger on the blue dot." : "Waiting for you to choose Radial pulse.",
                    "Pulse checked", EnterEcg);
                break;
            case Step.Ecg:
                UpdateTask(welcome.PracticeEcgViewed, welcome.PracticeBedsideOpen
                        ? "Press BACK TO CONSULTATION first." : "Waiting for you to view the ECG result.",
                    "ECG viewed", EnterFinish);
                break;
        }
    }

    /// <summary>Waits for the real examination to report completion, then leaves time to read the result.</summary>
    private void UpdateTask(bool done, string waiting, string doneMessage, Action next)
    {
        if (!done)
        {
            status.text = waiting;
            return;
        }
        if (stepDoneAt < 0f)
        {
            stepDoneAt = Time.unscaledTime;
            success.text = doneMessage;
            status.text = string.Empty;
        }
        else if (Time.unscaledTime - stepDoneAt >= 3.5f)
            next();
    }

    private void EnterGrabTool(string verified)
    {
        DetachConversation();
        welcome.EnablePracticeTools();
        grab.selectEntered.AddListener(OnGrabbed);
        PresentStep(Step.GrabTool, verified, "Waiting for a controller grip.");
    }

    private void EnterUseTool(string verified)
    {
        grab.selectEntered.RemoveListener(OnGrabbed);
        sensor.SiteCompleted += OnSiteCompleted;
        PresentStep(Step.UseTool, verified, "Start with the heart.");
        sensor.BeginPracticeSite(Site.Heart);
    }

    private void EnterBloodPressure(string verified)
    {
        sensor.SiteCompleted -= OnSiteCompleted;
        sensor.EndPractice();
        targetMarker.Hide();
        PresentStep(Step.BloodPressure, verified, "Waiting for a blood pressure reading.");
    }

    private void EnterPressExam()
    {
        welcome.EnablePracticeExaminations();
        PresentStep(Step.PressExam, success.text, "Waiting for you to choose Radial pulse.");
    }

    private void EnterEcg() => PresentStep(Step.Ecg, success.text, "Waiting for you to view the ECG result.");

    private void EnterFinish()
    {
        welcome.EnablePracticeEnd();
        PresentStep(Step.EndSession, success.text, "Waiting for you to press FINISH CONSULTATION.");
    }

    /// <summary>For anyone who already knows a step, or is stuck on it.</summary>
    private void SkipStep()
    {
        if (!initialized || leaving) return;
        success.text = string.Empty;
        switch (CurrentStep)
        {
            case Step.Movement:
                welcome.MovePracticeUserToBedside();
                EnterConversation();
                break;
            case Step.PatientConversation: EnterGrabTool(string.Empty); break;
            case Step.GrabTool: EnterUseTool(string.Empty); break;
            case Step.UseTool: EnterBloodPressure(string.Empty); break;
            case Step.BloodPressure: EnterPressExam(); break;
            case Step.PressExam: EnterEcg(); break;
            case Step.Ecg: EnterFinish(); break;
        }
    }

    /// <summary>Between the menu and the panel in the consultation; under the exam card at the bedside.</summary>
    private void PlacePanel()
    {
        panelRect.anchoredPosition = CurrentStep == Step.Movement ? new Vector2(0f, 60f)
            : welcome.PracticeBedsideOpen ? new Vector2(-300f, -222f)
            : new Vector2(34f, 305f);
    }

    private void EnterConversation()
    {
        SetLocomotionListeners(move, false);
        SetLocomotionListeners(teleport, false);
        if (destinationRing) destinationRing.enabled = false;
        PresentStep(Step.PatientConversation, "Bedside reached", "Connecting to the patient...");
        microphone = welcome.StartPracticeConversation();
        if (!microphone) return;
        pushToTalk = microphone.PushToTalk;
        microphone.RecordingStarted += OnRecordingStarted;
        microphone.RecordingSent += OnRecordingSent;
        if (pushToTalk) pushToTalk.CommitCompleted += OnCaptureCommitted;
        patient.OnSpeechStarted += OnPatientSpeech;
        patient.OnSpeechStopped += OnPatientSpeech;
        RefreshTranscriptSource();
    }

    private void RefreshTranscriptSource()
    {
        ConvaiManager manager = ConvaiManager.ActiveManager;
        ConvaiTranscripts current = null;
        if (manager) manager.TryGetTranscripts(out current);
        string session = patient.CharacterSessionId;
        if (ReferenceEquals(transcripts, current) && characterSession == session) return;

        bool interrupted = exchangeDeadline > 0f;
        DetachTranscript();
        transcripts = current;
        characterSession = session;
        ResetExchange(interrupted ? "Connection changed. Please ask your question again." : null);
        if (transcripts != null) transcripts.TurnCommitted += OnTurnCommitted;
    }

    private void OnRecordingStarted(DateTime startedAt)
    {
        RefreshTranscriptSource();
        ResetExchange(null);
        if (transcripts != null)
            foreach (TranscriptTurn turn in transcripts.CurrentTimeline.CommittedTurns)
                priorTurnIds.Add(turn.Id);

        recordingStartedAt = startedAt;
        exchangeDeadline = Time.unscaledTime + 35f;
    }

    private void OnRecordingSent()
    {
        if (exchangeDeadline <= 0f) return;
        recordingSent = true;
        exchangeDeadline = Time.unscaledTime + 35f;
    }

    private void OnCaptureCommitted(PttCommitResult result)
    {
        if (CurrentStep != Step.PatientConversation || exchangeDeadline <= 0f) return;

        if (result.Status != PttCommitStatus.Committed)
        {
            ResetExchange(result.Status == PttCommitStatus.Empty
                ? "No speech was detected. Tap the microphone and try again."
                : "The question could not be sent. Try again when the microphone is ready.");
            return;
        }

        responseId = result.ResponseId;
        if (patientTurn != null && !MatchesResponse(patientTurn))
            patientTurn = null;
    }

    private void OnTurnCommitted(TranscriptTurn turn)
    {
        if (CurrentStep != Step.PatientConversation || exchangeDeadline <= 0f ||
            !patient.IsSessionConnected || characterSession != patient.CharacterSessionId ||
            turn == null || turn.Speaker == null || priorTurnIds.Contains(turn.Id) ||
            turn.WasInterrupted || string.IsNullOrWhiteSpace(turn.DisplayText) ||
            turn.StartedAtUtc < recordingStartedAt)
            return;

        if (turn.Speaker.Type == TranscriptSpeakerType.Player &&
            turn.PrimaryTextSource != TranscriptTextSource.TypedText)
        {
            playerTurn = turn;
            patientTurn = null;
        }
        else if (playerTurn != null && turn.Speaker.Type == TranscriptSpeakerType.Character &&
            string.Equals(turn.Speaker.Id, patient.CharacterId, StringComparison.OrdinalIgnoreCase) &&
            turn.StartedAtUtc >= playerTurn.StartedAtUtc && MatchesResponse(turn))
        {
            patientTurn = turn;
            lastSpeechTime = Time.unscaledTime;
        }
    }

    private bool MatchesResponse(TranscriptTurn turn) =>
        string.IsNullOrEmpty(responseId) || string.IsNullOrEmpty(turn.ResponseId) || responseId == turn.ResponseId;

    private void OnPatientSpeech() => lastSpeechTime = Time.unscaledTime;

    private void UpdateConversation()
    {
        RefreshTranscriptSource();
        if (!patient.IsSessionConnected && exchangeDeadline > 0f)
            ResetExchange("Connection interrupted. Please ask your question again.");

        if (patient.IsSpeaking)
            lastSpeechTime = Time.unscaledTime;

        if (recordingSent && patientTurn != null && !patient.IsSpeaking &&
            !(pushToTalk && pushToTalk.IsAwaitingTurnCompletion) &&
            Time.unscaledTime - lastSpeechTime >= 1.5f)
        {
            EnterGrabTool("Conversation complete");
            return;
        }

        if (exchangeDeadline > 0f && Time.unscaledTime >= exchangeDeadline &&
            patientTurn == null && microphone &&
            microphone.Status != ConvaiMicrophoneButton.ConversationStatus.Listening)
            ResetExchange("No complete exchange yet. Tap the microphone to try again.");

        status.text = ConversationStatusText();
    }

    private string ConversationStatusText()
    {
        if (!microphone || !pushToTalk || !pushToTalk.isActiveAndEnabled)
            return "Microphone unavailable.";
        if (!patient.IsSessionConnected || transcripts == null)
            return ITQANConvaiAccess.Configured
                ? ITQANConvaiAccess.Problem ?? "Waiting for the patient to connect. Check your network if it stays here."
                : "Convai is unavailable. Configure the local Convai settings before practicing.";
        if (patient.IsSpeaking || patientTurn != null)
            return "Listen to the patient finish speaking.";

        return microphone.Status switch
        {
            ConvaiMicrophoneButton.ConversationStatus.Listening => "Listening. Tap again to send, or just stop talking.",
            ConvaiMicrophoneButton.ConversationStatus.Sending => "Sending your question...",
            ConvaiMicrophoneButton.ConversationStatus.Processing => "Waiting for the patient to reply...",
            ConvaiMicrophoneButton.ConversationStatus.Connected => retryMessage ?? "Ready. Tap the microphone to speak.",
            _ => retryMessage ?? "Waiting for the patient to be ready."
        };
    }

    private void ResetExchange(string feedback)
    {
        playerTurn = null;
        patientTurn = null;
        responseId = null;
        exchangeDeadline = 0f;
        recordingSent = false;
        priorTurnIds.Clear();
        retryMessage = feedback;
    }

    private void DetachTranscript()
    {
        if (transcripts != null) transcripts.TurnCommitted -= OnTurnCommitted;
        transcripts = null;
    }

    private void DetachConversation()
    {
        DetachTranscript();
        if (microphone)
        {
            microphone.RecordingStarted -= OnRecordingStarted;
            microphone.RecordingSent -= OnRecordingSent;
        }
        if (pushToTalk) pushToTalk.CommitCompleted -= OnCaptureCommitted;
        if (patient)
        {
            patient.OnSpeechStarted -= OnPatientSpeech;
            patient.OnSpeechStopped -= OnPatientSpeech;
        }
        ResetExchange(null);
    }

    private bool IsStudentController(IXRSelectInteractor interactor) =>
        interactor is XRBaseInputInteractor controller &&
        controller.transform.IsChildOf(origin.transform) &&
        controller.handedness != InteractorHandedness.None;

    private void OnGrabbed(SelectEnterEventArgs args)
    {
        if (CurrentStep != Step.GrabTool || !IsStudentController(args.interactorObject)) return;

        EnterUseTool("Stethoscope picked up");
    }

    private void OnSiteCompleted(Site site)
    {
        if (CurrentStep != Step.UseTool || siteConfirmed || (int)site != sitesCompleted) return;
        if (!sensor.IsResting && (!grab.isSelected || !IsStudentController(grab.firstInteractorSelecting)))
        {
            sensor.BeginPracticeSite(site);
            return;
        }

        ++sitesCompleted;
        siteConfirmed = true;
        nextSiteTime = Time.unscaledTime + 0.55f;
        success.text = sitesCompleted switch
        {
            1 => "Heart confirmed",
            2 => "Left lung confirmed",
            _ => "All examination sites confirmed"
        };
    }

    private void UpdateExamination()
    {
        status.text = $"Heart {SiteStatus(0)}  |  Left lung {SiteStatus(1)}  |  Right lung {SiteStatus(2)}";

        if (siteConfirmed)
        {
            if (Time.unscaledTime < nextSiteTime) return;
            if (sitesCompleted == 3)
            {
                EnterBloodPressure("Heart and lungs checked");
                return;
            }

            siteConfirmed = false;
            sensor.BeginPracticeSite((Site)sitesCompleted);
        }

        BoxCollider zone = sensor.GetSiteCollider((Site)sitesCompleted);
        Vector3 center = zone.center + Vector3.forward * (zone.size.z * 0.5f + 0.012f);
        targetMarker.Show(zone.transform.TransformPoint(center), 0.055f, false);

        if (!grab.isSelected)
            status.text += "\nPick up the stethoscope and move it to the ring.";
    }

    private string SiteStatus(int index) => sitesCompleted > index ? "OK" : sitesCompleted == index ? "NEXT" : "-";

    internal void ConfirmEnd()
    {
        if (CurrentStep != Step.EndSession || leaving) return;

        CurrentStep = Step.Completed;
        panel.SetActive(false);
        welcome.ShowTutorialCompleted();
    }

    internal void PrepareToLeave()
    {
        if (leaving) return;
        leaving = true;
        DetachConversation();
        if (simulation && simulation.ConversationOpen) simulation.StopConversation();
    }

    private void OnDisable()
    {
        PrepareToLeave();
        SetLocomotionListeners(move, false);
        SetLocomotionListeners(teleport, false);
        if (grab) grab.selectEntered.RemoveListener(OnGrabbed);
        if (sensor) sensor.SiteCompleted -= OnSiteCompleted;
        targetMarker?.Dispose();
        if (destinationRing) Destroy(destinationRing.gameObject);
        if (destinationMaterial) Destroy(destinationMaterial);
    }

    private void PresentStep(Step step, string verified, string waiting)
    {
        CurrentStep = step;
        stepDoneAt = -1f;
        skipButton.interactable = step != Step.EndSession;
        int index = (int)step;
        progress.text = $"STEP {index + 1} OF {Titles.Length}";
        title.text = Titles[index];
        instruction.text = Instructions[index];
        success.text = verified;
        status.text = waiting;
        for (int i = 0; i < progressMarks.Length; i++)
            progressMarks[i].color = i < index ? ITQANUiKit.Sage : i == index ? ITQANUiKit.Accent : ITQANUiKit.Line;
    }

    private void BuildPanel(Transform root, TMP_FontAsset font)
    {
        // Each text block has its own band, so long instructions shrink instead of overlapping.
        panel = ITQANUiKit.NewUiObject("ITQAN Practice Tutorial", root, new Vector2(380, 296), new Vector2(0, 60));
        panelRect = (RectTransform)panel.transform;
        Transform view = panel.transform;
        ITQANUiKit.CardPanel("Instruction Card", view, new Vector2(380, 296), Vector2.zero, ITQANUiKit.Surface);
        progress = Label("", "Progress Label", 13, 127, 20, ITQANUiKit.InkSoft, true);
        title = Label("", "Step Title", 23, 102, 32, ITQANUiKit.Ink, true);
        title.enableAutoSizing = true;
        title.fontSizeMin = 17;
        title.fontSizeMax = 23;
        instruction = Label("", "Instructions", 17, 26, 92, ITQANUiKit.Ink, false);
        instruction.alignment = TextAlignmentOptions.Top;
        instruction.enableAutoSizing = true;
        instruction.fontSizeMin = 13;
        instruction.fontSizeMax = 17;
        status = Label("", "Waiting Status", 14, -41, 36, ITQANUiKit.InkSoft, false);
        status.enableAutoSizing = true;
        status.fontSizeMin = 11;
        status.fontSizeMax = 14;
        success = Label("", "Success Feedback", 15, -72, 22, ITQANUiKit.Sage, true);

        for (int i = 0; i < progressMarks.Length; i++)
            progressMarks[i] = ITQANUiKit.Panel("Step Progress", view, new Vector2(34, 4),
                new Vector2((i - (progressMarks.Length - 1) * 0.5f) * 40, 80), ITQANUiKit.Line, ITQANUiKit.Chip);
        skipButton = welcome.AddPracticeButton(view, "SKIP STEP", new Vector2(160, 44), new Vector2(-87, -113), SkipStep);
        welcome.AddPracticeButton(view, "PAUSE / EXIT", new Vector2(160, 44), new Vector2(87, -113), welcome.OpenPauseMenu);

        TextMeshProUGUI Label(string text, string name, float size, float y, float height, Color color, bool bold) =>
            ITQANUiKit.Text(name, view, text, font, size, color, new Vector2(0, y), new Vector2(336, height),
                TextAlignmentOptions.Center, bold ? FontStyles.Bold : FontStyles.Normal);
    }

    private void CreateDestinationRing()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader) return;

        var obj = new GameObject("Tutorial Bedside Destination");
        obj.transform.SetParent(destination, false);
        destinationRing = obj.AddComponent<LineRenderer>();
        destinationMaterial = new Material(shader);
        destinationRing.sharedMaterial = destinationMaterial;
        destinationRing.useWorldSpace = false;
        destinationRing.loop = true;
        destinationRing.startWidth = destinationRing.endWidth = 0.025f;
        destinationRing.startColor = destinationRing.endColor = ITQANUiKit.Accent;
        destinationRing.positionCount = 48;
        for (int i = 0; i < destinationRing.positionCount; i++)
        {
            float angle = 2f * Mathf.PI * i / destinationRing.positionCount;
            destinationRing.SetPosition(i, new Vector3(Mathf.Cos(angle) * DestinationRadius,
                0.028f, Mathf.Sin(angle) * DestinationRadius));
        }
    }
}
