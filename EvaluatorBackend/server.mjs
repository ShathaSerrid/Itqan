import http from "node:http";
import fs from "node:fs/promises";
import { constants } from "node:fs";
import os from "node:os";
import path from "node:path";
import {
  EvaluatorServiceError,
  callGemini,
  isV3RubricId,
  loadReferenceBundle,
  toSafeErrorPayload,
  v3Rubrics,
  validateUnityRequest
} from "./lib/evaluator-core.mjs";
import { createV3Evaluator, loadV3References } from "./lib/evaluator-v3.mjs";
import { loadEvaluatorCredential } from "./lib/local-credentials.mjs";
import { createDevicePairing } from "./lib/device-pairing.mjs";
import { openAccounts } from "./lib/accounts.mjs";
import { createConvaiTokens } from "./lib/convai-token.mjs";

const onRailway = Boolean(process.env.RAILWAY_ENVIRONMENT_ID || process.env.RAILWAY_VOLUME_MOUNT_PATH);
const hosted = onRailway || Boolean(process.env.PORT) || process.env.ITQAN_EVALUATOR_BIND === "container";
const host = hosted ? "0.0.0.0" : "127.0.0.1";
const port = parseInteger(hosted ? process.env.PORT ?? process.env.ITQAN_EVALUATOR_PORT :
  process.env.ITQAN_EVALUATOR_PORT, 8787, 1, 65535);
const hostedToken = process.env.ITQAN_EVALUATOR_TOKEN;
if (hosted && !/^[A-Za-z0-9_-]{43,128}$/.test(hostedToken ?? ""))
  throw new Error("Hosted evaluation requires ITQAN_EVALUATOR_TOKEN with at least 43 URL-safe characters.");
if (hosted && !process.env.GEMINI_API_KEY?.trim())
  throw new Error("Hosted evaluation requires GEMINI_API_KEY in the service environment.");
const pairing = hosted ? createDevicePairing(hostedToken, {
  pairingSeconds: parseInteger(process.env.ITQAN_PAIRING_TTL_SECONDS, 300, 30, 600),
  sessionSeconds: parseInteger(process.env.ITQAN_CLIENT_SESSION_SECONDS, 3600, 600, 7200)
}) : null;
const pairingEnabled = hosted && process.env.ITQAN_ENABLE_DEVICE_PAIRING === "true";
const maxHostedRequests = hosted
  ? parseInteger(process.env.ITQAN_HOSTED_REQUESTS_PER_MINUTE, 12, 1, 60) : 0;
const maxHostedInFlight = hosted
  ? parseInteger(process.env.ITQAN_HOSTED_MAX_IN_FLIGHT, 2, 1, 4) : 0;
let activeHostedRequests = 0;
let recentHostedRequests = [];
const model = process.env.GEMINI_MODEL || "gemini-3.5-flash-lite";
const timeoutMs = parseInteger(process.env.GEMINI_TIMEOUT_MS, 90000, 5000, 300000);
const maxAttempts = parseInteger(process.env.GEMINI_MAX_ATTEMPTS, 3, 1, 5);
const retryBaseDelayMs = parseInteger(process.env.GEMINI_RETRY_BASE_DELAY_MS, 750, 100, 8000);
const batchSize = parseInteger(process.env.GEMINI_BATCH_SIZE, 8, 1, 16);
const maximumBodyBytes = hosted ? 256 * 1024 : 5 * 1024 * 1024;
const references = await loadReferenceBundle();
const v3References = new Map();
for (const id of v3Rubrics.keys()) v3References.set(id, await loadV3References(id));
let geminiCredential = await loadEvaluatorCredential();
const getGeminiCredential = async () => geminiCredential ??= await loadEvaluatorCredential();
const volume = process.env.RAILWAY_VOLUME_MOUNT_PATH;
if (onRailway && (!volume || !path.isAbsolute(volume)))
  throw new Error("Attach a private Railway volume before starting the evaluator.");
const logDirectory = onRailway ? path.join(volume, "itqan-evaluator") : process.env.ITQAN_EVALUATOR_DATA_DIR || path.join(
  process.env.LOCALAPPDATA || os.tmpdir(), "ItqanEvaluatorBackend");
if (hosted) {
  if (!onRailway && !process.env.ITQAN_EVALUATOR_DATA_DIR)
    throw new Error("Hosted evaluation requires an explicit persistent data directory.");
  await fs.mkdir(logDirectory, { recursive: true, mode: 0o700 });
  await fs.access(logDirectory, constants.W_OK);
}
const logPath = path.join(logDirectory, "backend-events.jsonl");
const accounts = hosted ? await openAccounts(logDirectory) : null;
const mintConvaiToken = hosted ? createConvaiTokens({ apiKey: process.env.CONVAI_API_KEY }) : null;
let evaluatorsV3 = hosted ? makeV3Evaluators() : undefined;
let accountRequestWindow = { start: 0, count: 0 };

