using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

/// <summary>
/// A blue ray from the controller to whatever it points at, with a dot on the spot, so the
/// student always sees where they are pointing. Brighter on something they can press or pick up.
/// </summary>
[DisallowMultipleComponent]
public sealed class ITQANPointerRay : MonoBehaviour
{
    private static readonly Color Blue = new Color(0.11f, 0.48f, 1f);
    private static readonly Color BlueActive = new Color(0.30f, 0.72f, 1f);
    private const float Reach = 10f, FreeLength = 3f;

    private NearFarInteractor interactor;
    private LineRenderer line;
    private Transform dot;
    private Material lineMaterial, dotMaterial;

    private void Awake()
    {
        interactor = GetComponent<NearFarInteractor>();
        Shader shader = Shader.Find("Sprites/Default");
        lineMaterial = new Material(shader);
        dotMaterial = new Material(shader);

        var ray = new GameObject("Blue Pointer Ray");
        ray.transform.SetParent(transform, false);
        line = ray.AddComponent<LineRenderer>();
        line.sharedMaterial = lineMaterial;
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.numCapVertices = 4;
        line.startWidth = 0.0055f;
        line.endWidth = 0.0035f;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Blue Pointer Dot";
        Destroy(ball.GetComponent<Collider>()); // must never be hit by the ray itself
        ball.transform.SetParent(transform, false);
        var ballRenderer = ball.GetComponent<Renderer>();
        ballRenderer.sharedMaterial = dotMaterial;
        ballRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ballRenderer.receiveShadows = false;
        dot = ball.transform;
    }

    private void OnEnable()
    {
        Application.onBeforeRender += Draw;
        // The toolkit's own line fades out when it has no target; this ray replaces it.
        foreach (CurveVisualController visual in GetComponentsInChildren<CurveVisualController>(true))
        {
            visual.enabled = false;
            if (visual.TryGetComponent(out LineRenderer old)) old.enabled = false;
        }
        Draw();
    }

    private void OnDisable() => Application.onBeforeRender -= Draw;

    private void OnDestroy()
    {
        if (lineMaterial) Destroy(lineMaterial);
        if (dotMaterial) Destroy(dotMaterial);
    }

    private void Draw()
    {
        if (!interactor || !line) return;
        var node = interactor.handedness == InteractorHandedness.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand;
        // Hidden without a controller, and while holding something: then the tool matters, not the ray.
        bool visible = interactor.isActiveAndEnabled && !interactor.hasSelection &&
                       UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node).isValid;
        if (line.enabled != visible) line.enabled = visible;
        if (!visible)
        {
            if (dot.gameObject.activeSelf) dot.gameObject.SetActive(false);
            return;
        }

        ICurveInteractionDataProvider curve = interactor;
        Transform origin = curve.curveOrigin ? curve.curveOrigin : transform;
        Vector3 start = origin.position, direction = origin.forward;
        EndPointType hit = curve.TryGetCurveEndPoint(out Vector3 end);
        bool usable = hit == EndPointType.UI || hit == EndPointType.ValidCastHit || hit == EndPointType.AttachPoint;
        bool touches = usable || hit == EndPointType.EmptyCastHit;
        if (!usable)
        {
            // Nothing to press there: still stop at the patient, the table or the wall.
            touches = Physics.Raycast(start, direction, out RaycastHit solid, Reach, ~0, QueryTriggerInteraction.Ignore);
            end = touches ? solid.point : start + direction * FreeLength;
        }

        Color color = usable ? BlueActive : Blue;
        line.SetPosition(0, start);
        line.SetPosition(1, end);
        line.startColor = new Color(color.r, color.g, color.b, 0.95f);
        line.endColor = new Color(color.r, color.g, color.b, touches ? 0.85f : 0f);

        if (dot.gameObject.activeSelf != touches) dot.gameObject.SetActive(touches);
        if (!touches) return;
        dotMaterial.color = color;
        dot.position = end;
        // Same apparent size near and far.
        float size = Mathf.Clamp(Vector3.Distance(start, end) * 0.011f, 0.007f, 0.05f) * (usable ? 1.4f : 1f);
        Vector3 parent = transform.lossyScale;
        dot.localScale = new Vector3(size / parent.x, size / parent.y, size / parent.z);
    }
}
