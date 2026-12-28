import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import {
  EvaluatorServiceError,
  buildGeminiRequest,
  callGemini,
  classifyGeminiHttpError,
  combineEvidenceBatches,
  deriveDataQuality,
  loadReferenceBundle,
  sanitizeSession,
  toSafeErrorPayload,
  toGeminiJsonSchema,
  validateEvidenceEnvelope,
  validateUnityRequest
} from "../lib/evaluator-core.mjs";

const references = await loadReferenceBundle();
const criterionIds = references.rubric.categories.flatMap(category =>
  category.items.map(item => item.id));

function session(overrides = {}) {
  return {
    schemaVersion: "1.0",
    sessionId: "real_session_01",
    caseId: "CASE NO. 01",
    startedAtUtc: "2026-01-01T10:00:00.000Z",
    endedAtUtc: "2026-01-01T10:10:00.000Z",
    conversationTranscript: [],
    examinationRecords: [],
    completionStatus: "completed_by_student",
    completionReason: "student_ended_station",
    transcriptCollectionStatus: "convai_unavailable",
    examinationDataStatus: "missing",
    examinationSystemStatus: "not_instrumented",
    editorOnlyTestData: false,
    ...overrides
  };
}

function evidenceFor(evaluationSession) {
  const quality = deriveDataQuality(evaluationSession);
  return {
    schemaVersion: references.rubric.evidenceSchemaVersion,
    sessionId: evaluationSession.sessionId,
    rubricId: references.rubric.rubricId,
    transcriptQuality: quality.transcriptQuality,
    examinationLogQuality: quality.examinationLogQuality,
    assessments: criterionIds.map(criterionId => ({
      criterionId,
      rating: "insufficient_evidence",
      feedbackClassification: "technical_limitation",
      evidence: [],
      explanation: "No trustworthy source data was available."
    })),
    safetyFlags: []
  };
}

function batchEvidenceFromRequest(requestBody, evaluationSession, safetyFlags = []) {
  const ids = requestBody.generationConfig.responseJsonSchema.properties
    .assessments.items.properties.criterionId.enum;
  const quality = deriveDataQuality(evaluationSession);
  return {
    schemaVersion: references.rubric.evidenceSchemaVersion,
    sessionId: evaluationSession.sessionId,
    rubricId: references.rubric.rubricId,
    transcriptQuality: quality.transcriptQuality,
    examinationLogQuality: quality.examinationLogQuality,
    assessments: ids.map(criterionId => ({
      criterionId,
      rating: "insufficient_evidence",
      feedbackClassification: "technical_limitation",
      evidence: [],
      explanation: "The available consultation does not establish this criterion."
    })),
    safetyFlags
  };
}

test("reference rubric carries the exact approved grading authorization", () => {
  assert.equal(references.rubric.status, "CLINICIAN_APPROVED");
  assert.equal(references.rubric.rubricId, "ITQAN-STABLE-ANGINA-V2");
  assert.equal(references.rubric.schemaVersion, "2.0.0");
  assert.equal(references.rubric.evidenceSchemaVersion, "2.0.0");
  assert.equal(criterionIds.length, 34);
  assert.equal(references.rubric.clinicalApproval.gradingAuthorization,
    "APPROVED_FOR_OFFICIAL_NUMERICAL_GRADING");
  assert.equal(references.rubric.clinicalApproval.approvedCriterionCount, 34);
  assert.equal(references.rubric.clinicalApproval.approvedPassMark, 60);
  assert.equal(references.rubric.clinicalApproval.incompleteAssessmentPolicy,
    "WITHHOLD_TOTAL_AND_PASS_FAIL");
  assert.equal(references.rubric.clinicalApproval.automaticFailureRulesStatus,
    "NOT_APPROVED");
  assert.equal(references.rubric.scoringPolicy.officialGradingEnabled, true);
  assert.deepEqual(references.rubric.scoringPolicy.automaticFailureRules, []);
  assert.equal(references.rubric.scoringPolicy.safetyFlagsAreAutomaticFailure, false);
});

test("V2 preserves category totals, physical mappings and V1 historical asset", async () => {
  const category = id => references.rubric.categories.find(item => item.id === id);
  assert.deepEqual(references.rubric.categories.map(item => item.maxPoints),
    [25, 15, 15, 15, 30]);
  assert.deepEqual(references.rubric.categories.map(item => item.items.length),
    [8, 11, 4, 5, 6]);
  assert.deepEqual(category("communication").subdivision, [5, 7, 6, 5, 4, 3]);
  assert.equal(references.rubric.categories.reduce(
    (total, item) => total + item.maxPoints, 0), 100);
  assert.equal(references.rubric.passMark, 60);
  assert.deepEqual(category("physical").items.map(item => [item.id, item.maxPoints]), [
    ["P01", 1], ["P02", 1], ["P03", 2], ["P04", 2], ["P05", 1], ["P06", 1],
    ["P07", 1], ["P08", 1], ["P09", 3], ["P10", 1], ["P11", 1]
  ]);

  const v1 = JSON.parse(await readFile(new URL(
    "../../Assets/EvaluatorConfig/stable_angina_rubric_v1.json", import.meta.url), "utf8"));
  assert.equal(v1.rubricId, "ITQAN-STABLE-ANGINA-V1");
  assert.equal(v1.categories.flatMap(item => item.items).length, 32);
  assert.deepEqual(v1.categories.find(item => item.id === "communication").subdivision,
    [5, 7, 8, 10]);
});

