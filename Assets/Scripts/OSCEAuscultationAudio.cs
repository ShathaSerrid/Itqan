using UnityEngine;

/// <summary>Generates short, loopable training sounds for the examination zones.</summary>
internal static class OSCEAuscultationAudio
{
    private const int SampleRate = 22050;

    /// <summary>Zones: 0 aortic, 1 pulmonary, 2 tricuspid, 3 mitral.</summary>
    public static AudioClip Heart(int zone)
    {
        if (OSCECaseProfile.Current.heartSound == "mitral_stenosis") return MitralStenosis(zone);
        float period = 60f / OSCEPatientVitals.HeartRateBpm;
        var samples = new float[Mathf.RoundToInt(SampleRate * period)];
        for (int i = 0; i < samples.Length; i++)
        {
            float time = (float)i / SampleRate;
            samples[i] = Beat(time - 0.025f, 72f, 0.63f) +
                         Beat(time - 0.29f, 94f, 0.45f);
        }
        return CreateClip("Simulated heart sounds", samples);
    }

    public static AudioClip Lung(bool right)
    {
        const float period = 4.1f;
        var random = new System.Random(right ? 184 : 321);
        var samples = new float[Mathf.RoundToInt(SampleRate * period)];
        float low = 0f;
        float high = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            high += 0.19f * (noise - high);
            low += 0.025f * (noise - low);
            float time = (float)i / SampleRate;
            float inhale = BreathEnvelope(time, 0.10f, 1.66f);
            float exhale = BreathEnvelope(time, 1.88f, 1.77f);
            samples[i] = (high - low) * (0.53f * inhale + 0.32f * exhale);
        }
        if (OSCECaseProfile.Current.lungSound == "crackles") AddCrackles(samples, random);
        return CreateClip(right ? "Simulated right lung sounds" : "Simulated left lung sounds", samples);
    }

    /// <summary>
    /// Irregular beats (atrial fibrillation), loud first sound, opening snap just after the second,
    /// then a low rumble through diastole. The rumble belongs to the mitral area and fades elsewhere.
    /// </summary>
    private static AudioClip MitralStenosis(int zone)
    {
        float rumbleGain = zone == 3 ? 0.5f : zone == 2 ? 0.14f : 0.04f;
        float snapGain = zone == 3 ? 0.36f : zone == 2 ? 0.3f : 0.16f;
        float firstGain = zone >= 2 ? 0.95f : 0.62f;
        float[] gaps = { 0.82f, 1.24f, 0.74f, 1.02f, 1.38f, 0.8f, 1.1f, 0.9f, 1.28f, 0.72f }; // averages 1
        float mean = 60f / OSCEPatientVitals.HeartRateBpm, total = 0f;
        foreach (float gap in gaps) total += gap * mean;
        var samples = new float[Mathf.RoundToInt(SampleRate * total)];
        var random = new System.Random(77);
        float start = 0f;
        foreach (float gap in gaps)
        {
            float length = gap * mean, low = 0f, lower = 0f;
            int first = Mathf.RoundToInt(start * SampleRate);
            int count = Mathf.Min(Mathf.RoundToInt(length * SampleRate), samples.Length - first);
            const float second = 0.25f, snap = 0.325f;
            for (int i = 0; i < count; i++)
            {
                float time = (float)i / SampleRate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                low += 0.045f * (noise - low);
                lower += 0.012f * (low - lower);
                float since = time - snap - 0.02f, room = Mathf.Max(0.05f, length - snap - 0.05f);
                float rumble = since <= 0f ? 0f : Mathf.Clamp01(since / 0.04f) *
                    Mathf.Exp(-since * 2.2f) * Mathf.Clamp01((room - since) / 0.05f);
                float tone = Mathf.Sin(2f * Mathf.PI * 58f * time) + 0.6f * Mathf.Sin(2f * Mathf.PI * 83f * time + 0.7f);
                samples[first + i] = Mathf.Clamp(
                    Beat(time - 0.01f, 88f, firstGain) + Beat(time - second, 94f, 0.42f) +
                    0.55f * Beat(time - snap, 190f, snapGain) +
                    rumbleGain * rumble * ((low - lower) * 4.2f + 0.16f * tone), -0.98f, 0.98f);
            }
            start += length;
        }
        return CreateClip("Simulated mitral stenosis heart sounds", samples);
    }

    /// <summary>Fine crackles: short dry clicks in the last part of breathing in.</summary>
    private static void AddCrackles(float[] samples, System.Random random)
    {
        for (int n = 0; n < 34; n++)
        {
            float at = 0.85f + 0.85f * (float)random.NextDouble();
            float pitch = 520f + 380f * (float)random.NextDouble();
            float gain = 0.10f + 0.14f * (float)random.NextDouble();
            int first = Mathf.RoundToInt(at * SampleRate);
            for (int i = 0; i < SampleRate / 90 && first + i < samples.Length; i++)
            {
                float time = (float)i / SampleRate;
                samples[first + i] = Mathf.Clamp(samples[first + i] +
                    gain * Mathf.Exp(-time / 0.0022f) * Mathf.Sin(2f * Mathf.PI * pitch * time), -0.98f, 0.98f);
            }
        }
    }

    private static float BreathEnvelope(float time, float start, float duration)
    {
        float wave = Mathf.Sin(Mathf.PI * Mathf.Clamp01((time - start) / duration));
        return wave * wave;
    }

    private static float Beat(float time, float frequency, float gain)
    {
        if (time <= 0f || time >= 0.19f)
            return 0f;

        float envelope = Mathf.Min(time / 0.012f, 1f) *
                         Mathf.Exp(-time / 0.042f) * Mathf.Clamp01((0.19f - time) / 0.02f);
        float phase = 2f * Mathf.PI * frequency * time;
        return gain * envelope * (Mathf.Sin(phase) + 0.38f * Mathf.Sin(2f * phase) +
                                  0.16f * Mathf.Sin(3f * phase));
    }

    private static AudioClip CreateClip(string name, float[] samples)
    {
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
