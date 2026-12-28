using System;
using System.Collections;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class OSCEEvaluatorController
{
    private string hostedOrigin, hostedAccessToken, hostedDeviceTicket, hostedPairingCode;
    private double hostedAccessExpires, hostedPairingExpires;

    private sealed class HostedAccess
    {
        internal string Error, PendingCode;
    }

    private void ClearHostedAccess()
    {
        hostedAccessToken = hostedDeviceTicket = hostedPairingCode = null;
        hostedAccessExpires = hostedPairingExpires = 0;
    }

    private IEnumerator GetHostedAccess(Uri endpoint, Action<HostedAccess> done)
    {
        if (!IsHostedEndpoint(endpoint))
        {
            done(new HostedAccess { Error = "Set the hosted evaluator to its HTTPS /evaluate URL." });
            yield break;
        }

        string origin = endpoint.GetLeftPart(UriPartial.Authority);
        if (origin != hostedOrigin)
        {
            ClearHostedAccess();
            hostedOrigin = origin;
        }
        using (var health = UnityWebRequest.Get(origin + "/health"))
        {
            health.redirectLimit = 0;
            health.timeout = 8;
            yield return health.SendWebRequest();
            var info = health.result == UnityWebRequest.Result.Success
                ? ParseHostedReply(health.downloadHandler.text) : null;
            if (info?.Value<string>("service") != "itqan-gemini-evaluator" ||
                info.Value<string>("status") != "ok" ||
                info.Value<string>("authentication") != "device_pairing_v1" ||
                !(info["rubricVersions"] is JArray versions) ||
                !versions.Values<string>().Contains(OSCEV3Configuration.Version))
            {
                done(new HostedAccess { Error = "Hosted evaluator is unavailable or does not support V3 device pairing." });
                yield break;
            }
        }
        if (hostedAccessToken != null && Time.realtimeSinceStartupAsDouble < hostedAccessExpires)
        {
            done(new HostedAccess());
            yield break;
        }
        hostedAccessToken = null;

        if (hostedDeviceTicket != null && Time.realtimeSinceStartupAsDouble < hostedPairingExpires)
        {
            using var poll = MakeHostedPairingRequest(origin + "/auth/device/poll",
                new JObject { ["ticket"] = hostedDeviceTicket });
            yield return poll.SendWebRequest();
            if (poll.responseCode == 200)
            {
                var reply = ParseHostedReply(poll.downloadHandler.text);
                string token = reply?.Value<string>("accessToken");
                int.TryParse(reply?["expiresIn"]?.ToString(), out int ttl);
                if (reply?.Value<string>("status") == "authorized" && IsHostedToken(token) && ttl > 0 && ttl <= 7200)
                {
                    ClearHostedAccess();
                    hostedAccessToken = token;
                    hostedAccessExpires = Time.realtimeSinceStartupAsDouble + ttl;
                    done(new HostedAccess());
                    yield break;
                }
            }
            if (poll.responseCode == 202 || poll.responseCode == 429)
            {
                done(new HostedAccess { PendingCode = hostedPairingCode });
                yield break;
            }
            if (poll.responseCode != 404)
            {
                done(new HostedAccess { Error = "Could not check device approval. Retry evaluation." });
                yield break;
            }
        }

        ClearHostedAccess();
        using var start = MakeHostedPairingRequest(origin + "/auth/device/start", new JObject());
        yield return start.SendWebRequest();
        var pairingReply = start.responseCode == 201 ? ParseHostedReply(start.downloadHandler.text) : null;
        string code = pairingReply?.Value<string>("code");
        string ticket = pairingReply?.Value<string>("ticket");
        int.TryParse(pairingReply?["expiresIn"]?.ToString(), out int lifetime);
        if (code == null || !Regex.IsMatch(code, "^[A-F0-9]{8}$") ||
            !IsHostedToken(ticket) || lifetime <= 0 || lifetime > 600)
        {
            done(new HostedAccess { Error = "Could not start device pairing. Retry evaluation shortly." });
            yield break;
        }
        hostedDeviceTicket = ticket;
        hostedPairingCode = code;
        hostedPairingExpires = Time.realtimeSinceStartupAsDouble + lifetime;
        done(new HostedAccess { PendingCode = code });
    }

    private static bool IsHostedEndpoint(Uri endpoint) =>
        endpoint.Scheme == Uri.UriSchemeHttps && endpoint.AbsolutePath == "/evaluate" &&
        endpoint.UserInfo.Length == 0 && endpoint.Query.Length == 0 && endpoint.Fragment.Length == 0;

    private static bool IsHostedToken(string value) =>
        value != null && Regex.IsMatch(value, "^[a-zA-Z0-9_-]{43}$");

    private static JObject ParseHostedReply(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 4096) return null;
        try { return JObject.Parse(value); }
        catch (JsonException) { return null; }
    }

    private static UnityWebRequest MakeHostedPairingRequest(string url, JObject data)
    {
        var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(data.ToString(Formatting.None))),
            downloadHandler = new DownloadHandlerBuffer(),
            redirectLimit = 0, timeout = 8
        };
        request.SetRequestHeader("Content-Type", "application/json");
        request.SetRequestHeader("Accept", "application/json");
        return request;
    }
}