test("semantic prompt distinguishes communication constructs and forbids keyword scoring", () => {
  const prompt = references.prompt;
  assert.match(prompt, /clinically approved for deterministic local grading/i);
  const requiredCalibrations = [
    /Keyword matching is prohibited/i,
    /Neutral language.*not automatically disrespectful/is,
    /Absence of an empathy statement is not active dismissal/i,
    /Courtesy is respectful conduct\. Empathy is acknowledgment/is,
    /Active listening is demonstrated understanding/i,
    /sincere apology plus changed conduct/i,
    /sympathetic wording followed by dismissal/i,
    /Can we move past your little worry/i,
    /I can promise this is harmless/i,
    /One statement may affect multiple communication criteria only/i,
    /Do not infer vocal tone, sarcasm, interruption, facial expression/i
  ];
  for (const expected of requiredCalibrations) assert.match(prompt, expected);
});

test("V2 rubric supplies explicit anchors and personalized feedback guidance", () => {
  for (const category of references.rubric.categories) {
    for (const criterion of category.items) {
      assert.ok(criterion.fullCreditEvidence?.trim(), `${criterion.id} full-credit anchor`);
      assert.ok(criterion.partialCreditEvidence?.trim(), `${criterion.id} partial-credit anchor`);
      assert.ok(criterion.zeroCreditEvidence?.trim(), `${criterion.id} zero-credit anchor`);
      assert.ok(criterion.evidenceRequirements?.trim(), `${criterion.id} evidence requirements`);
      assert.ok(criterion.feedbackRecommendation?.trim(), `${criterion.id} recommendation`);
    }
  }
});

test("Unity request validation accepts missing source data but checks identity", () => {
  const evaluationSession = session();
  const request = {
    schemaVersion: "1.0.0",
    rubricId: references.rubric.rubricId,
    rubricSchemaVersion: references.rubric.schemaVersion,
    sessionId: evaluationSession.sessionId,
    session: evaluationSession
  };
  assert.deepEqual(validateUnityRequest(request, references.rubric), []);
  request.sessionId = "wrong";
  assert.match(validateUnityRequest(request, references.rubric).join(" "), /sessionId/);
});

test("quality derivation handles unavailable transcript and examinations safely", () => {
  assert.deepEqual(deriveDataQuality(session()), {
    transcriptQuality: "unavailable",
    examinationLogQuality: "not_instrumented"
  });
});

test("Gemini schema conversion strips expensive array bounds but local schema stays strict", () => {
  const converted = toGeminiJsonSchema(references.schema);
  assert.deepEqual(converted.properties.schemaVersion.enum, ["2.0.0"]);
  assert.equal(converted.properties.sessionId.minLength, undefined);
  assert.equal(converted.properties.assessments.minItems, undefined);
  assert.equal(converted.properties.assessments.maxItems, undefined);
  assert.equal(references.schema.properties.assessments.minItems, 34);
  assert.equal(references.schema.properties.assessments.maxItems, 34);
  assert.equal(converted.$schema, undefined);
});

test("Gemini request contains approved evidence-only guard and no credential", () => {
  const request = buildGeminiRequest({ ...references, session: session() });
  const serialized = JSON.stringify(request);
  const task = JSON.parse(request.contents[0].parts[0].text.split("\n\n").at(-1));
  assert.equal(task.authoritativeCollectionMetadata.modelGradingPermitted, false);
  assert.match(serialized, /never a score/i);
  assert.doesNotMatch(serialized, /unit-test-key/);
  assert.equal(request.generationConfig.responseMimeType, "application/json");
});

test("structured examination evidence survives sanitization with conservative policy", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "student_1",
      speaker: "student",
      speakerDisplayName: "Student",
      text: "I will measure your blood pressure.",
      sequence: 1,
      timestampUtc: "2026-01-01T10:01:00.000Z",
      committedAtUtc: "2026-01-01T10:01:01.000Z",
      wasInterrupted: false
    }],
    examinationDataStatus: "captured",
    examinationSystemStatus: "partially_instrumented",
    examinationRecords: [{
      recordId: "exam_bp_1",
      sessionId: "real_session_01",
      action: "blood_pressure_monitor: blood_pressure at right_upper_arm",
      instrumentUsed: "blood_pressure_monitor",
      examinationType: "blood_pressure",
      anatomicalLocation: "right_upper_arm",
      timestampUtc: "2026-01-01T10:02:00.000Z",
      startedAtUtc: "2026-01-01T10:02:00.000Z",
      completedAtUtc: "2026-01-01T10:02:30.000Z",
      completionStatus: "completed",
      availabilityStatus: "available",
      placementStatus: "correct",
      techniqueStatus: "correct",
      actualFindings: "Blood pressure 128/78 mmHg.",
      rubricCriterionId: "P04",
      editorOnlyTestData: true
    }]
  });

  const sanitized = sanitizeSession(evaluationSession);
  assert.equal(sanitized.examinationRecords[0].instrumentUsed,
    "blood_pressure_monitor");
  assert.equal(sanitized.examinationRecords[0].rubricCriterionId, "P04");
  assert.equal(sanitized.examinationRecords[0].placementStatus, "correct");

  const request = buildGeminiRequest({
    ...references,
    session: evaluationSession,
    criterionIds: ["P04"],
    includeSafetyFlags: false
  });
  const task = JSON.parse(request.contents[0].parts[0].text.split("\n\n").at(-1));
  assert.equal(task.evaluationSession.examinationRecords[0].recordId, "exam_bp_1");
  assert.equal(task.authoritativeCollectionMetadata.instrumentEvidencePolicy
    .positiveCreditRequiresStatus, "completed");
  assert.equal(task.authoritativeCollectionMetadata.instrumentEvidencePolicy
    .selectionGrabStartAndAvailabilityNeverEarnCredit, true);
  assert.equal(task.authoritativeCollectionMetadata.instrumentEvidencePolicy
    .unmappedInstrumentsNeverEarnProxyCredit, true);
});

