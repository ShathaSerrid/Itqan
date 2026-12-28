using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// Adds every case scene to the build list so the case menu can open it, and makes Play start
/// from the home menu whichever scene is open, the same as on the headset.
/// Untick ITQAN > Play From Home Menu to run only the open scene.
/// </summary>
[InitializeOnLoad]
internal static class ITQANCaseScenes
{
    private const string HomeScene = "Assets/Scenes/ITQAN_Home.unity";
    private const string Menu = "ITQAN/Play From Home Menu";
    private const string Saved = "ITQAN.PlayFromHomeMenu";

    private static bool PlayFromHome => EditorPrefs.GetBool(Saved, true);

    static ITQANCaseScenes() => EditorApplication.delayCall += () =>
    {
        AddMissing();
        ApplyStartScene();
        EditorApplication.playModeStateChanged -= BeforePlay;
        EditorApplication.playModeStateChanged += BeforePlay;
    };

    // Set again at the moment Play is pressed, in case another tool cleared it.
    private static void BeforePlay(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode) ApplyStartScene();
    }

    [MenuItem(Menu)]
    private static void Toggle()
    {
        EditorPrefs.SetBool(Saved, !PlayFromHome);
        ApplyStartScene();
    }

    [MenuItem(Menu, true)]
    private static bool ShowTick()
    {
        UnityEditor.Menu.SetChecked(Menu, PlayFromHome);
        return !EditorApplication.isPlaying;
    }

    private static void ApplyStartScene() => EditorSceneManager.playModeStartScene =
        PlayFromHome ? AssetDatabase.LoadAssetAtPath<SceneAsset>(HomeScene) : null;

    private static void AddMissing()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scenes = EditorBuildSettings.scenes.ToList();
        int before = scenes.Count;
        foreach (OSCECaseProfile profile in OSCECaseProfile.All)
            if (scenes.All(scene => scene.path != profile.scene) &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(profile.scene) != null)
                scenes.Add(new EditorBuildSettingsScene(profile.scene, true));
        if (scenes.Count != before) EditorBuildSettings.scenes = scenes.ToArray();
    }
}
