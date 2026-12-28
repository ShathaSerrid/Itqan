using System;
using System.Collections.Generic;
using System.IO;
using Convai.Domain.Models;
using Convai.Runtime.Components;
using Convai.Runtime.Facades;
using UnityEngine;

[Serializable]
public sealed class OSCEConversationTurnRecord
{
    public string turnId;
    public string speaker;
    public string speakerDisplayName;
    public string text;
    public long sequence;
    public string timestampUtc;
    public string committedAtUtc;
    public bool wasInterrupted;
}

[Serializable]
public sealed class OSCEEvaluationSessionRecord
{
    public string schemaVersion = "1.0";
    public string sessionId;
    public string caseId;
    public string rubricVersion;
    public string consultationEndedAtUtc;
    public string reasoningCompletionReason;
    public List<OSCEReasoningAnswer> reasoningAnswers = new List<OSCEReasoningAnswer>();
    public string startedAtUtc;
    public string endedAtUtc;
    public List<OSCEConversationTurnRecord> conversationTranscript =
        new List<OSCEConversationTurnRecord>();
    public List<OSCEExaminationRecord> examinationRecords =
        new List<OSCEExaminationRecord>();
    public string completionStatus;
    public string completionReason;
    public string transcriptCollectionStatus;
    public string examinationDataStatus;
    public string examinationSystemStatus;
    public bool editorOnlyTestData;
    // Saved only by Unity locally. The evaluator derives ownership from its access token.
    [Newtonsoft.Json.JsonIgnore] public string localAccountScope;
}

/// <summary>
/// Builds the evaluator input for one station from Convai's committed transcript
/// and the existing structured examination log. This component intentionally
/// performs no scoring and makes no external API calls.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OSCEExaminationLog))]
public sealed class OSCEEvaluationSessionData : MonoBehaviour
{
    [SerializeField] private string outputFolderName = "OSCEEvaluationSessions";
    [SerializeField, Min(0.1f)] private float convaiRetryIntervalSeconds = 0.5f;

    private readonly Dictionary<string, OSCEConversationTurnRecord> turnsById =
        new Dictionary<string, OSCEConversationTurnRecord>();

    private OSCEExaminationLog examinationLog;
    private OSCEEvaluationSessionRecord currentSession;
    private ConvaiTranscripts activeTranscripts;
    private IDisposable transcriptSubscription;
    private DateTime sessionStartedUtc;
    private float nextConvaiRetryTime;
    private bool collecting;
    private bool convaiWasAvailable;
    private string lastSavedPath;

    public OSCEEvaluationSessionRecord CurrentSession => currentSession;
    public string LastSavedPath => lastSavedPath;
    public event Action<OSCEEvaluationSessionRecord> SessionCompleted;

    private void Awake()
    {
        examinationLog = GetComponent<OSCEExaminationLog>();
    }

    public void BeginSession(
        OSCEExaminationSession examinationSession,
        string caseId,
        string examinationSystemStatus = "not_instrumented",
        string localAccountScope = null)
    {
        DisposeTranscriptSubscription();
        turnsById.Clear();
        lastSavedPath = string.Empty;
        collecting = true;
        convaiWasAvailable = false;

        sessionStartedUtc = ParseUtcOrNow(examinationSession?.startedAtUtc);
        currentSession = new OSCEEvaluationSessionRecord
        {
            localAccountScope = localAccountScope,
            sessionId = examinationSession?.sessionId ?? "unlinked_" + Guid.NewGuid().ToString("N"),
            caseId = !string.IsNullOrWhiteSpace(examinationSession?.caseLabel)
                ? examinationSession.caseLabel.Trim()
                : NormalizedOrFallback(caseId, "Unspecified case"),
            startedAtUtc = sessionStartedUtc.ToString("O"),
            endedAtUtc = string.Empty,
            completionStatus = "in_progress",
            completionReason = string.Empty,
            transcriptCollectionStatus = "waiting_for_convai",
            examinationDataStatus = examinationSession == null ? "missing" : "captured",
            examinationSystemStatus = NormalizedOrFallback(
                examinationSystemStatus, "not_instrumented"),
            editorOnlyTestData = false
        };

        SnapshotExamination(examinationSession);
        TryAttachToConvai();
        SaveNow();
    }