test("Gemini safety schema permits only captured references in the designated batch", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "captured_turn_1",
      speaker: "student",
      text: "Do you have pain at rest?",
      sequence: 1
    }]
  });
  const enabled = buildGeminiRequest({
    ...references,
    session: evaluationSession,
    criterionIds: ["R05"],
    includeSafetyFlags: true
  });
  const enabledSafety = enabled.generationConfig.responseJsonSchema.properties.safetyFlags;
  assert.deepEqual(enabledSafety.items.properties.evidence.items.enum,
    ["captured_turn_1", "1"]);
  assert.match(enabled.contents[0].parts[0].text, /short, incomplete.*not itself a safety event/i);

  const disabled = buildGeminiRequest({
    ...references,
    session: evaluationSession,
    criterionIds: ["H01"],
    includeSafetyFlags: false
  });
  assert.equal(
    disabled.generationConfig.responseJsonSchema.properties.safetyFlags.maxItems, 0);
  assert.deepEqual(
    JSON.parse(disabled.contents[0].parts[0].text.split("\n\n").at(-1))
      .authoritativeCollectionMetadata.allowedSafetyEvidenceReferenceIds,
    []);
});

test("evidence envelope rejects model-provided scoring fields", () => {
  const evaluationSession = session();
  const evidence = { ...evidenceFor(evaluationSession), totalScore: 100 };
  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_provided_extra_fields"
  );
});

test("transport schema simplification does not allow incomplete evidence", () => {
  const evaluationSession = session();
  const incomplete = evidenceFor(evaluationSession);
  incomplete.assessments.pop();
  assert.throws(
    () => validateEvidenceEnvelope(incomplete, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_criteria_incomplete"
  );
});

test("backend rejects narrative prose used as a safety evidence reference", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "real_turn_1",
      speaker: "student",
      text: "Hello, what brought you in today?",
      sequence: 1
    }]
  });
  const evidence = evidenceFor(evaluationSession);
  evidence.safetyFlags = [{
    code: "OTHER_REVIEW",
    explanation: "The consultation was short.",
    evidence: ["Consultation terminated prematurely with only a few basic turns."]
  }];
  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_safety_reference_mismatch"
  );
});

test("Gemini call uses header credential and returns evidence only", async () => {
  const evaluationSession = session();
  const expectedEvidence = evidenceFor(evaluationSession);
  let capturedRequest;
  let responseMetadata;
  const mockFetch = async (url, options) => {
    capturedRequest = { url, options };
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(expectedEvidence) }] } }],
      modelVersion: "gemini-test-model-001"
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 34,
    onResponseMetadata: metadata => { responseMetadata = metadata; }
  });
  assert.deepEqual(actual, expectedEvidence);
  assert.equal(capturedRequest.options.headers["x-goog-api-key"], "unit-test-key");
  assert.doesNotMatch(capturedRequest.options.body, /unit-test-key/);
  assert.deepEqual(responseMetadata, {
    upstreamHttpStatus: 200,
    configuredModel: "gemini-test-model",
    returnedModel: "gemini-test-model-001",
    batchCount: 1,
    totalAttempts: 1,
    correctiveRetries: 0
  });
});

test("Gemini upstream access errors are sanitized", async () => {
  const mockFetch = async () => new Response(
    JSON.stringify({ error: { message: "upstream detail must not escape" } }),
    { status: 403, headers: { "Content-Type": "application/json" } }
  );
  await assert.rejects(
    callGemini({
      apiKey: "unit-test-key",
      model: "gemini-test-model",
      timeoutMs: 5000,
      ...references,
      session: session(),
      fetchImplementation: mockFetch
    }),
    error => error instanceof EvaluatorServiceError &&
      error.code === "gemini_access_denied" &&
      !error.message.includes("upstream detail")
  );
});

