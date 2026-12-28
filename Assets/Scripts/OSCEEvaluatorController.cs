using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public enum OSCEEvaluatorMode
{
    Manual = 0,
    HttpsBackend = 1,
    EditorOfflineMock = 2
}

/// <summary>
/// Coordinates validated evidence extraction and deterministic local scoring.
/// No API credential is accepted or stored by this component.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OSCEEvaluationSessionData))]
public sealed partial class OSCEEvaluatorController : MonoBehaviour
{
    private const string V2RubricResourcePath =
        "EvaluatorConfig/stable_angina_rubric_v2";
    private const string V2VectorsResourcePath =
        "EvaluatorConfig/scorer_test_vectors_v2";
    [Header("Evaluator configuration")]
    [SerializeField] private TextAsset rubricJson;
    [SerializeField] private TextAsset scorerTestVectorsJson;
    [SerializeField] private OSCEEvaluatorMode mode = OSCEEvaluatorMode.Manual;

    [Header("Credential-free evaluator backend")]
    [Tooltip("Use HTTPS remotely. Plain HTTP is accepted only for localhost development. Never put a key in this field.")]
    [SerializeField] private string backendUrl;
    [SerializeField, Min(5)] private int backendTimeoutSeconds = 90;

    [Header("Audit output")]
    [SerializeField] private string outputFolderName = "OSCEEvaluationResults";

    private OSCEEvaluationSessionData sessionData;
    private ITQANWelcomeUI feedbackUi;
    private OSCERubricDefinition rubric;
    private string rubricError;
    private Coroutine backendRoutine;

    public OSCERubricDefinition Rubric => rubric;
    public string RubricError => rubricError;

    private void Awake()
    {
        sessionData = GetComponent<OSCEEvaluationSessionData>();
        feedbackUi = FindFirstObjectByType<ITQANWelcomeUI>(FindObjectsInactive.Include);
        LoadRubric();
    }

    private void OnEnable()
    {
        if (sessionData == null) sessionData = GetComponent<OSCEEvaluationSessionData>();
        sessionData.SessionCompleted += OnSessionCompleted;
    }

    private void OnDisable()
    {
        if (sessionData != null) sessionData.SessionCompleted -= OnSessionCompleted;
        if (backendRoutine != null)
        {
            StopCoroutine(backendRoutine);
            backendRoutine = null;
        }
    }

    private void LoadRubric()
    {
        TextAsset v2Rubric = Resources.Load<TextAsset>(V2RubricResourcePath);
        TextAsset v2Vectors = Resources.Load<TextAsset>(V2VectorsResourcePath);
        TextAsset activeRubric = v2Rubric != null ? v2Rubric : rubricJson;
        if (v2Vectors != null)
            scorerTestVectorsJson = v2Vectors;

        OSCEValidationResult<OSCERubricDefinition> validation =
            OSCERubricValidator.ValidateJson(activeRubric != null ? activeRubric.text : null);
        rubric = validation.Value;
        rubricError = validation.IsValid ? null : validation.Summary();
        if (!validation.IsValid)
            Debug.LogError("OSCE rubric configuration is invalid: " + rubricError);
        else
            Debug.Log("OSCE_RUBRIC_VALIDATED: " + rubric.rubricId +
                      " (" + rubric.status + ")");
    }

    private void OnSessionCompleted(OSCEEvaluationSessionRecord session)
    {
        if (mode == OSCEEvaluatorMode.Manual)
            return;

        if (session.rubricVersion == OSCEV3Configuration.Version)
        {
            StartV3Evaluation(session, false);
            return;
        }

        if (mode == OSCEEvaluatorMode.HttpsBackend)
        {
            if (backendRoutine != null) StopCoroutine(backendRoutine);
            backendRoutine = StartCoroutine(EvaluateUsingBackend(session));
            return;
        }

#if UNITY_EDITOR
        RunOfflineDemoAndApply("partial_communication");
#else
        SetSafeError("Editor offline mock is unavailable in a player build.");
#endif
    }

