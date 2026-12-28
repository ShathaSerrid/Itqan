using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal static partial class PatientBodyAnimatorSetup
{
    private const string ShirtPath = Folder + "/OSCEPatientSleeveFit.asset";
    private const float SleeveClearance = 0.002f;
    private const float MaxSleevePush = 0.012f;

    [MenuItem("Tools/Praxis OSCE/Calibrate and Verify Sternum Gesture")]
    private static void CalibrateAndVerifySternum()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            scene.path != "Assets/OSCE_Room_Patient.unity")
            throw new InvalidOperationException("Open OSCE_Room_Patient in Edit Mode.");
        var rig = scene.GetRootGameObjects().Single(item => item.name == "OSCE_patient1")
            .GetComponentInChildren<PatientBedsideLife>(true).rig;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        var talking = AssetDatabase.LoadAssetAtPath<AnimationClip>(TalkingPath);
        var preview = EditorSceneManager.NewPreviewScene();
        var baked = new Mesh();
        try
        {
            var container = new GameObject("Sternum gesture verification");
            SceneManager.MoveGameObjectToScene(container, preview);
            container.transform.SetPositionAndRotation(rig.transform.position, rig.transform.rotation);
            container.transform.localScale = rig.transform.lossyScale;
            var copy = CreatePreviewRig(rig, container);
            copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            idle.SampleAnimation(copy.gameObject, 0);
            var armBones = Arms.Select(copy.GetBoneTransform).ToArray();
            var armRest = armBones.Select(bone => bone.localRotation).ToArray();
            var shirt = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(renderer => renderer.name.IndexOf("Fit_shirts", StringComparison.OrdinalIgnoreCase) >= 0);
            var surface = CreateSurface(shirt.transform);
            BakeSurface(shirt, surface, baked);
            var chest = copy.GetBoneTransform(HumanBodyBones.Chest);
            var hips = copy.GetBoneTransform(HumanBodyBones.Hips);
            var right = copy.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var left = copy.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Vector3 across = (right.position - left.position).normalized;
            Vector3 up = (chest.position - hips.position).normalized;
            Vector3 forward = Vector3.Cross(across, up).normalized;
            Vector3 approximate = PatientConversationBody.DefaultChestTarget(copy);
            if (!surface.Raycast(new Ray(approximate + forward * 0.38f, -forward), out var hit, 0.7f))
                throw new InvalidOperationException("No front-shirt surface was found at the anatomical sternum.");

            var target = new GameObject("Preview sternum").transform;
            target.SetParent(chest);
            target.SetPositionAndRotation(hit.point + forward * 0.026f,
                Quaternion.LookRotation(-forward, up - across * 0.45f));
            var previewDriver = copy.GetComponent<PatientConversationBody>();
            SetReference(previewDriver, "chestHandTarget", target);
            previewDriver.CalibrateChestGesture();
            var fingers = new[] { HumanBodyBones.RightThumbDistal, HumanBodyBones.RightIndexDistal,
                HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal }
                .Select(copy.GetBoneTransform).Where(bone => bone).ToArray();
            var wrist = copy.GetBoneTransform(HumanBodyBones.RightHand);
            float minimum = float.PositiveInfinity;
            float holdError = 0;
            int surfaceSamples = 0;
            for (int phase = 0; phase < 5; phase++)
            {
                for (int frame = 0; frame <= 24; frame++)
                {
                    float elapsed = frame * (3.36f / 24);
                    if (phase == 0)
                        idle.SampleAnimation(copy.gameObject, 0);
                    else
                        talking.SampleAnimation(copy.gameObject, talking.length * (phase - 0.5f) / 4);
                    PatientConversationBody.SoftenArmPose(armBones, armBones, armRest);
                    previewDriver.ApplyChestGesture(elapsed);
                    if (elapsed >= 0.65f && elapsed <= 2.65f)
                        holdError = Mathf.Max(holdError, Vector3.Distance(previewDriver.PalmCenter, target.position));
                    var points = fingers.Select(finger => finger.position).Append(wrist.position)
                        .Append(previewDriver.PalmCenter);
                    foreach (var point in points)
                    {
                        if (!surface.Raycast(new Ray(point + forward * 0.28f, -forward), out var contact, 0.48f))
                            continue;
                        surfaceSamples++;
                        minimum = Mathf.Min(minimum, Vector3.Dot(point - contact.point, forward));
                    }
                }
            }
            Debug.Log($"Sternum sweep checked {surfaceSamples} hand samples against the shirt. " +
                      $"Minimum signed clearance {minimum * 1000:F1} mm; maximum hold error {holdError * 1000:F1} mm.");
            if (surfaceSamples == 0 || holdError > 0.018f || minimum < 0)
                throw new InvalidOperationException("The sampled hand did not remain acceptably outside the shirt. The target was not applied.");
            var sceneChest = rig.GetBoneTransform(HumanBodyBones.Chest);
            var sceneTarget = sceneChest.Find("Sternum Palm Target");
            if (!sceneTarget)
            {
                sceneTarget = new GameObject("Sternum Palm Target").transform;
                Undo.RegisterCreatedObjectUndo(sceneTarget.gameObject, "Create sternum target");
                Undo.SetTransformParent(sceneTarget, sceneChest, "Mount sternum target");
            }
            Undo.RecordObject(sceneTarget, "Calibrate sternum target");
            sceneTarget.localPosition = target.localPosition;
            sceneTarget.localRotation = target.localRotation;
            SetReference(rig.GetComponent<PatientConversationBody>(), "chestHandTarget", sceneTarget);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Sternum target calibrated to the patient's shirt and verified on the gesture sweep.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            Object.DestroyImmediate(baked);
        }
    }

    [MenuItem("Tools/Praxis OSCE/Refine Patient Visuals")]
    private static void RefinePatientVisuals()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            scene.path != "Assets/OSCE_Room_Patient.unity")
        {
            Debug.LogError("Open OSCE_Room_Patient in Edit Mode.");
            return;
        }

        var rig = scene.GetRootGameObjects().Single(item => item.name == "OSCE_patient1")
            .GetComponentInChildren<PatientBedsideLife>(true).rig;
        var sourceShirt = FindSkin(rig, "Fit_shirts");
        var sourceBody = FindSkin(rig, "CC_Base_Body");
        var driver = rig.GetComponent<PatientConversationBody>();
        var emotion = FindProfile(rig, "ConvaiEmotionController", "OSCEPatientCalmEmotion");
        var gaze = FindProfile(rig, "ConvaiGazeController", "OSCEPatientCalmGaze");
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        var talking = AssetDatabase.LoadAssetAtPath<AnimationClip>(TalkingPath);
        if (!driver || !idle || !talking || AssetDatabase.LoadMainAssetAtPath(ShirtPath))
            throw new InvalidOperationException("The patient animation setup is missing or sleeve fitting already ran.");

        var preview = EditorSceneManager.NewPreviewScene();
        var container = new GameObject("Patient visual preview");
        SceneManager.MoveGameObjectToScene(container, preview);
        container.transform.SetPositionAndRotation(rig.transform.position, rig.transform.rotation);
        container.transform.localScale = rig.transform.lossyScale;
        var bakedBody = new Mesh();
        var bakedShirt = new Mesh();
        Mesh fitted = null;
        try
        {
            var copy = CreatePreviewRig(rig, container);
            copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            var body = FindSkin(copy, sourceBody.gameObject.name);
            var shirt = FindSkin(copy, sourceShirt.gameObject.name);
            var bodyCollider = CreateSurface(body.transform);
            var shirtCollider = CreateSurface(shirt.transform);
            idle.SampleAnimation(copy.gameObject, 0);
            BakeSurface(shirt, shirtCollider, bakedShirt);

            var chest = copy.GetBoneTransform(HumanBodyBones.Chest);
            var hips = copy.GetBoneTransform(HumanBodyBones.Hips);
            var right = copy.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var left = copy.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Vector3 across = (right.position - left.position).normalized;
            Vector3 up = (chest.position - hips.position).normalized;
            Vector3 forward = Vector3.Cross(across, up).normalized;
            Vector3 approximate = PatientConversationBody.DefaultChestTarget(copy);
            if (!shirtCollider.Raycast(new Ray(approximate + forward * 0.35f, -forward), out var hit, 0.65f))
                throw new InvalidOperationException("Could not locate the front of the shirt at the sternum.");
            Vector3 palmPoint = hit.point + forward * 0.012f;
            Quaternion palmRotation = Quaternion.LookRotation(-forward, up - across * 0.6f);
            var previewTarget = new GameObject("Preview sternum target").transform;
            previewTarget.SetParent(chest);
            previewTarget.SetPositionAndRotation(palmPoint, palmRotation);
            var previewDriver = copy.GetComponent<PatientConversationBody>();
            SetReference(previewDriver, "chestHandTarget", previewTarget);
            previewDriver.CalibrateChestGesture();

            var source = shirt.sharedMesh;
            var positions = source.vertices;
            var normals = source.normals;
            var armSide = SleeveSides(shirt, copy);
            var pushes = new float[positions.Length];
            int[] before = MeasureSleeves(copy, shirt, body, bodyCollider, bakedShirt, bakedBody, idle,
                talking, previewDriver, armSide, pushes);
            float localScale = shirt.transform.TransformVector(Vector3.right).magnitude;
            for (int i = 0; i < positions.Length; i++)
                positions[i] += normals[i] * (Mathf.Min(MaxSleevePush, pushes[i]) / localScale);
            fitted = Object.Instantiate(source);
            fitted.name = "OSCEPatientSleeveFit";
            fitted.vertices = positions;
            fitted.RecalculateBounds();
            shirt.sharedMesh = fitted;
            int[] after = MeasureSleeves(copy, shirt, body, bodyCollider, bakedShirt, bakedBody, idle,
                talking, previewDriver, armSide, null);
            Debug.Log($"Patient sleeve samples with skin contact or less than 2 mm clearance. " +
                      $"Idle {before[0]} to {after[0]}, Talking {before[1]} to {after[1]}, gesture {before[2]} to {after[2]}.");
            bool improved = after.Sum() < before.Sum() &&
                            !after.Where((count, index) => count > before[index]).Any();
            if (!improved)
                Debug.LogWarning("No sleeve mesh override was applied. The samples did not confirm a safe improvement.");

            var sceneChest = rig.GetBoneTransform(HumanBodyBones.Chest);
            var target = sceneChest.Find("Sternum Palm Target");
            if (!target)
            {
                target = new GameObject("Sternum Palm Target").transform;
                Undo.RegisterCreatedObjectUndo(target.gameObject, "Create sternum palm target");
                Undo.SetTransformParent(target, sceneChest, "Mount sternum palm target");
                target.localPosition = previewTarget.localPosition;
                target.localRotation = previewTarget.localRotation;
            }
            SetReference(driver, "chestHandTarget", target);
            if (improved)
            {
                AssetDatabase.CreateAsset(fitted, ShirtPath);
                Undo.RecordObject(sourceShirt, "Fit patient sleeves");
                sourceShirt.sharedMesh = fitted;
                PrefabUtility.RecordPrefabInstancePropertyModifications(sourceShirt);
            }
            SetReference(emotion.component, "profile", emotion.profile);
            SetReference(gaze.component, "profile", gaze.profile);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Patient visual refinements applied to the scene instance. Verify in Game view before sharing.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            Object.DestroyImmediate(bakedBody);
            Object.DestroyImmediate(bakedShirt);
            if (fitted && !AssetDatabase.Contains(fitted))
                Object.DestroyImmediate(fitted);
        }
    }

    private static SkinnedMeshRenderer FindSkin(Animator rig, string name) =>
        rig.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Single(renderer => renderer.gameObject.name == name);

    private static (Component component, Object profile) FindProfile(Animator rig, string type, string name)
    {
        var component = rig.GetComponents<MonoBehaviour>().Single(item => item && item.GetType().Name == type);
        var profile = AssetDatabase.LoadMainAssetAtPath(Folder + "/" + name + ".asset");
        if (!profile)
            throw new InvalidOperationException("Missing patient profile " + name);
        return (component, profile);
    }

    private static void SetReference(Component component, string property, Object value)
    {
        using var serialized = new SerializedObject(component);
        serialized.FindProperty(property).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(component);
    }

    private static MeshCollider CreateSurface(Transform parent)
    {
        var surface = new GameObject("Mesh sampling surface");
        surface.transform.SetParent(parent, false);
        return surface.AddComponent<MeshCollider>();
    }

    private static void BakeSurface(SkinnedMeshRenderer skin, MeshCollider collider, Mesh mesh)
    {
        collider.sharedMesh = null;
        skin.BakeMesh(mesh);
        collider.sharedMesh = mesh;
        Physics.SyncTransforms();
    }

    private static int[] SleeveSides(SkinnedMeshRenderer shirt, Animator animator)
    {
        var bones = shirt.bones;
        var right = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var left = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        int Side(int index)
        {
            var bone = bones[index];
            return bone && (bone == right || bone.IsChildOf(right)) ? 1 :
                bone && (bone == left || bone.IsChildOf(left)) ? -1 : 0;
        }
        var sides = bones.Select((bone, index) => Side(index)).ToArray();
        return shirt.sharedMesh.boneWeights.Select(weight =>
        {
            float arm = sides[weight.boneIndex0] * weight.weight0 + sides[weight.boneIndex1] * weight.weight1 +
                        sides[weight.boneIndex2] * weight.weight2 + sides[weight.boneIndex3] * weight.weight3;
            return Mathf.Abs(arm) >= 0.32f ? Math.Sign(arm) : 0;
        }).ToArray();
    }

    private static int[] MeasureSleeves(Animator rig, SkinnedMeshRenderer shirt, SkinnedMeshRenderer body,
        MeshCollider bodyCollider, Mesh bakedShirt, Mesh bakedBody, AnimationClip idle, AnimationClip talking,
        PatientConversationBody driver, int[] sides, float[] pushes)
    {
        var counts = new int[3];
        var right = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var left = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var rightElbow = rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var leftElbow = rig.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        for (int sample = 0; sample <= 16; sample++)
        {
            int group = sample == 0 ? 0 : sample <= 10 ? 1 : 2;
            if (group == 0)
                idle.SampleAnimation(rig.gameObject, 0);
            else
                talking.SampleAnimation(rig.gameObject, talking.length * ((sample - 1) % 10) / 10);
            if (group == 2)
                driver.ApplyChestGesture(sample % 3 == 0 ? 0.25f : 0.6f);
            BakeSurface(body, bodyCollider, bakedBody);
            shirt.BakeMesh(bakedShirt);
            var vertices = bakedShirt.vertices;
            var normals = bakedShirt.normals;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (sides[i] == 0)
                    continue;
                Vector3 shoulder = sides[i] > 0 ? right.position : left.position;
                Vector3 axis = (sides[i] > 0 ? rightElbow.position : leftElbow.position) - shoulder;
                Vector3 world = shirt.transform.TransformPoint(vertices[i]);
                float along = Vector3.Dot(world - shoulder, axis) / axis.sqrMagnitude;
                if (along < 0.14f || along > 1.05f)
                    continue;
                Vector3 radial = (world - shoulder - along * axis).normalized;
                float alignment = Vector3.Dot(shirt.transform.TransformDirection(normals[i]).normalized, radial);
                if (alignment < 0.42f || !bodyCollider.Raycast(new Ray(world + radial * 0.09f, -radial),
                        out var hit, 0.115f))
                    continue;
                float correction = 0.09f + SleeveClearance - hit.distance;
                if (correction <= 0)
                    continue;
                counts[group]++;
                if (pushes != null)
                    pushes[i] = Mathf.Max(pushes[i], correction / alignment);
            }
        }
        return counts;
    }
}
