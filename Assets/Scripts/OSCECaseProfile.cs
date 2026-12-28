using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Everything that differs between patients, chosen by the open scene.
/// Case 1 (Michael Turner) uses the values written here. Every other case has one JSON file in
/// Assets/Resources/OSCECases; anything left out of that file falls back to Case 1.
/// A case with "ready": false stays out of the menu and cannot be graded.
/// </summary>
[Serializable]
public sealed class OSCECaseProfile
{
    public const string Case01Scene = "Assets/OSCE_Room_Patient.unity";

    public bool ready;
    public string scene;

    // Case menu
    public string number, title, specialty, patient, description, portrait;

    // Briefing. Empty keeps the text typed on the welcome screen.
    public string briefingPatient, briefingComplaint;

    // What the patient says by himself or herself about 15 seconds into the consultation.
    public string concern = "I'm worried these symptoms could mean something is wrong with my heart. " +
                            "I'm also worried about losing my job if I can't drive.";
    /// <summary>False for a patient without pain: no pained face and no hand on the chest.</summary>
    public bool hasChestPain = true;

    // Marking rules and station answers in Resources/EvaluatorConfig.
    public string rubricFile = "stable_angina_rubric_v3", stationFile = "stable_angina_case_v3";

    // Body sounds: "normal" or "mitral_stenosis"; "clear" or "crackles".
    public string heartSound = "normal", lungSound = "clear";

    // ECG. The tracing is a picture in Resources; empty keeps the one on the ECG cart.
    public string ecgTracing;
    public string ecgIntervals = "PR 160 ms  ·  QRS 92 ms  ·  QT/QTc 372/424 ms";
    public string ecgRhythm = "sinus rhythm";
    public string ecgReport = "Reference tracing: sinus rhythm with no acute ST-segment change at rest.";

    // Examination results
    public int heartRateBpm = 78;
    public int spO2Percent = 97;
    public string temperatureC = "36.8";
    public string bloodPressure = "152/92";
    /// <summary>Result text by examination: P01-P11, heart, heartPoint, lungs, leftLung, rightLung.</summary>
    public Dictionary<string, string> findings = new Dictionary<string, string>();

    private static List<OSCECaseProfile> all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => all = null;

    public static IReadOnlyList<OSCECaseProfile> All
    {
        get
        {
            if (all != null) return all;
            all = new List<OSCECaseProfile> { new OSCECaseProfile { ready = true, scene = Case01Scene } };
            foreach (TextAsset file in Resources.LoadAll<TextAsset>("OSCECases"))
            {
                try
                {
                    var profile = JsonConvert.DeserializeObject<OSCECaseProfile>(file.text);
                    if (profile == null || string.IsNullOrWhiteSpace(profile.scene)) continue;
                    profile.findings ??= new Dictionary<string, string>();
                    all.Add(profile);
                }
                catch (JsonException error)
                {
                    Debug.LogError("ITQAN case file " + file.name + " could not be read: " + error.Message);
                }
            }
            return all;
        }
    }

    public static OSCECaseProfile ForScene(string path)
    {
        foreach (OSCECaseProfile profile in All)
            if (profile.scene == path) return profile;
        return null;
    }

    /// <summary>The patient in the open scene. The tutorial and other scenes use Case 1.</summary>
    public static OSCECaseProfile Current => ForScene(SceneManager.GetActiveScene().path) ?? All[0];

    public static string Finding(string examination, string standard) =>
        Current.findings.TryGetValue(examination, out string text) && !string.IsNullOrWhiteSpace(text)
            ? text : standard;
}
