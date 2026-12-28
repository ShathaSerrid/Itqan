using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Runtime owner for the rubric physical-examination interactions that are not
/// supplied by a teammate instrument. It creates a lightweight BP cuff and
/// anatomical targets, but sends every lifecycle event through
/// OSCEExaminationRuntimeBridge so UI selection and grabbing cannot earn credit.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OSCEExaminationLog), typeof(OSCEExaminationRuntimeBridge))]
public sealed class OSCEPhysicalExaminationController : MonoBehaviour
{
    public static string BloodPressureFinding =>
        "Blood pressure " + OSCEPatientVitals.BloodPressure +
        " mmHg, measured on the left upper arm with valid cuff placement and technique.";

    private const float BloodPressurePlacementRadius = 0.12f;
    private const float BloodPressureMeasurementSeconds = 2f;
    private const float IncorrectPlacementSeconds = 1f;

    private enum TargetKind
    {
        WholePatient,
        RightHand,
        LeftHand,
        RightWrist,
        RightCarotid,
        RightJvp,
        Apex,
        PrecordiumUpper,
        PrecordiumLower,
        LeftAnkle,
        RightAnkle
    }

    private sealed class Checkpoint
    {
        public readonly TargetKind target;
        public readonly string instruction;
        public readonly float holdSeconds;

        public Checkpoint(TargetKind target, string instruction, float holdSeconds)
        {
            this.target = target;
            this.instruction = instruction;
            this.holdSeconds = holdSeconds;
        }
    }

    private sealed class ExamDefinition
    {
        public readonly string criterionId;
        public readonly string title;
        public readonly string finding;
        public readonly Checkpoint[] checkpoints;

        public ExamDefinition(
            string criterionId, string title, string finding,
            params Checkpoint[] checkpoints)
        {
            this.criterionId = criterionId;
            this.title = title;
            this.finding = OSCECaseProfile.Finding(criterionId, finding);
            this.checkpoints = checkpoints;
        }
    }

    // Built for the open patient, and built again when another case opens.
    private static ExamDefinition[] guidedDefinitions;
    private static OSCECaseProfile guidedDefinitionsCase;
    private static ExamDefinition[] GuidedDefinitions
    {
        get
        {
            OSCECaseProfile current = OSCECaseProfile.Current;
            if (guidedDefinitions == null || guidedDefinitionsCase != current)
            {
                guidedDefinitions = BuildGuidedDefinitions();
                guidedDefinitionsCase = current;
            }
            return guidedDefinitions;
        }
    }

    private static ExamDefinition[] BuildGuidedDefinitions() => new[]
    {
        new ExamDefinition(
            "P01", "General inspection",
            "Patient is comfortable at rest with no pallor, cyanosis or respiratory distress.",
            new Checkpoint(TargetKind.WholePatient,
                "Look at the patient", 1f)),
        new ExamDefinition(
            "P02", "Hands and capillary refill",
            "Hands are warm with no peripheral stigmata; capillary refill is less than 2 seconds.",
            new Checkpoint(TargetKind.RightHand,
                "Look at the right hand", 1f),
            new Checkpoint(TargetKind.LeftHand,
                "Press the left fingernail", 2f)),
        new ExamDefinition(
            "P03", "Radial pulse",
            "Radial pulse is " + OSCEPatientVitals.HeartRateBpm +
            " beats per minute, regular and of normal volume.",
            new Checkpoint(TargetKind.RightWrist,
                "Feel the pulse at the right wrist", 2f)),
        new ExamDefinition(
            "P05", "Carotid pulse",
            "Right carotid pulse has normal volume and character, assessed one side at a time.",
            new Checkpoint(TargetKind.RightCarotid,
                "Feel the pulse on the right side of the neck", 1.5f)),
        new ExamDefinition(
            "P06", "Jugular venous pressure",
            "Jugular venous pressure is not elevated.",
            new Checkpoint(TargetKind.RightJvp,
                "Look at the right side of the neck", 1.5f)),
        new ExamDefinition(
            "P07", "Apex beat",
            "Apex beat is palpable in the fifth intercostal space at the mid-clavicular line and is not displaced.",
            new Checkpoint(TargetKind.Apex,
                "Feel for the apex beat", 1.5f)),
        new ExamDefinition(
            "P08", "Heaves and thrills",
            "No parasternal heave or precordial thrill is detected.",
            new Checkpoint(TargetKind.PrecordiumUpper,
                "Feel beside the breastbone for a heave", 1f),
            new Checkpoint(TargetKind.PrecordiumLower,
                "Feel over the heart for a thrill", 1f)),
        new ExamDefinition(
            "P11", "Ankle oedema",
            "No pitting ankle oedema is present bilaterally.",
            new Checkpoint(TargetKind.LeftAnkle,
                "Press the left ankle", 1f),
            new Checkpoint(TargetKind.RightAnkle,
                "Press the right ankle", 1f))
    };