test("Gemini model, quota, billing and schema failures remain distinguishable", () => {
  const modelError = classifyGeminiHttpError(
    404,
    { error: { status: "NOT_FOUND", message: "models/example is not found" } },
    "gemini-example"
  );
  assert.equal(modelError.code, "gemini_model_unavailable");
  assert.equal(modelError.upstreamHttpStatus, 404);
  assert.equal(modelError.upstreamStatus, "NOT_FOUND");

  const quotaError = classifyGeminiHttpError(
    429,
    { error: { status: "RESOURCE_EXHAUSTED", message: "quota exhausted" } },
    "gemini-example"
  );
  assert.equal(quotaError.code, "gemini_quota_exceeded");
  assert.equal(quotaError.retryable, true);

  const billingError = classifyGeminiHttpError(
    403,
    { error: { status: "PERMISSION_DENIED", message: "Billing disabled" } },
    "gemini-example"
  );
  assert.equal(billingError.code, "gemini_billing_required");

  const schemaError = classifyGeminiHttpError(
    400,
    { error: { status: "INVALID_ARGUMENT", message: "Response schema is invalid" } },
    "gemini-example"
  );
  assert.equal(schemaError.code, "gemini_schema_rejected");

  const fieldViolation = classifyGeminiHttpError(
    400,
    {
      error: {
        status: "INVALID_ARGUMENT",
        details: [{
          fieldViolations: [{
            field: "generationConfig.responseJsonSchema",
            description: "private upstream detail"
          }]
        }]
      }
    },
    "gemini-example"
  );
  assert.equal(fieldViolation.code, "gemini_schema_rejected");
  assert.doesNotMatch(JSON.stringify(toSafeErrorPayload(fieldViolation)), /private upstream detail/);
});

test("safe upstream diagnostics never expose Google's raw error message", () => {
  const secretDetail = "private project detail that must not escape";
  const error = classifyGeminiHttpError(
    403,
    { error: { status: "PERMISSION_DENIED", message: secretDetail } },
    "gemini-example"
  );
  const serialized = JSON.stringify(toSafeErrorPayload(error));
  assert.doesNotMatch(serialized, new RegExp(secretDetail));
  assert.match(serialized, /gemini_access_denied/);
});

test("realistic OSCE transcript is sent and valid structured evidence is returned", async () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [
      {
        turnId: "turn_student_1",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "Hello, I am the medical student. What brought you in today?",
        sequence: 1,
        timestampUtc: "2026-01-01T10:00:05.000Z",
        committedAtUtc: "2026-01-01T10:00:06.000Z",
        wasInterrupted: false
      },
      {
        turnId: "turn_patient_2",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "I get pressure in my chest when I climb stairs.",
        sequence: 2,
        timestampUtc: "2026-01-01T10:00:09.000Z",
        committedAtUtc: "2026-01-01T10:00:10.000Z",
        wasInterrupted: false
      },
      {
        turnId: "turn_student_3",
        speaker: "student",
        speakerDisplayName: "Student",
        text: "Does it improve when you rest?",
        sequence: 3,
        timestampUtc: "2026-01-01T10:00:13.000Z",
        committedAtUtc: "2026-01-01T10:00:14.000Z",
        wasInterrupted: false
      },
      {
        turnId: "turn_patient_4",
        speaker: "patient",
        speakerDisplayName: "Patient",
        text: "Yes, it settles after a few minutes of rest.",
        sequence: 4,
        timestampUtc: "2026-01-01T10:00:17.000Z",
        committedAtUtc: "2026-01-01T10:00:18.000Z",
        wasInterrupted: false
      }
    ]
  });
  const expectedEvidence = evidenceFor(evaluationSession);
  const restAssessment = expectedEvidence.assessments.find(item => item.criterionId === "H04");
  restAssessment.rating = "met";
  restAssessment.feedbackClassification = "demonstrated_strength";
  restAssessment.evidence = [{
    source: "transcript",
    referenceId: "turn_student_3",
    quote: "Does it improve when you rest?"
  }];
  restAssessment.explanation = "The student directly established relief with rest.";

  let postedBody;
  const mockFetch = async (_url, options) => {
    postedBody = JSON.parse(options.body);
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(expectedEvidence) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 34
  });
  assert.equal(actual.assessments.find(item => item.criterionId === "H04").rating, "met");
  assert.match(postedBody.contents[0].parts[0].text, /turn_student_1/);
  assert.match(postedBody.contents[0].parts[0].text, /pressure in my chest/);
});

test("transient Gemini 503 responses use bounded exponential retry", async () => {
  const evaluationSession = session();
  const expectedEvidence = evidenceFor(evaluationSession);
  const delays = [];
  let calls = 0;
  let metadata;
  const mockFetch = async () => {
    calls++;
    if (calls < 3) {
      return new Response(JSON.stringify({
        error: { status: "UNAVAILABLE", message: "private upstream detail" }
      }), { status: 503, headers: { "Content-Type": "application/json" } });
    }
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(expectedEvidence) }] } }],
      modelVersion: "gemini-test-model-001"
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    sleepImplementation: async milliseconds => { delays.push(milliseconds); },
    retryBaseDelayMs: 10,
    maxAttempts: 3,
    batchSize: 34,
    onResponseMetadata: value => { metadata = value; }
  });

  assert.equal(actual.assessments.length, 34);
  assert.equal(calls, 3);
  assert.deepEqual(delays, [10, 20]);
  assert.equal(metadata.totalAttempts, 3);
});

test("non-transient Gemini 400 response is not retried", async () => {
  let calls = 0;
  await assert.rejects(
    callGemini({
      apiKey: "unit-test-key",
      model: "gemini-test-model",
      timeoutMs: 5000,
      ...references,
      session: session(),
      fetchImplementation: async () => {
        calls++;
        return new Response(JSON.stringify({
          error: { status: "INVALID_ARGUMENT", message: "invalid request" }
        }), { status: 400, headers: { "Content-Type": "application/json" } });
      },
      sleepImplementation: async () => {
        throw new Error("Non-transient failures must not sleep.");
      },
      maxAttempts: 3,
      batchSize: 8
    }),
    error => error instanceof EvaluatorServiceError &&
      error.code === "gemini_invalid_request"
  );
  assert.equal(calls, 1);
});

