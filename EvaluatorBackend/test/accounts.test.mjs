import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { openAccounts } from "../lib/accounts.mjs";

test("expired access renews once, concurrent reuse fails, and refresh has an absolute limit", async t => {
  const directory = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-auth-expiry-"));
  t.after(() => fs.rm(directory, { recursive: true, force: true }));
  let time = 3_000;
  const accounts = await openAccounts(directory, { accessSeconds: 5, refreshSeconds: 20, now: () => time });
  const input = { username: "student", password: "synthetic-passphrase", role: "student" };
  assert.equal((await accounts.provision(input))[0], 201);
  const [, login] = await accounts.login(input);
  assert.equal(accounts.authenticate("Bearer " + login.accessToken).username, input.username);
  time += 6_000;
  assert.equal(accounts.authenticate("Bearer " + login.accessToken), undefined);
  const [first, second] = await Promise.all([
    accounts.refresh(login.refreshToken), accounts.refresh(login.refreshToken)
  ]);
  assert.equal(first[0], 200);
  assert.equal(second[0], 401);
  assert.equal(accounts.authenticate("Bearer " + first[1].accessToken).username, input.username);
  time += 14_000;
  assert.equal((await accounts.refresh(first[1].refreshToken))[0], 401);
});
