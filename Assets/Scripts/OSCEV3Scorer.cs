using System;
using System.Collections.Generic;
using System.Linq;

[Serializable]
public sealed class OSCEReasoningAnswer
{
    public string questionId, optionId;
}

[Serializable]
public sealed class OSCEV3Result
{
    public string schemaVersion = "3.0.0";
    public string rubricId;
    public string sessionId, state, grade;
    public decimal? total, clinical, communication;
    public decimal physicalDeduction;
    public List<string> irrelevantProcedures = new List<string>();
    public List<OSCEV3CategoryResult> categories = new List<OSCEV3CategoryResult>();
    public List<OSCESafetyFlag> safetyFlags = new List<OSCESafetyFlag>();
}

[Serializable]
public sealed class OSCEV3CategoryResult
{
    public string id, label;
    public decimal maximum, applicableMaximum, raw;
    public decimal? normalized;
    public List<OSCEV3CriterionResult> criteria = new List<OSCEV3CriterionResult>();
}

[Serializable]
public sealed class OSCEV3CriterionResult
{
    public string id, label, status, reason;
    public string feedbackClassification, recommendation;
    public decimal maximum, applicableMaximum;
    public decimal? points, selectionPoints, executionPoints;
    public List<string> recordIds = new List<string>();
    public List<OSCEEvidenceReference> evidence = new List<OSCEEvidenceReference>();
    public List<OSCEV3CriterionResult> components = new List<OSCEV3CriterionResult>();
}

internal static class OSCEV3Scorer
{
    internal static OSCEV3Result Score(OSCEV3Configuration config,
        OSCEEvaluationSessionRecord session, OSCEEvidenceExtractionResult evidence)
    {
        var result = new OSCEV3Result { rubricId = config.RubricId, sessionId = session.sessionId };
        var assessments = (evidence?.assessments ?? new List<OSCECriterionAssessment>())
            .ToDictionary(a => a.criterionId, StringComparer.Ordinal);
        var records = (session.examinationRecords ?? new List<OSCEExaminationRecord>())
            .Where(r => r != null && r.sessionId == session.sessionId && !r.editorOnlyTestData)
            .ToList();
        result.safetyFlags.AddRange(evidence?.safetyFlags ?? new List<OSCESafetyFlag>());
        foreach (var procedure in config.station.procedures)
        {
            if ((procedure.classification == "irrelevant" || procedure.classification == "unsafe") &&
                records.Any(r => r.examinationType == procedure.type && Deliberate(r)))
            {
                if (procedure.classification == "irrelevant") result.irrelevantProcedures.Add(procedure.type);
                else result.safetyFlags.Add(new OSCESafetyFlag
                {
                    code = "unsafe_examination", explanation = "Case-configured unsafe examination attempted.",
                    evidence = records.Where(r => r.examinationType == procedure.type && Deliberate(r))
                        .Select(r => r.recordId).ToList()
                });
            }
        }
        result.physicalDeduction = Math.Min(config.station.maximumIrrelevantDeduction,
            result.irrelevantProcedures.Count * config.station.irrelevantDeductionPerProcedure);

        bool technical = false;
        foreach (var category in config.rubric.categories)
        {
            var scored = new OSCEV3CategoryResult
                { id = category.id, label = category.label, maximum = category.points };
            foreach (var criterion in category.criteria)
            {
                OSCEV3CriterionResult item;
                if (category.id == "physical_examination")
                    item = Physical(config, criterion, records);
                else if (category.id == "diagnosis_reasoning")
                    item = Reasoning(config, criterion, session);
                else
                    item = Conversation(criterion, session, assessments, evidence?.transcriptQuality, records);
                technical |= item.status == "technical_failure" ||
                    item.components.Any(p => p.status == "technical_failure");
                scored.criteria.Add(item);
                scored.applicableMaximum += item.applicableMaximum;
                scored.raw += item.points ?? 0m;
            }
            if (scored.applicableMaximum > 0)
            {
                decimal normalized = scored.raw * scored.maximum / scored.applicableMaximum;
                if (category.id == "physical_examination")
                    normalized -= result.physicalDeduction;
                scored.normalized = Math.Round(Math.Min(scored.maximum, Math.Max(0m, normalized)), 4);
            }
            result.categories.Add(scored);
        }
        bool anyDialogue = result.categories.Where(c => OSCEV3Configuration.IsConversation(c.id))
            .Any(c => c.applicableMaximum > 0);
        bool complete = !technical && result.categories.All(c => c.normalized.HasValue) &&
                        !session.editorOnlyTestData && anyDialogue &&
                        session.conversationTranscript.Any(t => t.speaker == "student" &&
                            !string.IsNullOrWhiteSpace(t.text));
        result.state = complete ? "completed" : anyDialogue ? "provisional" : "failed";
        result.communication = result.categories.Last().normalized;
        var clinical = result.categories.Take(4).ToList();
        if (clinical.All(c => c.normalized.HasValue)) result.clinical = clinical.Sum(c => c.normalized);
        if (anyDialogue && result.clinical.HasValue && result.communication.HasValue)
            result.total = result.clinical + result.communication;
        if (complete) result.grade = result.total >= config.rubric.passMark ? "PASS" : "FAIL";
        return result;
    }

