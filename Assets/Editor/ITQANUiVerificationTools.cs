using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor-only helpers for visually verifying the ITQAN UI redesign in Play mode.
/// Fixtures are tagged "TEST FIXTURE" on screen. The cached-result loader reads a
/// previously saved V3 result from disk and publishes it through the evaluator's
/// existing presentation path; it never sends a network request.
/// </summary>
internal static class ITQANUiVerificationTools
{
    private const string Root = "ITQAN/UI Verification/";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static ITQANWelcomeUI Ui()
    {
        var ui = Object.FindFirstObjectByType<ITQANWelcomeUI>(FindObjectsInactive.Include);
        if (ui == null) Debug.LogWarning("ITQAN_UI_VERIFY: no ITQANWelcomeUI in the open scene.");
        return ui;
    }

    private static bool Playing()
    {
        if (Application.isPlaying) return true;
        Debug.LogWarning("ITQAN_UI_VERIFY: enter Play mode first.");
        return false;
    }

    private static void Go(string screen, int step = 0)
    {
        if (Playing()) Ui()?.EditorGoTo(screen, step);
    }

    private static void Invoke(string method)
    {
        if (!Playing()) return;
        var ui = Ui();
        typeof(ITQANWelcomeUI).GetMethod(method, Private)?.Invoke(ui, null);
    }

    [MenuItem(Root + "Go/Welcome")] private static void GoWelcome() => Go("welcome");
    [MenuItem(Root + "Go/Case Briefing")] private static void GoBriefing() => Go("briefing", 0);
    [MenuItem(Root + "Go/Instructions 1")] private static void GoInstructions1() => Go("briefing", 1);
    [MenuItem(Root + "Go/Instructions 2")] private static void GoInstructions2() => Go("briefing", 2);
    [MenuItem(Root + "Go/Instructions 3")] private static void GoInstructions3() => Go("briefing", 3);
    [MenuItem(Root + "Go/Instructions 4")] private static void GoInstructions4() => Go("briefing", 4);
    [MenuItem(Root + "Go/Begin Consultation")] private static void GoBegin() => Invoke("OnBeginStationPressed");
    [MenuItem(Root + "Go/Examination Menu")] private static void GoExam() => Go("exam");
    [MenuItem(Root + "Go/More Examinations")] private static void GoMore() => Go("more");
    [MenuItem(Root + "Go/ECG")] private static void GoEcg() => Go("ecg");
    [MenuItem(Root + "Go/Close Examination Menu")] private static void GoCloseExam() => Invoke("CloseExaminationMenu");
    [MenuItem(Root + "Go/Finish Confirmation")] private static void GoEnd() => Go("end");
    [MenuItem(Root + "Go/Confirm Finish (to reasoning)")] private static void GoConfirm() => Invoke("ConfirmEndStation");
    [MenuItem(Root + "Go/Evaluation Screen")] private static void GoCompletion() => Go("completion");
    [MenuItem(Root + "Go/Feedback")] private static void GoFeedback() => Go("feedback");

    private static void Fixture(string state)
    {
        if (Playing()) Ui()?.EditorEvaluationFixture(state);
    }

    [MenuItem(Root + "Fixture/Pairing Required")] private static void FxPairing() => Fixture("pairing");
    [MenuItem(Root + "Fixture/Pairing Expired")] private static void FxExpired() => Fixture("expired");
    [MenuItem(Root + "Fixture/Checking Approval")] private static void FxChecking() => Fixture("checking");
    [MenuItem(Root + "Fixture/Connecting")] private static void FxConnecting() => Fixture("connecting");
    [MenuItem(Root + "Fixture/Processing")] private static void FxProcessing() => Fixture("processing");
    [MenuItem(Root + "Fixture/Retrying")] private static void FxRetrying() => Fixture("retrying");
    [MenuItem(Root + "Fixture/Failed")] private static void FxFailed() => Fixture("failed");

    [MenuItem(Root + "Fixture/Subtitles")]
    private static void FxSubtitles()
    {
        if (Playing()) Ui()?.EditorSubtitleFixture();
    }

    [MenuItem(Root + "Load Cached V3 Result (no network)")]
    private static void LoadCachedResult() => LoadCachedResultAt(0);

    private static int cachedResultCursor;

    /// <summary>Steps through every cached V3 result, newest first, one per click.</summary>
    [MenuItem(Root + "Load Next Cached V3 Result (no network)")]
    private static void LoadNextCachedResult() => LoadCachedResultAt(++cachedResultCursor);

    [MenuItem(Root + "Comfort/Toggle Reduced Motion")]
    private static void ToggleReducedMotion()
    {
        ITQANFeedback.ReducedMotion = !ITQANFeedback.ReducedMotion;
        Debug.Log("ITQAN_UI_VERIFY: reduced motion " + (ITQANFeedback.ReducedMotion ? "ON" : "OFF"));
    }

