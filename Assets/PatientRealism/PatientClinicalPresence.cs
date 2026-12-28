using System;
using System.Collections.Generic;
using Convai.Runtime.Components;
using UnityEngine;

/// <summary>
/// Adds a small seated posture shift, idle sway and an attentive brow to the patient rig.
/// The stable-angina patient is comfortable at rest. Pain-location gestures remain driven
/// by the conversation, and Convai retains speech, lip sync, gaze, blinking and emotions.
/// </summary>
[DefaultExecutionOrder(19330)]
[DisallowMultipleComponent]
public sealed class PatientClinicalPresence : MonoBehaviour
{
    [Header("References (auto-filled)")]
    public Animator rig;
    public ConvaiCharacter character;
    public PatientConversationBody body;
    public PulseOximeterPatientReadout oximeter;

    [Header("Seated posture")]
    [Tooltip("Forward flexion of the lower spine in degrees.")]
    [Range(0f, 8f)] public float spineLean = 2.6f;
    [Tooltip("Forward flexion of the upper chest in degrees (slightly rounded shoulders).")]
    [Range(0f, 8f)] public float upperChestLean = 1.8f;

    [Header("Idle life")]
    [Range(0f, 2f)] public float swayDegrees = 0.55f;
    [Range(0.02f, 0.5f)] public float swaySpeed = 0.11f;

    [Header("Attentive expression")]
    [Range(0f, 0.3f)] public float browFocus = 0.05f;

    Transform spine, upperChest;
    Quaternion spineRest, upperChestRest;
    Vector3 rightAxisLocal;   // character right, in rig-root space
    Vector3 forwardAxisLocal; // character forward, in rig-root space
    bool animated;
    float seed;

    float postureBlend = 1f;

    struct Channel
    {
        public SkinnedMeshRenderer mesh;
        public int index;
        public float influence;
        public float lastAdded, lastWritten;
    }
    readonly List<Channel> channels = new List<Channel>();

    static readonly (string[] names, float influence)[] FaceRecipe =
    {
        (new[] { "Brow_Drop_L", "Brow_Down_L", "browDownLeft" }, 0.9f),
        (new[] { "Brow_Drop_R", "Brow_Down_R", "browDownRight" }, 0.9f),
        (new[] { "Brow_Compress_L" }, 0.6f),
        (new[] { "Brow_Compress_R" }, 0.6f),
    };

    void OnEnable()
    {
        if (!body) body = GetComponent<PatientConversationBody>();
        if (!rig) rig = body ? body.Rig : GetComponentInChildren<Animator>();
        if (!character) character = body ? body.Character : GetComponentInParent<ConvaiCharacter>();
        if (!oximeter) oximeter = body ? body.Oximeter : null;
        if (!rig || !rig.isHuman) { enabled = false; return; }

        animated = rig.runtimeAnimatorController != null;
        spine = rig.GetBoneTransform(HumanBodyBones.Spine);
        upperChest = rig.GetBoneTransform(HumanBodyBones.UpperChest);
        if (spine) spineRest = spine.localRotation;
        if (upperChest) upperChestRest = upperChest.localRotation;

        var l = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var r = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        var head = rig.GetBoneTransform(HumanBodyBones.Head);
        Vector3 right = l && r ? (r.position - l.position).normalized : rig.transform.right;
        Vector3 up = hips && head ? (head.position - hips.position).normalized : rig.transform.up;
        Vector3 fwd = Vector3.Cross(right, up).normalized;
        rightAxisLocal = rig.transform.InverseTransformDirection(right);
        forwardAxisLocal = rig.transform.InverseTransformDirection(fwd);

        seed = UnityEngine.Random.value * 100f;
        postureBlend = 1f;
        BuildFace();
    }

    void OnDisable()
    {
        if (!animated)
        {
            if (spine) spine.localRotation = spineRest;
            if (upperChest) upperChest.localRotation = upperChestRest;
        }
        for (int i = 0; i < channels.Count; i++)
        {
            var c = channels[i];
            if (c.mesh && c.lastAdded != 0f && Mathf.Abs(c.mesh.GetBlendShapeWeight(c.index) - c.lastWritten) < 0.001f)
                c.mesh.SetBlendShapeWeight(c.index, Mathf.Max(0f, c.mesh.GetBlendShapeWeight(c.index) - c.lastAdded));
        }
        channels.Clear();
    }

