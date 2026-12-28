using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Convai.Runtime.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Puts the female patient into the Case 02 scene. Her skeleton has the same bones as Michael's, so she
/// wears his rig: every script, voice command, examination point and setting in the scene keeps working,
/// while the meshes, proportions, avatar and materials become hers. Case 01 is never opened or changed.
/// Runs by itself once while Pending exists, or from ITQAN > Put Patient In Case 02.
/// </summary>
[InitializeOnLoad]
internal static class ITQANCase02Patient
{
    private const string Folder = "Assets/PatientFemale";
    private const string CharacterId = "70af9309-1440-4087-890a-3c2673d867a2"; // Emma Collins in Convai
    private const string Model = Folder + "/FemalePatient.fbx";
    private const string AvatarPath = Folder + "/FemalePatientAvatar.asset";
    private const string Pending = Folder + "/setup_pending.txt";
    private const string Scene02 = "Assets/OSCE_Room_Patient_2.unity";
    private const string MaleModel = "Assets/ch1_4k/character1_4k.Fbx";
    private const string MaleMaterials = "Assets/ch1_4k/Materials/character1_4k/";
    private const string Natural = "Assets/PatientRealism/";
    private const string PortraitPath = "Assets/Resources/ITQANUI/PatientPortrait_02.png";

    // Her mesh -> the renderer of his that it takes over, so face and lip components keep their references.
    private static readonly (string hers, string his)[] TakeOver =
    {
        ("CC_Base_Body", "CC_Base_Body"), ("CC_Base_Eye", "CC_Base_Eye"),
        ("CC_Base_EyeOcclusion", "CC_Base_EyeOcclusion"), ("CC_Base_TearLine", "CC_Base_TearLine"),
        ("CC_Base_Teeth", "CC_Base_Teeth"), ("CC_Base_Tongue", "CC_Base_Tongue"),
        ("Female_Angled", "Brows_Light"), ("Lash_Up_Wavy", "Lash_Up"), ("Lash_Low_Clustered", "Lash_Low"),
        ("Hair_Base", "Classic_short"), ("Turtleneck_sweater", "Fit_shirts"),
        ("Rocker_Jeans", "Slim_fit_pants"), ("Sport_sneakers", "Boots")
    };

    private static readonly StringBuilder report = new StringBuilder();

    static ITQANCase02Patient() => EditorApplication.update += WhenReady;