// One evaluator for each case, chosen by the rubric ID that the app sends.
function makeV3Evaluators() {
  return new Map([...v3References].map(([id, references]) => [id, createV3Evaluator({
    references, directory: path.join(logDirectory, "v3"),
    model, apiKey: getGeminiCredential, timeoutMs, maxAttempts, retryBaseDelayMs, writeLog: writeSafeLog
  })]));
}

function parseInteger(value, fallback, minimum, maximum) {
  if (value === undefined || value === "") return fallback;
  const parsed = Number(value);
  if (!/^\d+$/.test(value) || !Number.isInteger(parsed) || parsed < minimum || parsed > maximum) {
    throw new Error(`Invalid integer environment setting: ${value}`);
  }
  return parsed;
}

function sendJson(response, status, body, headers = {}) {
  const json = JSON.stringify(body);
  response.writeHead(status, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(json),
    "Cache-Control": "no-store",
    "X-Content-Type-Options": "nosniff",
    ...headers
  });
  response.end(json);
}

async function writeSafeLog(record) {
  try {
    await fs.mkdir(logDirectory, { recursive: true });
    const safeRecord = {
      timestampUtc: new Date().toISOString(),
      ...record
    };
    await fs.appendFile(logPath, JSON.stringify(safeRecord) + os.EOL, "utf8");
  } catch {
    // A diagnostic logging failure must never replace the evaluator response.
  }
}

async function writeSafeErrorLog(error) {
  await writeSafeLog({
    event: "evaluation_error",
    ...toSafeErrorPayload(error).error,
    configuredModel: model
  });
}

async function readJsonBody(request, limit = maximumBodyBytes) {
  const chunks = [];
  let byteCount = 0;
  for await (const chunk of request) {
    byteCount += chunk.length;
    if (byteCount > limit) {
      throw new EvaluatorServiceError(
        "request_too_large", "Request body exceeds the size limit.", 413);
    }
    chunks.push(chunk);
  }
  try {
    return JSON.parse(Buffer.concat(chunks).toString("utf8"));
  } catch (error) {
    throw new EvaluatorServiceError(
      "invalid_json", "Evaluation request is not valid JSON.", 400, error);
  }
}

const unauthorized = { error: { code: "unauthorized", message: "Authorization required." } };
const forbidden = { error: { code: "forbidden", message: "This role cannot perform the requested action." } };
const adminAccount = /^\/auth\/accounts\/([a-f0-9-]{36})\/revoke$/;
const fromLoopback = request => ["127.0.0.1", "::1"].includes(request.socket.remoteAddress);

async function handleAccounts(request, response, pathname) {
  const header = request.headers.authorization;
  const account = accounts.authenticate(header);
  if (request.method === "GET" && pathname === "/auth/me") {
    sendJson(response, account ? 200 : 401, account
      ? { account: { id: account.id, username: account.username, role: account.role } } : unauthorized);
    return true;
  }
  const revoke = adminAccount.exec(pathname);
  const manage = pathname === "/auth/accounts" || revoke;
  const operator = manage && fromLoopback(request) && pairing.isOperator(header);
  if (manage && !operator && account?.role !== "instructor") {
    sendJson(response, account ? 403 : 401, account ? forbidden : unauthorized);
    return true;
  }
  if (request.method === "GET" && pathname === "/auth/accounts") {
    sendJson(response, 200, { accounts: accounts.lists() });
    return true;
  }
  if (request.method !== "POST" ||
      !(manage || ["/auth/login", "/auth/refresh", "/auth/logout"].includes(pathname))) return false;
  const now = Date.now();
  if (now - accountRequestWindow.start >= 60_000) accountRequestWindow = { start: now, count: 0 };
  if (accountRequestWindow.count++ >= 180) {
    sendJson(response, 429, { error: { code: "auth_busy" } }, { "Retry-After": 60 });
    return true;
  }
  if (!String(request.headers["content-type"] || "").toLowerCase().startsWith("application/json")) {
    sendJson(response, 415, { error: { code: "content_type_required" } });
    return true;
  }
  const body = await readJsonBody(request, 2048);
  const [status, result] = await (revoke ? accounts.revoke(revoke[1], !operator) :
    pathname === "/auth/accounts" ? accounts.provision(body, !operator) :
    pathname === "/auth/login" ? accounts.login(body) :
    pathname === "/auth/refresh" ? accounts.refresh(body?.refreshToken) :
      accounts.logout(body?.refreshToken, header));
  sendJson(response, status, result, status === 429 ? { "Retry-After": 60 } : {});
  return true;
}

