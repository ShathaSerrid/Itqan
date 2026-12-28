using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Shows the student's real Meta Quest 3 controllers instead of the toolkit's generic ones, with
/// a trigger, grip, stick and buttons that move when pressed, and gives each hand a blue ray.
/// Works in every scene by itself; nothing has to be placed. The models are Meta's Touch Plus
/// controllers from the WebXR Input Profiles project (MIT licence, see Resources/ITQANControllers).
/// </summary>
public sealed class ITQANQuestControllers : MonoBehaviour
{
    private enum Part { Body, Trigger, Grip, Stick, Primary, Secondary }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                bool left = child.name == "Left Controller Visual";
                if (!left && child.name != "Right Controller Visual") continue;
                if (child.parent && !child.parent.GetComponentInChildren<ITQANQuestControllers>(true))
                    Build(child, left);
            }
            foreach (NearFarInteractor interactor in root.GetComponentsInChildren<NearFarInteractor>(true))
                if (!interactor.GetComponent<ITQANPointerRay>())
                    interactor.gameObject.AddComponent<ITQANPointerRay>();
        }
    }

    private static void Build(Transform generic, bool left)
    {
        string path = "ITQANControllers/QuestTouchPlus_" + (left ? "Left" : "Right");
        TextAsset data = Resources.Load<TextAsset>(path);
        Texture2D color = Resources.Load<Texture2D>(path + "_Color");
        Renderer[] old = generic.GetComponentsInChildren<Renderer>(true);
        if (data == null || color == null || old.Length == 0) return; // keep the generic controller

        var root = new GameObject(left ? "Quest 3 Controller Left" : "Quest 3 Controller Right");
        root.layer = generic.gameObject.layer;
        root.transform.SetParent(generic.parent, false);
        var view = root.AddComponent<ITQANQuestControllers>();
        view.node = left ? XRNode.LeftHand : XRNode.RightHand;
        // Same shader as the old controller, so it is certain to be in the build.
        view.material = new Material(old[0].sharedMaterial) { name = root.name, shaderKeywords = null };
        view.material.SetTexture("_BaseMap", color);
        view.material.SetColor("_BaseColor", Color.white);
        view.material.SetFloat("_Metallic", 0f);
        view.material.SetFloat("_Smoothness", 0.35f);
        view.Read(data.bytes);
        foreach (Renderer renderer in old) renderer.enabled = false;
        view.Show(false);
    }

    private struct Moving { public Transform transform; public Vector3 restPosition, pressedPosition; public Quaternion restRotation, pressedRotation; }
    private readonly Moving[] parts = new Moving[6];
    private readonly Mesh[] meshes = new Mesh[6];
    private Material material;
    private XRNode node;
    private bool placed, shown = true;
    private float trackedSince = -1f;

    private void Read(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        reader.ReadInt32();
        int count = reader.ReadInt32();
        for (int p = 0; p < count; p++)
        {
            int id = reader.ReadInt32();
            var moving = new Moving
            {
                restPosition = Vector(reader), restRotation = Rotation(reader),
                pressedPosition = Vector(reader), pressedRotation = Rotation(reader)
            };
            int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uv = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                vertices[i] = Vector(reader);
                normals[i] = Vector(reader);
                uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            }
            var triangles = new int[indexCount];
            for (int i = 0; i < indexCount; i++) triangles[i] = reader.ReadUInt16();

            var mesh = new Mesh { name = "Quest 3 " + (Part)id, vertices = vertices, normals = normals, uv = uv, triangles = triangles };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var part = new GameObject(((Part)id).ToString()) { layer = gameObject.layer };
            part.transform.SetParent(transform, false);
            part.transform.localPosition = moving.restPosition;
            part.transform.localRotation = moving.restRotation;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            moving.transform = part.transform;
            parts[id] = moving;
            meshes[id] = mesh;
        }
    }

    private static Vector3 Vector(BinaryReader reader) =>
        new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Quaternion Rotation(BinaryReader reader) =>
        new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private void Update()
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        bool tracked = device.isValid && (device.characteristics & InputDeviceCharacteristics.Controller) != 0;
        Show(tracked);
        if (!tracked)
        {
            trackedSince = -1f;
            return;
        }
        if (trackedSince < 0f) trackedSince = Time.unscaledTime;
        if (!placed) PlaceOnGrip(device);

        device.TryGetFeatureValue(CommonUsages.trigger, out float trigger);
        device.TryGetFeatureValue(CommonUsages.grip, out float grip);
        device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick);
        device.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool click);
        device.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary);
        device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool secondary);
        Press(Part.Trigger, trigger);
        Press(Part.Grip, grip);
        Press(Part.Primary, primary ? 1f : 0f);
        Press(Part.Secondary, secondary ? 1f : 0f);
        Press(Part.Stick, click ? 1f : 0f);
        Moving thumb = parts[(int)Part.Stick];
        if (thumb.transform) thumb.transform.localRotation *= Quaternion.Euler(-20f * stick.y, 0f, -20f * stick.x);
    }

    private static readonly InputFeatureUsage<Vector3> PointerPosition = new InputFeatureUsage<Vector3>("PointerPosition");
    private static readonly InputFeatureUsage<Quaternion> PointerRotation = new InputFeatureUsage<Quaternion>("PointerRotation");

    /// <summary>
    /// The model belongs at the grip of the controller. The rig may follow the grip or the aiming
    /// pose, so find out which one, once, and place the model to match.
    /// </summary>
    private void PlaceOnGrip(InputDevice device)
    {
        if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 gripPosition) ||
            !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion gripRotation) ||
            gripPosition == Vector3.zero) return;
        bool hasPointer = device.TryGetFeatureValue(PointerPosition, out Vector3 aimPosition) &&
                          device.TryGetFeatureValue(PointerRotation, out Quaternion aimRotation) &&
                          aimPosition != Vector3.zero;
        if (!hasPointer)
        {
            if (Time.unscaledTime - trackedSince > 2f) placed = true; // no aiming pose: the rig follows the grip
            return;
        }
        device.TryGetFeatureValue(PointerRotation, out aimRotation);
        Transform hand = transform.parent;
        if (Vector3.Distance(hand.localPosition, aimPosition) + Quaternion.Angle(hand.localRotation, aimRotation) * 0.002f <
            Vector3.Distance(hand.localPosition, gripPosition) + Quaternion.Angle(hand.localRotation, gripRotation) * 0.002f)
        {
            Quaternion toHand = Quaternion.Inverse(aimRotation);
            transform.localPosition = toHand * (gripPosition - aimPosition);
            transform.localRotation = toHand * gripRotation;
        }
        placed = true;
    }

    private void Press(Part part, float amount)
    {
        Moving moving = parts[(int)part];
        if (!moving.transform) return;
        moving.transform.localPosition = Vector3.Lerp(moving.restPosition, moving.pressedPosition, amount);
        moving.transform.localRotation = Quaternion.Slerp(moving.restRotation, moving.pressedRotation, amount);
    }

    private void Show(bool show)
    {
        if (shown == show) return;
        shown = show;
        foreach (Moving moving in parts)
            if (moving.transform) moving.transform.gameObject.SetActive(show);
    }

    private void OnDestroy()
    {
        foreach (Mesh mesh in meshes) if (mesh) Destroy(mesh);
        if (material) Destroy(material);
    }
}
