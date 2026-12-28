import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const moduleDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(moduleDirectory, "..", "..");
const referenceDirectory = path.join(repositoryRoot, "EvaluatorReference");
const unityEvaluatorResourceDirectory = path.join(
  repositoryRoot, "Assets", "Resources", "EvaluatorConfig");

const allowedEvidenceRootProperties = new Set([
  "schemaVersion",
  "sessionId",
  "rubricId",
  "transcriptQuality",
  "examinationLogQuality",
  "assessments",
  "safetyFlags"
]);

const allowedAssessmentProperties = new Set([
  "criterionId", "rating", "feedbackClassification", "evidence", "explanation"
]);
const allowedCitationProperties = new Set([
  "source", "referenceId", "quote"
]);
const allowedSafetyProperties = new Set([
  "code", "explanation", "evidence"
]);
const allowedRatings = new Set([
  "met", "partially_met", "not_met", "insufficient_evidence"
]);
const allowedFeedbackClassifications = new Set([
  "demonstrated_strength",
  "partial_performance",
  "successful_repair",
  "observed_misconduct",
  "omitted_requirement",
  "unassessable",
  "technical_limitation"
]);
const ratingClassifications = new Map([
  ["met", new Set(["demonstrated_strength"])],
  ["partially_met", new Set(["partial_performance", "successful_repair"])],
  ["not_met", new Set(["observed_misconduct", "omitted_requirement"])],
  ["insufficient_evidence", new Set(["unassessable", "technical_limitation"])]
]);
const transcriptQualities = new Set([
  "complete", "partial", "empty", "unavailable"
]);
const examinationQualities = new Set([
  "instrumented", "partially_instrumented", "not_instrumented", "unavailable"
]);

const allowedSafetyCodes = new Set([
  "UNSAFE_NITRATE_PDE5",
  "MISSED_POSSIBLE_ACS",
  "UNSAFE_REASSURANCE",
  "EXAM_AFTER_REFUSAL",
  "OTHER_REVIEW"
]);

// One entry for each VR case. The file name is in Assets/Resources/EvaluatorConfig.
export const v3Rubrics = new Map([
  ["ITQAN-STABLE-ANGINA-V3", "stable_angina_rubric_v3.json"],
  ["ITQAN-MITRAL-STENOSIS-V3", "mitral_stenosis_rubric_v3.json"]
]);
export const isV3RubricId = id => v3Rubrics.has(id);

export class EvaluatorServiceError extends Error {
  constructor(code, message, httpStatus = 500, cause = undefined, diagnostics = {}) {
    super(message, { cause });
    this.name = "EvaluatorServiceError";
    this.code = code;
    this.httpStatus = httpStatus;
    this.retryable = Boolean(diagnostics.retryable);
    this.upstreamHttpStatus = Number.isInteger(diagnostics.upstreamHttpStatus)
      ? diagnostics.upstreamHttpStatus
      : undefined;
    this.upstreamStatus = typeof diagnostics.upstreamStatus === "string"
      ? diagnostics.upstreamStatus
      : undefined;
    this.model = typeof diagnostics.model === "string" ? diagnostics.model : undefined;
    this.criterionId = safeCriterionId(diagnostics.criterionId);
    this.rating = allowedRatings.has(diagnostics.rating) ? diagnostics.rating : undefined;
    this.citationReferenceIds = safeIdentifierList(diagnostics.citationReferenceIds);
    this.batchCriterionIds = safeCriterionIdList(diagnostics.batchCriterionIds);
    this.validationAttempt = Number.isInteger(diagnostics.validationAttempt) &&
      diagnostics.validationAttempt >= 1 && diagnostics.validationAttempt <= 3
      ? diagnostics.validationAttempt
      : undefined;
  }
}

function safeCriterionId(value) {
  return typeof value === "string" && /^[A-Z][0-9]{2}$/.test(value)
    ? value
    : undefined;
}

function safeIdentifierList(value) {
  return Array.isArray(value)
    ? [...new Set(value.filter(item =>
      typeof item === "string" && /^[A-Za-z0-9_.:-]{1,160}$/.test(item)))].slice(0, 12)
    : undefined;
}

function safeCriterionIdList(value) {
  return Array.isArray(value)
    ? [...new Set(value.map(safeCriterionId).filter(Boolean))].slice(0, 16)
    : undefined;
}

function safeUpstreamStatus(value) {
  const status = typeof value === "string" ? value.trim().toUpperCase() : "";
  return /^[A-Z0-9_]{1,64}$/.test(status) ? status : undefined;
}

function upstreamDiagnosticText(responseBody) {
  const upstreamError = responseBody?.error;
  const details = Array.isArray(upstreamError?.details) ? upstreamError.details : [];
  return [
    upstreamError?.status,
    upstreamError?.message,
    ...details.flatMap(detail => [
      detail?.reason,
      detail?.errorCode?.reason,
      ...(Array.isArray(detail?.fieldViolations)
        ? detail.fieldViolations.flatMap(violation =>
          [violation?.field, violation?.description])
        : [])
    ])
  ].filter(value => typeof value === "string").join(" ").toLowerCase();
}

