using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class OSCEExaminationIntegrationTests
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
    public void InstrumentLifecycle_DeduplicatesStartAndRequiresRealCompletion()
    {
        var target = new GameObject("[EDITOR TEST] Examination log");
        try
        {
            OSCEExaminationLog log = target.AddComponent<OSCEExaminationLog>();
            log.BeginEditorOnlyTestSession();
            log.RegisterBloodPressureAvailability(true);

            string recordId = log.BeginBloodPressureExamination("right_upper_arm");
            string duplicateStart = log.BeginBloodPressureExamination("right_upper_arm");

            Assert.That(recordId, Is.Not.Empty);
            Assert.That(duplicateStart, Is.EqualTo(recordId));
            Assert.That(log.CurrentSession.records.Count(record =>
                record.recordId == recordId), Is.EqualTo(1));
            Assert.That(log.CurrentSession.records.First(record =>
                record.recordId == recordId).completionStatus,
                Is.EqualTo(OSCEExaminationStatus.Started));

            Assert.That(log.CompleteBloodPressureExamination(
                recordId, string.Empty, true, true), Is.False);
            Assert.That(log.CompleteBloodPressureExamination(
                recordId, "Blood pressure 128/78 mmHg.", true, true), Is.True);

            OSCEExaminationRecord completed = log.CurrentSession.records.First(record =>
                record.recordId == recordId);
            Assert.That(completed.completionStatus,
                Is.EqualTo(OSCEExaminationStatus.Completed));
            Assert.That(completed.sessionId, Is.EqualTo(log.CurrentSession.sessionId));
            Assert.That(completed.rubricCriterionId, Is.EqualTo("P04"));
            Assert.That(completed.placementStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
            Assert.That(completed.techniqueStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
            Assert.That(completed.editorOnlyTestData, Is.True);
        }
        finally
        {
            Object.DestroyImmediate(target);
        }
    }

    [Test]
    public void InstrumentLifecycle_RecordsUnavailableSkippedAndIncorrectSeparately()
    {
        var target = new GameObject("[EDITOR TEST] Examination statuses");
        try
        {
            OSCEExaminationLog log = target.AddComponent<OSCEExaminationLog>();
            log.BeginEditorOnlyTestSession();
            log.RegisterEcgAvailability(false, "Instrument is not enabled in this build.");
            log.RegisterStethoscopeRespiratoryAvailability(true);
            log.RegisterPulseOximeterAvailability(true);

            Assert.That(log.BeginEcgExamination(), Is.Empty);
            string pulseId = log.BeginPulseOximeterExamination();
            Assert.That(log.CompletePulseOximeterExamination(
                pulseId, "SpO2 98%.", false, true), Is.True);

            log.EndSession("editor_test_completed");

            Assert.That(log.CurrentSession.records.Any(record =>
                record.examinationType == OSCEExaminationType.Electrocardiogram &&
                record.completionStatus == OSCEExaminationStatus.Unavailable), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.examinationType == OSCEExaminationType.RespiratoryAuscultation &&
                record.completionStatus == OSCEExaminationStatus.Skipped), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.recordId == pulseId &&
                record.completionStatus == OSCEExaminationStatus.Incorrect), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(target);
        }
    }

    [Test]
    public void RuntimeBridge_PulseOximeter_LogsCompletedAndIncorrectAttemptsSeparately()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: true,
            includeStethoscope: false,
            out OSCEExaminationLog log,
            out OSCEExaminationRuntimeBridge bridge,
            out _);
        try
        {
            Assert.That(bridge.BeginPulseOximeterAttempt("right_index_finger"), Is.Not.Empty);
            Assert.That(bridge.CompletePulseOximeterAttempt("right_index_finger"), Is.True);

            Assert.That(bridge.BeginPulseOximeterAttempt("left_index_finger"), Is.Not.Empty);
            Assert.That(bridge.EndPulseOximeterAttempt("left_index_finger", true), Is.True);

            OSCEExaminationRecord completed = log.CurrentSession.records.Single(record =>
                record.examinationType == OSCEExaminationType.PulseOximetry &&
                record.anatomicalLocation == "right_index_finger" &&
                record.completionStatus == OSCEExaminationStatus.Completed);
            Assert.That(completed.actualFindings, Does.Contain("SpO2 97%"));
            Assert.That(completed.placementStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
            Assert.That(completed.rubricCriterionId, Is.Empty);

            OSCEExaminationRecord incorrect = log.CurrentSession.records.Single(record =>
                record.examinationType == OSCEExaminationType.PulseOximetry &&
                record.anatomicalLocation == "left_index_finger" &&
                record.completionStatus == OSCEExaminationStatus.Incorrect);
            Assert.That(incorrect.placementStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Incorrect));
            Assert.That(incorrect.actualFindings, Does.Contain("No valid"));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_Stethoscope_CompletesP10OnlyAfterBothLungZones()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out _,
            out StethoscopeContactSensor sensor);
        try
        {
            ObserveStethoscope(sensor, 4, true, 2.1f);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P10" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.False);

            ObserveStethoscope(sensor, 5, true, 2.1f);

            OSCEExaminationRecord group = log.CurrentSession.records.Single(record =>
                record.rubricCriterionId == "P10" &&
                record.completionStatus == OSCEExaminationStatus.Completed);
            Assert.That(group.anatomicalLocation, Is.EqualTo("bilateral_lung_fields"));
            Assert.That(group.actualFindings, Does.Contain("left and right"));
            Assert.That(group.placementStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
            Assert.That(group.techniqueStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_FourCardiacAreas_CompleteP09OnlyAfterAllAreas()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out _,
            out StethoscopeContactSensor sensor);
        try
        {
            ObserveStethoscope(sensor, 0, true, 2.1f);
            ObserveStethoscope(sensor, 1, true, 2.1f);
            ObserveStethoscope(sensor, 2, true, 2.1f);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P09" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.False);

            ObserveStethoscope(sensor, 3, true, 2.1f);

            OSCEExaminationRecord group = log.CurrentSession.records.Single(record =>
                record.rubricCriterionId == "P09" &&
                record.completionStatus == OSCEExaminationStatus.Completed);
            Assert.That(group.anatomicalLocation, Is.EqualTo("four_cardiac_valve_areas"));
            Assert.That(group.actualFindings, Does.Contain("aortic"));
            Assert.That(group.actualFindings, Does.Contain("mitral"));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_Stethoscope_RecordsIncompleteAndIncorrectPlacement()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out _,
            out StethoscopeContactSensor sensor);
        try
        {
            ObserveStethoscope(sensor, 4, true, 0.5f);
            ObserveStethoscope(sensor, 4, false, 0f);

            ObserveStethoscope(sensor, 5, false, 2.1f);
            ObserveStethoscope(sensor, -1, false, 0f);

            Assert.That(log.CurrentSession.records.Any(record =>
                record.anatomicalLocation == "left_lung_field" &&
                record.completionStatus == OSCEExaminationStatus.NotCompleted), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.anatomicalLocation == "right_lung_field" &&
                record.completionStatus == OSCEExaminationStatus.Incorrect &&
                record.placementStatus == OSCEExaminationDetectionStatus.Incorrect), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_GrabWithoutObservedExamination_DoesNotCreateAttempt()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: true,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out _,
            out _);
        try
        {
            Assert.That(log.CurrentSession.records.Any(record =>
                record.completionStatus == OSCEExaminationStatus.Started ||
                record.completionStatus == OSCEExaminationStatus.Completed ||
                record.completionStatus == OSCEExaminationStatus.Incorrect), Is.False);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_RepeatedBilateralUse_DoesNotDuplicateP10GroupCredit()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out _,
            out StethoscopeContactSensor sensor);
        try
        {
            ObserveStethoscope(sensor, 4, true, 2.1f);
            ObserveStethoscope(sensor, 5, true, 2.1f);
            ObserveStethoscope(sensor, 4, true, 2.1f);
            ObserveStethoscope(sensor, 5, true, 2.1f);

            Assert.That(log.CurrentSession.records.Count(record =>
                record.rubricCriterionId == "P10" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.EqualTo(1));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_RegistersBloodPressureAndEcgAsUnavailable()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: false,
            out OSCEExaminationLog log,
            out _,
            out _);
        try
        {
            Assert.That(log.CurrentSession.records.Any(record =>
                record.examinationType == OSCEExaminationType.BloodPressure &&
                record.completionStatus == OSCEExaminationStatus.Unavailable), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.examinationType == OSCEExaminationType.Electrocardiogram &&
                record.completionStatus == OSCEExaminationStatus.Unavailable), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_BloodPressureRequiresObservedCompletionAndDeduplicatesCredit()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: false,
            out OSCEExaminationLog log,
            out OSCEExaminationRuntimeBridge bridge,
            out _);
        try
        {
            // A finished runtime instrument replaces the bridge's initial
            // unavailable registration before an observed attempt begins.
            log.RegisterBloodPressureAvailability(true);
            Assert.That(bridge.BeginCriterionAttempt("P04", "left_upper_arm"), Is.Not.Empty);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P04" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.False);

            Assert.That(bridge.CompleteCriterionAttempt(
                "P04", OSCEPhysicalExaminationController.BloodPressureFinding,
                true, true), Is.True);
            Assert.That(bridge.BeginCriterionAttempt("P04", "left_upper_arm"), Is.Empty);

            OSCEExaminationRecord completed = log.CurrentSession.records.Single(record =>
                record.rubricCriterionId == "P04" &&
                record.completionStatus == OSCEExaminationStatus.Completed);
            Assert.That(completed.anatomicalLocation, Is.EqualTo("left_upper_arm"));
            Assert.That(completed.actualFindings, Does.Contain("152/92"));
            Assert.That(completed.placementStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
            Assert.That(completed.techniqueStatus,
                Is.EqualTo(OSCEExaminationDetectionStatus.Correct));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeBridge_EndStationClosesActiveAttemptWithoutCredit()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: true,
            includeStethoscope: false,
            out OSCEExaminationLog log,
            out OSCEExaminationRuntimeBridge bridge,
            out _);
        try
        {
            string recordId = bridge.BeginPulseOximeterAttempt("right_index_finger");
            bridge.EndStation();

            OSCEExaminationRecord record = log.CurrentSession.records.Single(item =>
                item.recordId == recordId);
            Assert.That(record.completionStatus,
                Is.EqualTo(OSCEExaminationStatus.NotCompleted));
            Assert.That(record.completedAtUtc, Is.Not.Empty);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RuntimeCapabilities_EnableOnlyImplementedExaminationMenuGroups()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: true,
            includeStethoscope: true,
            out _,
            out _,
            out _);
        try
        {
            ITQANWelcomeUI ui = root.AddComponent<ITQANWelcomeUI>();
            InvokePrivate(ui, "DetectRuntimeExaminationAvailability");

            Assert.That(GetPrivateField<bool>(ui, "vitalSignsAvailable"), Is.True);
            Assert.That(GetPrivateField<bool>(ui, "cardiovascularExaminationAvailable"), Is.True);
            Assert.That(GetPrivateField<bool>(ui, "respiratoryExaminationAvailable"), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void CompletedInstrumentRecords_AreCopiedIntoCombinedEvaluationSession()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: true,
            includeStethoscope: true,
            out OSCEExaminationLog log,
            out OSCEExaminationRuntimeBridge bridge,
            out StethoscopeContactSensor sensor);
        try
        {
            bridge.BeginPulseOximeterAttempt("right_index_finger");
            bridge.CompletePulseOximeterAttempt("right_index_finger");
            ObserveStethoscope(sensor, 4, true, 2.1f);
            ObserveStethoscope(sensor, 5, true, 2.1f);

            OSCEEvaluationSessionData sessionData =
                root.AddComponent<OSCEEvaluationSessionData>();
            SetPrivateField(sessionData, "examinationLog", log);
            sessionData.BeginSession(
                log.CurrentSession, "CASE NO. 01", "partially_instrumented");
            sessionData.SaveNow();

            Assert.That(sessionData.CurrentSession.sessionId,
                Is.EqualTo(log.CurrentSession.sessionId));
            Assert.That(sessionData.CurrentSession.examinationSystemStatus,
                Is.EqualTo("partially_instrumented"));
            Assert.That(sessionData.CurrentSession.examinationRecords.Any(record =>
                record.examinationType == OSCEExaminationType.PulseOximetry &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.True);
            Assert.That(sessionData.CurrentSession.examinationRecords.Any(record =>
                record.rubricCriterionId == "P10" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void CompletedMappedBloodPressure_WithConversationEvidence_Validates()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        MakeStructured(fixture, "P04",
            OSCEInstrumentId.BloodPressureMonitor,
            OSCEExaminationType.BloodPressure,
            "P04");

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.True, validation.Summary());
        Assert.That(fixture.Session.conversationTranscript, Is.Not.Empty);
    }

    [Test]
    public void CompletedBilateralRespiratoryGroup_WithConversationEvidence_Validates()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        OSCEExaminationRecord record = MakeStructured(fixture, "P10",
            OSCEInstrumentId.Stethoscope,
            OSCEExaminationType.RespiratoryAuscultation,
            "P10");
        record.anatomicalLocation = "bilateral_lung_fields";
        record.actualFindings =
            "Simulated breath sounds acquired from the left and right lung examination zones.";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.True, validation.Summary());
    }

    [Test]
    public void IncorrectPlacement_CannotReceivePositiveCredit()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        OSCEExaminationRecord record = MakeStructured(fixture, "P04",
            OSCEInstrumentId.BloodPressureMonitor,
            OSCEExaminationType.BloodPressure,
            "P04");
        record.placementStatus = OSCEExaminationDetectionStatus.Incorrect;

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("cannot receive credit"));
    }

    [Test]
    public void PulseOximeterAndEcg_DoNotReceiveProxyRubricCredit()
    {
        Assert.That(OSCEExaminationRubricMap.GetCriterionId(
            OSCEInstrumentId.PulseOximeter, OSCEExaminationType.PulseOximetry), Is.Empty);
        Assert.That(OSCEExaminationRubricMap.GetCriterionId(
            OSCEInstrumentId.Ecg, OSCEExaminationType.Electrocardiogram), Is.Empty);

        OSCEOfflineVectorResult fixture = Fixture("all_met");
        MakeStructured(fixture, "P03",
            OSCEInstrumentId.PulseOximeter,
            OSCEExaminationType.PulseOximetry,
            string.Empty);

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("no direct criterion mapping"));
    }

    [Test]
    public void ContextualTemperatureAndEcg_UseStructuredLifecycleWithoutRubricCredit()
    {
        var target = new GameObject("[EDITOR TEST] Contextual examinations");
        try
        {
            OSCEExaminationLog log = target.AddComponent<OSCEExaminationLog>();
            OSCEExaminationRuntimeBridge bridge =
                OSCEExaminationRuntimeBridge.Attach(log);
            log.BeginSession("CASE NO. 01");
            bridge.BeginStation();
            log.RegisterInstrumentAvailability(
                OSCEInstrumentId.Thermometer,
                OSCEExaminationType.Temperature,
                "forehead",
                true,
                "Editor test pathway available.");
            log.RegisterEcgAvailability(true, "Editor test pathway available.");

            Assert.That(bridge.BeginTemperatureAttempt(), Is.Not.Empty);
            Assert.That(bridge.CompleteTemperatureAttempt(
                "Forehead temperature 36.8 °C"), Is.True);
            Assert.That(bridge.BeginEcgAttempt(), Is.Not.Empty);
            Assert.That(bridge.CompleteEcgAttempt(
                "12-lead ECG acquired; sinus rhythm."), Is.True);

            OSCEExaminationRecord temperature = log.CurrentSession.records.Last(
                record => record.examinationType == OSCEExaminationType.Temperature &&
                          record.completionStatus == OSCEExaminationStatus.Completed);
            OSCEExaminationRecord ecg = log.CurrentSession.records.Last(
                record => record.examinationType == OSCEExaminationType.Electrocardiogram &&
                          record.completionStatus == OSCEExaminationStatus.Completed);

            Assert.That(temperature.instrumentUsed, Is.EqualTo(OSCEInstrumentId.Thermometer));
            Assert.That(temperature.anatomicalLocation, Is.EqualTo("forehead"));
            Assert.That(temperature.rubricCriterionId, Is.Empty);
            Assert.That(ecg.instrumentUsed, Is.EqualTo(OSCEInstrumentId.Ecg));
            Assert.That(ecg.anatomicalLocation, Is.EqualTo("chest_and_limbs"));
            Assert.That(ecg.rubricCriterionId, Is.Empty);
        }
        finally
        {
            Object.DestroyImmediate(target);
        }
    }

    [Test]
    public void EveryApprovedPhysicalCriterion_HasOneUniqueStructuredMapping()
    {
        var paths = new HashSet<string>();
        for (int index = 1; index <= 11; index++)
        {
            string criterionId = "P" + index.ToString("00");
            Assert.That(OSCEExaminationRubricMap.TryGetPath(
                criterionId, out string instrument, out string examinationType,
                out string location), Is.True, criterionId);
            Assert.That(OSCEExaminationRubricMap.GetCriterionId(
                instrument, examinationType), Is.EqualTo(criterionId));
            Assert.That(location, Is.Not.Empty);
            Assert.That(paths.Add(instrument + "|" + examinationType), Is.True,
                "Duplicate structured mapping for " + criterionId);
        }
    }

    [Test]
    public void GuidedPhysicalLifecycle_DistinguishesCompletedIncorrectAndInterrupted()
    {
        GameObject root = CreateRuntimeRig(
            includePulseOximeter: false,
            includeStethoscope: false,
            out OSCEExaminationLog log,
            out OSCEExaminationRuntimeBridge bridge,
            out _);
        try
        {
            foreach (string criterionId in new[] { "P01", "P02", "P03" })
            {
                Assert.That(OSCEExaminationRubricMap.TryGetPath(
                    criterionId, out string instrument, out string examinationType,
                    out string location), Is.True);
                log.RegisterInstrumentAvailability(
                    instrument, examinationType, location, true);
            }

            Assert.That(bridge.BeginCriterionAttempt("P01"), Is.Not.Empty);
            Assert.That(bridge.CompleteCriterionAttempt(
                "P01", "Patient inspected with no distress.", true, true), Is.True);
            Assert.That(bridge.BeginCriterionAttempt("P01"), Is.Empty,
                "Completed criteria must not receive duplicate attempts or credit.");

            Assert.That(bridge.RecordIncorrectCriterionAttempt(
                "P02", "forearm", "Capillary refill was attempted at an invalid location.",
                true, false), Is.True);

            Assert.That(bridge.BeginCriterionAttempt("P03"), Is.Not.Empty);
            Assert.That(bridge.EndCriterionAttempt(
                "P03", "The wrist was released before rate and rhythm were assessed."), Is.True);

            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P01" &&
                record.completionStatus == OSCEExaminationStatus.Completed), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P02" &&
                record.completionStatus == OSCEExaminationStatus.Incorrect), Is.True);
            Assert.That(log.CurrentSession.records.Any(record =>
                record.rubricCriterionId == "P03" &&
                record.completionStatus == OSCEExaminationStatus.NotCompleted), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void SyntheticCompletedPhysicalExamination_ValidatesAndEarnsFifteenOfFifteen()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        for (int index = 1; index <= 11; index++)
        {
            string criterionId = "P" + index.ToString("00");
            Assert.That(OSCEExaminationRubricMap.TryGetPath(
                criterionId, out string instrument, out string examinationType,
                out string location), Is.True);
            OSCEExaminationRecord record = MakeStructured(
                fixture, criterionId, instrument, examinationType, criterionId);
            record.anatomicalLocation = location;
            record.actualFindings = "[EDITOR TEST] verified finding for " + criterionId;
        }

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);
        Assert.That(validation.IsValid, Is.True, validation.Summary());
        OSCEScoreResult score = OSCEDeterministicScorer.Score(rubric, validation.Value);
        OSCECategoryScore physical = score.categoryScores.Single(category =>
            category.categoryId == "physical");
        Assert.That(physical.earnedPoints, Is.EqualTo(15m));
        Assert.That(physical.maxPoints, Is.EqualTo(15m));
        Assert.That(score.totalScore, Is.EqualTo(100m));
        Assert.That(fixture.Session.editorOnlyTestData, Is.True,
            "The complete synthetic demonstration must remain explicitly Editor-only.");
    }

    [Test]
    public void PartialInstrumentation_DistinguishesSkippedFromUnavailable()
    {
        OSCEOfflineVectorResult skipped = Fixture("all_met");
        OSCEExaminationRecord skippedRecord = MakeStructured(skipped, "P04",
            OSCEInstrumentId.BloodPressureMonitor,
            OSCEExaminationType.BloodPressure,
            "P04");
        skippedRecord.completionStatus = OSCEExaminationStatus.Skipped;
        skippedRecord.actualFindings = "Available examination was not attempted.";
        skipped.Session.examinationSystemStatus = "partially_instrumented";
        skipped.Evidence.examinationLogQuality = "partially_instrumented";
        OSCECriterionAssessment skippedAssessment = skipped.Evidence.assessments
            .First(item => item.criterionId == "P04");
        skippedAssessment.rating = "not_met";
        skippedAssessment.feedbackClassification = "omitted_requirement";
        skippedAssessment.evidence[0].quote = "not attempted";

        OSCEValidationResult<OSCEEvidenceExtractionResult> skippedValidation = Validate(skipped);
        Assert.That(skippedValidation.IsValid, Is.True, skippedValidation.Summary());
        OSCEScoreResult score = OSCEDeterministicScorer.Score(rubric, skippedValidation.Value);
        Assert.That(score.assessmentStatus, Is.EqualTo("INCOMPLETE"));
        Assert.That(score.totalScore, Is.Null);

        OSCEOfflineVectorResult unavailable = Fixture("all_met");
        OSCEExaminationRecord unavailableRecord = MakeStructured(unavailable, "P04",
            OSCEInstrumentId.BloodPressureMonitor,
            OSCEExaminationType.BloodPressure,
            "P04");
        unavailableRecord.completionStatus = OSCEExaminationStatus.Unavailable;
        unavailableRecord.availabilityStatus = OSCEExaminationStatus.Unavailable;
        unavailable.Session.examinationSystemStatus = "partially_instrumented";
        unavailable.Evidence.examinationLogQuality = "partially_instrumented";
        OSCECriterionAssessment unavailableAssessment = unavailable.Evidence.assessments
            .First(item => item.criterionId == "P04");
        unavailableAssessment.rating = "not_met";
        unavailableAssessment.feedbackClassification = "omitted_requirement";
        unavailableAssessment.evidence[0].quote = "completed";

        OSCEValidationResult<OSCEEvidenceExtractionResult> unavailableValidation =
            Validate(unavailable);
        Assert.That(unavailableValidation.IsValid, Is.False);
        Assert.That(unavailableValidation.Summary(), Does.Contain("insufficient_evidence"));
    }

    [Test]
    public void SameLegacyRecord_CannotEarnCreditForTwoCriteria()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        OSCECriterionAssessment p05 = fixture.Evidence.assessments
            .First(item => item.criterionId == "P05");
        p05.evidence[0].referenceId = "editor_mock_exam_P04";
        p05.evidence[0].quote = "completed";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("duplicate credit"));
    }

    [Test]
    public void ExplicitlyMappedLegacyRecord_CannotSupportAnotherCriterion()
    {
        OSCEOfflineVectorResult fixture = Fixture("all_met");
        OSCEExaminationRecord p04Record = fixture.Session.examinationRecords
            .First(item => item.recordId == "editor_mock_exam_P04");
        p04Record.sessionId = fixture.Session.sessionId;
        p04Record.rubricCriterionId = "P04";

        OSCECriterionAssessment p05 = fixture.Evidence.assessments
            .First(item => item.criterionId == "P05");
        p05.evidence[0].referenceId = p04Record.recordId;
        p05.evidence[0].quote = "completed";

        OSCEValidationResult<OSCEEvidenceExtractionResult> validation = Validate(fixture);

        Assert.That(validation.IsValid, Is.False);
        Assert.That(validation.Summary(), Does.Contain("explicitly mapped to P04"));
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

    private OSCEValidationResult<OSCEEvidenceExtractionResult> Validate(
        OSCEOfflineVectorResult fixture)
    {
        return OSCEEvidenceValidator.ValidateJson(
            JsonConvert.SerializeObject(fixture.Evidence), rubric, fixture.Session);
    }

    private static OSCEExaminationRecord MakeStructured(
        OSCEOfflineVectorResult fixture,
        string criterionId,
        string instrument,
        string examinationType,
        string mappedCriterion)
    {
        OSCEExaminationRecord record = fixture.Session.examinationRecords
            .First(item => item.recordId == "editor_mock_exam_" + criterionId);
        record.sessionId = fixture.Session.sessionId;
        record.instrumentUsed = instrument;
        record.examinationType = examinationType;
        record.anatomicalLocation = "[EDITOR TEST] anatomical location";
        record.availabilityStatus = OSCEExaminationStatus.Available;
        record.placementStatus = OSCEExaminationDetectionStatus.Correct;
        record.techniqueStatus = OSCEExaminationDetectionStatus.Correct;
        record.rubricCriterionId = mappedCriterion;
        record.editorOnlyTestData = true;
        return record;
    }

    private static GameObject CreateRuntimeRig(
        bool includePulseOximeter,
        bool includeStethoscope,
        out OSCEExaminationLog log,
        out OSCEExaminationRuntimeBridge bridge,
        out StethoscopeContactSensor stethoscope)
    {
        var root = new GameObject("[EDITOR TEST] Runtime examination integration");
        log = root.AddComponent<OSCEExaminationLog>();
        bridge = OSCEExaminationRuntimeBridge.Attach(log);

        if (includePulseOximeter)
        {
            var pulseObject = new GameObject("[EDITOR TEST] Pulse Oximeter");
            pulseObject.transform.SetParent(root.transform);
            pulseObject.AddComponent<Rigidbody>();
            pulseObject.AddComponent<BoxCollider>();
            PulseOximeterPatientReadout readout =
                pulseObject.AddComponent<PulseOximeterPatientReadout>();
            var patientRigObject = new GameObject("[EDITOR TEST] Patient Rig");
            patientRigObject.transform.SetParent(root.transform);
            Animator animator = patientRigObject.AddComponent<Animator>();
            SetPrivateField(readout, "fingerPatientRig", animator);
        }

        stethoscope = null;
        if (includeStethoscope)
        {
            var sensorObject = new GameObject("[EDITOR TEST] Stethoscope Sensor");
            sensorObject.transform.SetParent(root.transform);
            sensorObject.AddComponent<SphereCollider>();
            stethoscope = sensorObject.AddComponent<StethoscopeContactSensor>();

            BoxCollider heart = AddZone(root.transform, "Heart");
            BoxCollider leftLung = AddZone(root.transform, "Left Lung");
            BoxCollider rightLung = AddZone(root.transform, "Right Lung");
            SetPrivateField(stethoscope, "heart", heart);
            SetPrivateField(stethoscope, "leftLung", leftLung);
            SetPrivateField(stethoscope, "rightLung", rightLung);
            SetPrivateField(stethoscope, "minimumListenSeconds", 2f);
            SetPrivateField(stethoscope, "completedZones", new bool[6]);
        }

        log.BeginEditorOnlyTestSession();
        bridge.BeginStation();
        return root;
    }

    [Test]
    public void PulseOximeterFingerClip_OpensWithoutChangingLoggingComponents()
    {
        var root = new GameObject("[EDITOR TEST] Pulse Oximeter Visual");
        try
        {
            root.AddComponent<Rigidbody>();
            root.AddComponent<BoxCollider>();
            Transform model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);
            Transform empty = new GameObject("Empty").transform;
            empty.SetParent(model, false);
            Transform top = new GameObject("Top").transform;
            top.SetParent(empty, false);

            PulseOximeterPatientReadout readout =
                root.AddComponent<PulseOximeterPatientReadout>();
            MethodInfo awake = typeof(PulseOximeterPatientReadout).GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo setClipOpen = typeof(PulseOximeterPatientReadout).GetMethod(
                "SetClipOpen", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(awake, Is.Not.Null);
            Assert.That(setClipOpen, Is.Not.Null);

            awake.Invoke(readout, null);
            setClipOpen.Invoke(readout, new object[] { true, true });

            Assert.That(Quaternion.Angle(Quaternion.identity, top.localRotation),
                Is.EqualTo(12f).Within(0.05f));
            Assert.That(root.GetComponent<Rigidbody>(), Is.Not.Null);
            Assert.That(root.GetComponent<BoxCollider>(), Is.Not.Null);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static BoxCollider AddZone(Transform parent, string name)
    {
        var zone = new GameObject("[EDITOR TEST] " + name);
        zone.transform.SetParent(parent);
        return zone.AddComponent<BoxCollider>();
    }

    private static void ObserveStethoscope(
        StethoscopeContactSensor sensor, int zone, bool contact, float seconds)
    {
        MethodInfo method = typeof(StethoscopeContactSensor).GetMethod(
            "UpdateEvaluationObservation",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null);
        method.Invoke(sensor, new object[] { zone, contact, seconds });
    }

    private static void SetPrivateField(object target, string name, object value)
    {
        FieldInfo field = target.GetType().GetField(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, "Missing private field " + name);
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, "Missing private field " + name);
        return (T)field.GetValue(target);
    }

    private static void InvokePrivate(object target, string name)
    {
        MethodInfo method = target.GetType().GetMethod(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, "Missing private method " + name);
        method.Invoke(target, null);
    }
}