    public void CompleteSession(
        OSCEExaminationSession examinationSession,
        string completionStatus,
        string completionReason,
        bool deferEvaluation = false)
    {
        if (currentSession == null)
        {
            BeginSession(examinationSession, examinationSession?.caseLabel);
        }

        // Take a final canonical snapshot before station-completion listeners can
        // stop Convai and dispose its transcript facade.
        TryAttachToConvai();
        SynchronizeCommittedTurns();
        SnapshotExamination(examinationSession);
        RebuildOrderedTranscript();

        currentSession.endedAtUtc = !string.IsNullOrWhiteSpace(examinationSession?.endedAtUtc)
            ? examinationSession.endedAtUtc
            : DateTime.UtcNow.ToString("O");
        currentSession.completionStatus =
            NormalizedOrFallback(completionStatus, "completed");
        currentSession.completionReason =
            NormalizedOrFallback(completionReason, "unspecified");
        currentSession.transcriptCollectionStatus = turnsById.Count > 0
            ? "captured"
            : convaiWasAvailable ? "empty" : "convai_unavailable";

        collecting = false;
        DisposeTranscriptSubscription();
        if (deferEvaluation)
        {
            currentSession.rubricVersion = OSCEV3Configuration.Version;
            currentSession.consultationEndedAtUtc = currentSession.endedAtUtc;
            currentSession.completionStatus = "reasoning_pending";
        }
        SaveNow();
        Debug.Log("OSCE_EVALUATION_SESSION_SAVED: " + lastSavedPath);
        if (!deferEvaluation) SessionCompleted?.Invoke(currentSession);
    }

    /// <summary>The student left early: keep the record, but never offer it for evaluation.</summary>
    internal void AbandonSession(string reason)
    {
        if (currentSession == null || currentSession.completionStatus == "completed") return;
        if (string.IsNullOrEmpty(currentSession.endedAtUtc))
            currentSession.endedAtUtc = DateTime.UtcNow.ToString("O");
        currentSession.completionStatus = "exited_early";
        currentSession.completionReason = reason;
        collecting = false;
        SaveNow();
        DisposeTranscriptSubscription();
    }

    internal bool SubmitReasoning(List<OSCEReasoningAnswer> answers, bool timedOut)
    {
        if (currentSession?.completionStatus != "reasoning_pending") return false;
        currentSession.reasoningAnswers = new List<OSCEReasoningAnswer>(answers);
        currentSession.reasoningCompletionReason = timedOut ? "timer_expired" : "submitted";
        currentSession.endedAtUtc = DateTime.UtcNow.ToString("O");
        currentSession.completionStatus = "completed";
        if (!SaveRecord(currentSession, ref lastSavedPath))
        {
            currentSession.completionStatus = "reasoning_pending";
            return false;
        }
        SessionCompleted?.Invoke(currentSession);
        return true;
    }

    public void SaveNow()
    {
        if (currentSession == null)
            return;

        if (currentSession.rubricVersion != OSCEV3Configuration.Version)
        {
            SnapshotExamination(examinationLog != null ? examinationLog.CurrentSession : null);
            RebuildOrderedTranscript();
        }
        SaveRecord(currentSession, ref lastSavedPath);
    }

