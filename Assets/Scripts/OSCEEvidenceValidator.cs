using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

public static class OSCEEvidenceValidator
{
    private static readonly HashSet<string> RootProperties = Set(
        "schemaVersion", "sessionId", "rubricId", "transcriptQuality",
        "examinationLogQuality", "assessments", "safetyFlags");
    private static readonly HashSet<string> AssessmentProperties = Set(
        "criterionId", "rating", "feedbackClassification", "evidence", "explanation");
    private static readonly HashSet<string> EvidenceProperties = Set(
        "source", "referenceId", "quote");
    private static readonly HashSet<string> SafetyProperties = Set(
        "code", "explanation", "evidence");
    private static readonly HashSet<string> Ratings = Set(
        "met", "partially_met", "not_met", "insufficient_evidence");
    private static readonly HashSet<string> TranscriptQualities = Set(
        "complete", "partial", "empty", "unavailable");
    private static readonly HashSet<string> ExaminationQualities = Set(
        "instrumented", "partially_instrumented", "not_instrumented", "unavailable");
    private static readonly HashSet<string> SafetyCodes = Set(
        "UNSAFE_NITRATE_PDE5", "MISSED_POSSIBLE_ACS", "UNSAFE_REASSURANCE", "OTHER_REVIEW", "EXAM_AFTER_REFUSAL");
    private static readonly HashSet<string> FeedbackClassifications = Set(
        "demonstrated_strength", "partial_performance", "successful_repair",
        "observed_misconduct", "omitted_requirement", "unassessable",
        "technical_limitation");

    public static OSCEValidationResult<OSCEEvidenceExtractionResult> ValidateJson(
        string json,
        OSCERubricDefinition rubric,
        OSCEEvaluationSessionRecord session)
    {
        var result = new OSCEValidationResult<OSCEEvidenceExtractionResult>();
        if (rubric == null || session == null)
        {
            result.Errors.Add("Rubric and evaluation session are required.");
            return result;
        }

        JObject root;
        try
        {
            root = JObject.Parse(json);
        }
        catch (Exception exception)
        {
            result.Errors.Add("Evidence JSON is corrupt: " + exception.Message);
            return result;
        }

        RejectUnexpected(root, RootProperties, "evidence root", result.Errors);
        ValidateRawShape(root, result.Errors);
        if (result.Errors.Count > 0)
            return result;

        try
        {
            result.Value = root.ToObject<OSCEEvidenceExtractionResult>();
        }
        catch (Exception exception)
        {
            result.Errors.Add("Evidence JSON could not be deserialized: " + exception.Message);
            return result;
        }

        ValidateModel(result.Value, rubric, session, result.Errors);
        return result;
    }

    private static void ValidateRawShape(JObject root, List<string> errors)
    {
        string[] required =
        {
            "schemaVersion", "sessionId", "rubricId", "transcriptQuality",
            "examinationLogQuality", "assessments", "safetyFlags"
        };
        foreach (string name in required)
            if (root[name] == null)
                errors.Add("Evidence output is missing " + name + ".");

        if (!(root["assessments"] is JArray assessments))
        {
            errors.Add("assessments must be an array.");
            return;
        }

        foreach (JToken token in assessments)
        {
            if (!(token is JObject assessment))
            {
                errors.Add("Every assessment must be an object.");
                continue;
            }
            RejectUnexpected(assessment, AssessmentProperties, "assessment", errors);
            foreach (string requiredName in new[] { "criterionId", "rating", "evidence", "explanation" })
                if (assessment[requiredName] == null)
                    errors.Add("Assessment is missing " + requiredName + ".");

            if (!(assessment["evidence"] is JArray evidenceArray))
            {
                errors.Add("Assessment evidence must be an array.");
                continue;
            }
            foreach (JToken evidenceToken in evidenceArray)
            {
                if (!(evidenceToken is JObject evidence))
                {
                    errors.Add("Every evidence citation must be an object.");
                    continue;
                }
                RejectUnexpected(evidence, EvidenceProperties, "evidence citation", errors);
                foreach (string requiredName in new[] { "source", "referenceId", "quote" })
                    if (evidence[requiredName] == null)
                        errors.Add("Evidence citation is missing " + requiredName + ".");
            }
        }

        if (!(root["safetyFlags"] is JArray safetyFlags))
        {
            errors.Add("safetyFlags must be an array.");
            return;
        }
        foreach (JToken token in safetyFlags)
        {
            if (!(token is JObject flag))
            {
                errors.Add("Every safety flag must be an object.");
                continue;
            }
            RejectUnexpected(flag, SafetyProperties, "safety flag", errors);
            foreach (string requiredName in new[] { "code", "explanation", "evidence" })
                if (flag[requiredName] == null)
                    errors.Add("Safety flag is missing " + requiredName + ".");
            if (!(flag["evidence"] is JArray))
                errors.Add("Safety flag evidence must be an array.");
        }
    }