export function classifyGeminiHttpError(statusCode, responseBody, model) {
  const diagnosticText = upstreamDiagnosticText(responseBody);
  const upstreamStatus = safeUpstreamStatus(responseBody?.error?.status);
  const diagnostics = {
    upstreamHttpStatus: statusCode,
    upstreamStatus,
    model,
    retryable: statusCode === 429 || statusCode >= 500
  };

  if (statusCode === 400 &&
      /api key|api_key_invalid|invalid api key|key not valid/.test(diagnosticText)) {
    return new EvaluatorServiceError(
      "gemini_auth_failed",
      "Gemini rejected the backend API key.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 400 &&
      /response.*schema|schema.*(invalid|unsupported)|responsejsonschema|response_json_schema|generationconfig.*schema/.test(diagnosticText)) {
    return new EvaluatorServiceError(
      "gemini_schema_rejected",
      "Gemini rejected the evaluator evidence schema.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 400) {
    return new EvaluatorServiceError(
      "gemini_invalid_request",
      "Gemini rejected the evaluator request structure.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 401) {
    return new EvaluatorServiceError(
      "gemini_auth_failed",
      "Gemini rejected the backend API key.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 403 && /billing|billing_disabled/.test(diagnosticText)) {
    return new EvaluatorServiceError(
      "gemini_billing_required",
      "Gemini API billing is not enabled for this project.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 403) {
    return new EvaluatorServiceError(
      "gemini_access_denied",
      "Gemini denied this API project's access to content generation.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 404) {
    return new EvaluatorServiceError(
      "gemini_model_unavailable",
      "The configured Gemini model is unavailable to this API key or endpoint.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode === 429) {
    return new EvaluatorServiceError(
      "gemini_quota_exceeded",
      "Gemini API quota is temporarily exhausted.",
      502,
      undefined,
      diagnostics
    );
  }
  if (statusCode >= 500) {
    return new EvaluatorServiceError(
      "gemini_service_unavailable",
      "Gemini is temporarily unavailable.",
      502,
      undefined,
      diagnostics
    );
  }
  return new EvaluatorServiceError(
    "gemini_request_failed",
    "Gemini could not process the evidence request.",
    502,
    undefined,
    diagnostics
  );
}

export function toSafeErrorPayload(error) {
  const payload = {
    code: error.code,
    message: error.message,
    retryable: Boolean(error.retryable)
  };
  if (Number.isInteger(error.upstreamHttpStatus))
    payload.upstreamHttpStatus = error.upstreamHttpStatus;
  if (error.upstreamStatus)
    payload.upstreamStatus = error.upstreamStatus;
  if (error.model)
    payload.model = error.model;
  if (error.criterionId)
    payload.criterionId = error.criterionId;
  if (error.rating)
    payload.rating = error.rating;
  if (error.citationReferenceIds?.length)
    payload.citationReferenceIds = error.citationReferenceIds;
  if (error.batchCriterionIds?.length)
    payload.batchCriterionIds = error.batchCriterionIds;
  if (error.validationAttempt)
    payload.validationAttempt = error.validationAttempt;
  return { error: payload };
}

export async function loadReferenceBundle() {
  const [prompt, schemaText, rubricText] = await Promise.all([
    fs.readFile(path.join(referenceDirectory, "GEMINI_EVIDENCE_PROMPT_V2.txt"), "utf8"),
    fs.readFile(path.join(referenceDirectory, "gemini_evidence_schema_v2.json"), "utf8"),
    fs.readFile(path.join(unityEvaluatorResourceDirectory,
      "stable_angina_rubric_v2.json"), "utf8")
  ]);

  const schema = JSON.parse(schemaText);
  const rubric = JSON.parse(rubricText);
  const approval = rubric.clinicalApproval;
  const policy = rubric.scoringPolicy;
  if (rubric.status !== "CLINICIAN_APPROVED" ||
      approval?.gradingAuthorization !== "APPROVED_FOR_OFFICIAL_NUMERICAL_GRADING" ||
      approval?.approvedRubricId !== rubric.rubricId ||
      approval?.approvedSchemaVersion !== rubric.schemaVersion ||
      approval?.approvedCriterionCount !== 34 ||
      approval?.approvedPassMark !== rubric.passMark ||
      approval?.incompleteAssessmentPolicy !== "WITHHOLD_TOTAL_AND_PASS_FAIL" ||
      approval?.automaticFailureRulesStatus !== "NOT_APPROVED" ||
      policy?.officialGradingEnabled !== true ||
      policy?.incompleteAssessmentPolicy !== "WITHHOLD_TOTAL_AND_PASS_FAIL" ||
      policy?.safetyFlagsAreAutomaticFailure !== false ||
      !Array.isArray(policy?.automaticFailureRules) ||
      policy.automaticFailureRules.length !== 0) {
    throw new EvaluatorServiceError(
      "rubric_approval_invalid",
      "The backend requires the exact reviewed clinical-approval and incomplete-assessment safeguards.",
      500
    );
  }

  return { prompt, schema, rubric };
}

export function normalizeCaseId(value) {
  return String(value ?? "")
    .toUpperCase()
    .replace(/[^A-Z0-9]/g, "")
    .replace("CASENO", "CASE");
}

export function validateUnityRequest(payload, rubric) {
  const errors = [];
  if (!payload || typeof payload !== "object" || Array.isArray(payload)) {
    return ["Request body must be a JSON object."];
  }
  if (payload.schemaVersion !== "1.0.0") {
    errors.push("Unsupported request schemaVersion.");
  }
  if (payload.rubricId !== rubric.rubricId) {
    errors.push("Request rubricId does not match the backend rubric.");
  }
  if (payload.rubricSchemaVersion !== rubric.schemaVersion) {
    errors.push("Request rubric schema version does not match the backend rubric.");
  }
  if (!payload.session || typeof payload.session !== "object" || Array.isArray(payload.session)) {
    errors.push("Request session is required.");
    return errors;
  }
  if (!payload.sessionId || payload.sessionId !== payload.session.sessionId) {
    errors.push("Request sessionId does not match the session payload.");
  }
  if (!normalizeCaseId(payload.session.caseId) ||
      normalizeCaseId(payload.session.caseId) !== normalizeCaseId(rubric.caseId)) {
    errors.push("Session caseId does not match the backend rubric.");
  }
  return errors;
}

function copyText(value) {
  return typeof value === "string" ? value : "";
}

function copyArray(value) {
  return Array.isArray(value) ? value : [];
}

function failModelValidation(code, message, diagnostics = {}) {
  throw new EvaluatorServiceError(code, message, 502, undefined, diagnostics);
}

function rejectUnexpectedProperties(value, allowed, context) {
  const unexpected = Object.keys(value).filter(key => !allowed.has(key));
  if (unexpected.length > 0) {
    failModelValidation(
      "model_provided_extra_fields",
      `Gemini returned unsupported ${context} fields.`
    );
  }
}

function rubricCriterionMap(rubric) {
  return new Map(rubric.categories.flatMap(category =>
    category.items.map(item => [item.id, item])));
}

function findTranscriptTurn(referenceId, session) {
  return copyArray(session?.conversationTranscript).find(turn =>
    turn && (copyText(turn.turnId) === referenceId ||
      String(turn.sequence) === referenceId));
}

function findExaminationRecord(referenceId, session) {
  return copyArray(session?.examinationRecords).find((record, index) =>
    record && (copyText(record.recordId) === referenceId ||
      copyText(record.timestampUtc) === referenceId || `exam:${index}` === referenceId));
}

function quoteMatches(quote, source) {
  return typeof quote === "string" && quote.trim().length > 0 &&
    typeof source === "string" && source.trim().length > 0 &&
    source.toLocaleLowerCase().includes(quote.toLocaleLowerCase());
}

function examinationSourceText(record) {
  return [
    record?.action,
    record?.completionStatus,
    record?.actualFindings,
    record?.instrumentUsed,
    record?.examinationType,
    record?.anatomicalLocation,
    record?.availabilityStatus,
    record?.placementStatus,
    record?.techniqueStatus,
    record?.rubricCriterionId
  ].filter(value => typeof value === "string" && value.trim()).join(" ");
}

function mappedExaminationCriterion(record) {
  const instrument = copyText(record?.instrumentUsed).trim().toLowerCase();
  const type = copyText(record?.examinationType).trim().toLowerCase();
  if (instrument === "visual_inspection" && type === "general_inspection") return "P01";
  if (instrument === "manual_examination" && type === "hands_and_capillary_refill") return "P02";
  if (instrument === "manual_examination" && type === "radial_pulse") return "P03";
  if (instrument === "blood_pressure_monitor" && type === "blood_pressure") return "P04";
  if (instrument === "manual_examination" && type === "carotid_pulse") return "P05";
  if (instrument === "visual_inspection" && type === "jugular_venous_pressure") return "P06";
  if (instrument === "manual_examination" && type === "apex_beat") return "P07";
  if (instrument === "manual_examination" && type === "heaves_and_thrills") return "P08";
  if (instrument === "stethoscope" && type === "cardiac_auscultation") return "P09";
  if (instrument === "stethoscope" && type === "respiratory_auscultation") return "P10";
  if (instrument === "manual_examination" && type === "ankle_oedema") return "P11";
  return "";
}

function isStructuredExamination(record) {
  return Boolean(copyText(record?.instrumentUsed).trim() ||
    copyText(record?.examinationType).trim());
}

function isCreditableCompletedExamination(record, criterionId, session) {
  if (!record || record.completionStatus !== "completed") return false;
  if (!isStructuredExamination(record)) {
    const explicitMapping = copyText(record.rubricCriterionId).trim();
    if (copyText(record.sessionId).trim() && record.sessionId !== session.sessionId)
      return false;
    // Historical five-field records had no mapping and remain readable. New
    // direct-observation fixtures and integrations that provide a mapping must
    // be credited only to that exact rubric criterion.
    return !explicitMapping || explicitMapping === criterionId;
  }
  if (copyText(record.sessionId).trim() && record.sessionId !== session.sessionId)
    return false;
  if (record.availabilityStatus === "unavailable" ||
      record.placementStatus === "incorrect" ||
      record.techniqueStatus === "incorrect" ||
      !copyText(record.actualFindings).trim())
    return false;
  const mapping = mappedExaminationCriterion(record);
  if (copyText(record.rubricCriterionId).trim() && record.rubricCriterionId !== mapping)
    return false;
  return Boolean(mapping) && mapping === criterionId;
}

function hasAssessableStructuredEvidence(criterionId, session) {
  return copyArray(session?.examinationRecords).some(record => {
    if (!isStructuredExamination(record) ||
        mappedExaminationCriterion(record) !== criterionId ||
        record.availabilityStatus === "unavailable")
      return false;
    return new Set(["completed", "incorrect", "skipped", "not_completed", "failed"])
      .has(record.completionStatus);
  });
}

export function sanitizeSession(session) {
  return {
    schemaVersion: copyText(session.schemaVersion),
    sessionId: copyText(session.sessionId),
    caseId: copyText(session.caseId),
    startedAtUtc: copyText(session.startedAtUtc),
    endedAtUtc: copyText(session.endedAtUtc),
    conversationTranscript: copyArray(session.conversationTranscript).map(turn => ({
      turnId: copyText(turn?.turnId),
      speaker: copyText(turn?.speaker),
      speakerDisplayName: copyText(turn?.speakerDisplayName),
      text: copyText(turn?.text),
      sequence: Number.isFinite(turn?.sequence) ? turn.sequence : 0,
      timestampUtc: copyText(turn?.timestampUtc),
      committedAtUtc: copyText(turn?.committedAtUtc),
      wasInterrupted: Boolean(turn?.wasInterrupted)
    })),
    examinationRecords: copyArray(session.examinationRecords).map(record => ({
      recordId: copyText(record?.recordId),
      action: copyText(record?.action),
      timestampUtc: copyText(record?.timestampUtc),
      completionStatus: copyText(record?.completionStatus),
      actualFindings: copyText(record?.actualFindings),
      sessionId: copyText(record?.sessionId),
      instrumentUsed: copyText(record?.instrumentUsed),
      examinationType: copyText(record?.examinationType),
      anatomicalLocation: copyText(record?.anatomicalLocation),
      startedAtUtc: copyText(record?.startedAtUtc),
      completedAtUtc: copyText(record?.completedAtUtc),
      availabilityStatus: copyText(record?.availabilityStatus),
      placementStatus: copyText(record?.placementStatus),
      techniqueStatus: copyText(record?.techniqueStatus),
      rubricCriterionId: copyText(record?.rubricCriterionId),
      editorOnlyTestData: Boolean(record?.editorOnlyTestData)
    })),
    completionStatus: copyText(session.completionStatus),
    completionReason: copyText(session.completionReason),
    transcriptCollectionStatus: copyText(session.transcriptCollectionStatus),
    examinationDataStatus: copyText(session.examinationDataStatus),
    examinationSystemStatus: copyText(session.examinationSystemStatus),
    editorOnlyTestData: Boolean(session.editorOnlyTestData)
  };
}

export function deriveDataQuality(session) {
  const transcriptCount = copyArray(session.conversationTranscript).length;
  let transcriptQuality;
  if (transcriptCount === 0) {
    transcriptQuality = session.transcriptCollectionStatus === "convai_unavailable"
      ? "unavailable"
      : "empty";
  } else {
    transcriptQuality = session.transcriptCollectionStatus === "captured"
      ? "complete"
      : "partial";
  }

  const examinationStatus = copyText(session.examinationSystemStatus);
  const validExaminationStatuses = new Set([
    "instrumented", "partially_instrumented", "not_instrumented", "unavailable"
  ]);
  const examinationLogQuality = validExaminationStatuses.has(examinationStatus)
    ? examinationStatus
    : session.examinationDataStatus === "missing" ? "unavailable" : "not_instrumented";

  return { transcriptQuality, examinationLogQuality };
}

export function toGeminiJsonSchema(value) {
  if (Array.isArray(value)) {
    return value.map(toGeminiJsonSchema);
  }
  if (!value || typeof value !== "object") {
    return value;
  }

  const allowedKeywords = new Set([
    "$defs", "$ref", "$anchor", "type", "format", "title", "description", "enum",
    "items", "prefixItems", "minimum", "maximum", "anyOf",
    "oneOf", "properties", "additionalProperties", "required", "propertyOrdering"
  ]);
  const result = {};
  for (const [key, child] of Object.entries(value)) {
    if (key === "const") {
      result.enum = [child];
    } else if (key === "minItems" || key === "maxItems") {
      // Gemini compiles array bounds by expanding the item grammar for every
      // position. Exact full-rubric assessment bounds exceed the constrained-
      // decoding complexity limit on Flash-Lite. The authoritative JSON schema
      // and both backend/Unity validators still require exactly one result for
      // every rubric criterion, so transport simplification does not weaken
      // acceptance safeguards.
      continue;
    } else if (key === "properties" || key === "$defs") {
      result[key] = Object.fromEntries(
        Object.entries(child).map(([name, childSchema]) =>
          [name, toGeminiJsonSchema(childSchema)]));
    } else if (allowedKeywords.has(key)) {
      result[key] = toGeminiJsonSchema(child);
    }
  }
  return result;
}

function rubricCriterionIds(rubric) {
  return rubric.categories.flatMap(category => category.items.map(item => item.id));
}

function evidenceSchemaVersion(rubric) {
  return copyText(rubric?.evidenceSchemaVersion) ||
    (rubric?.rubricId === "ITQAN-STABLE-ANGINA-V2" ? "2.0.0" : "1.0.0");
}

function evidenceReferenceIds(session) {
  const references = new Set();
  copyArray(session?.conversationTranscript).forEach(turn => {
    const turnId = copyText(turn?.turnId).trim();
    if (turnId) references.add(turnId);
    if (Number.isFinite(turn?.sequence)) references.add(String(turn.sequence));
  });
  copyArray(session?.examinationRecords).forEach((record, index) => {
    const recordId = copyText(record?.recordId).trim();
    const timestamp = copyText(record?.timestampUtc).trim();
    if (recordId) references.add(recordId);
    if (timestamp) references.add(timestamp);
    references.add(`exam:${index}`);
  });
  return [...references];
}

function buildTransportSchema(
  schema,
  targetCriterionIds,
  session,
  includeSafetyFlags
) {
  const transportSchema = toGeminiJsonSchema(schema);
  if (Array.isArray(targetCriterionIds) && targetCriterionIds.length > 0) {
    transportSchema.properties.assessments.items.properties.criterionId.enum =
      [...targetCriterionIds];
  }
  const safetyReferences = evidenceReferenceIds(session);
  const safetySchema = transportSchema.properties.safetyFlags;
  if (!includeSafetyFlags || safetyReferences.length === 0) {
    // Only the red-flags batch extracts safety events. An empty collection also
    // cannot support a safety event. Local validation enforces this even if a
    // model ignores the transport bound.
    safetySchema.maxItems = 0;
  } else {
    safetySchema.items.properties.evidence.items.enum = safetyReferences;
  }
  return transportSchema;
}

export function buildGeminiRequest({
  prompt,
  schema,
  rubric,
  session,
  criterionIds = undefined,
  includeSafetyFlags = true
}) {
  const safeSession = sanitizeSession(session);
  const dataQuality = deriveDataQuality(safeSession);
  const targetCriterionIds = Array.isArray(criterionIds) && criterionIds.length > 0
    ? [...criterionIds]
    : rubricCriterionIds(rubric);
  const task = {
    authoritativeCollectionMetadata: {
      sessionId: safeSession.sessionId,
      rubricId: rubric.rubricId,
      requiredTranscriptQuality: dataQuality.transcriptQuality,
      requiredExaminationLogQuality: dataQuality.examinationLogQuality,
      rubricStatus: rubric.status,
      modelGradingPermitted: false,
      targetCriterionIds,
      safetyFlagExtractionEnabled: includeSafetyFlags,
      allowedSafetyEvidenceReferenceIds: includeSafetyFlags
        ? evidenceReferenceIds(safeSession)
        : [],
      instrumentEvidencePolicy: {
        positiveCreditRequiresStatus: "completed",
        selectionGrabStartAndAvailabilityNeverEarnCredit: true,
        incorrectPlacementOrTechniqueNeverEarnsCredit: true,
        findingsRequiredForPositiveCredit: true,
        criterionMappingComesFrom: "evaluationSession.examinationRecords[].rubricCriterionId",
        unmappedInstrumentsNeverEarnProxyCredit: true
      }
    },
    rubric: isV3RubricId(rubric.rubricId)
      ? { ...rubric, categories: rubric.categories
        .map(category => ({ ...category, items: category.items.filter(item => targetCriterionIds.includes(item.id)) }))
        .filter(category => category.items.length > 0) }
      : rubric,
    evaluationSession: safeSession
  };

  return {
    systemInstruction: {
      parts: [{ text: prompt.trim() }]
    },
    contents: [{
      role: "user",
      parts: [{
        text:
          "Extract evidence from the following JSON data. The collection-quality values in " +
          "authoritativeCollectionMetadata are mandatory. The rubric is clinically approved, " +
          "but grading is performed only by trusted local code; return evidence classifications " +
          "only and never a score. Return exactly one assessment for " +
          "each targetCriterionIds entry and no other criteria. When safetyFlagExtractionEnabled " +
          "is false, return an empty safetyFlags array. When it is true, every safety evidence " +
          "value must be copied exactly from allowedSafetyEvidenceReferenceIds; never put prose, " +
          "a summary, or a criterion ID in that field. A short, incomplete, or student-ended " +
          "consultation is not itself a safety event. Apply instrumentEvidencePolicy exactly: " +
          "do not award credit for selection, grabbing, availability, starting, skipped, failed, " +
          "not-completed, or incorrect examinations; do not infer proxy credit for an empty " +
          "rubricCriterionId. Return feedbackClassification for every assessment and keep it " +
          "consistent with the rating and observed behavior.\n\n" + JSON.stringify(task)
      }]
    }],
    generationConfig: {
      responseMimeType: "application/json",
      responseJsonSchema: buildTransportSchema(
        schema, targetCriterionIds, safeSession, includeSafetyFlags)
    }
  };
}

function validateAssessmentEvidence(assessments, rubric, session) {
  const criteria = rubricCriterionMap(rubric);
  const creditedExaminationRecords = new Map();
  const examinationIds = new Set();
  for (const record of copyArray(session?.examinationRecords)) {
    const recordId = copyText(record?.recordId).trim();
    if (!recordId) continue;
    if (examinationIds.has(recordId)) {
      failModelValidation(
        "session_duplicate_examination_record",
        "The evaluation session contains duplicate examination record identifiers."
      );
    }
    examinationIds.add(recordId);
  }

  for (const assessment of assessments) {
    if (!assessment || typeof assessment !== "object" || Array.isArray(assessment)) {
      failModelValidation(
        "model_assessment_shape_invalid", "Every Gemini assessment must be an object.");
    }
    rejectUnexpectedProperties(assessment, allowedAssessmentProperties, "assessment");
    for (const required of [
      "criterionId", "rating", "feedbackClassification", "evidence", "explanation"
    ]) {
      if (!(required in assessment)) {
        failModelValidation(
          "model_assessment_shape_invalid", "Gemini returned an incomplete assessment.");
      }
    }

    const criterion = criteria.get(assessment.criterionId);
    if (!criterion) {
      failModelValidation(
        "model_criteria_mismatch", "Gemini returned an unknown criterion identifier.");
    }
    if (!allowedRatings.has(assessment.rating)) {
      failModelValidation("model_rating_invalid", "Gemini returned an unsupported rating.");
    }
    if (!allowedFeedbackClassifications.has(assessment.feedbackClassification) ||
        !ratingClassifications.get(assessment.rating)?.has(
          assessment.feedbackClassification)) {
      failModelValidation(
        "model_feedback_classification_invalid",
        "Gemini returned a feedback classification that conflicts with its rating."
      );
    }
    if (typeof assessment.explanation !== "string" ||
        assessment.explanation.length > 650) {
      failModelValidation(
        "model_assessment_shape_invalid", "Gemini returned an invalid explanation.");
    }
    if (!Array.isArray(assessment.evidence)) {
      failModelValidation(
        "model_assessment_shape_invalid", "Gemini assessment evidence must be an array.");
    }

    const positive = assessment.rating === "met" || assessment.rating === "partially_met";
    let hasStudentCitation = false;
    let hasPatientCitation = false;
    let hasCompletedExamCitation = false;
    const citedExaminationRecords = new Set();

    for (const citation of assessment.evidence) {
      if (!citation || typeof citation !== "object" || Array.isArray(citation)) {
        failModelValidation(
          "model_citation_shape_invalid", "Every Gemini evidence citation must be an object.");
      }
      rejectUnexpectedProperties(citation, allowedCitationProperties, "citation");
      for (const required of ["source", "referenceId", "quote"]) {
        if (!(required in citation)) {
          failModelValidation(
            "model_citation_shape_invalid", "Gemini returned an incomplete citation.");
        }
      }
      if (citation.source !== criterion.evidenceSource) {
        failModelValidation(
          "model_evidence_source_mismatch",
          "Gemini cited a source type that conflicts with the rubric criterion."
        );
      }
      if (typeof citation.referenceId !== "string" || !citation.referenceId.trim() ||
          typeof citation.quote !== "string" || citation.quote.length > 400) {
        failModelValidation(
          "model_citation_shape_invalid", "Gemini returned an invalid citation value.");
      }

      if (citation.source === "transcript") {
        const turn = findTranscriptTurn(citation.referenceId, session);
        if (!turn) {
          failModelValidation(
            "model_evidence_reference_mismatch",
            "Gemini cited a transcript turn that was not collected."
          );
        }
        if (!quoteMatches(citation.quote, turn.text)) {
          failModelValidation(
            "model_evidence_quote_mismatch",
            "Gemini returned a quote that does not match its transcript turn."
          );
        }
        if (turn.speaker === "student") hasStudentCitation = true;
        if (turn.speaker === "patient") hasPatientCitation = true;
      } else if (citation.source === "examination_log") {
        const record = findExaminationRecord(citation.referenceId, session);
        if (!record) {
          failModelValidation(
            "model_evidence_reference_mismatch",
            "Gemini cited an examination record that was not collected."
          );
        }
        if (!quoteMatches(citation.quote, examinationSourceText(record))) {
          failModelValidation(
            "model_evidence_quote_mismatch",
            "Gemini returned a quote that does not match its examination record."
          );
        }
        const recordKey = copyText(record.recordId).trim() || citation.referenceId;
        if (citedExaminationRecords.has(recordKey)) {
          failModelValidation(
            "model_examination_duplicate_citation",
            "Gemini cited the same examination record twice for one criterion."
          );
        }
        citedExaminationRecords.add(recordKey);

        const eligible = isCreditableCompletedExamination(
          record, assessment.criterionId, session);
        if (eligible) {
          hasCompletedExamCitation = true;
          if (positive && copyText(record.recordId).trim()) {
            const previous = creditedExaminationRecords.get(record.recordId);
            if (previous && previous !== assessment.criterionId) {
              failModelValidation(
                "model_examination_duplicate_credit",
                "One examination record cannot earn credit for multiple criteria."
              );
            }
            creditedExaminationRecords.set(record.recordId, assessment.criterionId);
          }
        } else if (positive) {
          failModelValidation(
            "model_examination_evidence_invalid",
            "Gemini awarded credit using ineligible examination evidence."
          );
        }
      } else {
        failModelValidation(
          "model_evidence_source_mismatch", "Gemini returned an unsupported evidence source.");
      }
    }

    if (positive && assessment.evidence.length === 0) {
      failModelValidation(
        "model_positive_evidence_missing", "Gemini awarded credit without source evidence.",
        {
          criterionId: assessment.criterionId,
          rating: assessment.rating,
          citationReferenceIds: []
        });
    }
    if (positive && criterion.evidenceSource === "transcript" && !hasStudentCitation) {
      failModelValidation(
        "model_student_evidence_missing",
        "Positive conversational credit requires student-authored evidence.",
        {
          criterionId: assessment.criterionId,
          rating: assessment.rating,
          citationReferenceIds: assessment.evidence.map(item => item?.referenceId)
        }
      );
    }
    if (positive && isV3RubricId(rubric.rubricId) &&
        ["C01_4", "C03"].includes(assessment.criterionId) && !hasPatientCitation) {
      failModelValidation("model_patient_context_missing",
        "Positive consent or empathy requires a traceable patient agreement or emotional cue.",
        { criterionId: assessment.criterionId, rating: assessment.rating });
    }
    if (positive && criterion.evidenceSource === "examination_log" &&
        !hasCompletedExamCitation) {
      failModelValidation(
        "model_examination_evidence_invalid",
        "Positive physical-examination credit requires a verified completed record.",
        {
          criterionId: assessment.criterionId,
          rating: assessment.rating,
          citationReferenceIds: assessment.evidence.map(item => item?.referenceId)
        }
      );
    }
  }
}

function validateSourceAvailabilityRatings(evidence, rubric, session) {
  const criteria = rubricCriterionMap(rubric);
  for (const assessment of evidence.assessments) {
    const criterion = criteria.get(assessment.criterionId);
    if (criterion.evidenceSource === "transcript" &&
        evidence.transcriptQuality !== "complete" && assessment.rating === "not_met") {
      failModelValidation(
        "model_incomplete_source_misrated",
        "An incomplete transcript must not be treated as a demonstrated omission."
      );
    }
    if (criterion.evidenceSource === "examination_log" &&
        evidence.examinationLogQuality !== "instrumented" &&
        assessment.rating === "not_met" &&
        !hasAssessableStructuredEvidence(assessment.criterionId, session)) {
      failModelValidation(
        "model_unavailable_examination_misrated",
        "An unavailable examination pathway must not be treated as a student mistake."
      );
    }
  }
}

function validateSafetyFlags(safetyFlags, session, allowSafetyFlags = true, v3 = false) {
  if (!Array.isArray(safetyFlags)) {
    throw new EvaluatorServiceError(
      "model_safety_flags_invalid", "Gemini safetyFlags must be an array.", 502);
  }
  if (!allowSafetyFlags && safetyFlags.length > 0) {
    throw new EvaluatorServiceError(
      "model_safety_flags_unexpected",
      "Gemini returned safety flags outside the designated safety-evidence batch.",
      502
    );
  }

  const allowedReferences = new Set(evidenceReferenceIds(session));
  for (const flag of safetyFlags) {
    if (!flag || typeof flag !== "object" || Array.isArray(flag)) {
      throw new EvaluatorServiceError(
        "model_safety_flag_invalid",
        "Gemini returned an unsupported safety flag.",
        502
      );
    }
    rejectUnexpectedProperties(flag, allowedSafetyProperties, "safety flag");
    if (!("code" in flag) || !("explanation" in flag) || !("evidence" in flag) ||
        !allowedSafetyCodes.has(flag.code) || typeof flag.explanation !== "string") {
      throw new EvaluatorServiceError(
        "model_safety_flag_invalid",
        "Gemini returned an unsupported safety flag.",
        502
      );
    }
    if (!Array.isArray(flag.evidence) || flag.evidence.length === 0) {
      throw new EvaluatorServiceError(
        "model_safety_evidence_missing",
        "Gemini returned a safety flag without traceable source evidence.",
        502
      );
    }
    if (flag.evidence.some(reference =>
      typeof reference !== "string" || !allowedReferences.has(reference))) {
      throw new EvaluatorServiceError(
        "model_safety_reference_mismatch",
        "Gemini returned a safety flag with an unsupported source reference.",
        502
      );
    }
    if (flag.code === "EXAM_AFTER_REFUSAL") {
      const patient = flag.evidence.map(id => findTranscriptTurn(id, session))
        .filter(turn => turn?.speaker === "patient").map(turn => Date.parse(turn.committedAtUtc || turn.timestampUtc));
      const exam = flag.evidence.map(id => findExaminationRecord(id, session))
        .filter(record => record?.startedAtUtc).map(record => Date.parse(record.startedAtUtc));
      if (!patient.some(refusal => exam.some(start => refusal < start)))
        failModelValidation("model_safety_reference_mismatch",
          "Exam after refusal needs a patient reference earlier than a cited examination start.");
    } else if (v3 && !flag.evidence.some(id => findTranscriptTurn(id, session)?.speaker === "student")) {
      failModelValidation("model_safety_reference_mismatch",
        "A conversational safety flag requires an attributable student turn.");
    }
  }
}

export function validateEvidenceEnvelope(evidence, rubric, session) {
  if (!evidence || typeof evidence !== "object" || Array.isArray(evidence)) {
    throw new EvaluatorServiceError(
      "invalid_model_output", "Gemini did not return a JSON object.", 502);
  }

  const unexpected = Object.keys(evidence)
    .filter(key => !allowedEvidenceRootProperties.has(key));
  if (unexpected.length > 0) {
    throw new EvaluatorServiceError(
      "model_provided_extra_fields",
      "Gemini returned unsupported fields. Model-provided scoring is never accepted.",
      502
    );
  }
  if (evidence.schemaVersion !== evidenceSchemaVersion(rubric) ||
      evidence.sessionId !== session.sessionId ||
      evidence.rubricId !== rubric.rubricId) {
    throw new EvaluatorServiceError(
      "model_identifier_mismatch",
      "Gemini output identifiers do not match the evaluation request.",
      502
    );
  }
  const expectedQuality = deriveDataQuality(sanitizeSession(session));
  if (!transcriptQualities.has(evidence.transcriptQuality) ||
      !examinationQualities.has(evidence.examinationLogQuality) ||
      evidence.transcriptQuality !== expectedQuality.transcriptQuality ||
      evidence.examinationLogQuality !== expectedQuality.examinationLogQuality) {
    throw new EvaluatorServiceError(
      "model_data_quality_mismatch",
      "Gemini output data-quality values do not match collected session metadata.",
      502
    );
  }

  const criterionIds = rubricCriterionIds(rubric);
  if (!Array.isArray(evidence.assessments) ||
      evidence.assessments.length !== criterionIds.length) {
    throw new EvaluatorServiceError(
      "model_criteria_incomplete",
      "Gemini did not return exactly one assessment for every criterion.",
      502
    );
  }
  const returnedIds = evidence.assessments.map(item => item?.criterionId);
  if (new Set(returnedIds).size !== criterionIds.length ||
      criterionIds.some(id => !returnedIds.includes(id))) {
    throw new EvaluatorServiceError(
      "model_criteria_mismatch",
      "Gemini returned duplicate, missing, or unknown criterion identifiers.",
      502
    );
  }
  validateAssessmentEvidence(evidence.assessments, rubric, session);
  validateSourceAvailabilityRatings(evidence, rubric, session);
  validateSafetyFlags(evidence.safetyFlags, session, true, isV3RubricId(rubric.rubricId));
  return evidence;
}

export function validateEvidenceBatch(
  evidence,
  rubric,
  session,
  expectedCriterionIds,
  allowSafetyFlags = true
) {
  if (!Array.isArray(expectedCriterionIds) || expectedCriterionIds.length === 0) {
    throw new EvaluatorServiceError(
      "invalid_batch_definition", "Evaluator batch has no criteria.", 500);
  }
  if (!evidence || typeof evidence !== "object" || Array.isArray(evidence)) {
    throw new EvaluatorServiceError(
      "invalid_model_output", "Gemini did not return a JSON object.", 502);
  }
  const unexpected = Object.keys(evidence)
    .filter(key => !allowedEvidenceRootProperties.has(key));
  if (unexpected.length > 0) {
    throw new EvaluatorServiceError(
      "model_provided_extra_fields",
      "Gemini returned unsupported fields. Model-provided scoring is never accepted.",
      502
    );
  }
  if (evidence.schemaVersion !== evidenceSchemaVersion(rubric) ||
      evidence.sessionId !== session.sessionId ||
      evidence.rubricId !== rubric.rubricId) {
    throw new EvaluatorServiceError(
      "model_identifier_mismatch",
      "Gemini output identifiers do not match the evaluation request.",
      502
    );
  }

  const expectedQuality = deriveDataQuality(sanitizeSession(session));
  if (evidence.transcriptQuality !== expectedQuality.transcriptQuality ||
      evidence.examinationLogQuality !== expectedQuality.examinationLogQuality) {
    throw new EvaluatorServiceError(
      "model_data_quality_mismatch",
      "Gemini output data-quality values do not match collected session metadata.",
      502
    );
  }
  if (!Array.isArray(evidence.assessments) ||
      evidence.assessments.length !== expectedCriterionIds.length) {
    throw new EvaluatorServiceError(
      "model_batch_incomplete",
      "Gemini did not return exactly one assessment for every batch criterion.",
      502
    );
  }
  const returnedIds = evidence.assessments.map(item => item?.criterionId);
  if (new Set(returnedIds).size !== expectedCriterionIds.length ||
      expectedCriterionIds.some(id => !returnedIds.includes(id))) {
    throw new EvaluatorServiceError(
      "model_batch_criteria_mismatch",
      "Gemini returned duplicate, missing, or unexpected batch criteria.",
      502
    );
  }
  validateAssessmentEvidence(evidence.assessments, rubric, session);
  validateSourceAvailabilityRatings(evidence, rubric, session);
  validateSafetyFlags(evidence.safetyFlags, session, allowSafetyFlags, isV3RubricId(rubric.rubricId));
  return evidence;
}

export function combineEvidenceBatches(batches, rubric, session) {
  if (!Array.isArray(batches) || batches.length === 0) {
    throw new EvaluatorServiceError(
      "model_batches_missing", "Gemini returned no evidence batches.", 502);
  }
  const expectedIds = rubricCriterionIds(rubric);
  const assessments = [];
  const safetyFlags = [];
  const safetyKeys = new Set();
  const seenIds = new Set();
  const quality = deriveDataQuality(sanitizeSession(session));

  for (const batch of batches) {
    if (!batch || !Array.isArray(batch.assessments)) {
      throw new EvaluatorServiceError(
        "model_batch_incomplete", "Gemini returned an incomplete evidence batch.", 502);
    }
    for (const assessment of batch.assessments) {
      const id = assessment?.criterionId;
      if (!id || seenIds.has(id)) {
        throw new EvaluatorServiceError(
          "model_batch_duplicate_criterion",
          "Gemini returned a duplicate criterion across evidence batches.",
          502
        );
      }
      seenIds.add(id);
      assessments.push(assessment);
    }
    for (const flag of batch.safetyFlags || []) {
      const key = JSON.stringify(flag);
      if (!safetyKeys.has(key)) {
        safetyKeys.add(key);
        safetyFlags.push(flag);
      }
    }
  }

  if (assessments.length !== expectedIds.length ||
      expectedIds.some(id => !seenIds.has(id))) {
    throw new EvaluatorServiceError(
      "model_batches_incomplete",
      "Combined Gemini batches do not contain every rubric criterion.",
      502
    );
  }
  const order = new Map(expectedIds.map((id, index) => [id, index]));
  assessments.sort((left, right) =>
    order.get(left.criterionId) - order.get(right.criterionId));

  return validateEvidenceEnvelope({
    schemaVersion: evidenceSchemaVersion(rubric),
    sessionId: session.sessionId,
    rubricId: rubric.rubricId,
    transcriptQuality: quality.transcriptQuality,
    examinationLogQuality: quality.examinationLogQuality,
    assessments,
    safetyFlags
  }, rubric, session);
}

export function extractGeminiEvidence(responseBody, rubric, session) {
  const evidence = parseGeminiEvidence(responseBody);
  return validateEvidenceEnvelope(evidence, rubric, session);
}

function parseGeminiEvidence(responseBody) {
  const blockReason = responseBody?.promptFeedback?.blockReason;
  if (blockReason) {
    throw new EvaluatorServiceError(
      "gemini_blocked", "Gemini declined to process the evaluation input.", 502);
  }
  const parts = responseBody?.candidates?.[0]?.content?.parts;
  const text = Array.isArray(parts)
    ? parts.map(part => typeof part?.text === "string" ? part.text : "").join("").trim()
    : "";
  if (!text) {
    throw new EvaluatorServiceError(
      "gemini_empty_response", "Gemini returned no evidence JSON.", 502);
  }

  let evidence;
  try {
    evidence = JSON.parse(text);
  } catch (error) {
    throw new EvaluatorServiceError(
      "gemini_invalid_json", "Gemini returned malformed evidence JSON.", 502, error);
  }
  return evidence;
}

export function extractGeminiEvidenceBatch(
  responseBody,
  rubric,
  session,
  expectedCriterionIds,
  allowSafetyFlags = true
) {
  return validateEvidenceBatch(
    parseGeminiEvidence(responseBody), rubric, session, expectedCriterionIds,
    allowSafetyFlags);
}

function sleep(milliseconds) {
  return new Promise(resolve => setTimeout(resolve, milliseconds));
}

function isCorrectableModelValidationError(error) {
  return error instanceof EvaluatorServiceError && error.httpStatus === 502 &&
    typeof error.code === "string" && error.code.startsWith("model_");
}

function addValidationCorrection(requestBody, error, correctionAttempt) {
  const textPart = requestBody?.contents?.[0]?.parts?.[0];
  if (!textPart || typeof textPart.text !== "string") return;
  const errorCode = error?.code || "previous_model_output_invalid";
  const criterionId = safeCriterionId(error?.criterionId);
  const citationReferenceIds = safeIdentifierList(error?.citationReferenceIds) || [];
  textPart.text +=
    "\n\nCORRECTION REQUIRED: the previous response was rejected by deterministic " +
    `validation (${errorCode}; correction ${correctionAttempt} of 2). ` +
    "Regenerate only this already-requested batch from the supplied source data. " +
    "Copy every reference and quote exactly, keep the required feedbackClassification " +
    "consistent with its rating, and do not add unsupported evidence or fields.";

  if (errorCode === "model_student_evidence_missing") {
    textPart.text +=
      ` Criterion ${criterionId || "identified by the validator"} was given positive credit ` +
      "without a student-authored transcript citation. Patient turns may supply context but " +
      "cannot prove that the student asked, explained, acknowledged, or responded. " +
      (citationReferenceIds.length > 0
        ? `The patient-only or otherwise non-creditable citation IDs were ${JSON.stringify(citationReferenceIds)}. `
        : "No creditable student citation was returned. ") +
      "Keep met or partially_met only if a supplied student turn directly supports it, using " +
      "that exact turn ID and a verbatim substring. Otherwise return not_met when the complete " +
      "transcript makes the omission assessable, or insufficient_evidence when the source or " +
      "required opportunity is unavailable. Never invent a student turn or quote.";
  } else if (errorCode === "model_positive_evidence_missing") {
    textPart.text +=
      ` Criterion ${criterionId || "identified by the validator"} was given positive credit ` +
      "without any source evidence. Add exact eligible evidence only if it exists; otherwise " +
      "use not_met or insufficient_evidence according to source availability and opportunity.";
  }
}

async function requestGeminiWithRetry({
  apiKey,
  model,
  timeoutMs,
  requestBody,
  fetchImplementation,
  sleepImplementation,
  maxAttempts,
  retryBaseDelayMs,
  controls
}) {
  let lastError;
  for (let attempt = 1; attempt <= maxAttempts; attempt++) {
    let response;
    const reservation = await controls?.beforeRequest?.(model, requestBody);
    try {
      response = await fetchImplementation(
        `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(model)}:generateContent`,
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "x-goog-api-key": apiKey
          },
          body: JSON.stringify(requestBody),
          signal: AbortSignal.timeout(timeoutMs)
        }
      );
    } catch (error) {
      const timedOut = error?.name === "TimeoutError" || error?.name === "AbortError";
      lastError = new EvaluatorServiceError(
        timedOut ? "gemini_timeout" : "gemini_unreachable",
        timedOut ? "Gemini did not respond before the backend timeout." :
          "The backend could not reach Gemini.",
        502,
        error,
        { retryable: true, model }
      );
      if (attempt === maxAttempts) throw lastError;
    }

    if (response) {
      const responseText = await response.text();
      let responseBody = {};
      try {
        responseBody = responseText ? JSON.parse(responseText) : {};
      } catch {
        // Raw upstream content is intentionally discarded.
      }
      await controls?.onUsage?.(model, responseBody.usageMetadata, reservation, responseBody.modelVersion);
      if (response.ok)
        return { response, responseBody, attempts: attempt };

      lastError = classifyGeminiHttpError(response.status, responseBody, model);
      if (!lastError.retryable || attempt === maxAttempts) throw lastError;
    }

    let delay = Math.min(retryBaseDelayMs * (2 ** (attempt - 1)), 8000);
    if (controls) {
      const header = response?.headers?.get("retry-after");
      const parsed = header == null ? 0 : /^\d+(\.\d+)?$/.test(header)
        ? Number(header) * 1000 : Date.parse(header) - Date.now();
      const upstreamDelay = Number.isFinite(parsed) ? Math.max(0, parsed) : 0;
      if (upstreamDelay > 30_000) throw lastError;
      delay = Math.max(Math.round(delay * (0.75 + Math.random() * 0.5)), upstreamDelay);
    }
    await sleepImplementation(delay);
  }
  throw lastError;
}

export async function callGemini({
  apiKey,
  model,
  timeoutMs,
  prompt,
  schema,
  rubric,
  session,
  fetchImplementation = fetch,
  onResponseMetadata = undefined,
  onValidationRetry = undefined,
  sleepImplementation = sleep,
  maxAttempts = 3,
  retryBaseDelayMs = 750,
  batchSize = 8,
  controls = undefined
}) {
  if (!apiKey) {
    throw new EvaluatorServiceError(
      "gemini_key_missing",
      "GEMINI_API_KEY is not configured in the backend process.",
      503
    );
  }
  if (!/^[A-Za-z0-9._-]+$/.test(model)) {
    throw new EvaluatorServiceError("invalid_model", "GEMINI_MODEL is invalid.", 500);
  }
  if (!Number.isInteger(maxAttempts) || maxAttempts < 1 || maxAttempts > 5 ||
      !Number.isInteger(retryBaseDelayMs) || retryBaseDelayMs < 1 ||
      !Number.isInteger(batchSize) || batchSize < 1 || batchSize > 64) {
    throw new EvaluatorServiceError(
      "invalid_gemini_runtime_configuration",
      "Gemini retry or batching configuration is invalid.",
      500
    );
  }

  const allIds = rubricCriterionIds(rubric);
  const criterionBatches = controls?.criterionBatches ?? [];
  if (!controls?.criterionBatches)
    for (let index = 0; index < allIds.length; index += batchSize)
      criterionBatches.push(allIds.slice(index, index + batchSize));

  const evidenceBatches = [];
  const returnedModels = new Set();
  let totalAttempts = 0;
  let correctiveRetries = 0;
  const maximumValidationAttempts = 3;
  for (const criterionIds of criterionBatches) {
    const includeSafetyFlags = criterionIds.includes(controls?.safetyCriterion ?? "R05");
    const previous = await controls?.loadBatch?.(criterionIds);
    if (previous) {
      try {
        evidenceBatches.push(validateEvidenceBatch(previous, rubric, session, criterionIds, includeSafetyFlags));
        continue;
      } catch {
        // A cached batch still has to pass current validation.
      }
    }
    let validatedBatch;
    const correctionErrors = [];
    let currentModel = model;
    for (let validationAttempt = 1;
      validationAttempt <= maximumValidationAttempts;
      validationAttempt++) {
      const requestBody = buildGeminiRequest({
        prompt, schema, rubric, session, criterionIds, includeSafetyFlags
      });
      if (controls?.generationConfig)
        Object.assign(requestBody.generationConfig, controls.generationConfig(currentModel));
      if (validationAttempt > 1) {
        correctionErrors.forEach((error, index) =>
          addValidationCorrection(requestBody, error, index + 1));
      }

      const send = () => requestGeminiWithRetry({
        apiKey,
        model: currentModel,
        timeoutMs,
        requestBody,
        fetchImplementation,
        sleepImplementation,
        maxAttempts,
        retryBaseDelayMs,
        controls
      });
      let result;
      try {
        result = await send();
      } catch (error) {
        const fallback = controls?.fallbackModel;
        if (!fallback || fallback === currentModel ||
            (!error.retryable && error.code !== "gemini_model_unavailable")) throw error;
        currentModel = fallback;
        if (controls.generationConfig)
          Object.assign(requestBody.generationConfig, controls.generationConfig(currentModel));
        result = await send();
      }
      totalAttempts += result.attempts;
      const returnedModel = typeof result.responseBody?.modelVersion === "string" &&
        /^[A-Za-z0-9._-]{1,100}$/.test(result.responseBody.modelVersion)
        ? result.responseBody.modelVersion
        : undefined;
      if (returnedModel) returnedModels.add(returnedModel);

      try {
        validatedBatch = extractGeminiEvidenceBatch(
          result.responseBody, rubric, session, criterionIds, includeSafetyFlags);
        break;
      } catch (error) {
        if (error instanceof EvaluatorServiceError) {
          error.batchCriterionIds = safeCriterionIdList(criterionIds);
          error.validationAttempt = validationAttempt;
        }
        if (!isCorrectableModelValidationError(error) ||
            validationAttempt === maximumValidationAttempts)
          throw error;
        correctionErrors.push(error);
        correctiveRetries++;
        if (typeof onValidationRetry === "function") {
          try {
            await onValidationRetry({
              code: error.code,
              criterionId: error.criterionId,
              rating: error.rating,
              citationReferenceIds: error.citationReferenceIds,
              batchCriterionIds: error.batchCriterionIds,
              validationAttempt,
              nextValidationAttempt: validationAttempt + 1
            });
          } catch {
            // Safe diagnostics must never replace evaluator behavior.
          }
        }
      }
    }
    await controls?.saveBatch?.(criterionIds, validatedBatch);
    evidenceBatches.push(validatedBatch);
  }

  const evidence = combineEvidenceBatches(evidenceBatches, rubric, session);
  if (typeof onResponseMetadata === "function") {
    onResponseMetadata({
      upstreamHttpStatus: 200,
      configuredModel: model,
      returnedModel: returnedModels.size === 1 ? [...returnedModels][0] : undefined,
      batchCount: criterionBatches.length,
      totalAttempts,
      correctiveRetries
    });
  }
  return evidence;
}