    private OSCEExaminationLog examinationLog;
    private OSCEExaminationRuntimeBridge bridge;
    private GameObject bloodPressureVisualPrefab;
    private Animator patientAnimator;
    private Transform patientChest;
    private Transform leftUpperArm;
    private Transform leftLowerArm;
    private GameObject equipmentRoot;
    private Transform bloodPressureVisual;
    private XRGrabInteractable grabInteractable;
    private OSCEEquipmentDesktopGrab desktopGrab;
    private OSCEExaminationMarker targetMarker;
    private TextMeshPro measurementLabel;
    private Transform precordialAnchor;
    private GameObject guidedTarget;
    private Collider guidedCollider;
    private Renderer guidedRenderer;
    private XRSimpleInteractable guidedInteractable;
    private OSCEExaminationHint hint;
    private float hintResultUntil;
    private Vector3 hintResultPosition;
    private string hintResultTitle, hintResultText;
    private OSCECuffRest cuffRest;
    private bool cuffTakenFromTable;
    private bool guidedHeadsetHold;
    private XRNode? guidedHoldHand;      // null while held with the grip / pinch
    private float guidedLastHovered;
    private bool leftTriggerWasDown, rightTriggerWasDown;
    private ExamDefinition currentDefinition;
    private int currentDefinitionIndex = -1;
    private bool singleGuidedProcedure;
    private int currentCheckpointIndex;
    private bool guidedTargetHeld;
    private bool guidedCheckpointCommitted;
    private bool desktopGuidedHold;
    private float guidedHoldSeconds;
    private string guidedRecordId;
    private bool bloodPressureActive;
    private bool bloodPressureCompleted;
    private bool attemptActive;
    private bool incorrectPlacementRecorded;
    private float alignedSeconds;
    private float incorrectSeconds;

    public event Action<string> InstructionChanged;

    public string BedsideStatus { get; private set; } = "Ready";
    public float BedsideProgress { get; private set; }
    public bool BedsideCompleted { get; private set; }

    public Transform PatientTarget => patientChest != null
        ? patientChest
        : patientAnimator != null ? patientAnimator.transform : null;
    public Transform BloodPressureEquipment => equipmentRoot != null
        ? equipmentRoot.transform
        : null;

    public static OSCEPhysicalExaminationController Attach(
        OSCEExaminationLog log,
        OSCEExaminationRuntimeBridge runtimeBridge,
        GameObject cuffVisualPrefab = null)
    {
        if (log == null || runtimeBridge == null)
            return null;

        OSCEPhysicalExaminationController controller =
            log.GetComponent<OSCEPhysicalExaminationController>();
        if (controller == null)
            controller = log.gameObject.AddComponent<OSCEPhysicalExaminationController>();
        controller.examinationLog = log;
        controller.bridge = runtimeBridge;
        controller.bloodPressureVisualPrefab = cuffVisualPrefab;
        controller.InitializeSceneObjects();
        return controller;
    }

    public bool SupportsCriterion(string criterionId)
    {
        if (criterionId == "P04")
            return leftUpperArm != null && equipmentRoot != null;
        foreach (ExamDefinition definition in GuidedDefinitions)
            if (definition.criterionId == criterionId)
                return patientAnimator != null && patientAnimator.isHuman &&
                       guidedTarget != null;
        return false;
    }

    public bool BeginGuidedExamination(string criterionId = null)
    {
        if (examinationLog?.CurrentSession == null || patientAnimator == null ||
            guidedTarget == null)
            return false;

        CancelActiveExamination(
            "The previous physical-examination attempt was interrupted before completion.");
        singleGuidedProcedure = criterionId != null;
        currentDefinitionIndex = singleGuidedProcedure
            ? Array.FindIndex(GuidedDefinitions, exam => exam.criterionId == criterionId)
            : 0;
        if (currentDefinitionIndex < 0) return false;
        currentCheckpointIndex = 0;
        BedsideCompleted = false;
        BedsideProgress = 0f;
        ExamDefinition chosen = GuidedDefinitions[currentDefinitionIndex];
        if (singleGuidedProcedure && bridge != null && bridge.IsCriterionCompleted(chosen.criterionId))
        {
            // Already examined: show the finding again instead of a target that cannot respond.
            BedsideStatus = "COMPLETED — " + chosen.criterionId + " " + chosen.title;
            BedsideProgress = 1f;
            BedsideCompleted = true;
            InstructionChanged?.Invoke(chosen.title + " completed. Finding: " + chosen.finding);
            return true;
        }
        ShowCurrentGuidedTarget();
        return true;
    }

    public bool BeginBloodPressureExamination()
    {
        if (!SupportsCriterion("P04") || examinationLog?.CurrentSession == null)
            return false;

        if (bridge != null && bridge.IsCriterionCompleted("P04"))
        {
            CancelActiveExamination();
            bloodPressureCompleted = true;
            BedsideStatus = "COMPLETED — P04 blood pressure: " + OSCEPatientVitals.BloodPressure + " mmHg";
            BedsideProgress = 1f;
            BedsideCompleted = true;
            equipmentRoot.SetActive(true);
            return true;
        }

        CancelActiveExamination(
            "The previous blood-pressure attempt ended before a valid measurement was acquired.");
        cuffTakenFromTable = false;
        bloodPressureActive = true;
        bloodPressureCompleted = false;
        attemptActive = false;
        incorrectPlacementRecorded = false;
        alignedSeconds = 0f;
        incorrectSeconds = 0f;
        BedsideStatus = "P04 Blood pressure: place cuff on left upper arm";
        BedsideProgress = 0f;
        BedsideCompleted = false;
        equipmentRoot.SetActive(true);
        if (bloodPressureVisual != null)
            bloodPressureVisual.gameObject.SetActive(true);
        if (measurementLabel != null)
        {
            measurementLabel.text = "BP\n--/--";
            measurementLabel.color = new Color32(0x3B, 0x2A, 0x20, 0xFF);
        }
        InstructionChanged?.Invoke(
            "Grip the blood-pressure cuff, place it on the highlighted left upper arm, and hold it steady for 2 seconds.");
        return true;
    }

    /// <summary>Picking the cuff up from the table starts the measurement, with no menu needed.</summary>
    private void OnCuffGrabbed()
    {
        if (bloodPressureActive || bloodPressureCompleted || currentDefinition != null ||
            !BeginBloodPressureExamination())
            return;
        cuffTakenFromTable = true;
    }

