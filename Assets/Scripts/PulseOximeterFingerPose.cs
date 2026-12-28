using UnityEngine;

/// <summary>Presents a single index finger on the seated humanoid patient.</summary>
internal sealed class PulseOximeterFingerPose
{
    private readonly Animator rig;
    private readonly Transform upperArm;
    private readonly Transform forearm;
    private readonly Transform hand;
    private readonly Transform torso;
    private readonly Transform hips;
    private readonly Transform oppositeArm;
    private readonly bool rightHand;
    private readonly Transform[] index;
    private readonly Transform[][] curled;
    private readonly Transform[] bones;
    private readonly Quaternion[] rest;
    private float weight;

    public Transform Tip => index[2];
    public Vector3 FingerPosition => Tip.position + (Tip.position - index[1].position) * 0.65f;
    public Vector3 FingerDirection
    {
        get
        {
            Vector3 direction = Tip.position - index[1].position;
            return direction.sqrMagnitude > 0.000001f
                ? direction.normalized
                : rig.transform.forward;
        }
    }
    public Vector3 PalmNormal
    {
        get
        {
            Transform littleKnuckle = curled[2][0];
            if (littleKnuckle == null || hand == null)
                return rig.transform.up;
            Vector3 alongPalm = index[0].position - hand.position;
            Vector3 acrossPalm = index[0].position - littleKnuckle.position;
            Vector3 normal = Vector3.Cross(
                alongPalm, rightHand ? acrossPalm : -acrossPalm);
            return normal.sqrMagnitude > 0.000001f
                ? normal.normalized
                : rig.transform.up;
        }
    }
    public bool IsReady => weight >= 0.95f;
    public bool IsRelaxed => weight <= 0f;

