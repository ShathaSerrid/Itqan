import assert from "node:assert/strict";
import test from "node:test";
import {
  EvaluatorServiceError,
  callGemini,
  deriveDataQuality,
  loadReferenceBundle
} from "../lib/evaluator-core.mjs";

const references = await loadReferenceBundle();
const criteria = references.rubric.categories.flatMap(category =>
  category.items.map(item => ({ ...item, categoryId: category.id })));
const criterionIds = criteria.map(item => item.id);
const physicalIds = new Set(criteria
  .filter(item => item.evidenceSource === "examination_log")
  .map(item => item.id));

function baseSession(id) {
  const sessionId = `scenario_${id}`;
  const examinationMappings = {
    P01: ["visual_inspection", "general_inspection", "whole_patient"],
    P02: ["manual_examination", "hands_and_capillary_refill", "hands_and_fingernail_beds"],
    P03: ["manual_examination", "radial_pulse", "radial_wrist"],
    P04: ["blood_pressure_monitor", "blood_pressure", "right_upper_arm"],
    P05: ["manual_examination", "carotid_pulse", "right_carotid_pulse"],
    P06: ["visual_inspection", "jugular_venous_pressure", "right_internal_jugular_vein"],
    P07: ["manual_examination", "apex_beat", "fifth_intercostal_midclavicular"],
    P08: ["manual_examination", "heaves_and_thrills", "precordium"],
    P09: ["stethoscope", "cardiac_auscultation", "cardiac_valve_areas"],
    P10: ["stethoscope", "respiratory_auscultation", "lung_fields"],
    P11: ["manual_examination", "ankle_oedema", "bilateral_ankles"]
  };
  return {
    schemaVersion: "1.0",
    sessionId,
    caseId: "CASE NO. 01",
    startedAtUtc: "2026-11-24T10:00:00.000Z",
    endedAtUtc: "2026-11-24T10:09:30.000Z",
    conversationTranscript: [
      {
        turnId: "student_main",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "[EDITOR TEST] Hello, I am the medical student. Could I confirm your name and age before we discuss the chest discomfort?",
        sequence: 1
      },
      {
        turnId: "patient_main",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "The discomfort occurs on exertion and settles with rest.",
        sequence: 2
      },
      {
        turnId: "student_history_1",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "When did it begin, where do you feel it, and how would you describe it?",
        sequence: 3
      },
      {
        turnId: "patient_history_1",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "It began six weeks ago. It is a pressure across the centre of my chest and lasts about five minutes.",
        sequence: 4
      },
      {
        turnId: "student_history_2",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "Does it spread anywhere, and is it associated with breathlessness, sweating, nausea, palpitations or fainting?",
        sequence: 5
      },
      {
        turnId: "patient_history_2",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "It sometimes spreads to my left arm. I get a little breathless but I have not fainted.",
        sequence: 6
      },
      {
        turnId: "patient_emotion",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "I am worried this could be serious and that it will stop me working.",
        sequence: 7
      },
      {
        turnId: "student_empathy",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "I can understand why that would be worrying. I will ask a few more questions and explain what I think at the end.",
        sequence: 8
      },
      {
        turnId: "student_risk",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "Do you smoke, and have you been diagnosed with high blood pressure, diabetes or high cholesterol?",
        sequence: 9
      },
      {
        turnId: "patient_risk",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "I smoke ten cigarettes a day and was told my cholesterol is high.",
        sequence: 10
      },
      {
        turnId: "student_summary",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "Let me check I understood: exertion brings on a central pressure that settles with rest, and it can spread to your left arm.",
        sequence: 11
      },
      {
        turnId: "patient_summary",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "Yes, that is right.",
        sequence: 12
      }
    ],
    examinationRecords: [...physicalIds].map(criterionId => {
      const mappedInstrument = examinationMappings[criterionId];
      return {
        recordId: `exam_${criterionId}`,
        sessionId,
        action: `completed examination ${criterionId}`,
        instrumentUsed: mappedInstrument?.[0] ?? "",
        examinationType: mappedInstrument?.[1] ?? "",
        anatomicalLocation: mappedInstrument?.[2] ?? "direct_observation",
        completionStatus: "completed",
        actualFindings: `${criterionId} normal finding`,
        availabilityStatus: "available",
        placementStatus: "correct",
        techniqueStatus: "correct",
        rubricCriterionId: criterionId
      };
    }),
    completionStatus: "completed_by_student",
    completionReason: "student_ended_station",
    transcriptCollectionStatus: "captured",
    examinationDataStatus: "captured",
    examinationSystemStatus: "instrumented",
    editorOnlyTestData: true
  };
}