    private static bool Deliberate(OSCEExaminationRecord r) =>
        r.completionStatus == OSCEExaminationStatus.Selected ||
        (!string.IsNullOrWhiteSpace(r.startedAtUtc) &&
         r.completionStatus != OSCEExaminationStatus.Incorrect) ||
        r.completionStatus == OSCEExaminationStatus.Incorrect && r.deliberateAttempt;

    private static bool Verified(OSCEExaminationRecord r) =>
        r.completionStatus == OSCEExaminationStatus.Completed &&
        !string.IsNullOrWhiteSpace(r.actualFindings) &&
        r.placementStatus == OSCEExaminationDetectionStatus.Correct &&
        r.techniqueStatus == OSCEExaminationDetectionStatus.Correct;

    private static OSCEV3CriterionResult Physical(OSCEV3Configuration config,
        OSCEV3Configuration.Criterion c, List<OSCEExaminationRecord> records)
    {
        var p = config.station.procedures.Single(x => x.criterionId == c.id);
        var pathway = records.Where(r => r.examinationType == p.type).ToList();
        var attempts = records.Where(r => r.examinationType == p.pointType).ToList();
        var verified = attempts.Where(Verified).ToList();
        bool available = pathway.Any(r => r.availabilityStatus == OSCEExaminationStatus.Available ||
                                          r.completionStatus == OSCEExaminationStatus.Skipped) ||
                         attempts.Any(Deliberate);
        if (!available)
            return Item(c.id, c.label, c.points, null, "technical_failure",
                pathway.FirstOrDefault()?.actualFindings ?? "No recorded procedure availability.");
        bool selected = pathway.Any(Deliberate) || attempts.Any(Deliberate) || verified.Count > 0;
        int sites = p.sites.Length == 0 ? (verified.Count > 0 ? 1 : 0) :
            p.sites.Count(site => verified.Any(r => r.anatomicalLocation == site));
        int required = Math.Max(1, p.sites.Length);
        decimal selection = selected ? config.station.selectionFraction * c.points : 0;
        decimal execution = config.station.executionFraction * c.points * sites / required;
        var scored = Item(c.id, c.label, c.points, selection + execution, null,
            $"{(selected ? "Procedure selected or attempted" : "Procedure skipped")}. Verified sites: {sites}/{required}.");
        scored.selectionPoints = selection;
        scored.executionPoints = execution;
        scored.recordIds = pathway.Concat(attempts).Where(r => Deliberate(r) ||
            r.completionStatus == OSCEExaminationStatus.Incorrect).Select(r => r.recordId).Distinct().ToList();
        return scored;
    }

    private static OSCEV3CriterionResult Reasoning(OSCEV3Configuration config,
        OSCEV3Configuration.Criterion c, OSCEEvaluationSessionRecord session)
    {
        var question = config.station.reasoning.Single(q => q.id == c.id);
        var answer = session.reasoningAnswers?.SingleOrDefault(a => a.questionId == c.id);
        var option = question.options.SingleOrDefault(o => o.id == answer?.optionId);
        return Item(c.id, c.label, c.points, c.points * (option?.credit ?? 0m), null,
            option == null ? "No answer submitted." : "Selected: " + option.label);
    }

