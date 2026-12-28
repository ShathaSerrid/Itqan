using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

public sealed partial class OSCEEvaluatorController
{
    [SerializeField, Tooltip("Recovery only. Requires device pairing to be enabled on the server.")]
    private bool useLegacyDevicePairing;

    private string accountOrigin, accountAccess, accountRefresh;
    private double accountAccessExpires;
    internal string AccountName { get; private set; }
    internal string AccountRole { get; private set; }
    internal string AccountScope { get; private set; }
    internal bool AccountRemembered => accountRefresh != null;
    internal bool AccountBusy { get; private set; }
    internal bool UsesHostedAccount => !useLegacyDevicePairing &&
        Uri.TryCreate(ResolveV3Url(), UriKind.Absolute, out Uri url) && !url.IsLoopback;

    // The current sign-in, kept across scenes so the tutorial (which has no evaluator) can
    // connect the patient too. Memory only; the saved sign-in stays in ITQANProtectedLogin.
    private static string sharedUrl, sharedOrigin, sharedAccess;
    private static double sharedExpires;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSharedAccess()
    {
        sharedUrl = sharedOrigin = sharedAccess = null;
        sharedExpires = 0;
    }

    /// <summary>Gives the server address and a valid access token, renewing the sign-in if needed.</summary>
    internal static IEnumerator ShareAccess(bool forceRefresh, Action<string, string, string> done)
    {
        if (!forceRefresh && sharedAccess != null && Time.realtimeSinceStartupAsDouble + 30 < sharedExpires)
        {
            done(sharedOrigin, sharedAccess, null);
            yield break;
        }

        var evaluator = FindFirstObjectByType<OSCEEvaluatorController>(FindObjectsInactive.Include);
        GameObject temporary = null;
        if (evaluator == null && sharedUrl != null)
        {
            // Inactive, so it only lends its sign-in code and never runs as an evaluator.
            temporary = new GameObject("ITQAN Sign-in");
            temporary.SetActive(false);
            DontDestroyOnLoad(temporary);
            evaluator = temporary.AddComponent<OSCEEvaluatorController>();
            evaluator.v3BackendUrl = sharedUrl;
        }
        if (evaluator == null)
        {
            done(null, null, "Open ITQAN from the home page and sign in to talk to the patient.");
            yield break;
        }

        string error = null;
        yield return evaluator.EnsureAccount(message => error = message, forceRefresh);
        if (temporary != null) Destroy(temporary);
        if (error != null) done(null, null, error);
        else done(sharedOrigin, sharedAccess, null);
    }

    private bool LoadAccountOrigin()
    {
        if (!UsesHostedAccount || !Uri.TryCreate(ResolveV3Url(), UriKind.Absolute, out Uri endpoint) ||
            !IsHostedEndpoint(endpoint)) return false;
        sharedUrl = endpoint.AbsoluteUri;
        string origin = endpoint.GetLeftPart(UriPartial.Authority);
        if (origin != accountOrigin)
        {
            accountAccess = accountRefresh = AccountName = AccountRole = AccountScope = null;
            accountAccessExpires = 0;
            accountOrigin = origin;
            string stored = ITQANProtectedLogin.Read(origin);
            if (IsHostedToken(stored)) accountRefresh = stored;
        }
        return true;
    }

    internal IEnumerator EnsureAccount(Action<string> done, bool forceRefresh = false)
    {
        if (!LoadAccountOrigin())
        {
            done("Set the hosted evaluator to its HTTPS /evaluate URL.");
            yield break;
        }
        while (AccountBusy) yield return null;
        if (!forceRefresh && accountAccess != null &&
            Time.realtimeSinceStartupAsDouble + 30 < accountAccessExpires)
        {
            done(null);
            yield break;
        }
        if (accountRefresh == null)
        {
            done("Sign in to your ITQAN account.");
            yield break;
        }
        yield return AccountRequest("/auth/refresh", new JObject { ["refreshToken"] = accountRefresh }, done);
    }

    internal IEnumerator SignInAccount(string username, string password, Action<string> done)
    {
        if (!LoadAccountOrigin() || AccountBusy || accountRefresh != null)
        {
            done("Sign out of the current account before signing in.");
            yield break;
        }
        yield return AccountRequest("/auth/login", new JObject
        {
            ["username"] = username, ["password"] = password
        }, done);
    }

    internal IEnumerator SignInHeadset(string itqanId, Action<string, bool> showCode, Func<bool> cancelled, Action<string> done)
    {
        if (!LoadAccountOrigin() || AccountBusy || accountRefresh != null)
        {
            done("Sign out of the current account before connecting a headset.");
            yield break;
        }

        itqanId = (itqanId ?? string.Empty).Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(itqanId, "^[A-Z0-9]{5}$"))
        {
            done("Enter the five-character ID from your student dashboard.");
            yield break;
        }

