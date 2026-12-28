using UnityEngine;

/// <summary>
/// The true directions of one arm, read from the skinned mesh's bind pose: which way the elbow
/// bends and where the palm faces. The pose the patient happens to sit in does not affect it, so
/// poses built from it never twist the sleeve or turn the hand the wrong way.
/// </summary>
public sealed class PatientArmRig
{
    public Transform Shoulder { get; private set; }
    public Transform Upper { get; private set; }
    public Transform Lower { get; private set; }
    public Transform Hand { get; private set; }

    private Quaternion upperFrame, lowerFrame, handFrame; // bone space -> (z = along the bone, y = hinge or palm)
    private Vector3 sleeveOffset;                         // upper-arm bone space, metres in bind pose

    public static PatientArmRig Create(Animator rig, bool left)
    {
        if (!rig || !rig.isHuman) return null;
        Transform upper = rig.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
        Transform lower = rig.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
        Transform hand = rig.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        Transform middle = rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
        Transform index = rig.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
        Transform little = rig.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
        if (!upper || !lower || !hand || !middle || !index || !little) return null;

        foreach (SkinnedMeshRenderer skin in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Matrix4x4[] poses = skin.sharedMesh ? skin.sharedMesh.bindposes : null;
            Transform[] bones = skin.bones;
            if (poses == null || bones == null || poses.Length != bones.Length) continue;
            if (!Find(bones, poses, upper, out Matrix4x4 u) || !Find(bones, poses, lower, out Matrix4x4 l) ||
                !Find(bones, poses, hand, out Matrix4x4 h) || !Find(bones, poses, middle, out Matrix4x4 m) ||
                !Find(bones, poses, index, out Matrix4x4 i) || !Find(bones, poses, little, out Matrix4x4 p)) continue;

            Vector3 up = Position(l) - Position(u), low = Position(h) - Position(l), fingers = Position(m) - Position(h);
            Vector3 forward = (Position(i) - Position(p)).normalized; // index side: the crease of the elbow faces this way
            Vector3 palm = Vector3.Cross(fingers, forward) * (left ? -1f : 1f);
            Vector3 across = Vector3.Cross(up.normalized, forward);
            if (across.sqrMagnitude < 0.2f || palm.sqrMagnitude < 0.000001f) continue;
            return new PatientArmRig
            {
                Shoulder = rig.GetBoneTransform(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder),
                Upper = upper, Lower = lower, Hand = hand,
                upperFrame = Quaternion.Inverse(u.rotation) * Quaternion.LookRotation(up, across),
                lowerFrame = Quaternion.Inverse(l.rotation) * Quaternion.LookRotation(low, Vector3.Cross(low, forward)),
                handFrame = Quaternion.Inverse(h.rotation) * Quaternion.LookRotation(fingers, palm),
                // The sleeve is not centred on the bone: 12 mm behind it and 20 mm below it.
                sleeveOffset = Quaternion.Inverse(u.rotation) *
                               (-forward * 0.012f + across.normalized * (left ? -0.0206f : 0.0206f))
            };
        }
        return null;
    }

    public Quaternion UpperRotation(Vector3 along, Vector3 hinge) => Quaternion.LookRotation(along, hinge) * Quaternion.Inverse(upperFrame);
    public Quaternion LowerRotation(Vector3 along, Vector3 hinge) => Quaternion.LookRotation(along, hinge) * Quaternion.Inverse(lowerFrame);
    public Quaternion HandRotation(Vector3 along, Vector3 palm) => Quaternion.LookRotation(along, palm) * Quaternion.Inverse(handFrame);

    /// <summary>The axis the elbow bends around, in world space.</summary>
    public Vector3 Hinge => Upper.rotation * (upperFrame * Vector3.up);

    /// <summary>Centre of the sleeve half way down the upper arm, and the direction towards the shoulder.</summary>
    public Vector3 CuffSite(out Vector3 towardShoulder)
    {
        towardShoulder = (Upper.position - Lower.position).normalized;
        return Vector3.Lerp(Upper.position, Lower.position, 0.5f) + Upper.rotation * sleeveOffset;
    }

    private static bool Find(Transform[] bones, Matrix4x4[] poses, Transform bone, out Matrix4x4 bind)
    {
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] == bone)
            {
                bind = poses[i].inverse;
                return true;
            }
        bind = default;
        return false;
    }

    private static Vector3 Position(Matrix4x4 bind) => bind.GetColumn(3);
}
