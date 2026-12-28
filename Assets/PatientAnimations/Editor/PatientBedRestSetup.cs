using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal static partial class PatientBodyAnimatorSetup
{
    [MenuItem("Tools/Praxis OSCE/Set Up Patient Bed Rest")]
    private static void SetupBedRest()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            scene.path != "Assets/OSCE_Room_Patient.unity")
            throw new InvalidOperationException("Open OSCE_Room_Patient in Edit Mode.");
        var roots = scene.GetRootGameObjects();
        var rig = roots.Single(item => item.name == "OSCE_patient1")
            .GetComponentInChildren<PatientBedsideLife>(true).rig;
        var bed = roots.SelectMany(item => item.GetComponentsInChildren<Transform>(true))
            .Single(item => item.name == "Bed Variant");
        var meshes = bed.GetComponentsInChildren<MeshFilter>();
        var bounds = meshes.First().GetComponent<Renderer>().bounds;
        foreach (var mesh in meshes)
            bounds.Encapsulate(mesh.GetComponent<Renderer>().bounds);
        Vector3 forward = bounds.size.z >= bounds.size.x ? Vector3.forward : Vector3.right;
        var hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        var neck = rig.GetBoneTransform(HumanBodyBones.Neck);
        float lean = Vector3.Dot(neck.position - hips.position, forward);
        if (Mathf.Abs(lean) < 0.08f)
            lean = Vector3.Dot(hips.position - bounds.center, forward);
        Vector3 head = lean < 0 ? -forward : forward;

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            var container = new GameObject("Patient bed-rest verification");
            SceneManager.MoveGameObjectToScene(container, preview);
            var surface = new GameObject("Bed surface samples").transform;
            surface.SetParent(container.transform, false);
            var colliders = meshes.Select(mesh =>
            {
                var part = new GameObject(mesh.name);
                part.transform.SetParent(surface, false);
                part.transform.SetPositionAndRotation(mesh.transform.position, mesh.transform.rotation);
                part.transform.localScale = mesh.transform.lossyScale;
                var collider = part.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh.sharedMesh;
                return collider;
            }).ToArray();
            Physics.SyncTransforms();
            float top = float.NegativeInfinity;
            var ray = new Ray(bounds.center + Vector3.up * (bounds.extents.y + 0.5f), Vector3.down);
            foreach (var collider in colliders)
                if (collider.Raycast(ray, out var hit, bounds.size.y + 0.6f))
                    top = Mathf.Max(top, hit.point.y);
            if (!float.IsFinite(top))
                throw new InvalidOperationException("Could not locate the existing bed surface.");

            Vector3 pelvis = bounds.center + head * 0.06f;
            pelvis.y = top + 0.105f;
            container.transform.SetPositionAndRotation(rig.transform.position, rig.transform.rotation);
            container.transform.localScale = rig.transform.lossyScale;
            var copy = CreatePreviewRig(rig, container);
            copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            Vector3 target = bed.InverseTransformPoint(pelvis);
            Vector3 direction = bed.InverseTransformDirection(head);
            var rest = new PatientBedRest(copy, bed, target, direction);
            var copyHips = copy.GetBoneTransform(HumanBodyBones.Hips);
            var copyHead = copy.GetBoneTransform(HumanBodyBones.Head);
            var left = copy.GetBoneTransform(HumanBodyBones.LeftFoot);
            var right = copy.GetBoneTransform(HumanBodyBones.RightFoot);
            Vector3 seat = copyHips.position;
            rest.Apply(1);
            Vector3 headOffset = copyHead.position - copyHips.position;
            bool horizontal = Vector3.Dot(headOffset.normalized, head) > 0.92f;
            bool aboveSurface = new[] { copyHead, left, right }.All(bone => bone.position.y > top - 0.04f);
            bool fits = new[] { copyHead, left, right }.All(bone =>
                Mathf.Abs(bone.position.x - bounds.center.x) <= bounds.extents.x + 0.045f &&
                Mathf.Abs(bone.position.z - bounds.center.z) <= bounds.extents.z + 0.045f);
            Debug.Log($"Patient bed rest preview. Surface {top:F3}, head {copyHead.position}, feet {left.position}/{right.position}, bounds {bounds}, horizontal {horizontal}.");
            rest.Apply(0);
            if (!horizontal || !aboveSurface || !fits || Vector3.Distance(seat, copyHips.position) > 0.001f)
                throw new InvalidOperationException("Patient pose does not fit the sampled bed or return to the seat.");

            var driver = rig.GetComponent<PatientConversationBody>();
            using var serialized = new SerializedObject(driver);
            serialized.FindProperty("bed").objectReferenceValue = bed;
            serialized.FindProperty("bedPelvis").vector3Value = target;
            serialized.FindProperty("bedHeadDirection").vector3Value = direction;
            serialized.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(driver);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Patient bed rest configured. The preview fits the mattress and returns to the seated position.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }
    }
}