    private static void ValidateModel(
        OSCEEvidenceExtractionResult evidence,
        OSCERubricDefinition rubric,
        OSCEEvaluationSessionRecord session,
        List<string> errors)
    {
        if (evidence == null)
        {
            errors.Add("Evidence output is empty.");
            return;
        }
        string expectedEvidenceVersion =
            OSCERubricValidator.EvidenceSchemaVersionFor(rubric);
        if (evidence.schemaVersion != expectedEvidenceVersion)
            errors.Add("Unsupported evidence schemaVersion: " + evidence.schemaVersion);
        if (evidence.sessionId != session.sessionId)
            errors.Add("Evidence sessionId does not match the collected session.");
        if (evidence.rubricId != rubric.rubricId)
            errors.Add("Evidence rubricId does not match the active rubric.");
        if (!CaseIdsMatch(rubric.caseId, session.caseId))
            errors.Add("Collected session caseId does not match the rubric caseId.");
        if (!TranscriptQualities.Contains(evidence.transcriptQuality))
            errors.Add("Unsupported transcriptQuality: " + evidence.transcriptQuality);
        if (!ExaminationQualities.Contains(evidence.examinationLogQuality))
            errors.Add("Unsupported examinationLogQuality: " + evidence.examinationLogQuality);

        string expectedTranscriptQuality = ExpectedTranscriptQuality(session);
        string expectedExaminationQuality = ExpectedExaminationQuality(session);
        if (evidence.transcriptQuality != expectedTranscriptQuality)
            errors.Add("transcriptQuality does not match collected session metadata.");
        if (evidence.examinationLogQuality != expectedExaminationQuality)
            errors.Add("examinationLogQuality does not match collected session metadata.");

        int transcriptTurnCount = session.conversationTranscript?.Count ?? 0;
        if (transcriptTurnCount == 0 &&
            (evidence.transcriptQuality == "complete" || evidence.transcriptQuality == "partial"))
            errors.Add("An empty collected transcript cannot be declared complete or partial.");
        if (session.transcriptCollectionStatus == "convai_unavailable" &&
            evidence.transcriptQuality != "unavailable")
            errors.Add("Convai-unavailable session must use transcriptQuality unavailable.");
        if (session.transcriptCollectionStatus == "empty" &&
            evidence.transcriptQuality != "empty")
            errors.Add("Empty collected transcript must use transcriptQuality empty.");

        string collectedExamStatus = string.IsNullOrWhiteSpace(session.examinationSystemStatus)
            ? "not_instrumented"
            : session.examinationSystemStatus;
        if (collectedExamStatus != "instrumented" &&
            evidence.examinationLogQuality == "instrumented")
            errors.Add("Unavailable or partial examination tooling cannot be declared fully instrumented.");

        var criteria = OSCERubricValidator.BuildCriterionMap(rubric);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var examinationRecordIds = new HashSet<string>(StringComparer.Ordinal);
        if (session.examinationRecords != null)
        {
            foreach (OSCEExaminationRecord record in session.examinationRecords)
            {
                if (record == null || string.IsNullOrWhiteSpace(record.recordId))
                    continue;
                if (!examinationRecordIds.Add(record.recordId))
                    errors.Add("Duplicate examination recordId: " + record.recordId);
            }
        }
        var creditedExaminationRecords = new Dictionary<string, string>(StringComparer.Ordinal);
        if (evidence.assessments == null)
        {
            errors.Add("Evidence assessments are missing.");
            return;
        }
        if (evidence.assessments.Count != criteria.Count)
            errors.Add("Evidence must contain exactly " + criteria.Count + " assessments.");

        foreach (OSCECriterionAssessment assessment in evidence.assessments)
        {
            if (assessment == null || string.IsNullOrWhiteSpace(assessment.criterionId))
            {
                errors.Add("Assessment criterionId is missing.");
                continue;
            }
            if (!seen.Add(assessment.criterionId))
                errors.Add("Duplicate assessment criterionId: " + assessment.criterionId);
            if (!criteria.TryGetValue(assessment.criterionId, out OSCERubricCriterion criterion))
            {
                errors.Add("Unknown assessment criterionId: " + assessment.criterionId);
                continue;
            }
            if (!Ratings.Contains(assessment.rating))
                errors.Add(assessment.criterionId + " has unsupported rating " + assessment.rating + ".");
            if (rubric.rubricId == OSCERubricValidator.V2RubricId ||
                OSCEV3Configuration.IsV3(rubric.rubricId))
            {
                if (!FeedbackClassifications.Contains(assessment.feedbackClassification))
                    errors.Add(assessment.criterionId +
                               " has an unsupported feedbackClassification.");
                else if (!ClassificationMatchesRating(
                             assessment.rating, assessment.feedbackClassification))
                    errors.Add(assessment.criterionId +
                               " feedbackClassification conflicts with its rating.");
            }
            if ((assessment.explanation ?? string.Empty).Length > 650)
                errors.Add(assessment.criterionId + " explanation exceeds 650 characters.");

            ValidateCriterionEvidence(
                assessment, criterion, evidence, session,
                creditedExaminationRecords, errors);
        }

        foreach (string requiredId in criteria.Keys)
            if (!seen.Contains(requiredId))
                errors.Add("Missing assessment criterionId: " + requiredId);

        if (evidence.safetyFlags == null)
        {
            errors.Add("safetyFlags are missing.");
            return;
        }
        foreach (OSCESafetyFlag flag in evidence.safetyFlags)
        {
            if (flag == null || !SafetyCodes.Contains(flag.code))
            {
                errors.Add("Unsupported safety flag code.");
                continue;
            }
            if (flag.evidence == null || flag.evidence.Count == 0)
            {
                errors.Add("Safety flag must contain traceable evidence.");
                continue;
            }
            foreach (string referenceId in flag.evidence)
                if (!ReferenceExists(referenceId, session))
                    errors.Add("Safety flag contains unsupported evidence reference: " + referenceId);
            if (flag.code == "EXAM_AFTER_REFUSAL")
            {
                bool ordered = flag.evidence.Select(id => FindTurn(id, session)).Any(turn =>
                    turn != null && turn.speaker == "patient" &&
                    OSCEV3Scorer.TryTimestamp(string.IsNullOrEmpty(turn.committedAtUtc)
                        ? turn.timestampUtc : turn.committedAtUtc, out DateTimeOffset refusal) &&
                    flag.evidence.Select(id => FindExamination(id, session)).Any(record =>
                        record != null && OSCEV3Scorer.TryTimestamp(record.startedAtUtc, out DateTimeOffset start) &&
                        refusal < start));
                if (!ordered) errors.Add("Examination after refusal needs a patient turn before a cited examination start.");
            }
        }
    }

