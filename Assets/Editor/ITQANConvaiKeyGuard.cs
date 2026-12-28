using System.Collections.Generic;
using System.Linq;
using Convai.Runtime;
using Convai.Runtime.Core.Configuration;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Keeps the Convai key out of the app. With Auth Mode "Auth Token", every saved key is taken
/// out of the project while the app is built and put back afterwards.
/// The SDK has its own version in SDK/Editor/Build, but Unity Version Control ignores folders
/// called "Build", so it is missing from this project. The SDK also covers only the main
/// settings file, while this project has copies of it in Resources.
/// </summary>
internal sealed class ITQANConvaiKeyGuard : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    private const string Saved = "ITQAN.ConvaiKeyGuard";
    private static readonly string[] KeyFields = { "_apiKeyObfuscated", "_apiKey" };

    public int callbackOrder => -1000;

    private static IEnumerable<ConvaiSettings> AllSettings() =>
        AssetDatabase.FindAssets("t:ConvaiSettings")
            .Select(AssetDatabase.GUIDToAssetPath).Distinct()
            .Select(AssetDatabase.LoadAssetAtPath<ConvaiSettings>).Where(asset => asset != null);

    public void OnPreprocessBuild(BuildReport report)
    {
        PutBack(); // left over from a build that was interrupted
        if (ConvaiSettings.Instance.AuthMode != ConvaiAuthMode.AuthToken)
        {
            Debug.LogWarning("ITQAN: this build CONTAINS your Convai key. Use it for private testing only. " +
                             "Before sharing it, set Project Settings > Convai SDK > Auth Mode to Auth Token.");
            return;
        }

        var removed = new List<string>();
        foreach (ConvaiSettings asset in AllSettings())
        {
            string path = AssetDatabase.GetAssetPath(asset);
            var data = new SerializedObject(asset);
            foreach (string field in KeyFields)
            {
                SerializedProperty property = data.FindProperty(field);
                if (property == null)
                {
                    PutBack();
                    throw new BuildFailedException("ITQAN: the Convai settings changed, so the key could not be removed. Build stopped.");
                }
                if (string.IsNullOrEmpty(property.stringValue)) continue;
                removed.Add(path + "\n" + field + "\n" + property.stringValue);
                SessionState.SetString(Saved, string.Join("\n", removed)); // before clearing, so it can always be put back
                property.stringValue = string.Empty;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }
        if (AllSettings().Any(asset => asset.HasApiKey))
        {
            PutBack();
            throw new BuildFailedException("ITQAN: a Convai key is still in the project. Build stopped.");
        }
        Debug.Log("ITQAN: the Convai key was kept out of this build.");
    }

    public void OnPostprocessBuild(BuildReport report) => PutBack();

    // A failed or cancelled build never reaches OnPostprocessBuild.
    [InitializeOnLoadMethod]
    private static void WatchForInterruptedBuild() => EditorApplication.update += () =>
    {
        if (!BuildPipeline.isBuildingPlayer && !EditorApplication.isCompiling) PutBack();
    };

    private static void PutBack()
    {
        string saved = SessionState.GetString(Saved, string.Empty);
        if (saved.Length == 0) return;
        string[] parts = saved.Split('\n');
        for (int i = 0; i + 2 < parts.Length; i += 3)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ConvaiSettings>(parts[i]);
            if (asset == null) continue;
            var data = new SerializedObject(asset);
            data.FindProperty(parts[i + 1]).stringValue = parts[i + 2];
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }
        SessionState.EraseString(Saved);
        Debug.Log("ITQAN: the Convai key is back in the project after the build.");
    }
}