    private void OnCuffReleased()
    {
        if (!cuffTakenFromTable) return;
        cuffTakenFromTable = false;
        if (!bloodPressureCompleted)
            CancelActiveExamination("The cuff was put down before a stable measurement was acquired.");
    }

    /// <summary>Rests the cuff on a surface, whatever the size or pivot of its model.</summary>
    public void PlaceCuffOnSurface(Vector3 surfacePoint, Quaternion rotation)
    {
        if (equipmentRoot == null) return;
        bool wasActive = equipmentRoot.activeSelf;
        bool visualWasActive = bloodPressureVisual != null && bloodPressureVisual.gameObject.activeSelf;
        equipmentRoot.SetActive(true);
        equipmentRoot.transform.SetPositionAndRotation(surfacePoint, rotation);
        Transform shown = equipmentRoot.transform;
        if (bloodPressureVisual != null)
        {
            bloodPressureVisual.gameObject.SetActive(true);
            UpdateBloodPressureVisual();
            shown = bloodPressureVisual;
        }

        bool found = false;
        Bounds bounds = default;
        foreach (Renderer part in shown.GetComponentsInChildren<Renderer>())
        {
            if (part is LineRenderer || part.GetComponent<TMP_Text>() != null) continue;
            if (!found) { bounds = part.bounds; found = true; }
            else bounds.Encapsulate(part.bounds);
        }
        if (found)
            equipmentRoot.transform.position += new Vector3(
                surfacePoint.x - bounds.center.x,
                surfacePoint.y + 0.002f - bounds.min.y,
                surfacePoint.z - bounds.center.z);
        UpdateBloodPressureVisual();
        OSCEReturnToHome returnHome = equipmentRoot.GetComponent<OSCEReturnToHome>();
        if (returnHome != null) returnHome.SetHomeToCurrent();
        equipmentRoot.SetActive(wasActive);
        if (bloodPressureVisual != null) bloodPressureVisual.gameObject.SetActive(visualWasActive);
    }

    public void CancelActiveExamination(string reason = null)
    {
        if (attemptActive)
            bridge?.EndCriterionAttempt("P04", string.IsNullOrWhiteSpace(reason)
                ? "Blood-pressure placement ended before a stable measurement was acquired."
                : reason);
        attemptActive = false;
        bloodPressureActive = false;
        alignedSeconds = 0f;
        incorrectSeconds = 0f;
        targetMarker?.Hide();

        if (!string.IsNullOrEmpty(guidedRecordId))
            bridge?.EndCriterionAttempt(
                currentDefinition?.criterionId,
                string.IsNullOrWhiteSpace(reason)
                    ? "The physical-examination target was released before completion."
                    : reason);
        guidedRecordId = string.Empty;
        currentDefinition = null;
        currentDefinitionIndex = -1;
        currentCheckpointIndex = 0;
        guidedTargetHeld = false;
        guidedCheckpointCommitted = false;
        desktopGuidedHold = false;
        guidedHeadsetHold = false;
        guidedHoldSeconds = 0f;
        hintResultUntil = 0f;
        hint?.Hide();
        BedsideStatus = "Ready";
        BedsideProgress = 0f;
        BedsideCompleted = false;
        if (guidedTarget != null)
            guidedTarget.SetActive(false);
    }

    public void SetEquipmentActive(bool active)
    {
        if (equipmentRoot != null)
            equipmentRoot.SetActive(active);
        if (bloodPressureVisual != null)
            bloodPressureVisual.gameObject.SetActive(active);
        if (!active)
            CancelActiveExamination();
    }

    private void Update()
    {
        UpdateDesktopGuidedInput();
        UpdateHeadsetGuidedInput();
        UpdateGuidedExamination();
        UpdateBloodPressure();
        UpdateBloodPressureVisual();
        if (hintResultUntil > 0f)
        {
            if (Time.time < hintResultUntil)
                hint?.ShowResult(hintResultPosition, hintResultTitle, hintResultText);
            else
            {
                hintResultUntil = 0f;
                hint?.Hide();
            }
        }
    }

    private void ShowHintResult(Vector3 position, string title, string finding)
    {
        hintResultPosition = position;
        hintResultTitle = title;
        hintResultText = finding;
        hintResultUntil = Time.time + 8f;
    }

