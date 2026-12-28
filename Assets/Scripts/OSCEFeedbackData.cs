using System;
using System.Collections.Generic;

/// <summary>
/// Evaluator-neutral feedback payload for one completed OSCE station.
/// The future evaluator can construct this object and pass it to
/// ITQANWelcomeUI.ReceiveEvaluationResults without depending on the UI layout.
/// </summary>
[Serializable]
public sealed class OSCEFeedbackData
{
    public string assessmentStatus;
    public string statusMessage;
    public bool hasValidatedFinalScore;
    public float totalScore;
    public string passFail;
    public bool editorOnlyTestData;
    public List<OSCEFeedbackCategoryScore> categoryScores =
        new List<OSCEFeedbackCategoryScore>();
    public List<string> whatYouDidWell = new List<string>();
    public List<string> whatNeedsImprovement = new List<string>();
    public List<string> recommendations = new List<string>();
    public List<string> technicalLimitations = new List<string>();
    public List<OSCEStructuredFeedbackItem> criterionFeedback =
        new List<OSCEStructuredFeedbackItem>();
    public List<OSCEStructuredFeedbackItem> leadingStrengths =
        new List<OSCEStructuredFeedbackItem>();
    public List<OSCEStructuredFeedbackItem> priorityImprovements =
        new List<OSCEStructuredFeedbackItem>();

    public bool HasAnyItems()
    {
        return hasValidatedFinalScore ||
               !string.IsNullOrWhiteSpace(statusMessage) ||
               HasText(whatYouDidWell) ||
               HasText(whatNeedsImprovement) ||
               HasText(recommendations) ||
               HasText(technicalLimitations);
    }

    private static bool HasText(List<string> items)
    {
        if (items == null)
            return false;

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(items[i]))
                return true;
        }

        return false;
    }
}

[Serializable]
public sealed class OSCEStructuredFeedbackItem
{
    public string criterionId;
    public string categoryId;
    public string title;
    public string rating;
    public string feedbackClassification;
    public string priority;
    public string observedBehavior;
    public string evidenceSource;
    public string evidenceReferenceId;
    public string evidenceQuote;
    public string whyItMatters;
    public string recommendation;
    public string suggestedWording;
    public bool isObservedMisconduct;
    public bool isOmittedRequirement;
    public bool isSuccessfulRepair;
    public bool isTechnicalLimitation;
    public bool isUnassessable;
}

[Serializable]
public sealed class OSCEFeedbackCategoryScore
{
    public string label;
    public float earnedPoints;
    public float maxPoints;
    /// <summary>False when the category could not be marked (for example, no usable conversation
    /// evidence). The results screen still lists it, marked "Not scored".</summary>
    public bool scored = true;
}

public enum OSCEFeedbackDisplayState
{
    Unavailable,
    Loading,
    Ready,
    Error
}
