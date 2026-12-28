import { createHash, randomBytes, timingSafeEqual } from "node:crypto";

const hash = value => createHash("sha256").update(value).digest();
const bearer = value => typeof value === "string"
  ? /^Bearer ([A-Za-z0-9_-]{43,128})$/i.exec(value)?.[1] : undefined;
const secret = () => randomBytes(32).toString("base64url");

export function createDevicePairing(operatorToken, { pairingSeconds = 300, sessionSeconds = 3600 } = {}) {
  const operatorHash = hash(operatorToken);
  const pairings = new Map();
  const grants = new Map();
  let recentStarts = [];
  let recentPolls = [];

  function sweep(now) {
    for (const [key, item] of pairings)
      if (item.expires <= now) pairings.delete(key);
    for (const [key, item] of grants)
      if (item.expires <= now) grants.delete(key);
  }

  return {
    isOperator(header) {
      const value = bearer(header);
      return Boolean(value && timingSafeEqual(operatorHash, hash(value)));
    },
    principal(header) {
      const value = bearer(header);
      if (!value) return undefined;
      const entry = grants.get(hash(value).toString("hex"));
      return entry && entry.expires > Date.now() ? entry.principal : undefined;
    },
    start() {
      const now = Date.now();
      sweep(now);
      recentStarts = recentStarts.filter(time => now - time < 60_000);
      if (recentStarts.length >= 30 || pairings.size >= 200) return [429, { status: "busy" }];
      recentStarts.push(now);
      let code;
      do { code = randomBytes(4).toString("hex").toUpperCase(); }
      while ([...pairings.values()].some(item => item.code === code));
      const ticket = secret();
      pairings.set(hash(ticket).toString("hex"), { code, expires: now + pairingSeconds * 1000, pollAfter: 0 });
      return [201, { ticket, code, expiresIn: pairingSeconds }];
    },
    approve(code, principal) {
      if (typeof code !== "string" || !/^[A-F0-9]{8}$/.test(code) ||
          typeof principal !== "string" || !/^[a-zA-Z0-9_-]{1,64}$/.test(principal))
        return [400, { status: "invalid_approval" }];
      sweep(Date.now());
      const pairing = [...pairings.values()].find(item => item.code === code);
      if (!pairing) return [404, { status: "expired" }];
      if (pairing.principal) return [409, { status: "already_approved" }];
      pairing.principal = principal.toLowerCase();
      return [200, { status: "approved" }];
    },
    poll(ticket) {
      const now = Date.now();
      recentPolls = recentPolls.filter(time => now - time < 60_000);
      if (recentPolls.length >= 180) return [429, { status: "busy" }];
      recentPolls.push(now);
      if (typeof ticket !== "string" || !/^[A-Za-z0-9_-]{43}$/.test(ticket))
        return [400, { status: "invalid_ticket" }];
      sweep(now);
      const pairing = pairings.get(hash(ticket).toString("hex"));
      if (!pairing) return [404, { status: "expired" }];
      if (pairing.pollAfter > now) return [429, { status: "busy" }];
      pairing.pollAfter = now + 2000;
      if (!pairing.principal) return [202, { status: "pending" }];
      if (!pairing.token) {
        if (grants.size >= 512) return [429, { status: "busy" }];
        pairing.token = secret();
        pairing.tokenExpires = now + sessionSeconds * 1000;
        grants.set(hash(pairing.token).toString("hex"),
          { principal: pairing.principal, expires: pairing.tokenExpires });
      }
      return [200, { status: "authorized", accessToken: pairing.token,
        expiresIn: Math.floor((pairing.tokenExpires - now) / 1000) }];
    }
  };
}
