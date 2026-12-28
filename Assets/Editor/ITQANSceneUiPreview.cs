using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
internal static class ITQANSceneUiPreview
{
    private const string MenuPath = "ITQAN/Show Station UI in Scene";
    private const string PreferenceKey = "ITQAN.ShowStationUiInScene";

    private static readonly List<GameObject> hiddenLegacyPanels = new();
    private static ITQANWelcomeUI source;
    private static ITQANWelcomeUI preview;
    private static ITQANWelcomeUI.EditorPreviewPage page;
    private static bool needsRefresh = true;

    static ITQANSceneUiPreview()
    {
        EditorApplication.update += Update;
        EditorApplication.hierarchyChanged += OnHierarchyChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload += Clear;
        EditorApplication.quitting += Clear;
        Undo.postprocessModifications += OnInspectorChanged;
        Undo.undoRedoPerformed += RequestRefresh;
        EditorSceneManager.activeSceneChangedInEditMode += (_, _) => RequestRefresh();
    }

    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        SessionState.SetBool(PreferenceKey, !Enabled);
        RequestRefresh();
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateToggle()
    {
        Menu.SetChecked(MenuPath, Enabled);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    [MenuItem("ITQAN/Refresh Station UI in Scene")]
    private static void RequestRefresh() => needsRefresh = true;

    private static bool Enabled => SessionState.GetBool(PreferenceKey, true);

    private static void OnHierarchyChanged()
    {
        if (source == null || source.gameObject.scene != SceneManager.GetActiveScene())
            RequestRefresh();
    }

    private static UndoPropertyModification[] OnInspectorChanged(UndoPropertyModification[] changes)
    {
        if (source == null)
            return changes;

        foreach (UndoPropertyModification change in changes)
            if (change.currentValue.target == source || change.currentValue.target == source.transform)
                RequestRefresh();

        return changes;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode) Clear();
        if (state == PlayModeStateChange.EnteredEditMode) RequestRefresh();
    }

    private static void Update()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        if (needsRefresh || (source == null && preview != null))
        {
            needsRefresh = false;
            Rebuild();
        }

        if (preview != null && source != null)
            preview.SyncEditorPreview(source, page);
    }

    private static void Rebuild()
    {
        Clear();
        if (!Enabled)
            return;

        foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            source = root.GetComponentInChildren<ITQANWelcomeUI>(true);
            if (source != null) break;
        }
        if (source == null)
            return;

        GameObject host = new GameObject("ITQAN UI Preview", typeof(RectTransform), typeof(Canvas))
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        RectTransform sourceRect = (RectTransform)source.transform;
        RectTransform hostRect = (RectTransform)host.transform;
        hostRect.sizeDelta = sourceRect.rect.size;
        hostRect.SetPositionAndRotation(sourceRect.position, sourceRect.rotation);
        hostRect.localScale = sourceRect.lossyScale;
        preview = host.AddComponent<ITQANWelcomeUI>();
        EditorUtility.CopySerialized(source, preview);
        preview.BuildEditorPreview();
        preview.SyncEditorPreview(source, page);

        HideLegacyPanel("Welcome Panel");
        HideLegacyPanel("SettingsButton");
        HideLegacyPanel("Setting panel");
        SceneView.RepaintAll();
    }

    private static void HideLegacyPanel(string path)
    {
        Transform panel = source.transform.Find(path);
        SceneVisibilityManager visibility = SceneVisibilityManager.instance;
        if (panel == null)
            return;

        foreach (Transform child in panel.GetComponentsInChildren<Transform>(true))
        {
            if (visibility.IsHidden(child.gameObject))
                continue;

            visibility.Hide(child.gameObject, false);
            hiddenLegacyPanels.Add(child.gameObject);
        }
    }

    private static void Clear()
    {
        if (preview != null) Object.DestroyImmediate(preview.gameObject);
        preview = null;
        source = null;
        foreach (GameObject panel in hiddenLegacyPanels)
            if (panel != null) SceneVisibilityManager.instance.Show(panel, false);
        hiddenLegacyPanels.Clear();
        SceneView.RepaintAll();
    }

    [MenuItem("ITQAN/Station UI Screen/Consultation")]
    private static void ShowConsultation() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.Consultation);
    [MenuItem("ITQAN/Station UI Screen/Examination Menu")]
    private static void ShowExamination() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.ExaminationMenu);
    [MenuItem("ITQAN/Station UI Screen/Welcome")]
    private static void ShowWelcome() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.Welcome);
    [MenuItem("ITQAN/Station UI Screen/Briefing")]
    private static void ShowBriefing() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.Briefing);
    [MenuItem("ITQAN/Station UI Screen/End Confirmation")]
    private static void ShowEndConfirmation() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.EndConfirmation);
    [MenuItem("ITQAN/Station UI Screen/Completion")]
    private static void ShowCompletion() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.Completion);
    [MenuItem("ITQAN/Station UI Screen/Feedback")]
    private static void ShowFeedback() => SelectScreen(ITQANWelcomeUI.EditorPreviewPage.Feedback);

    private static void SelectScreen(ITQANWelcomeUI.EditorPreviewPage screen)
    {
        page = screen;
        SessionState.SetBool(PreferenceKey, true);
        RequestRefresh();
    }
}
