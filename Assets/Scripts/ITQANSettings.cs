using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ITQAN user settings, shared by every scene (home, tutorial, case).
/// Saved on the device (PlayerPrefs) and applied automatically:
///   Master volume  -> AudioListener.volume (everything the user hears)
///   Patient voice  -> the virtual patient's (Convai character's) audio sources
///   Subtitles      -> the consultation subtitle bar
/// </summary>
public static class ITQANSettings
{
    private const string MasterKey = "itqan.settings.masterVolume";
    private const string PatientKey = "itqan.settings.patientVoice";
    private const string SubtitlesKey = "itqan.settings.subtitles";

    private static float masterVolume = 1f, patientVoice = 1f;
    private static bool subtitles = true, loaded;

    /// <summary>Raised whenever any setting changes.</summary>
    public static event Action Changed;

    public static float MasterVolume
    {
        get { Load(); return masterVolume; }
        set { Load(); masterVolume = Mathf.Clamp01(value); Save(); }
    }

    public static float PatientVoice
    {
        get { Load(); return patientVoice; }
        set { Load(); patientVoice = Mathf.Clamp01(value); Save(); }
    }

    public static bool Subtitles
    {
        get { Load(); return subtitles; }
        set { Load(); subtitles = value; Save(); }
    }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MasterKey, 1f));
        patientVoice = Mathf.Clamp01(PlayerPrefs.GetFloat(PatientKey, 1f));
        subtitles = PlayerPrefs.GetInt(SubtitlesKey, 1) == 1;
    }

    private static void Save()
    {
        PlayerPrefs.SetFloat(MasterKey, masterVolume);
        PlayerPrefs.SetFloat(PatientKey, patientVoice);
        PlayerPrefs.SetInt(SubtitlesKey, subtitles ? 1 : 0);
        PlayerPrefs.Save();
        ApplyAudio();
        Changed?.Invoke();
    }

    // ------------------------------------------------------------- applying

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        Load();
        var runner = new GameObject("ITQAN Settings") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(runner);
        runner.AddComponent<Runner>();
        ApplyAudio();
    }

    private static Type convaiCharacterType;
    private static bool searchedConvaiType;
    private static readonly List<AudioSource> sources = new List<AudioSource>();

    public static void ApplyAudio()
    {
        AudioListener.volume = MasterVolume;

        if (!searchedConvaiType)
        {
            searchedConvaiType = true;
            convaiCharacterType = Type.GetType("Convai.Runtime.Components.ConvaiCharacter, Convai.Runtime");
        }
        if (convaiCharacterType == null) return;

        // The patient's voice is played through audio sources the Convai SDK
        // creates on the character at runtime, so this is re-applied regularly.
        foreach (UnityEngine.Object character in UnityEngine.Object.FindObjectsByType(convaiCharacterType,
                     FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!(character is Component component)) continue;
            component.GetComponentsInChildren(true, sources);
            foreach (AudioSource source in sources)
            {
                // Heart and lung sounds are examination audio, not the patient's voice.
                if (source.GetComponent<AuscultationManager>() != null) continue;
                if (source.clip != null && source.clip.name.StartsWith("Simulated")) continue;
                source.volume = PatientVoice;
            }
        }
        sources.Clear();
    }

    private sealed class Runner : MonoBehaviour
    {
        private float next;

        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyAudio();

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.5f;
            ApplyAudio();
        }
    }
}