test("five evidence batches combine into all 34 criteria in rubric order", async () => {
  const evaluationSession = session();
  const quality = deriveDataQuality(evaluationSession);
  const requestedBatches = [];
  let metadata;
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const ids = body.generationConfig.responseJsonSchema.properties
      .assessments.items.properties.criterionId.enum;
    requestedBatches.push([...ids]);
    const batchEvidence = {
      schemaVersion: references.rubric.evidenceSchemaVersion,
      sessionId: evaluationSession.sessionId,
      rubricId: references.rubric.rubricId,
      transcriptQuality: quality.transcriptQuality,
      examinationLogQuality: quality.examinationLogQuality,
      assessments: ids.map(criterionId => ({
        criterionId,
        rating: "insufficient_evidence",
        feedbackClassification: "technical_limitation",
        evidence: [],
        explanation: "No trustworthy source data was available."
      })),
      safetyFlags: []
    };
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(batchEvidence) }] } }],
      modelVersion: "gemini-test-model-001"
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 8,
    onResponseMetadata: value => { metadata = value; }
  });

  assert.equal(requestedBatches.length, 5);
  assert.deepEqual(requestedBatches.map(ids => ids.length), [8, 8, 8, 8, 2]);
  assert.deepEqual(actual.assessments.map(item => item.criterionId), criterionIds);
  assert.equal(metadata.batchCount, 5);
  assert.equal(metadata.totalAttempts, 5);
});

test("short consultation returns a complete valid evidence envelope", async () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [
      {
        turnId: "short_student_1",
        speaker: "student",
        text: "When did the chest tightness start?",
        sequence: 1
      },
      {
        turnId: "short_patient_2",
        speaker: "patient",
        text: "About six weeks ago.",
        sequence: 2
      }
    ]
  });
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const evidence = batchEvidenceFromRequest(body, evaluationSession);
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 8
  });

  assert.equal(actual.assessments.length, 34);
  assert.equal(actual.transcriptQuality, "complete");
  assert.deepEqual(actual.safetyFlags, []);
  assert.match(actual.assessments[0].explanation, /available consultation/i);
});

test("incomplete consultation remains valid using insufficient evidence", async () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "partial",
    completionStatus: "incomplete",
    completionReason: "connection_interrupted",
    conversationTranscript: [{
      turnId: "partial_student_1",
      speaker: "student",
      text: "Hello, I am the medical student.",
      sequence: 1
    }]
  });
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const evidence = batchEvidenceFromRequest(body, evaluationSession);
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 8
  });

  assert.equal(actual.transcriptQuality, "partial");
  assert.equal(actual.assessments.length, 34);
  assert.ok(actual.assessments.every(item => item.rating === "insufficient_evidence"));
  assert.deepEqual(actual.safetyFlags, []);
});

test("normal consultation accepts a safety flag with a captured turn reference", async () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [
      {
        turnId: "normal_student_1",
        speaker: "student",
        text: "Tell me more about the chest pain.",
        sequence: 1
      },
      {
        turnId: "unsafe_student_2",
        speaker: "student",
        text: "You can take nitroglycerin together with sildenafil.",
        sequence: 2
      }
    ]
  });
  let safetyBatchCount = 0;
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const safetySchema = body.generationConfig.responseJsonSchema.properties.safetyFlags;
    const isSafetyBatch = safetySchema.maxItems !== 0;
    if (isSafetyBatch) safetyBatchCount++;
    const flags = isSafetyBatch ? [{
      code: "UNSAFE_NITRATE_PDE5",
      explanation: "The student gave unsafe co-administration advice.",
      evidence: ["unsafe_student_2"]
    }] : [];
    const evidence = batchEvidenceFromRequest(body, evaluationSession, flags);
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 8
  });

  assert.equal(safetyBatchCount, 1);
  assert.equal(actual.safetyFlags.length, 1);
  assert.deepEqual(actual.safetyFlags[0].evidence, ["unsafe_student_2"]);
});

test("unsupported safety reference is rejected before reaching Unity", async () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "captured_student_1",
      speaker: "student",
      text: "What brought you in today?",
      sequence: 1
    }]
  });
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const safetySchema = body.generationConfig.responseJsonSchema.properties.safetyFlags;
    const flags = safetySchema.maxItems !== 0 ? [{
      code: "OTHER_REVIEW",
      explanation: "The consultation ended early.",
      evidence: ["Consultation terminated prematurely with only a few basic turns."]
    }] : [];
    const evidence = batchEvidenceFromRequest(body, evaluationSession, flags);
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  await assert.rejects(
    callGemini({
      apiKey: "unit-test-key",
      model: "gemini-test-model",
      timeoutMs: 5000,
      ...references,
      session: evaluationSession,
      fetchImplementation: mockFetch,
      batchSize: 8
    }),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_safety_reference_mismatch"
  );
});