    private static void WhenReady()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
            EditorApplication.isPlayingOrWillChangePlaymode) return;
        // Keeps waiting while the note is there, so pressing Play never cancels the setup for good.
        if (!File.Exists(Pending) || !File.Exists(Model) || Time.realtimeSinceStartup < nextTry) return;
        nextTry = Time.realtimeSinceStartup + 60f;
        Run();
    }

    private static double nextTry;

    [MenuItem("ITQAN/Put Patient In Case 02")]
    private static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        report.Clear();
        Application.logMessageReceived += Heard;
        try
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            AssetDatabase.Refresh();
            AssetDatabase.DeleteAsset(Pending);
            PrepareTextures();
            PrepareModel();
            Scene scene = EditorSceneManager.OpenScene(Scene02, OpenSceneMode.Single);
            Dress(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Capture();
            EditorSceneManager.OpenScene(Scene02, OpenSceneMode.Single);
            Log("DONE");
            Debug.Log("ITQAN: the new patient is in " + Scene02 + ".");
        }
        catch (Exception error)
        {
            Log("FAILED " + error);
            Debug.LogException(error);
        }
        finally
        {
            Application.logMessageReceived -= Heard;
            Directory.CreateDirectory("PatientRealismShots");
            File.WriteAllText("PatientRealismShots/case02_report.txt", report.ToString());
        }
    }

    private static void Heard(string text, string stack, LogType type)
    {
        if (type != LogType.Log) Log(type + ": " + text);
    }

    private static void Log(string text) => report.AppendLine(text);

    // ---------------------------------------------------------------- assets

    private static void PrepareTextures()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Folder + "/Textures" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid), file = Path.GetFileNameWithoutExtension(path);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
            bool normal = file.EndsWith("_Normal");
            bool data = file.EndsWith("_Flow") || file.EndsWith("_ID") || file.EndsWith("_Root");
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (!normal) importer.sRGBTexture = !data;
            importer.alphaIsTransparency = path.EndsWith("_Diffuse.png");
            importer.mipmapEnabled = true;
            importer.mipMapsPreserveCoverage = path.EndsWith("_Diffuse.png");
            importer.maxTextureSize = 1024;
            importer.anisoLevel = 4;
            importer.SaveAndReimport();
        }
    }

    private static void PrepareModel()
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Model);
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
        importer.importAnimation = false;
        importer.importCameras = importer.importLights = false;
        importer.importBlendShapes = true;
        importer.isReadable = true;
        importer.optimizeGameObjects = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.SaveAndReimport();
        AssetDatabase.ImportAsset(Model, ImportAssetOptions.ForceUpdate);
    }

    private static Dictionary<string, Transform> Bones(GameObject root)
    {
        var map = new Dictionary<string, Transform>();
        foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
            if (bone.name.StartsWith("CC_Base_") && !bone.GetComponent<Renderer>() && !map.ContainsKey(bone.name))
                map[bone.name] = bone;
        return map;
    }

    /// <summary>The same muscle setup as Michael, measured on her bones.</summary>
    private static Avatar BuildAvatar(Dictionary<string, Transform> hers, Dictionary<string, Transform> his)
    {
        HumanDescription description = ((ModelImporter)AssetImporter.GetAtPath(MaleModel)).humanDescription;
        var root = new GameObject("FemalePatient");
        try
        {
            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, rotation = Quaternion.identity, scale = Vector3.one }
            };
            Transform top = hers["CC_Base_BoneRoot"];
            Object.Instantiate(top.gameObject, root.transform).name = top.name;
            foreach (SkeletonBone bone in description.skeleton)
            {
                if (!hers.TryGetValue(bone.name, out Transform mine) || !his.TryGetValue(bone.name, out Transform male)) continue;
                SkeletonBone copy = bone;
                copy.position = mine.localPosition;
                copy.rotation = bone.rotation * Quaternion.Inverse(male.localRotation) * mine.localRotation;
                copy.scale = mine.localScale;
                skeleton.Add(copy);
            }
            description.skeleton = skeleton.ToArray();
            Avatar avatar = AvatarBuilder.BuildHumanAvatar(root, description);
            avatar.name = "FemalePatientAvatar";
            Log("avatar valid " + avatar.isValid + " human " + avatar.isHuman + " bones " + skeleton.Count);
            if (!avatar.isValid || !avatar.isHuman) throw new InvalidOperationException("Her avatar is not valid.");
            AssetDatabase.DeleteAsset(AvatarPath);
            AssetDatabase.CreateAsset(avatar, AvatarPath);
            return avatar;
        }
        finally { Object.DestroyImmediate(root); }
    }

    // ------------------------------------------------------------- materials

    private static Texture Tex(string name)
    {
        foreach (string extension in new[] { ".png", ".jpg" })
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/Textures/" + name + extension);
            if (texture) return texture;
        }
        return null;
    }

    private static Material Copy(string source, string name)
    {
        var from = AssetDatabase.LoadAssetAtPath<Material>(source);
        if (!from) throw new FileNotFoundException(source);
        string path = Folder + "/Materials/" + name + ".mat";
        var made = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!made)
        {
            if (!AssetDatabase.IsValidFolder(Folder + "/Materials")) AssetDatabase.CreateFolder(Folder, "Materials");
            made = new Material(from) { name = name };
            AssetDatabase.CreateAsset(made, path);
        }
        else made.CopyPropertiesFromMaterial(from);
        return made;
    }

    private static void Set(Material material, string property, Texture texture)
    {
        if (material.HasProperty(property)) material.SetTexture(property, texture);
    }

    private static void Set(Material material, string property, float value)
    {
        if (material.HasProperty(property)) material.SetFloat(property, value);
    }

    private static Material Lit(string name, float smoothness, float shade)
    {
        Material made = Copy(Natural + "Fit_shirts_Natural.mat", name);
        Texture diffuse = Tex(name + "_Diffuse");
        Set(made, "_BaseMap", diffuse); Set(made, "_MainTex", diffuse);
        Set(made, "_BumpMap", Tex(name + "_Normal")); Set(made, "_OcclusionMap", null);
        made.DisableKeyword("_OCCLUSIONMAP");
        made.SetColor("_BaseColor", new Color(shade, shade, shade)); made.SetColor("_Color", new Color(shade, shade, shade));
        Set(made, "_Smoothness", smoothness);
        return made;
    }

    /// <summary>Fine strands lying on the skin: brows, lashes and the scalp shade.</summary>
    private static Material Strands(string name)
    {
        Material made = Copy(MaleMaterials + "Scalp_Transparency.mat", name);
        Texture diffuse = Tex(name + "_Diffuse");
        Set(made, "_BaseMap", diffuse); Set(made, "_MainTex", diffuse);
        Set(made, "_MetallicGlossMap", null); Set(made, "_BumpMap", null);
        made.DisableKeyword("_METALLICSPECGLOSSMAP");
        Color tint = name.StartsWith("Lash") ? new Color(.12f, .09f, .08f, 1) :
            name.StartsWith("Female_Angled") ? new Color(.5f, .42f, .38f, 1) : new Color(.6f, .55f, .52f, 1);
        made.SetColor("_BaseColor", tint); made.SetColor("_Color", tint);
        Set(made, "_Smoothness", .1f); Set(made, "_Metallic", 0f); Set(made, "_Cull", 0f);
        return made;
    }

    /// <summary>One cut-out pass: keeps her brown colour and costs the headset less than two hair passes.</summary>
    private static Material Hair(string name)
    {
        Material made = Lit(name, .16f, .5f);
        Set(made, "_AlphaClip", 1f); Set(made, "_Cutoff", .38f); Set(made, "_AlphaToMask", 1f); Set(made, "_Cull", 0f);
        made.DisableKeyword("_NORMALMAP");
        made.EnableKeyword("_ALPHATEST_ON");
        made.SetOverrideTag("RenderType", "TransparentCutout");
        made.renderQueue = 2450;
        return made;
    }

    private static Material Skin(string name)
    {
        string natural = Natural + name + "_Natural.mat";
        Material made = Copy(File.Exists(natural) ? natural : MaleMaterials + name + ".mat", name + "_Female");
        Set(made, "_DiffuseMap", Tex(name + "_Diffuse")); Set(made, "_NormalMap", Tex(name + "_Normal"));
        Texture blur = Tex(name + "_Blur");
        if (blur) Set(made, "_SubsurfaceBlurMap", blur);
        Set(made, "_CavityStrength", .35f); Set(made, "_ColorBlendStrength", 0f); Set(made, "_NormalBlendStrength", 0f);
        if (made.HasProperty("_DiffuseColor")) made.SetColor("_DiffuseColor", new Color(.8f, .77f, .75f));
        if (name == "Std_Skin_Head")
        {
            // Michael's wrinkle pictures belong to his face.
            Set(made, "ENUM_WRINKLE_MODE", 0f);
            made.DisableKeyword("ENUM_WRINKLE_MODE_WRINKLE");
            made.EnableKeyword("ENUM_WRINKLE_MODE_NONE");
        }
        return made;
    }

    private static Material[] MaterialsFor(SkinnedMeshRenderer hers)
    {
        var list = new List<Material>();
        foreach (Material slot in hers.sharedMaterials)
        {
            string n = slot ? slot.name : "";
            if (n.StartsWith("Std_Skin") || n == "Std_Nails") list.Add(Skin(n));
            else if (n.StartsWith("Std_Cornea"))
            {
                Material cornea = Copy(MaleMaterials + n + ".mat", n + "_Female");
                Set(cornea, "_CorneaDiffuseMap", Tex("Std_Cornea_R_Diffuse"));
                Set(cornea, "_ScleraDiffuseMap", Tex("Std_Cornea_R_Sclera"));
                list.Add(cornea);
            }
            else if (n.StartsWith("Std_")) list.Add(AssetDatabase.LoadAssetAtPath<Material>(MaleMaterials + n + ".mat"));
            else if (n.StartsWith("Hair")) list.Add(Hair(n));
            else if (n.EndsWith("_Transparency")) list.Add(Strands(n));
            else list.Add(Lit(n, n.Contains("sneakers") ? .35f : .18f,
                n.Contains("sweater") ? .66f : n.Contains("Jeans") ? .55f : n.Contains("skirt") ? .75f : .85f));
        }
        Log(hers.name + " materials " + string.Join(", ", list.Select(m => m ? m.name : "MISSING")));
        return list.ToArray();
    }

    // ----------------------------------------------------------------- scene

    private static void Dress(Scene scene)
    {
        Animator rig = scene.GetRootGameObjects()
            .Select(item => item.GetComponentInChildren<PatientConversationBody>(true))
            .Where(item => item).Select(item => item.Rig ? item.Rig : item.GetComponentInChildren<Animator>(true)).First();
        GameObject model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        GameObject male = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(MaleModel));
        try
        {
            Dictionary<string, Transform> hers = Bones(model), his = Bones(male), body = Bones(rig.gameObject);
            Log("model " + string.Join(", ", model.GetComponentsInChildren<Transform>(true).Take(12).Select(t => t.name)));
            Log("rig " + rig.name + " bones hers " + hers.Count + " his " + his.Count + " scene " + body.Count);
            bool again = rig.avatar && rig.avatar.name == "FemalePatientAvatar";
            Avatar avatar = BuildAvatar(hers, his);

            // Proportions: move each joint by the difference between the two people.
            if (!again)
                foreach (KeyValuePair<string, Transform> entry in body)
                {
                    if (!hers.TryGetValue(entry.Key, out Transform f) || !his.TryGetValue(entry.Key, out Transform m)) continue;
                    Undo.RecordObject(entry.Value, "Case 02 patient");
                    entry.Value.localPosition += f.localPosition - m.localPosition;
                    entry.Value.localRotation = entry.Value.localRotation * Quaternion.Inverse(m.localRotation) * f.localRotation;
                    Keep(entry.Value);
                }
            var life = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<PatientBedsideLife>(true)).FirstOrDefault();
            if (life && life.originalBones != null && !again)
            {
                for (int i = 0; i < life.originalBones.Length; i++)
                {
                    Transform bone = life.originalBones[i];
                    if (!bone || !hers.TryGetValue(bone.name, out Transform f) || !his.TryGetValue(bone.name, out Transform m)) continue;
                    if (i < life.originalPositions.Length) life.originalPositions[i] += f.localPosition - m.localPosition;
                    if (i < life.originalRotations.Length)
                        life.originalRotations[i] = life.originalRotations[i] * Quaternion.Inverse(m.localRotation) * f.localRotation;
                }
                Keep(life);
            }
            rig.avatar = avatar;
            Keep(rig);

            SkinnedMeshRenderer[] old = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Log("his renderers " + string.Join(", ", old.Select(r => r.name + (r.enabled && r.gameObject.activeInHierarchy ? "" : " (off)"))));
            var used = new HashSet<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer source in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                string wanted = TakeOver.FirstOrDefault(pair => pair.hers == source.name).his;
                SkinnedMeshRenderer target = old.FirstOrDefault(r => r.name == "Female " + source.name) ??
                    (wanted == null ? null : old.Where(r => !used.Contains(r) && r.name.StartsWith(wanted) &&
                        (r.name == wanted || !wanted.StartsWith("CC_Base")))
                        .OrderByDescending(r => r.enabled && r.gameObject.activeInHierarchy).FirstOrDefault());
                if (!target)
                {
                    var made = new GameObject("Female " + source.name);
                    made.transform.SetParent(rig.transform, false);
                    target = made.AddComponent<SkinnedMeshRenderer>();
                }
                used.Add(target);
                Wear(source, target, body);
            }
            foreach (SkinnedMeshRenderer renderer in old.Where(r => !used.Contains(r)))
            {
                renderer.enabled = false;
                Keep(renderer);
            }
            FitFaceDriver(rig, hers, his);
            // Parts of him that are not skinned meshes under the head (none expected) are reported, not touched.
            Log("other renderers " + string.Join(", ", rig.GetComponentsInChildren<MeshRenderer>(true).Select(r => r.name)));

            var character = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<ConvaiCharacter>(true)).First();
            using (var settings = new SerializedObject(character))
            {
                settings.FindProperty("_characterName").stringValue = "Emma Collins";
                settings.FindProperty("_characterId").stringValue = CharacterId;
                settings.ApplyModifiedProperties();
            }
            Keep(character);
            Log("character " + character.CharacterId);
        }
        finally
        {
            Object.DestroyImmediate(model);
            Object.DestroyImmediate(male);
        }
    }

    /// <summary>
    /// The Reallusion BoneDriver turns face shapes into jaw, eye, neck and tongue movement. It stores rest
    /// positions and shape numbers, so it needs hers: otherwise her eyes sit where Michael's were.
    /// </summary>
    private static void FitFaceDriver(Animator rig, Dictionary<string, Transform> hers, Dictionary<string, Transform> his)
    {
        foreach (MonoBehaviour driver in rig.GetComponentsInChildren<MonoBehaviour>(true)
                     .Where(b => b && b.GetType().Name == "BoneDriver"))
        {
            MonoBehaviour source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(driver);
            using var old = new SerializedObject(source ? source : driver);
            using var mine = new SerializedObject(driver);
            SerializedProperty list = mine.FindProperty("glossary.ExpressionsByBone");
            SerializedProperty from = old.FindProperty("glossary.ExpressionsByBone");
            int fitted = 0;
            for (int i = 0; list != null && i < list.arraySize && i < from.arraySize; i++)
            {
                SerializedProperty entry = list.GetArrayElementAtIndex(i), before = from.GetArrayElementAtIndex(i);
                string bone = entry.FindPropertyRelative("BoneName").stringValue;
                if (!hers.TryGetValue(bone, out Transform f) || !his.TryGetValue(bone, out Transform m)) continue;
                Vector3 position = before.FindPropertyRelative("RefPosition").vector3Value + f.localPosition - m.localPosition;
                Quaternion rotation = before.FindPropertyRelative("RefRotation").quaternionValue *
                                      Quaternion.Inverse(m.localRotation) * f.localRotation;
                entry.FindPropertyRelative("RefPosition").vector3Value = position;
                entry.FindPropertyRelative("RefRotation").quaternionValue = rotation;
                SerializedProperty p = entry.FindPropertyRelative("RefPositionArr"), q = entry.FindPropertyRelative("RefRotationArr");
                for (int k = 0; k < 3 && k < p.arraySize; k++) p.GetArrayElementAtIndex(k).floatValue = position[k];
                for (int k = 0; k < 4 && k < q.arraySize; k++) q.GetArrayElementAtIndex(k).floatValue = rotation[k];
                fitted++;
            }
            mine.ApplyModifiedPropertiesWithoutUndo();
            driver.GetType().GetMethod("CacheBlendShapeTargetObjects",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public)?.Invoke(driver, null);
            Keep(driver);
            Log("face driver bones " + fitted + " of " + (list == null ? 0 : list.arraySize));
        }
    }

    private static void Wear(SkinnedMeshRenderer source, SkinnedMeshRenderer target, Dictionary<string, Transform> body)
    {
        // Resting expression of the old mesh, carried over by name.
        var rest = new Dictionary<string, float>();
        Mesh before = target.sharedMesh;
        for (int i = 0; before && i < before.blendShapeCount; i++)
        {
            float weight = target.GetBlendShapeWeight(i);
            if (weight > 0f) rest[before.GetBlendShapeName(i)] = weight;
        }
        string from = before ? before.name : "new";
        target.sharedMesh = source.sharedMesh;
        target.bones = source.bones.Select(bone => bone && body.TryGetValue(bone.name, out Transform mine) ? mine : null).ToArray();
        int missing = target.bones.Count(bone => !bone);
        target.rootBone = source.rootBone && body.TryGetValue(source.rootBone.name, out Transform root)
            ? root : body["CC_Base_BoneRoot"];
        target.localBounds = source.localBounds;
        target.sharedMaterials = MaterialsFor(source);
        target.enabled = true;
        target.gameObject.SetActive(true);
        for (int i = 0; i < target.sharedMesh.blendShapeCount; i++)
            target.SetBlendShapeWeight(i, rest.TryGetValue(target.sharedMesh.GetBlendShapeName(i), out float weight) ? weight : 0f);
        Keep(target);
        Keep(target.gameObject);
        Log(source.name + " <- " + target.name + " (" + from + ") verts " + target.sharedMesh.vertexCount + " shapes " +
            target.sharedMesh.blendShapeCount + " missing bones " + missing);
    }

    private static void Keep(Object changed)
    {
        EditorUtility.SetDirty(changed);
        if (PrefabUtility.IsPartOfPrefabInstance(changed)) PrefabUtility.RecordPrefabInstancePropertyModifications(changed);
    }

    // --------------------------------------------------------------- pictures

    private static void Capture()
    {
        // Panels and buttons stay out of the pictures.
        Canvas[] panels = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.enabled).ToArray();
        foreach (Canvas panel in panels) panel.enabled = false;
        try { CaptureAll(); }
        finally { foreach (Canvas panel in panels) panel.enabled = true; }
    }

    private static void CaptureAll()
    {
        PatientRealismCapture.Capture("case02");
        Animator rig = Object.FindFirstObjectByType<PatientConversationBody>(FindObjectsInactive.Include).Rig;
        Transform head = rig.GetBoneTransform(HumanBodyBones.Head);
        Vector3 right = rig.GetBoneTransform(HumanBodyBones.RightUpperArm).position -
                        rig.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
        Vector3 forward = Vector3.Cross(right.normalized, Vector3.up).normalized;
        Vector3 eye = head.position + Vector3.up * .04f;
        var holder = new GameObject("Portrait camera") { hideFlags = HideFlags.HideAndDontSave };
        var camera = holder.AddComponent<Camera>();
        camera.nearClipPlane = .05f; camera.fieldOfView = 30f;
        camera.transform.position = eye + forward * .95f;
        camera.transform.rotation = Quaternion.LookRotation(eye + Vector3.down * .06f - camera.transform.position, Vector3.up);
        var texture = new RenderTexture(432, 512, 24) { antiAliasing = 4 };
        RenderTexture previous = RenderTexture.active;
        camera.targetTexture = texture; camera.Render();
        RenderTexture.active = texture;
        var picture = new Texture2D(432, 512, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, 432, 512), 0, 0); picture.Apply();
        File.WriteAllBytes(PortraitPath, picture.EncodeToPNG());
        File.WriteAllBytes("PatientRealismShots/case02_portrait.png", picture.EncodeToPNG());
        RenderTexture.active = previous; camera.targetTexture = null;
        Object.DestroyImmediate(picture); Object.DestroyImmediate(texture); Object.DestroyImmediate(holder);
        AssetDatabase.ImportAsset(PortraitPath);
    }
}
