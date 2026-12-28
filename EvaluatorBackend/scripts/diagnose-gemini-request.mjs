import fs from "node:fs/promises";
import {
  buildGeminiRequest,
  callGemini,
  classifyGeminiHttpError,
  extractGeminiEvidence,
  loadReferenceBundle
} from "../lib/evaluator-core.mjs";

const apiKey = process.env.GEMINI_API_KEY;
const model = process.env.GEMINI_MODEL || "gemini-3.5-flash-lite";
const sessionPath = process.argv[2];

if (!apiKey) {
  console.error("GEMINI_API_KEY is not configured in this process.");
  process.exitCode = 2;
} else if (!sessionPath) {
  console.error("Pass one saved OSCE session JSON path.");
  process.exitCode = 2;
} else {
  const references = await loadReferenceBundle();
  const session = JSON.parse(await fs.readFile(sessionPath, "utf8"));
  const endpoint =
    `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(model)}:generateContent`;

  async function probe(stage, body, validateEvidence = false) {
    let response;
    try {
      response = await fetch(endpoint, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "x-goog-api-key": apiKey
        },
        body: JSON.stringify(body),
        signal: AbortSignal.timeout(120000)
      });
    } catch (error) {
      return {
        stage,
        succeeded: false,
        code: error?.name === "TimeoutError" ? "timeout" : "unreachable"
      };
    }

    const responseText = await response.text();
    let responseBody = {};
    try {
      responseBody = responseText ? JSON.parse(responseText) : {};
    } catch {
      // Raw upstream content is intentionally discarded and never printed.
    }
    if (!response.ok) {
      const safe = classifyGeminiHttpError(response.status, responseBody, model);
      return {
        stage,
        succeeded: false,
        httpStatus: response.status,
        code: safe.code,
        upstreamStatus: safe.upstreamStatus
      };
    }

    if (validateEvidence) {
      try {
        extractGeminiEvidence(responseBody, references.rubric, session);
      } catch (error) {
        return {
          stage,
          succeeded: false,
          httpStatus: response.status,
          code: error?.code || "invalid_evidence"
        };
      }
    }
    return {
      stage,
      succeeded: true,
      httpStatus: response.status,
      evidenceValidated: validateEvidence ? true : undefined,
      returnedModel: typeof responseBody?.modelVersion === "string"
        ? responseBody.modelVersion
        : undefined
    };
  }

  async function probeBatchedEvaluation() {
    let metadata;
    try {
      await callGemini({
        apiKey,
        model,
        timeoutMs: 120000,
        ...references,
        session,
        batchSize: 8,
        maxAttempts: 3,
        retryBaseDelayMs: 750,
        onResponseMetadata: value => { metadata = value; }
      });
      return {
        stage: "batched_evaluator_request",
        succeeded: true,
        httpStatus: 200,
        evidenceValidated: true,
        returnedModel: metadata?.returnedModel,
        batchCount: metadata?.batchCount,
        totalAttempts: metadata?.totalAttempts
      };
    } catch (error) {
      return {
        stage: "batched_evaluator_request",
        succeeded: false,
        httpStatus: error?.upstreamHttpStatus,
        code: error?.code || "evaluation_failed",
        upstreamStatus: error?.upstreamStatus
      };
    }
  }

  const simpleSchema = {
    type: "object",
    additionalProperties: false,
    properties: { status: { type: "string", enum: ["ok"] } },
    required: ["status"]
  };
  const minimal = {
    contents: [{ role: "user", parts: [{ text: "Reply with the word OK." }] }]
  };
  const simpleStructured = {
    contents: [{
      role: "user",
      parts: [{ text: "Return a JSON object whose status is ok." }]
    }],
    generationConfig: {
      responseMimeType: "application/json",
      responseJsonSchema: simpleSchema
    }
  };
  const fullRequest = buildGeminiRequest({ ...references, session });
  const fullInputSimpleSchema = structuredClone(fullRequest);
  fullInputSimpleSchema.contents[0].parts[0].text +=
    "\n\nTransport diagnostic only: return {\"status\":\"ok\"}.";
  fullInputSimpleSchema.generationConfig.responseJsonSchema = simpleSchema;

  const stages = [];
  stages.push(await probe("minimal_text", minimal));
  if (stages.at(-1).succeeded)
    stages.push(await probe("simple_structured_output", simpleStructured));
  if (stages.at(-1).succeeded)
    stages.push(await probe("full_input_simple_schema", fullInputSimpleSchema));
  const transportAccepted = stages.at(-1).succeeded;
  if (transportAccepted)
    stages.push(await probe("full_evaluator_request", fullRequest, true));
  if (transportAccepted)
    stages.push(await probeBatchedEvaluation());

  console.log(JSON.stringify({ model, stages }, null, 2));
  process.exitCode = stages.at(-1)?.stage === "batched_evaluator_request" &&
    stages.at(-1).succeeded ? 0 : 1;
}
