using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Voice-driven body control for the OSCE virtual patient: stand, sit, lie down, walk to
/// a place or across the room and come back, turn, raise a hand or leg, look left/right,
/// open the mouth, close the eyes, nod… Commands come from the student's final transcript
/// (see <see cref="PatientCommandParser"/>) through <see cref="PatientConversationBody"/>,
/// or from the "Run Test Command" context menu in Play Mode.
///
/// Everything is procedural (no extra animation clips): the bed-edge stand pose from
/// <see cref="PatientBedRest"/> is reused, the rig root is moved and turned for walking,
/// and a light gait cycle swings the legs and arms. Every bone or blendshape this component
/// overrides is restored at the start of the next frame, so Convai gaze, lip sync and the
/// existing posture scripts keep working from their own pose.
/// Runs after Convai gaze and the facial compositor (order 20000) so its pose wins.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(20050)]
public sealed class PatientBodyCommands : MonoBehaviour
{
    [Serializable]
    public sealed class NamedDestination
    {
        [Tooltip("Words the student may say, e.g. \"window\", \"شباك\".")]
        public string[] spokenNames = Array.Empty<string>();
        [Tooltip("Where the patient should stand. Its forward axis is the direction he faces on arrival.")]
        public Transform point;
    }

    [Header("Walking")]
    [SerializeField, Range(0.2f, 1.2f)] private float walkSpeed = 0.5f;
    [SerializeField, Range(30f, 360f)] private float turnSpeed = 130f;
    [SerializeField, Range(0.25f, 0.8f)] private float stepLength = 0.4f;
    [Tooltip("Longest single walk in metres (also used for \"the other side of the room\").")]
    [SerializeField, Range(0.5f, 10f)] private float maxWalkDistance = 3.5f;
    [SerializeField, Range(0.3f, 2f)] private float stopDistanceFromPlayer = 0.9f;
    [SerializeField, Range(0.2f, 1.5f)] private float stopDistanceFromObjects = 0.6f;
    [SerializeField, Range(0.1f, 0.5f)] private float bodyRadius = 0.22f;
    [Tooltip("After \"come back\" the patient sits back on the bed edge unless another command follows.")]
    [SerializeField] private bool sitAfterReturning = true;
    [Tooltip("Optional. Renderers under this object define the walkable room. Leave empty to auto-detect RoomInteriorShell.")]
    [SerializeField] private Transform roomBoundsRoot;
    [Tooltip("Optional named places, checked before scene objects are searched by name.")]
    [SerializeField] private NamedDestination[] destinations = Array.Empty<NamedDestination>();
    [SerializeField] private LayerMask obstacleLayers = ~0;

    [Header("Gestures")]
    [Tooltip("Seconds a raised hand or leg, head turn, open mouth or closed eyes is held. 0 = hold until told to stop.")]
    [SerializeField, Min(0f)] private float gestureHoldSeconds = 30f;
    [SerializeField, Range(0.1f, 1.5f)] private float gestureBlendSeconds = 0.55f;
    [SerializeField, Range(10f, 80f)] private float lookYawDegrees = 55f;
    [SerializeField, Range(5f, 45f)] private float lookPitchDegrees = 22f;
    [SerializeField, Range(0f, 30f)] private float jawOpenDegrees = 14f;
    [Tooltip("Weight for Jaw_Open / Mouth_Open blendshapes when the mouth opens (100 is used if the rig has no jaw bone).")]
    [SerializeField, Range(0f, 100f)] private float mouthOpenBlendshape = 55f;

    [Header("Testing")]
    [SerializeField] private string testCommand = "Stand up, walk to the other side of the room and then come back";
    [SerializeField] private bool logCommands = true;

    // ---------- references ----------
    private PatientConversationBody body;
    private Animator rig;
    private PulseOximeterPatientReadout pulseOximeter;
    private Transform moveRoot;
    private bool ready;

    private Transform hips, neck, head, jaw;
    private readonly Transform[] upperLeg = new Transform[2], lowerLeg = new Transform[2], foot = new Transform[2];
    private readonly Transform[] upperArm = new Transform[2], lowerArm = new Transform[2], hand = new Transform[2], fingerTip = new Transform[2];

    private readonly List<(SkinnedMeshRenderer renderer, int index)> mouthShapes = new List<(SkinnedMeshRenderer, int)>();
    private readonly List<(SkinnedMeshRenderer renderer, int index)> tongueShapes = new List<(SkinnedMeshRenderer, int)>();
    private readonly List<(SkinnedMeshRenderer renderer, int index)> blinkShapes = new List<(SkinnedMeshRenderer, int)>();

    // ---------- overrides restored next frame ----------
    private struct SavedBone { public Transform bone; public Quaternion rotation; public Vector3 position; }
    private struct SavedShape { public SkinnedMeshRenderer renderer; public int index; public float weight; }
    private readonly List<SavedBone> savedBones = new List<SavedBone>();
    private readonly HashSet<Transform> savedBoneSet = new HashSet<Transform>();
    private readonly List<SavedShape> savedShapes = new List<SavedShape>();

    // ---------- command queue ----------
    private readonly List<PatientBodyCommand> queue = new List<PatientBodyCommand>();
    private PatientBodyCommand current;
    private bool hasCurrent;
    private int stage;
    private float stageStarted;

    // ---------- locomotion ----------
    private bool rootControlled;
    private Vector3 homeRootPosition;
    private Quaternion homeRootRotation;
    private Vector3 homeHips;
    private float homeYaw;
    private Vector3 bodyPosition;
    private float bodyYaw;
    private float floorY;
    private readonly List<Vector3> path = new List<Vector3>();
    private int pathIndex;
    private float? finalYaw;
    private bool walkBackwards;
    private bool locomotionActive;
    private float gaitPhase;
    private float gaitWeight;
    private float gaitDrive;
    private NavMeshPath navPath; // created in Bind: Unity forbids it in a field initialiser
    private Bounds? roomBounds;

    // ---------- gestures ----------
    private readonly float[] handTarget = new float[2], handWeight = new float[2], handRelease = new float[2];
    private readonly float[] legTarget = new float[2], legWeight = new float[2], legRelease = new float[2];
    private Vector2 lookTarget, look;
    private float lookRelease;
    private float nodStart = float.NegativeInfinity, shakeStart = float.NegativeInfinity;
    private float mouthTarget, mouthWeight, mouthRelease;
    private float tongueTarget, tongueWeight;
    private float eyesTarget, eyesWeight, eyesRelease;

    private const float RaiseHandSeconds = 1.15f, LowerHandSeconds = 0.95f;
    private readonly PatientArmRig[] armRig = new PatientArmRig[2];

    /// <summary>A hand or leg is on its way up or down right now.</summary>
    public bool IsStrainingToMove
    {
        get
        {
            for (int i = 0; i < 2; i++)
                if (Mathf.Abs(handWeight[i] - handTarget[i]) > 0.02f || Mathf.Abs(legWeight[i] - legTarget[i]) > 0.02f)
                    return true;
            return false;
        }
    }

