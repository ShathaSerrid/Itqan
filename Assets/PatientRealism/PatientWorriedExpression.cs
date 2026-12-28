using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Case 2 (no chest pain) face: an anxious, breathless patient. Inner brows lifted and drawn
/// together, eyes a little wide, lips pressed, nostrils working with each breath. Every few
/// seconds she catches her breath, and while she touches her cheek about the redness she looks
/// self-conscious and upset. Runs after Convai has written the face and undoes its own change
/// before the next frame, so lip sync, blinking and gaze keep working underneath.
/// </summary>
[DefaultExecutionOrder(20110)]
[DisallowMultipleComponent]
public sealed class PatientWorriedExpression : MonoBehaviour
{
    [Tooltip("Overall strength. 0 = off, 1 = clearly anxious, 1.5 = very expressive.")]
    [Range(0f, 1.6f)] public float strength = 0f; // off: it fought the lip sync
    [Tooltip("Shortest and longest time between breath catches, in seconds.")]
    public Vector2 breathCatchEvery = new Vector2(7f, 12f);
    [Tooltip("Breaths per minute shown in the nostrils (she is breathless).")]
    public float breathsPerMinute = 24f;

    private enum Mode { Rest, Catch, Face }
    // shape, resting anxiety, breath catch, touching her face, belongs to the mouth
    private static readonly (string shape, float rest, float katch, float face, bool mouth)[] Recipe =
    {
        // Subtle on purpose: Convai's own emotions add on top of these.
        ("Brow_Raise_In", 22f, 34f, 38f, false),
        ("Brow_Lateral", 14f, 18f, 26f, false),
        ("Eye_Squint_Inner", 0f, 0f, 14f, false),
        ("Nose_Nostril_Dilate", 12f, 30f, 12f, false),
        ("Mouth_Corner_Depress", 8f, 6f, 16f, true),
        ("Mouth_Lips_Press", 4f, 0f, 8f, true),
    };
    private static readonly string[] Smile =
        { "Mouth_Corner_Pull", "Mouth_SharpCorner_Pull", "Mouth_Corner_Up", "Mouth_Dimple" };

    private struct Channel { public SkinnedMeshRenderer mesh; public int index, recipe; public float side; }
    private struct Saved { public SkinnedMeshRenderer mesh; public int index; public float weight; }
    private readonly List<Channel> channels = new List<Channel>();
    private readonly List<Saved> saved = new List<Saved>();

    private PatientConversationBody body;
    private PatientBodyCommands commands;
    private float catchStarted = float.NegativeInfinity, nextCatch, catchWeight, faceWeight, speaking, movingUntil, lastPosture;

    public int BoundShapes => channels.Count;

    public void Bind(PatientConversationBody owner, PatientBodyCommands bodyCommands)
    {
        body = owner;
        commands = bodyCommands;
        Restore();
        channels.Clear();
        nextCatch = Time.time + UnityEngine.Random.Range(4f, 7f);
        Animator rig = owner ? owner.Rig : null;
        if (!rig) return;

        var wanted = new Dictionary<string, (int recipe, float side)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Recipe.Length; i++)
        {
            wanted[Recipe[i].shape + "_L"] = (i, 0.95f);
            wanted[Recipe[i].shape + "_R"] = (i, 1.05f); // the side she touches pulls a little more
        }
        foreach (string name in Smile)
            wanted[name + "_L"] = wanted[name + "_R"] = (-1, 1f);

        foreach (SkinnedMeshRenderer mesh in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Mesh shared = mesh.sharedMesh;
            for (int i = 0; shared && i < shared.blendShapeCount; i++)
            {
                string name = shared.GetBlendShapeName(i);
                name = name.Substring(name.LastIndexOf('.') + 1);
                if (wanted.TryGetValue(name, out var entry))
                    channels.Add(new Channel { mesh = mesh, index = i, recipe = entry.recipe, side = entry.side });
            }
        }
        if (channels.Count == 0)
            Debug.LogWarning("Patient worried expression: no matching face shapes were found on this model.", this);
    }

    private void Update() => Restore();
    private void OnDisable() => Restore();

    private void Restore()
    {
        for (int i = saved.Count - 1; i >= 0; i--)
            if (saved[i].mesh) saved[i].mesh.SetBlendShapeWeight(saved[i].index, saved[i].weight);
        saved.Clear();
    }

    private void LateUpdate()
    {
        if (!body || channels.Count == 0 || strength <= 0f) return;
        float now = Time.time, dt = Time.deltaTime;

        // Getting up, lying down or walking leaves her more breathless.
        if (!Mathf.Approximately(body.PostureProgress, lastPosture)) movingUntil = now + 2.5f;
        lastPosture = body.PostureProgress;
        if (commands && (commands.IsWalking || commands.IsStrainingToMove)) movingUntil = now + 2.5f;

        if (now >= nextCatch)
        {
            catchStarted = now;
            nextCatch = now + UnityEngine.Random.Range(breathCatchEvery.x, Mathf.Max(breathCatchEvery.x, breathCatchEvery.y));
        }
        float age = now - catchStarted;
        float pulse = Mathf.SmoothStep(0f, 1f, age / 0.4f) * (1f - Mathf.SmoothStep(0f, 1f, (age - 1.2f) / 1.0f));
        float catchTarget = Mathf.Max(pulse, now < movingUntil ? 0.8f : 0f);
        catchWeight = Mathf.MoveTowards(catchWeight, catchTarget, dt * (catchTarget > catchWeight ? 3f : 1.2f));
        float faceTarget = body.FaceGestureWeight;
        faceWeight = Mathf.MoveTowards(faceWeight, faceTarget, dt * (faceTarget > faceWeight ? 3.5f : 1.5f));

        bool talks = body.Character && body.Character.IsSpeaking;
        speaking = Mathf.MoveTowards(speaking, talks ? 1f : 0f, dt * 5f);
        // Quick, shallow breaths: nostrils flare in time.
        float breath = 0.5f + 0.5f * Mathf.Sin(now * Mathf.PI * 2f * breathsPerMinute / 60f);
        float drift = 0.92f + 0.16f * Mathf.PerlinNoise(now * 0.21f, 1.3f);

        foreach (Channel channel in channels)
        {
            if (!channel.mesh) continue;
            float current = channel.mesh.GetBlendShapeWeight(channel.index), weight;
            if (channel.recipe < 0)
                weight = current * Mathf.Lerp(1f, Mathf.Lerp(0.6f, 0.85f, speaking), Mathf.Clamp01(strength));
            else
            {
                var part = Recipe[channel.recipe];
                float add = part.rest;
                add = Mathf.Lerp(add, Mathf.Max(add, part.katch), catchWeight);
                add = Mathf.Lerp(add, part.face, faceWeight);
                if (part.shape == "Nose_Nostril_Dilate") add *= 0.55f + 0.45f * breath;
                add *= channel.side * drift * strength;
                if (part.mouth) add *= Mathf.Lerp(1f, 0.35f, speaking); // keep the lips free for words
                weight = Mathf.Clamp(Mathf.Max(current, add) + Mathf.Min(current, add) * 0.25f, 0f, 100f);
            }
            if (Mathf.Abs(weight - current) < 0.01f) continue;
            saved.Add(new Saved { mesh = channel.mesh, index = channel.index, weight = current });
            channel.mesh.SetBlendShapeWeight(channel.index, weight);
        }
    }
}