    private void UpdateBloodPressure()
    {
        if (!bloodPressureActive || bloodPressureCompleted ||
            equipmentRoot == null || leftUpperArm == null)
        {
            if (cuffRest != null) cuffRest.HoldInPlace = false;
            // After the reading it stays on the arm until the student takes it away or lets go.
            cuffOnArm = cuffOnArm && bloodPressureCompleted && equipmentRoot != null && leftUpperArm != null &&
                        grabInteractable != null && grabInteractable.isSelected &&
                        Vector3.Distance(equipmentRoot.transform.position, BloodPressureTargetPosition()) <=
                        BloodPressurePlacementRadius * 1.4f;
            return;
        }

        Vector3 target = BloodPressureTargetPosition();
        bool xrHeld = grabInteractable != null && grabInteractable.isSelected;
        bool desktopHeld = desktopGrab != null && desktopGrab.IsDragging;
        bool held = xrHeld || desktopHeld;
        if (!UnityEngine.XR.XRSettings.isDeviceActive && !desktopHeld)
            SnapBloodPressureToVisibleTarget(target);
        float targetDistance = Vector3.Distance(equipmentRoot.transform.position, target);
        // Quest keeps the clinical hold gesture. On desktop, dropping the cuff
        // into the highlighted ring leaves it in place while the two-second
        // measurement runs, which makes mouse placement reliable and visible.
        bool aligned = targetDistance <= BloodPressurePlacementRadius &&
                       (held || !UnityEngine.XR.XRSettings.isDeviceActive);
        targetMarker?.Show(target, 0.062f, aligned);
        cuffOnArm = aligned;
        if (cuffRest != null) cuffRest.HoldInPlace = aligned && !held;
        hint?.ShowStep(target, "Blood pressure",
            aligned ? "Measuring… keep the cuff still" : "Hold the cuff on the blue ring",
            aligned ? alignedSeconds / BloodPressureMeasurementSeconds : 0f);

        if (aligned)
        {
            incorrectSeconds = 0f;
            if (!attemptActive)
            {
                attemptActive = !string.IsNullOrEmpty(
                    bridge?.BeginCriterionAttempt("P04", "left_upper_arm"));
                if (!attemptActive)
                    return;
            }

            alignedSeconds += Time.deltaTime;
            BedsideProgress = Mathf.Clamp01(
                alignedSeconds / BloodPressureMeasurementSeconds);
            BedsideStatus = "P04 Blood pressure: measuring " +
                             Mathf.RoundToInt(BedsideProgress * 100f) + "%";
            if (measurementLabel != null)
                measurementLabel.text = "BP\n" +
                    Mathf.RoundToInt(BedsideProgress * 100f) + "%";
            InstructionChanged?.Invoke(
                "Measuring blood pressure… keep the cuff steady on the highlighted upper arm.");
            if (alignedSeconds < BloodPressureMeasurementSeconds)
                return;

            bool completed = bridge?.CompleteCriterionAttempt(
                "P04", BloodPressureFinding, true, true) == true;
            attemptActive = false;
            if (!completed)
                return;

            bloodPressureCompleted = true;
            targetMarker?.Hide();
            ShowHintResult(target, "Blood pressure", OSCEPatientVitals.BloodPressure + " mmHg");
            if (measurementLabel != null)
            {
                measurementLabel.text = "BP\n" + OSCEPatientVitals.BloodPressure;
                measurementLabel.color = new Color32(0x5E, 0x7D, 0x5A, 0xFF);
            }
            BedsideStatus = "COMPLETED — P04 blood pressure: " +
                             OSCEPatientVitals.BloodPressure + " mmHg";
            BedsideProgress = 1f;
            BedsideCompleted = true;
            InstructionChanged?.Invoke(
                "Blood pressure completed: " + OSCEPatientVitals.BloodPressure +
                " mmHg. Return to the examination menu when ready.");
            return;
        }

        alignedSeconds = 0f;
        if (!bloodPressureCompleted)
        {
            BedsideProgress = 0f;
            BedsideStatus = "P04 Blood pressure: align cuff with the left-arm ring";
            if (measurementLabel != null)
                measurementLabel.text = "BP\n--/--";
        }
        if (attemptActive)
        {
            bridge?.EndCriterionAttempt(
                "P04", "The cuff moved away before the two-second measurement completed.");
            attemptActive = false;
        }

        bool nearPatient = patientChest != null && held && targetDistance < 0.35f;
        if (!nearPatient || targetDistance <= BloodPressurePlacementRadius)
        {
            incorrectSeconds = 0f;
            return;
        }

        incorrectSeconds += Time.deltaTime;
        if (incorrectPlacementRecorded || incorrectSeconds < IncorrectPlacementSeconds)
            return;

        incorrectPlacementRecorded = bridge?.RecordIncorrectCriterionAttempt(
            "P04", "incorrect_body_location",
            "No valid blood-pressure reading was acquired because cuff placement was incorrect.",
            true, false) == true;
        InstructionChanged?.Invoke(
            "Cuff placement was not valid. Move it to the highlighted left upper arm and try again.");
    }

    private void UpdateGuidedExamination()
    {
        if (currentDefinition == null || guidedTarget == null ||
            !guidedTarget.activeSelf)
            return;

        Checkpoint checkpoint = currentDefinition.checkpoints[currentCheckpointIndex];
        Vector3 targetPosition = ResolveTargetPosition(checkpoint.target);
        guidedTarget.transform.position = targetPosition;
        targetMarker?.Show(targetPosition, 0.058f, guidedTargetHeld, guidedCheckpointCommitted);
        // The dot breathes gently until it is pressed, so it reads as something to press.
        float pulse = guidedTargetHeld || ITQANFeedback.ReducedMotion
            ? 1f : 1f + 0.12f * Mathf.Sin(Time.time * 4f);
        guidedTarget.transform.localScale = Vector3.one * (0.10f * pulse);

        if (guidedCheckpointCommitted)
        {
            if (guidedTargetHeld)
                hint?.ShowStep(targetPosition, "Done", "Let go to continue", 1f);
            return;
        }
        hint?.ShowStep(targetPosition, checkpoint.instruction,
            guidedTargetHeld ? "Keep holding…" : GuidedHowTo,
            guidedTargetHeld ? guidedHoldSeconds / Mathf.Max(checkpoint.holdSeconds, 0.01f) : 0f);

        if (!guidedTargetHeld)
            return;

        guidedHoldSeconds += Time.deltaTime;
        BedsideProgress = Mathf.Clamp01(
            guidedHoldSeconds / Mathf.Max(checkpoint.holdSeconds, 0.01f));
        BedsideStatus = currentDefinition.criterionId + " " +
                         currentDefinition.title + ": " +
                         Mathf.RoundToInt(BedsideProgress * 100f) + "%";
        if (guidedRenderer != null)
            guidedRenderer.material.color = Color.Lerp(
                new Color32(0x19, 0x85, 0xFF, 0xD8),
                new Color32(0x52, 0xB7, 0x71, 0xFF), BedsideProgress);
        if (guidedHoldSeconds < checkpoint.holdSeconds)
            return;

        guidedCheckpointCommitted = true;
        ITQANFeedback.PulseBothHands(ITQANFeedback.Strength.Confirm);
        // The target stays where it is until it is released, then moves to the next place.
        if (currentCheckpointIndex + 1 < currentDefinition.checkpoints.Length)
        {
            InstructionChanged?.Invoke("Done. Let go to continue.");
            return;
        }

        bool completed = bridge?.CompleteCriterionAttempt(
            currentDefinition.criterionId, currentDefinition.finding, true, true) == true;
        guidedRecordId = string.Empty;
        if (!completed)
        {
            CancelActiveExamination(
                "The examination could not be completed because no eligible active attempt was found.");
            return;
        }

        InstructionChanged?.Invoke(
            currentDefinition.title + " completed. Finding: " + currentDefinition.finding);
        ShowHintResult(targetPosition, currentDefinition.title, currentDefinition.finding);
        BedsideStatus = "COMPLETED — " + currentDefinition.criterionId + " " +
                         currentDefinition.title;
        BedsideProgress = 1f;
        if (singleGuidedProcedure)
        {
            currentDefinition = null;
            guidedTarget.SetActive(false);
            targetMarker?.Hide();
            BedsideCompleted = true;
            return;
        }
        currentDefinitionIndex++;
        currentCheckpointIndex = 0;
        guidedHoldSeconds = 0f;
        if (currentDefinitionIndex >= GuidedDefinitions.Length)
        {
            currentDefinition = null;
            guidedTarget.SetActive(false);
            targetMarker?.Hide();
            InstructionChanged?.Invoke(
                "Guided physical examination completed. Return to the examination menu for blood pressure and auscultation.");
            BedsideStatus = "COMPLETED — guided physical-examination sequence";
            BedsideProgress = 1f;
            BedsideCompleted = true;
            return;
        }

        currentDefinition = GuidedDefinitions[currentDefinitionIndex];
        guidedCheckpointCommitted = true;
        UpdateGuidedInstruction();
    }

