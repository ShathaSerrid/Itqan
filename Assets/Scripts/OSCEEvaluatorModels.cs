using System;
using System.Collections.Generic;

[Serializable]
public sealed class OSCERubricDefinition
{
    public string schemaVersion;
    public string evidenceSchemaVersion;
    public string rubricId;
    public string status;
    public string caseId;
    public string caseName;
    public int stationDurationSeconds;
    public decimal passMark;
    public decimal maximumScore;
    public OSCEClinicalApproval clinicalApproval;
    public OSCERubricScoringPolicy scoringPolicy;
    public List<OSCERubricCategory> categories = new List<OSCERubricCategory>();
}

[Serializable]
public sealed class OSCEClinicalApproval
{
    public string gradingAuthorization;
    public string approvedRubricId;
    public string approvedSchemaVersion;
    public int approvedCriterionCount;
    public decimal approvedPassMark;
    public string incompleteAssessmentPolicy;
    public string automaticFailureRulesStatus;
    public string approvalBasis;
}

[Serializable]
public sealed class OSCERubricScoringPolicy
{
    public bool officialGradingEnabled;
    public string incompleteAssessmentPolicy;
    public List<string> automaticFailureRules = new List<string>();
    public bool safetyFlagsAreAutomaticFailure;
}

[Serializable]
public sealed class OSCERubricCategory
{
    public string id;
    public string label;
    public decimal maxPoints;
    public List<int> subdivision = new List<int>();
    public List<OSCERubricCriterion> items = new List<OSCERubricCriterion>();
}

[Serializable]
public sealed class OSCERubricCriterion
{
    public string id;
    public string name;
    public decimal maxPoints;
    public string evidenceSource;
    public string creditEvidence;
    public string fullCreditEvidence;
    public string partialCreditEvidence;
    public string zeroCreditEvidence;
    public string evidenceRequirements;
    public string feedbackRecommendation;
    public string suggestedWording;
    public string provenance;
}

[Serializable]
public sealed class OSCEEvidenceExtractionResult
{
    public string schemaVersion;
    public string sessionId;
    public string rubricId;
    public string transcriptQuality;
    public string examinationLogQuality;
    public List<OSCECriterionAssessment> assessments = new List<OSCECriterionAssessment>();
    public List<OSCESafetyFlag> safetyFlags = new List<OSCESafetyFlag>();
}

[Serializable]
public sealed class OSCECriterionAssessment
{
    public string criterionId;
    public string rating;
    public string feedbackClassification;
    public List<OSCEEvidenceReference> evidence = new List<OSCEEvidenceReference>();
    public string explanation;
}

[Serializable]
public sealed class OSCEEvidenceReference
{
    public string source;
    public string referenceId;
    public string quote;
}

[Serializable]
public sealed class OSCESafetyFlag
{
    public string code;
    public string explanation;
    public List<string> evidence = new List<string>();
}

[Serializable]
public sealed class OSCECriterionScore
{
    public string criterionId;
    public string categoryId;
    public string rating;
    public decimal? points;
    public decimal maxPoints;
    public string explanation;
}

[Serializable]
public sealed class OSCECategoryScore
{
    public string categoryId;
    public string label;
    public decimal earnedPoints;
    public decimal maxPoints;
    public bool fullyAssessable;
}

[Serializable]
public sealed class OSCEScoreResult
{
    public string assessmentStatus;
    public List<OSCECategoryScore> categoryScores = new List<OSCECategoryScore>();
    public List<OSCECriterionScore> criterionScores = new List<OSCECriterionScore>();
    public decimal? totalScore;
    public string passFail;
    public List<OSCESafetyFlag> safetyFlags = new List<OSCESafetyFlag>();
}

[Serializable]
public sealed class OSCEEvaluationAuditRecord
{
    public string schemaVersion = "1.0.0";
    public string generatedAtUtc;
    public string sessionId;
    public string caseId;
    public string rubricId;
    public string rubricSchemaVersion;
    public string evidenceSchemaVersion;
    public string rubricStatus;
    public string gradingAuthorization;
    public string automaticFailureRulesStatus;
    public decimal passMark;
    public decimal maximumScore;
    public bool assessmentComplete;
    public bool officialGradeIssued;
    public OSCEEvidenceExtractionResult evidenceResult;
    public OSCEScoreResult scoreResult;
    public OSCEFeedbackData feedbackResult;
}

public sealed class OSCEValidationResult<T>
{
    public T Value;
    public readonly List<string> Errors = new List<string>();
    public bool IsValid => Errors.Count == 0 && Value != null;

    public string Summary()
    {
        return Errors.Count == 0 ? string.Empty : string.Join("; ", Errors);
    }
}