const server = http.createServer(async (request, response) => {
  let admitted = false;
  try {
    const url = new URL(request.url, `http://${host}:${port}`);
    if (request.method === "GET" && url.pathname === "/health") {
      if (hosted) {
        sendJson(response, 200, { status: "ok", service: "itqan-gemini-evaluator",
          rubricVersions: ["3.0.0"],
          authentication: pairingEnabled ? "device_pairing_v1" : "account_v1",
          accountAuthentication: "account_v1", devicePairingRecovery: pairingEnabled });
        return;
      }
      sendJson(response, 200, {
        status: "ok",
        service: "itqan-gemini-evaluator",
        model,
        apiKeyConfigured: Boolean(await getGeminiCredential()),
        rubricVersions: ["2.0.0", "3.0.0"],
        batchSize,
        maxAttempts,
        rubricId: references.rubric.rubricId,
        rubricStatus: references.rubric.status,
        gradingPermitted: references.rubric.status === "CLINICIAN_APPROVED"
      });
      return;
    }
    if (pairingEnabled && request.method === "POST" &&
        ["/auth/device/start", "/auth/device/poll", "/auth/device/approve"].includes(url.pathname)) {
      if (url.pathname === "/auth/device/approve" &&
          !(fromLoopback(request) && pairing.isOperator(request.headers.authorization))) {
        sendJson(response, 401, { status: "unauthorized" }, { "WWW-Authenticate": "Bearer" });
        return;
      }
      if (Number(request.headers["content-length"]) > 1024) {
        sendJson(response, 413, { status: "request_too_large" });
        return;
      }
      const body = await readJsonBody(request, 1024);
      const [status, result] = url.pathname === "/auth/device/start" ? pairing.start() :
        url.pathname === "/auth/device/poll" ? pairing.poll(body?.ticket) :
          pairing.approve(body?.code, body?.principal);
      sendJson(response, status, result, status === 429 ? { "Retry-After": 5 } : {});
      return;
    }
    if (hosted && url.pathname.startsWith("/auth/") &&
        await handleAccounts(request, response, url.pathname)) return;
    if (hosted && request.method === "POST" && url.pathname === "/convai/token") {
      const account = accounts.authenticate(request.headers.authorization);
      const [status, result] = account ? await mintConvaiToken(account.id) : [401, unauthorized];
      if (status >= 500) await writeSafeLog({ event: "convai_token_error", ...result.error });
      sendJson(response, status, result, status === 429 ? { "Retry-After": 60 } : {});
      return;
    }

    const evaluationId = request.method === "GET" &&
      /^\/evaluations\/([a-zA-Z0-9_-]{1,100})$/.exec(url.pathname)?.[1];
    if (hosted && evaluationId) {
      const principal = accounts.principal(request.headers.authorization);
      if (!principal) {
        const authenticated = accounts.authenticate(request.headers.authorization);
        sendJson(response, authenticated ? 403 : 401, authenticated ? forbidden : unauthorized);
        return;
      }
      const now = Date.now();
      recentHostedRequests = recentHostedRequests.filter(time => now - time < 60_000);
      if (recentHostedRequests.length >= maxHostedRequests || activeHostedRequests >= maxHostedInFlight) {
        sendJson(response, 429, { error: { code: "request_limit" } }, { "Retry-After": 5 });
        return;
      }
      recentHostedRequests.push(now);
      activeHostedRequests++;
      admitted = true;
      let result = null;
      for (const evaluator of evaluatorsV3.values())
        result ??= await evaluator.readResult(principal, evaluationId);
      if (accounts.principal(request.headers.authorization) !== principal)
        sendJson(response, 401, unauthorized);
      else sendJson(response, result ? 200 : 404, result ?? { error: { code: "not_found" } });
      return;
    }
    if (request.method !== "POST" || url.pathname !== "/evaluate") {
      sendJson(response, 404, { error: { code: "not_found", message: "Route not found." } });
      return;
    }
    const header = request.headers.authorization;
    const accountPrincipal = accounts?.principal(header);
    const principal = accountPrincipal ?? (pairingEnabled ? pairing.principal(header) : undefined);
    if (hosted) {
      if (!principal) {
        if (accounts.authenticate(header)) {
          sendJson(response, 403, forbidden);
          return;
        }
        sendJson(response, 401, { error: { code: "unauthorized", message: "Authorization required." } },
          { "WWW-Authenticate": "Bearer" });
        return;
      }
      const now = Date.now();
      recentHostedRequests = recentHostedRequests.filter(time => now - time < 60_000);
      if (recentHostedRequests.length >= maxHostedRequests || activeHostedRequests >= maxHostedInFlight) {
        const retryAfter = recentHostedRequests.length >= maxHostedRequests
          ? Math.max(1, Math.ceil((recentHostedRequests[0] + 60_000 - now) / 1000)) : 5;
        sendJson(response, 429, { error: { code: "request_limit", message: "Evaluator is busy. Retry later.", retryable: true } },
          { "Retry-After": retryAfter });
        return;
      }
      recentHostedRequests.push(now);
      activeHostedRequests++;
      admitted = true;
      if (Number(request.headers["content-length"]) > maximumBodyBytes) {
        sendJson(response, 413, { error: { code: "request_too_large", message: "Evaluation request exceeds 256 KiB." } });
        return;
      }
    }
    if (!String(request.headers["content-type"] || "").toLowerCase().startsWith("application/json")) {
      throw new EvaluatorServiceError(
        "content_type_required", "Content-Type must be application/json.", 415);
    }

    const payload = await readJsonBody(request);
    if (isV3RubricId(payload?.rubricId)) {
      try {
        evaluatorsV3 ??= makeV3Evaluators();
      } catch {
        throw new EvaluatorServiceError("invalid_v3_configuration",
          "The V3 model, pricing, or budget configuration is invalid.", 503);
      }
      const responseBody = await evaluatorsV3.get(payload.rubricId)(payload, principal);
      if (accountPrincipal && accounts.principal(header) !== accountPrincipal) {
        sendJson(response, 401, unauthorized);
        return;
      }
      sendJson(response, 200, responseBody);
      return;
    }
    if (hosted) {
      sendJson(response, 400, { error: { code: "unsupported_rubric", message: "Hosted evaluation requires V3." } });
      return;
    }
    const requestErrors = validateUnityRequest(payload, references.rubric);
    if (requestErrors.length > 0) {
      throw new EvaluatorServiceError(
        "invalid_evaluation_request", requestErrors.join(" "), 400);
    }

    let responseMetadata;
    const evidence = await callGemini({
      apiKey: await getGeminiCredential(),
      model,
      timeoutMs,
      maxAttempts,
      retryBaseDelayMs,
      batchSize,
      ...references,
      session: payload.session,
      onValidationRetry: diagnostic => writeSafeLog({
        event: "evaluation_validation_retry",
        configuredModel: model,
        ...diagnostic
      }),
      onResponseMetadata: metadata => { responseMetadata = metadata; }
    });
    await writeSafeLog({
      event: "evaluation_success",
      configuredModel: model,
      returnedModel: responseMetadata?.returnedModel,
      upstreamHttpStatus: responseMetadata?.upstreamHttpStatus ?? 200,
      batchCount: responseMetadata?.batchCount,
      totalAttempts: responseMetadata?.totalAttempts,
      correctiveRetries: responseMetadata?.correctiveRetries,
      evidenceValidated: true
    });
    sendJson(response, 200, evidence);
  } catch (error) {
    const safeError = error instanceof EvaluatorServiceError
      ? error
      : new EvaluatorServiceError(
        "internal_error", "The evaluator backend encountered an internal error.", 500, error);
    await writeSafeErrorLog(safeError);
    const upstream = Number.isInteger(safeError.upstreamHttpStatus)
      ? ` (upstream HTTP ${safeError.upstreamHttpStatus}` +
        `${safeError.upstreamStatus ? ` ${safeError.upstreamStatus}` : ""})`
      : "";
    console.error(`[itqan-evaluator] ${safeError.code}${upstream}: ${safeError.message}`);
    sendJson(response, safeError.httpStatus, toSafeErrorPayload(safeError));
  } finally {
    if (admitted) activeHostedRequests--;
  }
});
if (hosted) {
  server.requestTimeout = 30_000;
  server.headersTimeout = 10_000;
}

server.listen(port, host, () => {
  console.log(`ITQAN Gemini evaluator listening on http://${host}:${port}`);
  console.log(`Model: ${model}`);
  console.log(`Rubric: ${references.rubric.rubricId} (${references.rubric.status})`);
  console.log(`Gemini credential configured: ${Boolean(geminiCredential)}`);
  console.log(`Evidence batches: ${batchSize} criteria; retry attempts: ${maxAttempts}`);
  console.log(`Safe diagnostic log: ${logPath}`);
  console.log("Evidence extraction is enabled; Unity performs approved deterministic grading only for complete assessments.");
});
