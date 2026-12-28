using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class OSCEExaminationRecord
{
    public string recordId;
    public string action;
    public string timestampUtc;
    public string completionStatus;
    public string actualFindings;

    // Optional structured fields. They extend the original record without
    // invalidating examination JSON written before instrument integration.
    public string sessionId;
    public string instrumentUsed;
    public string examinationType;
    public string anatomicalLocation;
    public string startedAtUtc;
    public string completedAtUtc;
    public string availabilityStatus;
    public string placementStatus;
    public string techniqueStatus;
    public string rubricCriterionId;
    public bool editorOnlyTestData;
    public bool deliberateAttempt;
}

public static class OSCEExaminationStatus
{
    public const string Available = "available";
    public const string Unavailable = "unavailable";
    public const string Selected = "selected";
    public const string Started = "started";
    public const string FindingRecorded = "finding_recorded";
    public const string Completed = "completed";
    public const string Incorrect = "incorrect";
    public const string Skipped = "skipped";
    public const string NotCompleted = "not_completed";
    public const string Failed = "failed";
}

public static class OSCEExaminationDetectionStatus
{
    public const string Correct = "correct";
    public const string Incorrect = "incorrect";
    public const string NotDetected = "not_detected";
}

public static class OSCEInstrumentId
{
    public const string VisualInspection = "visual_inspection";
    public const string ManualExamination = "manual_examination";
    public const string PulseOximeter = "pulse_oximeter";
    public const string BloodPressureMonitor = "blood_pressure_monitor";
    public const string Thermometer = "thermometer";
    public const string Ecg = "ecg";
    public const string Stethoscope = "stethoscope";
}

public static class OSCEExaminationType
{
    public const string GeneralInspection = "general_inspection";
    public const string HandsAndCapillaryRefill = "hands_and_capillary_refill";
    public const string RadialPulse = "radial_pulse";
    public const string PulseOximetry = "pulse_oximetry";
    public const string BloodPressure = "blood_pressure";
    public const string Temperature = "temperature";
    public const string Electrocardiogram = "electrocardiogram";
    public const string CarotidPulse = "carotid_pulse";
    public const string JugularVenousPressure = "jugular_venous_pressure";
    public const string ApexBeat = "apex_beat";
    public const string HeavesAndThrills = "heaves_and_thrills";
    public const string CardiacAuscultation = "cardiac_auscultation";
    public const string RespiratoryAuscultation = "respiratory_auscultation";
    public const string AnkleOedema = "ankle_oedema";
    // Per-location observations are intentionally unmapped. Only a verified
    // group completion may support the corresponding rubric criterion.
    public const string CardiacAuscultationPoint = "cardiac_auscultation_point";
    public const string RespiratoryAuscultationPoint = "respiratory_auscultation_point";
}

[Serializable]
public sealed class OSCEExaminationSession
{
    public string schemaVersion = "1.0";
    public string sessionId;
    public string caseLabel;
    public string startedAtUtc;
    public string endedAtUtc;
    public string stationCompletionStatus;
    public bool editorOnlyTestData;
    public List<OSCEExaminationRecord> records = new List<OSCEExaminationRecord>();
}

/// <summary>
/// Structured examination event log for future evaluator integration.
/// Selecting an examination records "selected" only. Call
/// RecordExaminationCompleted exclusively after the examination implementation
/// confirms that the student actually performed it.
/// </summary>
public sealed class OSCEExaminationLog : MonoBehaviour
{
    [SerializeField] private string outputFolderName = "OSCEExaminationLogs";

    private OSCEExaminationSession currentSession;
    private string lastSavedPath;

    public OSCEExaminationSession CurrentSession => currentSession;
    public string LastSavedPath => lastSavedPath;

