using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

public static class OSCERubricValidator
{
    public const string ClinicianApprovedStatus = "CLINICIAN_APPROVED";
    public const string OfficialGradingAuthorization =
        "APPROVED_FOR_OFFICIAL_NUMERICAL_GRADING";
    public const string WithholdIncompleteGradePolicy =
        "WITHHOLD_TOTAL_AND_PASS_FAIL";
    public const string AutomaticFailureNotApproved = "NOT_APPROVED";
    public const string V1SchemaVersion = "1.0.0";
    public const string V1RubricId = "ITQAN-STABLE-ANGINA-V1";
    public const string V1EvidenceSchemaVersion = "1.0.0";
    public const string V2SchemaVersion = "2.0.0";
    public const string V2RubricId = "ITQAN-STABLE-ANGINA-V2";
    public const string V2EvidenceSchemaVersion = "2.0.0";

    private static readonly Dictionary<string, decimal> RequiredCategories =
        new Dictionary<string, decimal>
        {
            { "history", 25m },
            { "physical", 15m },
            { "diagnosis", 15m },
            { "red_flags", 15m },
            { "communication", 30m }
        };

    private static readonly string[] V1CriterionIds =
    {
        "H01", "H02", "H03", "H04", "H05", "H06", "H07", "H08",
        "P01", "P02", "P03", "P04", "P05", "P06", "P07", "P08", "P09", "P10", "P11",
        "D01", "D02", "D03", "D04",
        "R01", "R02", "R03", "R04", "R05",
        "C01", "C02", "C03", "C04"
    };

    private static readonly string[] V2CriterionIds =
    {
        "H01", "H02", "H03", "H04", "H05", "H06", "H07", "H08",
        "P01", "P02", "P03", "P04", "P05", "P06", "P07", "P08", "P09", "P10", "P11",
        "D01", "D02", "D03", "D04",
        "R01", "R02", "R03", "R04", "R05",
        "C01", "C02", "C03", "C04", "C05", "C06"
    };

    public static OSCEValidationResult<OSCERubricDefinition> ValidateJson(string json)
    {
        var result = new OSCEValidationResult<OSCERubricDefinition>();
        if (string.IsNullOrWhiteSpace(json))
        {
            result.Errors.Add("Rubric JSON is empty.");
            return result;
        }

        try
        {
            JObject root = JObject.Parse(json);
            result.Value = root.ToObject<OSCERubricDefinition>();
        }
        catch (Exception exception)
        {
            result.Errors.Add("Rubric JSON is corrupt: " + exception.Message);
            return result;
        }

        ValidateDefinition(result.Value, result.Errors);
        return result;
    }

    public static Dictionary<string, OSCERubricCriterion> BuildCriterionMap(
        OSCERubricDefinition rubric)
    {
        return rubric.categories
            .SelectMany(category => category.items)
            .ToDictionary(item => item.id, item => item, StringComparer.Ordinal);
    }

