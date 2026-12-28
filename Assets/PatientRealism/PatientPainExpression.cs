using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Makes the patient look worried and in discomfort: inner brows up and drawn together, eyes
/// narrowed, mouth corners down. Every so often it tightens into a short wince, and always while
/// he moves or shows where it hurts. Runs after Convai has written the face, and takes its own
/// change back before the next frame, so speech, blinking and gaze keep working underneath.
/// </summary>
[DefaultExecutionOrder(20100)]
[DisallowMultipleComponent]
public sealed class PatientPainExpression : MonoBehaviour
{
    [Tooltip("Overall strength. 0 = off, 1 = clearly uncomfortable.")]
    [Range(0f, 1.3f)] public float strength = 1f;
    [Tooltip("Shortest and longest time between winces, in seconds.")]
    public Vector2 winceEvery = new Vector2(8f, 15f);

    private PatientConversationBody body;
    private PatientBodyCommands commands;
    private Animator rig;

    // shape, always, at the top of a wince, is on the mouth
    private static readonly (string shape, float rest, float wince, bool mouth)[] Recipe =
    {
        ("Brow_Raise_In", 55f, 42f, false), ("Brow_Down", 50f, 78f, false), ("Brow_Lateral", 65f, 85f, false),
        ("Eye_Squint_Inner", 35f, 58f, false), ("Eye_Cheek_Raise", 28f, 48f, false), ("Nose_Wrinkle", 10f, 36f, false),
        ("Nose_Nasolabial_Deepen", 30f, 42f, true), ("Mouth_Corner_Depress", 35f, 36f, true),
        ("Mouth_Stretch", 0f, 34f, true), ("Mouth_Lips_Press", 12f, 22f, true)
    };
    // A smile underneath would cancel the expression.
    private static readonly string[] Smile = { "Mouth_Corner_Pull", "Mouth_SharpCorner_Pull", "Mouth_Corner_Up", "Mouth_Dimple" };

    private struct Channel { public SkinnedMeshRenderer mesh; public int index, recipe; public float side; }
    private struct Saved { public SkinnedMeshRenderer mesh; public int index; public float weight; }
    private readonly List<Channel> channels = new List<Channel>();
    private readonly List<Saved> saved = new List<Saved>();
    private float wince, winceStarted = float.NegativeInfinity, nextWince, speaking, lastPosture, movingUntil;

    /// <summary>How many face shapes were found (0 means the model has other shape names).</summary>
    public int BoundShapes => channels.Count;

    public void Bind(PatientConversationBody owner, PatientBodyCommands bodyCommands)
    {
        body = owner;
        commands = bodyCommands;
        rig = owner.Rig;
        Restore();
        channels.Clear();
        nextWince = Time.time + UnityEngine.Random.Range(3f, 6f);
        if (!rig) return;

        var wanted = new Dictionary<string, (int recipe, float side)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Recipe.Length; i++)
        {
            // Nobody's face is perfectly even: the left side pulls a little more.
            wanted[Recipe[i].shape + "_L"] = (i, 1.04f);
            wanted[Recipe[i].shape + "_R"] = (i, 0.94f);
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
            Debug.LogWarning("Patient pain expression: no matching face shapes were found on this model.", this);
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

        // Moving and showing the pain both hurt.
        if (!Mathf.Approximately(body.PostureProgress, lastPosture)) movingUntil = now + 0.8f;
        lastPosture = body.PostureProgress;
        if (commands && (commands.IsWalking || commands.IsStrainingToMove)) movingUntil = now + 0.6f;

        if (now >= nextWince)
        {
            winceStarted = now;
            nextWince = now + UnityEngine.Random.Range(winceEvery.x, Mathf.Max(winceEvery.x, winceEvery.y));
        }
        float age = now - winceStarted;
        float pulse = Mathf.SmoothStep(0f, 1f, age / 0.35f) * (1f - Mathf.SmoothStep(0f, 1f, (age - 1.1f) / 0.9f)) * 0.7f;
        float target = Mathf.Max(pulse, now < movingUntil ? 0.75f : 0f, body.PainLocationGestureWeight);
        wince = Mathf.MoveTowards(wince, target, dt * (target > wince ? 3.2f : 1.4f));

        bool talks = body.Character && body.Character.IsSpeaking;
        speaking = Mathf.MoveTowards(speaking, talks ? 1f : 0f, dt * 5f);
        float breathing = 0.93f + 0.14f * (Mathf.PerlinNoise(now * 0.23f, 3.7f) - 0.5f);

        foreach (Channel channel in channels)
        {
            if (!channel.mesh) continue;
            float current = channel.mesh.GetBlendShapeWeight(channel.index), weight;
            if (channel.recipe < 0)
                weight = current * Mathf.Lerp(1f, Mathf.Lerp(0.2f, 0.65f, speaking), Mathf.Clamp01(strength));
            else
            {
                var part = Recipe[channel.recipe];
                float add = Mathf.Lerp(part.rest, part.wince, wince) * channel.side * breathing * strength;
                if (part.mouth) add *= Mathf.Lerp(1f, 0.35f, speaking); // leave the lips free to form words
                weight = Mathf.Clamp(Mathf.Max(current, add) + Mathf.Min(current, add) * 0.25f, 0f, 100f);
            }
            if (Mathf.Abs(weight - current) < 0.01f) continue;
            saved.Add(new Saved { mesh = channel.mesh, index = channel.index, weight = current });
            channel.mesh.SetBlendShapeWeight(channel.index, weight);
        }
    }
}
