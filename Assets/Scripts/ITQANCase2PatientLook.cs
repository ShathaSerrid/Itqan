using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Look fixes for the Case 2 patient (Emma Collins), applied when her scene loads.
/// No scene setup needed.
///
/// Sweater: its mesh sits almost on top of the skin, so on the headset the body
/// z-fights through it and the shirt looks speckled and "shiny". The sweater is pushed
/// a few millimetres outward along its normals and stops casting a self-shadow.
///
/// Hair: the hair cards are drawn twice, a solid alpha-cut core (the material asset)
/// plus a soft blended pass for the wispy edges, so strands look full instead of
/// thin, stringy and see-through.
/// </summary>
public static class ITQANCase2PatientLook
{
    private const string Case2Scene = "Assets/OSCE_Room_Patient_2.unity";
    private const float SweaterOffsetMetres = 0.0045f;
    private const float SkirtOffsetMetres = 0.003f;
    // Off: the extra blended pass turned the hair grey on the Quest.
    private const bool AddSoftHairPass = false;

    private static bool hooked;
    private static Material softPassTemplate;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (!hooked)
        {
            hooked = true;
            SceneManager.sceneLoaded += (scene, _) => Apply(scene);
        }
        Apply(SceneManager.GetActiveScene());
    }

    private static void Apply(Scene scene)
    {
        if (!scene.IsValid() || scene.path != Case2Scene) return;
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Material first = smr.sharedMaterial;
            if (first == null) continue;
            string name = first.name;
            // Clothes, shoes and hair neither cast nor receive shadows: their own shadow
            // showed as speckles (shadow acne) on the headset.
            if (IsClothingOrHair(name))
            {
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false;
            }
            if (name.StartsWith("Turtleneck_sweater"))
            {
                Inflate(smr, SweaterOffsetMetres);
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false; // shadow acne showed as speckles on the knit
            }
            else if (name.StartsWith("Knee_length_skirt"))
            {
                Inflate(smr, SkirtOffsetMetres);
            }
            else if (AddSoftHairPass && name.StartsWith("Hair") && name.Contains("_Transparency") &&
                     smr.sharedMaterials.Length == 1)
            {
                AddHairPass(smr, first);
            }
        }
    }

    private static bool IsClothingOrHair(string material) =>
        material.StartsWith("Turtleneck_sweater") || material.StartsWith("Knee_length_skirt") ||
        material.StartsWith("Rocker_Jeans") || material.StartsWith("Sport_sneakers") ||
        material.StartsWith("Hair") || material.StartsWith("Scalp");

    private static void Inflate(SkinnedMeshRenderer smr, float metres)
    {
        Mesh source = smr.sharedMesh;
        if (source == null || !source.isReadable || source.name.EndsWith("_ITQANFit")) return;

        // Convert metres to mesh units using the renderer's size against the raw mesh size.
        float meshSize = source.bounds.size.magnitude;
        float worldSize = smr.bounds.size.magnitude;
        float unitsPerMetre = worldSize > 1e-4f && meshSize > 1e-4f ? meshSize / worldSize : 1f;
        float offset = metres * Mathf.Clamp(unitsPerMetre, 0.01f, 1000f);

        Mesh fitted = Object.Instantiate(source);
        fitted.name = source.name + "_ITQANFit";
        Vector3[] vertices = fitted.vertices;
        Vector3[] normals = fitted.normals;
        if (normals == null || normals.Length != vertices.Length) return;
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] += normals[i] * offset;
        fitted.vertices = vertices;
        fitted.RecalculateBounds();
        smr.sharedMesh = fitted;
    }

    private static void AddHairPass(SkinnedMeshRenderer smr, Material core)
    {
        if (softPassTemplate == null)
            softPassTemplate = Resources.Load<Material>("ITQANPatientLook/ITQAN_HairSoftPass");
        if (softPassTemplate == null) return;

        var soft = new Material(softPassTemplate) { name = core.name + "_Soft" };
        Texture strands = core.HasProperty("_BaseMap") ? core.GetTexture("_BaseMap") : core.mainTexture;
        soft.SetTexture("_BaseMap", strands);
        soft.SetTexture("_MainTex", strands);
        if (core.HasProperty("_BaseColor")) soft.SetColor("_BaseColor", core.GetColor("_BaseColor"));
        soft.renderQueue = 3001;
        smr.sharedMaterials = new[] { core, soft };
    }
}
