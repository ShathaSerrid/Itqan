using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;


public static class PulseOximeterSceneSetup
{
    private const string ModelPath = "Assets/PulseOximeter.fbx";
    private const string PrefabPath = "Assets/Prefabs/Interactables/Pulse Oximeter.prefab";
    private const float TargetLengthMeters = 0.08f;

    [MenuItem("ITQAN/Place Grabbable Pulse Oximeter on Table")]
    private static void PlaceOximeter()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("Exit Play mode before placing the pulse oximeter.");
            return;
        }

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            Debug.LogError($"Pulse oximeter FBX was not found at {ModelPath}.");
            return;
        }

        GameObject table = GameObject.Find("Table");
        if (table == null)
        {
            Debug.LogError("Could not find the Table object in the open scene.");
            return;
        }

        Bounds tableBounds;
        if (!TryGetRendererBounds(table, out tableBounds))
        {
            Debug.LogError("The Table object has no renderers, so its top surface could not be located.");
            return;
        }

        // Reuse the visible scene object (including the spaced name used by earlier setup runs).
        // Rebuilding it here can leave a model-only instance behind when Unity still has an old
        // prefab connection cached in the open scene.
        GameObject root = GameObject.Find("Pulse Oximeter") ?? GameObject.Find("PulseOximeter");
        bool created = root == null;
        if (created)
        {
            root = new GameObject("Pulse Oximeter");
            Undo.RegisterCreatedObjectUndo(root, "Place Pulse Oximeter");
            root.transform.position = Vector3.zero;

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            visual.name = "Model";
            Undo.RegisterCreatedObjectUndo(visual, "Add Pulse Oximeter Model");
            visual.transform.SetParent(root.transform, false);
        }
        else
        {
            Undo.RegisterFullObjectHierarchyUndo(root, "Prepare Pulse Oximeter");
            if (PrefabUtility.IsPartOfPrefabInstance(root))
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.UserAction);
        }

        if (!TryGetRendererBounds(root, out Bounds modelBounds))
        {
            Debug.LogError("The imported FBX has no visible mesh renderers.");
            if (created) Undo.DestroyObjectImmediate(root);
            return;
        }

        float longestSide = Mathf.Max(modelBounds.size.x, modelBounds.size.y, modelBounds.size.z);
        if (longestSide <= 0.0001f)
        {
            Debug.LogError("The imported FBX has invalid dimensions.");
            if (created) Undo.DestroyObjectImmediate(root);
            return;
        }

        if (longestSide > TargetLengthMeters * 1.25f)
        {
            root.transform.localScale *= TargetLengthMeters / longestSide;
            TryGetRendererBounds(root, out modelBounds);
        }

        var collider = root.GetComponent<BoxCollider>();
        if (collider == null) collider = root.AddComponent<BoxCollider>();
        collider.center = root.transform.InverseTransformPoint(modelBounds.center);
        Vector3 rootScale = root.transform.lossyScale;
        collider.size = new Vector3(
            modelBounds.size.x / Mathf.Max(Mathf.Abs(rootScale.x), 0.0001f),
            modelBounds.size.y / Mathf.Max(Mathf.Abs(rootScale.y), 0.0001f),
            modelBounds.size.z / Mathf.Max(Mathf.Abs(rootScale.z), 0.0001f));

        var rigidbody = root.GetComponent<Rigidbody>();
        if (rigidbody == null) rigidbody = root.AddComponent<Rigidbody>();
        rigidbody.mass = 0.08f;
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var grab = root.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        if (grab == null)
            grab = root.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.VelocityTracking;
        grab.throwOnDetach = true;
        grab.trackPosition = true;
        grab.trackRotation = true;
        if (grab.attachTransform == null)
        {
            grab.attachTransform = new GameObject("Grab Attach").transform;
            grab.attachTransform.SetParent(root.transform, false);
        }
        grab.attachTransform.localPosition = collider.center;

        if (root.GetComponent<PulseOximeterDesktopGrab>() == null)
            root.AddComponent<PulseOximeterDesktopGrab>();
        var readout = root.GetComponent<PulseOximeterPatientReadout>();
        if (readout == null) readout = root.AddComponent<PulseOximeterPatientReadout>();
        var readoutSettings = new SerializedObject(readout);
        SerializedProperty rangeSetting = readoutSettings.FindProperty("patientRange");
        if (rangeSetting != null) rangeSetting.floatValue = 0.35f;
        readoutSettings.ApplyModifiedPropertiesWithoutUndo();

        // FBX exports can include the authoring camera; only the scene camera should render.
        foreach (Camera importedCamera in root.GetComponentsInChildren<Camera>(true))
            importedCamera.enabled = false;
        foreach (AudioListener importedListener in root.GetComponentsInChildren<AudioListener>(true))
            importedListener.enabled = false;

        // Use the Table's rendered footprint and top surface, with the device centered on top.
        Vector3 translation = new Vector3(
            tableBounds.center.x - modelBounds.center.x,
            tableBounds.max.y + 0.008f - modelBounds.min.y,
            tableBounds.center.z - modelBounds.center.z);
        root.transform.position += translation;

        string directory = System.IO.Path.GetDirectoryName(PrefabPath);
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
            AssetDatabase.CreateFolder("Assets", "Prefabs");
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Interactables"))
            AssetDatabase.CreateFolder("Assets/Prefabs", "Interactables");

        if (created || !System.IO.File.Exists(PrefabPath))
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabPath, InteractionMode.UserAction);
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorSceneManager.SaveScene(root.scene);
        Selection.activeGameObject = root;
        if (root.GetComponent<BoxCollider>() == null || root.GetComponent<Rigidbody>() == null ||
            root.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>() == null ||
            root.GetComponent<PulseOximeterPatientReadout>() == null)
            Debug.LogError("Pulse oximeter setup validation failed: an interaction component is missing.", root);
        Debug.Log($"Placed a {TargetLengthMeters * 100f:0} cm grabbable pulse oximeter on {table.name}. " +
                  $"Table top Y: {tableBounds.max.y:0.###}; device bottom Y: {root.GetComponentInChildren<Renderer>().bounds.min.y:0.###}.");
    }

    private static bool TryGetRendererBounds(GameObject target, out Bounds bounds)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer.enabled)
            .ToArray();
        if (renderers.Length == 0)
        {
            bounds = default;
            return false;
        }

        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return true;
    }
}