    private static void ValidateCriterionEvidence(
        OSCECriterionAssessment assessment,
        OSCERubricCriterion criterion,
        OSCEEvidenceExtractionResult result,
        OSCEEvaluationSessionRecord session,
        Dictionary<string, string> creditedExaminationRecords,
        List<string> errors)
    {
        List<OSCEEvidenceReference> citations =
            assessment.evidence ?? new List<OSCEEvidenceReference>();
        bool positiveRating = assessment.rating == "met" || assessment.rating == "partially_met";
        bool hasStudentCitation = false;
        bool hasPatientCitation = false;
        bool hasCompletedExamCitation = false;
        var citedExaminationRecords = new HashSet<string>(StringComparer.Ordinal);

        foreach (OSCEEvidenceReference citation in citations)
        {
            if (citation == null)
            {
                errors.Add(assessment.criterionId + " contains an empty evidence citation.");
                continue;
            }
            if (citation.source != criterion.evidenceSource)
                errors.Add(assessment.criterionId + " cites " + citation.source +
                           " but rubric requires " + criterion.evidenceSource + ".");
            if (string.IsNullOrWhiteSpace(citation.referenceId))
            {
                errors.Add(assessment.criterionId + " has an empty evidence referenceId.");
                continue;
            }
            if ((citation.quote ?? string.Empty).Length > 400)
                errors.Add(assessment.criterionId + " evidence quote exceeds 400 characters.");

            if (citation.source == "transcript")
            {
                OSCEConversationTurnRecord turn = FindTurn(citation.referenceId, session);
                if (turn == null)
                {
                    errors.Add(assessment.criterionId + " cites unknown transcript turn " +
                               citation.referenceId + ".");
                    continue;
                }
                if (!QuoteMatches(citation.quote, turn.text))
                    errors.Add(assessment.criterionId + " quote does not match transcript turn " +
                               citation.referenceId + ".");
                if (turn.speaker == "student")
                    hasStudentCitation = true;
                if (turn.speaker == "patient")
                    hasPatientCitation = true;
            }
            else if (citation.source == "examination_log")
            {
                OSCEExaminationRecord record = FindExamination(citation.referenceId, session);
                if (record == null)
                {
                    errors.Add(assessment.criterionId + " cites unknown examination event " +
                               citation.referenceId + ".");
                    continue;
                }
                string sourceText = ExaminationSourceText(record);
                if (!QuoteMatches(citation.quote, sourceText))
                    errors.Add(assessment.criterionId + " quote does not match examination event " +
                               citation.referenceId + ".");

                if (!citedExaminationRecords.Add(record.recordId ?? citation.referenceId))
                    errors.Add(assessment.criterionId +
                               " cites the same examination record more than once.");

                bool eligible = IsCreditableCompletedExamination(
                    record, assessment.criterionId, session, errors);
                if (eligible)
                {
                    hasCompletedExamCitation = true;
                    if (positiveRating && !string.IsNullOrWhiteSpace(record.recordId))
                    {
                        if (creditedExaminationRecords.TryGetValue(
                                record.recordId, out string previousCriterion) &&
                            previousCriterion != assessment.criterionId)
                        {
                            errors.Add("Examination record " + record.recordId +
                                       " cannot earn duplicate credit for " +
                                       previousCriterion + " and " + assessment.criterionId + ".");
                        }
                        else
                        {
                            creditedExaminationRecords[record.recordId] = assessment.criterionId;
                        }
                    }
                }
                else if (positiveRating)
                    errors.Add(assessment.criterionId + " cannot receive credit from examination status '" +
                               record.completionStatus + "'.");
            }
        }

        if (positiveRating && citations.Count == 0)
            errors.Add(assessment.criterionId + " has a positive rating without evidence.");
        if (positiveRating && criterion.evidenceSource == "transcript" && !hasStudentCitation)
            errors.Add(assessment.criterionId +
                       " has no student-authored evidence; patient-only evidence cannot earn credit.");
        if (positiveRating && OSCEV3Configuration.IsV3(result.rubricId) &&
            (criterion.id == "C01_4" || criterion.id == "C03") && !hasPatientCitation)
            errors.Add(criterion.id + " needs a traceable patient agreement or emotional cue.");
        if (positiveRating && criterion.evidenceSource == "examination_log" && !hasCompletedExamCitation)
            errors.Add(assessment.criterionId +
                       " has no verified completed examination evidence.");

        if (criterion.evidenceSource == "transcript" && result.transcriptQuality != "complete" &&
            assessment.rating == "not_met")
            errors.Add(assessment.criterionId +
                       " must use insufficient_evidence instead of not_met when transcript is incomplete.");
        if (criterion.evidenceSource == "examination_log" &&
            result.examinationLogQuality != "instrumented" && assessment.rating == "not_met" &&
            !HasAssessableStructuredEvidence(assessment.criterionId, session))
            errors.Add(assessment.criterionId +
                       " must use insufficient_evidence when that examination was not observably available and assessed.");
    }

