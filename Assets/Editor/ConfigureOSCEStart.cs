using System;
using System.IO;
using System.Linq;
using Convai.Runtime.Components;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class ConfigureOSCEStart
{
    const string ScenePath = "Assets/OSCE_Room_Patient.unity";
    [MenuItem("ITQAN/Configure Patient Simulation Start")]
    public static void Configure()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != ScenePath) throw new InvalidOperationException("Open OSCE_Room_Patient in Edit Mode first.");
        var roots = scene.GetRootGameObjects();
        var all = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
        var welcome = all.Select(t => t.GetComponent<ITQANWelcomeUI>()).Single(x => x);
        var patient = roots.Single(r => r.name == "OSCE_patient1");
        var origin = all.Select(t => t.GetComponent<XROrigin>()).Single(x => x);
        var character = patient.GetComponentsInChildren<ConvaiCharacter>(true).Single();
        var player = patient.GetComponentsInChildren<ConvaiPlayer>(true).Single();
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Configure OSCE welcome-to-patient flow");
        var point = roots.SingleOrDefault(r => r.name == "OSCE Student Start");
        if (!point) { point = new GameObject("OSCE Student Start"); Undo.RegisterCreatedObjectUndo(point, "Create student start"); }
        Undo.RecordObject(point.transform, "Place student start");
        var patientPosition = patient.transform.position;
        point.transform.position = patientPosition + patient.transform.forward * 1.8f;
        point.transform.rotation = Quaternion.LookRotation(-patient.transform.forward, Vector3.up);
        var flow = welcome.GetComponent<OSCESimulationFlow>();
        if (!flow) flow = Undo.AddComponent<OSCESimulationFlow>(welcome.gameObject);
        Undo.RecordObject(flow, "Link patient flow");
        flow.patientRoot = patient; flow.xrOrigin = origin; flow.character = character; flow.player = player;
        Undo.RecordObject(welcome, "Configure same-scene start");
        var welcomeData = new SerializedObject(welcome);
        welcomeData.FindProperty("consultationScene").stringValue = "";
        welcomeData.FindProperty("userStartPoint").objectReferenceValue = point.transform;
        welcomeData.FindProperty("xrOrigin").objectReferenceValue = origin;
        welcomeData.FindProperty("head").objectReferenceValue = origin.Camera.transform;
        var show = welcomeData.FindProperty("showOnStart");
        bool includesPatient = Enumerable.Range(0, show.arraySize).Any(i => show.GetArrayElementAtIndex(i).objectReferenceValue == patient);
        if (!includesPatient) { show.InsertArrayElementAtIndex(show.arraySize); show.GetArrayElementAtIndex(show.arraySize - 1).objectReferenceValue = patient; }
        welcomeData.ApplyModifiedProperties();
        for (int i=welcome.onStart.GetPersistentEventCount()-1; i>=0; i--)
            if (welcome.onStart.GetPersistentTarget(i) == flow) UnityEventTools.RemovePersistentListener(welcome.onStart, i);
        UnityEventTools.AddPersistentListener(welcome.onStart, flow.BeginSimulation);
        Undo.RecordObject(character, "Connect after Start only");
        var charData = new SerializedObject(character);
        charData.FindProperty("_autoConnect").boolValue = false;
        charData.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(character);
        Undo.RecordObject(patient, "Hide patient conversation until Start");
        patient.SetActive(false);
        PrefabUtility.RecordPrefabInstancePropertyModifications(patient);
        EditorUtility.SetDirty(welcome); EditorUtility.SetDirty(flow);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Undo.CollapseUndoOperations(undoGroup);
        Debug.Log("OSCE_START_CONFIGURED: same room, student start assigned, patient/services activate after Start; ID preserved.");
    }

    [MenuItem("ITQAN/Verify Start Simulation In Play Mode")]
    public static void Verify()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Enter Play Mode first.");
        var welcome = UnityEngine.Object.FindFirstObjectByType<ITQANWelcomeUI>();
        var flow = welcome.GetComponent<OSCESimulationFlow>();
        var startButton = welcome.GetComponentsInChildren<Button>().Single(b => b.name == "Start Simulation Button");
        bool hiddenBeforeStart = !flow.patientRoot.activeSelf;
        startButton.onClick.Invoke();
        var beginButton = welcome.GetComponentsInChildren<Button>(true).Single(b => b.name == "Begin Station Button");
        beginButton.onClick.Invoke();
        double due = EditorApplication.timeSinceStartup + 1.2;
        void Check()
        {
            if (EditorApplication.timeSinceStartup < due) return;
            EditorApplication.update -= Check;
            if (!Application.isPlaying || !flow) return;
            var data = new SerializedObject(welcome);
            var point = (Transform)data.FindProperty("userStartPoint").objectReferenceValue;
            var head = flow.xrOrigin.Camera.transform;
            var delta = head.position-point.position; delta.y=0;
            Transform hud = welcome.transform.Find("Generated Welcome UI/Consultation HUD");
            bool hudVisible = welcome.gameObject.activeInHierarchy && hud && hud.gameObject.activeSelf;
            bool success = hiddenBeforeStart && hudVisible && flow.patientRoot.activeInHierarchy && delta.magnitude < .05f && UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == ScenePath;
            string report = $"Start simulation verification: {(success ? "PASS" : "FAIL")}\nPatient/services hidden before Start: {hiddenBeforeStart}\nConsultation HUD visible after Start: {hudVisible}\nPatient/services enabled: {flow.patientRoot.activeInHierarchy}\nStudent horizontal position error: {delta.magnitude:F4} m\nScene: {UnityEngine.SceneManagement.SceneManager.GetActiveScene().path}\nStudent forward alignment: {Vector3.Dot(Vector3.ProjectOnPlane(head.forward,Vector3.up).normalized,point.forward):F3}\nVoice response requires available Convai quota.\n";
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "OSCEStartVerification.txt"), report);
            Debug.Log(report);
        }
        EditorApplication.update += Check;
    }
}