    private void BeginGuidedTargetHold()
    {
        if (currentDefinition == null || guidedCheckpointCommitted)
            return;

        if (string.IsNullOrEmpty(guidedRecordId))
        {
            guidedRecordId = bridge?.BeginCriterionAttempt(
                currentDefinition.criterionId) ?? string.Empty;
            if (string.IsNullOrEmpty(guidedRecordId))
                return;
        }

        guidedTargetHeld = true;
        guidedHoldSeconds = 0f;
    }

    private void EndGuidedTargetHold()
    {
        guidedTargetHeld = false;
        guidedHoldSeconds = 0f;
        if (currentDefinition == null)
            return;

        if (guidedCheckpointCommitted)
        {
            guidedCheckpointCommitted = false;
            // A committed step with a live attempt means there is another step in this examination.
            if (!string.IsNullOrEmpty(guidedRecordId) &&
                currentCheckpointIndex + 1 < currentDefinition.checkpoints.Length)
                currentCheckpointIndex++;
            BedsideProgress = 0f;
            UpdateGuidedInstruction();
            return;
        }

        if (!string.IsNullOrEmpty(guidedRecordId))
        {
            bridge?.EndCriterionAttempt(
                currentDefinition.criterionId,
                "The anatomical target was released before the required observation time.");
            guidedRecordId = string.Empty;
            currentCheckpointIndex = 0;
            BedsideStatus = currentDefinition.criterionId + " interrupted — restart";
            BedsideProgress = 0f;
            InstructionChanged?.Invoke("You let go too early. Hold until the bar is full.");
            if (guidedRenderer != null)
                guidedRenderer.material.color = new Color32(0x19, 0x85, 0xFF, 0xD8);
        }
    }

    private void ShowCurrentGuidedTarget()
    {
        if (currentDefinitionIndex < 0 ||
            currentDefinitionIndex >= GuidedDefinitions.Length)
            return;

        currentDefinition = GuidedDefinitions[currentDefinitionIndex];
        currentCheckpointIndex = 0;
        guidedTargetHeld = false;
        guidedCheckpointCommitted = false;
        guidedHoldSeconds = 0f;
        guidedRecordId = string.Empty;
        guidedTarget.SetActive(true);
        UpdateGuidedInstruction();
    }

    private void UpdateGuidedInstruction()
    {
        if (currentDefinition == null)
            return;
        Checkpoint checkpoint = currentDefinition.checkpoints[currentCheckpointIndex];
        BedsideStatus = currentDefinition.criterionId + " " +
                         currentDefinition.title + " — step " +
                         (currentCheckpointIndex + 1) + "/" +
                         currentDefinition.checkpoints.Length;
        BedsideProgress = 0f;
        if (guidedRenderer != null)
            guidedRenderer.material.color = new Color32(0x19, 0x85, 0xFF, 0xD8);
        InstructionChanged?.Invoke(
            (singleGuidedProcedure ? string.Empty :
                currentDefinition.title + " (" + (currentDefinitionIndex + 1) + "/" +
                GuidedDefinitions.Length + "): ") + checkpoint.instruction + ". " + GuidedHowTo + ".");
    }

