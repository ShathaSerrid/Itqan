import assert from "node:assert/strict";
import { spawn, execFileSync, spawnSync } from "node:child_process";
import fs from "node:fs/promises";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { randomBytes } from "node:crypto";
import { once } from "node:events";

const stageScript = fileURLToPath(new URL("../scripts/stage-railway.mjs", import.meta.url));
const providerFixture = "data:text/javascript;base64," + Buffer.from(`
  globalThis.fetch = async (url, options) => {
    if (new URL(url).hostname !== "generativelanguage.googleapis.com") throw new Error("Unexpected outgoing request");
    const taskText = JSON.parse(options.body).contents[0].parts[0].text;
    const meta = JSON.parse(taskText.slice(taskText.indexOf("\\n\\n") + 2)).authoritativeCollectionMetadata;
    const evidence = { schemaVersion: "3.0.0", sessionId: meta.sessionId, rubricId: meta.rubricId,
      transcriptQuality: meta.requiredTranscriptQuality, examinationLogQuality: meta.requiredExaminationLogQuality,
      safetyFlags: [], assessments: meta.targetCriterionIds.map(criterionId => ({
        criterionId, rating: "not_met", feedbackClassification: "omitted_requirement",
        evidence: [], explanation: "Synthetic fixture omission."
      }))
    };
    return Response.json({ modelVersion: "gemini-3.5-flash-lite",
      usageMetadata: { promptTokenCount: 42, candidatesTokenCount: 20, thoughtsTokenCount: 0 },
      candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
    });
  };
`).toString("base64");

async function getPort() {
  const server = net.createServer();
  await new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(0, "127.0.0.1", resolve);
  });
  const { port } = server.address();
  await new Promise(resolve => server.close(resolve));
  return port;
}

async function start(t, staging, overrides) {
  const port = await getPort();
  const child = spawn(process.execPath, ["--import", providerFixture, "EvaluatorBackend/server.mjs"], {
    cwd: staging,
    env: { ...process.env, PORT: "", RAILWAY_ENVIRONMENT_ID: "", RAILWAY_VOLUME_MOUNT_PATH: "",
      ITQAN_EVALUATOR_PORT: String(port), ITQAN_EVALUATOR_BIND: "", ...overrides(port) },
    stdio: ["ignore", "pipe", "pipe"]
  });
  t.after(() => child.kill());
  return { child, url: `http://127.0.0.1:${port}` };
}

async function health(url) {
  for (let attempt = 0; attempt < 25; attempt++) {
    try { return await fetch(url + "/health", { signal: AbortSignal.timeout(500) }).then(result => result.json()); }
    catch { await new Promise(resolve => setTimeout(resolve, 100)); }
  }
  throw new Error("Test evaluator did not become ready.");
}