    [MenuItem(Root + "Comfort/Toggle UI Sounds")]
    private static void ToggleSounds()
    {
        ITQANFeedback.SoundsEnabled = !ITQANFeedback.SoundsEnabled;
        Debug.Log("ITQAN_UI_VERIFY: UI sounds " + (ITQANFeedback.SoundsEnabled ? "ON" : "OFF"));
    }

    [MenuItem(Root + "Comfort/Toggle Haptics")]
    private static void ToggleHaptics()
    {
        ITQANFeedback.HapticsEnabled = !ITQANFeedback.HapticsEnabled;
        Debug.Log("ITQAN_UI_VERIFY: haptics " + (ITQANFeedback.HapticsEnabled ? "ON" : "OFF"));
    }

    private static void LoadCachedResultAt(int index)
    {
        if (!Playing()) return;
        var ui = Ui();
        var evaluator = Object.FindFirstObjectByType<OSCEEvaluatorController>(FindObjectsInactive.Include);
        if (ui == null || evaluator == null) return;

        string folderName = typeof(OSCEEvaluatorController).GetField("outputFolderName", Private)
            ?.GetValue(evaluator) as string ?? "OSCEEvaluationResults";
        string folder = Path.Combine(Application.persistentDataPath, folderName, "V3");
        string[] files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.result.json").OrderByDescending(File.GetLastWriteTimeUtc).ToArray()
            : new string[0];
        if (index == 0) cachedResultCursor = 0;
        string file = files.Length > 0 ? files[index % files.Length] : null;
        if (file == null)
        {
            Debug.LogWarning("ITQAN_UI_VERIFY: no cached V3 result in " + folder);
            return;
        }

        var result = JObject.Parse(File.ReadAllText(file))["result"]?.ToObject<OSCEV3Result>();
        if (result == null || result.rubricId != OSCEV3Configuration.Load().RubricId)
        {
            Debug.LogWarning("ITQAN_UI_VERIFY: cached result is not a V3 result: " + file);
            return;
        }
        ui.EditorShowCompletion();
        typeof(OSCEEvaluatorController).GetMethod("PublishV3", Private)
            ?.Invoke(evaluator, new object[] { OSCEV3Configuration.Load(), result });
        Debug.Log("ITQAN_UI_VERIFY: published cached V3 result " + Path.GetFileName(file) + " total=" + result.total +
                  " (no network request).");
    }

    // ------------------------------------------------------------ portrait

    [MenuItem(Root + "Capture Patient Portrait")]
    private static void CapturePortrait()
    {
        var flow = Object.FindFirstObjectByType<OSCESimulationFlow>(FindObjectsInactive.Include);
        GameObject patient = flow != null ? flow.patientRoot : null;
        if (patient == null)
        {
            Debug.LogWarning("ITQAN_UI_VERIFY: OSCESimulationFlow.patientRoot is not assigned.");
            return;
        }

        bool wasActive = patient.activeSelf;
        if (!wasActive) patient.SetActive(true);
        Animator animator = patient.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.isHuman);
        Transform head = animator != null ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (head == null)
        {
            if (!wasActive) patient.SetActive(false);
            Debug.LogWarning("ITQAN_UI_VERIFY: no humanoid head bone found under the patient.");
            return;
        }

        Vector3 forward = Vector3.ProjectOnPlane(animator.transform.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        Vector3 focus = head.position + Vector3.down * 0.1f;

        var cameraObject = new GameObject("ITQAN Portrait Camera") { hideFlags = HideFlags.HideAndDontSave };
        var camera = cameraObject.AddComponent<Camera>();
        camera.fieldOfView = 24f;
        camera.nearClipPlane = 0.05f;
        camera.clearFlags = CameraClearFlags.Skybox;
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0) camera.cullingMask &= ~(1 << uiLayer);
        cameraObject.transform.position = focus + forward * 1.55f + Vector3.up * 0.05f;
        cameraObject.transform.rotation = Quaternion.LookRotation(focus - cameraObject.transform.position, Vector3.up);

        const int width = 432, height = 512;
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        camera.targetTexture = target;
        camera.Render();
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = target;
        var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
        texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        texture.Apply();
        RenderTexture.active = previous;
        camera.targetTexture = null;

        string path = "Assets/Resources/ITQANUI/PatientPortrait.png";
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(cameraObject);
        if (!wasActive) patient.SetActive(false);
        AssetDatabase.ImportAsset(path);
        Debug.Log("ITQAN_UI_VERIFY: patient portrait saved to " + path);
    }
}
