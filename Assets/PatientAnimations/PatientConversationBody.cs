using System;
using System.Text.RegularExpressions;
using Convai.Domain.Models;
using Convai.Runtime.Components;
using UnityEngine;

[DisallowMultipleComponent]
[DefaultExecutionOrder(19350)]
public sealed class PatientConversationBody : MonoBehaviour
{
    private static readonly int IdleState = Animator.StringToHash("Base Layer.Idle");
    private static readonly int TalkingState = Animator.StringToHash("Base Layer.Talking");
    private static readonly Regex PainLocationQuestion = new Regex(
        @"\b(?:where (?:exactly )?(?:(?:does|do) (?:it|you) hurt|do you feel (?:(?:the|your) )?(?:pain|discomfort)|(?:is|was) (?:the|your) pain)|(?:show|tell) me where (?:it hurts|(?:the|your) pain is)|point to where it hurts)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // Case 2: the student mentions the patient's face, cheeks or their colour.
    private static readonly Regex FaceQuestion = new Regex(
        @"\b(?:face|facial|cheeks?|redness|reddish|red (?:face|cheeks?|patch(?:es)?|skin|colou?r|mark(?:s|ing)?)|flush(?:ed|ing)?|rash|blush(?:ing)?|malar|rosy|complexion)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PhraseSeparator = new Regex(@"[^\p{L}\p{Nd}]+");

    private static readonly Regex PresentFingerCommand = new Regex(
        @"\b(?:(?:raise|lift|hold up|hold out|put up|stick out|show|see|extend|give me|offer|present|need|use)(?: me)? (?:your |the |one |a )?(?:(?:left|right) )?(?:index fingers?|fingers?|hands?|arms?)|(?:put|hold) (?:your |the )?(?:(?:left|right) )?(?:arm|hand) (?:up|out)|(?:check|measure|take) (?:your )?(?:oxygen saturation|oxygen levels?|spo₂|spo2))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LowerHandCommand = new Regex(
        @"\b(?:(?:lower|relax|rest|drop)\s+(?:(?:both|either)\s+)?(?:(?:your|his|the)\s+)?(?:(?:left|right)\s+)?(?:hands?|arms?)|(?:(?:put|bring|move|let)\s+(?:down\s+)?)?(?:(?:both|either)\s+)?(?:(?:your|his|the)\s+)?(?:(?:left|right)\s+)?(?:hands?|arms?)\s+(?:go\s+)?(?:back\s+)?down|put\s+down\s+(?:(?:both|either)\s+)?(?:(?:your|his|the)\s+)?(?:(?:left|right)\s+)?(?:hands?|arms?))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RequestedHand = new Regex(
        @"\b(left|right)(?:\s+(?:index\s+)?(?:arms?|hands?|fingers?)|\s+index\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.RightToLeft);

    private static readonly Regex HandCorrection = new Regex(
        @"^\s*(?:(?:on|with)\s+)?(?:your\s+|the\s+)?(?:left|right)\s+(?:arm|hand|(?:index\s+)?finger)(?:(?:\s*,)?\s+please)?[.!?\s]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [SerializeField] private Animator rig;
    [SerializeField] private ConvaiCharacter character;
    [SerializeField] private RuntimeAnimatorController bodyController;
    [SerializeField] private PulseOximeterPatientReadout pulseOximeter;
    [SerializeField] private Transform chestHandTarget;
    [Tooltip("Extra words or phrases that show the pain location. Matches whole words in the student's final transcript.")]
    [SerializeField] private string[] chestTriggerPhrases =
    {
        "pain location", "where is it", "where exactly", "which part of your chest",
        "point to your chest", "show me your chest", "show me the spot",
        "وين الوجع", "وين الألم", "وين بتحس بالوجع", "فرجيني مكان الوجع", "أشر على صدرك"
    };
    [Tooltip("Case 2: extra words or phrases about the patient's face that make her touch her cheek.")]
    [SerializeField] private string[] faceTriggerPhrases =
    {
        "your colour", "your color", "your skin looks",
        "وجهك", "خدودك", "خدك", "احمرار", "أحمر", "احمر"
    };
    [SerializeField] private Transform bed;
    [SerializeField] private Vector3 bedPelvis;
    [SerializeField] private Vector3 bedHeadDirection;
    [Tooltip("Extra whole words or phrases in the student's final transcript that trigger lying down.")]
    [SerializeField] private string[] bedTriggerPhrases =
    {
        "get into bed", "stretch out on the bed", "اتمدد على السرير"
    };
    [Tooltip("Enter a phrase in Play Mode and select Test Bed Command from this component's menu.")]
    [SerializeField] private string bedCommandTest = "Lay down";
    [Tooltip("Log the final student transcript to the Console while troubleshooting voice commands.")]
    [SerializeField] private bool logStudentTranscript;

    public static readonly HumanBodyBones[] ArmBones =
    {
        HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand
    };

    private Animator bodyAnimator;
    private Transform[] arms;
    private Transform[] animatedArms;
    private Quaternion[] restingArms;
    private Transform chest;
    private Transform upperArm;
    private Transform forearm;
    private Transform hand;
    private Vector3 chestPoint;
    private Vector3 chestNormal;
    private Vector3 chestUp;
    private Vector3 palmOffset;
    private Quaternion palmFrame;
    private Vector3 elbowDirection;
    private Transform leftShoulder;
    private Transform rightShoulder;
    private Quaternion leftShoulderRest;
    private Quaternion rightShoulderRest;
    private Vector2 shoulderFollow;
    private Transform[] fingers;
    private Quaternion[] fingerRest;
    private Vector3[] fingerAxes;
    private bool posedFingers;
    private DateTime enabledAt;
    private string lastStudentTurn;
    private string lastStudentText;
    private float questionTime = float.NegativeInfinity;
    private DateTime speechStartedAt;
    private DateTime questionStartedAt;
    private string gesturedQuestion;
    private float gestureStart = float.NegativeInfinity;
    // Face gesture (cases without chest pain): the right hand rests on the right cheek.
    private bool faceGesture;
    private bool queuedFace;
    private Transform head;
    private Transform rightEye;
    private Vector3 headRight;
    private Vector3 headUp;
    private Vector3 headForward;
    private bool wasSpeaking;
    private bool wasBodySpeaking;
    private PatientBedRest bedRest;
    private float bedTarget;
    private float bedProgress;
    private PatientBodyCommands commands;

    // Used by PatientBodyCommands.
    public Transform Bed => bed;
    public bool HasBedRest => bedRest != null;
    public bool IsStanding => bedProgress <= -0.98f && bedTarget < 0f;
    public bool IsSeated => Mathf.Approximately(bedProgress, 0f) && Mathf.Approximately(bedTarget, 0f);
    public void RequestStand() => SetBedTarget(-1f);
    public void RequestSit() => SetBedTarget(0f);
    public void RequestLieDown() => SetBedTarget(1f);

    /// <summary>True after the patient has completed the lie-down animation.</summary>
    public bool IsLyingDown => bedProgress >= 0.98f && bedTarget >= 0.98f;

    /// <summary>
    /// Direct examination control used when the ECG workflow is opened from the
    /// instrument menu. Voice commands continue to use the same bed-rest path.
    /// </summary>
    public bool RequestLieDownForExamination()
    {
        if (bedRest == null)
            return false;
        if (commands && commands.IsAwayFromBed)
            commands.RequestPosture(true); // walk back to the bed first
        else
            SetBedTarget(1f);
        return true;
    }

    public void RequestSitUpAfterExamination()
    {
        if (bedRest != null && !(commands && commands.IsAwayFromBed))
            SetBedTarget(0f);
    }

    // Read-only accessors used by PatientClinicalPresence (patient realism layer).
    public Animator Rig => rig;
    public ConvaiCharacter Character => character;
    public PulseOximeterPatientReadout Oximeter => pulseOximeter;
    public float PainLocationGestureWeight => CurrentGestureWeight(Time.time - gestureStart);
    /// <summary>Weight of the hand-to-cheek gesture (0 when the chest gesture or nothing is playing).</summary>
    public float FaceGestureWeight => faceGesture ? FaceWeight(Time.time - gestureStart) : 0f;
    /// <summary>0 = seated, 1 = lying down, negative = standing; changes during posture transitions.</summary>
    public float PostureProgress => bedProgress;

    public void Configure(Animator animator, ConvaiCharacter speaker, RuntimeAnimatorController controller)
    {
        rig = animator;
        character = speaker;
        bodyController = controller;
    }

    private void OnEnable()
    {
        enabledAt = DateTime.UtcNow;
        lastStudentTurn = null;
        lastStudentText = null;
        questionTime = gestureStart = float.NegativeInfinity;
        speechStartedAt = questionStartedAt = default;
        gesturedQuestion = null;
        faceGesture = queuedFace = false;
        wasSpeaking = false;
        wasBodySpeaking = false;
        shoulderFollow = Vector2.zero;
        bedTarget = bedProgress = 0;
        if (!rig || !rig.isHuman || !bodyController)
            return;

        arms = Array.ConvertAll(ArmBones, rig.GetBoneTransform);
        if (Array.Exists(arms, bone => !bone))
            return;
        restingArms = Array.ConvertAll(arms, bone => bone.localRotation);
        bodyAnimator = CreateBodyAnimator(rig.transform, arms, out animatedArms);
        bodyAnimator.runtimeAnimatorController = bodyController;

        chest = rig.GetBoneTransform(HumanBodyBones.Chest);
        upperArm = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        forearm = rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
        hand = rig.GetBoneTransform(HumanBodyBones.RightHand);
        if (chest && hand)
            CalibrateChestGesture();
        CalibrateFaceGesture();
        leftShoulder = rig.GetBoneTransform(HumanBodyBones.LeftShoulder);
        rightShoulder = rig.GetBoneTransform(HumanBodyBones.RightShoulder);
        if (leftShoulder)
            leftShoulderRest = leftShoulder.localRotation;
        if (rightShoulder)
            rightShoulderRest = rightShoulder.localRotation;
        if (bed)
            bedRest = new PatientBedRest(rig, bed, bedPelvis, bedHeadDirection);
        if (Application.isPlaying)
        {
            PatientHiddenSkin.Apply(rig);
            if (!TryGetComponent(out commands))
                commands = gameObject.AddComponent<PatientBodyCommands>();
            commands.Bind(this, rig, pulseOximeter);
        }
        if (Application.isPlaying && !TryGetComponent<PatientClinicalPresence>(out _))
            gameObject.AddComponent<PatientClinicalPresence>();
        if (Application.isPlaying)
        {
            if (!TryGetComponent(out PatientPainExpression pain))
                pain = gameObject.AddComponent<PatientPainExpression>();
            pain.strength = OSCECaseProfile.Current.hasChestPain ? pain.strength : 0f;
            pain.Bind(this, commands);
            if (!OSCECaseProfile.Current.hasChestPain)
            {
                if (!TryGetComponent(out PatientWorriedExpression worried))
                    worried = gameObject.AddComponent<PatientWorriedExpression>();
                worried.Bind(this, commands);
            }
        }
    }

    private void OnDisable()
    {
        if (!bodyAnimator)
            return;
        bodyAnimator.gameObject.SetActive(false);
        Destroy(bodyAnimator.gameObject);
        bodyAnimator = null;
        bedRest?.Restore();
        bedRest = null;
        RelaxFingers(0);
        if (leftShoulder)
            leftShoulder.localRotation = leftShoulderRest;
        if (rightShoulder)
            rightShoulder.localRotation = rightShoulderRest;
        for (int i = 0; i < arms.Length; i++)
            if (arms[i])
                arms[i].localRotation = restingArms[i];
    }

    public static Animator CreateBodyAnimator(Transform rigRoot, Transform[] bones, out Transform[] tracks)
    {
        var root = new GameObject("Patient Body Animation Driver") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(rigRoot, false);
        tracks = Array.ConvertAll(bones, bone => MirrorPath(root.transform, rigRoot, bone));
        var animator = root.AddComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        return animator;
    }

    private static Transform MirrorPath(Transform proxyRoot, Transform rigRoot, Transform source)
    {
        if (source == rigRoot)
            return proxyRoot;
        Transform parent = MirrorPath(proxyRoot, rigRoot, source.parent);
        Transform mirror = parent.Find(source.name);
        if (mirror)
            return mirror;
        mirror = new GameObject(source.name).transform;
        mirror.SetParent(parent, false);
        mirror.localRotation = source.localRotation;
        return mirror;
    }

    public static void CopyArmRotations(Transform[] from, Transform[] to)
    {
        for (int i = 0; i < to.Length; i++)
            to[i].localRotation = from[i].localRotation;
    }

    public static void SoftenArmPose(Transform[] from, Transform[] to, Quaternion[] rest)
    {
        // Keep the expressive forearm movement while softening shoulder lift and wrist accents.
        for (int i = 0; i < to.Length; i++)
        {
            float strength = i % 3 == 0 ? 0.32f : i % 3 == 1 ? 0.42f : 0.30f;
            to[i].localRotation = Quaternion.Slerp(rest[i], from[i].localRotation, strength);
        }
    }

    public static void SetSpeaking(Animator animator, bool speaking)
    {
        animator.CrossFadeInFixedTime(speaking ? TalkingState : IdleState,
            speaking ? 0.27f : 0.32f, 0);
    }

    private void Update()
    {
        if (!character)
            return;

        float now = Time.time;
        bool speaking = character.IsSpeaking;
        bool animateSpeaking = speaking && (pulseOximeter == null || !pulseOximeter.IsReturningToIdle);
        if (bodyAnimator && animateSpeaking != wasBodySpeaking)
            SetSpeaking(bodyAnimator, animateSpeaking);
        wasBodySpeaking = animateSpeaking;
        if (speaking && !wasSpeaking)
            speechStartedAt = DateTime.UtcNow;
        wasSpeaking = speaking;

        if (!character.IsSessionConnected)
        {
            questionTime = float.NegativeInfinity;
            return;
        }

        ReadStudentQuestion(now);
        TryShowPainLocation(now, speaking);
    }

    private void TryShowPainLocation(float now, bool speaking)
    {
        if (speaking && speechStartedAt >= questionStartedAt && now - questionTime <= 15f &&
            !IsChangingPosture && bedProgress <= 0 &&
            (!pulseOximeter || (!pulseOximeter.IsPresentingFinger && !pulseOximeter.IsReturningToIdle)))
        {
            gestureStart = now;
            faceGesture = queuedFace;
            gesturedQuestion = lastStudentTurn;
            questionTime = float.NegativeInfinity;
        }
    }

    private void ReadStudentQuestion(float now)
    {
        var manager = ConvaiManager.ActiveManager;
        if (!manager || !manager.TryGetTranscripts(out var transcripts))
            return;

        var turns = transcripts.CurrentTimeline.Turns;
        for (int i = turns.Count - 1; i >= 0; i--)
        {
            var turn = turns[i];
            if (turn.Speaker?.Type != TranscriptSpeakerType.Player ||
                turn.State == TranscriptTurnState.Discarded)
                continue;
            if (turn.StartedAtUtc < enabledAt)
                return;

            bool sameTurn = turn.Id == lastStudentTurn;
            // A newer turn supersedes a queued question, even while ASR is provisional.
            if (!sameTurn)
                questionTime = float.NegativeInfinity;
            bool finalText = turn.PrimaryTextSource == TranscriptTextSource.TypedText ||
                             turn.PrimaryTextSource == TranscriptTextSource.ProcessedFinal ||
                             turn.PrimaryTextSource == TranscriptTextSource.AsrFinal ||
                             ((turn.State is TranscriptTurnState.Stable or TranscriptTurnState.Committed) &&
                              !string.IsNullOrWhiteSpace(turn.StableText));
            if (!finalText || turn.State == TranscriptTurnState.Interrupted)
                return;
            string text = string.IsNullOrWhiteSpace(turn.StableText) ? turn.DisplayText : turn.StableText;
            if (sameTurn && string.Equals(text, lastStudentText, StringComparison.Ordinal))
                return;

            lastStudentTurn = turn.Id;
            lastStudentText = text;
            if (logStudentTranscript)
                Debug.Log($"Patient heard: {text}", this);
            if (commands && commands.TryHandleTranscript(text, logStudentTranscript))
                return;
            if (HandleBedCommand(text, logStudentTranscript))
                return;
            if (pulseOximeter != null && !string.IsNullOrWhiteSpace(text))
            {
                if (LowerHandCommand.IsMatch(text))
                {
                    pulseOximeter.LowerRequestedHand();
                    return;
                }
                Match side = RequestedHand.Match(text);
                if (PresentFingerCommand.IsMatch(text) || (pulseOximeter.IsPresentingFinger && HandCorrection.IsMatch(text)))
                {
                    bool? rightHand = side.Success
                        ? side.Groups[1].Value.Equals("right", StringComparison.OrdinalIgnoreCase)
                        : null;
                    if (pulseOximeter.RequestFinger(rightHand))
                        Debug.Log("Patient accepted an examination hand request.", this);
                    return;
                }
            }
            QueuePainLocation(turn.Id, turn.StartedAtUtc, text, now);
            return;
        }
    }

    private void QueuePainLocation(string turnId, DateTime startedAt, string text, float now)
    {
        questionTime = float.NegativeInfinity;
        if (turnId == gesturedQuestion || IsChangingPosture || bedProgress > 0)
            return;
        bool chestCase = OSCECaseProfile.Current.hasChestPain;
        bool face = !chestCase && head && MatchesFaceTrigger(text);
        if (!face && !(chestCase && MatchesChestTrigger(text)))
            return;
        queuedFace = face;
        questionStartedAt = startedAt;
        questionTime = now;
    }

    public static bool IsPainLocationQuestion(string text) =>
        !string.IsNullOrWhiteSpace(text) && PainLocationQuestion.IsMatch(text);

    private bool IsChangingPosture => !Mathf.Approximately(bedProgress, bedTarget);

    private bool MatchesChestTrigger(string text) =>
        IsPainLocationQuestion(text) || MatchesTriggerPhrase(text, chestTriggerPhrases);

    private bool MatchesFaceTrigger(string text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (FaceQuestion.IsMatch(text) || MatchesTriggerPhrase(text, faceTriggerPhrases));

    private static bool MatchesTriggerPhrase(string text, string[] phrases)
    {
        string sentence = " " + NormalizePhrase(text) + " ";
        foreach (string phrase in phrases ?? Array.Empty<string>())
        {
            string normalized = NormalizePhrase(phrase);
            if (normalized.Length > 0 &&
                sentence.IndexOf(" " + normalized + " ", StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    private static string NormalizePhrase(string text) =>
        PhraseSeparator.Replace((text ?? string.Empty).ToLowerInvariant(), " ").Trim();

    [ContextMenu("Preview Chest Gesture (Play Mode)")]
    private void PreviewChestGesture()
    {
        if (Application.isPlaying && bodyAnimator && !IsChangingPosture && bedProgress <= 0)
        {
            faceGesture = false;
            gestureStart = Time.time;
        }
    }

    [ContextMenu("Preview Face Touch (Play Mode)")]
    private void PreviewFaceGesture()
    {
        if (Application.isPlaying && bodyAnimator && head && !IsChangingPosture && bedProgress <= 0)
        {
            faceGesture = true;
            gestureStart = Time.time;
        }
    }

    [ContextMenu("Preview Lie Down (Play Mode)")]
    private void PreviewLieDown()
    {
        TestBedCommand("lay down");
    }

    [ContextMenu("Test Bed Command (Play Mode)")]
    private void TestBedCommandFromInspector() => TestBedCommand(bedCommandTest);

    private void TestBedCommand(string text)
    {
        if (!Application.isPlaying)
            return;
        if (!HandleBedCommand(text, true))
            Debug.LogWarning($"Patient bed command did not match: {text}", this);
    }

    private bool HandleBedCommand(string text, bool log)
    {
        if (!PatientBedRest.TryReadCommand(text, out bool lieDown))
        {
            if (!MatchesTriggerPhrase(text, bedTriggerPhrases))
                return false;
            lieDown = true;
        }
        if (bedRest == null)
        {
            Debug.LogWarning("Patient bed command matched, but the bed movement is not initialized. Start Simulation and check the Bed reference.", this);
            return true;
        }
        if (commands && commands.IsAwayFromBed)
            commands.RequestPosture(lieDown);
        else
            SetBedTarget(lieDown ? 1 : 0);
        if (log)
            Debug.Log($"Patient bed command accepted: {text}", this);
        return true;
    }

    [ContextMenu("Preview Stand Up (Play Mode)")]
    private void PreviewStandUp()
    {
        if (Application.isPlaying && bedRest != null)
            SetBedTarget(-1);
    }

    private void SetBedTarget(float target)
    {
        bedTarget = target;
        questionTime = float.NegativeInfinity;
    }

    public static Vector3 DefaultChestTarget(Animator animator)
    {
        var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        var left = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (!chest || !left || !right || !hips)
            return animator.transform.position;
        Vector3 across = right.position - left.position;
        Vector3 up = (chest.position - hips.position).normalized;
        Vector3 forward = Vector3.Cross(across, up).normalized;
        return (left.position + right.position) * 0.5f -
               up * (across.magnitude * 0.20f) + forward * (across.magnitude * 0.60f);
    }

    public void CalibrateChestGesture()
    {
        chest = rig.GetBoneTransform(HumanBodyBones.Chest);
        upperArm = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        forearm = rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
        hand = rig.GetBoneTransform(HumanBodyBones.RightHand);
        var left = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        Vector3 across = (upperArm.position - left.position).normalized;
        Vector3 up = (chest.position - hips.position).normalized;
        Vector3 normal = Vector3.Cross(across, up).normalized;
        chestPoint = chest.InverseTransformPoint(DefaultChestTarget(rig));
        chestNormal = chest.InverseTransformDirection(normal);
        chestUp = chest.InverseTransformDirection(up + 0.6f * -across);
        elbowDirection = chest.InverseTransformDirection(across - up * 0.85f + normal * 0.30f);

        var index = rig.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        var little = rig.GetBoneTransform(HumanBodyBones.RightLittleProximal);
        var middle = rig.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        palmFrame = Quaternion.identity;
        palmOffset = Vector3.zero;
        if (!index || !little || !middle)
            return;
        Vector3 fingers = (middle.position - hand.position).normalized;
        // The right-hand knuckle order gives the outward normal in the opposite cross order.
        Vector3 towardPalm = Vector3.Cross(fingers, index.position - little.position).normalized;
        if (towardPalm.sqrMagnitude < 0.01f)
            return;
        palmFrame = Quaternion.Inverse(hand.rotation) * Quaternion.LookRotation(towardPalm, fingers);
        palmOffset = Quaternion.Inverse(hand.rotation) * ((middle.position - hand.position) * 0.63f);
        var knuckles = new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal };
        var middleJoints = new[] { HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate,
            HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightLittleIntermediate };
        this.fingers = Array.ConvertAll(knuckles, rig.GetBoneTransform);
        fingerRest = new Quaternion[knuckles.Length];
        fingerAxes = new Vector3[knuckles.Length];
        for (int i = 0; i < knuckles.Length; i++)
        {
            Transform knuckle = this.fingers[i];
            Transform joint = rig.GetBoneTransform(middleJoints[i]);
            if (!knuckle || !joint)
                continue;
            fingerRest[i] = knuckle.localRotation;
            fingerAxes[i] = knuckle.InverseTransformDirection(
                Vector3.Cross(joint.position - knuckle.position, towardPalm).normalized);
        }
    }

    private void LateUpdate()
    {
        if (!bodyAnimator)
            return;
        float elapsed = Time.time - gestureStart;
        // Put the hand back before changing posture so its pose cannot snap mid-gesture.
        float gesture = bedProgress > 0 ? 0 : CurrentGestureWeight(elapsed);
        if (bedRest != null && gesture <= 0)
        {
            float seconds = bedProgress < 0 || (bedProgress == 0 && bedTarget < 0) ? 1.25f : 3.1f;
            // Pass through the existing bed-edge pose in either direction.
            float end = bedProgress * bedTarget < 0 ? 0 : bedTarget;
            bedProgress = Mathf.MoveTowards(bedProgress, end, Time.deltaTime / seconds);
        }
        if (bedProgress > 0)
            elapsed = float.NegativeInfinity;
        // Shoulders and torso follow the reach of each arm instead of rocking on a shared cycle.
        var reach = new Vector2(
            Quaternion.Angle(restingArms[0], animatedArms[0].localRotation),
            Quaternion.Angle(restingArms[3], animatedArms[3].localRotation));
        shoulderFollow = Vector2.Lerp(shoulderFollow, reach * (1 - gesture),
            1 - Mathf.Exp(-Time.deltaTime * 5));
        float leftFollow = Mathf.Min(0.48f, shoulderFollow.x * 0.024f);
        float rightFollow = Mathf.Min(0.48f, shoulderFollow.y * 0.024f);
        // BedsideLife writes the breath pose before this. Convai gaze solves afterward.
        if (chest)
            chest.localRotation *= Quaternion.Euler(-0.25f * (leftFollow + rightFollow),
                0.65f * (rightFollow - leftFollow), 0);
        if (leftShoulder)
            leftShoulder.localRotation = leftShoulderRest * Quaternion.Euler(0, 0, leftFollow);
        if (rightShoulder)
            rightShoulder.localRotation = rightShoulderRest * Quaternion.Euler(0, 0, -rightFollow);
        SoftenArmPose(animatedArms, arms, restingArms);
        float postureWeight = IsChangingPosture ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(Mathf.Abs(bedProgress))) : 0;
        float armSteady = bedProgress > 0 ? Mathf.Max(postureWeight, bedProgress) : postureWeight;
        for (int i = 0; i < arms.Length; i++)
            arms[i].localRotation = Quaternion.Slerp(arms[i].localRotation, restingArms[i], armSteady);
        if (bedProgress < 0)
            RelaxStandingArms(Mathf.SmoothStep(0, 1, -bedProgress));
        ApplyChestGesture(elapsed);
        bedRest?.Apply(bedProgress);
    }

    private void RelaxStandingArms(float weight)
    {
        Vector3 right = (arms[3].position - arms[0].position).normalized;
        Vector3 forward = Vector3.Cross(right, Vector3.up);
        for (int i = 0; i < arms.Length; i += 3)
        {
            Vector3 outward = i == 0 ? -right : right;
            AimArmSegment(arms[i], arms[i + 1], Vector3.down + outward * 0.16f, weight);
            AimArmSegment(arms[i + 1], arms[i + 2],
                Vector3.down + outward * 0.06f + forward * 0.14f, weight);
            AimFingerDirection(i, forward, weight);
        }
    }

    private void AimFingerDirection(int arm, Vector3 forward, float weight)
    {
        var middle = rig.GetBoneTransform(arm == 0
            ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
        if (middle)
            AimArmSegment(arms[arm + 2], middle, Vector3.down + forward * 0.14f, weight);
    }

    private static void AimArmSegment(Transform bone, Transform tip, Vector3 direction, float weight)
    {
        var aligned = Quaternion.FromToRotation(tip.position - bone.position, direction) * bone.rotation;
        bone.rotation = Quaternion.Slerp(bone.rotation, aligned, weight);
    }

    private float CurrentGestureWeight(float elapsed) => faceGesture ? FaceWeight(elapsed) : GestureWeight(elapsed);

    /// <summary>Reach to the cheek, hold it while she talks about it, then lower the hand.</summary>
    public static float FaceWeight(float elapsed)
    {
        const float reach = 0.8f;
        const float releaseStart = 4.2f;
        const float release = 0.9f;
        return Mathf.SmoothStep(0, 1, elapsed / reach) *
               (1 - Mathf.SmoothStep(0, 1, (elapsed - releaseStart) / release));
    }

    private void CalibrateFaceGesture()
    {
        head = rig.GetBoneTransform(HumanBodyBones.Head);
        rightEye = rig.GetBoneTransform(HumanBodyBones.RightEye);
        var left = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var neck = rig.GetBoneTransform(HumanBodyBones.Neck);
        if (!head || !left || !right)
        {
            head = null;
            return;
        }
        Vector3 across = (right.position - left.position).normalized;
        Vector3 up = neck ? (head.position - neck.position).normalized : head.up;
        up = Vector3.ProjectOnPlane(up, across).normalized;
        Vector3 forward = Vector3.Cross(across, up).normalized;
        headRight = head.InverseTransformDirection(across);
        headUp = head.InverseTransformDirection(up);
        headForward = head.InverseTransformDirection(forward);
    }

    private void ApplyFaceGesture(float weight)
    {
        Vector3 right = head.TransformDirection(headRight);
        Vector3 up = head.TransformDirection(headUp);
        Vector3 forward = head.TransformDirection(headForward);
        // Right cheekbone: just below and outside the right eye, or estimated from the head bone.
        Vector3 cheek = rightEye
            ? rightEye.position - up * 0.032f + right * 0.014f + forward * 0.004f
            : head.position + up * 0.045f + right * 0.05f + forward * 0.075f;
        Vector3 outward = (right * 0.8f + forward * 0.6f).normalized;
        Vector3 palm = cheek + outward * 0.018f;
        // Palm faces the cheek, fingers point up towards the temple.
        Quaternion frame = Quaternion.LookRotation(-outward, (up + forward * 0.15f).normalized);
        Quaternion wrist = frame * Quaternion.Inverse(palmFrame);
        Vector3 animatedPalm = hand.position + hand.rotation * palmOffset;
        float orient = Mathf.SmoothStep(0, 1, (weight - 0.12f) / 0.8f);
        Quaternion blendedWrist = Quaternion.Slerp(hand.rotation, wrist, orient);
        float arc = 4 * weight * (1 - weight);
        Vector3 palmGoal = Vector3.Lerp(animatedPalm, palm, weight) + (forward * 0.10f + right * 0.04f) * arc;
        Vector3 wristGoal = palmGoal - blendedWrist * palmOffset;
        Reach(upperArm, forearm, hand, wristGoal, -up * 0.8f + right * 0.55f + forward * 0.15f, weight * 0.9f);
        hand.rotation = blendedWrist;
    }

    public void ApplyChestGesture(float elapsed)
    {
        if (!chest || !upperArm || !forearm || !hand)
            return;
        if (faceGesture)
        {
            float faceWeight = head ? FaceWeight(elapsed) : 0f;
            RelaxFingers(faceWeight);
            if (faceWeight > 0)
                ApplyFaceGesture(faceWeight);
            return;
        }
        float weight = GestureWeight(elapsed);
        RelaxFingers(weight);
        if (weight <= 0)
            return;
        Vector3 palm = chestHandTarget ? chestHandTarget.position : chest.TransformPoint(chestPoint);
        Quaternion frame = chestHandTarget ? chestHandTarget.rotation :
            Quaternion.LookRotation(-chest.TransformDirection(chestNormal), chest.TransformDirection(chestUp));
        Vector3 outward = -(frame * Vector3.forward);
        Quaternion wrist = frame * Quaternion.AngleAxis(-8f, Vector3.right) * Quaternion.Inverse(palmFrame);
        Vector3 animatedPalm = hand.position + hand.rotation * palmOffset;
        float orient = Mathf.SmoothStep(0, 1, (weight - 0.14f) / 0.79f);
        Quaternion blendedWrist = Quaternion.Slerp(hand.rotation, wrist, orient);
        // Approach from in front of the shirt instead of cutting straight across the torso.
        float arc = 4 * weight * (1 - weight);
        Vector3 palmGoal = Vector3.Lerp(animatedPalm, palm + outward * 0.012f, weight) +
                           outward * (0.13f * arc);
        Vector3 wristGoal = palmGoal - blendedWrist * palmOffset;
        Reach(upperArm, forearm, hand, wristGoal, chest.TransformDirection(elbowDirection), weight * 0.9f);
        hand.rotation = blendedWrist;
    }

    private void RelaxFingers(float weight)
    {
        if (fingers == null || (weight <= 0 && !posedFingers))
            return;
        float relax = Mathf.SmoothStep(0, 1, (weight - 0.3f) / 0.7f);
        for (int i = 0; i < fingers.Length; i++)
            if (fingers[i] && fingerAxes[i].sqrMagnitude > 0)
                fingers[i].localRotation = fingerRest[i] *
                    Quaternion.AngleAxis(-relax * (6 + i * 2), fingerAxes[i]);
        posedFingers = weight > 0;
    }

    public Vector3 PalmCenter => hand.position + hand.rotation * palmOffset;

    public static float GestureWeight(float elapsed)
    {
        const float reach = 0.65f;
        const float releaseStart = 2.65f;
        const float release = 0.7f;
        return Mathf.SmoothStep(0, 1, elapsed / reach) *
               (1 - Mathf.SmoothStep(0, 1, (elapsed - releaseStart) / release));
    }

    public static void Reach(Transform upperArm, Transform forearm, Transform hand, Vector3 goal,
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
