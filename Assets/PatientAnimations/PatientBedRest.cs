using System.Text.RegularExpressions;
using UnityEngine;

public sealed class PatientBedRest
{
    private static readonly Regex LieDown = new Regex(
        @"^(?:okay\s+|now\s+|please\s+)*(?:(?:can|could|would|will) you\s+|i (?:need|want) you to\s+|ممكن\s+)?(?:please\s+)?(?:lie down|lay down|sleep on (?:the|your) bed|sleep(?:\s+please)?$|استلق(?:ي)?|تمدد(?:ي)?|(?:نام|نامي|تنام|تنامي)\s+(?:ع|على|عال)\s*(?:ال)?سرير)(?=\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SitUp = new Regex(
        @"^(?:(?:okay|now|please|خلاص)\s+)*(?:(?:can|could|would) you\s+)?(?:please\s+)?(?:sit (?:back )?(?:up|down)|اجلس|اقعد|اقعدي)(?=\s|[؟?!.,،]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Transform hips;
    private readonly Transform bed;
    private readonly Vector3 seatPosition;
    private readonly Quaternion seatRotation;
    private readonly Vector3 target;
    private readonly Vector3 headDirection;
    private readonly Quaternion torsoFrame;
    private readonly Segment[] legs;
    private readonly Segment[] arms;
    private readonly Vector3 standingOffset;
    private readonly float seatedAnkleHeight;
    private bool applied;

    private sealed class Segment
    {
        public readonly Transform Bone;
        public readonly Transform Tip;
        public readonly Quaternion Rest;

        public Segment(Animator rig, HumanBodyBones bone, HumanBodyBones tip)
        {
            Bone = rig.GetBoneTransform(bone);
            Tip = rig.GetBoneTransform(tip);
            Rest = Bone ? Bone.localRotation : Quaternion.identity;
        }

        public void Aim(Vector3 direction, float weight)
        {
            if (!Bone || !Tip)
                return;
            Quaternion delta = Quaternion.FromToRotation(Tip.position - Bone.position, direction);
            Bone.rotation = Quaternion.Slerp(Bone.rotation, delta * Bone.rotation, weight);
        }
    }

    public PatientBedRest(Animator rig, Transform bed, Vector3 target, Vector3 headDirection)
    {
        hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        this.bed = bed;
        this.target = target;
        this.headDirection = headDirection;
        seatPosition = hips.localPosition;
        seatRotation = hips.localRotation;
        var neck = rig.GetBoneTransform(HumanBodyBones.Neck);
        var left = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Vector3 up = (neck.position - hips.position).normalized;
        Vector3 forward = Vector3.Cross(right.position - left.position, up).normalized;
        torsoFrame = Quaternion.Inverse(hips.rotation) * Quaternion.LookRotation(forward, up);
        legs = new[]
        {
            new Segment(rig, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            new Segment(rig, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            new Segment(rig, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            new Segment(rig, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot)
        };
        arms = new[]
        {
            new Segment(rig, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            new Segment(rig, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            new Segment(rig, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            new Segment(rig, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand)
        };
        Vector3 bedLength = bed.TransformDirection(headDirection).normalized;
        Vector3 bedSide = Vector3.Cross(bed.up, bedLength);
        float side = Vector3.Dot(hips.position - bed.TransformPoint(target), bedSide);
        standingOffset = bedSide * (Mathf.Sign(side) * 0.36f);
        seatedAnkleHeight = AverageAnkleHeight();
    }

    public static bool TryReadCommand(string transcript, out bool lieDown)
    {
        string text = Regex.Replace(transcript ?? string.Empty, @"[^\p{L}\p{Nd}]+", " ").Trim();
        lieDown = LieDown.IsMatch(text);
        return lieDown || SitUp.IsMatch(text);
    }

    public void Restore()
    {
        if (!applied || !hips)
            return;
        ResetLowerBody();
        applied = false;
    }

    public void Apply(float phase)
    {
        if (phase == 0 || !bed)
        {
            Restore();
            return;
        }

        applied = true;
        ResetLowerBody();
        if (phase < 0)
        {
            ApplyStanding(Mathf.SmoothStep(0, 1, -phase));
            return;
        }

        Vector3 up = bed.up;
        Vector3 towardHead = bed.TransformDirection(headDirection).normalized;
        Vector3 right = Vector3.Cross(towardHead, up);
        int outsideLeg = Vector3.Dot(legs[1].Bone.position - legs[0].Bone.position, standingOffset) > 0 ? 1 : 0;
        float slide = Mathf.SmoothStep(0, 1, (phase - 0.14f) / 0.67f);
        float turn = Mathf.SmoothStep(0, 1, (phase - 0.17f) / 0.63f);
        float recline = Mathf.SmoothStep(0, 1, (phase - 0.18f) / 0.82f);
        float armWeight = Mathf.SmoothStep(0, 1, (phase - 0.12f) / 0.88f);
        Vector3 mattressPelvis = bed.TransformPoint(target);
        Vector3 toMattress = mattressPelvis - hips.position;
        float heightChange = Vector3.Dot(toMattress, up);
        hips.position += Vector3.ProjectOnPlane(toMattress, up) * slide + up * (heightChange * recline);
        Quaternion supine = Quaternion.LookRotation(up, towardHead);
        Quaternion seated = hips.rotation * torsoFrame;
        // Lean toward the mattress as the pelvis turns, avoiding a separate upright swivel.
        Quaternion tilt = Quaternion.FromToRotation(seated * Vector3.up, towardHead);
        Quaternion tilted = Quaternion.Slerp(Quaternion.identity, tilt, recline) * seated;
        float twist = Vector3.SignedAngle(tilt * seated * Vector3.forward,
            supine * Vector3.forward, towardHead);
        Quaternion torso = Quaternion.AngleAxis(twist * turn, tilted * Vector3.up) * tilted;
        hips.rotation = torso * Quaternion.Inverse(torsoFrame);

        for (int i = 0; i < legs.Length; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float kneeHeight = i < 2 ? 0.16f : -0.07f;
            // Lead with the leg nearer the mattress and unfold the calves after the thighs.
            float sideDelay = i % 2 == outsideLeg ? 0.10f : 0;
            float legStart = (i < 2 ? 0.03f : 0.16f) + sideDelay;
            float legWeight = Mathf.SmoothStep(0, 1, (phase - legStart) / (1 - legStart));
            legs[i].Aim(-towardHead + up * kneeHeight + right * (side * 0.04f), legWeight);
            // Let the arms follow the torso and settle beside it as the body reclines.
            Vector3 armDirection = torso * new Vector3(side * (i < 2 ? 0.20f : 0.10f), -1f, 0.10f);
            arms[i].Aim(armDirection, armWeight);
        }
    }

    private void ApplyStanding(float weight)
    {
        hips.position += standingOffset * weight;
        foreach (var leg in legs)
            leg.Aim(Vector3.down, weight);
        hips.position += Vector3.up * (seatedAnkleHeight - AverageAnkleHeight());
    }

    private float AverageAnkleHeight() => (legs[2].Tip.position.y + legs[3].Tip.position.y) * 0.5f;

    private void ResetLowerBody()
    {
        hips.localPosition = seatPosition;
        hips.localRotation = seatRotation;
        foreach (var leg in legs)
            if (leg.Bone)
                leg.Bone.localRotation = leg.Rest;
    }
}
