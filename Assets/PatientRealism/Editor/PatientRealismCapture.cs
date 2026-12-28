using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Renders repeatable patient close-ups (face at ~0.6 m, bust at ~1 m like the student, full seated body)
/// from a temporary camera, so before/after comparisons use identical framing. Works in Edit and Play mode.
/// Output: &lt;project&gt;/PatientRealismShots/&lt;label&gt;_*.png
/// </summary>
public static class PatientRealismCapture
{
    [MenuItem("ITQAN/Patient Realism/Capture Shots (before)")]
    static void Before() => Capture("before");

    [MenuItem("ITQAN/Patient Realism/Capture Shots (after)")]
    static void After() => Capture("after");

    public static string Capture(string label)
    {
        var body = Object.FindFirstObjectByType<PatientConversationBody>(FindObjectsInactive.Include);
        Animator rig = body ? body.GetComponentInChildren<Animator>(true) : null;
        if (body && body.Rig) rig = body.Rig;
        if (!rig) { Debug.LogError("PatientRealismCapture: patient animator not found."); return null; }

        Transform head = rig.GetBoneTransform(HumanBodyBones.Head);
        Transform chest = rig.GetBoneTransform(HumanBodyBones.Chest);
        Transform hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        Transform l = rig.GetBoneTransform(HumanBodyBones.LeftUpperArm), r = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Vector3 right = (r.position - l.position).normalized;
        Vector3 up = Vector3.up;
        Vector3 fwd = Vector3.Cross(right, up).normalized;

        string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "PatientRealismShots");
        Directory.CreateDirectory(dir);

        var go = new GameObject("PatientRealismCaptureCam") { hideFlags = HideFlags.HideAndDontSave };
        var cam = go.AddComponent<Camera>();
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 50f;
        cam.cullingMask = ~0;
        try
        {
            Vector3 eye = head.position + up * 0.07f;
            Shoot(cam, eye + fwd * 0.55f + right * 0.08f, eye, 30f, Path.Combine(dir, label + "_face.png"), 1600, 1200);
            Shoot(cam, eye + fwd * 1.0f + up * 0.05f, Vector3.Lerp(eye, chest.position, 0.45f), 45f, Path.Combine(dir, label + "_bust.png"), 1600, 1200);
            Shoot(cam, hips.position + fwd * 2.1f + up * 0.55f + right * 0.6f, hips.position + up * 0.2f, 45f, Path.Combine(dir, label + "_body.png"), 1600, 1200);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
        Debug.Log("PatientRealismCapture: wrote " + label + " shots to " + dir);
        return dir;
    }

    static void Shoot(Camera cam, Vector3 pos, Vector3 target, float fov, string path, int w, int h)
    {
        cam.transform.position = pos;
        cam.transform.rotation = Quaternion.LookRotation(target - pos, Vector3.up);
        cam.fieldOfView = fov;
        var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 4;
        var prev = RenderTexture.active;
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        cam.targetTexture = null;
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
    }
}
