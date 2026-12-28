using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public sealed class OSCEOfflineVectorResult
{
    public string Name;
    public bool Passed;
    public string Error;
    public OSCEEvaluationSessionRecord Session;
    public OSCEEvidenceExtractionResult Evidence;
    public OSCEScoreResult Score;
}

/// <summary>
/// Deterministic, explicitly synthetic evaluator fixtures. This never represents
/// real student performance and never calls Convai, Gemini, or a network service.
/// </summary>
public static class OSCEEvaluatorTestHarness
{
    public static List<OSCEOfflineVectorResult> RunAll(
        OSCERubricDefinition rubric, string vectorsJson)
    {
        var results = new List<OSCEOfflineVectorResult>();
        JObject root = JObject.Parse(vectorsJson);
        string vectorSchemaVersion = (string)root["schemaVersion"];
        if (vectorSchemaVersion != "1.0.0" && vectorSchemaVersion != "2.0.0")
            throw new InvalidOperationException("Unsupported scorer test-vector schemaVersion.");

        foreach (JObject vector in (JArray)root["vectors"])
            results.Add(RunVector(rubric, vector));
        return results;
    }

    public static OSCEOfflineVectorResult RunVector(
        OSCERubricDefinition rubric, JObject vector)
    {
        var result = new OSCEOfflineVectorResult { Name = (string)vector["name"] };
        try
        {
            JObject ratings = ExpandRatings(rubric, vector);
            result.Session = BuildSyntheticSession(rubric, result.Name);
            OSCEEvidenceExtractionResult syntheticEvidence =
                BuildSyntheticEvidence(rubric, result.Session, ratings);
            string evidenceJson = JsonConvert.SerializeObject(syntheticEvidence);
            OSCEValidationResult<OSCEEvidenceExtractionResult> validation =
                OSCEEvidenceValidator.ValidateJson(evidenceJson, rubric, result.Session);
            if (!validation.IsValid)
                throw new InvalidOperationException(validation.Summary());

            result.Evidence = validation.Value;
            result.Score = OSCEDeterministicScorer.Score(rubric, validation.Value);
            ValidateExpected(result.Score, (JObject)vector["expected"]);
            result.Passed = true;
        }
        catch (Exception exception)
        {
            result.Passed = false;
            result.Error = exception.Message;
        }
        return result;
    }

    private static JObject ExpandRatings(
        OSCERubricDefinition rubric, JObject vector)
    {
        var expanded = new JObject();
        JObject explicitRatings = vector["ratings"] as JObject ?? new JObject();
        string defaultRating = (string)vector["defaultRating"];
        foreach (OSCERubricCriterion criterion in rubric.categories
                     .SelectMany(category => category.items))
        {
            JToken rating = explicitRatings[criterion.id];
            if (rating == null && !string.IsNullOrWhiteSpace(defaultRating))
                rating = defaultRating;
            if (rating == null)
                throw new InvalidOperationException(
                    "Test vector is missing rating for " + criterion.id + ".");
            expanded[criterion.id] = rating.DeepClone();
        }
        return expanded;
    }

    private static OSCEEvaluationSessionRecord BuildSyntheticSession(
        OSCERubricDefinition rubric, string vectorName)
    {
        DateTime started = DateTime.UtcNow.AddMinutes(-2);
        var session = new OSCEEvaluationSessionRecord
        {
            schemaVersion = "1.0",
            sessionId = "editor_mock_" + vectorName + "_" + Guid.NewGuid().ToString("N"),
            caseId = rubric.caseId,
            startedAtUtc = started.ToString("O"),
            endedAtUtc = DateTime.UtcNow.ToString("O"),
            completionStatus = "editor_mock_completed",
            completionReason = "offline_test_vector",
            // Synthetic fixtures contain a committed student turn, so their
            // collection metadata must describe a complete captured transcript.
            // Editor-only status is carried separately by editorOnlyTestData.
            transcriptCollectionStatus = "captured",
            examinationDataStatus = "editor_test_data",
            examinationSystemStatus = "instrumented",
            editorOnlyTestData = true
        };
        session.conversationTranscript.Add(new OSCEConversationTurnRecord
        {
            turnId = "editor_mock_student_evidence",
            speaker = "student",
            speakerDisplayName = "[EDITOR TEST] Student",
            text = "[EDITOR TEST] Synthetic student evidence for deterministic scorer validation only.",
            sequence = 1,
            timestampUtc = started.AddSeconds(5).ToString("O"),
            committedAtUtc = started.AddSeconds(6).ToString("O")
        });

        foreach (OSCERubricCriterion criterion in rubric.categories
                     .SelectMany(category => category.items)
                     .Where(item => item.evidenceSource == "examination_log"))
        {
            session.examinationRecords.Add(new OSCEExaminationRecord
            {
                recordId = "editor_mock_exam_" + criterion.id,
                action = "[EDITOR TEST] " + criterion.name,
                timestampUtc = started.AddSeconds(20 + session.examinationRecords.Count).ToString("O"),
                completionStatus = "completed",
                actualFindings = "[EDITOR TEST] Synthetic completed examination event."
            });
        }
        return session;
    }

