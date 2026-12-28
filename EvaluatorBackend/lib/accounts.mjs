import fs from "node:fs/promises";
import path from "node:path";
import { createHash, randomBytes, randomUUID, scrypt, timingSafeEqual } from "node:crypto";
import { promisify } from "node:util";

const derive = promisify(scrypt);
const digest = value => createHash("sha256").update(value).digest("hex");
const token = () => randomBytes(32).toString("base64url");
const validToken = value => typeof value === "string" && /^[\w-]{43}$/.test(value);
const bearer = header => /^Bearer ([\w-]{43})$/i.exec(header ?? "")?.[1];
const identifier = value => typeof value === "string" ? value.trim().toLowerCase() : "";
const validUsername = value => /^[a-z0-9][a-z0-9._@-]{2,63}$/.test(value);
const validPassword = value => typeof value === "string" && Buffer.byteLength(value) >= 12 &&
  Buffer.byteLength(value) <= 128;
const passwordHash = (value, salt) => derive(value, salt, 32, {
  N: 32768, r: 8, p: 3, maxmem: 64 * 1024 * 1024
});
const publicAccount = ({ id, username, role }) => ({ id, username, role });

export async function openAccounts(directory, {
  accessSeconds = 900, refreshSeconds = 30 * 86400, now = Date.now
} = {}) {
  const folder = path.join(directory, "accounts");
  await fs.mkdir(folder, { recursive: true, mode: 0o700 });
  const filename = path.join(folder, "store.json");
  let state;
  try {
    state = JSON.parse(await fs.readFile(filename, "utf8"));
    if (state.version !== 1 || !Array.isArray(state.accounts) || !Array.isArray(state.sessions))
      throw new Error("Unsupported account store format.");
  } catch (error) {
    if (error.code !== "ENOENT") throw error;
    state = { version: 1, accounts: [], sessions: [] };
  }
  let tail = Promise.resolve();
  let activeDerivations = 0;
  let recentLogins = [];
  const fallbackSalt = randomBytes(16);

  function change(action) {
    const operation = tail.then(async () => {
      const draft = structuredClone(state);
      draft.sessions = draft.sessions.filter(entry => entry.expires > now());
      const result = action(draft);
      if (result[0] >= 400) return result;
      const temporary = path.join(folder, randomUUID() + ".tmp");
      try {
        await fs.writeFile(temporary, JSON.stringify(draft), { mode: 0o600, flag: "wx", flush: true });
        await fs.rename(temporary, filename);
      } finally {
        await fs.rm(temporary, { force: true });
      }
      state = draft;
      return result;
    });
    tail = operation.catch(() => {});
    return operation;
  }

  function issue(account, entry) {
    const accessToken = token();
    const refreshToken = token();
    entry.access = digest(accessToken);
    entry.accessUntil = now() + accessSeconds * 1000;
    entry.refresh = digest(refreshToken);
    return { account: publicAccount(account), accessToken, refreshToken, expiresIn: accessSeconds };
  }

  function authenticate(header) {
    const value = bearer(header);
    if (!value) return undefined;
    const time = now();
    const hash = digest(value);
    const session = state.sessions.find(entry =>
      entry.access === hash && entry.accessUntil > time && entry.expires > time);
    return session && state.accounts.find(account => account.id === session.accountId && !account.revoked);
  }

  return {
    authenticate,
    principal(header) {
      const account = authenticate(header);
      return account?.role === "student" ? "account:" + account.id : undefined;
    },
    lists() {
      return state.accounts.map(account => ({ ...publicAccount(account), revoked: account.revoked }));
    },
    async provision(body, instructor = false) {
      const username = identifier(body?.username);
      const { password, role } = body ?? {};
      if (!validUsername(username) || !validPassword(password) || !["student", "instructor"].includes(role))
        return [400, { error: { code: "invalid_account" } }];
      if (instructor && role !== "student") return [403, { error: { code: "forbidden" } }];
      if (activeDerivations >= 3) return [429, { error: { code: "auth_busy" } }];
      const salt = randomBytes(16);
      activeDerivations++;
      try {
        const hash = await passwordHash(password, salt);
        return await change(draft => {
          if (draft.accounts.some(account => account.username === username))
            return [409, { error: { code: "username_in_use" } }];
          if (draft.accounts.length >= 1000) return [409, { error: { code: "account_limit" } }];
          const account = { id: randomUUID(), username, role, revoked: false,
            salt: salt.toString("hex"), passwordHash: hash.toString("hex") };
          draft.accounts.push(account);
          return [201, { account: publicAccount(account) }];
        });
      } finally {
        activeDerivations--;
      }
    },
    async login(body) {
      const username = identifier(body?.username);
      if (!validUsername(username) || !validPassword(body?.password)) return denied();
      const time = now();
      recentLogins = recentLogins.filter(attempt => attempt.time > time - 60_000);
      if (activeDerivations >= 3 || recentLogins.length >= 60 ||
          recentLogins.filter(attempt => attempt.username === username).length >= 8)
        return [429, { error: { code: "auth_busy" } }];
      recentLogins.push({ username, time });
      const account = state.accounts.find(entry => entry.username === username && !entry.revoked);
      activeDerivations++;
      try {
        const hash = await passwordHash(body.password, account ? Buffer.from(account.salt, "hex") : fallbackSalt);
        if (!account || !timingSafeEqual(hash, Buffer.from(account.passwordHash, "hex"))) return denied();
        return await change(draft => {
          if (draft.accounts.find(entry => entry.id === account.id)?.revoked) return denied();
          const sessions = draft.sessions.filter(entry => entry.accountId === account.id);
          if (sessions.length >= 10)
            draft.sessions = draft.sessions.filter(entry => entry !== sessions[0]);
          const entry = { accountId: account.id, expires: now() + refreshSeconds * 1000 };
          draft.sessions.push(entry);
          return [200, issue(account, entry)];
        });
      } finally {
        activeDerivations--;
      }
    },
    refresh(value) {
      if (!validToken(value)) return denied();
      const hash = digest(value);
      return change(draft => {
        const entry = draft.sessions.find(session => session.refresh === hash);
        const account = entry && draft.accounts.find(item => item.id === entry.accountId && !item.revoked);
        return account ? [200, issue(account, entry)] : denied();
      });
    },
    logout(value, header) {
      const refresh = validToken(value) ? digest(value) : undefined;
      const access = bearer(header);
      const hash = access ? digest(access) : undefined;
      return change(draft => {
        const active = draft.sessions.find(entry => entry.refresh === refresh || entry.access === hash);
        if (!active) return denied();
        draft.sessions = draft.sessions.filter(entry => entry !== active);
        return [200, { status: "signed_out" }];
      });
    },
    revoke(id, instructor = false) {
      return change(draft => {
        const account = draft.accounts.find(item => item.id === id);
        if (!account) return [404, { error: { code: "not_found" } }];
        if (instructor && account.role !== "student") return [403, { error: { code: "forbidden" } }];
        account.revoked = true;
        draft.sessions = draft.sessions.filter(entry => entry.accountId !== account.id);
        return [200, { status: "revoked" }];
      });
    }
  };
}

function denied() {
  return [401, { error: { code: "invalid_credentials" } }];
}
