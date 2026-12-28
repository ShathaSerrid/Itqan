using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Evaluator-side adapter between the real instrument interactions and the
/// existing structured examination log. It owns no instrument behaviour and
/// awards no scores; it only records verified lifecycle events.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OSCEExaminationLog))]
public sealed class OSCEExaminationRuntimeBridge : MonoBehaviour
{
    private static string PulseFinding =>
        "SpO2 " + OSCEPatientVitals.SpO2Percent + "%; pulse rate " + OSCEPatientVitals.HeartRateBpm + " bpm.";
    private const string NoPulseFinding = "No valid SpO2 or pulse reading was acquired.";
    private static string BilateralLungFinding => OSCECaseProfile.Finding("lungs",
        "Simulated breath sounds acquired from the left and right lung examination zones.");
    private static string FourAreaCardiacFinding => OSCECaseProfile.Finding("heart",
        "Normal S1 and S2 with no added sounds or murmurs across the aortic, pulmonary, tricuspid and mitral areas.");

    private readonly Dictionary<string, string> activeAttempts =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> completedRespiratoryLocations =
        new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> completedCardiacLocations =
        new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> completedCriterionIds =
        new HashSet<string>(StringComparer.Ordinal);

    private OSCEExaminationLog examinationLog;
    private string activeSessionId;
    private OSCEPhysicalExaminationController physicalController;
    private bool cardiacGroupCompleted;
    private bool respiratoryGroupCompleted;

    public static OSCEExaminationRuntimeBridge Active { get; private set; }

    public bool PulseOximetryAvailable { get; private set; }
    public bool TemperatureAvailable { get; private set; }
    public bool EcgAvailable { get; private set; }
    public bool CardiacContextAvailable { get; private set; }
    public bool CardiacAuscultationAvailable { get; private set; }
    public bool RespiratoryAuscultationAvailable { get; private set; }
    public bool AllRubricPhysicalCriteriaAvailable { get; private set; }

    public static OSCEExaminationRuntimeBridge Attach(OSCEExaminationLog log)
    {
        if (log == null)
            return null;

        OSCEExaminationRuntimeBridge bridge =
            log.GetComponent<OSCEExaminationRuntimeBridge>();
        if (bridge == null)
            bridge = log.gameObject.AddComponent<OSCEExaminationRuntimeBridge>();
        bridge.examinationLog = log;
        Active = bridge;
        return bridge;
    }

