using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class OSCEEvaluatorTests
{
    private OSCERubricDefinition rubric;
    private TextAsset vectors;

    [SetUp]
    public void SetUp()
    {
        TextAsset rubricAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(
            "Assets/EvaluatorConfig/stable_angina_rubric_v1.json");
        vectors = AssetDatabase.LoadAssetAtPath<TextAsset>(
            "Assets/EvaluatorConfig/scorer_test_vectors_v1.json");
        Assert.That(rubricAsset, Is.Not.Null);
        Assert.That(vectors, Is.Not.Null);
        OSCEValidationResult<OSCERubricDefinition> validation =
            OSCERubricValidator.ValidateJson(rubricAsset.text);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
        rubric = validation.Value;
    }

    [Test]
    public void SuppliedScorerVectors_AllMatchExactly()
    {
        var results = OSCEEvaluatorTestHarness.RunAll(rubric, vectors.text);
        Assert.That(results.Count, Is.EqualTo(6));
        Assert.That(results.Where(result => !result.Passed)
            .Select(result => result.Name + ": " + result.Error), Is.Empty);
    }

    [Test]
    public void Rubric_RejectsDuplicateCriterionAndWrongCommunicationSplit()
    {
        JObject json = JObject.Parse(JsonConvert.SerializeObject(rubric));
        JArray categories = (JArray)json["categories"];
        JObject history = (JObject)categories[0];
        ((JArray)history["items"]).Add(((JArray)history["items"])[0].DeepClone());
        JObject communication = categories.OfType<JObject>()
            .First(category => (string)category["id"] == "communication");
        communication["subdivision"] = new JArray(10, 8, 7, 5);

        OSCEValidationResult<OSCERubricDefinition> validation =
            OSCERubricValidator.ValidateJson(json.ToString());
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("Duplicate criterion ID"));
        Assert.That(validation.Summary(), Does.Contain("5/7/8/10"));
    }

    [Test]
    public void Rubric_RejectsCorruptJsonAndUnexpectedVersion()
    {
        Assert.That(OSCERubricValidator.ValidateJson("{broken").IsValid, Is.False);
        JObject json = JObject.Parse(JsonConvert.SerializeObject(rubric));
        json["schemaVersion"] = "99.0";
        Assert.That(OSCERubricValidator.ValidateJson(json.ToString()).IsValid, Is.False);
    }

    [Test]
    public void Evidence_RejectsDuplicateCriteriaAndModelProvidedScore()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        JObject json = JObject.Parse(JsonConvert.SerializeObject(fixture.Evidence));
        ((JArray)json["assessments"]).Add(((JArray)json["assessments"])[0].DeepClone());
        json["totalScore"] = 100;

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
            OSCEEvidenceValidator.ValidateJson(json.ToString(), rubric, fixture.Session);
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("Unexpected evidence root property: totalScore"));
    }

    [Test]
    public void Evidence_RejectsPatientOnlyAndHallucinatedTranscriptReferences()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        fixture.Session.conversationTranscript[0].speaker = "patient";
        fixture.Evidence.assessments.First(item => item.criterionId == "H01")
            .evidence[0].referenceId = "made_up_turn";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
            OSCEEvidenceValidator.ValidateJson(
                JsonConvert.SerializeObject(fixture.Evidence), rubric, fixture.Session);
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("unknown transcript turn"));
        Assert.That(validation.Summary(), Does.Contain("patient-only evidence"));
    }

    [Test]
    public void Evidence_RejectsSelectedExaminationAsCompleted()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        OSCEExaminationRecord record = fixture.Session.examinationRecords
            .First(item => item.recordId == "editor_mock_exam_P01");
        record.completionStatus = "selected";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
            OSCEEvidenceValidator.ValidateJson(
                JsonConvert.SerializeObject(fixture.Evidence), rubric, fixture.Session);
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("cannot receive credit"));
    }

    [Test]
    public void Evidence_RejectsFalseDataQualityClaims()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        fixture.Session.conversationTranscript.Clear();
        fixture.Session.examinationSystemStatus = "not_instrumented";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
            OSCEEvidenceValidator.ValidateJson(
                JsonConvert.SerializeObject(fixture.Evidence), rubric, fixture.Session);
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("empty collected transcript"));
        Assert.That(validation.Summary(), Does.Contain("cannot be declared fully instrumented"));
    }

    [Test]
    public void IncompleteExamData_WithholdsTotalAndPassFail()
    {
        OSCEOfflineVectorResult fixture = Fixture("exam_unavailable");
        Assert.That(fixture.Score.assessmentStatus, Is.EqualTo("INCOMPLETE"));
        Assert.That(fixture.Score.totalScore, Is.Null);
        Assert.That(fixture.Score.passFail, Is.Null);
        Assert.That(fixture.Score.categoryScores
            .First(category => category.categoryId == "physical").fullyAssessable, Is.False);
    }

    [Test]
    public void SafetyFlag_DoesNotOverrideDeterministicScore()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        fixture.Evidence.safetyFlags.Add(new OSCESafetyFlag
        {
            code = "OTHER_REVIEW",
            explanation = "[EDITOR TEST] Manual review fixture.",
            evidence = { "editor_mock_student_evidence" }
        });
        OSCEScoreResult score = OSCEDeterministicScorer.Score(rubric, fixture.Evidence);
        Assert.That(score.totalScore, Is.EqualTo(100m));
        Assert.That(score.passFail, Is.EqualTo("PASS"));
        Assert.That(score.safetyFlags.Count, Is.EqualTo(1));
    }

    [Test]
    public void BackendUrl_AllowsLoopbackHttpButRequiresHttpsRemotely()
    {
        Assert.That(OSCEEvaluatorController.IsValidBackendUrl(
            "http://localhost:8787/evaluate", out _), Is.True);
        Assert.That(OSCEEvaluatorController.IsValidBackendUrl(
            "http://127.0.0.1:8787/evaluate", out _), Is.True);
        Assert.That(OSCEEvaluatorController.IsValidBackendUrl(
            "http://example.test/evaluate", out _), Is.False);
        Assert.That(OSCEEvaluatorController.IsValidBackendUrl(
            "https://example.test/evaluate?key=secret", out _), Is.False);
        Assert.That(OSCEEvaluatorController.IsValidBackendUrl(
            "https://evaluator.example.test/v1/evaluate", out _), Is.True);
    }

    [Test]
    public void BackendError_UsesSafeGeminiFailureCategory()
    {
        const string response =
            "{\"error\":{\"code\":\"gemini_model_unavailable\",\"message\":\"raw detail\"}}";

        string message = OSCEEvaluatorController.SafeBackendError(502, response);

        Assert.That(message, Does.Contain("model is unavailable"));
        Assert.That(message, Does.Not.Contain("raw detail"));
    }

    [Test]
    public void BackendError_DistinguishesQuotaFromSchemaFailure()
    {
        string quota = OSCEEvaluatorController.SafeBackendError(
            502, "{\"error\":{\"code\":\"gemini_quota_exceeded\"}}");
        string schema = OSCEEvaluatorController.SafeBackendError(
            502, "{\"error\":{\"code\":\"gemini_schema_rejected\"}}");

        Assert.That(quota, Does.Contain("quota"));
        Assert.That(schema, Does.Contain("schema"));
        Assert.That(quota, Is.Not.EqualTo(schema));
    }

    [Test]
    public void DraftRubricGate_WithholdsFinalGradeAfterDeterministicScoring()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        Assert.That(fixture.Score.totalScore, Is.EqualTo(100m));

        OSCEEvaluatorController.ApplyRubricApprovalGate(rubric, fixture.Score);

        Assert.That(fixture.Score.assessmentStatus, Is.EqualTo("DRAFT_REVIEW_ONLY"));
        Assert.That(fixture.Score.totalScore, Is.Null);
        Assert.That(fixture.Score.passFail, Is.Null);
        Assert.That(fixture.Score.criterionScores, Is.Not.Empty);
    }

    private OSCEOfflineVectorResult Fixture(string name)
    {
        JObject root = JObject.Parse(vectors.text);
        JObject vector = ((JArray)root["vectors"]).OfType<JObject>()
            .First(item => (string)item["name"] == name);
        OSCEOfflineVectorResult fixture = OSCEEvaluatorTestHarness.RunVector(rubric, vector);
        Assert.That(fixture.Passed, Is.True, fixture.Error);
        return fixture;
    }
}
