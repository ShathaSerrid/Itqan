import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import fs from "node:fs/promises";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { createConvaiTokens } from "../lib/convai-token.mjs";
import { openAccounts } from "../lib/accounts.mjs";

const key = "secret-convai-key";

test("exchanges the key for a token and never returns the key", async () => {
  let sent;
  const mint = createConvaiTokens({ apiKey: ` ${key} `, request: async (url, options) => {
    sent = { url, options };
    return Response.json({ apiAuthToken: "short-lived" });
  } });
  assert.deepEqual(await mint("a"), [200, { apiAuthToken: "short-lived" }]);
  assert.equal(sent.url, "https://api.convai.com/user/connect");
  assert.equal(sent.options.headers["CONVAI-API-KEY"], key);
});

test("reports failures without leaking the key", async () => {
  const answers = [
    async () => new Response(`bad ${key}`, { status: 401 }),
    async () => Response.json({}),
    async () => new Response("not json"),
    async () => { throw new Error(key); }
  ];
  for (const request of answers) {
    const [status, body] = await createConvaiTokens({ apiKey: key, request })("a");
    assert.equal(status, 502);
    assert.ok(!JSON.stringify(body).includes(key));
  }
  assert.equal((await createConvaiTokens({ apiKey: "" })("a"))[0], 503);
});

test("limits each account and the whole server per minute", async () => {
  let time = 0;
  const mint = createConvaiTokens({ apiKey: key, perAccount: 2, total: 3, now: () => time,
    request: async () => Response.json({ apiAuthToken: "t" }) });
  const status = async id => (await mint(id))[0];
  assert.deepEqual([await status("a"), await status("a"), await status("a")], [200, 200, 429]);
  assert.deepEqual([await status("b"), await status("c")], [200, 429]);
  time = 60_000;
  assert.equal(await status("a"), 200);
});

test("the hosted route needs a signed-in account", async t => {
  const data = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-convai-"));
  const password = "fixture-password-1";
  const [created] = await (await openAccounts(data)).provision({ username: "student-1", password, role: "student" });
  assert.equal(created, 201);
  const probe = net.createServer().listen(0, "127.0.0.1");
  await new Promise(resolve => probe.once("listening", resolve));
  const { port } = probe.address();
  await new Promise(resolve => probe.close(resolve));
  const fixture = "data:text/javascript;base64," + Buffer.from(`
    globalThis.fetch = async (url, options) => options.headers["CONVAI-API-KEY"] === "${key}" &&
      url === "https://api.convai.com/user/connect"
      ? Response.json({ apiAuthToken: "short-lived" }) : new Response("", { status: 403 });`).toString("base64");
  const child = spawn(process.execPath, ["--import", fixture, "EvaluatorBackend/server.mjs"], {
    cwd: fileURLToPath(new URL("../../", import.meta.url)), stdio: "ignore",
    env: { ...process.env, RAILWAY_ENVIRONMENT_ID: "", RAILWAY_VOLUME_MOUNT_PATH: "", PORT: String(port),
      ITQAN_EVALUATOR_DATA_DIR: data, ITQAN_EVALUATOR_TOKEN: "a".repeat(43),
      GEMINI_API_KEY: "fixture-not-used", CONVAI_API_KEY: key }
  });
  t.after(() => child.kill());
  const origin = `http://127.0.0.1:${port}`;
  const post = (route, body, authorization) => fetch(origin + route, {
    method: "POST", body: JSON.stringify(body),
    headers: { "Content-Type": "application/json", ...(authorization ? { Authorization: authorization } : {}) }
  });
  for (let attempt = 0; ; attempt++) {
    try { await fetch(origin + "/health"); break; }
    catch (error) { if (attempt > 50) throw error; await new Promise(resolve => setTimeout(resolve, 100)); }
  }
  assert.equal((await post("/convai/token", {})).status, 401);
  assert.equal((await post("/convai/token", {}, "Bearer " + "b".repeat(43))).status, 401);
  assert.equal((await fetch(origin + "/convai/token")).status, 404);
  const { accessToken } = await (await post("/auth/login", { username: "student-1", password })).json();
  const reply = await post("/convai/token", {}, "Bearer " + accessToken);
  assert.equal(reply.status, 200);
  assert.equal(reply.headers.get("cache-control"), "no-store");
  assert.deepEqual(await reply.json(), { apiAuthToken: "short-lived" });
});