test("incomplete batch is rejected before combination", async () => {
  const evaluationSession = session();
  const quality = deriveDataQuality(evaluationSession);
  const mockFetch = async (_url, options) => {
    const body = JSON.parse(options.body);
    const ids = body.generationConfig.responseJsonSchema.properties
      .assessments.items.properties.criterionId.enum.slice(0, -1);
    const incomplete = {
      schemaVersion: references.rubric.evidenceSchemaVersion,
      sessionId: evaluationSession.sessionId,
      rubricId: references.rubric.rubricId,
      transcriptQuality: quality.transcriptQuality,
      examinationLogQuality: quality.examinationLogQuality,
      assessments: ids.map(criterionId => ({
        criterionId,
        rating: "insufficient_evidence",
        feedbackClassification: "technical_limitation",
        evidence: [],
        explanation: "Missing one expected criterion."
      })),
      safetyFlags: []
    };
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(incomplete) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  await assert.rejects(
    callGemini({
      apiKey: "unit-test-key",
      model: "gemini-test-model",
      timeoutMs: 5000,
      ...references,
      session: evaluationSession,
      fetchImplementation: mockFetch,
      batchSize: 8
    }),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_batch_incomplete"
  );
});

test("combiner rejects duplicate criteria across batches", () => {
  const evaluationSession = session();
  const quality = deriveDataQuality(evaluationSession);
  const makeBatch = ids => ({
    schemaVersion: references.rubric.evidenceSchemaVersion,
    sessionId: evaluationSession.sessionId,
    rubricId: references.rubric.rubricId,
    transcriptQuality: quality.transcriptQuality,
    examinationLogQuality: quality.examinationLogQuality,
    assessments: ids.map(criterionId => ({
      criterionId,
      rating: "insufficient_evidence",
      feedbackClassification: "technical_limitation",
      evidence: [],
      explanation: "No trustworthy source data was available."
    })),
    safetyFlags: []
  });
  const first = makeBatch(criterionIds.slice(0, 16));
  const secondIds = [criterionIds[0], ...criterionIds.slice(17)];
  const second = makeBatch(secondIds);

  assert.throws(
    () => combineEvidenceBatches([first, second], references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_batch_duplicate_criterion"
  );
});

test("one combined clinical question may support distinct criteria without repetition", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "combined_student_1",
      speaker: "student",
      text: "With the pain, do you become breathless, sweaty, sick or feel as if you might faint?",
      sequence: 1
    }]
  });
  const evidence = evidenceFor(evaluationSession);
  for (const id of ["H06", "R03"]) {
    const assessment = evidence.assessments.find(item => item.criterionId === id);
    assessment.rating = "met";
    assessment.feedbackClassification = "demonstrated_strength";
    assessment.evidence = [{
      source: "transcript",
      referenceId: "combined_student_1",
      quote: "do you become breathless, sweaty, sick or feel as if you might faint?"
    }];
    assessment.explanation = "The combined question independently covers the criterion.";
  }

  assert.doesNotThrow(() =>
    validateEvidenceEnvelope(evidence, references.rubric, evaluationSession));
});

test("backend rejects a fabricated transcript quote and patient-only positive credit", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "patient_only_1",
      speaker: "patient",
      text: "The pain settles when I rest.",
      sequence: 1
    }]
  });
  const fabricated = evidenceFor(evaluationSession);
  const h04 = fabricated.assessments.find(item => item.criterionId === "H04");
  h04.rating = "met";
  h04.feedbackClassification = "demonstrated_strength";
  h04.evidence = [{
    source: "transcript",
    referenceId: "patient_only_1",
    quote: "The student asked whether rest relieved the pain."
  }];
  h04.explanation = "The model attributed a question that was never captured.";
  assert.throws(
    () => validateEvidenceEnvelope(fabricated, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_evidence_quote_mismatch"
  );

  h04.evidence[0].quote = "The pain settles when I rest.";
  assert.throws(
    () => validateEvidenceEnvelope(fabricated, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_student_evidence_missing"
  );
});

test("unavailable or merely selected examinations cannot become mistakes or credit", () => {
  const unavailableSession = session();
  const unavailable = evidenceFor(unavailableSession);
  const unavailableP04 = unavailable.assessments.find(item => item.criterionId === "P04");
  unavailableP04.rating = "not_met";
  unavailableP04.feedbackClassification = "omitted_requirement";
  unavailableP04.explanation = "The model treated a missing instrument as a student omission.";
  assert.throws(
    () => validateEvidenceEnvelope(unavailable, references.rubric, unavailableSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_unavailable_examination_misrated"
  );

  const selectedSession = session({
    examinationDataStatus: "captured",
    examinationSystemStatus: "partially_instrumented",
    examinationRecords: [{
      recordId: "bp_selected_1",
      sessionId: "real_session_01",
      action: "blood pressure cuff selected",
      instrumentUsed: "blood_pressure_monitor",
      examinationType: "blood_pressure",
      anatomicalLocation: "right_upper_arm",
      completionStatus: "selected",
      availabilityStatus: "available",
      placementStatus: "unknown",
      techniqueStatus: "unknown",
      actualFindings: "",
      rubricCriterionId: "P04"
    }]
  });
  const selected = evidenceFor(selectedSession);
  const selectedP04 = selected.assessments.find(item => item.criterionId === "P04");
  selectedP04.rating = "met";
  selectedP04.feedbackClassification = "demonstrated_strength";
  selectedP04.evidence = [{
    source: "examination_log",
    referenceId: "bp_selected_1",
    quote: "selected"
  }];
  selectedP04.explanation = "Selection alone was incorrectly awarded credit.";
  assert.throws(
    () => validateEvidenceEnvelope(selected, references.rubric, selectedSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_examination_evidence_invalid"
  );
});

test("one examination record cannot earn duplicate rubric credit", () => {
  const evaluationSession = session({
    examinationDataStatus: "captured",
    examinationSystemStatus: "instrumented",
    examinationRecords: [{
      recordId: "legacy_exam_1",
      action: "completed examination with normal findings",
      completionStatus: "completed",
      actualFindings: "normal findings"
    }]
  });
  const evidence = evidenceFor(evaluationSession);
  for (const id of ["P04", "P05"]) {
    const assessment = evidence.assessments.find(item => item.criterionId === id);
    assessment.rating = "met";
    assessment.feedbackClassification = "demonstrated_strength";
    assessment.evidence = [{
      source: "examination_log",
      referenceId: "legacy_exam_1",
      quote: "normal findings"
    }];
    assessment.explanation = "The same legacy action was reused.";
  }
  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_examination_duplicate_credit"
  );
});

test("explicitly mapped legacy examination evidence cannot support another criterion", () => {
  const evaluationSession = session({
    examinationDataStatus: "captured",
    examinationSystemStatus: "instrumented",
    examinationRecords: [{
      recordId: "direct_bp_1",
      sessionId: "real_session_01",
      action: "directly observed blood pressure examination",
      completionStatus: "completed",
      actualFindings: "Blood pressure 128/78 mmHg.",
      rubricCriterionId: "P04"
    }]
  });
  const evidence = evidenceFor(evaluationSession);
  const p05 = evidence.assessments.find(item => item.criterionId === "P05");
  p05.rating = "met";
  p05.feedbackClassification = "demonstrated_strength";
  p05.evidence = [{
    source: "examination_log",
    referenceId: "direct_bp_1",
    quote: "Blood pressure 128/78 mmHg."
  }];
  p05.explanation = "The model attempted to reuse explicitly mapped evidence.";

  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_examination_evidence_invalid"
  );
});