    public PulseOximeterFingerPose(Animator rig, bool rightHand)
    {
        this.rig = rig;
        this.rightHand = rightHand;
        torso = rig.GetBoneTransform(HumanBodyBones.Chest);
        hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        upperArm = rig.GetBoneTransform(rightHand ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
        oppositeArm = rig.GetBoneTransform(rightHand ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
        forearm = rig.GetBoneTransform(rightHand ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
        hand = rig.GetBoneTransform(rightHand ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        index = Fingers(rightHand ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
        curled = new[]
        {
            Fingers(rightHand ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal),
            Fingers(rightHand ? HumanBodyBones.RightRingProximal : HumanBodyBones.LeftRingProximal),
            Fingers(rightHand ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal),
            Fingers(rightHand ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal)
        };

        bones = new Transform[18];
        bones[0] = upperArm;
        bones[1] = forearm;
        bones[2] = hand;
        index.CopyTo(bones, 3);
        for (int i = 0; i < curled.Length; i++)
            curled[i].CopyTo(bones, 6 + i * 3);

        rest = new Quaternion[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null) rest[i] = bones[i].localRotation;
    }

    public bool IsValid => upperArm != null && forearm != null && hand != null &&
                           index[0] != null && index[1] != null && index[2] != null;

    public void Update(bool presenting)
    {
        weight = Mathf.MoveTowards(weight, presenting ? 1f : 0f, Time.deltaTime / 0.55f);
        Restore();
        if (IsRelaxed)
            return;

        Vector3 up = torso != null && hips != null
            ? (torso.position - hips.position).normalized : rig.transform.up;
        Vector3 outward = oppositeArm != null
            ? (upperArm.position - oppositeArm.position).normalized
            : (rightHand ? rig.transform.right : -rig.transform.right);
        Vector3 forward = Vector3.Cross(rightHand ? outward : -outward, up).normalized;
        if (forward == Vector3.zero) forward = rig.transform.forward;

        float armLength = Vector3.Distance(upperArm.position, forearm.position) +
                          Vector3.Distance(forearm.position, hand.position);
        // Keep the elbow down and beside the torso, then lift the forearm toward the student.
        Vector3 wristGoal = upperArm.position +
            armLength * (forward * 0.62f + outward * 0.13f - up * 0.26f);
        Reach(upperArm, forearm, hand, wristGoal, -up + outward * 0.2f, 1f);

        Vector3 fingerDirection = (forward * 0.55f + up * 0.83f).normalized;
        Vector3 knuckleDirection = (index[0].position - hand.position).normalized;
        Vector3 palmNormal = Vector3.ProjectOnPlane(up, fingerDirection).normalized;
        Transform littleKnuckle = curled[2][0];
        if (littleKnuckle != null)
        {
            Vector3 across = index[0].position - littleKnuckle.position;
            Vector3 currentPalm = Vector3.Cross(knuckleDirection, rightHand ? across : -across);
            if (currentPalm.sqrMagnitude > 0.000001f)
            {
                Quaternion currentFrame = Quaternion.LookRotation(knuckleDirection, currentPalm);
                Quaternion desiredFrame = Quaternion.LookRotation(fingerDirection, palmNormal);
                hand.rotation = desiredFrame * Quaternion.Inverse(currentFrame) * hand.rotation;
            }
        }
        else
            Aim(hand, knuckleDirection, fingerDirection);

        Aim(index[0], index[1].position - index[0].position, fingerDirection);
        Aim(index[1], index[2].position - index[1].position, fingerDirection);

        foreach (Transform[] finger in curled)
        {
            if (finger[0] == null || finger[1] == null || finger[2] == null)
                continue;

            Vector3 direction = finger[1].position - finger[0].position;
            Vector3 axis = Vector3.Cross(direction, palmNormal);
            if (axis.sqrMagnitude < 0.000001f)
                continue;

            axis.Normalize();
            finger[0].rotation = Quaternion.AngleAxis(42f, axis) * finger[0].rotation;
            finger[1].rotation = Quaternion.AngleAxis(58f, axis) * finger[1].rotation;
            finger[2].rotation = Quaternion.AngleAxis(28f, axis) * finger[2].rotation;
        }

        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null)
                bones[i].localRotation = Quaternion.Slerp(rest[i], bones[i].localRotation, Mathf.SmoothStep(0f, 1f, weight));
    }

    public void Restore()
    {
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null) bones[i].localRotation = rest[i];
    }

    private Transform[] Fingers(HumanBodyBones proximal) => new[]
    {
        rig.GetBoneTransform(proximal),
        rig.GetBoneTransform(proximal + 1),
        rig.GetBoneTransform(proximal + 2)
    };

    private static void Aim(Transform bone, Vector3 current, Vector3 desired)
    {
        if (current.sqrMagnitude > 0.000001f)
            bone.rotation = Quaternion.FromToRotation(current, desired) * bone.rotation;
    }
    private static void Reach(Transform upperArm, Transform forearm, Transform hand, Vector3 goal,
        Vector3 fallbackBend, float bendWeight = 0)
    {
        Vector3 shoulder = upperArm.position;
        Vector3 elbow = forearm.position;
        float upperLength = Vector3.Distance(shoulder, elbow);
        float lowerLength = Vector3.Distance(elbow, hand.position);
        Vector3 axis = (goal - shoulder).normalized;
        if (axis == Vector3.zero || upperLength < 0.001f || lowerLength < 0.001f)
            return;

        float distance = Mathf.Clamp(Vector3.Distance(shoulder, goal),
            Mathf.Abs(upperLength - lowerLength) + 0.0001f, upperLength + lowerLength - 0.0001f);
        Vector3 bend = Vector3.ProjectOnPlane(elbow - shoulder, axis).normalized;
        Vector3 hint = Vector3.ProjectOnPlane(fallbackBend, axis).normalized;
        if (hint != Vector3.zero)
            bend = bend == Vector3.zero ? hint : Vector3.Slerp(bend, hint, bendWeight);
        if (bend == Vector3.zero)
            return;

        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) /
                      (2 * distance);
        float outwards = Mathf.Sqrt(Mathf.Max(0, upperLength * upperLength - along * along));
        Vector3 solvedElbow = shoulder + axis * along + bend * outwards;
        upperArm.rotation = Quaternion.FromToRotation(elbow - shoulder, solvedElbow - shoulder) *
                            upperArm.rotation;
        forearm.rotation = Quaternion.FromToRotation(hand.position - forearm.position,
            shoulder + axis * distance - forearm.position) * forearm.rotation;
    }
}
