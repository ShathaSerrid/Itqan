using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Natural hold for hand-held clinical tools (stethoscope, blood pressure cuff).
/// With a fixed attach point and "match rotation", XRI snaps the tool to one
/// preset angle in the hand, which looked twisted. Dynamic attach keeps the tool
/// at the angle and spot where the student actually grabbed it, eased in smoothly.
/// </summary>
public static class ITQANNaturalGrip
{
    // Name fragments of the tools this applies to (scene objects and attach points).
    private static readonly string[] ToolNames = { "stethoscope", "blood pressure" };

    public static void Apply(XRGrabInteractable grab)
    {
        if (grab == null) return;
        grab.useDynamicAttach = true;
        grab.matchAttachPosition = true;
        grab.matchAttachRotation = true;   // with dynamic attach: keep the grabbed angle
        grab.snapToColliderVolume = false; // hold it where the hand closed, not at the collider edge
        grab.attachEaseInTime = 0.12f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        SceneManager.sceneLoaded += (scene, mode) => ApplyToScene();
        ApplyToScene();
    }

    private static void ApplyToScene()
    {
        foreach (XRGrabInteractable grab in Object.FindObjectsByType<XRGrabInteractable>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (IsTool(grab.name) || (grab.attachTransform != null && IsTool(grab.attachTransform.name)))
                Apply(grab);
        }
    }

    private static bool IsTool(string objectName)
    {
        if (string.IsNullOrEmpty(objectName)) return false;
        string lower = objectName.ToLowerInvariant();
        foreach (string tool in ToolNames)
            if (lower.Contains(tool)) return true;
        return false;
    }
}
