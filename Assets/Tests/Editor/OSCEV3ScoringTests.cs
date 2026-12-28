using System;
using System.Linq;
using NUnit.Framework;

public sealed class OSCEV3ScoringTests
{
    [TestCase(true, true, 100, "PASS")]
    [TestCase(true, false, 70, "PASS")]
    [TestCase(false, true, 30, "FAIL")]
    [TestCase(false, false, 0, "FAIL")]
    public void ClinicalAndCommunicationAreIndependent(bool clinical, bool communication,
        int expected, string grade)
    {
        var config = OSCEV3Configuration.Load();
        var session = Session(config, clinical);
        var result = OSCEV3Scorer.Score(config, session, Evidence(config, clinical, communication));
        Assert.That(result.total, Is.EqualTo(expected));
        Assert.That(result.grade, Is.EqualTo(grade));
        Assert.That(result.clinical, Is.EqualTo(clinical ? 70 : 0));
        Assert.That(result.communication, Is.EqualTo(communication ? 30 : 0));
    }

    [Test]
    public void PhysicalSelectionAndUniqueSitesAreScoredSeparately()
    {
        var config = OSCEV3Configuration.Load();
        var session = Session(config, false);
        session.examinationRecords.Add(Record("blood_pressure", "selected"));
        session.examinationRecords.Add(Record("blood_pressure", "incorrect"));
        session.examinationRecords.Add(Record("cardiac_auscultation_point", "completed", "aortic_area"));
        session.examinationRecords.Add(Record("cardiac_auscultation_point", "completed", "aortic_area"));
        session.examinationRecords.Add(Record("cardiac_auscultation_point", "completed", "mitral_area"));
        session.examinationRecords.Add(Record("pulse_oximetry", "completed"));
        var result = OSCEV3Scorer.Score(config, session, Evidence(config, false, false));
        var physical = result.categories.Single(c => c.id == "physical_examination");
        Assert.That(physical.normalized, Is.EqualTo(3.25m));
        Assert.That(result.physicalDeduction, Is.Zero);
        Assert.That(physical.criteria.Single(i => i.id == "P04").executionPoints, Is.Zero);
        Assert.That(physical.criteria.Single(i => i.id == "P09").executionPoints, Is.EqualTo(1.5m));
    }

    [Test]
    public void EmpathyOpportunityNormalizesButOrdinaryOmissionStillCostsPoints()
    {
        var config = OSCEV3Configuration.Load();
        var session = Session(config, true);
        var evidence = Evidence(config, true, true);
        var empathy = evidence.assessments.Single(a => a.criterionId == "C03");
        empathy.rating = "insufficient_evidence";
        empathy.feedbackClassification = "unassessable";
        evidence.assessments.Single(a => a.criterionId == "C04").rating = "not_met";
        var result = OSCEV3Scorer.Score(config, session, evidence);
        var communication = result.categories.Last();
        Assert.That(communication.applicableMaximum, Is.EqualTo(22m));
        Assert.That(communication.raw, Is.EqualTo(17m));
        Assert.That(communication.normalized, Is.EqualTo(23.1818m));
    }

    [Test]
    public void LateConsentCannotAwardConsentPoints()
    {
        var config = OSCEV3Configuration.Load();
        var session = Session(config, true);
        session.conversationTranscript[1].timestampUtc = "2026-12-04T10:02:00Z";
        var result = OSCEV3Scorer.Score(config, session, Evidence(config, true, true));
        Assert.That(result.communication, Is.EqualTo(28m));
    }

