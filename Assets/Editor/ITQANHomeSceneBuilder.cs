using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.OpenXR;

/// <summary>
/// ITQAN > Build Home Scene: creates Assets/Scenes/ITQAN_Home.unity (XR rig,
/// UI event system, account component and the ITQANHomeMenu canvas) and puts
/// it first in the build scene list, so the app opens on the home menu.
/// The home scene is mixed reality: the menus float in the user's real room
/// (Quest passthrough). Entering a case loads the VR medical room.
/// Safe to run again: it rebuilds the home scene from scratch.
/// </summary>
public static class ITQANHomeSceneBuilder
{
    private const string HomePath = "Assets/Scenes/ITQAN_Home.unity";
    private const string CasePath = "Assets/OSCE_Room_Patient.unity";
    private const string TutorialPath = "Assets/Scenes/Tutorial.unity";

    [MenuItem("ITQAN/Build Home Scene")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // 1. Read what we need from the case scene.
        Scene caseScene = EditorSceneManager.OpenScene(CasePath, OpenSceneMode.Single);
        XROrigin caseRig = Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
        OSCEEvaluatorController caseEvaluator =
            Object.FindFirstObjectByType<OSCEEvaluatorController>(FindObjectsInactive.Include);
        GameObject rigPrefab = ResolveRigPrefab(caseRig);
        if (rigPrefab == null)
        {
            EditorUtility.DisplayDialog("ITQAN", "Could not find an XR Origin prefab to use in the home scene.", "OK");
            return;
        }

        // 2. New empty home scene, opened additively so the evaluator can be copied.
        Scene home = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(home);

        // Lighting and backdrop: warm, calm, no clutter.
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.86f, 0.80f, 0.73f);
        var light = new GameObject("Key Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.9f;
        light.color = new Color(1f, 0.96f, 0.9f);
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);


        // Invisible floor: the rig's locomotion applies gravity, so it needs
        // something to stand on. No renderer, so passthrough stays visible.
        var floor = new GameObject("Floor (invisible collider)");
        var floorCollider = floor.AddComponent<BoxCollider>();
        floorCollider.size = new Vector3(30f, 0.1f, 30f);
        floor.transform.position = new Vector3(0f, -0.05f, 0f);