    public bool IsAwayFromBed => rootControlled;
    public bool IsBusy => hasCurrent || queue.Count > 0;
    public bool IsWalking => locomotionActive;
    public bool HasRaisedHand => handTarget[0] > 0f || handTarget[1] > 0f || handWeight[0] > 0.01f || handWeight[1] > 0.01f;

    /// <summary>Called by <see cref="PatientConversationBody"/> once its rig is ready.</summary>
    public void Bind(PatientConversationBody owner, Animator animator, PulseOximeterPatientReadout oximeter)
    {
        body = owner;
        rig = animator;
        pulseOximeter = oximeter;
        ready = false;
        navPath ??= new NavMeshPath();
        if (!rig || !rig.isHuman)
            return;

        moveRoot = ChooseMoveRoot();
        hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        neck = rig.GetBoneTransform(HumanBodyBones.Neck);
        head = rig.GetBoneTransform(HumanBodyBones.Head);
        jaw = rig.GetBoneTransform(HumanBodyBones.Jaw) ?? FindChild(rig.transform, "jawroot") ?? FindChild(rig.transform, "jaw");
        Bones(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, upperLeg);
        Bones(HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, lowerLeg);
        Bones(HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, foot);
        Bones(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, upperArm);
        Bones(HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, lowerArm);
        Bones(HumanBodyBones.LeftHand, HumanBodyBones.RightHand, hand);
        Bones(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal, fingerTip);
        armRig[0] = PatientArmRig.Create(rig, true);
        armRig[1] = PatientArmRig.Create(rig, false);
        FindBlendshapes();
        ready = hips && head && upperLeg[0] && upperLeg[1] && lowerLeg[0] && lowerLeg[1] &&
                foot[0] && foot[1] && upperArm[0] && upperArm[1] && lowerArm[0] && lowerArm[1] && hand[0] && hand[1];
        if (!ready)
            Debug.LogWarning("Patient body commands need a humanoid rig with arms, legs, hips and head.", this);
    }

    /// <summary>
    /// Walk the whole patient object (voice audio, colliders and exam targets follow), unless
    /// that object also holds the bed or the player; then move only the animated rig.
    /// </summary>
    private Transform ChooseMoveRoot()
    {
        Transform candidate = transform;
        if (rig.transform != candidate && !rig.transform.IsChildOf(candidate))
            return rig.transform;
        Transform bed = body ? body.Bed : null;
        Camera viewer = Camera.main;
        if ((bed && bed.IsChildOf(candidate)) || (viewer && viewer.transform.IsChildOf(candidate)))
            return rig.transform;
        return candidate;
    }

    private void Bones(HumanBodyBones left, HumanBodyBones right, Transform[] into)
    {
        into[0] = rig.GetBoneTransform(left);
        into[1] = rig.GetBoneTransform(right);
    }

