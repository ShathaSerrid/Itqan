using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class OSCEEvaluatorController
{
    [SerializeField, Tooltip("HTTPS evaluator for Quest or shared use. Leave empty for desktop loopback.")]
    private string v3BackendUrl;
    private OSCEEvaluationSessionRecord v3Session;
    private string V3Output => Path.Combine(Application.persistentDataPath, outputFolderName, "V3");
    private static System.Diagnostics.Process localEvaluatorProcess;

    internal bool HasSavedV3Session() => FindSavedV3Session() != null;

    internal void RetryV3Evaluation()
    {
        if (backendRoutine != null) return;
        OSCEEvaluationSessionRecord source = v3Session != null && OwnsLocalSession(v3Session)
            ? v3Session : FindSavedV3Session();
        if (source == null)
        {
            SetSafeError("No completed V3 consultation was found on this device.");
            return;
        }
        StartV3Evaluation(source, true);
    }

    private bool OwnsLocalSession(OSCEEvaluationSessionRecord session) =>
        UsesHostedAccount ? AccountScope != null && session.localAccountScope == AccountScope
            : string.IsNullOrEmpty(session.localAccountScope);

    private OSCEEvaluationSessionRecord FindSavedV3Session()
    {
        string folder = Path.Combine(Application.persistentDataPath, "OSCEEvaluationSessions");
        if (UsesHostedAccount)
        {
            if (AccountScope == null || AccountRole != "student") return null;
            folder = Path.Combine(folder, AccountScope);
        }
        if (!Directory.Exists(folder)) return null;
        try
        {
            foreach (string file in Directory.GetFiles(folder, "osce_session_*.json")
                         .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var session = JsonUtility.FromJson<OSCEEvaluationSessionRecord>(File.ReadAllText(file));
                if (session?.rubricVersion == OSCEV3Configuration.Version && OwnsLocalSession(session) &&
                    session.completionStatus == "completed" && !session.editorOnlyTestData)
                    return session;
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            Debug.LogWarning("Could not read a saved evaluator session.");
        }
        return null;
    }

    private void StartV3Evaluation(OSCEEvaluationSessionRecord session, bool retry)
    {
        if (backendRoutine != null || session.editorOnlyTestData ||
            session.completionStatus != "completed") return;
        v3Session = session;
        backendRoutine = StartCoroutine(EvaluateV3(session, retry));
    }

    private IEnumerator EvaluateV3(OSCEEvaluationSessionRecord session, bool retry)
    {
        // Yield once so synchronous validation failures can clear the stored coroutine.
        yield return null;
        OSCECaseProfile patientCase = OSCECaseProfile.ForScene(gameObject.scene.path);
        if (patientCase != null && !patientCase.ready && !Application.isEditor)
        {
            // Draft cases can be tried on the laptop, but never give a student a grade.
            FinishV3Error(session, "This case is waiting for clinician approval, so it was not graded.");
            yield break;
        }
        var config = OSCEV3Configuration.Load();
        if (!Guid.TryParse(session.sessionId, out _) ||
            !OSCEEvidenceValidator.CaseIdsMatch(config.rubric.caseId, session.caseId))
        {
            FinishV3Error(session, "The saved V3 session identifiers are invalid.");
            yield break;
        }
        JObject input = JObject.FromObject(session);
        string inputHash;
        using (SHA256 sha = SHA256.Create())
            inputHash = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(input.ToString(Formatting.None))));
        string resultFile = V3File(session, "result");
        feedbackUi?.ShowV3Retry(false);
        if (!UsesHostedAccount && OwnsLocalSession(session) &&
            TryLoadV3Result(resultFile, inputHash, out OSCEV3Result saved))
        {
            backendRoutine = null;
            PublishV3(config, saved);
            yield break;
        }

        WriteV3State(session, "saved", null);
        WriteV3State(session, retry ? "retrying" : "queued", null);
        feedbackUi?.SetFeedbackLoading();
        feedbackUi?.SetEvaluationStage(retry ? "retrying" : "connecting");
        string url = ResolveV3Url();
        if (!IsValidBackendUrl(url, out string urlError))
        {
            FinishV3Error(session, urlError);
            yield break;
        }
        var endpoint = new Uri(url);
        bool useHosted = !endpoint.IsLoopback;
        if (!useHosted)
        {
            string readinessError = null;
            yield return EnsureLocalBackend(url, message => readinessError = message);
            if (readinessError != null)
            {
                FinishV3Error(session, readinessError);
                yield break;
            }
        }
        else if (UsesHostedAccount)
        {
            string error = null;
            yield return EnsureAccount(message => error = message);
            if (error != null)
            {
                FinishV3Error(session, error);
                if (!AccountRemembered)
                    feedbackUi?.PromptForEvaluatorSignIn(this, RetryV3Evaluation, error);
                yield break;
            }
            if (AccountRole != "student" || !OwnsLocalSession(session))
            {
                FinishV3Error(session, "Sign in with the student account that saved this consultation.");
                yield break;
            }
        }
        else
        {
            if (!OwnsLocalSession(session))
            {
                FinishV3Error(session, "Use the original student account to resume this consultation.");
                yield break;
            }
            HostedAccess access = null;
            yield return GetHostedAccess(endpoint, result => access = result);
            if (access == null || access.Error != null)
            {
                FinishV3Error(session, access?.Error ?? "Hosted evaluator authentication failed.");
                yield break;
            }
            if (access.PendingCode != null)
            {
                backendRoutine = null;
                WriteV3State(session, "queued", "Waiting for device approval.");
                feedbackUi?.ShowPairingRequired(access.PendingCode,
                    hostedPairingExpires - Time.realtimeSinceStartupAsDouble);
                feedbackUi?.ShowV3Retry(true);
                yield break;
            }
        }
        WriteV3State(session, "processing", null);
        feedbackUi?.SetEvaluationStage("processing");
        var body = new JObject
        {
            ["schemaVersion"] = "1.0.0", ["rubricSchemaVersion"] = OSCEV3Configuration.Version,
            ["rubricId"] = config.RubricId, ["sessionId"] = session.sessionId,
            ["session"] = input
        };
        bool retriedAuthorization = false;
        bool readSavedResult = retry && useHosted && UsesHostedAccount;
        bool resumeSavedJob = false;
        while (true)
        {
            // The account owns the original server input even if Unity reconstructed it on restart.
            string savedRoute = "/evaluations/" + Uri.EscapeDataString(session.sessionId);
            string requestUrl = readSavedResult || resumeSavedJob
                ? new Uri(endpoint, savedRoute + (resumeSavedJob ? "/retry" : "")).AbsoluteUri : url;
            using var request = new UnityWebRequest(requestUrl,
                readSavedResult ? UnityWebRequest.kHttpVerbGET : UnityWebRequest.kHttpVerbPOST);
            if (!readSavedResult && !resumeSavedJob)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Formatting.None)));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Accept", "application/json");
            if (useHosted) request.SetRequestHeader("Authorization", "Bearer " +
                (UsesHostedAccount ? accountAccess : hostedAccessToken));
            request.redirectLimit = 0;
            request.timeout = Mathf.Max(backendTimeoutSeconds, 360);
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                if ((readSavedResult || resumeSavedJob) && request.responseCode == 404)
                {
                    // Older servers and genuinely unsent sessions can still use the original POST.
                    resumeSavedJob = readSavedResult;
                    readSavedResult = false;
                    continue;
                }
                if (useHosted && request.responseCode == 401)
                {
                    if (UsesHostedAccount)
                    {
                        if (!retriedAuthorization)
                        {
                            retriedAuthorization = true;
                            string error = null;
                            yield return EnsureAccount(message => error = message, forceRefresh: true);
                            if (error == null && OwnsLocalSession(session)) continue;
                            FinishV3Error(session, error ?? "Sign in with the original student account.");
                            if (!AccountRemembered)
                                feedbackUi?.PromptForEvaluatorSignIn(this, RetryV3Evaluation, error);
                            yield break;
                        }
                        FinishV3Error(session, "Your sign-in expired. Sign in as the student who saved this consultation.");
                        yield break;
                    }
                    ClearHostedAccess();
                    FinishV3Error(session, "Hosted sign-in expired. Select Retry Evaluation to pair again.");
                    yield break;
                }
                FinishV3Error(session, useHosted
                    ? SafeHostedEvaluationError(request.responseCode, request.downloadHandler.text)
                    : SafeBackendError(request.responseCode, request.downloadHandler.text));
                yield break;
            }
            if (!TryValidateV3Response(config, session, request.downloadHandler.text,
                    out OSCEV3Result result, out JObject response))
            {
                FinishV3Error(session, "The evaluator returned invalid or untraceable V3 evidence.");
                yield break;
            }
            OSCEFeedbackData authoritative = null;
            if (response["authoritativeAssessment"] != null &&
                !TryReadAuthoritativeV3(response["authoritativeAssessment"], result, out authoritative))
            {
                FinishV3Error(session, "The saved server result did not match this station's verified scoring policy.");
                yield break;
            }
            try
            {
                if (!UsesHostedAccount)
                    WriteV3File(resultFile, new JObject
                    {
                        ["inputSha256"] = inputHash, ["result"] = JObject.FromObject(result),
                        ["usage"] = response["usage"], ["metadata"] = response["metadata"]
                    });
            }
            catch (IOException)
            {
                Debug.LogWarning("V3 result could not be cached locally.");
            }
            catch (UnauthorizedAccessException)
            {
                Debug.LogWarning("V3 result cache directory is not writable.");
            }
            WriteV3State(session, result.state, null);
            backendRoutine = null;
            if (authoritative == null) PublishV3(config, result);
            else
            {
                feedbackUi?.ReceiveEvaluationResults(authoritative);
                feedbackUi?.ShowV3Retry(false);
            }
            yield break;
        }
    }

    private static bool TryReadAuthoritativeV3(JToken token, OSCEV3Result verified, out OSCEFeedbackData feedback)
    {
        feedback = null;
        if (!(token is JObject server) || !Guid.TryParse(server.Value<string>("id"), out _) ||
            verified.state != "completed" || !(server["score"] is JObject score) ||
            !(server["feedback"] is JObject presentation))
            return false;
        try
        {
            // The hosted Node/JSON response carries IEEE 754 numbers. Compare the independently
            // calculated decimal score at that same wire precision, including nested criteria.
            JObject wireVerified = JObject.Parse(JObject.FromObject(verified).ToString(Formatting.None));
            if (!SameV3WireScore(score, wireVerified)) return false;
            var result = presentation.ToObject<OSCEFeedbackData>();
            if (result == null || !result.hasValidatedFinalScore || result.assessmentStatus != "VALIDATED" ||
                result.passFail != verified.grade || result.totalScore != (float)verified.total.Value ||
                result.categoryScores == null || result.categoryScores.Count != verified.categories.Count)
                return false;
            for (int index = 0; index < result.categoryScores.Count; index++)
            {
                var actual = result.categoryScores[index];
                var expected = verified.categories[index];
                if (actual == null || actual.label != expected.label ||
                    actual.earnedPoints != (float)expected.normalized.Value || actual.maxPoints != (float)expected.maximum)
                    return false;
            }
            feedback = result;
            return true;
        }
        catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is InvalidOperationException)
        {
            return false;
        }
    }

    private static bool SameV3WireScore(JToken actual, JToken expected)
    {
        bool actualNumber = actual.Type == JTokenType.Integer || actual.Type == JTokenType.Float;
        bool expectedNumber = expected.Type == JTokenType.Integer || expected.Type == JTokenType.Float;
        if (actualNumber && expectedNumber) return actual.Value<double>() == expected.Value<double>();
        if (actual is JObject actualObject && expected is JObject expectedObject)
            return actualObject.Count == expectedObject.Count && actualObject.Properties().All(property =>
                expectedObject.TryGetValue(property.Name, out JToken value) && SameV3WireScore(property.Value, value));
        if (actual is JArray actualArray && expected is JArray expectedArray)
            return actualArray.Count == expectedArray.Count &&
                actualArray.Zip(expectedArray, SameV3WireScore).All(matches => matches);
        return JToken.DeepEquals(actual, expected);
    }

    private static bool TryValidateV3Response(OSCEV3Configuration config, OSCEEvaluationSessionRecord session,
        string json, out OSCEV3Result result, out JObject response)
    {
        result = null;
        response = null;
        try
        {
            response = JObject.Parse(json);
            if (!(response["evidence"] is JObject evidence) || !(evidence["assessments"] is JArray items))
                return false;
            var rubric = config.Description(true, true);
            if (response.Value<bool>("partial"))
            {
                var included = new HashSet<string>(items.Select(item => item.Value<string>("criterionId")));
                foreach (var category in rubric.categories) category.items.RemoveAll(item => !included.Contains(item.id));
                rubric.categories.RemoveAll(category => category.items.Count == 0);
            }
            var validated = OSCEEvidenceValidator.ValidateJson(evidence.ToString(Formatting.None), rubric, session);
            if (!validated.IsValid || validated.Value.assessments.Count == 0) return false;
            result = OSCEV3Scorer.Score(config, session, validated.Value);
            return true;
        }
        catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is InvalidOperationException)
        {
            return false;
        }
    }

    private void PublishV3(OSCEV3Configuration config, OSCEV3Result result)
    {
        var rubric = config.Description(false, false);
        var evidence = new OSCEEvidenceExtractionResult
        {
            rubricId = result.rubricId, sessionId = result.sessionId, safetyFlags = result.safetyFlags,
            assessments = result.categories.SelectMany(c => c.criteria).Select(item =>
                new OSCECriterionAssessment
                {
                    criterionId = item.id,
                    rating = item.status == "not_applicable" || item.status == "technical_failure"
                        ? "insufficient_evidence" : item.status,
                    feedbackClassification = item.feedbackClassification ?? (item.status switch
                    {
                        "met" => "demonstrated_strength", "partially_met" => "partial_performance",
                        "not_applicable" => "unassessable", "technical_failure" => "technical_limitation",
                        _ => "omitted_requirement"
                    }),
                    explanation = item.reason, evidence = item.evidence
                }).ToList()
        };
        var score = new OSCEScoreResult { assessmentStatus = result.state, safetyFlags = result.safetyFlags };
        OSCEFeedbackData feedback = BuildFeedback(rubric, evidence, score, false);
        feedback.assessmentStatus = result.state == "completed" ? "VALIDATED" : result.state.ToUpperInvariant();
        feedback.hasValidatedFinalScore = result.grade != null;
        feedback.totalScore = (float)(result.total ?? 0m);
        feedback.passFail = result.grade;
        feedback.statusMessage = result.state == "completed" ? null : result.total.HasValue
            ? $"Provisional score: {result.total:0.##}/100. Assessment evidence is incomplete."
            : "Assessment evidence is incomplete. Review the breakdown and retry evaluation.";
        // Every rubric category is listed, in rubric order. A category without a mark is still
        // shown (as "Not scored") so the student sees all five areas, not just the marked ones.
        feedback.categoryScores = result.categories
            .Select(c => new OSCEFeedbackCategoryScore
            {
                label = c.label, earnedPoints = (float)(c.normalized ?? 0m), maxPoints = (float)c.maximum,
                scored = c.normalized.HasValue
            }).ToList();
        feedbackUi?.ReceiveEvaluationResults(feedback);
        feedbackUi?.ShowV3Retry(result.state != "completed");
    }

    private string ResolveV3Url()
    {
        string configured = Environment.GetEnvironmentVariable("ITQAN_EVALUATOR_URL");
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        if (!string.IsNullOrWhiteSpace(v3BackendUrl)) return v3BackendUrl.Trim();
        if (Application.platform == RuntimePlatform.Android) return null;
        if (Uri.TryCreate(backendUrl, UriKind.Absolute, out Uri historical) && !historical.IsLoopback)
            return backendUrl;
        return "http://127.0.0.1:8788/evaluate";
    }

    private static IEnumerator EnsureLocalBackend(string url, Action<string> completed)
    {
        if (Application.platform != RuntimePlatform.WindowsEditor &&
            Application.platform != RuntimePlatform.WindowsPlayer)
        {
            completed("Use a hosted HTTPS evaluator on this platform.");
            yield break;
        }
        var target = new Uri(url);
        string health = new Uri(target, "/health").AbsoluteUri;
        bool launchAttempted = false;
        float deadline = Time.realtimeSinceStartup + 12f;
        while (Time.realtimeSinceStartup < deadline)
        {
            using var request = UnityWebRequest.Get(health);
            request.timeout = 2;
            request.redirectLimit = 0;
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success)
            {
                completed(CheckV3Health(request.downloadHandler.text));
                yield break;
            }
            if (request.responseCode != 0)
            {
                completed("Another service is responding on the evaluator port.");
                yield break;
            }
            if (!launchAttempted)
            {
                launchAttempted = true;
                string error = LaunchLocalBackend(target.Port);
                if (error != null)
                {
                    completed(error);
                    yield break;
                }
            }
            yield return new WaitForSecondsRealtime(0.35f);
        }
        completed("The local evaluator did not become ready. Check Node.js and the encrypted Gemini setup.");
    }

    private static string CheckV3Health(string text)
    {
        try
        {
            JObject health = JObject.Parse(text);
            if (health.Value<string>("service") != "itqan-gemini-evaluator" ||
                !(health["rubricVersions"] is JArray versions) ||
                !versions.Values<string>().Contains(OSCEV3Configuration.Version))
                return "The service on the evaluator port does not support V3.";
            return health.Value<bool>("apiKeyConfigured") ? null :
                "Configure the local evaluator Gemini credential, then retry.";
        }
        catch (JsonException) { return "The evaluator port returned an invalid health response."; }
    }

    private static string LaunchLocalBackend(int port)
    {
        try
        {
            if (localEvaluatorProcess != null && !localEvaluatorProcess.HasExited) return null;
            string root = Directory.GetParent(Application.dataPath).FullName;
            string script = Path.Combine(root, "EvaluatorBackend", "server.mjs");
            if (!File.Exists(script)) return "Install the evaluator backend alongside the desktop project or build.";
            var info = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "node.exe", Arguments = "\"" + script + "\"",
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true
            };
            info.EnvironmentVariables["ITQAN_EVALUATOR_PORT"] = port.ToString();
            localEvaluatorProcess = System.Diagnostics.Process.Start(info);
            return localEvaluatorProcess == null ? "Could not start the local evaluator." : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException ||
                                  ex is UnauthorizedAccessException || ex is InvalidOperationException)
        {
            return "Could not start the local evaluator. Verify that Node.js is installed and on PATH.";
        }
    }

    private void FinishV3Error(OSCEEvaluationSessionRecord session, string error)
    {
        backendRoutine = null;
        WriteV3State(session, "failed", error);
        SetSafeError(error + " You can use Retry Evaluation for this saved consultation.");
        feedbackUi?.ShowV3Retry(true);
    }

    private static string SafeHostedEvaluationError(long status, string response)
    {
        switch (SafeBackendErrorCode(response))
        {
            case "approval_required":
                return "Your instructor must approve your student account before this assessment can be scored.";
            case "evaluation_budget_exhausted":
                return "ITQAN has reached its evaluation spending limit. Ask your instructor when you can retry.";
        }
        return status switch
        {
            0 => "Could not connect to ITQAN. Check your internet connection.",
            401 => "Your sign-in expired. Sign in again with your student account.",
            403 => "This account cannot access the assessment. Use the original student account and check your approval status.",
            409 => "This assessment could not be resumed with the current session details.",
            429 => "ITQAN is temporarily busy. Wait a moment before retrying.",
            502 or 503 or 504 => "The evaluation service is temporarily unavailable.",
            _ => "The evaluation could not be processed."
        };
    }

    private string V3File(OSCEEvaluationSessionRecord session, string name) =>
        Path.Combine(string.IsNullOrEmpty(session.localAccountScope) ? V3Output
            : Path.Combine(V3Output, session.localAccountScope), session.sessionId + "." + name + ".json");

    private void WriteV3State(OSCEEvaluationSessionRecord session, string state, string message)
    {
        if (!Guid.TryParse(session.sessionId, out _)) return;
        try
        {
            WriteV3File(V3File(session, "state"), new JObject
            {
                ["schemaVersion"] = OSCEV3Configuration.Version, ["sessionId"] = session.sessionId,
                ["state"] = state, ["updatedAtUtc"] = DateTime.UtcNow.ToString("O"), ["message"] = message
            });
        }
        catch (IOException) { Debug.LogWarning("V3 evaluation status could not be saved."); }
        catch (UnauthorizedAccessException) { Debug.LogWarning("V3 evaluation status directory is not writable."); }
    }

    private static void WriteV3File(string file, JObject contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temporary = file + ".tmp";
        File.WriteAllText(temporary, contents.ToString(Formatting.Indented));
        if (File.Exists(file)) File.Replace(temporary, file, null);
        else File.Move(temporary, file);
    }

    private static bool TryLoadV3Result(string file, string hash, out OSCEV3Result result)
    {
        result = null;
        if (!File.Exists(file)) return false;
        try
        {
            var cached = JObject.Parse(File.ReadAllText(file));
            if (cached.Value<string>("inputSha256") != hash) return false;
            result = cached["result"]?.ToObject<OSCEV3Result>();
            return OSCEV3Configuration.IsV3(result?.rubricId) && result.state == "completed";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
        {
            return false;
        }
    }
}
