// Needs the Stethoscope asset (not in this repository). See "Add the 3D models" in README.md.
#if ITQAN_STETHOSCOPE
using UnityEngine;

/// <summary>Deforms the skinned tubing while the chest piece follows the XR grip.</summary>
internal sealed class OSCEStethoscopeTube
{
    private readonly Transform root;
    private readonly Transform[] bones;
    private readonly Vector3[] restPositions;
    private readonly Quaternion[] restRotations;
    private readonly Vector3[] directions;
    private readonly Vector3[] positions;
    private Vector3 lastPosition;
    private Vector3 velocity;
    private Vector3 inertia;
    private bool wasHeld;

    public OSCEStethoscopeTube(Transform root, SplineRope rope)
    {
        this.root = root;
        bones = new Transform[rope.transforms.Length + 2];
        bones[0] = rope.root.parent.Find("Ear.L");
        bones[1] = rope.root.parent.Find("Ear.R");
        for (int i = 0; i < rope.transforms.Length; i++)
            bones[i + 2] = rope.transforms[i].transform;

        restPositions = new Vector3[bones.Length];
        restRotations = new Quaternion[bones.Length];
        directions = new Vector3[bones.Length - 1];
        positions = new Vector3[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            restPositions[i] = root.InverseTransformPoint(bones[i].position);
            restRotations[i] = Quaternion.Inverse(root.rotation) * bones[i].rotation;
        }

        for (int i = 2; i < directions.Length; i++)
            directions[i] = (restPositions[i] - restPositions[i + 1]).normalized;

        rope.enabled = false;
    }

    public void Update(bool held)
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f) return;

        // While held, the student "wears" it: earpieces at the ears, tubing down to the chest piece.
        Camera viewer = Camera.main;
        if (held && viewer != null)
        {
            Wear(viewer.transform);
            wasHeld = true;
            lastPosition = root.position;
            return;
        }

        if (held && wasHeld)
        {
            Vector3 nextVelocity = Vector3.ClampMagnitude((root.position - lastPosition) / deltaTime, 3f);
            Vector3 acceleration = Vector3.ClampMagnitude((nextVelocity - velocity) / deltaTime, 18f);
            inertia = Vector3.Lerp(inertia, acceleration, 1f - Mathf.Exp(-12f * deltaTime));
            velocity = nextVelocity;
        }
        else
        {
            velocity = Vector3.zero;
            inertia = Vector3.zero;
        }

        lastPosition = root.position;
        wasHeld = held;
        Vector3 pull = root.InverseTransformDirection(Physics.gravity - inertia * 0.65f).normalized;

        // Work from the fixed end at the diaphragm towards the earpieces.
        // Rebuild each segment at its original length as it bends and settles.
        int anchor = bones.Length - 1;
        positions[anchor] = restPositions[anchor];
        for (int i = anchor - 1; i >= 2; i--)
        {
            Vector3 restSegment = restPositions[i] - restPositions[i + 1];
            float progress = (float)(anchor - i) / (anchor - 2);
            float weight = held ? 0.95f * Mathf.SmoothStep(0f, 1f, progress) : 0f;
            Vector3 target = Vector3.Slerp(restSegment.normalized, pull, weight);
            float response = Mathf.Lerp(22f, 7f, progress);
            directions[i] = Vector3.Slerp(directions[i], target, 1f - Mathf.Exp(-response * deltaTime));
            positions[i] = positions[i + 1] + directions[i] * restSegment.magnitude;
        }

        Quaternion branchBend = SegmentBend(2);
        for (int i = 0; i < 2; i++)
        {
            Vector3 branch = positions[2] + branchBend * (restPositions[i] - restPositions[2]);
            bones[i].SetPositionAndRotation(root.TransformPoint(branch), root.rotation * branchBend * restRotations[i]);
        }

        // Apply in hierarchy order so moving a parent cannot disturb an already posed child.
        for (int i = 2; i < bones.Length; i++)
        {
            Quaternion bend = i == anchor ? Quaternion.identity : SegmentBend(i);
            bones[i].SetPositionAndRotation(
                root.TransformPoint(positions[i]), root.rotation * bend * restRotations[i]);
        }
    }

    private void Wear(Transform head)
    {
        int anchor = bones.Length - 1;
        Vector3 up = Vector3.up;
        Vector3 right = Vector3.ProjectOnPlane(head.right, up).normalized;
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, up).normalized;
        // Where the two ear tubes join, just under the chin.
        Vector3 junction = head.position - up * 0.26f + forward * 0.07f;
        Vector3 start = root.TransformPoint(restPositions[anchor]);
        float span = Vector3.Distance(start, junction);
        Vector3 c1 = start - up * span * 0.25f;
        Vector3 c2 = junction - up * span * 0.35f + forward * 0.05f;

        positions[anchor] = restPositions[anchor];
        for (int i = anchor - 1; i >= 2; i--)
        {
            float t = (float)(anchor - i) / (anchor - 2);
            float u = 1f - t;
            Vector3 world = u * u * u * start + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * junction;
            positions[i] = root.InverseTransformPoint(world);
        }
        for (int i = 2; i < anchor; i++)
        {
            Vector3 segment = positions[i] - positions[i + 1];
            if (segment.sqrMagnitude > 1e-8f) directions[i] = segment.normalized;
        }

        for (int i = 2; i < bones.Length; i++)
        {
            Quaternion bend = i == anchor ? Quaternion.identity : SegmentBend(i);
            bones[i].SetPositionAndRotation(root.TransformPoint(positions[i]), root.rotation * bend * restRotations[i]);
        }

        // Earpieces in the ears (Ear.L to the left ear, Ear.R to the right).
        Quaternion branchBend = SegmentBend(2);
        bones[0].SetPositionAndRotation(head.position - right * 0.075f - up * 0.03f, root.rotation * branchBend * restRotations[0]);
        bones[1].SetPositionAndRotation(head.position + right * 0.075f - up * 0.03f, root.rotation * branchBend * restRotations[1]);
        velocity = Vector3.zero;
        inertia = Vector3.zero;
    }

    private Quaternion SegmentBend(int segment) =>
        Quaternion.FromToRotation(restPositions[segment] - restPositions[segment + 1], directions[segment]);
}
#endif