    private static Transform FindChild(Transform root, string fragment)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                return child;
        return null;
    }

    private void FindBlendshapes()
    {
        mouthShapes.Clear();
        tongueShapes.Clear();
        blinkShapes.Clear();
        foreach (SkinnedMeshRenderer renderer in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Mesh mesh = renderer.sharedMesh;
            if (!mesh)
                continue;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string key = LettersOnly(mesh.GetBlendShapeName(i));
                if (key.EndsWith("jawopen") || key.EndsWith("mouthopen"))
                    mouthShapes.Add((renderer, i));
                else if (key.EndsWith("tongueout") || key.EndsWith("tongueextend"))
                    tongueShapes.Add((renderer, i));
                else if (key.Contains("eyeblink") || key.Contains("eyesblink") || key.EndsWith("eyesclosed"))
                    blinkShapes.Add((renderer, i));
            }
        }
    }

    private static string LettersOnly(string value)
    {
        var chars = new System.Text.StringBuilder(value.Length);
        foreach (char c in value)
            if (char.IsLetter(c))
                chars.Append(char.ToLowerInvariant(c));
        return chars.ToString();
    }

    // =====================================================================
    // Command input
    // =====================================================================

    /// <summary>
    /// Parses a final student transcript. Returns true when it was a body command this
    /// component took over (the caller should then not run its own voice-command checks).
    /// </summary>
    public bool TryHandleTranscript(string transcript, bool log = false)
    {
        if (!ready || !isActiveAndEnabled)
            return false;
        List<PatientBodyCommand> commands = PatientCommandParser.Parse(transcript);
        if (commands.Count == 0)
            return false;

        bool oximeterBusy = pulseOximeter != null && pulseOximeter.IsDeviceInUse;
        bool idle = !IsBusy && !locomotionActive;
        for (int i = commands.Count - 1; i >= 0; i--)
        {
            PatientBodyCommand command = commands[i];
            // While the student is using the pulse oximeter, "raise your hand" means present a finger.
            if (command.Action == PatientBodyAction.RaiseHand && oximeterBusy)
                commands.RemoveAt(i);
            // "Lower your hand" belongs to the oximeter when only its finger pose is up.
            else if (command.Action == PatientBodyAction.LowerHand && !HasRaisedHand &&
                     pulseOximeter != null && pulseOximeter.IsPresentingFinger)
                commands.RemoveAt(i);
            else if (command.Action == PatientBodyAction.Stop && idle && commands.Count == 1)
                commands.RemoveAt(i);
        }
        if (commands.Count == 0)
            return false;

        if (log || logCommands)
            Debug.Log($"Patient body command: \"{transcript}\" → {string.Join(", ", commands)}", this);
        Submit(commands);
        return true;
    }

    /// <summary>Used by the existing bed voice phrases and the ECG flow.</summary>
    public void RequestPosture(bool lieDown)
    {
        Submit(new List<PatientBodyCommand>
        {
            new PatientBodyCommand(lieDown ? PatientBodyAction.LieDown : PatientBodyAction.Sit)
        });
    }

    public void Submit(List<PatientBodyCommand> commands)
    {
        bool onlyGestures = commands.TrueForAll(c => c.IsGesture);
        if (onlyGestures && (IsBusy || locomotionActive))
        {
            // A gesture while walking ("look at me", "raise your hand") must not stop the walk.
            foreach (PatientBodyCommand command in commands)
                ApplyGesture(command);
            return;
        }

        for (int i = 0; i < commands.Count; i++)
        {
            PatientBodyAction action = commands[i].Action;
            if (action == PatientBodyAction.StandOrStop)
            {
                commands[i] = new PatientBodyCommand(IsBusy || locomotionActive || body.IsStanding
                    ? PatientBodyAction.Stop
                    : PatientBodyAction.Stand);
            }
        }

        // A new instruction replaces whatever the patient was doing.
        queue.Clear();
        if (hasCurrent)
            FinishCurrent();
        HaltLocomotion();
        foreach (PatientBodyCommand command in commands)
            if (command.Action != PatientBodyAction.Stop)
                queue.Add(command);
    }

    [ContextMenu("Run Test Command (Play Mode)")]
    private void RunTestCommand()
    {
        if (!Application.isPlaying)
            return;
        if (!TryHandleTranscript(testCommand, true))
            Debug.LogWarning($"Patient body command did not match: {testCommand}", this);
    }

    [ContextMenu("Return Patient To Bed (Play Mode)")]
    private void ReturnPatientToBed()
    {
        if (Application.isPlaying)
            Submit(new List<PatientBodyCommand> { new PatientBodyCommand(PatientBodyAction.ReturnToBed) });
    }

    // =====================================================================
    // Frame loop
    // =====================================================================

    private void Update() => RestoreOverrides();

    private void OnDisable()
    {
        RestoreOverrides();
        queue.Clear();
        hasCurrent = false;
        HaltLocomotion();
        if (rootControlled && moveRoot)
            moveRoot.SetPositionAndRotation(homeRootPosition, homeRootRotation);
        rootControlled = false;
        for (int i = 0; i < 2; i++)
            handTarget[i] = handWeight[i] = legTarget[i] = legWeight[i] = 0f;
        look = lookTarget = Vector2.zero;
        mouthTarget = mouthWeight = tongueTarget = tongueWeight = eyesTarget = eyesWeight = 0f;
    }

    private void LateUpdate()
    {
        if (!ready || !body)
            return;
        float dt = Time.deltaTime;
        float now = Time.time;

        TickQueue(now);
        TickLocomotion(dt);
        if (rootControlled)
            ApplyRootPose();
        TickGestureTimers(now);

        Vector3 right = BodyRight();
        Vector3 forward = Vector3.Cross(right, Vector3.up).normalized;
        ApplyGait(right, forward);
        ApplyHands(dt, right, forward);
        ApplyLegs(dt, right, forward);
        ApplyHead(dt, now, right);
        ApplyFace(dt);
    }

    private void RestoreOverrides()
    {
        for (int i = savedBones.Count - 1; i >= 0; i--)
        {
            SavedBone saved = savedBones[i];
            if (!saved.bone)
                continue;
            saved.bone.localRotation = saved.rotation;
            saved.bone.localPosition = saved.position;
        }
        savedBones.Clear();
        savedBoneSet.Clear();
        foreach (SavedShape saved in savedShapes)
            if (saved.renderer)
                saved.renderer.SetBlendShapeWeight(saved.index, saved.weight);
        savedShapes.Clear();
    }

    private void Record(Transform bone)
    {
        if (bone && savedBoneSet.Add(bone))
            savedBones.Add(new SavedBone { bone = bone, rotation = bone.localRotation, position = bone.localPosition });
    }

    private void SetShape(SkinnedMeshRenderer renderer, int index, float weight)
    {
        savedShapes.Add(new SavedShape { renderer = renderer, index = index, weight = renderer.GetBlendShapeWeight(index) });
        renderer.SetBlendShapeWeight(index, weight);
    }

    // =====================================================================
    // Queue
    // =====================================================================

    private void TickQueue(float now)
    {
        if (!hasCurrent)
        {
            if (queue.Count == 0)
                return;
            current = queue[0];
            queue.RemoveAt(0);
            hasCurrent = true;
            stage = 0;
            stageStarted = now;
        }

        bool done;
        try
        {
            done = RunCurrent(now);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            done = true;
        }
        if (done)
            FinishCurrent();
    }

    private void FinishCurrent()
    {
        hasCurrent = false;
        stage = 0;
    }

    private void InsertFirst(params PatientBodyCommand[] commands)
    {
        queue.InsertRange(0, commands);
    }

    private void NextStage(float now)
    {
        stage++;
        stageStarted = now;
    }

    /// <summary>Runs one step of the current command; returns true when it is finished.</summary>
    private bool RunCurrent(float now)
    {
        float elapsed = now - stageStarted;
        switch (current.Action)
        {
            case PatientBodyAction.Stand:
                return RunPosture(-1, now, elapsed);
            case PatientBodyAction.Sit:
                if (rootControlled)
                {
                    InsertFirst(new PatientBodyCommand(PatientBodyAction.ReturnToBed), current);
                    return true;
                }
                return RunPosture(0, now, elapsed);
            case PatientBodyAction.LieDown:
                if (rootControlled)
                {
                    InsertFirst(new PatientBodyCommand(PatientBodyAction.ReturnToBed), current);
                    return true;
                }
                if (!body.HasBedRest)
                    return true;
                return RunPosture(1, now, elapsed);

            case PatientBodyAction.WalkAround:
                InsertFirst(new PatientBodyCommand(PatientBodyAction.WalkToOtherSide),
                            new PatientBodyCommand(PatientBodyAction.ReturnToBed));
                return true;

            case PatientBodyAction.WalkTo:
            case PatientBodyAction.WalkToOtherSide:
            case PatientBodyAction.WalkRelative:
            case PatientBodyAction.ComeHere:
                return RunWalk(now, elapsed);

            case PatientBodyAction.ReturnToBed:
                return RunReturn(now, elapsed);

            case PatientBodyAction.Turn:
            case PatientBodyAction.FacePlayer:
                return RunTurn(now, elapsed);

            case PatientBodyAction.Stop:
                HaltLocomotion();
                return true;

            default:
                if (stage == 0)
                {
                    ApplyGesture(current);
                    NextStage(now);
                    return queue.Count == 0;
                }
                // Let a gesture be seen before the next instruction in the same sentence.
                return elapsed >= 1.2f;
        }
    }

    private bool RunPosture(float target, float now, float elapsed)
    {
        if (stage == 0)
        {
            if (PostureIs(target))
                return true;
            ReleaseLegs();
            LowerOximeterHand();
            if (target < 0) body.RequestStand();
            else if (target > 0) body.RequestLieDown();
            else body.RequestSit();
            NextStage(now);
            return false;
        }
        return PostureIs(target) || elapsed > 12f;
    }

    private bool PostureIs(float target) =>
        target < 0 ? body.IsStanding : target > 0 ? body.IsLyingDown : body.IsSeated;

    private bool EnsureStanding()
    {
        if (body.IsStanding)
            return true;
        if (!body.HasBedRest)
        {
            Debug.LogWarning("The patient cannot stand: PatientConversationBody has no Bed reference.", this);
            return false;
        }
        InsertFirst(new PatientBodyCommand(PatientBodyAction.Stand), current);
        return false;
    }

    private bool RunWalk(float now, float elapsed)
    {
        if (stage == 0)
        {
            if (!EnsureStanding())
                return true;
            BeginRootControl();
            if (!PlanWalk(current))
                return true;
            NextStage(now);
            return false;
        }
        if (elapsed > 40f)
        {
            Debug.LogWarning("Patient walk timed out.", this);
            HaltLocomotion();
            return true;
        }
        return !locomotionActive;
    }

    private bool RunReturn(float now, float elapsed)
    {
        if (stage == 0)
        {
            if (!rootControlled)
            {
                if (sitAfterReturning && queue.Count == 0 && body.IsStanding)
                    InsertFirst(new PatientBodyCommand(PatientBodyAction.Sit));
                return true;
            }
            if (!body.IsStanding)
            {
                InsertFirst(new PatientBodyCommand(PatientBodyAction.Stand), current);
                return true;
            }
            StartPath(PlanPath(bodyPosition, homeHips), homeYaw, false);
            NextStage(now);
            return false;
        }
        if (locomotionActive && elapsed < 40f)
            return false;

        HaltLocomotion();
        rootControlled = false;
        moveRoot.SetPositionAndRotation(homeRootPosition, homeRootRotation);
        if (sitAfterReturning && queue.Count == 0)
            InsertFirst(new PatientBodyCommand(PatientBodyAction.Sit));
        return true;
    }

    private bool RunTurn(float now, float elapsed)
    {
        if (stage == 0)
        {
            if (!body.IsStanding)
            {
                // Seated or lying: turn the head instead of the whole body.
                if (current.Action == PatientBodyAction.FacePlayer)
                    ApplyGesture(new PatientBodyCommand(PatientBodyAction.Look) { Look = PatientLookDirection.AtPlayer });
                else if (Mathf.Abs(current.TurnDegrees) < 135f)
                    ApplyGesture(new PatientBodyCommand(PatientBodyAction.Look)
                    {
                        Look = current.TurnDegrees < 0 ? PatientLookDirection.Left : PatientLookDirection.Right
                    });
                return true;
            }
            BeginRootControl();
            float yaw = current.Action == PatientBodyAction.FacePlayer && TryGetPlayer(out Vector3 player)
                ? YawOf(player - bodyPosition)
                : bodyYaw + current.TurnDegrees;
            StartPath(new List<Vector3>(), yaw, false);
            NextStage(now);
            return false;
        }
        return !locomotionActive || elapsed > 10f;
    }

    // =====================================================================
    // Walking
    // =====================================================================

    private void BeginRootControl()
    {
        if (rootControlled)
            return;
        LowerOximeterHand();
        homeRootPosition = moveRoot.position;
        homeRootRotation = moveRoot.rotation;
        homeHips = hips.position;
        homeYaw = YawOf(Vector3.Cross(BodyRight(), Vector3.up));
        bodyPosition = homeHips;
        bodyYaw = homeYaw;
        floorY = Mathf.Min(foot[0].position.y, foot[1].position.y) - 0.08f;
        roomBounds = FindRoomBounds();
        rootControlled = true;
    }

    private bool PlanWalk(PatientBodyCommand command)
    {
        Vector3 destination;
        float? faceYaw = null;
        bool backwards = false;
        switch (command.Action)
        {
            case PatientBodyAction.ComeHere:
                if (!TryGetPlayer(out Vector3 player))
                    return false;
                Vector3 toPlayer = Flat(player - bodyPosition);
                if (toPlayer.magnitude <= stopDistanceFromPlayer + 0.1f)
                {
                    StartPath(new List<Vector3>(), YawOf(toPlayer), false);
                    return true;
                }
                destination = player - toPlayer.normalized * stopDistanceFromPlayer;
                faceYaw = YawOf(toPlayer);
                break;

            case PatientBodyAction.WalkToOtherSide:
                if (!TryFindOtherSide(out destination))
                {
                    Debug.LogWarning("Patient could not find open space to walk to.", this);
                    return false;
                }
                if (Flat(destination - bodyPosition).magnitude < 0.4f)
                    return false;
                break;

            case PatientBodyAction.WalkRelative:
                Vector3 facing = Quaternion.Euler(0f, bodyYaw, 0f) * Vector3.forward;
                Vector3 sideways = Quaternion.Euler(0f, bodyYaw + 90f, 0f) * Vector3.forward;
                Vector3 direction = command.Direction switch
                {
                    PatientRelativeDirection.Back => -facing,
                    PatientRelativeDirection.Left => -sideways,
                    PatientRelativeDirection.Right => sideways,
                    _ => facing
                };
                float distance = Mathf.Clamp(command.Distance <= 0 ? 1f : command.Distance, 0.2f, maxWalkDistance);
                // Short steps back are taken facing forward; longer ones turn round.
                backwards = command.Direction == PatientRelativeDirection.Back && distance <= 1.01f;
                destination = bodyPosition + direction * distance;
                if (backwards)
                    faceYaw = bodyYaw;
                break;

            default:
                if (!TryResolveTarget(command.Target, out destination, out faceYaw))
                {
                    Debug.LogWarning($"Patient does not know where \"{command.Target}\" is. Add it to Destinations on PatientBodyCommands.", this);
                    return false;
                }
                break;
        }

        List<Vector3> waypoints = PlanPath(bodyPosition, destination);
        if (waypoints.Count == 0)
            return false;
        StartPath(waypoints, faceYaw, backwards);
        return true;
    }

    private void StartPath(List<Vector3> waypoints, float? faceYaw, bool backwards)
    {
        path.Clear();
        path.AddRange(waypoints);
        pathIndex = 0;
        finalYaw = faceYaw;
        walkBackwards = backwards;
        locomotionActive = true;
    }

    private void HaltLocomotion()
    {
        path.Clear();
        pathIndex = 0;
        finalYaw = null;
        locomotionActive = false;
    }

    private void TickLocomotion(float dt)
    {
        gaitDrive = 0f;
        if (!locomotionActive || !rootControlled)
        {
            gaitWeight = Mathf.MoveTowards(gaitWeight, 0f, dt * 2.5f);
            return;
        }

        float turned = 0f;
        float moved = 0f;
        if (pathIndex < path.Count)
        {
            Vector3 toTarget = Flat(path[pathIndex] - bodyPosition);
            float distance = toTarget.magnitude;
            bool lastPoint = pathIndex == path.Count - 1;
            if (distance < (lastPoint ? 0.03f : 0.15f))
            {
                pathIndex++;
            }
            else
            {
                float desiredYaw = YawOf(walkBackwards ? -toTarget : toTarget);
                float error = Mathf.DeltaAngle(bodyYaw, desiredYaw);
                turned = Mathf.Clamp(error, -turnSpeed * dt, turnSpeed * dt);
                bodyYaw += turned;
                // Turn on the spot first, then walk while steering.
                float alignment = Mathf.Clamp01(1f - (Mathf.Abs(error) - 15f) / 45f);
                float ease = lastPoint ? Mathf.Clamp01(distance / 0.35f) * 0.75f + 0.25f : 1f;
                float speed = walkSpeed * (walkBackwards ? 0.55f : 1f) * alignment * ease *
                              Mathf.Lerp(0.35f, 1f, gaitWeight);
                moved = Mathf.Min(distance, speed * dt);
                bodyPosition += toTarget / distance * moved;
            }
        }
        else if (finalYaw.HasValue && Mathf.Abs(Mathf.DeltaAngle(bodyYaw, finalYaw.Value)) > 1.5f)
        {
            float error = Mathf.DeltaAngle(bodyYaw, finalYaw.Value);
            turned = Mathf.Clamp(error, -turnSpeed * dt, turnSpeed * dt);
            bodyYaw += turned;
        }
        else
        {
            if (finalYaw.HasValue)
                bodyYaw = finalYaw.Value;
            locomotionActive = false;
        }

        float stride = moved / Mathf.Max(stepLength, 0.1f) + Mathf.Abs(turned) / 40f;
        gaitPhase += stride * Mathf.PI * (walkBackwards ? -1f : 1f);
        gaitDrive = moved > 0.0001f || Mathf.Abs(turned) > 0.01f ? 1f : 0f;
        gaitWeight = Mathf.MoveTowards(gaitWeight, locomotionActive ? 1f : 0f, dt * 2.5f);
    }

    private void ApplyRootPose()
    {
        moveRoot.rotation = Quaternion.AngleAxis(bodyYaw - homeYaw, Vector3.up) * homeRootRotation;
        Vector3 delta = Flat(bodyPosition - hips.position);
        moveRoot.position += delta;
    }

    private List<Vector3> PlanPath(Vector3 from, Vector3 to)
    {
        var waypoints = new List<Vector3>();
        if (NavMesh.SamplePosition(new Vector3(from.x, floorY, from.z), out NavMeshHit start, 1.2f, NavMesh.AllAreas) &&
            NavMesh.SamplePosition(new Vector3(to.x, floorY, to.z), out NavMeshHit end, 1.5f, NavMesh.AllAreas) &&
            NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, navPath) &&
            navPath.status == NavMeshPathStatus.PathComplete)
        {
            Vector3[] corners = navPath.corners;
            for (int i = 1; i < corners.Length; i++)
                waypoints.Add(new Vector3(corners[i].x, from.y, corners[i].z));
            if (waypoints.Count > 0)
                return waypoints;
        }

        Vector3 clamped = ClampToRoom(ClampByObstacles(from, to));
        if (Flat(clamped - from).magnitude > 0.05f)
            waypoints.Add(new Vector3(clamped.x, from.y, clamped.z));
        return waypoints;
    }

    private Vector3 ClampByObstacles(Vector3 from, Vector3 to)
    {
        Vector3 flat = Flat(to - from);
        float distance = flat.magnitude;
        if (distance < 0.01f)
            return from;
        float free = FreeDistance(from, flat / distance, distance + bodyRadius);
        float allowed = Mathf.Min(distance, Mathf.Max(0f, free - 0.15f));
        return from + flat / distance * allowed;
    }

    private float FreeDistance(Vector3 from, Vector3 direction, float maxDistance)
    {
        Vector3 origin = new Vector3(from.x, floorY + 0.55f, from.z);
        RaycastHit[] hits = Physics.SphereCastAll(origin, bodyRadius, direction, maxDistance,
            obstacleLayers, QueryTriggerInteraction.Ignore);
        float free = maxDistance;
        foreach (RaycastHit hit in hits)
        {
            if (hit.distance <= 0f || IgnoreCollider(hit.collider))
                continue;
            free = Mathf.Min(free, hit.distance);
        }
        if (roomBounds.HasValue)
            free = Mathf.Min(free, DistanceToBoundsEdge(origin, direction, roomBounds.Value));
        return free;
    }

    private bool IgnoreCollider(Collider other)
    {
        if (!other)
            return true;
        Transform t = other.transform;
        if (t.IsChildOf(transform) || t.IsChildOf(moveRoot))
            return true;
        Camera viewer = Camera.main;
        if (viewer && t.IsChildOf(viewer.transform.root))
            return true;
        // Hand-held instruments and other dynamic props are not walls.
        Rigidbody attached = other.attachedRigidbody;
        return attached && !attached.isKinematic;
    }

    private bool TryFindOtherSide(out Vector3 destination)
    {
        Vector3 origin = homeHips;
        Vector3 homeForward = Quaternion.Euler(0f, homeYaw, 0f) * Vector3.forward;
        float bestScore = float.NegativeInfinity;
        destination = origin;
        for (int i = 0; i < 24; i++)
        {
            Vector3 direction = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
            float free = FreeDistance(origin, direction, 12f);
            float usable = Mathf.Min(free - stopDistanceFromObjects, maxWalkDistance);
            if (usable < 0.6f)
                continue;
            float score = usable + 1.2f * Vector3.Dot(direction, homeForward);
            if (score > bestScore)
            {
                bestScore = score;
                destination = origin + direction * usable;
            }
        }
        return bestScore > float.NegativeInfinity;
    }

    private static readonly (string[] spoken, string[] sceneNames)[] TargetAliases =
    {
        (new[] { "door", "exit", "باب", "الباب" }, new[] { "door" }),
        (new[] { "window", "شباك", "نافذه", "دريشه" }, new[] { "window" }),
        (new[] { "tv", "television", "screen", "monitor", "تلفزيون", "تلفاز", "شاشه" }, new[] { "tv", "television", "screen", "monitor" }),
        (new[] { "chair", "stool", "seat", "كرسي" }, new[] { "chair", "stool" }),
        (new[] { "sofa", "couch", "كنبه", "قنفه", "كنب" }, new[] { "sofa", "couch" }),
        (new[] { "table", "desk", "طاوله", "ميز" }, new[] { "table", "desk" }),
        (new[] { "cabinet", "cupboard", "drawer", "credenza", "دولاب", "خزانه", "درج" }, new[] { "credenza", "cabinet", "drawer", "droor", "cupboard" }),
        (new[] { "curtain", "ستاره", "برده" }, new[] { "curtain" }),
        (new[] { "plant", "palm", "tree", "زرع", "نبته", "شجره" }, new[] { "plant", "palm" }),
        (new[] { "painting", "picture", "photo", "frame", "لوحه", "صوره", "برواز" }, new[] { "painting", "picture", "frame" }),
        (new[] { "sink", "basin", "مغسله" }, new[] { "sink", "basin" }),
        (new[] { "ecg", "machine", "cart", "تخطيط", "جهاز" }, new[] { "ecg" }),
        (new[] { "trolley", "trolly", "عربه" }, new[] { "trolly", "trolley", "cart" }),
    };

    private bool TryResolveTarget(string spoken, out Vector3 destination, out float? faceYaw)
    {
        destination = bodyPosition;
        faceYaw = null;
        string key = PatientCommandParser.NormalizeLetters((spoken ?? string.Empty).ToLowerInvariant()).Trim();
        if (key.Length == 0)
            return false;

        foreach (NamedDestination named in destinations ?? Array.Empty<NamedDestination>())
        {
            if (named == null || !named.point)
                continue;
            foreach (string name in named.spokenNames ?? Array.Empty<string>())
            {
                string n = PatientCommandParser.NormalizeLetters((name ?? string.Empty).ToLowerInvariant()).Trim();
                if (n.Length > 0 && (key.Contains(n) || n.Contains(key)))
                {
                    destination = named.point.position;
                    faceYaw = YawOf(named.point.forward);
                    return true;
                }
            }
        }

        var fragments = new List<string>();
        foreach (var alias in TargetAliases)
            foreach (string word in alias.spoken)
                if (ContainsWord(key, PatientCommandParser.NormalizeLetters(word)))
                {
                    fragments.AddRange(alias.sceneNames);
                    break;
                }
        if (fragments.Count == 0)
            foreach (string word in key.Split(' '))
                if (word.Length >= 3)
                    fragments.Add(word);
        if (fragments.Count == 0)
            return false;

        Transform best = null;
        float bestDistance = float.MaxValue;
        foreach (Transform candidate in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!candidate || candidate is RectTransform || candidate.IsChildOf(moveRoot) || candidate.IsChildOf(transform))
                continue;
            Camera viewer = Camera.main;
            if (viewer && candidate.IsChildOf(viewer.transform.root))
                continue;
            string name = candidate.name.ToLowerInvariant();
            bool match = false;
            foreach (string fragment in fragments)
                if (name.Contains(fragment)) { match = true; break; }
            if (!match)
                continue;
            float distance = Flat(candidate.position - bodyPosition).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }
        if (!best)
            return false;

        Vector3 surface = best.position;
        if (TryGetBounds(best, out Bounds bounds))
            surface = bounds.ClosestPoint(new Vector3(bodyPosition.x, bounds.center.y, bodyPosition.z));
        Vector3 fromObject = Flat(bodyPosition - surface);
        if (fromObject.sqrMagnitude < 0.0001f)
            fromObject = -(Quaternion.Euler(0f, bodyYaw, 0f) * Vector3.forward);
        destination = surface + fromObject.normalized * stopDistanceFromObjects;
        faceYaw = YawOf(-fromObject);
        return true;
    }

    private static bool ContainsWord(string text, string word) =>
        (" " + text + " ").Contains(" " + word + " ") || (" " + text + " ").Contains(" ال" + word + " ");

    private static bool TryGetBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer)
                continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return found;
    }

    private Bounds? FindRoomBounds()
    {
        Transform root = roomBoundsRoot;
        if (!root)
            foreach (Transform candidate in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (candidate.name.IndexOf("RoomInteriorShell", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    root = candidate;
                    break;
                }
        if (!root || !TryGetBounds(root, out Bounds bounds))
            return null;
        if (bounds.size.x < 1.5f || bounds.size.z < 1.5f || bounds.size.x > 40f || bounds.size.z > 40f)
            return null;
        if (!bounds.Contains(new Vector3(homeHips.x, bounds.center.y, homeHips.z)))
            return null;
        return bounds;
    }

    private Vector3 ClampToRoom(Vector3 point)
    {
        if (!roomBounds.HasValue)
            return point;
        Bounds b = roomBounds.Value;
        float margin = bodyRadius + 0.3f;
        point.x = Mathf.Clamp(point.x, b.min.x + margin, b.max.x - margin);
        point.z = Mathf.Clamp(point.z, b.min.z + margin, b.max.z - margin);
        return point;
    }

    private float DistanceToBoundsEdge(Vector3 origin, Vector3 direction, Bounds b)
    {
        float margin = bodyRadius + 0.3f;
        float distance = float.MaxValue;
        if (direction.x > 0.0001f) distance = Mathf.Min(distance, (b.max.x - margin - origin.x) / direction.x);
        if (direction.x < -0.0001f) distance = Mathf.Min(distance, (b.min.x + margin - origin.x) / direction.x);
        if (direction.z > 0.0001f) distance = Mathf.Min(distance, (b.max.z - margin - origin.z) / direction.z);
        if (direction.z < -0.0001f) distance = Mathf.Min(distance, (b.min.z + margin - origin.z) / direction.z);
        return Mathf.Max(0f, distance);
    }

    private static bool TryGetPlayer(out Vector3 position)
    {
        Camera viewer = Camera.main;
        position = viewer ? viewer.transform.position : Vector3.zero;
        return viewer;
    }

    // =====================================================================
    // Gestures
    // =====================================================================

    private void ApplyGesture(PatientBodyCommand command)
    {
        float now = Time.time;
        float release = gestureHoldSeconds > 0f ? now + gestureHoldSeconds : float.PositiveInfinity;
        switch (command.Action)
        {
            case PatientBodyAction.RaiseHand:
                LowerOximeterHand();
                ForSides(command.Side, PatientBodySide.Right, i => { handTarget[i] = 1f; handRelease[i] = release; });
                break;
            case PatientBodyAction.LowerHand:
                ForSides(command.Side, PatientBodySide.Both, i => handTarget[i] = 0f);
                break;
            case PatientBodyAction.RaiseLeg:
                ForSides(command.Side, PatientBodySide.Right, i => { legTarget[i] = 1f; legRelease[i] = release; });
                break;
            case PatientBodyAction.LowerLeg:
                ReleaseLegs();
                break;
            case PatientBodyAction.Look:
                lookRelease = release;
                lookTarget = command.Look switch
                {
                    PatientLookDirection.Left => new Vector2(-lookYawDegrees, 0f),
                    PatientLookDirection.Right => new Vector2(lookYawDegrees, 0f),
                    PatientLookDirection.Up => new Vector2(0f, -lookPitchDegrees),
                    PatientLookDirection.Down => new Vector2(0f, lookPitchDegrees),
                    _ => Vector2.zero
                };
                break;
            case PatientBodyAction.Nod:
                nodStart = now;
                break;
            case PatientBodyAction.ShakeHead:
                shakeStart = now;
                break;
            case PatientBodyAction.OpenMouth:
                mouthTarget = 1f;
                tongueTarget = 0f;
                mouthRelease = release;
                break;
            case PatientBodyAction.TongueOut:
                mouthTarget = 1f;
                tongueTarget = 1f;
                mouthRelease = release;
                break;
            case PatientBodyAction.CloseMouth:
                mouthTarget = tongueTarget = 0f;
                break;
            case PatientBodyAction.CloseEyes:
                eyesTarget = 1f;
                eyesRelease = release;
                break;
            case PatientBodyAction.OpenEyes:
                eyesTarget = 0f;
                break;
            case PatientBodyAction.Relax:
                handTarget[0] = handTarget[1] = 0f;
                ReleaseLegs();
                lookTarget = Vector2.zero;
                mouthTarget = tongueTarget = eyesTarget = 0f;
                break;
        }
    }

    private static void ForSides(PatientBodySide side, PatientBodySide fallback, Action<int> apply)
    {
        if (side == PatientBodySide.Unspecified)
            side = fallback;
        if (side == PatientBodySide.Left || side == PatientBodySide.Both) apply(0);
        if (side == PatientBodySide.Right || side == PatientBodySide.Both) apply(1);
    }

    private void ReleaseLegs() => legTarget[0] = legTarget[1] = 0f;

    private void LowerOximeterHand()
    {
        if (pulseOximeter != null && pulseOximeter.IsPresentingFinger)
            pulseOximeter.LowerRequestedHand();
    }

    private void TickGestureTimers(float now)
    {
        for (int i = 0; i < 2; i++)
        {
            if (now >= handRelease[i]) handTarget[i] = 0f;
            if (now >= legRelease[i]) legTarget[i] = 0f;
        }
        if (now >= lookRelease) lookTarget = Vector2.zero;
        if (now >= mouthRelease) mouthTarget = tongueTarget = 0f;
        if (now >= eyesRelease) eyesTarget = 0f;
        // A posture change takes over the legs.
        if (!PostureSettled())
            ReleaseLegs();
    }

    private bool PostureSettled() => body.IsStanding || body.IsSeated || body.IsLyingDown;

    private float Blend(float value, float target, float dt, float seconds) =>
        Mathf.MoveTowards(value, target, dt / Mathf.Max(0.05f, seconds));

    private Vector3 BodyRight()
    {
        Vector3 right = upperLeg[1].position - upperLeg[0].position;
        right.y = 0f;
        if (right.sqrMagnitude < 0.0001f)
            right = moveRoot.right;
        return right.normalized;
    }

    private void ApplyGait(Vector3 right, Vector3 forward)
    {
        if (gaitWeight <= 0.001f || !body.IsStanding)
            return;
        float w = Mathf.SmoothStep(0f, 1f, gaitWeight);
        float s = Mathf.Sin(gaitPhase);
        float c = Mathf.Cos(gaitPhase);
        const float ThighSwing = 21f, KneeBend = 38f, ArmSwing = 15f;

        // Hips: small bob and sway over the stance leg.
        Record(hips);
        hips.position += Vector3.up * (0.012f * (Mathf.Cos(2f * gaitPhase) - 1f) * w) +
                         right * (0.018f * s * w);

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? 1f : -1f;          // left leg leads on positive sine
            float swing = ThighSwing * s * side * w;  // + = forward
            float bend = KneeBend * Mathf.Max(0f, c * side) * w;

            Record(upperLeg[i]);
            upperLeg[i].rotation = Quaternion.AngleAxis(-swing, right) * upperLeg[i].rotation;
            Record(lowerLeg[i]);
            lowerLeg[i].rotation = Quaternion.AngleAxis(bend, right) * lowerLeg[i].rotation;
            Record(foot[i]);
            foot[i].rotation = Quaternion.AngleAxis(-bend * 0.35f, right) * foot[i].rotation;

            if (handWeight[i] > 0.01f)
                continue;
            // Arms swing opposite to the leg on the same side.
            Record(upperArm[i]);
            upperArm[i].rotation = Quaternion.AngleAxis(ArmSwing * s * side * w, right) * upperArm[i].rotation;
            Record(lowerArm[i]);
            lowerArm[i].rotation = Quaternion.AngleAxis(-8f * w, right) * lowerArm[i].rotation;
        }
    }

    /// <summary>
    /// Raises the hand the way a person does: the elbow bends and leads, the shoulder lifts a
    /// little, the forearm follows and the palm turns to the front. Every joint turns from where
    /// it is now, so it starts cleanly from sitting, standing or lying.
    /// </summary>
    private void ApplyHands(float dt, Vector3 right, Vector3 forward)
    {
        for (int i = 0; i < 2; i++)
        {
            handWeight[i] = Blend(handWeight[i], handTarget[i], dt, handTarget[i] > 0f ? RaiseHandSeconds : LowerHandSeconds);
            if (handWeight[i] <= 0.001f)
                continue;
            Vector3 outward = i == 0 ? -right : right;
            PatientArmRig arm = armRig[i];
            if (arm == null)
            {
                float w = Mathf.SmoothStep(0f, 1f, handWeight[i]);
                Record(upperArm[i]);
                Aim(upperArm[i], lowerArm[i], Vector3.up * 0.26f + outward * 0.6f + forward * 0.66f, w);
                Record(lowerArm[i]);
                Aim(lowerArm[i], hand[i], Vector3.up + forward * 0.2f, w);
                continue;
            }

            float t = handWeight[i];
            float upperWeight = Mathf.SmoothStep(0f, 1f, t / 0.85f);
            float lowerWeight = Mathf.SmoothStep(0f, 1f, (t - 0.06f) / 0.94f);
            float handFollow = Mathf.SmoothStep(0f, 1f, (t - 0.18f) / 0.82f);
            // A held-up arm is never perfectly still.
            float drift = (Mathf.PerlinNoise(Time.time * 0.45f, i * 9.1f) - 0.5f) * 0.05f * t;

            Vector3 upperAlong, lowerAlong, fingersAlong;
            if (body.IsLyingDown)
            {
                upperAlong = Vector3.up * 0.92f + forward * 0.2f + outward * 0.3f;
                lowerAlong = Vector3.up - forward * 0.16f;
                fingersAlong = Vector3.up - forward * 0.05f;
            }
            else
            {
                upperAlong = Vector3.up * (0.26f + drift) + forward * 0.66f + outward * 0.6f;
                lowerAlong = Vector3.up + forward * 0.2f - outward * (0.02f + drift);
                fingersAlong = Vector3.up + forward * 0.04f + outward * 0.03f;
            }
            Vector3 hinge = Vector3.Cross(upperAlong.normalized, lowerAlong.normalized);
            Quaternion upperGoal = arm.UpperRotation(upperAlong, hinge);
            Quaternion lowerGoal = arm.LowerRotation(lowerAlong, hinge);
            Quaternion handGoal = arm.HandRotation(fingersAlong, forward - outward * 0.22f);

            // Turning the palm happens along the whole forearm, not only at the wrist.
            Quaternion wrist = Quaternion.Inverse(lowerGoal) * handGoal;
            Vector3 axis = Quaternion.Inverse(lowerGoal) * lowerAlong.normalized;
            float along = wrist.x * axis.x + wrist.y * axis.y + wrist.z * axis.z;
            var twist = new Quaternion(axis.x * along, axis.y * along, axis.z * along, wrist.w).normalized;
            lowerGoal *= Quaternion.Slerp(Quaternion.identity, twist, 0.6f);

            Quaternion elbowNow = Quaternion.Inverse(upperArm[i].rotation) * lowerArm[i].rotation;
            Quaternion wristNow = Quaternion.Inverse(lowerArm[i].rotation) * hand[i].rotation;
            if (arm.Shoulder)
            {
                Quaternion shoulderNow = Quaternion.Inverse(arm.Shoulder.rotation) * upperArm[i].rotation;
                Record(arm.Shoulder);
                arm.Shoulder.rotation = Quaternion.AngleAxis(8f * Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.8f),
                    Vector3.Cross(outward, Vector3.up)) * arm.Shoulder.rotation;
                Record(upperArm[i]);
                upperArm[i].rotation = arm.Shoulder.rotation * Quaternion.Slerp(shoulderNow,
                    Quaternion.Inverse(arm.Shoulder.rotation) * upperGoal, upperWeight);
            }
            else
            {
                Record(upperArm[i]);
                upperArm[i].rotation = Quaternion.Slerp(upperArm[i].rotation, upperGoal, upperWeight);
            }

            float extraBend = 34f * Mathf.Sin(Mathf.PI * Mathf.SmoothStep(0f, 1f, t));
            Record(lowerArm[i]);
            lowerArm[i].rotation = Quaternion.AngleAxis(extraBend, arm.Hinge) * upperArm[i].rotation *
                Quaternion.Slerp(elbowNow, Quaternion.Inverse(upperGoal) * lowerGoal, lowerWeight);
            Record(hand[i]);
            hand[i].rotation = lowerArm[i].rotation *
                Quaternion.Slerp(wristNow, Quaternion.Inverse(lowerGoal) * handGoal, handFollow);
        }
    }

    private void ApplyLegs(float dt, Vector3 right, Vector3 forward)
    {
        bool canMoveLegs = !locomotionActive && gaitWeight < 0.05f && PostureSettled();
        for (int i = 0; i < 2; i++)
        {
            legWeight[i] = Blend(legWeight[i], canMoveLegs ? legTarget[i] : 0f, dt, gestureBlendSeconds * 1.3f);
            if (legWeight[i] <= 0.001f)
                continue;
            float w = Mathf.SmoothStep(0f, 1f, legWeight[i]);
            Record(upperLeg[i]);
            Record(lowerLeg[i]);
            if (body.IsLyingDown)
            {
                // Straight-leg raise toward the ceiling.
                Vector3 along = Flat(foot[i].position - upperLeg[i].position).normalized;
                Vector3 raised = (along * Mathf.Cos(40f * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(40f * Mathf.Deg2Rad)).normalized;
                Aim(upperLeg[i], lowerLeg[i], raised, w);
                Aim(lowerLeg[i], foot[i], raised, w);
            }
            else if (body.IsStanding)
            {
                // March: hip and knee flexed.
                Aim(upperLeg[i], lowerLeg[i], forward * 0.85f + Vector3.down * 0.55f, w);
                Aim(lowerLeg[i], foot[i], Vector3.down + forward * 0.12f, w);
            }
            else
            {
                // Seated knee extension.
                Vector3 thigh = (lowerLeg[i].position - upperLeg[i].position).normalized;
                Vector3 lifted = Quaternion.AngleAxis(-14f, right) * thigh;
                Aim(upperLeg[i], lowerLeg[i], lifted, w);
                Aim(lowerLeg[i], foot[i], forward + Vector3.up * 0.06f, w);
            }
        }
    }

    private void ApplyHead(float dt, float now, Vector3 right)
    {
        look = Vector2.MoveTowards(look, lookTarget, dt * Mathf.Max(lookYawDegrees, 30f) / Mathf.Max(0.1f, gestureBlendSeconds));
        Vector2 total = look;
        float nod = now - nodStart;
        if (nod < 1.8f)
            total.y += Mathf.Sin(nod * Mathf.PI * 2f * 1.7f) * 11f * Mathf.Sin(Mathf.PI * nod / 1.8f);
        float shake = now - shakeStart;
        if (shake < 1.8f)
            total.x += Mathf.Sin(shake * Mathf.PI * 2f * 1.9f) * 17f * Mathf.Sin(Mathf.PI * shake / 1.8f);
        if (total.sqrMagnitude < 0.0001f || !head)
            return;

        Vector3 spineUp = neck ? (head.position - neck.position).normalized : Vector3.up;
        if (neck)
        {
            Record(neck);
            neck.rotation = Quaternion.AngleAxis(total.x * 0.4f, spineUp) *
                            Quaternion.AngleAxis(total.y * 0.4f, right) * neck.rotation;
        }
        Record(head);
        float share = neck ? 0.6f : 1f;
        head.rotation = Quaternion.AngleAxis(total.x * share, spineUp) *
                        Quaternion.AngleAxis(total.y * share, right) * head.rotation;
    }

    private void ApplyFace(float dt)
    {
        mouthWeight = Blend(mouthWeight, mouthTarget, dt, 0.3f);
        tongueWeight = Blend(tongueWeight, tongueTarget, dt, 0.4f);
        eyesWeight = Blend(eyesWeight, eyesTarget, dt, 0.18f);

        float mouth = Mathf.SmoothStep(0f, 1f, Mathf.Max(mouthWeight, tongueWeight * 0.8f));
        if (mouth > 0.001f)
        {
            Vector3 right = BodyRight();
            if (jaw)
            {
                Record(jaw);
                jaw.rotation = Quaternion.AngleAxis(jawOpenDegrees * mouth, right) * jaw.rotation;
            }
            float shapeWeight = (jaw ? mouthOpenBlendshape : 100f) * mouth;
            foreach (var shape in mouthShapes)
                if (shape.renderer)
                    SetShape(shape.renderer, shape.index, Mathf.Max(shape.renderer.GetBlendShapeWeight(shape.index), shapeWeight));
        }
        if (tongueWeight > 0.001f)
            foreach (var shape in tongueShapes)
                if (shape.renderer)
                    SetShape(shape.renderer, shape.index, 100f * Mathf.SmoothStep(0f, 1f, tongueWeight));
        if (eyesWeight > 0.001f)
            foreach (var shape in blinkShapes)
                if (shape.renderer)
                    SetShape(shape.renderer, shape.index, 100f * eyesWeight);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static void Aim(Transform bone, Transform tip, Vector3 direction, float weight)
    {
        if (!bone || !tip || direction.sqrMagnitude < 0.0001f)
            return;
        Vector3 current = tip.position - bone.position;
        if (current.sqrMagnitude < 0.000001f)
            return;
        Quaternion aligned = Quaternion.FromToRotation(current, direction) * bone.rotation;
        bone.rotation = Quaternion.Slerp(bone.rotation, aligned, weight);
    }

    private static Vector3 Flat(Vector3 value)
    {
        value.y = 0f;
        return value;
    }

    private static float YawOf(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude < 0.000001f ? 0f : Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
    }
}
