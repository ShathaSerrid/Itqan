using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ITQAN > Set Up Bedside Examination Station
/// 1. Puts the stethoscope, pulse oximeter and thermometer on the bedside table.
/// 2. Hangs the "Physical Examination" guide poster on the wall above it.
/// 3. Replaces the broken ECG_Cart with the new ECG cart beside the bed and wires up
///    the interactive 10-lead exercise (unlocks when the patient lies down).
/// Select the bedside table first to choose it yourself; otherwise it is found automatically.
/// Undo (Ctrl+Z) reverts the whole setup.
/// </summary>
public static class BedsideExaminationSetup
{
    private const string ScenePath = "Assets/OSCE_Room_Patient.unity";
    private const string EcgModelPath = "Assets/ECG_Cart/ECG_Cart.glb"; // glTFast; the FBX export is distorted
    private const string EcgOutputPath = "Assets/physical examination/StableAngina_ECG_Reference.png";

    [MenuItem("ITQAN/Set Up Bedside Examination Station")]
    public static void SetUp()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Exit Play mode first.");
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            throw new InvalidOperationException("Open OSCE_Room_Patient first.");

        GameObject patientRoot = Find(scene, "OSCE_patient1");
        var life = patientRoot ? patientRoot.GetComponentInChildren<PatientBedsideLife>(true) : null;
        if (life == null || life.rig == null) throw new InvalidOperationException("Patient rig not found.");
        Transform bed = AllTransforms(scene).FirstOrDefault(t => t.name == "Bed Variant");
        if (bed == null) throw new InvalidOperationException("'Bed Variant' not found.");
        Bounds bedBounds = RendererBounds(bed.gameObject);
        float floorY = bedBounds.min.y;
        Transform head = life.rig.GetBoneTransform(HumanBodyBones.Head);
        Transform chest = life.rig.GetBoneTransform(HumanBodyBones.Chest) ?? life.rig.GetBoneTransform(HumanBodyBones.Spine);

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Set up bedside examination station");

        // ---------- 1. Bedside table
        Transform table = ChooseBedsideTable(scene, bed, bedBounds, head, patientRoot.transform);
        Bounds tableBounds = RendererBounds(table.gameObject);
        float topY = tableBounds.max.y;
        Vector3 tableTop = new Vector3(tableBounds.center.x, topY, tableBounds.center.z);
        Vector3 bedCenter = Flat(bedBounds.center);
        Vector3 awayFromBed = Flat(tableTop - bedCenter).normalized;
        GameObject studentStartObject = Find(scene, "OSCE Student Start");
        Vector3 student = studentStartObject != null ? Flat(studentStartObject.transform.position) : bedCenter + Vector3.forward * 1.5f;
        Vector3 studentForward = studentStartObject != null ? Flat(studentStartObject.transform.forward).normalized : Flat(bedCenter - student).normalized;

        // Fonts used by the ITQAN station UI.
        TMP_FontAsset regular = null, semiBold = null;
        var welcome = UnityEngine.Object.FindFirstObjectByType<ITQANWelcomeUI>(FindObjectsInactive.Include);
        if (welcome != null)
        {
            var so = new SerializedObject(welcome);
            regular = so.FindProperty("poppinsRegular")?.objectReferenceValue as TMP_FontAsset;
            semiBold = so.FindProperty("poppinsSemiBold")?.objectReferenceValue as TMP_FontAsset;
            var ui = so.FindProperty("uiFont")?.objectReferenceValue as TMP_FontAsset;
            if (regular == null) regular = ui;
            if (semiBold == null) semiBold = ui;
        }
        if (regular == null) regular = FindFont("Poppins-Regular");
        if (regular == null) regular = FindFont("Poppins");
        if (semiBold == null) semiBold = FindFont("Poppins-SemiBold");
        if (semiBold == null) semiBold = FindFont("Poppins");
        if (semiBold == null) semiBold = regular;