    private static bool IsCreditableCompletedExamination(
        OSCEExaminationRecord record,
        string criterionId,
        OSCEEvaluationSessionRecord session,
        List<string> errors)
    {
        if (record == null || record.completionStatus != OSCEExaminationStatus.Completed)
            return false;

        bool structured = IsStructuredExamination(record);
        if (!structured)
        {
            if (!string.IsNullOrWhiteSpace(record.sessionId) &&
                record.sessionId != session.sessionId)
            {
                errors.Add(criterionId + " cites examination evidence from another session.");
                return false;
            }

            // Pre-integration five-field records had no rubric mapping and
            // remain readable. If a direct-observation integration supplies an
            // explicit mapping, it may support only that exact criterion.
            if (!string.IsNullOrWhiteSpace(record.rubricCriterionId) &&
                record.rubricCriterionId != criterionId)
            {
                errors.Add(criterionId + " cites legacy examination evidence explicitly mapped to " +
                           record.rubricCriterionId + ".");
                return false;
            }
            return true;
        }

        if (!string.IsNullOrWhiteSpace(record.sessionId) &&
            record.sessionId != session.sessionId)
        {
            errors.Add(criterionId + " cites examination evidence from another session.");
            return false;
        }
        if (record.availabilityStatus == OSCEExaminationStatus.Unavailable ||
            record.placementStatus == OSCEExaminationDetectionStatus.Incorrect ||
            record.techniqueStatus == OSCEExaminationDetectionStatus.Incorrect ||
            string.IsNullOrWhiteSpace(record.actualFindings))
            return false;

        string authoritativeMapping = OSCEExaminationRubricMap.GetCriterionId(record);
        if (!string.IsNullOrWhiteSpace(record.rubricCriterionId) &&
            record.rubricCriterionId != authoritativeMapping)
        {
            errors.Add(criterionId + " examination record contains a mismatched rubric mapping.");
            return false;
        }
        if (string.IsNullOrEmpty(authoritativeMapping))
        {
            errors.Add(criterionId +
                       " cites an instrument with no direct criterion mapping in the current rubric.");
            return false;
        }
        if (authoritativeMapping != criterionId)
        {
            errors.Add(criterionId + " cites instrument evidence mapped to " +
                       authoritativeMapping + ".");
            return false;
        }
        return true;
    }