    private void Awake()
    {
        examinationLog = GetComponent<OSCEExaminationLog>();
        Active = this;
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(Active, this))
            Active = null;
    }

    /// <summary>
    /// Call immediately after OSCEExaminationLog.BeginSession. The availability
    /// records describe what this scene can actually observe, not what props are
    /// visually present.
    /// </summary>
    public void BeginStation(bool orderedEcg = false)
    {
        ResetForCurrentSession();
        DiscoverCapabilities();

        if (!HasActiveSession())
            return;

        examinationLog.RegisterPulseOximeterAvailability(
            PulseOximetryAvailable,
            PulseOximetryAvailable
                ? "Instrumented finger placement and simulated reading are available."
                : "No instrumented pulse-oximeter completion interaction is present.");

        examinationLog.RegisterInstrumentAvailability(
            OSCEInstrumentId.Thermometer,
            OSCEExaminationType.Temperature,
            "forehead",
            TemperatureAvailable,
            TemperatureAvailable
                ? "Instrumented forehead proximity and simulated reading are available."
                : "No instrumented thermometer completion interaction is present.");

        RegisterGuidedCriterionAvailability("P01");
        RegisterGuidedCriterionAvailability("P02");
        RegisterGuidedCriterionAvailability("P03");
        RegisterGuidedCriterionAvailability("P04");
        RegisterGuidedCriterionAvailability("P05");
        RegisterGuidedCriterionAvailability("P06");
        RegisterGuidedCriterionAvailability("P07");
        RegisterGuidedCriterionAvailability("P08");
        RegisterGuidedCriterionAvailability("P11");

        examinationLog.RegisterEcgAvailability(
            orderedEcg || EcgAvailable,
            orderedEcg ? "The case ECG result can be ordered and viewed." : EcgAvailable
                ? "Ten lead placements and a completed acquisition are instrumented."
                : "No instrumented ECG lead placement and acquisition workflow is present.");

        examinationLog.RegisterStethoscopeCardiacAvailability(
            CardiacAuscultationAvailable,
            CardiacAuscultationAvailable
                ? "Four distinct cardiac valve areas are instrumented with a two-second listening threshold."
                : CardiacContextAvailable
                    ? "Only a combined heart zone is present; four valve areas cannot be verified."
                    : "No instrumented cardiac auscultation interaction is present.");

        examinationLog.RegisterStethoscopeRespiratoryAvailability(
            RespiratoryAuscultationAvailable,
            RespiratoryAuscultationAvailable
                ? "Separate left and right lung examination zones are instrumented."
                : "Bilateral lung examination zones are not fully instrumented.");

        AllRubricPhysicalCriteriaAvailable = CardiacAuscultationAvailable &&
            RespiratoryAuscultationAvailable;
        for (int index = 1; index <= 11 && AllRubricPhysicalCriteriaAvailable; index++)
        {
            if (index == 9 || index == 10)
                continue;
            AllRubricPhysicalCriteriaAvailable &=
                physicalController != null && physicalController.SupportsCriterion(
                    "P" + index.ToString("00"));
        }
    }

    /// <summary>Closes every still-running attempt before the session snapshot.</summary>
    public void EndStation()
    {
        if (!HasActiveSession())
            return;

        foreach (string recordId in new List<string>(activeAttempts.Values))
            examinationLog.MarkInstrumentExaminationNotCompleted(
                recordId, "The station ended before the examination completion condition was met.");
        activeAttempts.Clear();
    }

    public string BeginPulseOximeterAttempt(string anatomicalLocation)
    {
        return BeginAttempt(
            PulseKey(anatomicalLocation),
            OSCEInstrumentId.PulseOximeter,
            OSCEExaminationType.PulseOximetry,
            anatomicalLocation);
    }

    public bool CompletePulseOximeterAttempt(string anatomicalLocation)
    {
        return CompleteAttempt(
            PulseKey(anatomicalLocation), PulseFinding, true, true);
    }

    public string BeginTemperatureAttempt()
    {
        return BeginAttempt(
            "temperature|forehead",
            OSCEInstrumentId.Thermometer,
            OSCEExaminationType.Temperature,
            "forehead");
    }

    public bool CompleteTemperatureAttempt(string finding)
    {
        return CompleteAttempt(
            "temperature|forehead", finding, true, true);
    }

    public string BeginEcgAttempt()
    {
        return BeginAttempt(
            "ecg|12_lead",
            OSCEInstrumentId.Ecg,
            OSCEExaminationType.Electrocardiogram,
            "chest_and_limbs");
    }

    public bool CompleteEcgAttempt(string finding)
    {
        return CompleteAttempt("ecg|12_lead", finding, true, true);
    }

    public bool EndPulseOximeterAttempt(
        string anatomicalLocation, bool incorrectPlacement)
    {
        string key = PulseKey(anatomicalLocation);
        if (incorrectPlacement)
            return CompleteAttempt(key, NoPulseFinding, false, null);
        return EndAttempt(
            key, "Finger placement ended before a stable valid reading was acquired.");
    }

    /// <summary>True once this criterion has been examined correctly in the current station.</summary>
    public bool IsCriterionCompleted(string criterionId) => completedCriterionIds.Contains(criterionId);

    /// <summary>
    /// Begins a directly observed rubric examination. UI selection and tool
    /// grabbing never call this method; the physical interaction calls it only
    /// after the student engages the anatomical target.
    /// </summary>
    public string BeginCriterionAttempt(string criterionId, string anatomicalLocation = null)
    {
        EnsureCurrentSession();
        if (!HasActiveSession() || completedCriterionIds.Contains(criterionId) ||
            !OSCEExaminationRubricMap.TryGetPath(
                criterionId, out string instrument, out string examinationType,
                out string defaultLocation))
            return string.Empty;

        return BeginAttempt(
            CriterionKey(criterionId), instrument, examinationType,
            string.IsNullOrWhiteSpace(anatomicalLocation)
                ? defaultLocation
                : anatomicalLocation.Trim());
    }

    public bool CompleteCriterionAttempt(
        string criterionId,
        string actualFinding,
        bool? correctPlacement = true,
        bool? correctTechnique = true)
    {
        bool completed = CompleteAttempt(
            CriterionKey(criterionId), actualFinding,
            correctPlacement, correctTechnique);
        if (completed && correctPlacement != false && correctTechnique != false)
            completedCriterionIds.Add(criterionId);
        return completed;
    }

    public bool EndCriterionAttempt(string criterionId, string reason)
    {
        return EndAttempt(CriterionKey(criterionId), reason);
    }

    public bool RecordIncorrectCriterionAttempt(
        string criterionId,
        string anatomicalLocation,
        string finding,
        bool incorrectPlacement,
        bool incorrectTechnique)
    {
        if (completedCriterionIds.Contains(criterionId) ||
            string.IsNullOrEmpty(BeginCriterionAttempt(criterionId, anatomicalLocation)))
            return false;
        return CompleteCriterionAttempt(
            criterionId, finding, !incorrectPlacement, !incorrectTechnique);
    }

    public string BeginStethoscopePoint(
        string examinationType, string anatomicalLocation)
    {
        string pointType = PointType(examinationType);
        return BeginAttempt(
            StethoscopeKey(pointType, anatomicalLocation),
            OSCEInstrumentId.Stethoscope,
            pointType,
            anatomicalLocation);
    }

    public bool CompleteStethoscopePoint(
        string examinationType,
        string anatomicalLocation,
        string actualFinding)
    {
        string pointType = PointType(examinationType);
        bool completed = CompleteAttempt(
            StethoscopeKey(pointType, anatomicalLocation),
            actualFinding,
            true,
            true);

        if (completed && examinationType == OSCEExaminationType.RespiratoryAuscultation)
        {
            completedRespiratoryLocations.Add(anatomicalLocation);
            TryCompleteBilateralRespiratoryExamination();
        }
        else if (completed && examinationType == OSCEExaminationType.CardiacAuscultation)
        {
            completedCardiacLocations.Add(anatomicalLocation);
            TryCompleteFourAreaCardiacExamination();
        }

        return completed;
    }

    public bool EndStethoscopePoint(
        string examinationType, string anatomicalLocation, string reason)
    {
        string pointType = PointType(examinationType);
        return EndAttempt(
            StethoscopeKey(pointType, anatomicalLocation), reason);
    }

    public bool RecordIncorrectStethoscopePlacement(
        string examinationType, string anatomicalLocation)
    {
        string pointType = PointType(examinationType);
        string key = StethoscopeKey(pointType, anatomicalLocation);
        if (string.IsNullOrEmpty(BeginAttempt(
                key,
                OSCEInstrumentId.Stethoscope,
                pointType,
                anatomicalLocation)))
            return false;

        return CompleteAttempt(
            key,
            "No valid auscultation sound was acquired at the attempted location.",
            false,
            null);
    }

    private void TryCompleteBilateralRespiratoryExamination()
    {
        if (respiratoryGroupCompleted || !RespiratoryAuscultationAvailable ||
            !completedRespiratoryLocations.Contains("left_lung_field") ||
            !completedRespiratoryLocations.Contains("right_lung_field"))
            return;

        string recordId = examinationLog.BeginStethoscopeRespiratoryExamination(
            "bilateral_lung_fields");
        if (string.IsNullOrEmpty(recordId))
            return;

        respiratoryGroupCompleted = examinationLog.CompleteStethoscopeExamination(
            recordId, BilateralLungFinding, true, true);
        if (respiratoryGroupCompleted)
            completedCriterionIds.Add("P10");
    }

    private void TryCompleteFourAreaCardiacExamination()
    {
        if (cardiacGroupCompleted || !CardiacAuscultationAvailable ||
            !completedCardiacLocations.Contains("aortic_area") ||
            !completedCardiacLocations.Contains("pulmonary_area") ||
            !completedCardiacLocations.Contains("tricuspid_area") ||
            !completedCardiacLocations.Contains("mitral_area"))
            return;

        string recordId = examinationLog.BeginStethoscopeCardiacExamination(
            "four_cardiac_valve_areas");
        if (string.IsNullOrEmpty(recordId))
            return;

        cardiacGroupCompleted = examinationLog.CompleteStethoscopeExamination(
            recordId, FourAreaCardiacFinding, true, true);
        if (cardiacGroupCompleted)
            completedCriterionIds.Add("P09");
    }

    private string BeginAttempt(
        string key,
        string instrument,
        string examinationType,
        string anatomicalLocation)
    {
        EnsureCurrentSession();
        if (!HasActiveSession())
            return string.Empty;

        if (activeAttempts.TryGetValue(key, out string existing))
            return existing;

        string recordId = examinationLog.BeginInstrumentExamination(
            instrument, examinationType, anatomicalLocation);
        if (!string.IsNullOrEmpty(recordId))
            activeAttempts[key] = recordId;
        return recordId;
    }

    private bool CompleteAttempt(
        string key,
        string finding,
        bool? correctPlacement,
        bool? correctTechnique)
    {
        EnsureCurrentSession();
        if (!activeAttempts.TryGetValue(key, out string recordId))
            return false;

        bool completed = examinationLog.CompleteInstrumentExamination(
            recordId, finding, correctPlacement, correctTechnique);
        if (completed)
            activeAttempts.Remove(key);
        return completed;
    }

    private bool EndAttempt(string key, string reason)
    {
        EnsureCurrentSession();
        if (!activeAttempts.TryGetValue(key, out string recordId))
            return false;

        bool ended = examinationLog.MarkInstrumentExaminationNotCompleted(
            recordId, reason);
        if (ended)
            activeAttempts.Remove(key);
        return ended;
    }

    private void DiscoverCapabilities()
    {
        PulseOximetryAvailable = false;
        TemperatureAvailable = false;
        EcgAvailable = false;
        CardiacContextAvailable = false;
        CardiacAuscultationAvailable = false;
        RespiratoryAuscultationAvailable = false;
        AllRubricPhysicalCriteriaAvailable = false;
        physicalController = FindFirstObjectByType<OSCEPhysicalExaminationController>(
            FindObjectsInactive.Include);

        PulseOximeterPatientReadout[] pulseOximeters =
            FindObjectsByType<PulseOximeterPatientReadout>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < pulseOximeters.Length; i++)
            PulseOximetryAvailable |= pulseOximeters[i] != null &&
                                      pulseOximeters[i].SupportsInstrumentedFingerPlacement;

        ForeheadThermometerReadout thermometer =
            FindFirstObjectByType<ForeheadThermometerReadout>(FindObjectsInactive.Include);
        TemperatureAvailable = thermometer != null &&
                               thermometer.SupportsInstrumentedTemperature;
        ECGLeadPlacement ecg =
            FindFirstObjectByType<ECGLeadPlacement>(FindObjectsInactive.Include);
        EcgAvailable = ecg != null && ecg.SupportsInstrumentedAcquisition;

        StethoscopeContactSensor[] stethoscopes =
            FindObjectsByType<StethoscopeContactSensor>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < stethoscopes.Length; i++)
        {
            StethoscopeContactSensor sensor = stethoscopes[i];
            if (sensor == null)
                continue;
            CardiacContextAvailable |= sensor.SupportsCardiacContext;
            CardiacAuscultationAvailable |= sensor.SupportsFourAreaCardiacExamination;
            RespiratoryAuscultationAvailable |= sensor.SupportsBilateralLungExamination;
        }
    }

    private void RegisterGuidedCriterionAvailability(string criterionId)
    {
        if (!OSCEExaminationRubricMap.TryGetPath(
                criterionId, out string instrument, out string examinationType,
                out string location))
            return;

        bool available = physicalController != null &&
                         physicalController.SupportsCriterion(criterionId);
        examinationLog.RegisterInstrumentAvailability(
            instrument, examinationType, location, available,
            available
                ? "Controller-ray anatomical target and verified completion workflow are available."
                : "No verified runtime interaction is available for this examination.");
    }

    private void EnsureCurrentSession()
    {
        string currentId = examinationLog?.CurrentSession?.sessionId;
        if (string.IsNullOrEmpty(currentId) || currentId == activeSessionId)
            return;
        ResetForCurrentSession();
    }

    private void ResetForCurrentSession()
    {
        activeSessionId = examinationLog?.CurrentSession?.sessionId;
        activeAttempts.Clear();
        completedCardiacLocations.Clear();
        completedRespiratoryLocations.Clear();
        completedCriterionIds.Clear();
        cardiacGroupCompleted = false;
        respiratoryGroupCompleted = false;
    }

    private bool HasActiveSession()
    {
        return examinationLog?.CurrentSession != null &&
               !string.IsNullOrEmpty(activeSessionId) &&
               examinationLog.CurrentSession.sessionId == activeSessionId &&
               string.IsNullOrEmpty(examinationLog.CurrentSession.endedAtUtc);
    }

    private static string PulseKey(string anatomicalLocation)
    {
        return "pulse|" + CleanLocation(anatomicalLocation);
    }

    private static string CriterionKey(string criterionId)
    {
        return "criterion|" + (criterionId ?? string.Empty).Trim();
    }

    private static string StethoscopeKey(
        string examinationType, string anatomicalLocation)
    {
        return "stethoscope|" + examinationType + "|" + CleanLocation(anatomicalLocation);
    }

    private static string PointType(string examinationType)
    {
        return examinationType == OSCEExaminationType.CardiacAuscultation
            ? OSCEExaminationType.CardiacAuscultationPoint
            : OSCEExaminationType.RespiratoryAuscultationPoint;
    }

    private static string CleanLocation(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "unspecified" : value.Trim();
    }
}