        // Labelled slots along the table's long side, one per tool.
        Vector3 tableFlat = Flat(tableBounds.center);
        Vector3 longAxis = tableBounds.size.x >= tableBounds.size.z ? Vector3.right : Vector3.forward;
        Vector3 shortAxis = Vector3.Cross(Vector3.up, longAxis);
        if (Vector3.Dot(shortAxis, tableFlat - student) < 0f) shortAxis = -shortAxis; // points away from the student
        float longSpan = Mathf.Abs(Vector3.Dot(tableBounds.size, longAxis));
        float shortSpan = Mathf.Abs(Vector3.Dot(tableBounds.size, shortAxis));
        GameObject slotsObject = Find(scene, "Bedside Tool Slots");
        if (slotsObject == null)
        {
            slotsObject = new GameObject("Bedside Tool Slots");
            Undo.RegisterCreatedObjectUndo(slotsObject, "Create tool slots");
        }
        else Undo.RecordObject(slotsObject.transform, "Move tool slots");
        slotsObject.transform.SetPositionAndRotation(tableTop + Vector3.up * 0.003f, Quaternion.LookRotation(Vector3.down, shortAxis));
        var slots = GetOrAdd<OSCEToolSlots>(slotsObject);
        slots.Configure(semiBold, Mathf.Min(longSpan / 3f, 0.27f), Mathf.Min(shortSpan * 0.85f, 0.4f));
        EditorUtility.SetDirty(slots);

        GameObject stethoscope = Find(scene, "Stethoscope");
        GameObject oximeter = Find(scene, "Pulse Oximeter");
        GameObject thermometer = Find(scene, "Forehead Thermometer");
        PointChestPieceAt(stethoscope, Flat(bedCenter - tableFlat).normalized);
        PlaceOnTop(stethoscope, slots.SlotCenter(0), topY);
        PlaceOnTop(oximeter, slots.SlotCenter(1), topY);
        PlaceOnTop(thermometer, slots.SlotCenter(2), topY);
        MakeThermometerGrabbable(thermometer, life.rig);
        foreach (GameObject tool in new[] { stethoscope, oximeter, thermometer })
        {
            AddReturnToHome(tool);
            HoldStill(tool); // no gravity: the table's collider does not cover its top, so tools would fall through
        }

        // Retire the plain cube table and the unused duplicate thermometer (kept, just hidden).
        Deactivate(Find(scene, "OSCE Clinical Equipment Table"));
        GameObject spareThermometer = Find(scene, "thermometer digital");
        if (spareThermometer && spareThermometer.GetComponentInChildren<ForeheadThermometerReadout>(true) == null)
            Deactivate(spareThermometer);

        // Timer dock and transcript: closer to the student and out to the sides, clear of the bed.
        if (welcome != null)
        {
            var ui = new SerializedObject(welcome);
            // Timer: small, top right.
            ui.FindProperty("consultationHudDistance").floatValue = 0.9f;
            ui.FindProperty("consultationDockPosition").vector2Value = new Vector2(450f, 300f);
            ui.FindProperty("consultationDockScale").floatValue = 0.7f;
            // Transcript: below the timer on the left, turned toward the student.
            ui.FindProperty("conversationPanelOffset").floatValue = -0.6f;
            ui.FindProperty("conversationPanelDrop").floatValue = 0.06f;
            ui.ApplyModifiedProperties();
        }

        // The pose-rewriting finger script twisted the head; make sure it is gone.
        foreach (var hands in patientRoot.GetComponentsInChildren<PatientRelaxedHands>(true))
            Undo.DestroyObjectImmediate(hands);
        // Resting finger curl that only touches finger bones.
        var fingers = GetOrAdd<PatientRestingFingers>(life.rig.gameObject);
        SetObject(fingers, "rig", life.rig);