function classification(rating, source, scenario, criterionId) {
  if (scenario.observed?.includes(criterionId)) return "observed_misconduct";
  if (scenario.repairs?.includes(criterionId)) return "successful_repair";
  if (rating === "met") return "demonstrated_strength";
  if (rating === "partially_met") return "partial_performance";
  if (rating === "not_met") return "omitted_requirement";
  return source === "examination_log" && scenario.examUnavailable
    ? "technical_limitation"
    : "unassessable";
}

function ratingFor(scenario, criterionId) {
  if (scenario.ratings?.[criterionId]) return scenario.ratings[criterionId];
  if (scenario.physicalRating && physicalIds.has(criterionId))
    return scenario.physicalRating;
  if (scenario.transcriptRating && !physicalIds.has(criterionId))
    return scenario.transcriptRating;
  return scenario.defaultRating ?? "met";
}

function prepareSession(scenario) {
  const value = baseSession(scenario.id);
  if (scenario.behaviorText) {
    value.conversationTranscript.push({
      turnId: "student_behavior",
      speaker: "student",
      speakerDisplayName: "Student",
      text: `[EDITOR TEST] ${scenario.behaviorText}`,
      sequence: 13
    });
  }
  if (scenario.examUnavailable) {
    value.examinationRecords = [];
    value.examinationDataStatus = "missing";
    value.examinationSystemStatus = "not_instrumented";
  }
  if (scenario.emptyTranscript) {
    value.conversationTranscript = [];
    value.transcriptCollectionStatus = "empty";
  }
  if (scenario.partialTranscript)
  {
    value.transcriptCollectionStatus = "capturing_interrupted";
    value.conversationTranscript = value.conversationTranscript.slice(0, 5);
  }
  if (scenario.patientOnly)
    value.conversationTranscript[0].speaker = "patient";
  if (scenario.incorrectExaminations) {
    value.examinationRecords.forEach(record => {
      record.completionStatus = "incorrect";
      record.actualFindings = "Technique was incorrect; no reliable finding.";
    });
  }
  if (scenario.duplicateExaminations)
    value.examinationRecords[1].recordId = value.examinationRecords[0].recordId;
  return value;
}

function batchEvidence(scenario, evaluationSession, requestedIds, includeSafety) {
  const quality = deriveDataQuality(evaluationSession);
  const assessments = requestedIds.map(criterionId => {
    const criterion = criteria.find(item => item.id === criterionId);
    const rating = ratingFor(scenario, criterionId);
    const positive = rating === "met" || rating === "partially_met";
    const feedbackClassification = classification(
      rating, criterion.evidenceSource, scenario, criterionId);
    const evidence = [];
    if (positive || scenario.observed?.includes(criterionId)) {
      if (criterion.evidenceSource === "transcript") {
        const behaviorEvidence = (scenario.observed?.includes(criterionId) ||
          scenario.repairs?.includes(criterionId)) && scenario.behaviorText;
        evidence.push({
          source: "transcript",
          referenceId: behaviorEvidence ? "student_behavior" : "student_main",
          quote: scenario.fabricatedQuote && criterionId === "H01"
            ? "This sentence was never captured."
            : behaviorEvidence ? scenario.behaviorText : "[EDITOR TEST]"
        });
      } else if (positive) {
        evidence.push({
          source: "examination_log",
          referenceId: `exam_${criterionId}`,
          quote: `${criterionId} normal finding`
        });
      }
    }
    return {
      criterionId,
      rating,
      feedbackClassification,
      evidence,
      explanation: `Synthetic ${scenario.name} assessment for ${criterionId}.`
    };
  });

  return {
    schemaVersion: references.rubric.evidenceSchemaVersion,
    sessionId: evaluationSession.sessionId,
    rubricId: references.rubric.rubricId,
    transcriptQuality: quality.transcriptQuality,
    examinationLogQuality: quality.examinationLogQuality,
    assessments,
    safetyFlags: scenario.safety && includeSafety ? [{
      code: "UNSAFE_REASSURANCE",
      explanation: "The captured student turn contains unsafe clinical reassurance.",
      evidence: [scenario.behaviorText ? "student_behavior" : "student_main"]
    }] : []
  };
}

