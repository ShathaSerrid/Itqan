// Keeps the Convai API key on the server. A signed-in headset asks for a short-lived
// Convai token and connects to the patient with that instead of the key.
const endpoint = "https://api.convai.com/user/connect";
const minute = 60_000;

export function createConvaiTokens({
  apiKey, perAccount = 20, total = 120, timeoutMs = 10_000, now = Date.now,
  request = (...args) => fetch(...args)
}) {
  const key = apiKey?.trim();
  let recent = [];

  /** Returns [HTTP status, JSON body]. Never includes the key or Convai's own error text. */
  return async function mint(accountId) {
    if (!key) return [503, { error: { code: "convai_not_configured" } }];
    const time = now();
    recent = recent.filter(entry => time - entry.time < minute);
    if (recent.length >= total || recent.filter(entry => entry.accountId === accountId).length >= perAccount)
      return [429, { error: { code: "request_limit" } }];
    recent.push({ accountId, time });
    try {
      const reply = await request(endpoint, {
        method: "POST", body: "{}", redirect: "error", signal: AbortSignal.timeout(timeoutMs),
        headers: { "CONVAI-API-KEY": key, "Content-Type": "application/json" }
      });
      if (!reply.ok) return [502, { error: { code: "convai_rejected", upstreamStatus: reply.status } }];
      const token = (await reply.json())?.apiAuthToken;
      if (typeof token !== "string" || !token.trim())
        return [502, { error: { code: "convai_invalid_response" } }];
      return [200, { apiAuthToken: token.trim() }];
    } catch {
      return [502, { error: { code: "convai_unreachable" } }];
    }
  };
}