    public static Dictionary<string, string> BuildCriterionCategoryMap(
        OSCERubricDefinition rubric)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (OSCERubricCategory category in rubric.categories)
        foreach (OSCERubricCriterion item in category.items)
            map[item.id] = category.id;
        return map;
    }

    public static string EvidenceSchemaVersionFor(OSCERubricDefinition rubric)
    {
        if (!string.IsNullOrWhiteSpace(rubric?.evidenceSchemaVersion))
            return rubric.evidenceSchemaVersion;
        return rubric?.rubricId == V2RubricId
            ? V2EvidenceSchemaVersion
            : V1EvidenceSchemaVersion;
    }

    public static IReadOnlyList<string> CriterionIdsFor(OSCERubricDefinition rubric)
    {
        return rubric?.rubricId == V2RubricId ? V2CriterionIds : V1CriterionIds;
    }

    public static bool IsOfficialGradingAuthorized(OSCERubricDefinition rubric)
    {
        return rubric != null &&
               rubric.rubricId == V2RubricId &&
               rubric.status == ClinicianApprovedStatus &&
               rubric.scoringPolicy != null &&
               rubric.scoringPolicy.officialGradingEnabled &&
               rubric.scoringPolicy.incompleteAssessmentPolicy ==
                   WithholdIncompleteGradePolicy &&
               rubric.clinicalApproval != null &&
               rubric.clinicalApproval.gradingAuthorization ==
                   OfficialGradingAuthorization &&
               rubric.clinicalApproval.approvedRubricId == rubric.rubricId &&
               rubric.clinicalApproval.approvedSchemaVersion == rubric.schemaVersion &&
               rubric.clinicalApproval.approvedCriterionCount == V2CriterionIds.Length &&
               rubric.clinicalApproval.approvedPassMark == rubric.passMark &&
               rubric.clinicalApproval.incompleteAssessmentPolicy ==
                   WithholdIncompleteGradePolicy &&
               rubric.clinicalApproval.automaticFailureRulesStatus ==
                   AutomaticFailureNotApproved;
    }

    private static void ValidateDefinition(OSCERubricDefinition rubric, List<string> errors)
    {
        if (rubric == null)
        {
            errors.Add("Rubric could not be deserialized.");
            return;
        }

        string expectedSchema;
        string expectedEvidenceSchema;
        string[] requiredCriterionIds;
        int[] requiredCommunicationSubdivision;
        if (rubric.rubricId == V1RubricId)
        {
            expectedSchema = V1SchemaVersion;
            expectedEvidenceSchema = V1EvidenceSchemaVersion;
            requiredCriterionIds = V1CriterionIds;
            requiredCommunicationSubdivision = new[] { 5, 7, 8, 10 };
        }
        else if (rubric.rubricId == V2RubricId)
        {
            expectedSchema = V2SchemaVersion;
            expectedEvidenceSchema = V2EvidenceSchemaVersion;
            requiredCriterionIds = V2CriterionIds;
            requiredCommunicationSubdivision = new[] { 5, 7, 6, 5, 4, 3 };
        }
        else
        {
            errors.Add("Unexpected rubricId: " + rubric.rubricId);
            return;
        }

        if (rubric.schemaVersion != expectedSchema)
            errors.Add("Unsupported rubric schemaVersion: " + rubric.schemaVersion);
        if (EvidenceSchemaVersionFor(rubric) != expectedEvidenceSchema)
            errors.Add("Rubric evidenceSchemaVersion must be " + expectedEvidenceSchema + ".");
        if (rubric.status != "DRAFT_REQUIRES_CLINICIAN_SIGNOFF" &&
            rubric.status != ClinicianApprovedStatus)
            errors.Add("Rubric status is unsupported: " + rubric.status);
        if (string.IsNullOrWhiteSpace(rubric.caseId))
            errors.Add("Rubric caseId is missing.");
        if (rubric.maximumScore != 100m)
            errors.Add("Rubric maximumScore must be exactly 100.");
        if (rubric.passMark != 60m)
            errors.Add("Rubric passMark must be exactly 60.");
        if (rubric.stationDurationSeconds != 600)
            errors.Add("Rubric stationDurationSeconds must be exactly 600.");
        if (rubric.categories == null)
        {
            errors.Add("Rubric categories are missing.");
            return;
        }

        var seenCategories = new HashSet<string>(StringComparer.Ordinal);
        var seenCriteria = new HashSet<string>(StringComparer.Ordinal);
        decimal total = 0m;

        foreach (OSCERubricCategory category in rubric.categories)
        {
            if (category == null || string.IsNullOrWhiteSpace(category.id))
            {
                errors.Add("Rubric contains a category without an ID.");
                continue;
            }

            if (!seenCategories.Add(category.id))
                errors.Add("Duplicate category ID: " + category.id);
            if (!RequiredCategories.TryGetValue(category.id, out decimal requiredWeight))
                errors.Add("Unexpected category ID: " + category.id);
            else if (category.maxPoints != requiredWeight)
                errors.Add(category.id + " must have maxPoints " + requiredWeight + ".");

            decimal categoryItemTotal = 0m;
            if (category.items == null || category.items.Count == 0)
            {
                errors.Add(category.id + " has no criteria.");
                continue;
            }

            foreach (OSCERubricCriterion criterion in category.items)
            {
                if (criterion == null || string.IsNullOrWhiteSpace(criterion.id))
                {
                    errors.Add(category.id + " contains a criterion without an ID.");
                    continue;
                }

                if (!seenCriteria.Add(criterion.id))
                    errors.Add("Duplicate criterion ID: " + criterion.id);
                if (criterion.maxPoints <= 0m)
                    errors.Add(criterion.id + " must have positive maxPoints.");
                if (criterion.evidenceSource != "transcript" &&
                    criterion.evidenceSource != "examination_log")
                    errors.Add(criterion.id + " has an unsupported evidenceSource.");
                if (rubric.rubricId == V2RubricId)
                {
                    if (string.IsNullOrWhiteSpace(criterion.fullCreditEvidence))
                        errors.Add(criterion.id + " is missing its V2 full-credit rule.");
                    if (string.IsNullOrWhiteSpace(criterion.partialCreditEvidence))
                        errors.Add(criterion.id + " is missing its V2 partial-credit rule.");
                    if (string.IsNullOrWhiteSpace(criterion.zeroCreditEvidence))
                        errors.Add(criterion.id + " is missing its V2 zero-credit rule.");
                    if (string.IsNullOrWhiteSpace(criterion.evidenceRequirements))
                        errors.Add(criterion.id + " is missing its V2 evidence requirements.");
                    if (string.IsNullOrWhiteSpace(criterion.feedbackRecommendation))
                        errors.Add(criterion.id + " is missing its V2 feedback recommendation.");
                }
                categoryItemTotal += criterion.maxPoints;
            }

            if (categoryItemTotal != category.maxPoints)
                errors.Add(category.id + " item points total " + categoryItemTotal +
                           " but category maxPoints is " + category.maxPoints + ".");
            total += category.maxPoints;
        }

        foreach (KeyValuePair<string, decimal> required in RequiredCategories)
            if (!seenCategories.Contains(required.Key))
                errors.Add("Missing category: " + required.Key);

        foreach (string requiredId in requiredCriterionIds)
            if (!seenCriteria.Contains(requiredId))
                errors.Add("Missing criterion: " + requiredId);
        foreach (string actualId in seenCriteria)
            if (!requiredCriterionIds.Contains(actualId, StringComparer.Ordinal))
                errors.Add("Unexpected criterion: " + actualId);

        if (seenCriteria.Count != requiredCriterionIds.Length)
            errors.Add("Rubric must contain exactly " + requiredCriterionIds.Length + " criteria.");
        if (total != 100m)
            errors.Add("Category weights must total exactly 100.");

        OSCERubricCategory communication = rubric.categories.FirstOrDefault(
            category => category.id == "communication");
        if (communication == null || communication.subdivision == null ||
            !communication.subdivision.SequenceEqual(requiredCommunicationSubdivision))
            errors.Add("Communication subdivision must be exactly " +
                       string.Join("/", requiredCommunicationSubdivision) + ".");

        if (rubric.scoringPolicy == null)
            errors.Add("Rubric scoringPolicy is missing.");
        else
        {
            if (rubric.scoringPolicy.automaticFailureRules != null &&
                rubric.scoringPolicy.automaticFailureRules.Count != 0)
                errors.Add("No automatic failure rules are clinically authorized.");
            if (rubric.scoringPolicy.safetyFlagsAreAutomaticFailure)
                errors.Add("Safety flags must not be configured as automatic failure.");
        }

        if (rubric.rubricId == V2RubricId &&
            rubric.status == ClinicianApprovedStatus &&
            !IsOfficialGradingAuthorized(rubric))
        {
            errors.Add(
                "Clinician-approved V2 must carry the exact official-grading authorization, " +
                "incomplete-assessment safeguard, criterion count and inactive automatic-failure policy.");
        }
    }
}