        // ---------- 2. Examination guide: next to the bedside table, at eye level, facing the student
        GameObject poster = Find(scene, "Physical Examination Guide");
        if (poster == null)
        {
            poster = new GameObject("Physical Examination Guide");
            Undo.RegisterCreatedObjectUndo(poster, "Create examination poster");
        }
        else Undo.RecordObject(poster.transform, "Move examination poster");
        var posterComponent = GetOrAdd<OSCEExaminationGuidePoster>(poster);
        SetObject(posterComponent, "poppinsRegular", regular);
        SetObject(posterComponent, "poppinsSemiBold", semiBold);
        {
            // Right above the bedside table, over its far edge, so the controller ray to the tools
            // passes underneath; turned and tilted toward the student's eyes.
            Vector3 posterPosition = tableTop + shortAxis * (shortSpan * 0.5f);
            posterPosition.y = floorY + 1.62f;
            Vector3 eye = new Vector3(student.x, floorY + 1.6f, student.z);
            poster.transform.SetPositionAndRotation(posterPosition, Quaternion.LookRotation(eye - posterPosition, Vector3.up));
            var posterSettings = new SerializedObject(posterComponent);
            posterSettings.FindProperty("widthMetres").floatValue = 0.72f;
            posterSettings.ApplyModifiedProperties();
        }

        // ---------- 3. ECG cart beside the bed
        GameObject oldCart = Find(scene, "ECG_Cart");
        if (oldCart != null) Undo.DestroyObjectImmediate(oldCart); // missing prefab; nothing to keep

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(EcgModelPath);
        if (model == null) throw new InvalidOperationException("ECG cart model missing at " + EcgModelPath);
        GameObject cart = Find(scene, "ECG Cart");
        if (cart == null)
        {
            cart = new GameObject("ECG Cart");
            Undo.RegisterCreatedObjectUndo(cart, "Create ECG cart");
        }
        else Undo.RecordObject(cart.transform, "Move ECG cart");
        cart.transform.localScale = Vector3.one;
        cart.transform.rotation = Quaternion.identity;
        Transform oldModel = cart.transform.Find("Model");
        if (oldModel != null && PrefabUtility.GetCorrespondingObjectFromOriginalSource(oldModel.gameObject) != model)
        {
            Undo.DestroyObjectImmediate(oldModel.gameObject);
            oldModel = null;
        }
        if (oldModel == null)
        {
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            Undo.RegisterCreatedObjectUndo(visual, "Add ECG cart model");
            visual.name = "Model";
            visual.transform.SetParent(cart.transform, false);
            foreach (var c in visual.GetComponentsInChildren<Camera>(true)) c.gameObject.SetActive(false);
            foreach (var l in visual.GetComponentsInChildren<Light>(true)) l.gameObject.SetActive(false);
            foreach (var a in visual.GetComponentsInChildren<AudioListener>(true)) a.enabled = false;
        }
        Transform modelRoot = (cart.transform.Find("Model") != null ? cart.transform.Find("Model") : cart.transform);
        modelRoot.localPosition = Vector3.zero;
        modelRoot.localRotation = Quaternion.identity;
        modelRoot.localScale = Vector3.one;
        // The cart's thin parts shadowed themselves (dark blotches): no self-shadowing,
        // and soft ambient light from the room's probes.
        foreach (var r in modelRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            Undo.RecordObject(r, "Cart shading");
            r.receiveShadows = false;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
        }

        // Make the model 1.62 m tall whatever units the FBX was exported in.
        Bounds cb = RendererBounds(cart);
        if (cb.size.y > 0.001f && (cb.size.y < 1.4f || cb.size.y > 1.9f))
            modelRoot.localScale *= 1.62f / cb.size.y;