    private static OSCEV3CriterionResult Conversation(OSCEV3Configuration.Criterion c,
        OSCEEvaluationSessionRecord session, Dictionary<string, OSCECriterionAssessment> assessments,
        string quality, List<OSCEExaminationRecord> records)
    {
        if (c.components.Length == 0)
            return Assess(c.id, c.label, c.points, assessments, quality, false);
        decimal weights = c.components.Sum(p => p.weight);
        var components = c.components.Select((p, i) => Assess(p.id, p.label,
            i < c.components.Length - 1 ? c.points * p.weight / weights :
            c.points - c.components.Take(i).Sum(k => c.points * k.weight / weights),
            assessments, quality, c.id != "C01")).ToList();
        if (c.id == "C01")
            components[3] = CheckExaminationConsent(components[3], session, records);
        var result = Item(c.id, c.label, c.points, components.Sum(p => p.points ?? 0m), null,
            string.Join(" ", components.Select(p => p.label + ": " + p.reason)));
        result.components = components;
        result.applicableMaximum = components.Sum(p => p.applicableMaximum);
        result.evidence = components.SelectMany(p => p.evidence).ToList();
        if (result.applicableMaximum == 0)
        {
            result.points = null;
            result.status = "technical_failure";
        }
        return result;
    }

    private static OSCEV3CriterionResult Assess(string id, string label, decimal max,
        Dictionary<string, OSCECriterionAssessment> assessments, string quality, bool objective)
    {
        if (!assessments.TryGetValue(id, out var a))
            return Item(id, label, max, null, "technical_failure", "Validated conversational evidence unavailable.");
        bool na = id == "C03" && quality == "complete" && a.feedbackClassification == "unassessable";
        bool technical = quality != "complete";
        decimal? points = a.rating == "met" ? max : a.rating == "partially_met" && !objective ? max / 2 :
            na || technical ? (decimal?)null : 0m;
        var item = Item(id, label, max, points, na ? "not_applicable" : technical ? "technical_failure" : null,
            a.explanation);
        item.evidence = a.evidence ?? new List<OSCEEvidenceReference>();
        if (item.status == a.rating || item.status == "not_applicable" || item.status == "technical_failure")
            item.feedbackClassification = a.feedbackClassification;
        return item;
    }

    internal static bool TryTimestamp(string timestamp, out DateTimeOffset value) =>
        DateTimeOffset.TryParse(timestamp, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out value);

    internal static OSCEConversationTurnRecord ResolveTurn(OSCEEvaluationSessionRecord session, string reference) =>
        session.conversationTranscript?.FirstOrDefault(t => t.turnId == reference ||
            t.sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) == reference);

    private static string TurnTime(OSCEConversationTurnRecord turn) => string.IsNullOrEmpty(turn.committedAtUtc)
        ? turn.timestampUtc : turn.committedAtUtc;

    private static OSCEV3CriterionResult CheckExaminationConsent(OSCEV3CriterionResult score,
        OSCEEvaluationSessionRecord session, List<OSCEExaminationRecord> records)
    {
        if (!(score.points > 0)) return score;
        var turns = score.evidence.Select(e => ResolveTurn(session, e.referenceId)).Where(t => t != null).ToArray();
        var starts = records.Where(r => !string.IsNullOrWhiteSpace(r.startedAtUtc)).ToList();
        if (starts.Any(r => !TryTimestamp(r.startedAtUtc, out _)) ||
            turns.Any(t => !TryTimestamp(TurnTime(t), out _)))
            return Item(score.id, score.label, score.maximum, null, "technical_failure",
                "Consent chronology could not be verified.");
        DateTimeOffset first = starts.Select(r => DateTimeOffset.Parse(r.startedAtUtc))
            .DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        bool agreedInTime = turns.Where(s => s.speaker == "student").Any(s =>
            turns.Any(p => p.speaker == "patient" && s.sequence < p.sequence &&
                DateTimeOffset.Parse(TurnTime(p)) < first));
        if (agreedInTime && score.points == score.maximum) return score;
        var result = Item(score.id, score.label, score.maximum, 0m, null,
            "No clear request and patient agreement were verified before the first examination began.");
        result.recommendation = "Ask for permission to examine and wait for the patient's agreement before starting.";
        result.evidence = score.evidence;
        return result;
    }

    private static OSCEV3CriterionResult Item(string id, string label, decimal max, decimal? points,
        string status, string reason) => new OSCEV3CriterionResult
        {
            id = id, label = label, maximum = max, applicableMaximum = points.HasValue ? max : 0m,
            points = points, reason = reason,
            status = status ?? (points == max ? "met" : points > 0 ? "partially_met" : "not_met"),
            recommendation = status == "technical_failure" ? "Review collection or instrument availability." :
                status == "not_applicable" || points == max ? null : "Review the evidence and the requirement for " + label + "."
        };
}
