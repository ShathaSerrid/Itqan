using System;
using System.Collections.Generic;
using System.Linq;

public static class OSCEDeterministicScorer
{
    public static OSCEScoreResult Score(
        OSCERubricDefinition rubric,
        OSCEEvidenceExtractionResult evidence)
    {
        if (rubric == null) throw new ArgumentNullException(nameof(rubric));
        if (evidence == null) throw new ArgumentNullException(nameof(evidence));

        var score = new OSCEScoreResult();
        var assessmentMap = evidence.assessments.ToDictionary(
            item => item.criterionId, item => item, StringComparer.Ordinal);
        bool incomplete = evidence.transcriptQuality != "complete" ||
                          evidence.examinationLogQuality != "instrumented";

        foreach (OSCERubricCategory category in rubric.categories)
        {
            decimal earned = 0m;
            bool categoryAssessable = true;

            foreach (OSCERubricCriterion criterion in category.items)
            {
                OSCECriterionAssessment assessment = assessmentMap[criterion.id];
                decimal? criterionPoints = PointsForRating(
                    assessment.rating, criterion.maxPoints);
                if (!criterionPoints.HasValue)
                {
                    incomplete = true;
                    categoryAssessable = false;
                }
                else
                {
                    earned += criterionPoints.Value;
                }

                score.criterionScores.Add(new OSCECriterionScore
                {
                    criterionId = criterion.id,
                    categoryId = category.id,
                    rating = assessment.rating,
                    points = criterionPoints,
                    maxPoints = criterion.maxPoints,
                    explanation = assessment.explanation
                });
            }

            earned = Math.Min(earned, category.maxPoints);
            score.categoryScores.Add(new OSCECategoryScore
            {
                categoryId = category.id,
                label = category.label,
                earnedPoints = earned,
                maxPoints = category.maxPoints,
                fullyAssessable = categoryAssessable &&
                                  IsCategorySourceAvailable(category, evidence)
            });
        }

        if (score.categoryScores.Any(category => !category.fullyAssessable))
            incomplete = true;

        score.safetyFlags = evidence.safetyFlags ?? new List<OSCESafetyFlag>();
        if (incomplete)
        {
            score.assessmentStatus = "INCOMPLETE";
            score.totalScore = null;
            score.passFail = null;
        }
        else
        {
            decimal total = score.categoryScores.Sum(category => category.earnedPoints);
            score.assessmentStatus = "VALIDATED";
            score.totalScore = total;
            score.passFail = total >= rubric.passMark ? "PASS" : "FAIL";
        }

        return score;
    }

    private static decimal? PointsForRating(string rating, decimal maxPoints)
    {
        switch (rating)
        {
            case "met": return maxPoints;
            case "partially_met": return maxPoints * 0.5m;
            case "not_met": return 0m;
            case "insufficient_evidence": return null;
            default: throw new InvalidOperationException("Unsupported rating: " + rating);
        }
    }

    private static bool IsCategorySourceAvailable(
        OSCERubricCategory category,
        OSCEEvidenceExtractionResult evidence)
    {
        bool needsTranscript = category.items.Any(item => item.evidenceSource == "transcript");
        bool needsExamination = category.items.Any(item => item.evidenceSource == "examination_log");
        return (!needsTranscript || evidence.transcriptQuality == "complete") &&
               (!needsExamination || evidence.examinationLogQuality == "instrumented");
    }
}