        AccountBusy = true;
        string error = "Headset sign-in is unavailable. Use password sign-in or try again.";
        try
        {
            using var start = MakeHostedPairingRequest(accountOrigin + "/auth/headset/start", new JObject
            {
                ["itqanId"] = itqanId, ["mode"] = "website", ["nonce"] = Guid.NewGuid().ToString("N")
            });
            yield return start.SendWebRequest();
            if (start.responseCode == 201)
            {
                var reply = ParseHostedReply(start.downloadHandler.text);
                string code = reply?.Value<string>("code");
                string ticket = reply?.Value<string>("ticket");
                if (IsHostedToken(ticket) && code != null &&
                    System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-F0-9]{8}$"))
                {
                    bool automatic = reply.Value<string>("mode") == "website";
                    if (cancelled())
                    {
                        if (automatic) yield return CancelHeadset(ticket);
                        yield break;
                    }
                    showCode(code, automatic);
                    double expires = Time.realtimeSinceStartupAsDouble + 180;
                    error = "The request expired. Start a new headset sign-in.";
                    while (Time.realtimeSinceStartupAsDouble < expires)
                    {
                        yield return new WaitForSecondsRealtime(3);
                        if (cancelled())
                        {
                            if (automatic) yield return CancelHeadset(ticket);
                            yield break;
                        }
                        if (Time.realtimeSinceStartupAsDouble >= expires) break;
                        using var poll = MakeHostedPairingRequest(accountOrigin + "/auth/headset/poll", new JObject { ["ticket"] = ticket });
                        yield return poll.SendWebRequest();
                        if (cancelled())
                        {
                            string issued = poll.responseCode == 200
                                ? ParseHostedReply(poll.downloadHandler.text)?.Value<string>("refreshToken") : null;
                            if (IsHostedToken(issued))
                            {
                                using var logout = MakeHostedPairingRequest(accountOrigin + "/auth/logout",
                                    new JObject { ["refreshToken"] = issued });
                                yield return logout.SendWebRequest();
                            }
                            else if (automatic) yield return CancelHeadset(ticket);
                            yield break;
                        }
                        if (poll.responseCode == 202 || poll.responseCode == 429 || poll.responseCode == 0) continue;
                        if (poll.responseCode == 200 && ApplyAccount(ParseHostedReply(poll.downloadHandler.text)))
                            error = null;
                        else if (poll.responseCode == 409)
                            error = "The headset request was rejected on the website.";
                        break;
                    }
                }
            }
        }
        finally { AccountBusy = false; }
        done(error);
    }

    private IEnumerator CancelHeadset(string ticket)
    {
        using var request = MakeHostedPairingRequest(accountOrigin + "/auth/headset/cancel",
            new JObject { ["ticket"] = ticket });
        yield return request.SendWebRequest();
    }

    private IEnumerator AccountRequest(string route, JObject body, Action<string> done)
    {
        AccountBusy = true;
        string error;
        try
        {
            using var request = MakeHostedPairingRequest(accountOrigin + route, body);
            yield return request.SendWebRequest();
            if (request.responseCode == 401)
            {
                ITQANProtectedLogin.Clear(accountOrigin);
                ClearAccountMemory();
                error = route == "/auth/login" ? "The username or password was rejected."
                    : "Your session ended. Sign in again.";
            }
            else if (request.responseCode == 429) error = "Too many sign-in requests. Try again in a minute.";
            else if (request.responseCode != 200) error = "ITQAN sign-in is unavailable. Try again.";
            else if (!ApplyAccount(ParseHostedReply(request.downloadHandler.text)))
                error = "The evaluator returned an invalid sign-in response.";
            else error = null;
        }
        finally { AccountBusy = false; }
        done(error);
    }

    private bool ApplyAccount(JObject reply)
    {
        if (!(reply?["account"] is JObject account) ||
            !Guid.TryParseExact(account.Value<string>("id"), "D", out Guid id)) return false;
        string role = account.Value<string>("role");
        string name = account.Value<string>("username");
        string access = reply.Value<string>("accessToken");
        string refresh = reply.Value<string>("refreshToken");
        if ((role != "student" && role != "instructor") || string.IsNullOrEmpty(name) || name.Length > 64 ||
            !IsHostedToken(access) || !IsHostedToken(refresh) ||
            !int.TryParse(reply["expiresIn"]?.ToString(), out int ttl) || ttl < 1 || ttl > 3600) return false;

        accountAccess = access;
        accountRefresh = refresh;
        accountAccessExpires = Time.realtimeSinceStartupAsDouble + ttl;
        sharedOrigin = accountOrigin;
        sharedAccess = access;
        sharedExpires = accountAccessExpires;
        AccountName = name;
        AccountRole = role;
        AccountScope = ITQANProtectedLogin.Fingerprint(accountOrigin + "\n" + id.ToString("D"));
        AccountLoginPersisted = ITQANProtectedLogin.Save(accountOrigin, refresh);
        return true;
    }

    internal bool AccountLoginPersisted { get; private set; }

    internal IEnumerator SignOutAccount(Action<string> done)
    {
        if (!LoadAccountOrigin() || AccountBusy)
        {
            done("Wait for the current account request to finish.");
            yield break;
        }
        AccountBusy = true;
        string refresh = accountRefresh;
        string access = accountAccess;
        bool removed = ITQANProtectedLogin.Clear(accountOrigin);
        ClearAccountMemory();
        v3Session = null;
        string warning = removed ? null : "Stored sign-in could not be cleared. Contact your instructor.";
        try
        {
            if (refresh != null)
            {
                using var request = MakeHostedPairingRequest(accountOrigin + "/auth/logout",
                    new JObject { ["refreshToken"] = refresh });
                if (access != null) request.SetRequestHeader("Authorization", "Bearer " + access);
                yield return request.SendWebRequest();
                if (request.responseCode != 200 && request.responseCode != 401)
                    warning ??= "Signed out on this device. Server logout could not be confirmed.";
            }
        }
        finally { AccountBusy = false; }
        done(warning);
    }

    private void ClearAccountMemory()
    {
        accountAccess = accountRefresh = AccountName = AccountRole = AccountScope = null;
        accountAccessExpires = 0;
        sharedOrigin = sharedAccess = null;
        sharedExpires = 0;
        AccountLoginPersisted = false;
    }
}