        // 3. XR rig.
        var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, home);
        rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        // Passthrough: the camera clears to transparent black so the headset
        // shows the real room behind the UI.
        Camera xrCamera = null;
        foreach (Camera cam in rig.GetComponentsInChildren<Camera>(true))
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            if (xrCamera == null || cam.CompareTag("MainCamera")) xrCamera = cam;
        }
        SetupPassthrough(home, xrCamera);

        // Controller input actions must be enabled by an Input Action Manager,
        // and interactors need an interaction manager. Copy the station's ones if
        // the rig prefab does not bring its own.
        if (!rig.GetComponentInChildren<InputActionManager>(true))
        {
            var caseInputs = Object.FindObjectsByType<InputActionManager>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).FirstOrDefault(m => m.gameObject.scene == caseScene);
            var inputObject = new GameObject("Input Action Manager");
            SceneManager.MoveGameObjectToScene(inputObject, home);
            var inputs = inputObject.AddComponent<InputActionManager>();
            if (caseInputs != null) EditorUtility.CopySerialized(caseInputs, inputs);
        }
        if (!rig.GetComponentInChildren<XRInteractionManager>(true))
        {
            var manager = new GameObject("XR Interaction Manager", typeof(XRInteractionManager));
            SceneManager.MoveGameObjectToScene(manager, home);
        }

        // 4. UI event system that works with XR controllers and the desktop mouse.
        if (Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .All(e => e.gameObject.scene != home))
        {
            var events = new GameObject("EventSystem", typeof(EventSystem), typeof(XRUIInputModule));
            SceneManager.MoveGameObjectToScene(events, home);
        }

        // 5. Account (same component and settings as the station, for sign-in).
        var accountObject = new GameObject("ITQAN Account");
        SceneManager.MoveGameObjectToScene(accountObject, home);
        var evaluator = accountObject.AddComponent<OSCEEvaluatorController>();
        if (caseEvaluator != null) EditorUtility.CopySerialized(caseEvaluator, evaluator);
        else Debug.LogWarning("ITQAN: no OSCEEvaluatorController in the case scene; home sign-in will be unavailable.");

        // 6. Home canvas.
        var canvasObject = new GameObject("ITQAN Home Canvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(TrackedDeviceGraphicRaycaster));
        SceneManager.MoveGameObjectToScene(canvasObject, home);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = rig.GetComponentInChildren<Camera>(true);
        canvasObject.transform.position = new Vector3(0f, 1.5f, 1.7f);
        canvasObject.transform.localScale = Vector3.one * 0.0015f;
        canvasObject.AddComponent<ITQANHomeMenu>();

        // 7. Save, close the case scene, order the build list.
        EditorSceneManager.SaveScene(home, HomePath);
        EditorSceneManager.CloseScene(caseScene, true);
        SetBuildOrder();
        AssetDatabase.SaveAssets();
        Debug.Log("ITQAN_HOME_SCENE_BUILT: " + HomePath + " (first in build list)");
    }

    [MenuItem("ITQAN/Set Build Scene Order (Home, Case, Tutorial)")]
    public static void SetBuildOrder()
    {
        var wanted = new[] { HomePath, CasePath, TutorialPath };
        var scenes = new List<EditorBuildSettingsScene>();
        foreach (string path in wanted)
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                scenes.Add(new EditorBuildSettingsScene(path, true));
        foreach (EditorBuildSettingsScene existing in EditorBuildSettings.scenes)
            if (!wanted.Contains(existing.path)) scenes.Add(existing);
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static GameObject ResolveRigPrefab(XROrigin caseRig)
    {
        if (caseRig != null)
        {
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(caseRig.gameObject);
            if (root != null)
            {
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset != null && asset.GetComponentInChildren<XROrigin>(true) != null) return asset;
            }
        }
        // Fallback: the XR Interaction Toolkit / VR template rig prefab.
        foreach (string guid in AssetDatabase.FindAssets("XR Origin t:Prefab"))
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (asset != null && asset.GetComponentInChildren<XROrigin>(true) != null) return asset;
        }
        return null;
    }

    // AR Foundation + Unity OpenXR: Meta. Types are looked up by name so this
    // file still compiles if the Meta OpenXR package is not installed.
    private static void SetupPassthrough(Scene home, Camera xrCamera)
    {
        System.Type sessionType = System.Type.GetType("UnityEngine.XR.ARFoundation.ARSession, Unity.XR.ARFoundation");
        System.Type cameraManagerType = System.Type.GetType("UnityEngine.XR.ARFoundation.ARCameraManager, Unity.XR.ARFoundation");
        if (sessionType == null || cameraManagerType == null || xrCamera == null)
        {
            Debug.LogWarning("ITQAN: AR Foundation not found. Install 'Unity OpenXR: Meta' (com.unity.xr.meta-openxr) for passthrough. " +
                             "The home menu still works, on a dark background.");
            return;
        }
        var session = new GameObject("AR Session");
        SceneManager.MoveGameObjectToScene(session, home);
        session.AddComponent(sessionType);
        if (xrCamera.GetComponent(cameraManagerType) == null) xrCamera.gameObject.AddComponent(cameraManagerType);

        // Turn on the Meta Quest session + camera (passthrough) OpenXR features for Android.
        OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        bool foundCamera = false;
        if (settings != null)
        {
            foreach (var feature in settings.GetFeatures())
            {
                string name = feature.GetType().FullName ?? string.Empty;
                if (!name.StartsWith("UnityEngine.XR.OpenXR.Features.Meta.")) continue;
                if (name.EndsWith(".ARSessionFeature") || name.EndsWith(".ARCameraFeature"))
                {
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                    foundCamera |= name.EndsWith(".ARCameraFeature");
                }
            }
            EditorUtility.SetDirty(settings);
        }
        if (!foundCamera)
            Debug.LogWarning("ITQAN: enable 'Meta Quest: Camera (Passthrough)' in Project Settings > XR Plug-in Management > OpenXR (Android).");
    }
}