    void BuildFace()
    {
        channels.Clear();
        var meshes = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var recipe in FaceRecipe)
        {
            foreach (var mesh in meshes)
            {
                var shared = mesh.sharedMesh;
                if (!shared || shared.blendShapeCount == 0) continue;
                int index = -1;
                foreach (var n in recipe.names)
                {
                    index = FindShape(shared, n);
                    if (index >= 0) break;
                }
                if (index < 0) continue;
                channels.Add(new Channel
                {
                    mesh = mesh, index = index, influence = recipe.influence,
                });
            }
        }
    }

    static int FindShape(Mesh mesh, string name)
    {
        int i = mesh.GetBlendShapeIndex(name);
        if (i >= 0) return i;
        for (int k = 0; k < mesh.blendShapeCount; k++)
        {
            string n = mesh.GetBlendShapeName(k);
            // CC exports sometimes prefix shapes with the mesh name ("CC_Base_Body.Brow_Drop_L").
            if (n.EndsWith("." + name, StringComparison.OrdinalIgnoreCase) || n.Equals(name, StringComparison.OrdinalIgnoreCase))
                return k;
        }
        return -1;
    }

    void LateUpdate()
    {
        bool upright = body && body.isActiveAndEnabled && Mathf.Abs(body.PostureProgress) < 0.001f;
        bool examined = oximeter && (oximeter.IsPresentingFinger || oximeter.IsReturningToIdle);
        postureBlend = Mathf.MoveTowards(postureBlend, upright && !examined ? 1f : 0f, Time.deltaTime * 4f);

        // The existing hand-to-chest solve is calibrated for the original seated torso.
        // Fade out the additional spine rotation as the hand reaches its target.
        ApplySpine(Time.time, postureBlend * (body ? 1f - body.PainLocationGestureWeight : 1f));
        ApplyFace();
    }

    void ApplySpine(float now, float blend)
    {
        if (blend <= 0f && !animated)
        {
            // Lying down: leave the bones at rest so PatientBedRest has a clean seated base.
            if (spine) spine.localRotation = spineRest;
            if (upperChest) upperChest.localRotation = upperChestRest;
            return;
        }
        Vector3 right = rig.transform.TransformDirection(rightAxisLocal);
        Vector3 fwd = rig.transform.TransformDirection(forwardAxisLocal);
        float t = now * swaySpeed;
        float swayPitch = (Mathf.PerlinNoise(seed, t) - 0.5f) * 2f * swayDegrees;
        float swayRoll = (Mathf.PerlinNoise(seed + 13.7f, t * 0.8f) - 0.5f) * 2f * swayDegrees;
        float swayYaw = (Mathf.PerlinNoise(seed + 41.3f, t * 0.6f) - 0.5f) * 2f * swayDegrees * 0.6f;
        Vector3 up = Vector3.Cross(fwd, right);

        if (spine)
        {
            if (!animated) spine.localRotation = spineRest;
            Quaternion q = Quaternion.AngleAxis((spineLean + swayPitch) * blend, right) *
                           Quaternion.AngleAxis(swayRoll * blend, fwd) *
                           Quaternion.AngleAxis(swayYaw * blend, up);
            spine.rotation = q * spine.rotation;
        }
        if (upperChest)
        {
            if (!animated) upperChest.localRotation = upperChestRest;
            Quaternion q = Quaternion.AngleAxis((upperChestLean + swayPitch * 0.4f) * blend, right);
            upperChest.rotation = q * upperChest.rotation;
        }
    }

    void ApplyFace()
    {
        if (channels.Count == 0) return;
        float focus = browFocus * postureBlend;
        for (int i = 0; i < channels.Count; i++)
        {
            var c = channels[i];
            if (!c.mesh) continue;
            float current = c.mesh.GetBlendShapeWeight(c.index);
            // If nobody rewrote this weight since last frame, remove our own previous offset first.
            float baseWeight = Mathf.Abs(current - c.lastWritten) < 0.001f ? current - c.lastAdded : current;
            float add = c.influence * focus * 100f;
            float written = Mathf.Clamp(baseWeight + add, 0f, 100f);
            c.mesh.SetBlendShapeWeight(c.index, written);
            c.lastAdded = written - baseWeight;
            c.lastWritten = written;
            channels[i] = c;
        }
    }

    /// <summary>For diagnostics: how many facial blendshape channels were bound.</summary>
    public int BoundFaceChannels => channels.Count;
}