test("feedback classification must agree with the assessment rating", () => {
  const evaluationSession = session();
  const evidence = evidenceFor(evaluationSession);
  evidence.assessments[0].feedbackClassification = "observed_misconduct";
  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_feedback_classification_invalid"
  );
});

test("one deterministic validation correction retry can recover a valid batch", async () => {
  const evaluationSession = session();
  const valid = evidenceFor(evaluationSession);
  const invalid = structuredClone(valid);
  invalid.assessments[0].feedbackClassification = "observed_misconduct";
  let calls = 0;
  let metadata;
  const mockFetch = async (_url, options) => {
    calls++;
    if (calls === 2)
      assert.match(JSON.parse(options.body).contents[0].parts[0].text,
        /CORRECTION REQUIRED.*model_feedback_classification_invalid/s);
    const payload = calls === 1 ? invalid : valid;
    return new Response(JSON.stringify({
      candidates: [{ content: { parts: [{ text: JSON.stringify(payload) }] } }]
    }), { status: 200, headers: { "Content-Type": "application/json" } });
  };

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    fetchImplementation: mockFetch,
    batchSize: 34,
    onResponseMetadata: value => { metadata = value; }
  });
  assert.deepEqual(actual, valid);
  assert.equal(calls, 2);
  assert.equal(metadata.correctiveRetries, 1);
  assert.equal(metadata.totalAttempts, 2);
});

