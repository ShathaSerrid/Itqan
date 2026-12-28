import { createInterface } from "node:readline/promises";
import { Writable } from "node:stream";

const [action, username, role] = process.argv.slice(2);
const port = process.env.PORT ?? process.env.ITQAN_EVALUATOR_PORT ?? "8787";
const operator = process.env.ITQAN_EVALUATOR_TOKEN;
const pilot = [
  ["pilot-student-01", "student"], ["pilot-student-02", "student"],
  ["pilot-student-03", "student"], ["pilot-student-04", "student"],
  ["pilot-instructor-01", "instructor"]
];

async function call(route, method = "GET", body, base = "/auth/accounts") {
  const response = await fetch("http://127.0.0.1:" + port + base + route, {
    method, redirect: "error", signal: AbortSignal.timeout(12_000),
    headers: { Authorization: "Bearer " + operator, "Content-Type": "application/json" },
    body: body && JSON.stringify(body)
  });
  if (!response.ok) throw new Error("Account operation returned HTTP " + response.status + ".");
  return response.json();
}

async function provision(entries) {
  if (!process.stdin.isTTY || !process.stdout.isTTY) throw new Error("Use an interactive terminal for password entry.");
  const { accounts } = await call("");
  const output = new Writable({ write(_chunk, _encoding, callback) { callback(); } });
  const terminal = createInterface({ input: process.stdin, output, terminal: true, historySize: 0 });
  const interrupted = new AbortController();
  terminal.on("SIGINT", () => interrupted.abort());
  async function secret(prompt) {
    process.stdout.write(prompt);
    try { return await terminal.question("", { signal: interrupted.signal }); }
    finally { process.stdout.write("\n"); }
  }
  async function confirmedPassword(name) {
    while (true) {
      const password = await secret("New password for " + name + ": ");
      const length = Buffer.byteLength(password);
      if (length < 12 || length > 128) {
        console.log("Use 12–128 UTF-8 bytes. Try again, or press Ctrl+C to stop.");
        continue;
      }
      const confirmation = await secret("Confirm password: ");
      if (password === confirmation) return password;
      console.log("Passwords did not match. Try again, or press Ctrl+C to stop.");
    }
  }
  try {
    for (const [name, userRole] of entries) {
      if (accounts.some(account => account.username === name)) {
        console.log("Already provisioned:", name);
        continue;
      }
      const password = await confirmedPassword(name);
      const { account } = await call("", "POST", { username: name, role: userRole, password });
      console.log("Created", account.username, account.role, account.id);
    }
  } finally { terminal.close(); }
}

try {
  if (!/^[0-9]{1,5}$/.test(port) || !/^[\w-]{43,128}$/.test(operator ?? ""))
    throw new Error("Run inside the hosted evaluator with its existing server environment.");
  if (action === "pilot") await provision(pilot);
  else if (action === "create" && /^[a-z0-9][a-z0-9._@-]{2,63}$/.test(username ?? "") &&
      ["student", "instructor"].includes(role)) await provision([[username, role]]);
  else if (action === "list") console.table((await call("")).accounts);
  else if (action === "revoke" && /^[a-f0-9-]{36}$/.test(username ?? "")) {
    await call("/" + username + "/revoke", "POST", {});
    console.log("Revoked", username);
  } else if (action === "pair" && /^[A-F0-9]{8}$/.test(username ?? "") && /^[\w-]{1,64}$/.test(role ?? "")) {
    await call("/approve", "POST", { code: username, principal: role }, "/auth/device");
    console.log("Recovery device approved.");
  } else throw new Error("Usage: manage-accounts.mjs pilot | list | create <username> <role> | revoke <id> | pair <code> <legacy-id>");
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
