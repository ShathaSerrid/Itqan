using System;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]

internal sealed class OSCEV3Configuration
{
    private static readonly string[] RubricIds = { "ITQAN-STABLE-ANGINA-V3", "ITQAN-MITRAL-STENOSIS-V3" };
    /// <summary>True for the marking rules of any case on the current evaluator.</summary>
    internal static bool IsV3(string rubricId) => Array.IndexOf(RubricIds, rubricId) >= 0;
    internal string RubricId => rubric.rubricId;
    private static OSCECaseProfile activeCase;
    internal const string Version = "3.0.0";
    internal static OSCEV3Configuration Active { get; private set; }
    internal readonly Rubric rubric;
    internal readonly Case station;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        Active = null;
        activeCase = null;
    }

    internal static OSCEV3Configuration Load()
    {
        OSCECaseProfile current = OSCECaseProfile.Current;
        if (Active != null && activeCase == current) return Active;
        TextAsset rubric = Resources.Load<TextAsset>("EvaluatorConfig/" + current.rubricFile);
        TextAsset station = Resources.Load<TextAsset>("EvaluatorConfig/" + current.stationFile);
        if (!rubric || !station) throw new InvalidOperationException("V3 resources are missing.");
        activeCase = current;
        return Active = new OSCEV3Configuration(
            JsonConvert.DeserializeObject<Rubric>(rubric.text),
            JsonConvert.DeserializeObject<Case>(station.text));
    }

    internal OSCEV3Configuration(Rubric rubric, Case station)
    {
        this.rubric = rubric;
        this.station = station;
        if (!IsV3(rubric.rubricId) || rubric.schemaVersion != Version ||
            station.schemaVersion != Version || rubric.caseId != station.caseId ||
            rubric.passMark != 60 || rubric.consultationSeconds != 900 || rubric.reasoningSeconds != 120 ||
            !rubric.categories.Select(c => c.id).SequenceEqual(new[]
                { "history", "physical_examination", "diagnosis_reasoning", "red_flags", "communication" }) ||
            !rubric.categories.Select(c => c.points).SequenceEqual(new[] { 25m, 15m, 15m, 15m, 30m }) ||
            rubric.categories.Any(c => c.criteria.Sum(i => i.points) != c.points ||
                c.criteria.Any(i => i.points <= 0 || i.components.Any(p => p.weight <= 0))) ||
            AllCriteria.Select(i => i.id).Distinct().Count() != AllCriteria.Count() ||
            station.selectionFraction != 0.25m || station.executionFraction != 0.75m ||
            station.irrelevantDeductionPerProcedure != 1 || station.maximumIrrelevantDeduction != 3 ||
            station.procedures.Select(p => p.type).Distinct().Count() != station.procedures.Length ||
            !station.procedures.Where(p => p.classification == "required").Select(p => p.criterionId)
                .SequenceEqual(rubric.categories[1].criteria.Select(i => i.id)) ||
            station.procedures.Any(p => p.classification != "required" &&
                p.classification != "relevant_optional" && p.classification != "irrelevant" &&
                p.classification != "unsafe") ||
            !station.reasoning.Select(q => q.id).SequenceEqual(rubric.categories[2].criteria.Select(i => i.id)) ||
            station.reasoning.Any(q => q.options.Count(o => o.credit == 1) != 1 ||
                q.options.Any(o => o.credit < 0 || o.credit > 1) ||
                q.options.Select(o => o.id).Distinct().Count() != q.options.Length))
            throw new InvalidOperationException("V3 configuration does not match the station scoring policy.");
    }

    internal System.Collections.Generic.IEnumerable<Criterion> AllCriteria =>
        rubric.categories.SelectMany(category => category.criteria);

    internal OSCERubricDefinition Description(bool conversationOnly, bool components)
    {
        return new OSCERubricDefinition
        {
            schemaVersion = Version,
            evidenceSchemaVersion = Version,
            rubricId = RubricId,
            caseId = rubric.caseId,
            status = OSCECaseProfile.Current.ready ? "CLINICIAN_APPROVED" : "DRAFT_REQUIRES_CLINICIAN_SIGNOFF",
            maximumScore = 100,
            passMark = rubric.passMark,
            categories = rubric.categories.Where(c => !conversationOnly || IsConversation(c.id))
                .Select(c => new OSCERubricCategory
                {
                    id = c.id, label = c.label, maxPoints = c.points,
                    items = c.criteria.SelectMany(i => components && i.components.Length > 0
                        ? i.components.Select(p => Describe(i, p.id, p.label,
                            i.points * p.weight / i.components.Sum(k => k.weight), c.id))
                        : new[] { Describe(i, i.id, i.label, i.points, c.id) }).ToList()
                }).ToList()
        };
    }

    private static OSCERubricCriterion Describe(Criterion item, string id, string label, decimal points, string category) =>
        new OSCERubricCriterion
        {
            id = id, name = label, maxPoints = points, creditEvidence = item.rule,
            evidenceSource = IsConversation(category) ? "transcript" : category == "physical_examination"
                ? "examination_log" : "reasoning_answer"
        };

    internal static bool IsConversation(string category) =>
        category == "history" || category == "red_flags" || category == "communication";

    internal sealed class Rubric
    {
        public string schemaVersion, rubricId, caseId;
        public int consultationSeconds, reasoningSeconds;
        public decimal passMark;
        public Category[] categories;
    }
    internal sealed class Category
    {
        public string id, label;
        public decimal points;
        public Criterion[] criteria;
    }
    internal sealed class Criterion
    {
        public string id, label, rule;
        public decimal points;
        public Component[] components;
    }
    internal sealed class Component
    {
        public string id, label;
        public decimal weight;
    }
    internal sealed class Case
    {
        public string schemaVersion, caseId, ecgFinding;
        public decimal selectionFraction, executionFraction, irrelevantDeductionPerProcedure, maximumIrrelevantDeduction;
        public Procedure[] procedures;
        public Question[] reasoning;
    }
    internal sealed class Procedure
    {
        public string criterionId, type, classification, pointType;
        public string[] sites;
    }
    internal sealed class Question
    {
        public string id, prompt;
        public Option[] options;
    }
    internal sealed class Option
    {
        public string id, label;
        public decimal credit;
    }
}