    public void BeginSession(string caseLabel)
    {
        if (currentSession != null && string.IsNullOrEmpty(currentSession.endedAtUtc))
            return;

        lastSavedPath = string.Empty;
        currentSession = new OSCEExaminationSession
        {
            sessionId = Guid.NewGuid().ToString("N"),
            caseLabel = string.IsNullOrWhiteSpace(caseLabel) ? "Unspecified case" : caseLabel.Trim(),
            startedAtUtc = UtcNow(),
            endedAtUtc = string.Empty,
            stationCompletionStatus = "in_progress"
        };

        SaveNow();
        Debug.Log("OSCE_EXAMINATION_LOG_STARTED: " + lastSavedPath);
    }

    /// <summary>
    /// Records intent only. This deliberately never marks an examination complete.
    /// </summary>
    public void RecordExaminationSelected(string action)
    {
        AddRecord(action, OSCEExaminationStatus.Selected, null);
    }

    public void RecordExaminationStarted(string action)
    {
        AddRecord(action, OSCEExaminationStatus.Started, null);
    }

    /// <summary>
    /// Records findings without claiming the examination was completed.
    /// </summary>
    public void RecordActualFindings(string action, string actualFindings)
    {
        AddRecord(action, OSCEExaminationStatus.FindingRecorded, actualFindings);
    }

    /// <summary>
    /// Call only from a real completion signal after the student has performed
    /// the examination—not from the selection button or menu action.
    /// </summary>
    public void RecordExaminationCompleted(string action, string actualFindings)
    {
        AddRecord(action, OSCEExaminationStatus.Completed, actualFindings);
    }

    public void RecordExaminationNotCompleted(string action, string actualFindings = null)
    {
        AddRecord(action, OSCEExaminationStatus.NotCompleted, actualFindings);
    }

    public void RecordExaminationFailed(string action, string actualFindings = null)
    {
        AddRecord(action, OSCEExaminationStatus.Failed, actualFindings);
    }

    /// <summary>
    /// Registers whether one examination pathway is available in this station.
    /// Calling this does not record a student action and can never earn credit.
    /// Register available pathways before station end so an unattempted pathway
    /// can be represented explicitly as "skipped".
    /// </summary>
    public string RegisterInstrumentAvailability(
        string instrumentUsed,
        string examinationType,
        string anatomicalLocation,
        bool isAvailable,
        string reason = null)
    {
        if (!CanRecordStructuredEvent(instrumentUsed, examinationType))
            return string.Empty;

        OSCEExaminationRecord existing = FindAvailabilityRecord(
            instrumentUsed, examinationType, anatomicalLocation);
        string now = UtcNow();
        if (existing == null)
        {
            existing = CreateStructuredRecord(
                instrumentUsed,
                examinationType,
                anatomicalLocation,
                isAvailable ? OSCEExaminationStatus.Available : OSCEExaminationStatus.Unavailable,
                reason,
                now);
            currentSession.records.Add(existing);
        }
        else
        {
            existing.timestampUtc = now;
            existing.completionStatus = isAvailable
                ? OSCEExaminationStatus.Available
                : OSCEExaminationStatus.Unavailable;
            existing.availabilityStatus = existing.completionStatus;
            existing.actualFindings = Clean(reason);
        }

        SaveNow();
        return existing.recordId;
    }

    /// <summary>
    /// Starts a verified examination attempt. Do not call this on hover, menu
    /// selection, or instrument grab; call it only when examination activity
    /// has actually begun. Repeated start signals for the same active attempt
    /// return the original record ID instead of creating duplicate evidence.
    /// </summary>
    public string BeginInstrumentExamination(
        string instrumentUsed,
        string examinationType,
        string anatomicalLocation)
    {
        if (!CanRecordStructuredEvent(instrumentUsed, examinationType))
            return string.Empty;

        if (IsRegisteredUnavailable(instrumentUsed, examinationType, anatomicalLocation))
        {
            Debug.LogWarning("OSCE examination start ignored because that pathway is unavailable.");
            return string.Empty;
        }

        OSCEExaminationRecord active = FindActiveAttempt(
            instrumentUsed, examinationType, anatomicalLocation);
        if (active != null)
            return active.recordId;

        string now = UtcNow();
        OSCEExaminationRecord record = CreateStructuredRecord(
            instrumentUsed,
            examinationType,
            anatomicalLocation,
            OSCEExaminationStatus.Started,
            null,
            now);
        record.startedAtUtc = now;
        record.deliberateAttempt = true;
        currentSession.records.Add(record);
        SaveNow();
        return record.recordId;
    }

