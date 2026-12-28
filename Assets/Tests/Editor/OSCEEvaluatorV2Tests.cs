using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class OSCEEvaluatorV2Tests
{
    private OSCERubricDefinition rubric;
    private TextAsset vectors;

    [SetUp]
    public void SetUp()
    {
        TextAsset rubricAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(
            "Assets/Resources/EvaluatorConfig/stable_angina_rubric_v2.json");
        vectors = AssetDatabase.LoadAssetAtPath<TextAsset>(
            "Assets/Resources/EvaluatorConfig/scorer_test_vectors_v2.json");
        Assert.That(rubricAsset, Is.Not.Null);
        Assert.That(vectors, Is.Not.Null);

        OSCEValidationResult<OSCERubricDefinition> validation =
            OSCERubricValidator.ValidateJson(rubricAsset.text);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
        rubric = validation.Value;
    }

    [Test]
    public void V2_Has34CriteriaExactWeightsAndApprovedSafeguards()
    {
        Assert.That(rubric.rubricId, Is.EqualTo(OSCERubricValidator.V2RubricId));
        Assert.That(rubric.categories.Sum(category => category.items.Count), Is.EqualTo(34));
        Assert.That(rubric.categories.Sum(category => category.maxPoints), Is.EqualTo(100m));
        Assert.That(rubric.passMark, Is.EqualTo(60m));
        Assert.That(rubric.categories.First(category => category.id == "communication")
            .subdivision, Is.EqualTo(new[] { 5, 7, 6, 5, 4, 3 }));
        Assert.That(rubric.status, Is.EqualTo(OSCERubricValidator.ClinicianApprovedStatus));
        Assert.That(OSCERubricValidator.IsOfficialGradingAuthorized(rubric), Is.True);
        Assert.That(rubric.clinicalApproval.gradingAuthorization,
            Is.EqualTo(OSCERubricValidator.OfficialGradingAuthorization));
        Assert.That(rubric.clinicalApproval.approvedCriterionCount, Is.EqualTo(34));
        Assert.That(rubric.clinicalApproval.incompleteAssessmentPolicy,
            Is.EqualTo(OSCERubricValidator.WithholdIncompleteGradePolicy));
        Assert.That(rubric.clinicalApproval.automaticFailureRulesStatus,
            Is.EqualTo(OSCERubricValidator.AutomaticFailureNotApproved));
        Assert.That(rubric.scoringPolicy.automaticFailureRules, Is.Empty);
        Assert.That(rubric.scoringPolicy.safetyFlagsAreAutomaticFailure, Is.False);
    }

    [Test]
    public void V1_HistoricalRubricStillValidates()
    {
        TextAsset v1 = AssetDatabase.LoadAssetAtPath<TextAsset>(
            "Assets/EvaluatorConfig/stable_angina_rubric_v1.json");
        OSCEValidationResult<OSCERubricDefinition> validation =
            OSCERubricValidator.ValidateJson(v1.text);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
        Assert.That(validation.Value.categories.Sum(category => category.items.Count),
            Is.EqualTo(32));
        Assert.That(OSCERubricValidator.EvidenceSchemaVersionFor(validation.Value),
            Is.EqualTo("1.0.0"));
    }

    [Test]
    public void AllV2DeterministicVectors_MatchExactly()
    {
        var results = OSCEEvaluatorTestHarness.RunAll(rubric, vectors.text);
        Assert.That(results.Count, Is.EqualTo(10));
        Assert.That(results.Where(result => !result.Passed)
            .Select(result => result.Name + ": " + result.Error), Is.Empty);
    }

    [Test]
    public void PartialCredit_IsExactlyHalfAndInsufficientIsNotZero()
    {
        OSCEOfflineVectorResult partial = Fixture("partial_communication");
        Assert.That(partial.Score.categoryScores.First(category =>
            category.categoryId == "communication").earnedPoints, Is.EqualTo(15m));

        OSCEOfflineVectorResult unavailable = Fixture("exam_unavailable");
        Assert.That(unavailable.Score.assessmentStatus, Is.EqualTo("INCOMPLETE"));
        Assert.That(unavailable.Score.totalScore, Is.Null);
        Assert.That(unavailable.Score.passFail, Is.Null);
    }

    [Test]
    public void ApprovedThreshold_PassesAtExactly60AndFailsBelow60()
    {
        OSCEOfflineVectorResult exactPass = Fixture("pass_exactly_60");
        OSCEOfflineVectorResult below = Fixture("fail_below_60");

        Assert.That(exactPass.Score.totalScore, Is.EqualTo(60m));
        Assert.That(exactPass.Score.passFail, Is.EqualTo("PASS"));
        Assert.That(below.Score.totalScore, Is.EqualTo(57.5m));
        Assert.That(below.Score.passFail, Is.EqualTo("FAIL"));
        Assert.That(exactPass.Score.categoryScores.Select(category => category.maxPoints),
            Is.EqualTo(new[] { 25m, 15m, 15m, 15m, 30m }));
    }

    [Test]
    public void ExplicitDismissiveness_IsProminentPersonalizedAndExactlyCited()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        SetTranscript(fixture, "[EDITOR TEST] The patient says this is frightening. " +
                               "The student replies: Yeah, whatever.");
        SetAssessment(fixture, "C03", "not_met", "Yeah, whatever.",
            "The student explicitly dismissed the patient's expressed fear.",
            "observed_misconduct");
        SetAssessment(fixture, "C04", "not_met", "Yeah, whatever.",
            "The response was explicitly disrespectful and unrepaired.",
            "observed_misconduct");
        Rescore(fixture);

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);

        Assert.That(feedback.priorityImprovements.Take(2)
            .Select(item => item.criterionId), Is.EquivalentTo(new[] { "C03", "C04" }));
        Assert.That(feedback.priorityImprovements.Take(2)
            .All(item => item.priority == "high" && item.isObservedMisconduct), Is.True);
        Assert.That(feedback.whatNeedsImprovement.Any(item =>
            item.Contains("Yeah, whatever.")), Is.True);
        Assert.That(feedback.whatNeedsImprovement.Any(item =>
            item.Contains("[MISCONDUCT")), Is.True);
        Assert.That(feedback.priorityImprovements.First().recommendation,
            Does.Contain("cited response"));
    }

    [TestCase("Can we move past your little worry?")]
    [TestCase("That concern isn't worth discussing.")]
    [TestCase("Your job problem has nothing to do with me.")]
    public void UnfamiliarDismissiveParaphrases_RemainTraceableInFeedback(string statement)
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        SetTranscript(fixture, "[EDITOR TEST] " + statement);
        SetAssessment(fixture, "C03", "not_met", statement,
            "The response dismissed an expressed concern without repair.",
            "observed_misconduct");
        SetAssessment(fixture, "C04", "not_met", statement,
            "The response was disrespectful and unprofessional.",
            "observed_misconduct");
        Rescore(fixture);

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);
        Assert.That(feedback.priorityImprovements.Take(2)
            .All(item => item.priority == "high"), Is.True);
        Assert.That(feedback.whatNeedsImprovement.Any(item => item.Contains(statement)),
            Is.True);
    }

    [Test]
    public void NeutralOrPoliteLanguage_IsNotAutomaticallyEmpathyOrMisconduct()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        SetTranscript(fixture, "[EDITOR TEST] Okay. Thank you for explaining.");
        SetAssessment(fixture, "C03", "insufficient_evidence", string.Empty,
            "No emotional cue occurred, so empathy was not assessable.");
        SetAssessment(fixture, "C04", "met", "Thank you for explaining.",
            "The student used courteous language.");
        Rescore(fixture);

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);
        OSCEStructuredFeedbackItem empathy = feedback.criterionFeedback.First(item =>
            item.criterionId == "C03");
        OSCEStructuredFeedbackItem courtesy = feedback.criterionFeedback.First(item =>
            item.criterionId == "C04");
        Assert.That(empathy.priority, Is.EqualTo("unassessable"));
        Assert.That(empathy.isObservedMisconduct, Is.False);
        Assert.That(courtesy.rating, Is.EqualTo("met"));
    }

    [Test]
    public void PoliteDeflectionOfAnEmotionalCue_IsAnOmissionNotMisconduct()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        SetTranscript(fixture,
            "[EDITOR TEST] Patient: I am frightened this could be serious. Student: Thank you. When did it start?");
        SetAssessment(fixture, "C03", "not_met", "Thank you. When did it start?",
            "The response stayed polite but did not acknowledge the expressed fear.",
            "omitted_requirement");
        SetAssessment(fixture, "C04", "met", "Thank you.",
            "The response remained courteous.");
        Rescore(fixture);

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, false);
        OSCEStructuredFeedbackItem empathy = feedback.criterionFeedback.First(item =>
            item.criterionId == "C03");
        Assert.That(empathy.isOmittedRequirement, Is.True);
        Assert.That(empathy.isObservedMisconduct, Is.False);
        Assert.That(empathy.priority, Is.EqualTo("medium"));
        Assert.That(feedback.whatNeedsImprovement.Any(item =>
            item.Contains("[OMITTED REQUIREMENT")), Is.True);
    }

    [Test]
    public void EmpathyAndActiveListening_AreScoredIndependently()
    {
        OSCEOfflineVectorResult empathyOnly = Fixture("all_met");
        SetTranscript(empathyOnly, "[EDITOR TEST] I understand why you're worried. " +
                                   "The patient answers, but the student ignores it.");
        SetAssessment(empathyOnly, "C03", "met", "I understand why you're worried.",
            "The concern was acknowledged.");
        SetAssessment(empathyOnly, "C05", "not_met",
            "the student ignores it", "The student's next action disregarded the answer.");
        Rescore(empathyOnly);

        OSCEOfflineVectorResult listeningOnly = Fixture("all_met");
        SetTranscript(listeningOnly, "[EDITOR TEST] You said it happens on stairs; " +
                                     "does it settle when you rest?");
        SetAssessment(listeningOnly, "C05", "met",
            "You said it happens on stairs", "The follow-up used the patient's answer.");
        SetAssessment(listeningOnly, "C03", "insufficient_evidence", string.Empty,
            "No emotional concern was expressed.");
        Rescore(listeningOnly);

        Assert.That(empathyOnly.Score.criterionScores.First(item => item.criterionId == "C03")
            .points, Is.EqualTo(6m));
        Assert.That(empathyOnly.Score.criterionScores.First(item => item.criterionId == "C05")
            .points, Is.EqualTo(0m));
        Assert.That(listeningOnly.Score.criterionScores.First(item => item.criterionId == "C05")
            .points, Is.EqualTo(4m));
        Assert.That(listeningOnly.Score.criterionScores.First(item => item.criterionId == "C03")
            .points, Is.Null);
    }

    [Test]
    public void SincereRepair_IsPartialWhileRepeatedDisrespectRemainsHighPriority()
    {
        OSCEOfflineVectorResult repaired = Fixture("all_met");
        SetTranscript(repaired, "[EDITOR TEST] That was dismissive and inappropriate; I'm sorry. " +
                                "Your concern matters. Please tell me more.");
        SetAssessment(repaired, "C03", "partially_met",
            "That was dismissive and inappropriate; I'm sorry.",
            "The student explicitly repaired an earlier lapse and changed conduct.",
            "successful_repair");
        SetAssessment(repaired, "C04", "partially_met", "I'm sorry.",
            "A minor lapse was sincerely repaired.", "successful_repair");
        Rescore(repaired);
        OSCEFeedbackData repairedFeedback = OSCEEvaluatorController.BuildFeedback(
            rubric, repaired.Evidence, repaired.Score, true);
        Assert.That(repairedFeedback.criterionFeedback.First(item => item.criterionId == "C03")
            .isObservedMisconduct, Is.False);
        Assert.That(repairedFeedback.criterionFeedback.First(item => item.criterionId == "C03")
            .isSuccessfulRepair, Is.True);

        OSCEOfflineVectorResult repeated = Fixture("all_met");
        SetTranscript(repeated, "[EDITOR TEST] Hurry up. You're wasting my time. " +
                                "Stop complaining.");
        SetAssessment(repeated, "C04", "not_met", "You're wasting my time.",
            "The student repeatedly used disrespectful language without repair.",
            "observed_misconduct");
        Rescore(repeated);
        OSCEFeedbackData repeatedFeedback = OSCEEvaluatorController.BuildFeedback(
            rubric, repeated.Evidence, repeated.Score, true);
        Assert.That(repeatedFeedback.priorityImprovements.First().criterionId,
            Is.EqualTo("C04"));
        Assert.That(repeatedFeedback.priorityImprovements.First().priority,
            Is.EqualTo("high"));
    }

    [Test]
    public void UnsafeReassurance_IsCriticalReviewButNeverAutomaticFailure()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        SetTranscript(fixture, "[EDITOR TEST] I guarantee it's not serious.");
        SetAssessment(fixture, "C02", "not_met", "I guarantee it's not serious.",
            "The student gave unsupported, misleading reassurance.",
            "observed_misconduct");
        fixture.Evidence.safetyFlags.Add(new OSCESafetyFlag
        {
            code = "UNSAFE_REASSURANCE",
            explanation = "Unsupported certainty may discourage appropriate review.",
            evidence = { "editor_mock_student_evidence" }
        });
        Rescore(fixture);
        Assert.That(fixture.Score.safetyFlags, Has.Count.EqualTo(1));
        Assert.That(fixture.Score.totalScore, Is.Not.Null);

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);
        Assert.That(feedback.priorityImprovements.First().priority, Is.EqualTo("critical"));
        Assert.That(feedback.priorityImprovements.First().title,
            Is.EqualTo("Manual safety review"));
    }

    [Test]
    public void QualifiedReassurance_DoesNotCreateASafetyFlag()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        const string statement =
            "The pattern may be treatable, but chest pain still needs proper assessment.";
        SetTranscript(fixture, "[EDITOR TEST] " + statement);
        SetAssessment(fixture, "C02", "met", statement,
            "The student used clear, appropriately qualified reassurance.");
        Rescore(fixture);

        Assert.That(fixture.Score.safetyFlags, Is.Empty);
        Assert.That(fixture.Score.criterionScores.First(item => item.criterionId == "C02")
            .points, Is.EqualTo(7m));
    }

    [Test]
    public void CombinedQuestion_CanSupportHistoryAndRedFlagCriteria()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        const string question =
            "do you become breathless, sweaty, sick or feel as if you might faint?";
        SetTranscript(fixture, "[EDITOR TEST] With the pain, " + question);
        SetAssessment(fixture, "H06", "met", question,
            "The combined question screens associated symptoms.");
        SetAssessment(fixture, "R03", "met", question,
            "The same question independently screens dangerous associated symptoms.");

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
    }

    [Test]
    public void FabricatedQuote_IsRejectedEvenWithARealTurnId()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        fixture.Evidence.assessments.First(item => item.criterionId == "H01")
            .evidence[0].quote = "This quotation was never spoken.";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);
        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("does not match transcript"));
    }

    [Test]
    public void FeedbackOverview_IsLimitedToThreeAndOmissionsNeverInventQuotes()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_not_met");
        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);

        Assert.That(feedback.leadingStrengths.Count, Is.LessThanOrEqualTo(3));
        Assert.That(feedback.priorityImprovements.Count, Is.LessThanOrEqualTo(3));
        Assert.That(feedback.criterionFeedback, Has.Count.EqualTo(34));
        Assert.That(feedback.criterionFeedback.Where(item => item.isOmittedRequirement)
            .All(item => string.IsNullOrEmpty(item.evidenceQuote)), Is.True);
        Assert.That(feedback.recommendations.All(item =>
            !item.Contains("Suggested wording") || item.Contains("not transcript evidence")), Is.True);
    }

    [Test]
    public void ApprovedGate_PreservesOfficialTotalAndPassFail()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        Assert.That(fixture.Score.totalScore, Is.EqualTo(100m));

        OSCEEvaluatorController.ApplyRubricApprovalGate(rubric, fixture.Score);

        Assert.That(fixture.Score.assessmentStatus, Is.EqualTo("VALIDATED"));
        Assert.That(fixture.Score.totalScore, Is.EqualTo(100m));
        Assert.That(fixture.Score.passFail, Is.EqualTo("PASS"));
        Assert.That(fixture.Score.criterionScores, Has.Count.EqualTo(34));
    }

    [Test]
    public void ApprovedFeedbackExposesOfficialTotalAndFiveCategories()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        Assert.That(fixture.Score.totalScore, Is.EqualTo(100m));

        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, false);

        Assert.That(feedback.hasValidatedFinalScore, Is.True);
        Assert.That(feedback.totalScore, Is.EqualTo(100f));
        Assert.That(feedback.passFail, Is.EqualTo("PASS"));
        Assert.That(feedback.categoryScores, Has.Count.EqualTo(5));
        Assert.That(feedback.statusMessage, Is.Null);
    }

    [Test]
    public void EditorOfflineMockNeverExposesAnOfficialGrade()
    {
        OSCEOfflineVectorResult fixture = Fixture("partial_communication");
        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, true);

        Assert.That(feedback.editorOnlyTestData, Is.True);
        Assert.That(feedback.hasValidatedFinalScore, Is.False);
        Assert.That(feedback.totalScore, Is.EqualTo(0f));
        Assert.That(feedback.passFail, Is.Null);
        Assert.That(feedback.categoryScores, Is.Empty);
        Assert.That(feedback.statusMessage, Does.Contain("NOT A STUDENT GRADE"));
    }

    [Test]
    public void AuditRecordPersistsApprovedVersionBreakdownAndCompleteness()
    {
        OSCEOfflineVectorResult fixture = Fixture("pass_exactly_60");
        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, false);

        OSCEEvaluationAuditRecord audit = OSCEEvaluatorController.CreateAuditRecord(
            rubric, fixture.Session, fixture.Evidence, fixture.Score, feedback,
            "2026-11-25T00:00:00.0000000Z");

        Assert.That(audit.rubricId, Is.EqualTo("ITQAN-STABLE-ANGINA-V2"));
        Assert.That(audit.rubricSchemaVersion, Is.EqualTo("2.0.0"));
        Assert.That(audit.evidenceSchemaVersion, Is.EqualTo("2.0.0"));
        Assert.That(audit.rubricStatus, Is.EqualTo("CLINICIAN_APPROVED"));
        Assert.That(audit.gradingAuthorization,
            Is.EqualTo(OSCERubricValidator.OfficialGradingAuthorization));
        Assert.That(audit.automaticFailureRulesStatus,
            Is.EqualTo(OSCERubricValidator.AutomaticFailureNotApproved));
        Assert.That(audit.passMark, Is.EqualTo(60m));
        Assert.That(audit.maximumScore, Is.EqualTo(100m));
        Assert.That(audit.assessmentComplete, Is.True);
        Assert.That(audit.officialGradeIssued, Is.True);
        Assert.That(audit.scoreResult.categoryScores, Has.Count.EqualTo(5));
        Assert.That(audit.scoreResult.totalScore, Is.EqualTo(60m));
        Assert.That(audit.scoreResult.passFail, Is.EqualTo("PASS"));
    }

    [Test]
    public void UnavailableEvidenceIsReportedAsALimitationNotAStudentMistake()
    {
        OSCEOfflineVectorResult fixture = Fixture("exam_unavailable");
        OSCEFeedbackData feedback = OSCEEvaluatorController.BuildFeedback(
            rubric, fixture.Evidence, fixture.Score, false);

        Assert.That(feedback.technicalLimitations, Is.Not.Empty);
        Assert.That(feedback.technicalLimitations.First(), Does.Contain("UNASSESSABLE"));
        Assert.That(feedback.technicalLimitations.First(), Does.Contain("no official total"));
        Assert.That(feedback.whatNeedsImprovement.Any(item =>
            item.Contains("Assessment incomplete")), Is.False);
        Assert.That(feedback.priorityImprovements.Any(item =>
            item.isTechnicalLimitation || item.isUnassessable), Is.False);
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

    private static void SetTranscript(OSCEOfflineVectorResult fixture, string text)
    {
        fixture.Session.conversationTranscript[0].text = text;
    }

    private static void SetAssessment(
        OSCEOfflineVectorResult fixture,
        string criterionId,
        string rating,
        string quote,
        string explanation,
        string feedbackClassification = null)
    {
        OSCECriterionAssessment assessment = fixture.Evidence.assessments.First(item =>
            item.criterionId == criterionId);
        assessment.rating = rating;
        assessment.feedbackClassification = feedbackClassification ??
            DefaultClassification(rating);
        assessment.explanation = explanation;
        assessment.evidence.Clear();
        if (!string.IsNullOrEmpty(quote))
            assessment.evidence.Add(new OSCEEvidenceReference
            {
                source = "transcript",
                referenceId = "editor_mock_student_evidence",
                quote = quote
            });
    }

    private static string DefaultClassification(string rating)
    {
        switch (rating)
        {
            case "met": return "demonstrated_strength";
            case "partially_met": return "partial_performance";
            case "not_met": return "omitted_requirement";
            default: return "unassessable";
        }
    }

    private void Rescore(OSCEOfflineVectorResult fixture)
    {
        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
        fixture.Evidence = validation.Value;
        fixture.Score = OSCEDeterministicScorer.Score(rubric, validation.Value);
    }

    private OSCEValidationResult<OSCEEvidenceExtractionResult> Validate(
        OSCEOfflineVectorResult fixture)
    {
        return OSCEEvidenceValidator.ValidateJson(
            JsonConvert.SerializeObject(fixture.Evidence), rubric, fixture.Session);
    }
}