    private static OSCEEvidenceExtractionResult BuildSyntheticEvidence(
        OSCERubricDefinition rubric,
        OSCEEvaluationSessionRecord session,
        JObject ratings)
    {
        var criteria = rubric.categories.SelectMany(category => category.items).ToList();
        bool transcriptUnavailable = criteria.Any(criterion =>
            criterion.evidenceSource == "transcript" &&
            (string)ratings[criterion.id] == "insufficient_evidence");
        bool examinationUnavailable = criteria.Any(criterion =>
            criterion.evidenceSource == "examination_log" &&
            (string)ratings[criterion.id] == "insufficient_evidence");
        session.examinationSystemStatus =
            examinationUnavailable ? "not_instrumented" : "instrumented";

        var evidence = new OSCEEvidenceExtractionResult
        {
            schemaVersion = OSCERubricValidator.EvidenceSchemaVersionFor(rubric),
            sessionId = session.sessionId,
            rubricId = rubric.rubricId,
            transcriptQuality = transcriptUnavailable ? "unavailable" : "complete",
            examinationLogQuality = examinationUnavailable ? "not_instrumented" : "instrumented"
        };

        foreach (OSCERubricCriterion criterion in criteria)
        {
            string rating = (string)ratings[criterion.id];
            var assessment = new OSCECriterionAssessment
            {
                criterionId = criterion.id,
                rating = rating,
                feedbackClassification = rubric.rubricId == OSCERubricValidator.V2RubricId
                    ? SyntheticClassification(rating)
                    : null,
                explanation = "[EDITOR TEST] Synthetic rating from scorer test vector."
            };
            if (rating == "met" || rating == "partially_met")
            {
                if (criterion.evidenceSource == "transcript")
                {
                    assessment.evidence.Add(new OSCEEvidenceReference
                    {
                        source = "transcript",
                        referenceId = "editor_mock_student_evidence",
                        quote = "[EDITOR TEST]"
                    });
                }
                else
                {
                    assessment.evidence.Add(new OSCEEvidenceReference
                    {
                        source = "examination_log",
                        referenceId = "editor_mock_exam_" + criterion.id,
                        quote = "completed"
                    });
                }
            }
            evidence.assessments.Add(assessment);
        }
        return evidence;
    }

    private static string SyntheticClassification(string rating)
    {
        switch (rating)
        {
            case "met": return "demonstrated_strength";
            case "partially_met": return "partial_performance";
            case "not_met": return "omitted_requirement";
            default: return "technical_limitation";
        }
    }

    private static void ValidateExpected(OSCEScoreResult score, JObject expected)
    {
        string expectedStatus = (string)expected["assessmentStatus"];
        if (score.assessmentStatus != expectedStatus)
            throw new InvalidOperationException(
                "Expected status " + expectedStatus + " but got " + score.assessmentStatus + ".");

        JObject expectedCategories = (JObject)expected["categoryScores"];
        foreach (JProperty expectedCategory in expectedCategories.Properties())
        {
            decimal expectedPoints = expectedCategory.Value.Value<decimal>();
            OSCECategoryScore actual = score.categoryScores.FirstOrDefault(
                category => category.categoryId == expectedCategory.Name);
            if (actual == null || actual.earnedPoints != expectedPoints)
                throw new InvalidOperationException(
                    expectedCategory.Name + " expected " + expectedPoints + " but got " +
                    (actual == null ? "missing" : actual.earnedPoints.ToString(CultureInfo.InvariantCulture)) + ".");
        }

        JToken total = expected["totalScore"];
        if (total.Type == JTokenType.Null)
        {
            if (score.totalScore.HasValue)
                throw new InvalidOperationException("Expected totalScore null.");
        }
        else if (!score.totalScore.HasValue || score.totalScore.Value != total.Value<decimal>())
        {
            throw new InvalidOperationException("Unexpected totalScore.");
        }

        string expectedPassFail = expected["passFail"].Type == JTokenType.Null
            ? null
            : (string)expected["passFail"];
        if (score.passFail != expectedPassFail)
            throw new InvalidOperationException("Unexpected passFail.");
    }
}