    private IEnumerator EvaluateUsingBackend(OSCEEvaluationSessionRecord session)
    {
        if (!CanExtractEvidence(session, out string validationError))
        {
            SetSafeError(validationError);
            yield break;
        }

        if (!OSCERubricValidator.IsOfficialGradingAuthorized(rubric))
        {
            Debug.LogWarning(
                "OSCE_EVALUATOR_GRADING_NOT_AUTHORIZED: Gemini evidence extraction will run, " +
                "but final score and pass/fail will be withheld because the exact clinical " +
                "authorization block did not validate.");
        }
        if (!IsValidBackendUrl(backendUrl, out string urlError))
        {
            SetSafeError(urlError);
            yield break;
        }

        feedbackUi?.SetFeedbackLoading();
        var requestBody = new JObject
        {
            ["schemaVersion"] = "1.0.0",
            ["rubricId"] = rubric.rubricId,
            ["rubricSchemaVersion"] = rubric.schemaVersion,
            ["sessionId"] = session.sessionId,
            ["session"] = JObject.FromObject(session)
        };
        byte[] body = Encoding.UTF8.GetBytes(requestBody.ToString(Formatting.None));

        using (var request = new UnityWebRequest(backendUrl, UnityWebRequest.kHttpVerbPOST))
        {
            request.uploadHandler = new UploadHandlerRaw(body);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = backendTimeoutSeconds;
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Accept", "application/json");

            yield return request.SendWebRequest();
            backendRoutine = null;

            if (request.result != UnityWebRequest.Result.Success)
            {
                string responseBody = request.downloadHandler != null
                    ? request.downloadHandler.text
                    : null;
                SetSafeError(SafeBackendError(request.responseCode, responseBody));
                Debug.LogWarning("OSCE evaluator backend request failed: HTTP " +
                                 request.responseCode + " / " + request.error +
                                 " / " + SafeBackendErrorCode(responseBody));
                yield break;
            }

            ProcessEvidenceJson(request.downloadHandler.text, session, editorOnlyTest: false);
        }
    }

    private void ProcessEvidenceJson(
        string evidenceJson,
        OSCEEvaluationSessionRecord session,
        bool editorOnlyTest)
    {
        OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
            OSCEEvidenceValidator.ValidateJson(evidenceJson, rubric, session);
        if (!validation.IsValid)
        {
            SetSafeError("Evaluator returned an invalid or untraceable result.");
            Debug.LogError("OSCE evidence validation rejected the result: " + validation.Summary());
            return;
        }

        OSCEScoreResult score = OSCEDeterministicScorer.Score(rubric, validation.Value);
        ApplyRubricApprovalGate(rubric, score);
        OSCEFeedbackData feedback =
            BuildFeedback(rubric, validation.Value, score, editorOnlyTest);
        SaveAudit(session, validation.Value, score, feedback);
        feedbackUi?.ReceiveEvaluationResults(feedback);
    }

    private bool CanExtractEvidence(OSCEEvaluationSessionRecord session, out string error)
    {
        if (rubric == null)
        {
            error = "Evaluator rubric is unavailable or invalid.";
            return false;
        }
        if (session == null || string.IsNullOrWhiteSpace(session.sessionId))
        {
            error = "Completed session data is unavailable.";
            return false;
        }
        if (!OSCEEvidenceValidator.CaseIdsMatch(rubric.caseId, session.caseId))
        {
            error = "Session case does not match the evaluator rubric.";
            return false;
        }
        error = null;
        return true;
    }

    public static void ApplyRubricApprovalGate(
        OSCERubricDefinition activeRubric, OSCEScoreResult score)
    {
        if (activeRubric == null || score == null ||
            OSCERubricValidator.IsOfficialGradingAuthorized(activeRubric))
            return;

        // The scorer still runs so its deterministic behavior and evidence
        // classifications are auditable. A rubric without the exact clinical
        // authorization block cannot issue a final grade, so total and
        // pass/fail are removed before persistence or UI.
        if (score.assessmentStatus == "VALIDATED")
            score.assessmentStatus = "DRAFT_REVIEW_ONLY";
        score.totalScore = null;
        score.passFail = null;
    }

