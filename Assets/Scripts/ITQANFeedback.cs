using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Shared, restrained interaction feedback for ITQAN: controller haptics,
/// two quiet procedural UI sounds and the student's comfort preferences.
/// Following Meta's haptics guidance, every pulse is short, paired with a
/// visual change, never continuous, and can be switched off.
/// Feedback is presentation only and never gates or delays an action.
/// </summary>
public static class ITQANFeedback
{
    public enum Strength { Tap, Confirm, Success }

    private const string ReducedMotionKey = "itqan.ui.reducedMotion";
    private const string SoundsKey = "itqan.ui.sounds";
    private const string HapticsKey = "itqan.ui.haptics";

    public static bool ReducedMotion
    {
        get => PlayerPrefs.GetInt(ReducedMotionKey, 0) == 1;
        set => PlayerPrefs.SetInt(ReducedMotionKey, value ? 1 : 0);
    }

    public static bool SoundsEnabled
    {
        get => PlayerPrefs.GetInt(SoundsKey, 1) == 1;
        set => PlayerPrefs.SetInt(SoundsKey, value ? 1 : 0);
    }

    public static bool HapticsEnabled
    {
        get => PlayerPrefs.GetInt(HapticsKey, 1) == 1;
        set => PlayerPrefs.SetInt(HapticsKey, value ? 1 : 0);
    }

    /// <summary>
    /// Set by the station UI: returns true while the patient is speaking, the
    /// microphone is open or an auscultation sound may be playing. UI sounds are
    /// then skipped so they never mask clinical audio or speech capture.
    /// </summary>
    public static Func<bool> AudioQuietRequested;

    private static AudioSource source;
    private static AudioClip tapClip, successClip;
    private static float lastTapTime = -1f;

    /// <summary>Haptic on the controller that pressed a UI element (XR ray only).</summary>
    public static void Pulse(PointerEventData eventData, Strength strength)
    {
        if (!HapticsEnabled || !(eventData is TrackedDeviceEventData tracked)) return;
        if (tracked.interactor is XRBaseInputInteractor interactor)
        {
            GetPulse(strength, out float amplitude, out float duration);
            interactor.SendHapticImpulse(amplitude, duration);
        }
    }

    /// <summary>Brief pulse on both controllers for rare completion events.</summary>
    public static void PulseBothHands(Strength strength)
    {
        if (!HapticsEnabled || !XRSettings.isDeviceActive) return;
        GetPulse(strength, out float amplitude, out float duration);
        SendTo(XRNode.LeftHand, amplitude, duration);
        SendTo(XRNode.RightHand, amplitude, duration);
    }

    private static void SendTo(XRNode node, float amplitude, float duration)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid && device.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0u, amplitude, duration);
    }

    private static void GetPulse(Strength strength, out float amplitude, out float duration)
    {
        switch (strength)
        {
            case Strength.Success: amplitude = 0.42f; duration = 0.07f; break;
            case Strength.Confirm: amplitude = 0.28f; duration = 0.045f; break;
            default: amplitude = 0.16f; duration = 0.025f; break;
        }
    }

    public static void PlayTap()
    {
        // Rate-limited so rapid navigation never stacks clicks.
        if (Time.unscaledTime - lastTapTime < 0.08f) return;
        lastTapTime = Time.unscaledTime;
        Play(tapClip ??= MakeTap(), 0.10f);
    }

    public static void PlaySuccess() => Play(successClip ??= MakeChime(), 0.13f);

    private static void Play(AudioClip clip, float volume)
    {
        if (!SoundsEnabled || clip == null || !Application.isPlaying) return;
        if (AudioQuietRequested != null && AudioQuietRequested()) return;
        if (source == null)
        {
            var host = new GameObject("ITQAN UI Audio") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.priority = 200; // lower priority than speech and clinical audio
        }
        source.PlayOneShot(clip, volume);
    }

    // Short, soft procedural sounds: no audio assets or packages required.
    private static AudioClip MakeTap()
    {
        const int rate = 44100;
        int samples = (int)(rate * 0.035f);
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)rate;
            float envelope = Mathf.Exp(-t * 140f);
            data[i] = Mathf.Sin(2f * Mathf.PI * 1250f * t) * envelope * 0.6f;
        }
        var clip = AudioClip.Create("ITQAN Tap", samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip MakeChime()
    {
        const int rate = 44100;
        int samples = (int)(rate * 0.36f);
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)rate;
            float first = Mathf.Sin(2f * Mathf.PI * 659.25f * t) * Mathf.Exp(-t * 14f);
            float second = t > 0.09f
                ? Mathf.Sin(2f * Mathf.PI * 880f * (t - 0.09f)) * Mathf.Exp(-(t - 0.09f) * 11f)
                : 0f;
            float attack = Mathf.Clamp01(t / 0.006f);
            data[i] = (first * 0.5f + second * 0.45f) * attack * 0.6f;
        }
        var clip = AudioClip.Create("ITQAN Success", samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
