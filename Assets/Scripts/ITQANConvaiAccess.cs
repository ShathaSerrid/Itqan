using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Convai.Runtime;
using Convai.Runtime.Core.Configuration;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Connects the patient without a Convai key in the app. The ITQAN server holds the key
/// and gives each signed-in student a short-lived token for every connection.
/// Used only when Project Settings > Convai SDK > Auth Mode is "Auth Token".
/// In the Editor a locally saved key still works and takes priority.
/// </summary>
public sealed class ITQANConvaiAccess : MonoBehaviour, IConvaiAuthTokenProvider
{
    private const float TimeoutSeconds = 25f;
    private readonly ConcurrentQueue<TaskCompletionSource<AuthTokenResult>> waiting =
        new ConcurrentQueue<TaskCompletionSource<AuthTokenResult>>();

    /// <summary>Why the last attempt failed, in words for the student. Null after a success.</summary>
    internal static string Problem { get; private set; }

    /// <summary>The patient can be reached: by key while developing, by server token in a shared build.</summary>
    internal static bool Configured
    {
        get
        {
            ConvaiSettings settings = ConvaiSettings.Instance;
            return settings != null && (settings.AuthMode == ConvaiAuthMode.AuthToken || settings.HasApiKey);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        Problem = null;
        ConvaiSettings settings = ConvaiSettings.Instance;
        if (settings == null || settings.AuthMode != ConvaiAuthMode.AuthToken) return;
#if UNITY_EDITOR
        if (settings.HasApiKey) return; // the SDK's Editor-only provider uses the saved key
#endif
        var host = new GameObject("ITQAN Convai Access") { hideFlags = HideFlags.HideInHierarchy };
        DontDestroyOnLoad(host);
        ConvaiAuthTokenProviderRegistry.Register(host.AddComponent<ITQANConvaiAccess>());
    }

    private void OnDestroy()
    {
        ConvaiAuthTokenProviderRegistry.Unregister(this);
        while (waiting.TryDequeue(out var request)) request.TrySetCanceled();
    }

    public async Task<AuthTokenResult> GetTokenAsync(CancellationToken cancellationToken)
    {
        // May be called off the main thread; the web requests must run on it.
        var request = new TaskCompletionSource<AuthTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(() => request.TrySetCanceled()))
        {
            waiting.Enqueue(request);
            return await request.Task.ConfigureAwait(false);
        }
    }

    private void Update()
    {
        while (waiting.TryDequeue(out var request))
        {
            if (request.Task.IsCompleted) continue;
            StartCoroutine(Fetch(request));
            StartCoroutine(GiveUpLater(request));
        }
    }

    private static IEnumerator GiveUpLater(TaskCompletionSource<AuthTokenResult> request)
    {
        yield return new WaitForSecondsRealtime(TimeoutSeconds);
        if (!request.Task.IsCompleted) Fail(request, "The ITQAN server did not answer. Check the headset's Wi-Fi.");
    }

    private static void Fail(TaskCompletionSource<AuthTokenResult> request, string problem)
    {
        if (!request.TrySetResult(AuthTokenResult.Failed(problem))) return;
        Problem = problem;
        Debug.LogWarning("ITQAN_CONVAI_ACCESS: " + problem);
    }

    private static IEnumerator Fetch(TaskCompletionSource<AuthTokenResult> request)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string origin = null, access = null, problem = null;
            yield return OSCEEvaluatorController.ShareAccess(attempt > 0, (server, token, error) =>
            {
                origin = server;
                access = token;
                problem = error;
            });
            if (request.Task.IsCompleted) yield break;
            if (access == null)
            {
                Fail(request, problem ?? "Sign in to your ITQAN account to talk to the patient.");
                yield break;
            }

            using var web = new UnityWebRequest(origin + "/convai/token", UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes("{}")),
                downloadHandler = new DownloadHandlerBuffer(),
                redirectLimit = 0,
                timeout = 12
            };
            web.SetRequestHeader("Content-Type", "application/json");
            web.SetRequestHeader("Authorization", "Bearer " + access);
            yield return web.SendWebRequest();

            if (web.responseCode == 200)
            {
                string token = null;
                try { token = JObject.Parse(web.downloadHandler.text).Value<string>("apiAuthToken"); }
                catch (Exception) { /* reported below */ }
                if (string.IsNullOrWhiteSpace(token)) Fail(request, "The ITQAN server sent an invalid answer.");
                else if (request.TrySetResult(AuthTokenResult.Succeeded(token))) Problem = null;
                yield break;
            }
            if (web.responseCode == 401 && attempt == 0) continue; // expired: renew the sign-in once
            Fail(request, web.responseCode switch
            {
                0 => "The ITQAN server could not be reached. Check the headset's Wi-Fi.",
                401 => "Your sign-in ended. Go back to the home page and sign in again.",
                429 => "Too many connections right now. Trying again shortly.",
                404 => "The ITQAN server has not been updated for the patient connection yet.",
                503 => "The patient connection is not set up on the ITQAN server yet.",
                _ => "The ITQAN server could not connect the patient. Trying again shortly."
            });
            yield break;
        }
    }
}
