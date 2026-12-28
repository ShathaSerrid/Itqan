using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Stops surfaces "sparkling" (z-fighting) on the headset. The XR camera came with a near clip
/// plane of 0.01 m and a far plane of 1000 m, so the depth buffer could not tell apart surfaces
/// a few millimetres apart: curtains, walls, clothes and the medical tools flickered.
/// A near plane of 5 cm and a far plane of 200 m is about 25 times more precise and still
/// covers the whole room and the view outside the windows. Applied to every scene on load.
/// </summary>
public static class ITQANCameraDepthFix
{
    private const float Near = 0.05f;
    private const float Far = 200f;
    private static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (!hooked)
        {
            hooked = true;
            SceneManager.sceneLoaded += (_, __) => Apply();
        }
        Apply();
    }

    private static void Apply()
    {
        foreach (Camera camera in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (camera.orthographic || camera.targetTexture != null) continue; // leave UI and capture cameras alone
            if (camera.nearClipPlane < Near) camera.nearClipPlane = Near;
            if (camera.farClipPlane > Far) camera.farClipPlane = Far;
        }
    }
}
