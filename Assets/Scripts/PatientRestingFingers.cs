using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gives both of the patient's hands a natural resting curl (fingers are straight in the
/// idle/talking animations). Only the finger bones' local rotations are touched, nothing else.
/// Runs after the conversation/bed-rest arm work and before the oximeter finger pose, so the
/// finger the patient holds out for the oximeter still straightens.
/// </summary>
[DefaultExecutionOrder(19350)]
[DisallowMultipleComponent]
public sealed class PatientRestingFingers : MonoBehaviour
{
    [SerializeField] private Animator rig;
    [Tooltip("0 = straight fingers, 1 = full resting curl.")]
    [SerializeField, Range(0f, 1.5f)] private float curl = 1f;

    private struct Joint
    {
        public Transform bone;
        public Quaternion rest;
        public Vector3 axis;   // local axis that bends the finger toward the palm
        public float angle;
    }

    private readonly List<Joint> joints = new List<Joint>();
    private float blend;

    private static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };
    private static readonly float[] FingerScale = { 0.45f, 0.8f, 1f, 1.1f, 1.2f };
    private static readonly float[] SegmentAngle = { 22f, 30f, 18f };

    private void OnEnable()
    {
        if (rig == null) rig = GetComponentInChildren<Animator>();
        joints.Clear();
        blend = 0f;
        if (rig == null || !rig.isHuman) { enabled = false; return; }
        Calibrate(true);
        Calibrate(false);
    }

    private void Calibrate(bool left)
    {
        string side = left ? "Left" : "Right";
        Transform hand = Bone(side + "Hand");
        Transform index = Bone(side + "IndexProximal");
        Transform middle = Bone(side + "MiddleProximal");
        Transform little = Bone(side + "LittleProximal");
        if (hand == null || index == null || middle == null || little == null) return;

        Vector3 along = (middle.position - hand.position).normalized;
        Vector3 across = index.position - little.position;
        // Mirror for the left hand so this always points into the palm.
        Vector3 towardPalm = (left ? Vector3.Cross(across, along) : Vector3.Cross(along, across)).normalized;
        if (towardPalm.sqrMagnitude < 0.01f) return;

        for (int f = 0; f < Fingers.Length; f++)
        {
            Transform[] chain =
            {
                Bone(side + Fingers[f] + "Proximal"),
                Bone(side + Fingers[f] + "Intermediate"),
                Bone(side + Fingers[f] + "Distal"),
            };
            for (int s = 0; s < chain.Length; s++)
            {
                Transform bone = chain[s];
                if (bone == null) continue;
                Transform next = s + 1 < chain.Length ? chain[s + 1] : null;
                Vector3 direction = next != null ? next.position - bone.position
                    : (s > 0 && chain[s - 1] != null ? bone.position - chain[s - 1].position : along);
                if (direction.sqrMagnitude < 1e-8f) continue;
                direction.Normalize();
                Vector3 worldAxis = Vector3.Cross(direction, towardPalm);
                if (worldAxis.sqrMagnitude < 1e-6f) continue;
                worldAxis.Normalize();
                // Pick the rotation sense that moves the finger toward the palm.
                Vector3 bent = Quaternion.AngleAxis(20f, worldAxis) * direction;
                if (Vector3.Dot(bent, towardPalm) < 0f) worldAxis = -worldAxis;
                joints.Add(new Joint
                {
                    bone = bone,
                    rest = bone.localRotation,
                    axis = bone.InverseTransformDirection(worldAxis),
                    angle = SegmentAngle[s] * FingerScale[f],
                });
            }
        }
    }

    private Transform Bone(string name) =>
        System.Enum.TryParse(name, out HumanBodyBones b) ? rig.GetBoneTransform(b) : null;

    private void LateUpdate()
    {
        blend = Mathf.MoveTowards(blend, 1f, Time.deltaTime * 2f); // ease in over half a second
        float amount = curl * Mathf.SmoothStep(0f, 1f, blend);
        foreach (Joint joint in joints)
            joint.bone.localRotation = joint.rest * Quaternion.AngleAxis(joint.angle * amount, joint.axis);
    }

    private void OnDisable()
    {
        foreach (Joint joint in joints)
            if (joint.bone != null) joint.bone.localRotation = joint.rest;
    }
}