    [Test]
    public void IrrelevantFixtureDeductionIsDistinctCappedAndCannotGoBelowZero()
    {
        var baseline = OSCEV3Configuration.Load();
        // Round-trip the fixture so test procedure changes never touch the active configuration.
        var station = Newtonsoft.Json.JsonConvert.DeserializeObject<OSCEV3Configuration.Case>(
            Newtonsoft.Json.JsonConvert.SerializeObject(baseline.station));
        var extras = new[] { "fixture_a", "fixture_b", "fixture_c", "fixture_d" };
        station.procedures = station.procedures.Concat(extras.Select(type =>
            new OSCEV3Configuration.Procedure
            {
                type = type, pointType = type, classification = "irrelevant", sites = Array.Empty<string>()
            })).ToArray();
        var config = new OSCEV3Configuration(baseline.rubric, station);
        var session = Session(config, false);
        foreach (string type in extras) session.examinationRecords.Add(Record(type, "selected"));
        session.examinationRecords.Add(Record(extras[0], "selected"));
        var result = OSCEV3Scorer.Score(config, session, Evidence(config, false, false));
        Assert.That(result.physicalDeduction, Is.EqualTo(3m));
        Assert.That(result.irrelevantProcedures.Count, Is.EqualTo(4));
        Assert.That(result.categories[1].normalized, Is.Zero);
    }

    [Test]
    public void MissingEvidenceCannotIssueAGradeOrAutoAwardCategoryPoints()
    {
        var config = OSCEV3Configuration.Load();
        var session = Session(config, true);
        session.examinationRecords.RemoveAll(r => r.examinationType == "electrocardiogram");
        var result = OSCEV3Scorer.Score(config, session, null);
        Assert.That(result.total, Is.Null);
        Assert.That(result.grade, Is.Null);
        Assert.That(result.categories.Last().normalized, Is.Null);
        Assert.That(result.categories[1].criteria.Last().status, Is.EqualTo("technical_failure"));
    }

    private static OSCEEvaluationSessionRecord Session(OSCEV3Configuration config, bool good)
    {
        var session = new OSCEEvaluationSessionRecord { sessionId = "fixture", caseId = "CASE-01" };
        session.conversationTranscript.Add(new OSCEConversationTurnRecord
            { turnId = "student", speaker = "student", text = "May I examine you?", sequence = 1, timestampUtc = "2026-12-04T10:00:00Z" });
        session.conversationTranscript.Add(new OSCEConversationTurnRecord
            { turnId = "patient", speaker = "patient", text = "Yes.", sequence = 2, timestampUtc = "2026-12-04T10:00:01Z" });
        foreach (var procedure in config.station.procedures.Where(p => p.classification == "required"))
        {
            session.examinationRecords.Add(Record(procedure.type, "available"));
            if (!good) continue;
            foreach (string site in procedure.sites.DefaultIfEmpty(""))
                session.examinationRecords.Add(Record(procedure.pointType, "completed", site));
        }
        if (good)
            foreach (var question in config.station.reasoning)
                session.reasoningAnswers.Add(new OSCEReasoningAnswer
                    { questionId = question.id, optionId = question.options.Single(o => o.credit == 1).id });
        return session;
    }

    private static OSCEExaminationRecord Record(string type, string status, string location = "") =>
        new OSCEExaminationRecord
        {
            recordId = Guid.NewGuid().ToString("N"), sessionId = "fixture", examinationType = type,
            completionStatus = status, availabilityStatus = "available", anatomicalLocation = location,
            actualFindings = status == "completed" ? "Fixture finding" : "",
            startedAtUtc = status == "completed" ? "2026-12-04T10:01:00Z" : null,
            placementStatus = status == "incorrect" ? "incorrect" : "correct", techniqueStatus = "correct"
        };

    private static OSCEEvidenceExtractionResult Evidence(OSCEV3Configuration config,
        bool clinical, bool communication)
    {
        var evidence = new OSCEEvidenceExtractionResult { transcriptQuality = "complete" };
        foreach (var category in config.Description(true, true).categories)
        foreach (var item in category.items)
        {
            bool met = category.id == "communication" ? communication : clinical;
            var assessment = new OSCECriterionAssessment
            {
                criterionId = item.id, rating = met ? "met" : "not_met",
                explanation = "Fixture evidence."
            };
            if (item.id == "C01_4")
            {
                assessment.evidence.Add(new OSCEEvidenceReference { referenceId = "student" });
                assessment.evidence.Add(new OSCEEvidenceReference { referenceId = "patient" });
            }
            evidence.assessments.Add(assessment);
        }
        return evidence;
    }
}