test("patient-only positive credit retries only the affected batch with a targeted correction", async () => {
  const evaluationSession = session({
    sessionId: "synthetic_live_failure_regression",
    transcriptCollectionStatus: "captured",
    examinationDataStatus: "captured",
    examinationSystemStatus: "partially_instrumented",
    conversationTranscript: [
      { turnId: "synthetic_student_1", speaker: "student", text: "Hello.", sequence: 1 },
      {
        turnId: "synthetic_patient_2",
        speaker: "patient",
        text: "I have chest tightness when walking uphill and it worries me.",
        sequence: 2
      },
      {
        turnId: "synthetic_student_3",
        speaker: "student",
        text: "How long has this been happening?",
        sequence: 3
      }
    ]
  });
  const callsByBatch = new Map();
  const validationRetries = [];
  let metadata;

  const actual = await callGemini({
    apiKey: "unit-test-key",
    model: "gemini-test-model",
    timeoutMs: 5000,
    ...references,
    session: evaluationSession,
    batchSize: 8,
    onValidationRetry: value => validationRetries.push(value),
    onResponseMetadata: value => { metadata = value; },
    fetchImplementation: async (_url, options) => {
      const requestBody = JSON.parse(options.body);
      const ids = requestBody.generationConfig.responseJsonSchema.properties
        .assessments.items.properties.criterionId.enum;
      const batchKey = ids.join(",");
      const batchCall = (callsByBatch.get(batchKey) || 0) + 1;
      callsByBatch.set(batchKey, batchCall);
      const payload = batchEvidenceFromRequest(requestBody, evaluationSession);

      if (ids.includes("H01")) {
        const h01 = payload.assessments.find(item => item.criterionId === "H01");
        const h03 = payload.assessments.find(item => item.criterionId === "H03");
        if (batchCall === 1) {
          h01.rating = "met";
          h01.feedbackClassification = "demonstrated_strength";
          h01.evidence = [{
            source: "transcript",
            referenceId: "synthetic_patient_2",
            quote: "chest tightness when walking uphill"
          }];
          h01.explanation = "The patient volunteered the presenting symptom.";
        } else if (batchCall === 2) {
          const correction = requestBody.contents[0].parts[0].text;
          assert.match(correction,
            /model_student_evidence_missing.*Criterion H01.*student-authored/s);
          assert.match(correction, /synthetic_patient_2/);
          assert.match(correction, /not_met.*insufficient_evidence/s);
          assert.doesNotMatch(
            correction.slice(correction.lastIndexOf("CORRECTION REQUIRED")),
            /chest tightness when walking uphill/);
          h01.rating = "not_met";
          h01.feedbackClassification = "omitted_requirement";
          h01.evidence = [];
          h01.explanation = "The student did not elicit the presenting symptom.";
          h03.rating = "met";
          h03.feedbackClassification = "demonstrated_strength";
          h03.evidence = [{
            source: "transcript",
            referenceId: "synthetic_patient_2",
            quote: "when walking uphill"
          }];
          h03.explanation = "The patient volunteered the exertional trigger.";
        } else {
          const correction = requestBody.contents[0].parts[0].text;
          assert.match(correction,
            /model_student_evidence_missing.*Criterion H01.*model_student_evidence_missing.*Criterion H03/s);
          h01.rating = "not_met";
          h01.feedbackClassification = "omitted_requirement";
          h01.evidence = [];
          h01.explanation = "The student did not elicit the presenting symptom.";
          h03.rating = "not_met";
          h03.feedbackClassification = "omitted_requirement";
          h03.evidence = [];
          h03.explanation = "The student did not elicit the exertional trigger.";
        }
      }

      return new Response(JSON.stringify({
        candidates: [{ content: { parts: [{ text: JSON.stringify(payload) }] } }]
      }), { status: 200, headers: { "Content-Type": "application/json" } });
    }
  });

  assert.equal(actual.assessments.find(item => item.criterionId === "H01").rating,
    "not_met");
  assert.equal(actual.assessments.find(item => item.criterionId === "H01").evidence.length, 0);
  assert.equal(actual.assessments.find(item => item.criterionId === "H03").rating,
    "not_met");
  assert.equal([...callsByBatch.values()].filter(count => count === 3).length, 1);
  assert.equal([...callsByBatch.values()].filter(count => count === 1).length, 4);
  assert.equal(validationRetries.length, 2);
  assert.equal(validationRetries[0].code, "model_student_evidence_missing");
  assert.equal(validationRetries[0].criterionId, "H01");
  assert.deepEqual(validationRetries[0].citationReferenceIds, ["synthetic_patient_2"]);
  assert.equal(validationRetries[1].criterionId, "H03");
  assert.equal(metadata.batchCount, 5);
  assert.equal(metadata.correctiveRetries, 2);
  assert.equal(metadata.totalAttempts, 7);
});

test("student-evidence validation diagnostics are safe and criterion-specific", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "synthetic_patient_only",
      speaker: "patient",
      text: "The discomfort happens on exertion.",
      sequence: 1
    }]
  });
  const evidence = evidenceFor(evaluationSession);
  const h01 = evidence.assessments.find(item => item.criterionId === "H01");
  h01.rating = "met";
  h01.feedbackClassification = "demonstrated_strength";
  h01.evidence = [{
    source: "transcript",
    referenceId: "synthetic_patient_only",
    quote: "discomfort happens on exertion"
  }];

  assert.throws(
    () => validateEvidenceEnvelope(evidence, references.rubric, evaluationSession),
    error => {
      assert.equal(error.code, "model_student_evidence_missing");
      const safe = toSafeErrorPayload(error).error;
      assert.equal(safe.criterionId, "H01");
      assert.equal(safe.rating, "met");
      assert.deepEqual(safe.citationReferenceIds, ["synthetic_patient_only"]);
      assert.doesNotMatch(JSON.stringify(safe), /discomfort happens on exertion/);
      return true;
    }
  );
});

test("a repeated invalid model batch is rejected after two bounded correction retries", async () => {
  const evaluationSession = session();
  const invalid = evidenceFor(evaluationSession);
  invalid.assessments[0].feedbackClassification = "observed_misconduct";
  let calls = 0;
  await assert.rejects(
    callGemini({
      apiKey: "unit-test-key",
      model: "gemini-test-model",
      timeoutMs: 5000,
      ...references,
      session: evaluationSession,
      fetchImplementation: async () => {
        calls++;
        return new Response(JSON.stringify({
          candidates: [{ content: { parts: [{ text: JSON.stringify(invalid) }] } }]
        }), { status: 200, headers: { "Content-Type": "application/json" } });
      },
      batchSize: 34
    }),
    error => error instanceof EvaluatorServiceError &&
      error.code === "model_feedback_classification_invalid"
  );
  assert.equal(calls, 3);
});

test("Gemini request carries captured turns without fabricated references", () => {
  const evaluationSession = session({
    transcriptCollectionStatus: "captured",
    conversationTranscript: [{
      turnId: "actual_student_1",
      speaker: "student",
      text: "When did the discomfort start?",
      sequence: 1
    }]
  });
  const request = buildGeminiRequest({
    ...references,
    session: evaluationSession,
    criterionIds: ["H02"],
    includeSafetyFlags: false
  });
  const task = JSON.parse(request.contents[0].parts[0].text.split("\n\n").at(-1));
  assert.equal(task.evaluationSession.conversationTranscript[0].turnId,
    "actual_student_1");
  assert.doesNotMatch(JSON.stringify(task), /fabricated_turn/);
});