    public static bool IsValidBackendUrl(string value, out string error)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Evaluator backend URL has not been configured.";
            return false;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri))
        {
            error = "Evaluator backend must use an absolute URL.";
            return false;
        }
        bool secureRemote = uri.Scheme == Uri.UriSchemeHttps;
        bool localDevelopment = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        if (!secureRemote && !localDevelopment)
        {
            error = "Evaluator backend must use HTTPS, except for localhost development.";
            return false;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) &&
            uri.Query.IndexOf("key=", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            error = "Credentials must not be included in the evaluator URL.";
            return false;
        }
        error = null;
        return true;
    }

    public static string SafeBackendError(long responseCode, string responseBody)
    {
        string errorCode = SafeBackendErrorCode(responseBody);
        switch (errorCode)
        {
            case "gemini_auth_failed":
                return "Gemini API authentication failed. Restart the local backend with a valid API key.";
            case "gemini_access_denied":
                return "This Gemini API project does not have access to content generation.";
            case "gemini_billing_required":
                return "Gemini API billing is not enabled for this project.";
            case "gemini_model_unavailable":
                return "The configured Gemini model is unavailable to this API key. Check the backend model setting.";
            case "gemini_quota_exceeded":
                return "Gemini API quota is temporarily exhausted. Try again after the quota resets.";
            case "gemini_schema_rejected":
                return "Gemini rejected the evaluator evidence schema. Check the backend diagnostic log.";
            case "gemini_invalid_request":
                return "Gemini rejected the evaluator request structure. Check the backend diagnostic log.";
            case "gemini_timeout":
                return "Gemini did not respond before the evaluator timeout.";
            case "gemini_unreachable":
            case "gemini_service_unavailable":
                return "Gemini is temporarily unreachable. Try again later.";
            case "gemini_invalid_json":
            case "gemini_empty_response":
            case "model_provided_extra_fields":
            case "model_identifier_mismatch":
            case "model_criteria_incomplete":
            case "model_criteria_mismatch":
            case "model_safety_flags_invalid":
                return "Gemini returned evidence that did not satisfy the evaluator validation contract.";
        }

        switch (responseCode)
        {
            case 400:
                return "Evaluator rejected the saved session data.";
            case 413:
                return "Evaluator session data is too large.";
            case 503:
                return "Evaluator backend is not configured with a Gemini API key.";
            case 502:
                return "Gemini evidence extraction is temporarily unavailable.";
            default:
                return "Evaluator service is unavailable. Please try again later.";
        }
    }

    private static string SafeBackendErrorCode(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody)) return "backend_error_unspecified";
        try
        {
            string code = (string)JObject.Parse(responseBody)["error"]?["code"];
            return string.IsNullOrWhiteSpace(code) ? "backend_error_unspecified" : code;
        }
        catch
        {
            return "backend_error_unreadable";
        }
    }

    private void SetSafeError(string message)
    {
        feedbackUi?.SetFeedbackError(message);
        Debug.LogWarning("OSCE_EVALUATOR_UNAVAILABLE: " + message);
    }

    private void SaveAudit(
        OSCEEvaluationSessionRecord session,
        OSCEEvidenceExtractionResult evidence,
        OSCEScoreResult score,
        OSCEFeedbackData feedback)
    {
        try
        {
            string directory = Path.Combine(Application.persistentDataPath, outputFolderName);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(
                directory, "osce_evaluation_" + session.sessionId + ".json");
            OSCEEvaluationAuditRecord audit = CreateAuditRecord(
                rubric, session, evidence, score, feedback, DateTime.UtcNow.ToString("O"));
            File.WriteAllText(path, JsonConvert.SerializeObject(audit, Formatting.Indented));
            Debug.Log("OSCE_EVALUATION_AUDIT_SAVED: " + path);
        }
        catch (Exception exception)
        {
            Debug.LogError("OSCE evaluation audit could not be saved: " + exception.Message);
        }
    }

    public static OSCEEvaluationAuditRecord CreateAuditRecord(
        OSCERubricDefinition activeRubric,
        OSCEEvaluationSessionRecord session,
        OSCEEvidenceExtractionResult evidence,
        OSCEScoreResult score,
        OSCEFeedbackData feedback,
        string generatedAtUtc)
    {
        if (activeRubric == null) throw new ArgumentNullException(nameof(activeRubric));
        if (session == null) throw new ArgumentNullException(nameof(session));
        if (score == null) throw new ArgumentNullException(nameof(score));

        bool complete = score.assessmentStatus == "VALIDATED";
        bool officialGradeIssued = complete &&
                                   OSCERubricValidator.IsOfficialGradingAuthorized(activeRubric) &&
                                   score.totalScore.HasValue &&
                                   !string.IsNullOrWhiteSpace(score.passFail) &&
                                   !(feedback?.editorOnlyTestData ?? false);
        return new OSCEEvaluationAuditRecord
        {
            schemaVersion = activeRubric.rubricId == OSCERubricValidator.V2RubricId
                ? "2.0.0"
                : "1.0.0",
            generatedAtUtc = string.IsNullOrWhiteSpace(generatedAtUtc)
                ? DateTime.UtcNow.ToString("O")
                : generatedAtUtc,
            sessionId = session.sessionId,
            caseId = session.caseId,
            rubricId = activeRubric.rubricId,
            rubricSchemaVersion = activeRubric.schemaVersion,
            evidenceSchemaVersion = OSCERubricValidator.EvidenceSchemaVersionFor(activeRubric),
            rubricStatus = activeRubric.status,
            gradingAuthorization = activeRubric.clinicalApproval?.gradingAuthorization,
            automaticFailureRulesStatus =
                activeRubric.clinicalApproval?.automaticFailureRulesStatus,
            passMark = activeRubric.passMark,
            maximumScore = activeRubric.maximumScore,
            assessmentComplete = complete,
            officialGradeIssued = officialGradeIssued,
            evidenceResult = evidence,
            scoreResult = score,
            feedbackResult = feedback
        };
    }

    public static OSCEFeedbackData BuildFeedback(
        OSCERubricDefinition rubric,
        OSCEEvidenceExtractionResult evidence,
        OSCEScoreResult score,
        bool editorOnlyTest)
    {
        bool officialGradePermitted = !editorOnlyTest &&
                                      OSCERubricValidator.IsOfficialGradingAuthorized(rubric) &&
                                      score.assessmentStatus == "VALIDATED" &&
                                      score.totalScore.HasValue;
        var feedback = new OSCEFeedbackData
        {
            assessmentStatus = score.assessmentStatus,
            statusMessage = editorOnlyTest
                ? "EDITOR-ONLY TEST DATA — NOT A STUDENT GRADE"
                : !OSCERubricValidator.IsOfficialGradingAuthorized(rubric)
                    ? "GRADING NOT AUTHORIZED — EVIDENCE REVIEW ONLY; NO FINAL GRADE"
                    : null,
            hasValidatedFinalScore = officialGradePermitted,
            totalScore = officialGradePermitted ? (float)score.totalScore.Value : 0f,
            passFail = officialGradePermitted ? score.passFail : null,
            editorOnlyTestData = editorOnlyTest
        };

        if (feedback.hasValidatedFinalScore)
        {
            foreach (OSCECategoryScore category in score.categoryScores)
                feedback.categoryScores.Add(new OSCEFeedbackCategoryScore
                {
                    label = category.label,
                    earnedPoints = (float)category.earnedPoints,
                    maxPoints = (float)category.maxPoints
                });
        }

        Dictionary<string, OSCERubricCriterion> criteria =
            OSCERubricValidator.BuildCriterionMap(rubric);
        Dictionary<string, string> categories =
            OSCERubricValidator.BuildCriterionCategoryMap(rubric);
        foreach (OSCECriterionAssessment assessment in evidence.assessments)
        {
            OSCERubricCriterion criterion = criteria[assessment.criterionId];
            OSCEEvidenceReference citation = assessment.evidence?.FirstOrDefault(
                item => item != null && !string.IsNullOrWhiteSpace(item.referenceId));
            string classification = FeedbackClassification(
                assessment, criterion, evidence);
            bool isOmission = classification == "omitted_requirement";
            bool isCommunicationMisconduct = classification == "observed_misconduct";
            bool isSuccessfulRepair = classification == "successful_repair";
            bool isTechnicalLimitation = classification == "technical_limitation";
            bool isUnassessable = classification == "unassessable";

            var item = new OSCEStructuredFeedbackItem
            {
                criterionId = assessment.criterionId,
                categoryId = categories[assessment.criterionId],
                title = criterion.name,
                rating = assessment.rating,
                feedbackClassification = classification,
                priority = FeedbackPriority(assessment, categories[assessment.criterionId],
                    classification),
                observedBehavior = string.IsNullOrWhiteSpace(assessment.explanation)
                    ? "No evaluator explanation was supplied."
                    : assessment.explanation.Trim(),
                evidenceSource = citation?.source ?? string.Empty,
                evidenceReferenceId = citation?.referenceId ?? string.Empty,
                evidenceQuote = citation?.quote ?? string.Empty,
                whyItMatters = FirstNonEmpty(
                    criterion.evidenceRequirements,
                    criterion.fullCreditEvidence,
                    criterion.creditEvidence),
                recommendation = PersonalizedRecommendation(
                    assessment, criterion, citation, isOmission,
                    isCommunicationMisconduct, isSuccessfulRepair,
                    isTechnicalLimitation, isUnassessable),
                suggestedWording = criterion.suggestedWording ?? string.Empty,
                isObservedMisconduct = isCommunicationMisconduct,
                isOmittedRequirement = isOmission,
                isSuccessfulRepair = isSuccessfulRepair,
                isTechnicalLimitation = isTechnicalLimitation,
                isUnassessable = isUnassessable
            };
            feedback.criterionFeedback.Add(item);
        }

        foreach (OSCESafetyFlag flag in score.safetyFlags)
        {
            OSCEEvidenceReference citation = FindEvidenceReference(
                evidence, flag.evidence?.FirstOrDefault());
            feedback.criterionFeedback.Add(new OSCEStructuredFeedbackItem
            {
                criterionId = flag.code,
                categoryId = "red_flags",
                title = "Manual safety review",
                rating = "review_required",
                feedbackClassification = "observed_misconduct",
                priority = "critical",
                observedBehavior = flag.explanation,
                evidenceSource = citation?.source ?? string.Empty,
                evidenceReferenceId = citation?.referenceId ??
                                      flag.evidence?.FirstOrDefault() ?? string.Empty,
                evidenceQuote = citation?.quote ?? string.Empty,
                whyItMatters = "Directly evidenced safety concerns require human review.",
                recommendation = "Review the cited conduct with a qualified clinical assessor.",
                suggestedWording = string.Empty,
                isObservedMisconduct = true,
                isOmittedRequirement = false
            });
        }

        feedback.leadingStrengths = feedback.criterionFeedback
            .Where(item => item.rating == "met" &&
                           item.feedbackClassification == "demonstrated_strength")
            .OrderByDescending(item => criteria.TryGetValue(item.criterionId, out OSCERubricCriterion value)
                ? value.maxPoints : 0m)
            .ThenBy(item => item.criterionId, StringComparer.Ordinal)
            .Take(3)
            .ToList();
        feedback.priorityImprovements = feedback.criterionFeedback
            .Where(item => item.rating == "partially_met" || item.rating == "not_met" ||
                           item.rating == "review_required")
            .Where(item => item.feedbackClassification != "unassessable" &&
                           item.feedbackClassification != "technical_limitation")
            .OrderBy(item => PriorityRank(item.priority))
            .ThenBy(item => item.criterionId, StringComparer.Ordinal)
            .Take(3)
            .ToList();

        foreach (OSCEStructuredFeedbackItem item in feedback.leadingStrengths)
            feedback.whatYouDidWell.Add(LegacyFeedbackText(item));
        foreach (OSCEStructuredFeedbackItem item in feedback.priorityImprovements)
        {
            feedback.whatNeedsImprovement.Add(LegacyFeedbackText(item));
            string recommendation = item.title + ": " + item.recommendation;
            if (!string.IsNullOrWhiteSpace(item.suggestedWording))
                recommendation += " Suggested wording (not transcript evidence): “" +
                                  item.suggestedWording + "”";
            feedback.recommendations.Add(recommendation);
        }

        if (score.assessmentStatus == "INCOMPLETE")
        {
            int unassessableCount = feedback.criterionFeedback.Count(item =>
                item.isTechnicalLimitation || item.isUnassessable);
            string limitation =
                "ASSESSMENT INCOMPLETE — " + unassessableCount +
                " required item(s) were UNASSESSABLE because source data or functionality " +
                "was unavailable. Missing data has not been treated as student failure; " +
                "no official total or PASS/FAIL was issued.";
            feedback.technicalLimitations.Add(limitation);
            feedback.statusMessage = string.IsNullOrWhiteSpace(feedback.statusMessage)
                ? limitation
                : feedback.statusMessage + " — ASSESSMENT INCOMPLETE; MISSING DATA NOT SCORED";
        }

        if (editorOnlyTest)
        {
            Prefix(feedback.whatYouDidWell, "[EDITOR TEST] ");
            Prefix(feedback.whatNeedsImprovement, "[EDITOR TEST] ");
            Prefix(feedback.recommendations, "[EDITOR TEST] ");
        }
        return feedback;
    }

    private static string FeedbackPriority(
        OSCECriterionAssessment assessment,
        string categoryId,
        string classification)
    {
        if (classification == "unassessable" || classification == "technical_limitation")
            return "unassessable";
        if (classification == "demonstrated_strength") return "strength";
        if (classification == "observed_misconduct") return "high";
        if (categoryId == "red_flags" &&
            (assessment.criterionId == "R04" || assessment.criterionId == "R05"))
            return "high";
        if (assessment.criterionId == "D01") return "high";
        return assessment.rating == "not_met" ? "medium" : "low";
    }

    private static int PriorityRank(string priority)
    {
        switch (priority)
        {
            case "critical": return 0;
            case "high": return 1;
            case "medium": return 2;
            case "low": return 3;
            case "strength": return 4;
            default: return 5;
        }
    }

    private static string PersonalizedRecommendation(
        OSCECriterionAssessment assessment,
        OSCERubricCriterion criterion,
        OSCEEvidenceReference citation,
        bool isOmission,
        bool isCommunicationMisconduct,
        bool isSuccessfulRepair,
        bool isTechnicalLimitation,
        bool isUnassessable)
    {
        string guidance = FirstNonEmpty(
            criterion.feedbackRecommendation,
            criterion.creditEvidence,
            criterion.fullCreditEvidence);
        if (assessment.rating == "met")
            return "Continue this demonstrated behavior in future consultations.";
        if (isSuccessfulRepair)
            return "You recognized and repaired the cited lapse. Make the respectful response your " +
                   "first response next time, then continue the changed conduct. " + guidance;
        if (isCommunicationMisconduct)
            return "Replace the cited response with respectful, patient-centred communication. " +
                   guidance;
        if (isOmission)
            return "This requirement was not observed in the consultation. " + guidance;
        if (isTechnicalLimitation)
            return "This item could not be assessed because its source data or functionality was unavailable.";
        if (isUnassessable)
            return "No valid assessment opportunity was established for this item.";
        if (citation != null)
            return "Build on the cited attempt and complete the missing elements. " + guidance;
        return guidance;
    }

    private static string FeedbackClassification(
        OSCECriterionAssessment assessment,
        OSCERubricCriterion criterion,
        OSCEEvidenceExtractionResult evidence)
    {
        if (!string.IsNullOrWhiteSpace(assessment.feedbackClassification))
            return assessment.feedbackClassification;

        // Historical V1 evidence did not carry this field. Keep compatibility
        // with a conservative deterministic fallback that never invents misconduct.
        switch (assessment.rating)
        {
            case "met":
                return "demonstrated_strength";
            case "partially_met":
                return "partial_performance";
            case "not_met":
                return "omitted_requirement";
            default:
                bool unavailable = criterion.evidenceSource == "transcript"
                    ? evidence.transcriptQuality != "complete"
                    : evidence.examinationLogQuality != "instrumented";
                return unavailable ? "technical_limitation" : "unassessable";
        }
    }

    private static string LegacyFeedbackText(OSCEStructuredFeedbackItem item)
    {
        string kind = item.rating == "review_required" ? "SAFETY REVIEW"
            : item.isObservedMisconduct ? "MISCONDUCT"
            : item.isOmittedRequirement ? "OMITTED REQUIREMENT"
            : item.isSuccessfulRepair ? "SUCCESSFUL REPAIR"
            : item.rating == "partially_met" ? "PARTIAL PERFORMANCE"
            : item.rating == "met" ? "STRENGTH"
            : "UNASSESSABLE";
        string text = "[" + kind + " • " + item.priority.ToUpperInvariant() + "] " +
                      item.title + ": " + item.observedBehavior;
        if (!string.IsNullOrWhiteSpace(item.evidenceQuote))
            text += " Evidence: “" + item.evidenceQuote + "”";
        return text;
    }

    private static OSCEEvidenceReference FindEvidenceReference(
        OSCEEvidenceExtractionResult evidence, string referenceId)
    {
        if (string.IsNullOrWhiteSpace(referenceId)) return null;
        return evidence.assessments
            .SelectMany(item => item.evidence ?? new List<OSCEEvidenceReference>())
            .FirstOrDefault(item => item != null && item.referenceId == referenceId);
    }

    private static string FirstNonEmpty(params string[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private static void Prefix(List<string> items, string prefix)
    {
        for (int i = 0; i < items.Count; i++) items[i] = prefix + items[i];
    }

#if UNITY_EDITOR
    [ContextMenu("Evaluator/Run All Offline Scorer Tests")]
    private void RunAllOfflineScorerTests()
    {
        if (rubric == null) LoadRubric();
        if (rubric == null || scorerTestVectorsJson == null)
        {
            Debug.LogError("OSCE offline tests require valid rubric and test-vector assets.");
            return;
        }
        List<OSCEOfflineVectorResult> results =
            OSCEEvaluatorTestHarness.RunAll(rubric, scorerTestVectorsJson.text);
        foreach (OSCEOfflineVectorResult result in results)
            Debug.Log((result.Passed ? "PASS" : "FAIL") + " — " + result.Name +
                      (result.Passed ? string.Empty : ": " + result.Error));
        int passed = results.Count(result => result.Passed);
        Debug.Log("OSCE_OFFLINE_SCORER_TESTS: " + passed + "/" + results.Count + " passed.");
    }

    [ContextMenu("Evaluator/Offline Demo: Partial Communication")]
    private void RunOfflinePartialCommunicationDemo()
    {
        RunOfflineDemoAndApply("partial_communication");
    }

    private void RunOfflineDemoAndApply(string vectorName)
    {
        if (rubric == null) LoadRubric();
        if (rubric == null || scorerTestVectorsJson == null)
        {
            Debug.LogError("OSCE offline demo requires valid rubric and test-vector assets.");
            return;
        }

        JObject root = JObject.Parse(scorerTestVectorsJson.text);
        JObject vector = ((JArray)root["vectors"])
            .OfType<JObject>()
            .FirstOrDefault(item => (string)item["name"] == vectorName);
        if (vector == null)
        {
            Debug.LogError("Offline test vector not found: " + vectorName);
            return;
        }

        OSCEOfflineVectorResult demo = OSCEEvaluatorTestHarness.RunVector(rubric, vector);
        if (!demo.Passed)
        {
            Debug.LogError("OSCE offline evaluator demo failed: " + demo.Error);
            return;
        }

        OSCEFeedbackData feedback =
            BuildFeedback(rubric, demo.Evidence, demo.Score, editorOnlyTest: true);
        SaveAudit(demo.Session, demo.Evidence, demo.Score, feedback);
        if (feedbackUi == null)
            feedbackUi = FindFirstObjectByType<ITQANWelcomeUI>(FindObjectsInactive.Include);
        feedbackUi?.ReceiveEvaluationResults(feedback);
        Debug.Log("OSCE_OFFLINE_EVALUATOR_DEMO: " + demo.Score.totalScore +
                  "/100, " + demo.Score.passFail + " (EDITOR TEST ONLY).");
    }
#endif
}