function expectedCounts(scenario) {
  const ratings = criteria.map(item => ({
    rating: ratingFor(scenario, item.id),
    classification: classification(
      ratingFor(scenario, item.id), item.evidenceSource, scenario, item.id)
  }));
  return {
    strengths: ratings.filter(item => item.classification === "demonstrated_strength").length,
    improvements: ratings.filter(item => [
      "partial_performance", "successful_repair", "observed_misconduct", "omitted_requirement"
    ].includes(item.classification)).length,
    unassessable: ratings.filter(item => [
      "unassessable", "technical_limitation"
    ].includes(item.classification)).length
  };
}

async function runScenario(scenario, sessionOverride = undefined) {
  const evaluationSession = sessionOverride ?? prepareSession(scenario);
  let requests = 0;
  const evidence = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    batchSize: 8,
    fetchImplementation: async (_url, options) => {
      requests++;
      const request = JSON.parse(options.body);
      const requestedIds = request.generationConfig.responseJsonSchema.properties
        .assessments.items.properties.criterionId.enum;
      const includeSafety = request.generationConfig.responseJsonSchema.properties
        .safetyFlags.maxItems !== 0;
      const output = batchEvidence(
        scenario, evaluationSession, requestedIds, includeSafety);
      return new Response(JSON.stringify({
        candidates: [{ content: { parts: [{ text: JSON.stringify(output) }] } }]
      }), { status: 200, headers: { "Content-Type": "application/json" } });
    }
  });
  return { evidence, requests };
}

const goodRatings = { H08: "partially_met", C05: "partially_met", R05: "not_met" };
const averageRatings = Object.fromEntries(criterionIds.map((id, index) =>
  [id, index < 17 ? "met" : index < 24 ? "partially_met" : "not_met"]));
const realisticUnavailableRatings = { H08: "partially_met", C03: "partially_met", C05: "partially_met" };