    private void Update()
    {
        if (!collecting)
            return;

        if (transcriptSubscription != null)
        {
            ConvaiManager manager = ConvaiManager.ActiveManager;
            if (manager != null &&
                manager.TryGetTranscripts(out ConvaiTranscripts currentTranscripts) &&
                ReferenceEquals(currentTranscripts, activeTranscripts))
                return;

            // Convai can replace its transcript facade after a reconnect. Keep
            // the turns already captured and subscribe to the replacement.
            DisposeTranscriptSubscription();
            currentSession.transcriptCollectionStatus = "waiting_for_convai";
        }

        if (Time.unscaledTime < nextConvaiRetryTime)
            return;

        nextConvaiRetryTime = Time.unscaledTime + convaiRetryIntervalSeconds;
        TryAttachToConvai();
    }

    private bool TryAttachToConvai()
    {
        if (!collecting || transcriptSubscription != null)
            return transcriptSubscription != null;

        ConvaiManager manager = ConvaiManager.ActiveManager;
        if (manager == null || !manager.TryGetTranscripts(out ConvaiTranscripts transcripts) ||
            transcripts == null)
            return false;

        activeTranscripts = transcripts;
        convaiWasAvailable = true;
        currentSession.transcriptCollectionStatus = "capturing";
        transcriptSubscription = activeTranscripts.SubscribeCommitted(
            OnTranscriptChanged,
            new TranscriptSubscriptionOptions { ReplayExisting = true });
        SynchronizeCommittedTurns();
        return true;
    }

    private void OnTranscriptChanged(TranscriptChange change)
    {
        if (!collecting || change?.Turn == null)
            return;

        CaptureCommittedTurn(change.Turn);
        SaveNow();
    }