    private Vector3 ResolveTargetPosition(TargetKind kind)
    {
        Transform root = patientAnimator != null ? patientAnimator.transform : transform;
        Transform chest = patientChest != null ? patientChest : root;
        Transform headBone = Bone(HumanBodyBones.Head, chest);
        Transform rightHand = Bone(HumanBodyBones.RightHand, chest);
        Transform leftHand = Bone(HumanBodyBones.LeftHand, chest);
        Transform rightLowerArm = Bone(HumanBodyBones.RightLowerArm, rightHand);
        Transform leftFoot = Bone(HumanBodyBones.LeftFoot, chest);
        Transform rightFoot = Bone(HumanBodyBones.RightFoot, chest);
        Vector3 patientRight = root.right;
        Vector3 patientUp = root.up;
        Vector3 basePosition;

        switch (kind)
        {
            case TargetKind.RightHand:
                basePosition = rightHand.position;
                break;
            case TargetKind.LeftHand:
                basePosition = leftHand.position;
                break;
            case TargetKind.RightWrist:
                basePosition = Vector3.Lerp(rightLowerArm.position, rightHand.position, 0.82f);
                break;
            case TargetKind.RightCarotid:
                basePosition = Vector3.Lerp(chest.position, headBone.position, 0.70f) -
                               patientRight * 0.035f;
                break;
            case TargetKind.RightJvp:
                basePosition = Vector3.Lerp(chest.position, headBone.position, 0.76f) -
                               patientRight * 0.060f;
                break;
            case TargetKind.Apex:
                basePosition = PrecordialPosition() + patientRight * 0.055f - patientUp * 0.040f;
                break;
            case TargetKind.PrecordiumUpper:
                basePosition = PrecordialPosition() - patientRight * 0.018f + patientUp * 0.025f;
                break;
            case TargetKind.PrecordiumLower:
                basePosition = PrecordialPosition() + patientRight * 0.025f - patientUp * 0.030f;
                break;
            case TargetKind.LeftAnkle:
                basePosition = leftFoot.position + patientUp * 0.055f;
                break;
            case TargetKind.RightAnkle:
                basePosition = rightFoot.position + patientUp * 0.055f;
                break;
            default:
                basePosition = chest.position + patientUp * 0.05f;
                break;
        }

        Camera viewer = Camera.main;
        if (viewer != null)
        {
            Vector3 towardViewer = viewer.transform.position - basePosition;
            if (towardViewer.sqrMagnitude > 0.0001f)
            {
                bool torsoOrNeck = kind == TargetKind.WholePatient ||
                                   kind == TargetKind.RightCarotid ||
                                   kind == TargetKind.RightJvp ||
                                   kind == TargetKind.Apex ||
                                   kind == TargetKind.PrecordiumUpper ||
                                   kind == TargetKind.PrecordiumLower;
                // Humanoid bones sit inside the mesh. Put the selectable sphere
                // on the visible skin/clothing surface instead of letting the
                // body occlude it; distal targets need a smaller offset.
                basePosition += towardViewer.normalized * (torsoOrNeck ? 0.15f : 0.065f);
            }
        }
        return basePosition;
    }

    private Transform Bone(HumanBodyBones bone, Transform fallback)
    {
        Transform value = patientAnimator != null && patientAnimator.isHuman
            ? patientAnimator.GetBoneTransform(bone)
            : null;
        return value != null ? value : fallback;
    }

    private Vector3 PrecordialPosition()
    {
        return precordialAnchor != null
            ? precordialAnchor.position
            : patientChest != null ? patientChest.position : transform.position;
    }

    private static string GuidedHowTo => XRSettings.isDeviceActive
        ? "Point at the blue dot and hold the trigger" : "Click the blue dot";

    private void InitializeSceneObjects()
    {
        if (patientAnimator == null)
            patientAnimator = FindPatientAnimator();
        if (patientAnimator != null && patientAnimator.isHuman)
        {
            patientChest = patientAnimator.GetBoneTransform(HumanBodyBones.Chest) ??
                           patientAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
            leftUpperArm = patientAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            leftArmRig = PatientArmRig.Create(patientAnimator, true);
            leftLowerArm = patientAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        }
        if (precordialAnchor == null)
            precordialAnchor = FindSceneTransform("Heart_ExaminationZone");

        if (equipmentRoot == null)
            CreateBloodPressureCuff();
        if (guidedTarget == null)
            CreateGuidedTarget();
        if (targetMarker == null)
            targetMarker = new OSCEExaminationMarker(transform);
        hint ??= new OSCEExaminationHint();
        SetEquipmentActive(false);
    }

