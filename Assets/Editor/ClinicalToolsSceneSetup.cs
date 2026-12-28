using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ClinicalToolsSceneSetup
{
    private const string ScenePath = "Assets/OSCE_Room_Patient.unity";
    private const string ThermometerModelPath = "Assets/physical examination/PC868 Thermometer/pc868.obj";
    private const string EcgModelPath = "Assets/physical examination/ECG_Cart.fbx";
    private const string EcgOutputPath = "Assets/physical examination/StableAngina_ECG_Reference.png";

    [MenuItem("ITQAN/Set Up Thermometer and ECG Station")]
    public static void SetUp()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Exit Play mode before setting up the clinical tools.");
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (scene.path != ScenePath)
            throw new InvalidOperationException("Open OSCE_Room_Patient in Edit Mode first.");

        var patientRoot = scene.GetRootGameObjects().SingleOrDefault(root => root.name == "OSCE_patient1");
        var patientLife = patientRoot != null ? patientRoot.GetComponentInChildren<PatientBedsideLife>(true) : null;
        if (patientLife == null || patientLife.rig == null)
            throw new InvalidOperationException("The OSCE patient humanoid rig could not be found.");
        var bed = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .SingleOrDefault(item => item.name == "Bed Variant");
        if (bed == null) throw new InvalidOperationException("The patient Bed Variant could not be found.");

        var thermometerModel = AssetDatabase.LoadAssetAtPath<GameObject>(ThermometerModelPath);
        var ecgModel = AssetDatabase.LoadAssetAtPath<GameObject>(EcgModelPath);
        if (thermometerModel == null || ecgModel == null)
            throw new InvalidOperationException("The imported thermometer or ECG cart FBX is missing.");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Set up clinical equipment table");

        var bedRenderers = bed.GetComponentsInChildren<Renderer>(true);
        if (bedRenderers.Length == 0) throw new InvalidOperationException("The bed has no renderers.");
        Bounds bedBounds = bedRenderers[0].bounds;
        foreach (var renderer in bedRenderers.Skip(1)) bedBounds.Encapsulate(renderer.bounds);
        Vector3 side = bed.right;
        side.y = 0;
        side = side.sqrMagnitude > 0.001f ? side.normalized : Vector3.right;

        GameObject table = GameObject.Find("OSCE Clinical Equipment Table");
        if (table == null)
        {
            table = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Undo.RegisterCreatedObjectUndo(table, "Create clinical equipment table");
            table.name = "OSCE Clinical Equipment Table";
        }
        Undo.RecordObject(table.transform, "Place clinical equipment table");
        table.transform.SetPositionAndRotation(bedBounds.center + side * (bedBounds.extents.x + 0.48f), Quaternion.LookRotation(bed.forward, Vector3.up));
        table.transform.position = new Vector3(table.transform.position.x, bedBounds.max.y - 0.25f, table.transform.position.z);
        table.transform.localScale = new Vector3(0.82f, 0.055f, 0.48f);
        table.GetComponent<Renderer>().sharedMaterial = NewTableMaterial();
        table.isStatic = true;

        GameObject importedThermometer = FindSceneObject(scene, "thermometer digital");
        GameObject configuredThermometer = FindSceneObject(scene, "Forehead Thermometer");
        if (importedThermometer != null && configuredThermometer != null && importedThermometer != configuredThermometer)
        {
            Undo.DestroyObjectImmediate(configuredThermometer);
            configuredThermometer = null;
        }
        GameObject thermometer = importedThermometer ?? configuredThermometer ?? FindOrCreate("Forehead Thermometer", thermometerModel);
        thermometer.name = "Forehead Thermometer";
        EnsureThermometerVisual(thermometer, thermometerModel);
        ScaleToLongestDimension(thermometer, 0.15f);
        PlaceOnSurface(thermometer, table.transform, new Vector3(-0.2f, 0.04f, 0.04f));
        AddGrab(thermometer, 0.08f);
        var thermometerReadout = GetOrAdd<ForeheadThermometerReadout>(thermometer);
        SetObject(thermometerReadout, "patientRig", patientLife.rig);

        GameObject ecg = FindOrCreate("ECG Cart", ecgModel);
        ScaleToLongestDimension(ecg, 0.48f);
        PlaceOnSurface(ecg, table.transform, new Vector3(0.19f, 0.045f, -0.02f));
        var ecgReadout = GetOrAdd<ECGLeadPlacement>(ecg);
        SetObject(ecgReadout, "patientRig", patientLife.rig);
        var pose = patientRoot.GetComponentInChildren<PatientConversationBody>(true);
        SetObject(ecgReadout, "patientPose", pose);
        SetObject(ecgReadout, "equipmentSurface", table.transform);
        SetObject(ecgReadout, "referenceOutput", AssetDatabase.LoadAssetAtPath<Texture2D>(EcgOutputPath));

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = thermometer;
        Debug.Log("Thermometer and ECG station placed. The thermometer reports 36.8 C at the forehead; ECG lead placement unlocks after the patient lies down.");
    }

    private static GameObject FindOrCreate(string name, GameObject model)
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        GameObject root = FindSceneObject(scene, name) ?? FindSceneObject(scene, "ECG_Cart");
        if (root != null)
        {
            root.name = name;
            if (PrefabUtility.IsPartOfPrefabInstance(root))
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.UserAction);
            EnsureThermometerVisual(root, model);
            return root;
        }
        root = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(root, "Create " + name);
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
        visual.name = "Model";
        Undo.RegisterCreatedObjectUndo(visual, "Add " + name + " model");
        visual.transform.SetParent(root.transform, false);
        foreach (var camera in root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
        foreach (var listener in root.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
        return root;
    }

    private static GameObject FindSceneObject(UnityEngine.SceneManagement.Scene scene, string name) =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Where(item => item.name == name).Select(item => item.gameObject).FirstOrDefault();

    private static void EnsureThermometerVisual(GameObject root, GameObject model)
    {
        if (root.GetComponentsInChildren<Renderer>(true).Length > 0) return;
        foreach (Transform child in root.transform.Cast<Transform>().ToArray())
            Undo.DestroyObjectImmediate(child.gameObject);
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
        Undo.RegisterCreatedObjectUndo(visual, "Add digital thermometer mesh");
        visual.name = "Thermometer Mesh";
        visual.transform.SetParent(root.transform, false);
        foreach (var camera in visual.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
        foreach (var listener in visual.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
        if (visual.GetComponentsInChildren<Renderer>(true).Length == 0)
            throw new InvalidOperationException("The imported thermometer mesh contains no renderers.");
    }

    private static void ScaleToLongestDimension(GameObject root, float target)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) throw new InvalidOperationException(root.name + " model has no renderers.");
        Bounds bounds = renderers[0].bounds;
        foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
        float longest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (longest > 0.0001f) root.transform.localScale *= target / longest;
    }

    private static void PlaceOnSurface(GameObject item, Transform surface, Vector3 offset)
    {
        item.transform.SetParent(null, true);
        item.transform.position = surface.position + surface.TransformVector(offset);
        item.transform.rotation = surface.rotation;
        var renderers = item.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        Bounds bounds = renderers[0].bounds;
        foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
        float top = surface.position.y + surface.lossyScale.y * 0.5f;
        item.transform.position += Vector3.up * (top + 0.008f - bounds.min.y);
    }

    private static void AddGrab(GameObject root, float mass)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = renderers[0].bounds;
        foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
        Transform colliderTransform = root.transform.Find("Grab Collider");
        if (colliderTransform == null)
        {
            var colliderObject = new GameObject("Grab Collider");
            Undo.RegisterCreatedObjectUndo(colliderObject, "Create equipment collider");
            colliderTransform = colliderObject.transform;
            colliderTransform.SetParent(root.transform, false);
        }
        colliderTransform.localPosition = root.transform.InverseTransformPoint(bounds.center);
        colliderTransform.localRotation = Quaternion.identity;
        colliderTransform.localScale = Vector3.one;
        var collider = colliderTransform.GetComponent<BoxCollider>() ?? Undo.AddComponent<BoxCollider>(colliderTransform.gameObject);
        Undo.RecordObject(collider, "Fit equipment collider");
        collider.center = Vector3.zero;
        collider.size = new Vector3(bounds.size.x / Mathf.Max(root.transform.lossyScale.x, 0.001f),
            bounds.size.y / Mathf.Max(root.transform.lossyScale.y, 0.001f), bounds.size.z / Mathf.Max(root.transform.lossyScale.z, 0.001f));
        var body = root.GetComponent<Rigidbody>() ?? Undo.AddComponent<Rigidbody>(root);
        Undo.RecordObject(body, "Configure equipment physics");
        body.mass = mass; body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        var grab = root.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>() ??
                   Undo.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(root);
        Undo.RecordObject(grab, "Configure equipment grab");
        grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.VelocityTracking;
        grab.throwOnDetach = true; grab.trackPosition = true; grab.trackRotation = true;
        if (root.GetComponent<OSCEEquipmentDesktopGrab>() == null) Undo.AddComponent<OSCEEquipmentDesktopGrab>(root);
    }

    private static T GetOrAdd<T>(GameObject target) where T : Component => target.GetComponent<T>() ?? Undo.AddComponent<T>(target);

    private static void SetObject(Component component, string property, UnityEngine.Object value)
    {
        var serialized = new SerializedObject(component);
        serialized.FindProperty(property).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
    }

    private static Material NewTableMaterial()
    {
        const string path = "Assets/Materials/OSCE Clinical Equipment Table.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = new Color32(168, 151, 126, 255);
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
