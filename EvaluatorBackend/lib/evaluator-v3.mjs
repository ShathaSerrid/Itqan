import fs from "node:fs/promises";
import path from "node:path";
import { createHash } from "node:crypto";
import { callGemini, deriveDataQuality, EvaluatorServiceError, sanitizeSession,
  v3Rubrics, validateEvidenceEnvelope, validateUnityRequest } from "./evaluator-core.mjs";

export const v3Id = "ITQAN-STABLE-ANGINA-V3";
const conversation = new Set(["history", "red_flags", "communication"]);
// Standard text rates per million tokens, including thinking in output.
// https://ai.google.dev/gemini-api/docs/pricing
const rates = new Map([
  ["gemini-3.5-flash-lite", [0.30, 2.50]],
  ["gemini-3.1-flash-lite", [0.25, 1.50]]
]);
const digest = value => createHash("sha256").update(JSON.stringify(value)).digest("hex");
const validUsage = value => Number.isSafeInteger(value) && value >= 0;

// Evaluators for different cases share one budget file, so their updates take turns.
const ledgerTails = new Map();

export async function loadV3References(rubricId = v3Id) {
  const file = v3Rubrics.get(rubricId);
  if (!file) throw new Error("Unknown V3 rubric: " + rubricId);
  const [config, prompt, schema] = await Promise.all([
    fs.readFile(new URL("../../Assets/Resources/EvaluatorConfig/" + file, import.meta.url), "utf8").then(JSON.parse),
    fs.readFile(new URL("../../EvaluatorReference/GEMINI_EVIDENCE_PROMPT_V3.txt", import.meta.url), "utf8"),
    fs.readFile(new URL("../../EvaluatorReference/gemini_evidence_schema_v3.json", import.meta.url), "utf8").then(JSON.parse)
  ]);
  schema.properties.rubricId.const = rubricId;
  if (config.rubricId !== rubricId || config.schemaVersion !== "3.0.0" || config.passMark !== 60 ||
      config.categories.map(c => c.points).join() !== "25,15,15,15,30" ||
      config.categories.some(c => c.criteria.reduce((sum, i) => sum + i.points, 0) !== c.points))
    throw new Error("V3 criteria failed configuration validation.");
  const groups = [];
  const categories = config.categories.filter(c => conversation.has(c.id)).map(category => ({
    id: category.id,
    items: category.criteria.flatMap(item => {
      const parts = item.components.length ? item.components : [item];
      groups.push(parts.map(p => p.id));
      return parts.map(part => ({
        id: part.id, name: part.label, evidenceSource: "transcript", creditEvidence: item.rule
      }));
    })
  }));
  const rubric = { rubricId, schemaVersion: config.schemaVersion,
    evidenceSchemaVersion: config.schemaVersion, caseId: config.caseId,
    status: "CLINICIAN_APPROVED", categories };
  const ids = categories.flatMap(c => c.items.map(i => i.id));
  if (new Set(ids).size !== ids.length) throw new Error("Duplicate V3 evidence component IDs.");
  return { rubric, prompt, schema, groups };
}

async function readJson(file) {
  try { return JSON.parse(await fs.readFile(file, "utf8")); }
  catch (error) { if (error.code !== "ENOENT") throw error; }
}

async function writeJson(file, data) {
  const temporary = file + ".tmp";
  await fs.writeFile(temporary, JSON.stringify(data), { mode: 0o600 });
  await fs.rename(temporary, file);
}

function bounded(name, fallback, ceiling) {
  const value = Number(process.env[name] ?? fallback);
  if (!Number.isFinite(value) || value <= 0 || value > ceiling)
    throw new Error("Invalid evaluator budget setting: " + name);
  return value;
}