    public void RecordProcedureSelection(string instrument, string type)
    {
        if (!CanRecordStructuredEvent(instrument, type) || !string.IsNullOrEmpty(currentSession.endedAtUtc))
            return;
        if (currentSession.records.Exists(r => r.examinationType == type &&
            r.completionStatus == OSCEExaminationStatus.Selected)) return;
        currentSession.records.Add(CreateStructuredRecord(instrument, type, null,
            OSCEExaminationStatus.Selected, null, UtcNow()));
        SaveNow();
    }

    public bool RecordProcedureFinding(string recordId, string finding)
    {
        var attempt = FindRecord(recordId);
        if (attempt == null || attempt.completionStatus != OSCEExaminationStatus.Started ||
            string.IsNullOrWhiteSpace(finding) || !string.IsNullOrEmpty(currentSession.endedAtUtc))
            return false;
        currentSession.records.Add(CreateStructuredRecord(attempt.instrumentUsed, attempt.examinationType,
            attempt.anatomicalLocation, OSCEExaminationStatus.FindingRecorded, finding, UtcNow()));
        SaveNow();
        return true;
    }

    /// <summary>
    /// Completes the existing attempt identified by recordId. A completion
    /// requires actual findings. Detected incorrect placement or technique is
    /// recorded as "incorrect", never as completed evidence.
    /// </summary>
    public bool CompleteInstrumentExamination(
        string recordId,
        string actualFindings,
        bool? correctPlacement = null,
        bool? correctTechnique = null)
    {
        OSCEExaminationRecord record = FindRecord(recordId);
        if (record == null || record.completionStatus != OSCEExaminationStatus.Started)
        {
            Debug.LogWarning("OSCE examination completion ignored because no matching active attempt exists.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(actualFindings))
        {
            Debug.LogWarning("OSCE examination completion ignored because actual findings were empty.");
            return false;
        }

        record.actualFindings = actualFindings.Trim();
        record.placementStatus = DetectionStatus(correctPlacement);
        record.techniqueStatus = DetectionStatus(correctTechnique);
        record.completedAtUtc = UtcNow();
        record.completionStatus = correctPlacement == false || correctTechnique == false
            ? OSCEExaminationStatus.Incorrect
            : OSCEExaminationStatus.Completed;
        SaveNow();
        return true;
    }

    public bool MarkInstrumentExaminationNotCompleted(string recordId, string reason = null)
    {
        OSCEExaminationRecord record = FindRecord(recordId);
        if (record == null || record.completionStatus != OSCEExaminationStatus.Started)
            return false;

        record.completionStatus = OSCEExaminationStatus.NotCompleted;
        record.completedAtUtc = UtcNow();
        record.actualFindings = Clean(reason);
        SaveNow();
        return true;
    }

    public string RegisterPulseOximeterAvailability(bool isAvailable, string reason = null)
    {
        return RegisterInstrumentAvailability(
            OSCEInstrumentId.PulseOximeter, OSCEExaminationType.PulseOximetry,
            "finger", isAvailable, reason);
    }

    public string BeginPulseOximeterExamination(string anatomicalLocation = "finger")
    {
        return BeginInstrumentExamination(
            OSCEInstrumentId.PulseOximeter, OSCEExaminationType.PulseOximetry,
            anatomicalLocation);
    }

    public bool CompletePulseOximeterExamination(
        string recordId, string findings, bool? correctPlacement = null, bool? correctTechnique = null)
    {
        return CompleteInstrumentExamination(
            recordId, findings, correctPlacement, correctTechnique);
    }

    public string RegisterBloodPressureAvailability(bool isAvailable, string reason = null)
    {
        return RegisterInstrumentAvailability(
            OSCEInstrumentId.BloodPressureMonitor, OSCEExaminationType.BloodPressure,
            "upper_arm", isAvailable, reason);
    }

    public string BeginBloodPressureExamination(string anatomicalLocation = "upper_arm")
    {
        return BeginInstrumentExamination(
            OSCEInstrumentId.BloodPressureMonitor, OSCEExaminationType.BloodPressure,
            anatomicalLocation);
    }

    public bool CompleteBloodPressureExamination(
        string recordId, string findings, bool? correctPlacement = null, bool? correctTechnique = null)
    {
        return CompleteInstrumentExamination(
            recordId, findings, correctPlacement, correctTechnique);
    }

    public string RegisterEcgAvailability(bool isAvailable, string reason = null)
    {
        return RegisterInstrumentAvailability(
            OSCEInstrumentId.Ecg, OSCEExaminationType.Electrocardiogram,
            "chest_and_limbs", isAvailable, reason);
    }

    public string BeginEcgExamination(string anatomicalLocation = "chest_and_limbs")
    {
        return BeginInstrumentExamination(
            OSCEInstrumentId.Ecg, OSCEExaminationType.Electrocardiogram,
            anatomicalLocation);
    }

    public bool CompleteEcgExamination(
        string recordId, string findings, bool? correctPlacement = null, bool? correctTechnique = null)
    {
        return CompleteInstrumentExamination(
            recordId, findings, correctPlacement, correctTechnique);
    }

    public string RegisterStethoscopeCardiacAvailability(bool isAvailable, string reason = null)
    {
        return RegisterInstrumentAvailability(
            OSCEInstrumentId.Stethoscope, OSCEExaminationType.CardiacAuscultation,
            "cardiac_valve_areas", isAvailable, reason);
    }

    public string BeginStethoscopeCardiacExamination(
        string anatomicalLocation = "cardiac_valve_areas")
    {
        return BeginInstrumentExamination(
            OSCEInstrumentId.Stethoscope, OSCEExaminationType.CardiacAuscultation,
            anatomicalLocation);
    }

    public string RegisterStethoscopeRespiratoryAvailability(bool isAvailable, string reason = null)
    {
        return RegisterInstrumentAvailability(
            OSCEInstrumentId.Stethoscope, OSCEExaminationType.RespiratoryAuscultation,
            "lung_fields", isAvailable, reason);
    }

    public string BeginStethoscopeRespiratoryExamination(
        string anatomicalLocation = "lung_fields")
    {
        return BeginInstrumentExamination(
            OSCEInstrumentId.Stethoscope, OSCEExaminationType.RespiratoryAuscultation,
            anatomicalLocation);
    }

    public bool CompleteStethoscopeExamination(
        string recordId, string findings, bool? correctPlacement = null, bool? correctTechnique = null)
    {
        return CompleteInstrumentExamination(
            recordId, findings, correctPlacement, correctTechnique);
    }

    public void EndSession(string stationCompletionStatus)
    {
        if (currentSession == null)
            return;

        if (string.IsNullOrEmpty(currentSession.endedAtUtc))
        {
            RecordSkippedAvailableExaminations();
            currentSession.endedAtUtc = UtcNow();
        }

        currentSession.stationCompletionStatus = string.IsNullOrWhiteSpace(stationCompletionStatus)
            ? "completed"
            : stationCompletionStatus.Trim();
        SaveNow();
        Debug.Log("OSCE_EXAMINATION_LOG_SAVED: " + lastSavedPath);
    }

    public string GetStructuredJson()
    {
        return currentSession == null
            ? string.Empty
            : JsonUtility.ToJson(currentSession, true);
    }

    public void SaveNow()
    {
        if (currentSession == null)
            return;

        try
        {
            string directory = Path.Combine(Application.persistentDataPath, outputFolderName);
            Directory.CreateDirectory(directory);

            if (string.IsNullOrEmpty(lastSavedPath))
            {
                string fileName =
                    $"osce_examination_{currentSession.sessionId}.json";
                lastSavedPath = Path.Combine(directory, fileName);
            }

            File.WriteAllText(lastSavedPath, GetStructuredJson());
        }
        catch (Exception exception)
        {
            Debug.LogError("OSCE examination log could not be saved: " + exception.Message);
        }
    }

    private void AddRecord(string action, string completionStatus, string actualFindings)
    {
        if (currentSession == null)
        {
            Debug.LogWarning(
                "OSCE examination event ignored because the station session has not started.");
            return;
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            Debug.LogWarning("OSCE examination event ignored because its action was empty.");
            return;
        }

        currentSession.records.Add(new OSCEExaminationRecord
        {
            recordId = Guid.NewGuid().ToString("N"),
            action = action.Trim(),
            timestampUtc = UtcNow(),
            completionStatus = completionStatus,
            sessionId = currentSession.sessionId,
            editorOnlyTestData = currentSession.editorOnlyTestData,
            actualFindings = string.IsNullOrWhiteSpace(actualFindings)
                ? string.Empty
                : actualFindings.Trim()
        });

        SaveNow();
    }

    private OSCEExaminationRecord CreateStructuredRecord(
        string instrumentUsed,
        string examinationType,
        string anatomicalLocation,
        string completionStatus,
        string findings,
        string timestampUtc)
    {
        string cleanInstrument = instrumentUsed.Trim();
        string cleanType = examinationType.Trim();
        string cleanLocation = Clean(anatomicalLocation);
        return new OSCEExaminationRecord
        {
            recordId = Guid.NewGuid().ToString("N"),
            sessionId = currentSession.sessionId,
            action = BuildAction(cleanInstrument, cleanType, cleanLocation),
            instrumentUsed = cleanInstrument,
            examinationType = cleanType,
            anatomicalLocation = cleanLocation,
            timestampUtc = timestampUtc,
            completionStatus = completionStatus,
            actualFindings = Clean(findings),
            availabilityStatus = completionStatus == OSCEExaminationStatus.Unavailable
                ? OSCEExaminationStatus.Unavailable
                : OSCEExaminationStatus.Available,
            placementStatus = OSCEExaminationDetectionStatus.NotDetected,
            techniqueStatus = OSCEExaminationDetectionStatus.NotDetected,
            rubricCriterionId = OSCEExaminationRubricMap.GetCriterionId(
                cleanInstrument, cleanType),
            editorOnlyTestData = currentSession.editorOnlyTestData
        };
    }

    private bool CanRecordStructuredEvent(string instrumentUsed, string examinationType)
    {
        if (currentSession == null)
        {
            Debug.LogWarning(
                "OSCE examination event ignored because the station session has not started.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(instrumentUsed) ||
            string.IsNullOrWhiteSpace(examinationType))
        {
            Debug.LogWarning(
                "OSCE examination event ignored because instrument or examination type was empty.");
            return false;
        }
        return true;
    }

    private OSCEExaminationRecord FindRecord(string recordId)
    {
        if (currentSession?.records == null || string.IsNullOrWhiteSpace(recordId))
            return null;
        return currentSession.records.Find(record =>
            record != null && record.recordId == recordId &&
            (string.IsNullOrEmpty(record.sessionId) || record.sessionId == currentSession.sessionId));
    }

    private OSCEExaminationRecord FindAvailabilityRecord(
        string instrumentUsed, string examinationType, string anatomicalLocation)
    {
        if (currentSession?.records == null)
            return null;
        return currentSession.records.Find(record =>
            MatchesInstrumentType(record, instrumentUsed, examinationType) &&
            (record.completionStatus == OSCEExaminationStatus.Available ||
             record.completionStatus == OSCEExaminationStatus.Unavailable));
    }

    private OSCEExaminationRecord FindActiveAttempt(
        string instrumentUsed, string examinationType, string anatomicalLocation)
    {
        if (currentSession?.records == null)
            return null;
        return currentSession.records.Find(record =>
            MatchesPath(record, instrumentUsed, examinationType, anatomicalLocation) &&
            record.completionStatus == OSCEExaminationStatus.Started);
    }

    private bool IsRegisteredUnavailable(
        string instrumentUsed, string examinationType, string anatomicalLocation)
    {
        OSCEExaminationRecord availability = FindAvailabilityRecord(
            instrumentUsed, examinationType, anatomicalLocation);
        return availability != null &&
               availability.completionStatus == OSCEExaminationStatus.Unavailable;
    }

    private void RecordSkippedAvailableExaminations()
    {
        if (currentSession?.records == null)
            return;

        var availabilityRecords = new List<OSCEExaminationRecord>(currentSession.records);
        foreach (OSCEExaminationRecord available in availabilityRecords)
        {
            if (available == null ||
                available.completionStatus != OSCEExaminationStatus.Available)
                continue;

            bool attempted = currentSession.records.Exists(record =>
                record != available &&
                MatchesInstrumentType(record, available.instrumentUsed,
                    available.examinationType) &&
                record.completionStatus != OSCEExaminationStatus.Available &&
                record.completionStatus != OSCEExaminationStatus.Unavailable &&
                record.completionStatus != OSCEExaminationStatus.Skipped);
            bool alreadySkipped = currentSession.records.Exists(record =>
                record != available &&
                MatchesInstrumentType(record, available.instrumentUsed,
                    available.examinationType) &&
                record.completionStatus == OSCEExaminationStatus.Skipped);
            if (attempted || alreadySkipped)
                continue;

            currentSession.records.Add(CreateStructuredRecord(
                available.instrumentUsed,
                available.examinationType,
                available.anatomicalLocation,
                OSCEExaminationStatus.Skipped,
                "Available examination was not attempted.",
                UtcNow()));
        }
    }

    private static bool MatchesPath(
        OSCEExaminationRecord record,
        string instrumentUsed,
        string examinationType,
        string anatomicalLocation)
    {
        return record != null &&
               string.Equals(record.instrumentUsed, Clean(instrumentUsed),
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(record.examinationType, Clean(examinationType),
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(record.anatomicalLocation, Clean(anatomicalLocation),
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesInstrumentType(
        OSCEExaminationRecord record, string instrumentUsed, string examinationType)
    {
        return record != null &&
               string.Equals(record.instrumentUsed, Clean(instrumentUsed),
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(record.examinationType, Clean(examinationType),
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string DetectionStatus(bool? detectedCorrectly)
    {
        if (!detectedCorrectly.HasValue)
            return OSCEExaminationDetectionStatus.NotDetected;
        return detectedCorrectly.Value
            ? OSCEExaminationDetectionStatus.Correct
            : OSCEExaminationDetectionStatus.Incorrect;
    }

    private static string BuildAction(
        string instrumentUsed, string examinationType, string anatomicalLocation)
    {
        return string.IsNullOrEmpty(anatomicalLocation)
            ? instrumentUsed + ": " + examinationType
            : instrumentUsed + ": " + examinationType + " at " + anatomicalLocation;
    }

    private static string Clean(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }

    private static string UtcNow()
    {
        return DateTime.UtcNow.ToString("O");
    }

#if UNITY_EDITOR
    public void BeginEditorOnlyTestSession(string caseLabel = "EDITOR TEST ONLY")
    {
        BeginSession(caseLabel);
        if (currentSession == null)
            return;

        currentSession.editorOnlyTestData = true;
        SaveNow();
    }

    [ContextMenu("Examination Log/Editor Test: Record Selection Only")]
    private void RecordEditorOnlySelection()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("Enter Play mode before running the examination-log selection test.");
            return;
        }

        if (currentSession == null)
            BeginSession("EDITOR TEST ONLY");

        RecordExaminationSelected("[EDITOR TEST] Examination selection");
        Debug.Log(
            "OSCE_EXAMINATION_LOG_EDITOR_TEST: selection recorded with status 'selected', not 'completed'. " +
            lastSavedPath);
    }
#endif

    private void OnDisable()
    {
        SaveNow();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
            SaveNow();
    }

    private void OnApplicationQuit()
    {
        SaveNow();
    }
}
