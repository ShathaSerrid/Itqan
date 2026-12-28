using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

internal static partial class PatientBodyAnimatorSetup
{
    private const string Folder = "Assets/PatientAnimations";
    private const string SourcePath = Folder + "/X Bot@Sitting Talking.fbx";
    private const string ControllerPath = Folder + "/PatientBodyAnimator.controller";
    private const string IdlePath = Folder + "/PatientSeatedIdle.anim";
    private const string TalkingPath = Folder + "/PatientSeatedTalking.anim";

    private static readonly HumanBodyBones[] Arms = PatientConversationBody.ArmBones;

    [MenuItem("Tools/Praxis OSCE/Set Up Patient Body Animator")]
    private static void Setup()
    {
        try
        {
            SetupSelectedScene();
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            EditorUtility.DisplayDialog("Patient body animation", error.Message, "OK");
        }
    }

    [MenuItem("Tools/Praxis OSCE/Rebake Sitting Talking")]
    private static void RebakeSittingTalking()
    {
        try
        {
            SetupSelectedScene(replaceTalking: true);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            EditorUtility.DisplayDialog("Patient body animation", error.Message, "OK");
        }
    }

    [MenuItem("Tools/Praxis OSCE/Verify Patient Chest Gesture")]
    private static void VerifyChestGesture()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            scene.path != "Assets/OSCE_Room_Patient.unity")
        {
            Debug.LogError("Open OSCE_Room_Patient in Edit Mode first.");
            return;
        }
        var rig = scene.GetRootGameObjects().Single(item => item.name == "OSCE_patient1")
            .GetComponentInChildren<PatientBedsideLife>(true).rig;
        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            var container = new GameObject("Patient gesture preview");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(container, preview);
            var copy = CreatePreviewRig(rig, container);
            var upper = copy.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = copy.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = copy.GetBoneTransform(HumanBodyBones.RightHand);
            var target = PatientConversationBody.DefaultChestTarget(copy);
            float initialDistance = Vector3.Distance(hand.position, target);
            float armLength = Vector3.Distance(upper.position, lower.position) +
                              Vector3.Distance(lower.position, hand.position);
            if (!PatientConversationBody.IsPainLocationQuestion("Where does it hurt?") ||
                !PatientConversationBody.IsPainLocationQuestion("Can you point to where it hurts?") ||
                PatientConversationBody.IsPainLocationQuestion("When did it start?") ||
                !(PatientConversationBody.GestureWeight(0.25f) > 0 &&
                  PatientConversationBody.GestureWeight(0.25f) < 1) ||
                PatientConversationBody.GestureWeight(0.65f) != 1 ||
                PatientConversationBody.GestureWeight(1.6f) != 1 ||
                PatientConversationBody.GestureWeight(3.4f) != 0)
                throw new InvalidOperationException("Chest gesture question or timing check failed.");
            PatientConversationBody.Reach(upper, lower, hand, target, copy.transform.right);
            float endDistance = Vector3.Distance(hand.position, target);
            if (endDistance >= initialDistance || endDistance > armLength * 0.08f)
                throw new InvalidOperationException($"The right hand could not reach the default chest target. Distance changed from {initialDistance:F3} to {endDistance:F3}.");
            Debug.Log($"Chest gesture preview passed: question matching, reach, hold and release timing. Final wrist distance to target: {endDistance:F3} world units.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }
    }

    private static void SetupSelectedScene(bool replaceTalking = false)
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            scene.path != "Assets/OSCE_Room_Patient.unity")
            throw new InvalidOperationException("Open OSCE_Room_Patient in Edit Mode first.");

        var root = scene.GetRootGameObjects().Single(item => item.name == "OSCE_patient1");
        var bedside = root.GetComponentInChildren<PatientBedsideLife>(true);
        var rig = bedside ? bedside.rig : null;
        if (!rig || !rig.avatar || !rig.avatar.isValid || !rig.avatar.isHuman || !bedside.character ||
            rig.applyRootMotion || rig.runtimeAnimatorController ||
            (bool)rig.GetComponent<PatientConversationBody>() != replaceTalking)
            throw new InvalidOperationException("Expected the original humanoid patient rig, with Convai, root motion off and no controller.");

        var existingController = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        var existingTalking = AssetDatabase.LoadAssetAtPath<AnimationClip>(TalkingPath);
        var existingIdle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        if (replaceTalking ? !existingController || !existingTalking || !existingIdle :
            existingController || existingTalking || existingIdle)
            throw new InvalidOperationException("The existing patient animation assets do not match the selected operation.");

        var source = AssetDatabase.LoadAllAssetsAtPath(SourcePath).OfType<AnimationClip>()
            .Single(clip => clip.name == "Sitting Talking");
        if (!source.humanMotion || !source.isLooping || source.length <= 0)
            throw new InvalidOperationException("Talking must be a valid looping Humanoid clip.");

        var preview = EditorSceneManager.NewPreviewScene();
        var graph = default(PlayableGraph);
        try
        {
            var container = new GameObject("Patient animation preview");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(container, preview);
            container.SetActive(false);
            var previewRig = CreatePreviewRig(rig, container);

            var bones = Arms.Select(rig.GetBoneTransform).ToArray();
            var sampledBones = Arms.Select(previewRig.GetBoneTransform).ToArray();
            if (bones.Any(bone => !bone) || sampledBones.Any(bone => !bone))
                throw new InvalidOperationException("Both humanoid arm chains must be mapped.");

            graph = PlayableGraph.Create("Verify patient retargeting");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "Patient", previewRig);
            var playable = AnimationClipPlayable.Create(graph, source);
            playable.SetApplyFootIK(false);
            output.SetSourcePlayable(playable);
            graph.Play();
            graph.Evaluate(0);
            var first = sampledBones.Select(bone => bone.localRotation).ToArray();
            var rest = bones.Select(bone => bone.localRotation).ToArray();
            int steps = Mathf.Max(2, Mathf.CeilToInt(source.length * 24));
            var samples = new Quaternion[steps + 1, bones.Length];
            float largestMotion = 0;
            for (int frame = 0; frame <= steps; frame++)
            {
                float phase = frame / (float)steps;
                playable.SetTime(phase * source.length);
                graph.Evaluate(0);
                // Ease the loop seam and temper the movement for the patient's seated pose.
                float edgeTime = Mathf.Min(phase, 1 - phase) * source.length;
                float edge = Mathf.SmoothStep(0, 1, edgeTime / Mathf.Min(0.65f, source.length * 0.12f));
                for (int i = 0; i < bones.Length; i++)
                {
                    Quaternion delta = Quaternion.Inverse(first[i]) * sampledBones[i].localRotation;
                    largestMotion = Mathf.Max(largestMotion, Quaternion.Angle(Quaternion.identity, delta));
                    float strength = i % 3 == 2 ? 0.62f : 0.78f;
                    var tempered = Quaternion.Slerp(Quaternion.identity, delta, strength * edge);
                    float limit = i % 3 == 0 ? 32 : i % 3 == 1 ? 42 : 34;
                    samples[frame, i] = rest[i] * Quaternion.RotateTowards(Quaternion.identity, tempered, limit);
                }
            }

            if (largestMotion < 5f || !float.IsFinite(largestMotion))
                throw new InvalidOperationException("Retargeting did not produce usable motion on the patient avatar.");
            graph.Destroy();

            var idle = new AnimationClip { name = "PatientSeatedIdle", frameRate = 24 };
            var talking = new AnimationClip { name = "PatientSeatedTalking", frameRate = 24 };
            for (int i = 0; i < bones.Length; i++)
            {
                string path = AnimationUtility.CalculateTransformPath(bones[i], rig.transform);
                var track = new Quaternion[steps + 1];
                for (int frame = 0; frame <= steps; frame++)
                    track[frame] = samples[frame, i];
                AddRotationCurves(idle, path, new[] { rest[i], rest[i] }, 1);
                AddRotationCurves(talking, path, track, source.length);
            }
            talking.EnsureQuaternionContinuity();
            var settings = AnimationUtility.GetAnimationClipSettings(talking);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(talking, settings);

            // Exercise the generated controller on an isolated copy of the actual skeleton.
            Object.DestroyImmediate(previewRig.gameObject);
            previewRig = CreatePreviewRig(rig, container);
            sampledBones = Arms.Select(previewRig.GetBoneTransform).ToArray();
            var protectedBones = new[] { HumanBodyBones.Hips, HumanBodyBones.Chest,
                HumanBodyBones.Spine, HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.Jaw,
                HumanBodyBones.LeftEye, HumanBodyBones.RightEye,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot }
                .Select(previewRig.GetBoneTransform).Where(bone => bone).ToArray();
            if (replaceTalking)
            {
                var testController = new AnimatorOverrideController(existingController);
                try
                {
                    if (!existingController.animationClips.Contains(existingTalking))
                        throw new InvalidOperationException("PatientBodyAnimator does not reference the existing Talking clip.");
                    testController[existingTalking] = talking;
                    VerifyController(previewRig, testController, sampledBones, protectedBones, rest, source.length);
                    Undo.RecordObject(existingTalking, "Rebake patient Sitting Talking");
                    EditorUtility.CopySerialized(talking, existingTalking);
                    EditorUtility.SetDirty(existingTalking);
                    AssetDatabase.SaveAssetIfDirty(existingTalking);
                    Debug.Log("Sitting Talking baked and verified on the patient. The Talking state now uses the new arm movement.");
                }
                finally
                {
                    Object.DestroyImmediate(testController);
                    Object.DestroyImmediate(talking);
                    Object.DestroyImmediate(idle);
                }
                return;
            }

            AssetDatabase.CreateAsset(idle, IdlePath);
            AssetDatabase.CreateAsset(talking, TalkingPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var machine = controller.layers[0].stateMachine;
            var idleState = machine.AddState("Idle");
            var talkingState = machine.AddState("Talking", new Vector3(460, 100));
            idleState.motion = idle;
            talkingState.motion = talking;
            idleState.writeDefaultValues = talkingState.writeDefaultValues = false;
            machine.defaultState = idleState;
            AssetDatabase.SaveAssets();
            try
            {
                VerifyController(previewRig, controller, sampledBones, protectedBones, rest, source.length);
            }
            catch
            {
                AssetDatabase.DeleteAsset(ControllerPath);
                AssetDatabase.DeleteAsset(TalkingPath);
                AssetDatabase.DeleteAsset(IdlePath);
                throw;
            }

            var driver = Undo.AddComponent<PatientConversationBody>(rig.gameObject);
            driver.Configure(rig, bedside.character, controller);
            EditorUtility.SetDirty(driver);
            PrefabUtility.RecordPrefabInstancePropertyModifications(driver);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = rig.gameObject;
            Debug.Log("Patient body controller passed isolated retargeting, arm movement, Idle return and seated-bone checks. Save the scene after a live conversation test.");
        }
        finally
        {
            if (graph.IsValid())
                graph.Destroy();
            EditorSceneManager.ClosePreviewScene(preview);
        }
    }

    private static Animator CreatePreviewRig(Animator rig, GameObject container)
    {
        container.SetActive(false);
        var copy = Object.Instantiate(rig.gameObject, container.transform, false);
        foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;
        var previewRig = copy.GetComponent<Animator>();
        previewRig.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        container.SetActive(true);
        return previewRig;
    }

    private static void VerifyController(Animator rig, RuntimeAnimatorController controller, Transform[] bones,
        Transform[] protectedBones, Quaternion[] rest, float clipDuration)
    {
        var protectedRotations = protectedBones.Select(bone => bone.localRotation).ToArray();
        var protectedPositions = protectedBones.Select(bone => bone.localPosition).ToArray();
        Vector3 rootPosition = rig.transform.localPosition;
        Quaternion rootRotation = rig.transform.localRotation;
        var bodyAnimator = PatientConversationBody.CreateBodyAnimator(rig.transform, bones, out var tracks);
        bodyAnimator.runtimeAnimatorController = controller;
        bodyAnimator.Rebind();
        bodyAnimator.Update(0);
        PatientConversationBody.SetSpeaking(bodyAnimator, true);
        float largestMotion = 0;
        bool reachedTalking = false;
        for (int frame = 0; frame < Mathf.CeilToInt((clipDuration + 0.4f) * 24); frame++)
        {
            bodyAnimator.Update(1f / 24);
            reachedTalking |= bodyAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash("Talking");
            PatientConversationBody.CopyArmRotations(tracks, bones);
            for (int i = 0; i < bones.Length; i++)
                largestMotion = Mathf.Max(largestMotion, Quaternion.Angle(rest[i], bones[i].localRotation));
            for (int i = 0; i < protectedBones.Length; i++)
                if (Quaternion.Angle(protectedRotations[i], protectedBones[i].localRotation) > 0.25f ||
                    Vector3.Distance(protectedPositions[i], protectedBones[i].localPosition) > 0.001f)
                    throw new InvalidOperationException($"The controller altered {protectedBones[i].name} at frame {frame}. No scene changes were made.");
            if (Vector3.Distance(rootPosition, rig.transform.localPosition) > 0.001f ||
                Quaternion.Angle(rootRotation, rig.transform.localRotation) > 0.25f)
                throw new InvalidOperationException("The controller moved the character root. No scene changes were made.");
        }
        PatientConversationBody.SetSpeaking(bodyAnimator, false);
        for (int frame = 0; frame < 24; frame++)
            bodyAnimator.Update(1f / 24);
        PatientConversationBody.CopyArmRotations(tracks, bones);
        float restError = bones.Select((bone, i) => Quaternion.Angle(bone.localRotation, rest[i])).Max();
        bool reachedIdle = bodyAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash("Idle");
        if (!reachedTalking || !reachedIdle || largestMotion < 2f || restError > 0.5f)
            throw new InvalidOperationException(
                $"Preview check failed. Talking: {reachedTalking}, Idle: {reachedIdle}, arm movement: {largestMotion:F1}°, final rest error: {restError:F1}°. No scene changes were made.");
    }

    private static void AddRotationCurves(AnimationClip clip, string path, Quaternion[] track, float duration)
    {
        const string axes = "xyzw";
        for (int axis = 0; axis < axes.Length; axis++)
        {
            var curve = new AnimationCurve();
            for (int frame = 0; frame < track.Length; frame++)
                curve.AddKey(duration * frame / (track.Length - 1), track[frame][axis]);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation." + axes[axis], curve);
        }
    }
}