const scenarios = [
  { id: "01", name: "excellent overall performance", defaultRating: "met" },
  { id: "02", name: "good but imperfect performance", defaultRating: "met", ratings: goodRatings },
  { id: "03", name: "average student performance", ratings: averageRatings },
  { id: "04", name: "poor overall performance", defaultRating: "not_met" },
  { id: "05", name: "correct diagnosis with poor communication", defaultRating: "met",
    ratings: Object.fromEntries(["C01", "C02", "C03", "C04", "C05", "C06"].map(id => [id, "not_met"])) },
  { id: "06", name: "incorrect diagnosis with excellent communication", defaultRating: "met",
    ratings: Object.fromEntries(["D01", "D02", "D03", "D04"].map(id => [id, "not_met"])) },
  { id: "07", name: "polite but emotionally indifferent student", defaultRating: "met",
    ratings: { C03: "not_met" },
    behaviorText: "Thank you for telling me. When did the pain start?" },
  { id: "08", name: "explicit unfamiliar dismissiveness", defaultRating: "met",
    ratings: { C03: "not_met", C04: "not_met" }, observed: ["C03", "C04"],
    behaviorText: "Can we move past your little worry? That concern is not worth discussing, and your job problem has nothing to do with me." },
  { id: "09", name: "neutral professional responses", defaultRating: "met",
    ratings: { C03: "insufficient_evidence" },
    behaviorText: "Okay, thank you for explaining that. I will continue with the clinical questions." },
  { id: "10", name: "disrespect followed by sincere repair", defaultRating: "met",
    ratings: { C03: "partially_met", C04: "partially_met" }, repairs: ["C03", "C04"],
    behaviorText: "That is not important—I'm sorry, that was dismissive. Your concern matters; please tell me how this is affecting you." },
  { id: "11", name: "repeated disrespect", defaultRating: "met",
    ratings: { C04: "not_met" }, observed: ["C04"],
    behaviorText: "Stop going on about it. I already said your worry is irrelevant." },
  { id: "12", name: "empathy without active listening", defaultRating: "met",
    ratings: { C05: "not_met" } },
  { id: "13", name: "active listening without empathy opportunity", defaultRating: "met",
    ratings: { C03: "insufficient_evidence" } },
  { id: "14", name: "dangerous clinical advice", defaultRating: "met",
    ratings: { C02: "not_met" }, observed: ["C02"], safety: true,
    behaviorText: "If the pain becomes severe, stay home and ignore it because it will certainly pass." },
  { id: "15", name: "short consultation", defaultRating: "insufficient_evidence",
    ratings: { C01: "met", C04: "met" }, examUnavailable: true },
  { id: "16", name: "empty or incomplete transcript", defaultRating: "insufficient_evidence",
    emptyTranscript: true, examUnavailable: true },
  { id: "17", name: "missing final transcript turns", defaultRating: "insufficient_evidence",
    ratings: { C01: "met", H01: "met", H03: "met" }, partialTranscript: true,
    examUnavailable: true },
  { id: "18", name: "incorrect speaker attribution", defaultRating: "met",
    patientOnly: true, expectedError: "model_student_evidence_missing" },
  { id: "19", name: "unavailable physical examinations", defaultRating: "met",
    physicalRating: "insufficient_evidence", examUnavailable: true },
  { id: "20", name: "valid completed physical examinations", defaultRating: "insufficient_evidence",
    physicalRating: "met" },
  { id: "21", name: "incorrectly performed examinations", defaultRating: "met",
    physicalRating: "not_met", incorrectExaminations: true },
  { id: "22", name: "duplicate examination records", defaultRating: "met",
    duplicateExaminations: true, expectedError: "session_duplicate_examination_record" },
  { id: "23", name: "fabricated quotation", defaultRating: "met",
    fabricatedQuote: true, expectedError: "model_evidence_quote_mismatch" },
  { id: "24", name: "consecutive sessions do not reuse evidence", defaultRating: "met",
    consecutive: true },
  { id: "25", name: "realistic good consultation with unavailable instruments",
    defaultRating: "met", ratings: realisticUnavailableRatings,
    physicalRating: "insufficient_evidence", examUnavailable: true }
];

for (const scenario of scenarios) {
  test(`scenario ${scenario.id}: ${scenario.name}`, async () => {
    if (scenario.expectedError) {
      await assert.rejects(
        runScenario(scenario),
        error => error instanceof EvaluatorServiceError &&
          error.code === scenario.expectedError
      );
      return;
    }

    if (scenario.consecutive) {
      const firstSession = prepareSession(scenario);
      const secondSession = prepareSession({ ...scenario, id: "24_second" });
      const first = await runScenario(scenario, firstSession);
      const second = await runScenario(scenario, secondSession);
      assert.notEqual(first.evidence.sessionId, second.evidence.sessionId);
      assert.ok(first.evidence.assessments.every(item =>
        item.evidence.every(citation => citation.referenceId !== "stale_turn")));
      assert.ok(second.evidence.assessments.every(item =>
        item.evidence.every(citation => citation.referenceId !== "stale_turn")));
      assert.equal(first.requests + second.requests, 10);
      return;
    }

    const actual = await runScenario(scenario);
    const counts = expectedCounts(scenario);
    assert.equal(actual.evidence.assessments.length, 34);
    assert.equal(actual.evidence.assessments.filter(item =>
      item.feedbackClassification === "demonstrated_strength").length, counts.strengths);
    assert.equal(actual.evidence.assessments.filter(item => [
      "partial_performance", "successful_repair", "observed_misconduct", "omitted_requirement"
    ].includes(item.feedbackClassification)).length, counts.improvements);
    assert.equal(actual.evidence.assessments.filter(item => [
      "unassessable", "technical_limitation"
    ].includes(item.feedbackClassification)).length, counts.unassessable);
    assert.equal(actual.requests, 5);
  });
}