    private Animator FindPatientAnimator()
    {
        Animator[] animators = FindObjectsByType<Animator>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Animator candidate in animators)
        {
            if (candidate == null || !candidate.isHuman)
                continue;
            for (Transform current = candidate.transform; current != null; current = current.parent)
                if (current.name.IndexOf("patient", StringComparison.OrdinalIgnoreCase) >= 0)
                    return candidate;
        }
        return null;
    }

    private static Transform FindSceneTransform(string objectName)
    {
        Transform[] transforms = FindObjectsByType<Transform>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Transform candidate in transforms)
            if (candidate != null && candidate.name == objectName)
                return candidate;
        return null;
    }

    private void CreateGuidedTarget()
    {
        guidedTarget = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        guidedTarget.name = "ITQAN Guided Examination Target";
        guidedTarget.transform.localScale = Vector3.one * 0.10f;
        SphereCollider collider = guidedTarget.GetComponent<SphereCollider>();
        guidedCollider = collider;
        // A solid collider is intentionally used because Quest ray interactors
        // commonly ignore trigger-only colliders unless explicitly reconfigured.
        collider.isTrigger = false;
        guidedRenderer = guidedTarget.GetComponent<Renderer>();
        if (guidedRenderer != null)
            guidedRenderer.material.color = new Color32(0x19, 0x85, 0xFF, 0xD8);

        guidedInteractable = guidedTarget.AddComponent<XRSimpleInteractable>();
        guidedTarget.SetActive(false);
    }

    /// <summary>
    /// Headset hold. The instructions say "hold the trigger", but XR Interaction
    /// Toolkit only selects with the grip (or a hand pinch), so the trigger did
    /// nothing. Both now work, and a brief wobble off the target is forgiven.
    /// </summary>
    private void UpdateHeadsetGuidedInput()
    {
        bool leftTrigger = IsTriggerDown(XRNode.LeftHand), rightTrigger = IsTriggerDown(XRNode.RightHand);
        bool leftPressed = leftTrigger && !leftTriggerWasDown, rightPressed = rightTrigger && !rightTriggerWasDown;
        leftTriggerWasDown = leftTrigger;
        rightTriggerWasDown = rightTrigger;
        if (guidedTarget == null || guidedInteractable == null || !guidedTarget.activeSelf)
        {
            guidedHeadsetHold = false;
            return;
        }

        if (!guidedHeadsetHold)
        {
            if (guidedInteractable.isSelected) guidedHoldHand = null;
            else if (leftPressed && IsHoveredBy(InteractorHandedness.Left)) guidedHoldHand = XRNode.LeftHand;
            else if (rightPressed && IsHoveredBy(InteractorHandedness.Right)) guidedHoldHand = XRNode.RightHand;
            else return;
            guidedHeadsetHold = true;
            guidedLastHovered = Time.time;
            BeginGuidedTargetHold();
            return;
        }

        if (guidedInteractable.isHovered) guidedLastHovered = Time.time;
        bool stillHeld = guidedHoldHand.HasValue
            ? (guidedHoldHand.Value == XRNode.LeftHand ? leftTrigger : rightTrigger) &&
              Time.time - guidedLastHovered < 0.4f
            : guidedInteractable.isSelected;
        if (stillHeld) return;
        guidedHeadsetHold = false;
        EndGuidedTargetHold();
    }

    private static bool IsTriggerDown(XRNode hand)
    {
        UnityEngine.XR.InputDevice device = InputDevices.GetDeviceAtXRNode(hand);
        return device.isValid &&
               device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool down) && down;
    }

    private bool IsHoveredBy(InteractorHandedness hand)
    {
        foreach (IXRHoverInteractor interactor in guidedInteractable.interactorsHovering)
            if (interactor.handedness == hand || interactor.handedness == InteractorHandedness.None)
                return true;
        return false;
    }

    private void UpdateDesktopGuidedInput()
    {
        if (UnityEngine.XR.XRSettings.isDeviceActive || guidedTarget == null ||
            !guidedTarget.activeSelf || guidedCollider == null)
            return;

        Mouse mouse = Mouse.current;
        Camera camera = Camera.main;
        if (mouse == null || camera == null)
            return;

        if (mouse.leftButton.wasPressedThisFrame)
        {
            Ray ray = camera.ScreenPointToRay(mouse.position.ReadValue());
            if (Physics.Raycast(ray, out RaycastHit hit, 10f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide) &&
                hit.collider == guidedCollider)
            {
                desktopGuidedHold = true;
                BeginGuidedTargetHold();
            }
        }

        // A desktop click starts the timed observation. Releasing the mouse
        // must not immediately cancel it; after the progress reaches 100%,
        // EndGuidedTargetHold advances to the next checkpoint. Quest selection
        // continues to use select-enter/select-exit hold semantics.
        if (desktopGuidedHold && guidedCheckpointCommitted)
        {
            desktopGuidedHold = false;
            EndGuidedTargetHold();
        }
    }

    private void CreateBloodPressureCuff()
    {
        equipmentRoot = GameObject.CreatePrimitive(PrimitiveType.Cube);
        equipmentRoot.name = "ITQAN Blood Pressure Cuff";
        equipmentRoot.transform.localScale = new Vector3(0.13f, 0.065f, 0.045f);
        equipmentRoot.transform.SetParent(null, true);

        Renderer renderer = equipmentRoot.GetComponent<Renderer>();
        if (renderer != null)
            renderer.material.color = new Color32(0xA0, 0x62, 0x3A, 0xFF);

        Rigidbody body = equipmentRoot.AddComponent<Rigidbody>();
        body.useGravity = false;
        body.isKinematic = true; // otherwise a nudge sends the weightless cuff drifting upward
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        grabInteractable = equipmentRoot.AddComponent<XRGrabInteractable>();
        grabInteractable.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grabInteractable.throwOnDetach = false;
        ITQANNaturalGrip.Apply(grabInteractable);
        grabInteractable.selectEntered.AddListener(_ => OnCuffGrabbed());
        grabInteractable.selectExited.AddListener(_ => OnCuffReleased());
        desktopGrab = equipmentRoot.AddComponent<OSCEEquipmentDesktopGrab>();
        // Like the other tools: glides back to its place on the table when released.
        cuffRest = equipmentRoot.AddComponent<OSCECuffRest>();
        equipmentRoot.AddComponent<OSCEReturnToHome>();

        GameObject labelObject = new GameObject("Blood Pressure Readout");
        // On its own, so the cuff's shape cannot stretch or mirror it.
        labelObject.transform.localScale = Vector3.one * 0.075f;
        measurementLabel = labelObject.AddComponent<TextMeshPro>();
        measurementLabel.alignment = TextAlignmentOptions.Center;
        measurementLabel.fontSize = 2.2f;
        measurementLabel.text = "BP\n--/--";
        measurementLabel.color = new Color32(0x3B, 0x2A, 0x20, 0xFF);

        if (bloodPressureVisualPrefab != null)
        {
            GameObject instance = Instantiate(
                bloodPressureVisualPrefab, equipmentRoot.transform.position,
                equipmentRoot.transform.rotation);
            instance.name = "ITQAN BP Cuff Visual";
            foreach (Collider visualCollider in instance.GetComponentsInChildren<Collider>(true))
                Destroy(visualCollider);
            foreach (Rigidbody visualBody in instance.GetComponentsInChildren<Rigidbody>(true))
                Destroy(visualBody);
            bloodPressureVisual = instance.transform;
            // Folded size for the table and the hand; it opens to its real size on the arm.
            bloodPressureVisual.localScale = Vector3.one * CuffHandScale;
            cuffParts.Clear();
            foreach (Transform part in bloodPressureVisual)
                cuffParts.Add((part, part.localPosition, part.name is "Cuff Band" or "Cuff Overlap Flap"));
            if (renderer != null)
                renderer.enabled = false;
        }
    }

    private void UpdateBloodPressureVisual()
    {
        if (equipmentRoot == null)
            return;
        UpdateBloodPressureLabel();
        if (bloodPressureVisual == null)
            return;

        Vector3 position = equipmentRoot.transform.position;
        Quaternion rotation = equipmentRoot.transform.rotation;
        bool wrap = cuffOnArm && leftArmRig != null && equipmentRoot.activeInHierarchy;
        cuffWrap = Mathf.MoveTowards(cuffWrap, wrap ? 1f : 0f, Time.deltaTime / 0.3f);
        float open = Mathf.SmoothStep(0f, 1f, cuffWrap);
        if (open > 0f && leftArmRig != null)
        {
            Vector3 site = leftArmRig.CuffSite(out Vector3 towardShoulder);
            if (wrap && !cuffFacingChosen)
            {
                // The gauge faces the student, and stays there while they move their head.
                Camera viewer = Camera.main;
                Vector3 facing = Vector3.ProjectOnPlane(
                    viewer != null ? viewer.transform.position - site : leftUpperArm.forward, towardShoulder);
                cuffFacing = Quaternion.Inverse(leftUpperArm.rotation) * facing.normalized;
                cuffFacingChosen = true;
            }
            Vector3 front = Vector3.ProjectOnPlane(leftUpperArm.rotation * cuffFacing, towardShoulder);
            if (front.sqrMagnitude > 0.0001f)
            {
                position = Vector3.Lerp(position, site, open);
                rotation = Quaternion.Slerp(rotation, Quaternion.LookRotation(-front, towardShoulder), open);
            }
        }
        if (!wrap && cuffWrap <= 0f) cuffFacingChosen = false;

        bloodPressureVisual.SetPositionAndRotation(position, rotation);
        bloodPressureVisual.localScale = Vector3.one * Mathf.Lerp(CuffHandScale, 1f, open);
        // Around the sleeve (about 18 cm across) the band widens; the gauge and bulb keep their shape.
        foreach ((Transform part, Vector3 home, bool band) in cuffParts)
        {
            if (!part) continue;
            if (band) part.localScale = Vector3.Lerp(Vector3.one, new Vector3(1.22f, 0.87f, 1.22f), open);
            else part.localPosition = home + Vector3.back * (0.019f * open);
        }
    }

    /// <summary>The reading floats above the cuff and always faces the student.</summary>
    private void UpdateBloodPressureLabel()
    {
        if (measurementLabel == null) return;
        bool visible = equipmentRoot.activeInHierarchy;
        if (measurementLabel.gameObject.activeSelf != visible) measurementLabel.gameObject.SetActive(visible);
        if (!visible) return;
        Transform shown = bloodPressureVisual != null ? bloodPressureVisual : equipmentRoot.transform;
        Transform label = measurementLabel.transform;
        label.position = shown.position + Vector3.up * Mathf.Lerp(0.085f, 0.16f, cuffWrap);
        Camera viewer = Camera.main;
        if (viewer != null && (label.position - viewer.transform.position).sqrMagnitude > 0.0001f)
            label.rotation = Quaternion.LookRotation(label.position - viewer.transform.position, Vector3.up);
    }

    private const float CuffHandScale = 0.6f;
    private readonly List<(Transform part, Vector3 home, bool band)> cuffParts = new List<(Transform, Vector3, bool)>();
    private PatientArmRig leftArmRig;
    private bool cuffOnArm, cuffFacingChosen;
    private float cuffWrap;
    private Vector3 cuffFacing;

    private void SnapBloodPressureToVisibleTarget(Vector3 target)
    {
        Camera camera = Camera.main;
        if (camera == null || equipmentRoot == null)
            return;
        Vector3 cuffScreen = camera.WorldToScreenPoint(equipmentRoot.transform.position);
        Vector3 targetScreen = camera.WorldToScreenPoint(target);
        if (cuffScreen.z <= 0f || targetScreen.z <= 0f ||
            Vector2.Distance(cuffScreen, targetScreen) > 85f)
            return;
        equipmentRoot.transform.position = target;
    }

    private Vector3 BloodPressureTargetPosition()
    {
        if (leftUpperArm == null)
            return PatientTarget != null ? PatientTarget.position : Vector3.zero;
        if (leftLowerArm == null)
            return leftUpperArm.position;
        Vector3 bonePosition = Vector3.Lerp(
            leftUpperArm.position, leftLowerArm.position, 0.38f);
        // CC4's upper-arm bone is behind the visible sleeve centre. Use the
        // same local-space fit offset as the authored cuff visual.
        Vector3 target = bonePosition + leftUpperArm.TransformVector(
            new Vector3(0.004f, 0f, 0.03f));
        Camera viewer = Camera.main;
        if (viewer != null)
        {
            Vector3 towardViewer = viewer.transform.position - target;
            if (towardViewer.sqrMagnitude > 0.0001f)
                target += towardViewer.normalized * 0.065f;
        }
        return target;
    }

    private void OnDestroy()
    {
        targetMarker?.Dispose();
        hint?.Dispose();
        if (equipmentRoot != null)
            Destroy(equipmentRoot);
        if (bloodPressureVisual != null)
            Destroy(bloodPressureVisual.gameObject);
        if (measurementLabel != null)
            Destroy(measurementLabel.gameObject);
        if (guidedTarget != null)
            Destroy(guidedTarget);
    }
}