    private static bool HasAssessableStructuredEvidence(
        string criterionId, OSCEEvaluationSessionRecord session)
    {
        if (session.examinationRecords == null)
            return false;

        foreach (OSCEExaminationRecord record in session.examinationRecords)
        {
            if (!IsStructuredExamination(record) ||
                !OSCEExaminationRubricMap.CanSupportCriterion(record, criterionId) ||
                record.availabilityStatus == OSCEExaminationStatus.Unavailable)
                continue;

            if (record.completionStatus == OSCEExaminationStatus.Completed ||
                record.completionStatus == OSCEExaminationStatus.Incorrect ||
                record.completionStatus == OSCEExaminationStatus.Skipped ||
                record.completionStatus == OSCEExaminationStatus.NotCompleted ||
                record.completionStatus == OSCEExaminationStatus.Failed)
                return true;
        }
        return false;
    }

    private static bool IsStructuredExamination(OSCEExaminationRecord record)
    {
        return record != null &&
               (!string.IsNullOrWhiteSpace(record.instrumentUsed) ||
                !string.IsNullOrWhiteSpace(record.examinationType));
    }

    private static string ExaminationSourceText(OSCEExaminationRecord record)
    {
        return string.Join(" ", new[]
        {
            record.action,
            record.completionStatus,
            record.actualFindings,
            record.instrumentUsed,
            record.examinationType,
            record.anatomicalLocation,
            record.availabilityStatus,
            record.placementStatus,
            record.techniqueStatus,
            record.rubricCriterionId
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static OSCEConversationTurnRecord FindTurn(
        string referenceId, OSCEEvaluationSessionRecord session)
    {
        if (session.conversationTranscript == null) return null;
        return session.conversationTranscript.FirstOrDefault(turn =>
            turn != null && (turn.turnId == referenceId || turn.sequence.ToString() == referenceId));
    }

    private static OSCEExaminationRecord FindExamination(
        string referenceId, OSCEEvaluationSessionRecord session)
    {
        if (session.examinationRecords == null) return null;
        for (int i = 0; i < session.examinationRecords.Count; i++)
        {
            OSCEExaminationRecord record = session.examinationRecords[i];
            if (record != null && (record.recordId == referenceId ||
                                   record.timestampUtc == referenceId ||
                                   "exam:" + i == referenceId))
                return record;
        }
        return null;
    }

    private static bool ReferenceExists(string referenceId, OSCEEvaluationSessionRecord session)
    {
        return FindTurn(referenceId, session) != null || FindExamination(referenceId, session) != null;
    }

    private static bool QuoteMatches(string quote, string source)
    {
        return !string.IsNullOrWhiteSpace(quote) && !string.IsNullOrWhiteSpace(source) &&
               source.IndexOf(quote, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ExpectedTranscriptQuality(OSCEEvaluationSessionRecord session)
    {
        int count = session.conversationTranscript?.Count ?? 0;
        if (count == 0)
            return session.transcriptCollectionStatus == "convai_unavailable"
                ? "unavailable"
                : "empty";
        return session.transcriptCollectionStatus == "captured" ? "complete" : "partial";
    }

    private static string ExpectedExaminationQuality(OSCEEvaluationSessionRecord session)
    {
        string status = session.examinationSystemStatus;
        if (ExaminationQualities.Contains(status))
            return status;
        return session.examinationDataStatus == "missing"
            ? "unavailable"
            : "not_instrumented";
    }

    private static bool ClassificationMatchesRating(string rating, string classification)
    {
        switch (rating)
        {
            case "met":
                return classification == "demonstrated_strength";
            case "partially_met":
                return classification == "partial_performance" ||
                       classification == "successful_repair";
            case "not_met":
                return classification == "observed_misconduct" ||
                       classification == "omitted_requirement";
            case "insufficient_evidence":
                return classification == "unassessable" ||
                       classification == "technical_limitation";
            default:
                return false;
        }
    }

    public static bool CaseIdsMatch(string left, string right)
    {
        return NormalizeCaseId(left) == NormalizeCaseId(right);
    }

    private static string NormalizeCaseId(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder();
        foreach (char character in value.ToUpperInvariant())
            if (char.IsLetterOrDigit(character)) builder.Append(character);
        return builder.ToString().Replace("CASENO", "CASE");
    }

    private static void RejectUnexpected(
        JObject target, HashSet<string> allowed, string context, List<string> errors)
    {
        foreach (JProperty property in target.Properties())
            if (!allowed.Contains(property.Name))
                errors.Add("Unexpected " + context + " property: " + property.Name +
                           ". Model-provided scores or extra fields are not accepted.");
    }

    private static HashSet<string> Set(params string[] values)
    {
        return new HashSet<string>(values, StringComparer.Ordinal);
    }
}