        // Turn the cart so its keyboard and screen face the bed.
        Transform keys = FindChild(cart.transform, "Keys");
        Transform neck = FindChild(cart.transform, "Neck");
        Vector3 cartFront = keys && neck ? Flat(RendererBounds(keys.gameObject).center - RendererBounds(neck.gameObject).center) : Vector3.forward;
        if (cartFront.sqrMagnitude < 1e-6f) cartFront = Vector3.forward;
        // Bed's long axis, and the bed side opposite the bedside table.
        Vector3 bedAxis = bedBounds.size.x >= bedBounds.size.z ? Vector3.right : Vector3.forward;
        Vector3 bedLateral = Vector3.Cross(Vector3.up, bedAxis).normalized;
        // Student's side of the bed (the side the patient faces and the bedside table is on), toward the foot.
        Vector3 cartSide = Vector3.Dot(Flat(tableTop - bedCenter), bedLateral) > 0f ? bedLateral : -bedLateral;
        Vector3 towardFoot = Vector3.Dot(Flat(tableTop - bedCenter), bedAxis) > 0f ? -bedAxis : bedAxis;
        cart.transform.rotation = Quaternion.Euler(0f, Vector3.SignedAngle(cartFront.normalized, -cartSide, Vector3.up), 0f);

        float bedHalfLength = Mathf.Abs(bedAxis.x) * bedBounds.extents.x + Mathf.Abs(bedAxis.z) * bedBounds.extents.z;
        Vector3 alongBed = towardFoot * Mathf.Max(bedHalfLength - 0.45f, 0.2f);
        float bedHalfWidth = Mathf.Abs(cartSide.x) * bedBounds.extents.x + Mathf.Abs(cartSide.z) * bedBounds.extents.z;
        cart.transform.position = bedCenter + alongBed + cartSide * (bedHalfWidth + 0.42f);
        // Turn the screen and keyboard toward where the student stands.
        Vector3 towardStudent = Flat(student - cart.transform.position).normalized;
        cart.transform.rotation = Quaternion.Euler(0f, Vector3.SignedAngle(cartFront.normalized, towardStudent, Vector3.up), 0f);
        cb = RendererBounds(cart);
        cart.transform.position += Vector3.up * (floorY - cb.min.y);

        // Lead tray on top of the ECG device, with a collider so the leads rest on it.
        Transform body = FindChild(cart.transform, "Body");
        Bounds bodyBounds = body ? RendererBounds(body.gameObject) : RendererBounds(cart);
        Transform tray = cart.transform.Find("Lead Tray");
        if (tray == null)
        {
            tray = new GameObject("Lead Tray").transform;
            Undo.RegisterCreatedObjectUndo(tray.gameObject, "Create lead tray");
            tray.SetParent(cart.transform, false);
        }
        tray.position = new Vector3(bodyBounds.center.x, bodyBounds.max.y + 0.004f, bodyBounds.center.z);
        tray.rotation = cart.transform.rotation;
        var trayCollider = GetOrAdd<BoxCollider>(tray.gameObject);
        trayCollider.size = new Vector3(0.44f, 0.02f, 0.42f);
        trayCollider.center = new Vector3(0f, -0.01f, 0f);

        var texImporter = AssetImporter.GetAtPath(EcgOutputPath) as TextureImporter;
        if (texImporter != null && texImporter.maxTextureSize < 4096)
        {
            texImporter.maxTextureSize = 4096; // keep the printout readable
            texImporter.mipmapEnabled = true;
            texImporter.SaveAndReimport();
        }

        var ecg = GetOrAdd<ECGLeadPlacement>(cart);
        SetObject(ecg, "patientRig", life.rig);
        SetObject(ecg, "patientPose", patientRoot.GetComponentInChildren<PatientConversationBody>(true));
        SetObject(ecg, "equipmentSurface", tray);
        SetObject(ecg, "referenceOutput", AssetDatabase.LoadAssetAtPath<Texture2D>(EcgOutputPath));
        SetObject(ecg, "poppinsRegular", regular);
        SetObject(ecg, "poppinsSemiBold", semiBold);
        var ecgSo = new SerializedObject(ecg);
        ecgSo.FindProperty("screenHeight").floatValue = 0.62f;
        ecgSo.ApplyModifiedProperties();