export function createV3Evaluator({ references, directory, model, apiKey, timeoutMs,
  maxAttempts, retryBaseDelayMs, writeLog, fetchImplementation }) {
  const inFlight = new Map();
  const requestLimit = Math.floor(bounded("ITQAN_V3_MAX_REQUESTS_PER_SESSION", 14, 40));
  const tokenLimit = Math.floor(bounded("ITQAN_V3_MAX_ESTIMATED_TOKENS_PER_SESSION", 300_000, 2_000_000));
  const budgetUsd = bounded("ITQAN_V3_BUDGET_USD", 20, 20);
  const fallbackModel = process.env.ITQAN_V3_FALLBACK_MODEL || undefined;
  if (!rates.has(model) || (fallbackModel && !rates.has(fallbackModel)))
    throw new Error("V3 model must have a configured verified pricing entry.");
  const batchSize = Math.floor(bounded("ITQAN_V3_BATCH_SIZE", 12, 20));
  const batches = [];
  for (const group of references.groups) {
    if (!batches.length || batches.at(-1).length + group.length > batchSize) batches.push([]);
    batches.at(-1).push(...group);
  }
  const version = digest([references.rubric, references.prompt, references.schema, batches]);
  const ledgerFile = path.join(directory, "v3-usage-ledger.json");
  function withLedger(action) {
    const result = (ledgerTails.get(ledgerFile) ?? Promise.resolve()).then(async () => {
      const ledger = await readJson(ledgerFile) ?? { usd: 0, sessions: {} };
      const value = action(ledger);
      await writeJson(ledgerFile, ledger);
      return value;
    });
    ledgerTails.set(ledgerFile, result.catch(() => {}));
    return result;
  }

  async function evaluate(payload, principal) {
    const errors = validateUnityRequest(payload, references.rubric);
    if (payload?.session?.rubricVersion !== "3.0.0" ||
        payload.session.completionStatus !== "completed" || !payload.session.reasoningCompletionReason)
      errors.push("A finalized V3 session with submitted or timed-out reasoning is required.");
    if (!/^[a-zA-Z0-9_-]{1,100}$/.test(payload?.sessionId ?? "")) errors.push("Invalid session ID.");
    if (errors.length)
      throw new EvaluatorServiceError("invalid_evaluation_request", errors.join(" "), 400);

    const session = sanitizeSession(payload.session);
    // Consent chronology needs the first observed examination start. Keep all
    // examination records in the immutable Unity input, not in Gemini prompts.
    const starts = session.examinationRecords.filter(r => r.startedAtUtc && r.recordId)
      .sort((a, b) => Date.parse(a.startedAtUtc) - Date.parse(b.startedAtUtc));
    session.examinationRecords = starts.map(start => ({
      recordId: start.recordId, action: "Verified examination start",
      startedAtUtc: start.startedAtUtc, timestampUtc: start.startedAtUtc
    }));
    const input = digest(payload.session);
    const scope = principal ? [principal, session.sessionId] : session.sessionId;
    const scopeId = digest(scope);
    const key = digest([scope, input, version]);
    const active = inFlight.get(scopeId);
    if (active) {
      if (active.input !== input)
        throw new EvaluatorServiceError("session_input_conflict", "Saved session contents differ.", 409);
      return active.promise;
    }
    const promise = run();
    inFlight.set(scopeId, { input, promise });
    try { return await promise; }
    finally { inFlight.delete(scopeId); }

    async function run() {
      await fs.mkdir(directory, { recursive: true, mode: 0o700 });
      const identity = path.join(directory, scopeId + ".identity.json");
      const previous = await readJson(identity);
      if (previous && previous.input !== input)
        throw new EvaluatorServiceError("session_input_conflict", "Saved session contents differ.", 409);
      if (!previous) await writeJson(identity, { input });

      const resultFile = path.join(directory, key + ".result.json");
      const cached = await readJson(resultFile);
      if (cached) {
        validateEvidenceEnvelope(cached.evidence, references.rubric, session);
        return { ...cached, cached: true };
      }
      const tenantSession = scopeId;
      const usage = [];
      const batchFile = ids => path.join(directory, key + "." + digest(ids) + ".json");
      const controls = {
        criterionBatches: batches,
        safetyCriterion: "R04",
        fallbackModel,
        generationConfig: () => ({
          maxOutputTokens: 4096, candidateCount: 1, thinkingConfig: { thinkingLevel: "MINIMAL" }
        }),
        loadBatch: ids => readJson(batchFile(ids)),
        saveBatch: async (ids, data) => {
          await writeJson(batchFile(ids), data);
        },
        async beforeRequest(activeModel, body) {
          const [inputRate, outputRate] = rates.get(activeModel);
          const tokens = Buffer.byteLength(JSON.stringify(body)) + body.generationConfig.maxOutputTokens + 2048;
          const usd = tokens * Math.max(inputRate, outputRate) / 1e6;
          return withLedger(ledger => {
            const entry = ledger.sessions[tenantSession] ?? { requests: 0, tokens: 0 };
            if (entry.requests >= requestLimit || entry.tokens + tokens > tokenLimit ||
                ledger.usd + usd > budgetUsd)
              throw new EvaluatorServiceError("evaluation_budget_exhausted", "The evaluator budget limit was reached.", 429);
            entry.requests++;
            entry.tokens += tokens;
            ledger.sessions[tenantSession] = entry;
            ledger.usd += usd;
            return { tokens, usd };
          });
        },
        async onUsage(activeModel, metered, reserved, reportedModel) {
          const inputTokens = validUsage(metered?.promptTokenCount) ? metered.promptTokenCount : null;
          const outputTokens = validUsage(metered?.candidatesTokenCount) ? metered.candidatesTokenCount : null;
          const thinkingTokens = validUsage(metered?.thoughtsTokenCount) ? metered.thoughtsTokenCount : null;
          const [inputRate, outputRate] = rates.get(activeModel);
          const knownThinking = thinkingTokens ??
            (inputTokens !== null && outputTokens !== null &&
              metered?.totalTokenCount === inputTokens + outputTokens ? 0 : null);
          const estimatedUsd = inputTokens === null || outputTokens === null || knownThinking === null ? null :
            (inputTokens * inputRate + (outputTokens + knownThinking) * outputRate) / 1e6;
          const returnedModel = typeof reportedModel === "string" && /^[A-Za-z0-9._-]{1,100}$/.test(reportedModel)
            ? reportedModel : undefined;
          const entry = { model: activeModel, returnedModel, inputTokens, outputTokens, thinkingTokens, estimatedUsd };
          usage.push(entry);
          await writeLog({ event: "v3_gemini_usage", sessionFingerprint: tenantSession, ...entry });
          if (estimatedUsd !== null)
            await withLedger(ledger => { ledger.usd += estimatedUsd - reserved.usd; });
        }
      };
      let metadata;
      try {
        const evidence = await callGemini({
          ...references, apiKey: typeof apiKey === "function" ? await apiKey() : apiKey,
          model, session, timeoutMs, maxAttempts, retryBaseDelayMs,
          controls, fetchImplementation,
          onResponseMetadata: value => { metadata = value; },
          onValidationRetry: details => writeLog({
            event: "v3_validation_retry", sessionFingerprint: tenantSession, ...details
          })
        });
        const result = { evidence, metadata, usage, partial: false };
        await writeJson(resultFile, result);
        await writeLog({ event: "v3_evaluation_success", sessionFingerprint: tenantSession, ...metadata });
        return result;
      } catch (error) {
        if (!(error instanceof EvaluatorServiceError)) throw error;
        const partial = [];
        for (const ids of batches) {
          const batch = await controls.loadBatch(ids);
          if (!batch) continue;
          const projected = { ...references.rubric, categories: references.rubric.categories.map(c =>
            ({ ...c, items: c.items.filter(i => ids.includes(i.id)) })) };
          validateEvidenceEnvelope(batch, projected, session);
          partial.push(batch);
        }
        if (!partial.length) throw error;
        const quality = deriveDataQuality(session);
        return { partial: true, usage, error: { code: error.code, retryable: error.retryable },
          evidence: { schemaVersion: "3.0.0", rubricId: references.rubric.rubricId, sessionId: session.sessionId,
            ...quality, assessments: partial.flatMap(b => b.assessments),
            safetyFlags: partial.flatMap(b => b.safetyFlags) } };
      }
    }
  }

  evaluate.readResult = async (principal, sessionId) => {
    const scope = [principal, sessionId];
    const identity = await readJson(path.join(directory, digest(scope) + ".identity.json"));
    if (!identity?.input) return null;
    const key = digest([scope, identity.input, version]);
    return readJson(path.join(directory, key + ".result.json"));
  };
  return evaluate;
}