    private void SynchronizeCommittedTurns()
    {
        if (activeTranscripts == null)
            return;

        try
        {
            IReadOnlyList<TranscriptTurn> committedTurns =
                activeTranscripts.CurrentTimeline.CommittedTurns;
            for (int i = 0; i < committedTurns.Count; i++)
                CaptureCommittedTurn(committedTurns[i]);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "OSCE transcript final snapshot was unavailable: " + exception.Message);
        }
    }

    private void CaptureCommittedTurn(TranscriptTurn turn)
    {
        if (turn == null || !turn.IsCommitted || turn.Speaker == null)
            return;

        string speaker;
        switch (turn.Speaker.Type)
        {
            case TranscriptSpeakerType.Player:
                speaker = "student";
                break;
            case TranscriptSpeakerType.Character:
                speaker = "patient";
                break;
            default:
                return;
        }

        DateTime turnStartedUtc = turn.StartedAtUtc.ToUniversalTime();
        if (turnStartedUtc < sessionStartedUtc)
            return;

        string turnId = string.IsNullOrWhiteSpace(turn.Id)
            ? speaker + "_" + turn.RoomSequence
            : turn.Id;

        turnsById[turnId] = new OSCEConversationTurnRecord
        {
            turnId = turnId,
            speaker = speaker,
            speakerDisplayName = turn.Speaker.DisplayName ?? string.Empty,
            text = turn.DisplayText ?? string.Empty,
            sequence = turn.RoomSequence,
            timestampUtc = turnStartedUtc.ToString("O"),
            committedAtUtc = turn.CommittedAtUtc.HasValue
                ? turn.CommittedAtUtc.Value.ToUniversalTime().ToString("O")
                : string.Empty,
            wasInterrupted = turn.WasInterrupted
        };
    }

    private void SnapshotExamination(OSCEExaminationSession examinationSession)
    {
        if (currentSession == null)
            return;

        if (examinationSession == null)
        {
            currentSession.examinationDataStatus = "missing";
            currentSession.examinationRecords.Clear();
            return;
        }

        if (!string.Equals(currentSession.sessionId, examinationSession.sessionId,
                StringComparison.Ordinal))
        {
            currentSession.sessionId = examinationSession.sessionId;
            lastSavedPath = string.Empty;
        }

        currentSession.caseId = examinationSession.caseLabel;
        currentSession.startedAtUtc = examinationSession.startedAtUtc;
        currentSession.examinationDataStatus = "captured";
        currentSession.examinationRecords.Clear();

        if (examinationSession.records == null)
            return;

        for (int i = 0; i < examinationSession.records.Count; i++)
        {
            OSCEExaminationRecord source = examinationSession.records[i];
            if (source == null)
                continue;

            currentSession.examinationRecords.Add(new OSCEExaminationRecord
            {
                recordId = source.recordId,
                action = source.action,
                timestampUtc = source.timestampUtc,
                completionStatus = source.completionStatus,
                actualFindings = source.actualFindings,
                sessionId = source.sessionId,
                instrumentUsed = source.instrumentUsed,
                examinationType = source.examinationType,
                anatomicalLocation = source.anatomicalLocation,
                startedAtUtc = source.startedAtUtc,
                completedAtUtc = source.completedAtUtc,
                availabilityStatus = source.availabilityStatus,
                placementStatus = source.placementStatus,
                techniqueStatus = source.techniqueStatus,
                rubricCriterionId = source.rubricCriterionId,
                editorOnlyTestData = source.editorOnlyTestData
            });
        }

        UpdateExaminationInstrumentationStatus();
    }

    private void UpdateExaminationInstrumentationStatus()
    {
        if (currentSession?.examinationRecords == null)
            return;

        var availableCriteria = new HashSet<string>(StringComparer.Ordinal);
        var unavailableCriteria = new HashSet<string>(StringComparer.Ordinal);
        foreach (OSCEExaminationRecord record in currentSession.examinationRecords)
        {
            if (record == null ||
                (string.IsNullOrWhiteSpace(record.instrumentUsed) &&
                 string.IsNullOrWhiteSpace(record.examinationType)))
                continue;

            // Coverage is determined by the explicit availability registrations,
            // never by whether the student completed, skipped or interrupted an
            // available examination. Context-only tools are intentionally
            // unmapped and therefore do not inflate physical-rubric coverage.
            if (record.completionStatus != OSCEExaminationStatus.Available &&
                record.completionStatus != OSCEExaminationStatus.Unavailable)
                continue;

            string criterionId = OSCEExaminationRubricMap.GetCriterionId(record);
            if (string.IsNullOrEmpty(criterionId))
                continue;

            if (record.completionStatus == OSCEExaminationStatus.Unavailable ||
                record.availabilityStatus == OSCEExaminationStatus.Unavailable)
                unavailableCriteria.Add(criterionId);
            else
                availableCriteria.Add(criterionId);
        }

        if (availableCriteria.Count == 0 && unavailableCriteria.Count == 0)
            return;

        bool allRubricCriteriaAvailable = unavailableCriteria.Count == 0;
        for (int index = 1; index <= 11 && allRubricCriteriaAvailable; index++)
            allRubricCriteriaAvailable &= availableCriteria.Contains(
                "P" + index.ToString("00"));

        currentSession.examinationSystemStatus = allRubricCriteriaAvailable
            ? "instrumented"
            : availableCriteria.Count > 0
                ? "partially_instrumented"
                : "unavailable";
    }

    private void RebuildOrderedTranscript()
    {
        currentSession.conversationTranscript.Clear();
        foreach (OSCEConversationTurnRecord turn in turnsById.Values)
            currentSession.conversationTranscript.Add(turn);

        currentSession.conversationTranscript.Sort((left, right) =>
        {
            int sequenceComparison = left.sequence.CompareTo(right.sequence);
            return sequenceComparison != 0
                ? sequenceComparison
                : string.CompareOrdinal(left.turnId, right.turnId);
        });
    }

    private void DisposeTranscriptSubscription()
    {
        transcriptSubscription?.Dispose();
        transcriptSubscription = null;
        activeTranscripts = null;
    }

    private void OnDisable()
    {
        SaveNow();
        DisposeTranscriptSubscription();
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

    private bool SaveRecord(OSCEEvaluationSessionRecord record, ref string path)
    {
        try
        {
            string directory = Path.Combine(Application.persistentDataPath, outputFolderName);
            if (!string.IsNullOrEmpty(record.localAccountScope))
                directory = Path.Combine(directory, record.localAccountScope);
            Directory.CreateDirectory(directory);

            if (string.IsNullOrEmpty(path))
            {
                string safeSessionId = string.IsNullOrWhiteSpace(record.sessionId)
                    ? Guid.NewGuid().ToString("N")
                    : record.sessionId;
                path = Path.Combine(directory, "osce_session_" + safeSessionId + ".json");
            }

            string temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonUtility.ToJson(record, true));
            if (File.Exists(path)) File.Replace(temporaryPath, path, null);
            else File.Move(temporaryPath, path);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError("OSCE evaluation session could not be saved: " + exception.Message);
            return false;
        }
    }

    private static DateTime ParseUtcOrNow(string value)
    {
        return DateTime.TryParse(
            value,
            null,
            System.Globalization.DateTimeStyles.RoundtripKind,
            out DateTime parsed)
            ? parsed.ToUniversalTime()
            : DateTime.UtcNow;
    }

    private static string NormalizedOrFallback(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

#if UNITY_EDITOR
    [ContextMenu("Evaluation Session/Editor Test: Save Sample JSON")]
    private void SaveEditorOnlySampleJson()
    {
        DateTime started = DateTime.UtcNow.AddMinutes(-1);
        var sample = new OSCEEvaluationSessionRecord
        {
            sessionId = "editor_test_" + Guid.NewGuid().ToString("N"),
            caseId = "EDITOR TEST ONLY",
            startedAtUtc = started.ToString("O"),
            endedAtUtc = DateTime.UtcNow.ToString("O"),
            completionStatus = "editor_test_completed",
            completionReason = "editor_only_test",
            transcriptCollectionStatus = "editor_test_data",
            examinationDataStatus = "editor_test_data",
            examinationSystemStatus = "instrumented",
            editorOnlyTestData = true
        };

        sample.conversationTranscript.Add(new OSCEConversationTurnRecord
        {
            turnId = "editor_test_student_1",
            speaker = "student",
            speakerDisplayName = "[EDITOR TEST] Student",
            text = "[EDITOR TEST] Sample student transcript turn.",
            sequence = 1,
            timestampUtc = started.AddSeconds(5).ToString("O"),
            committedAtUtc = started.AddSeconds(6).ToString("O")
        });
        sample.conversationTranscript.Add(new OSCEConversationTurnRecord
        {
            turnId = "editor_test_patient_2",
            speaker = "patient",
            speakerDisplayName = "[EDITOR TEST] Patient",
            text = "[EDITOR TEST] Sample patient transcript turn.",
            sequence = 2,
            timestampUtc = started.AddSeconds(8).ToString("O"),
            committedAtUtc = started.AddSeconds(9).ToString("O")
        });
        sample.examinationRecords.Add(new OSCEExaminationRecord
        {
            recordId = "editor_test_exam_selected_1",
            action = "[EDITOR TEST] Vital Signs",
            timestampUtc = started.AddSeconds(20).ToString("O"),
            completionStatus = "selected",
            actualFindings = string.Empty
        });
        sample.examinationRecords.Add(new OSCEExaminationRecord
        {
            recordId = "editor_test_exam_finding_2",
            action = "[EDITOR TEST] Vital Signs",
            timestampUtc = started.AddSeconds(30).ToString("O"),
            completionStatus = "finding_recorded",
            actualFindings = "[EDITOR TEST] Sample finding for JSON validation only."
        });

        string samplePath = string.Empty;
        SaveRecord(sample, ref samplePath);
        Debug.Log("OSCE_EDITOR_TEST_EVALUATION_SESSION_SAVED: " + samplePath);
    }
#endif
}