test("staged Railway source starts without the workspace and guards V3 traffic", async t => {
  const staging = execFileSync(process.execPath, [stageScript], { encoding: "utf8" }).trim();
  const volume = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-volume-fixture-"));
  const token = "a".repeat(43);
  assert.deepEqual((await fs.readdir(staging)).sort(),
    [".dockerignore", "Assets", "Dockerfile", "EvaluatorBackend", "EvaluatorReference"]);
  assert.deepEqual((await fs.readdir(path.join(staging, "Assets/Resources/EvaluatorConfig"))).sort(),
    ["mitral_stenosis_case_v3.json", "mitral_stenosis_rubric_v3.json", "stable_angina_case_v3.json", "stable_angina_rubric_v2.json", "stable_angina_rubric_v3.json"]);
  const rejected = spawnSync(process.execPath, ["EvaluatorBackend/server.mjs"], {
    cwd: staging, encoding: "utf8", timeout: 5000,
    env: { ...process.env, PORT: "34567", ITQAN_EVALUATOR_TOKEN: "", GEMINI_API_KEY: "fixture-not-used" }
  });
  assert.equal(rejected.status, 1);
  assert.match(rejected.stderr, /Hosted evaluation requires ITQAN_EVALUATOR_TOKEN/);
  const { url } = await start(t, staging, port => ({
    PORT: String(port), ITQAN_EVALUATOR_PORT: "1",
    RAILWAY_ENVIRONMENT_ID: "fixture", RAILWAY_VOLUME_MOUNT_PATH: volume,
    GEMINI_API_KEY: "fixture-not-used", ITQAN_EVALUATOR_TOKEN: token, ITQAN_HOSTED_REQUESTS_PER_MINUTE: "5",
    ITQAN_ENABLE_DEVICE_PAIRING: "true"
  }));
  assert.deepEqual(await health(url),
    { status: "ok", service: "itqan-gemini-evaluator", rubricVersions: ["3.0.0"],
      authentication: "device_pairing_v1", accountAuthentication: "account_v1", devicePairingRecovery: true });
  const post = (body, authorization) => fetch(url + "/evaluate", {
    method: "POST", body, headers: {
      "Content-Type": "application/json", ...(authorization ? { Authorization: authorization } : {})
    }
  });
  assert.equal((await post("invalid json")).status, 401);
  assert.equal((await post("invalid json", "Bearer " + "b".repeat(43))).status, 401);
  const operator = "Bearer " + token;
  assert.equal((await post("{}", operator)).status, 401);
  const device = (route, body, authorization) => fetch(url + "/auth/device/" + route, {
    method: "POST", body: JSON.stringify(body), headers: {
      "Content-Type": "application/json", ...(authorization ? { Authorization: authorization } : {})
    }
  });
  const startPairing = await device("start", {});
  assert.equal(startPairing.status, 201);
  const { code, ticket } = await startPairing.json();
  assert.equal((await device("poll", { ticket: code })).status, 400);
  assert.equal((await device("poll", { ticket })).status, 202);
  assert.equal((await device("approve", { code, principal: "fixture-student" })).status, 401);
  assert.equal((await device("approve", { code, principal: "fixture-student" }, operator)).status, 200);
  assert.equal((await device("approve", { code, principal: "different-student" }, operator)).status, 409);
  await new Promise(resolve => setTimeout(resolve, 2000));
  const polled = await device("poll", { ticket });
  assert.equal(polled.status, 200);
  const { accessToken } = await polled.json();
  const bearer = "Bearer " + accessToken;
  assert.equal((await device("approve", { code, principal: "fixture-student" }, bearer)).status, 401);
  assert.equal((await post(JSON.stringify({ rubricId: "ITQAN-STABLE-ANGINA-V2" }), bearer)).status, 400);
  assert.equal((await post(JSON.stringify({ rubricId: "ITQAN-STABLE-ANGINA-V3" }), bearer)).status, 400);
  assert.equal((await post("x".repeat(256 * 1024 + 1), bearer)).status, 413);
  const payload = JSON.stringify({
    schemaVersion: "1.0.0", rubricSchemaVersion: "3.0.0", rubricId: "ITQAN-STABLE-ANGINA-V3",
    sessionId: "fixture-session", session: {
      sessionId: "fixture-session", caseId: "CASE-01", rubricVersion: "3.0.0",
      completionStatus: "completed", reasoningCompletionReason: "submitted",
      transcriptCollectionStatus: "captured", examinationSystemStatus: "instrumented",
      conversationTranscript: [{ turnId: "s1", text: "Fixture turn.", speaker: "student" }]
    }
  });
  const evaluation = await post(payload, bearer);
  assert.equal(evaluation.status, 200);
  assert.ok((await evaluation.json()).evidence.assessments.length > 0);
  const retry = await post(payload, bearer);
  assert.equal(retry.status, 200);
  assert.equal((await retry.json()).cached, true);
  assert.equal((await post("{}", bearer)).status, 429);
  assert.ok((await fs.stat(path.join(volume, "itqan-evaluator"))).isDirectory());

  const local = await start(t, staging, () => ({
    GEMINI_API_KEY: "fixture-not-used", ITQAN_EVALUATOR_TOKEN: "", ITQAN_EVALUATOR_DATA_DIR: volume
  }));
  const localHealth = await health(local.url);
  assert.deepEqual(localHealth.rubricVersions, ["2.0.0", "3.0.0"]);
  assert.equal((await fetch(local.url + "/evaluate", {
    method: "POST", body: "{}", headers: { "Content-Type": "application/json" }
  })).status, 400);
});