        // Pictures of each tool for the poster, rendered from the real models in this scene.
        Vector3 toolView = (awayFromBed * 1f + Vector3.down * 0.75f).normalized;
        Vector3 cartView = (Quaternion.Euler(0f, 30f, 0f) * cartSide + Vector3.down * 0.35f).normalized;
        Sprite stethoscopeIcon = RenderIcon(stethoscope, "Stethoscope", toolView);
        Sprite[] icons =
        {
            RenderIcon(oximeter, "Pulse Oximeter", toolView),
            stethoscopeIcon,
            stethoscopeIcon,
            RenderIcon(thermometer, "Thermometer", toolView),
            RenderIcon(cart, "ECG Cart", cartView),
        };
        var posterSo = new SerializedObject(posterComponent);
        var iconsProperty = posterSo.FindProperty("toolIcons");
        iconsProperty.arraySize = icons.Length;
        for (int i = 0; i < icons.Length; i++) iconsProperty.GetArrayElementAtIndex(i).objectReferenceValue = icons[i];
        posterSo.ApplyModifiedProperties();
        posterComponent.Build();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = poster;
        Bounds finalCart = RendererBounds(cart);
        Debug.Log($"BEDSIDE_SETUP_CART: keys={(keys ? keys.name : "none")} neck={(neck ? neck.name : "none")} front={cartFront} " +
                  $"yaw={cart.transform.eulerAngles.y:0} size={finalCart.size} min={finalCart.min} modelScale={modelRoot.localScale} cartSide={cartSide}");
        Debug.Log($"BEDSIDE_SETUP: tools on '{table.name}' (top {topY:0.00} m), poster on the wall above it, ECG cart beside the bed. " +
                  "If the wrong table was used: Ctrl+Z, select the bedside table in the Scene view, and run ITQAN > Set Up Bedside Examination Station again.");
    }

    // ------------------------------------------------------------ helpers

    private static Transform ChooseBedsideTable(Scene scene, Transform bed, Bounds bedBounds, Transform head, Transform patient)
    {
        var excluded = new HashSet<string> { "OSCE Clinical Equipment Table", "Stethoscope", "Pulse Oximeter",
            "Forehead Thermometer", "thermometer digital", "ECG Cart", "ECG_Cart", "Physical Examination Guide" };
        Transform selected = Selection.activeTransform;
        if (selected != null && selected.gameObject.scene == scene && !selected.IsChildOf(bed) && !selected.IsChildOf(patient)
            && !excluded.Any(name => selected.name == name || HasAncestor(selected, name))
            && selected.GetComponentsInChildren<Renderer>(true).Length > 0)
            return selected;

        float floor = bedBounds.min.y;
        Vector3 reference = head ? Flat(head.position) : Flat(bedBounds.center);
        var candidates = new List<(Transform t, float score)>();
        foreach (Transform t in AllTransforms(scene))
        {
            if (t.IsChildOf(bed) || bed.IsChildOf(t) || t.IsChildOf(patient) || patient.IsChildOf(t)) continue;
            if (excluded.Any(name => t.name == name || HasAncestor(t, name))) continue;
            if (t.GetComponentsInChildren<Renderer>(true).Length == 0) continue;
            Bounds b = RendererBounds(t.gameObject);
            float height = b.max.y - floor;
            float footprint = Mathf.Max(b.size.x, b.size.z);
            if (height < 0.4f || height > 1.15f || b.min.y > floor + 0.2f) continue;
            if (footprint < 0.3f || footprint > 1.0f || Mathf.Min(b.size.x, b.size.z) < 0.25f) continue;
            float gap = Vector2.Distance(new Vector2(b.center.x, b.center.z),
                new Vector2(Mathf.Clamp(b.center.x, bedBounds.min.x, bedBounds.max.x), Mathf.Clamp(b.center.z, bedBounds.min.z, bedBounds.max.z)));
            if (gap > 1.1f || gap < 0.05f) continue; // must be next to the bed, not under it
            float score = Vector3.Distance(Flat(b.center), reference) + gap * 0.5f;
            candidates.Add((t, score));
        }
        if (candidates.Count == 0)
            throw new InvalidOperationException("No bedside table found. Select it in the Scene view and run ITQAN > Set Up Bedside Examination Station again.");
        // Prefer the outermost object (whole table, not just its drawer).
        var best = candidates.OrderBy(c => c.score).First().t;
        while (best.parent != null && candidates.Any(c => c.t == best.parent)) best = best.parent;
        Debug.Log("BEDSIDE_SETUP: candidates " + string.Join(", ", candidates.OrderBy(c => c.score).Take(5).Select(c => $"{c.t.name} ({c.score:0.00})")));
        return best;
    }

    private static void PlacePoster(Transform poster, Vector3 tableTop, Vector3 awayFromBed, Transform bed, Transform patient)
    {
        Vector3 origin = tableTop + Vector3.up * 0.62f;
        Vector3[] directions = { awayFromBed, Quaternion.Euler(0, 90, 0) * awayFromBed, Quaternion.Euler(0, -90, 0) * awayFromBed, -awayFromBed };
        RaycastHit best = default;
        bool found = false;
        foreach (Vector3 dir in directions)
        {
            foreach (RaycastHit hit in Physics.RaycastAll(origin, dir, 1.4f, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform t = hit.collider.transform;
                if (t.IsChildOf(bed) || t.IsChildOf(patient) || Mathf.Abs(hit.normal.y) > 0.3f) continue;
                if (!found || hit.distance < best.distance) { best = hit; found = true; }
            }
        }
        if (found)
        {
            // Straight above the table, clear of the bed-head rail and monitors.
            Vector3 normal = Flat(best.normal).normalized;
            Vector3 onWall = tableTop - normal * Vector3.Dot(tableTop - best.point, normal);
            onWall.y = Mathf.Max(tableTop.y + 0.96f, 1.8f);
            poster.SetPositionAndRotation(onWall + normal * 0.012f, Quaternion.LookRotation(normal, Vector3.up));
        }
        else
        {
            // No wall collider: stand the poster just behind the table, facing the bed.
            poster.SetPositionAndRotation(origin + awayFromBed * 0.25f, Quaternion.LookRotation(-awayFromBed, Vector3.up));
            Debug.LogWarning("BEDSIDE_SETUP: no wall collider found behind the bedside table; poster placed above the table. Move 'Physical Examination Guide' onto the wall if needed.");
        }
    }

    /// <summary>Turns the stethoscope about the vertical so its chest piece points the given way.</summary>
    private static void PointChestPieceAt(GameObject stethoscope, Vector3 direction)
    {
        if (stethoscope == null) return;
        var sensor = stethoscope.GetComponentInChildren<StethoscopeContactSensor>(true);
        if (sensor == null) return;
        Vector3 current = Flat(sensor.transform.position - RendererBounds(stethoscope).center);
        if (current.sqrMagnitude < 1e-6f || direction.sqrMagnitude < 1e-6f) return;
        Undo.RecordObject(stethoscope.transform, "Turn stethoscope");
        float yaw = Vector3.SignedAngle(current, direction, Vector3.up);
        stethoscope.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * stethoscope.transform.rotation;
    }

    /// <summary>The scene's thermometer had lost its grab, collider and readout: rebuild them.</summary>
    private static void MakeThermometerGrabbable(GameObject thermometer, Animator rig)
    {
        if (thermometer == null) return;
        var renderers = thermometer.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        Bounds bounds = renderers[0].bounds;
        foreach (var r in renderers) bounds.Encapsulate(r.bounds);
        Transform oldHolder = thermometer.transform.Find("Grab Collider");
        if (oldHolder != null) Undo.DestroyObjectImmediate(oldHolder.gameObject);
        // On the root: the desktop grab requires a collider on the same object.
        var box = GetOrAdd<BoxCollider>(thermometer);
        Vector3 s = thermometer.transform.lossyScale;
        box.center = thermometer.transform.InverseTransformPoint(bounds.center);
        // A little larger than the mesh so the controller ray finds it easily.
        box.size = new Vector3(bounds.size.x / Mathf.Max(s.x, 0.001f), bounds.size.y / Mathf.Max(s.y, 0.001f),
            bounds.size.z / Mathf.Max(s.z, 0.001f)) * 1.3f;
        var body = GetOrAdd<Rigidbody>(thermometer);
        body.mass = 0.08f; body.interpolation = RigidbodyInterpolation.Interpolate;
        var grab = GetOrAdd<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(thermometer);
        grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.Instantaneous;
        grab.throwOnDetach = false; grab.trackPosition = true; grab.trackRotation = true;
        grab.colliders.RemoveAll(c => c == null);
        if (!grab.colliders.Contains(box)) grab.colliders.Add(box);
        EditorUtility.SetDirty(grab);
        GetOrAdd<OSCEEquipmentDesktopGrab>(thermometer);
        // Held like a gun: grip in the hand, nozzle pointing where the controller points.
        // (pc868 model, local space: nozzle tip at -X, LCD on the back at +X, handle down.)
        Transform grip = thermometer.transform.Find("Grip Attach");
        if (grip == null)
        {
            grip = new GameObject("Grip Attach").transform;
            Undo.RegisterCreatedObjectUndo(grip.gameObject, "Thermometer grip");
            grip.SetParent(thermometer.transform, false);
        }
        grip.localPosition = new Vector3(0.2f, -0.2f, 0f);
        grip.localRotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
        grip.localScale = Vector3.one;
        grab.attachTransform = grip;
        var readout = GetOrAdd<ForeheadThermometerReadout>(thermometer);
        SetObject(readout, "patientRig", rig);
        var readoutSettings = new SerializedObject(readout);
        readoutSettings.FindProperty("sensorLocalPosition").vector3Value = new Vector3(-0.47f, 0.45f, 0f);
        readoutSettings.FindProperty("screenLocalPosition").vector3Value = new Vector3(0.335f, 0.43f, 0f);
        readoutSettings.FindProperty("screenLocalNormal").vector3Value = Vector3.right;
        readoutSettings.FindProperty("screenLocalWidth").floatValue = 0.25f;
        readoutSettings.FindProperty("measurementDistance").floatValue = 0.17f;
        readoutSettings.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void HoldStill(GameObject tool)
    {
        if (tool == null) return;
        foreach (var body in tool.GetComponentsInChildren<Rigidbody>(true))
        {
            Undo.RecordObject(body, "Keep tool on table");
            body.isKinematic = true;
            body.useGravity = false;
        }
    }

    private static void AddReturnToHome(GameObject tool)
    {
        if (tool == null) return;
        // Put it on the object the student actually grabs.
        var grabs = tool.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>(true);
        GameObject target = grabs.Length > 0 ? grabs[0].gameObject : tool;
        GetOrAdd<OSCEReturnToHome>(target);
    }

    private const string IconFolder = "Assets/physical examination/Guide Icons";

    /// <summary>Renders the object alone on the poster's card colour and saves it as a sprite.</summary>
    private static Sprite RenderIcon(GameObject subject, string name, Vector3 viewDirection)
    {
        if (subject == null) return null;
        const int size = 384;
        const int layer = 31;
        Transform[] parts = subject.GetComponentsInChildren<Transform>(true);
        int[] layers = parts.Select(p => p.gameObject.layer).ToArray();
        GameObject camObject = null;
        RenderTexture rt = null;
        try
        {
            foreach (Transform p in parts) p.gameObject.layer = layer;
            Bounds b = RendererBounds(subject);
            camObject = new GameObject("Guide Icon Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = 1 << layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = ITQANUiKit.Sand;
            cam.orthographic = true;
            cam.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
            float radius = Mathf.Max(b.extents.magnitude, 0.01f);
            cam.transform.position = b.center - viewDirection * radius * 4f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = radius * 10f;
            // Tight fit: project the bounds corners onto the camera plane.
            float half = 0f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 local = cam.transform.InverseTransformPoint(corner);
                half = Mathf.Max(half, Mathf.Abs(local.x), Mathf.Abs(local.y));
            }
            cam.orthographicSize = half * 1.08f;
            rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            cam.targetTexture = rt;
            cam.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;

            string path = IconFolder + "/" + name + ".png";
            Color first = tex.GetPixel(0, 0);
            bool blank = tex.GetPixels().All(c => Mathf.Abs(c.r - first.r) + Mathf.Abs(c.g - first.g) + Mathf.Abs(c.b - first.b) < 0.03f);
            if (blank)
            {
                // Some imported materials do not draw in this preview camera; keep the existing picture.
                UnityEngine.Object.DestroyImmediate(tex);
                return AssetDatabase.LoadAssetAtPath<Sprite>(path);
            }

            if (!AssetDatabase.IsValidFolder(IconFolder))
                AssetDatabase.CreateFolder("Assets/physical examination", "Guide Icons");
            System.IO.File.WriteAllBytes(System.IO.Path.GetFullPath(path), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
        catch (Exception e)
        {
            Debug.LogWarning("BEDSIDE_SETUP: could not render the poster picture for " + name + ": " + e.Message);
            return null;
        }
        finally
        {
            for (int i = 0; i < parts.Length; i++) if (parts[i]) parts[i].gameObject.layer = layers[i];
            if (rt != null) RenderTexture.ReleaseTemporary(rt);
            if (camObject != null) UnityEngine.Object.DestroyImmediate(camObject);
        }
    }

    private static void PlaceOnTop(GameObject item, Vector3 point, float topY)
    {
        if (item == null) return;
        Undo.RecordObject(item.transform, "Place " + item.name);
        Bounds b = RendererBounds(item);
        Vector3 offset = item.transform.position - b.center;
        item.transform.position = new Vector3(point.x, topY + 0.006f + b.extents.y, point.z) + offset;
    }

    private static void Deactivate(GameObject go)
    {
        if (go == null || !go.activeSelf) return;
        Undo.RecordObject(go, "Hide " + go.name);
        go.SetActive(false);
    }

    private static Bounds RendererBounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true)
            .Where(r => !(r is ParticleSystemRenderer) && !(r is LineRenderer) && !(r is TrailRenderer)).ToArray();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds b = renderers[0].bounds;
        foreach (var r in renderers.Skip(1)) b.Encapsulate(r.bounds);
        return b;
    }

    private static IEnumerable<Transform> AllTransforms(Scene scene) =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true));

    private static GameObject Find(Scene scene, string name) =>
        AllTransforms(scene).Where(t => t.name == name).Select(t => t.gameObject).FirstOrDefault();

    private static Transform FindChild(Transform root, string name) =>
        root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

    private static bool HasAncestor(Transform t, string name)
    {
        for (Transform p = t.parent; p != null; p = p.parent) if (p.name == name) return true;
        return false;
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component =>
        go.TryGetComponent(out T existing) ? existing : Undo.AddComponent<T>(go);

    private static TMP_FontAsset FindFont(string nameContains)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:TMP_FontAsset"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileName(path).IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
        }
        return null;
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

    private static void SetObject(UnityEngine.Object target, string property, UnityEngine.Object value)
    {
        var so = new SerializedObject(target);
        var p = so.FindProperty(property);
        if (p == null) return;
        p.objectReferenceValue = value;
        so.ApplyModifiedProperties();
    }
}