test("five individual accounts survive restart and enforce account-scoped evaluation", async t => {
  const staging = execFileSync(process.execPath, [stageScript], { encoding: "utf8" }).trim();
  const volume = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-account-fixture-"));
  const token = randomBytes(32).toString("base64url");
  const env = port => ({
    PORT: String(port), RAILWAY_ENVIRONMENT_ID: "fixture", RAILWAY_VOLUME_MOUNT_PATH: volume,
    GEMINI_API_KEY: "fixture-not-used", ITQAN_EVALUATOR_TOKEN: token, ITQAN_ENABLE_DEVICE_PAIRING: "false"
  });
  let host = await start(t, staging, env);
  t.after(async () => {
    if (host.child.exitCode === null && host.child.signalCode === null) {
      const exited = once(host.child, "exit");
      host.child.kill();
      await exited;
    }
    await fs.rm(volume, { recursive: true, force: true });
    await fs.rm(staging, { recursive: true, force: true });
  });
  assert.equal((await health(host.url)).authentication, "account_v1");
  const request = (route, body, bearer) => fetch(host.url + route, {
    method: body === undefined ? "GET" : "POST",
    headers: { "Content-Type": "application/json", ...(bearer && { Authorization: "Bearer " + bearer }) },
    body: body === undefined ? undefined : JSON.stringify(body)
  });
  const auth = ["student-01", "student-02", "student-03", "student-04", "instructor-01"]
    .map((name, index) => ({
      username: "pilot-" + name, role: index === 4 ? "instructor" : "student",
      password: randomBytes(18).toString("base64url")
    }));
  assert.equal((await request("/auth/device/start", {})).status, 404);
  assert.equal((await request("/auth/accounts", auth[0])).status, 401);
  const created = [];
  for (const input of auth) {
    const response = await request("/auth/accounts", input, token);
    assert.equal(response.status, 201);
    created.push((await response.json()).account);
  }
  assert.equal(new Set(created.map(account => account.id)).size, 5);
  const login = input => request("/auth/login", { username: input.username, password: input.password });
  assert.equal((await login({ ...auth[0], password: "incorrect-password" })).status, 401);
  assert.equal((await login({ ...auth[0], username: "absent-student" })).status, 401);
  const sessions = [];
  for (const input of auth) {
    const response = await login(input);
    assert.equal(response.status, 200);
    sessions.push(await response.json());
  }
  const [first, other, , , instructor] = sessions;
  assert.equal((await request("/auth/accounts", undefined, first.accessToken)).status, 403);
  assert.equal((await request("/auth/accounts", undefined, instructor.accessToken)).status, 200);
  assert.equal((await request("/auth/accounts", auth[4], instructor.accessToken)).status, 403);
  assert.equal((await request("/auth/accounts/" + created[4].id + "/revoke", {}, instructor.accessToken)).status, 403);
  assert.equal((await request("/evaluate", {}, instructor.accessToken)).status, 403);
  assert.equal((await request("/evaluate", {}, token)).status, 401);
  const payload = {
    schemaVersion: "1.0.0", rubricSchemaVersion: "3.0.0", rubricId: "ITQAN-STABLE-ANGINA-V3",
    sessionId: "account-fixture", session: {
      sessionId: "account-fixture", caseId: "CASE-01", rubricVersion: "3.0.0",
      completionStatus: "completed", reasoningCompletionReason: "submitted",
      transcriptCollectionStatus: "captured", examinationSystemStatus: "instrumented",
      conversationTranscript: [{ turnId: "s1", text: "Synthetic account fixture.", speaker: "student" }]
    }
  };
  const result = await request("/evaluate", payload, first.accessToken);
  assert.equal(result.status, 200);
  assert.ok((await result.json()).evidence.assessments.length);
  const resultPath = "/evaluations/" + payload.sessionId;
  assert.equal((await request(resultPath, undefined, other.accessToken)).status, 404);
  assert.equal((await request(resultPath)).status, 401);
  assert.equal((await request(resultPath, undefined, instructor.accessToken)).status, 403);
  assert.equal((await request(resultPath, undefined, first.accessToken)).status, 200);
  const disk = await fs.readFile(path.join(volume, "itqan-evaluator", "accounts", "store.json"), "utf8");
  for (const secret of [first.accessToken, first.refreshToken, ...auth.map(x => x.password)])
    assert.ok(!disk.includes(secret));

  const exited = once(host.child, "exit");
  host.child.kill();
  await exited;
  host = await start(t, staging, env);
  await health(host.url);
  const refreshed = await request("/auth/refresh", { refreshToken: first.refreshToken });
  assert.equal(refreshed.status, 200);
  const renewed = await refreshed.json();
  assert.equal(renewed.account.id, first.account.id);
  assert.notEqual(renewed.refreshToken, first.refreshToken);
  assert.equal((await request("/auth/refresh", { refreshToken: first.refreshToken })).status, 401);
  assert.equal((await request("/auth/me", undefined, first.accessToken)).status, 401);
  assert.equal((await request("/evaluate", payload, renewed.accessToken).then(r => r.json())).cached, true);
  assert.equal((await request("/auth/logout", { refreshToken: renewed.refreshToken })).status, 200);
  assert.equal((await request(resultPath, undefined, renewed.accessToken)).status, 401);
  assert.equal((await request("/auth/refresh", { refreshToken: renewed.refreshToken })).status, 401);
  assert.equal((await request("/auth/accounts/" + other.account.id + "/revoke", {}, instructor.accessToken)).status, 200);
  assert.equal((await login(auth[1])).status, 401);
  assert.equal((await request("/auth/me", undefined, other.accessToken)).status, 401);
  assert.equal((await request("/auth/refresh", { refreshToken: other.refreshToken })).status, 401);
});
