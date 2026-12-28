using UnityEngine;

/// <summary>A blue world-space ring marking the current examination target.</summary>
internal sealed class OSCEExaminationMarker
{
    private const int Segments = 32;
    private readonly LineRenderer ring;
    private readonly Material material;

    public OSCEExaminationMarker(Transform owner)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return;

        var target = new GameObject("Examination Target");
        target.transform.SetParent(owner, false);
        ring = target.AddComponent<LineRenderer>();
        material = new Material(shader);
        ring.sharedMaterial = material;
        ring.useWorldSpace = true;
        ring.loop = true;
        ring.positionCount = Segments;
        ring.enabled = false;
    }

    public void Show(Vector3 position, float radius, bool contact, bool completed = false)
    {
        if (ring == null)
            return;

        Camera camera = Camera.main;
        Vector3 facing = camera != null ? camera.transform.position - position : Vector3.forward;
        Quaternion rotation = facing.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(facing) : Quaternion.identity;
        for (int i = 0; i < Segments; i++)
        {
            float angle = i * 2f * Mathf.PI / Segments;
            Vector3 offset = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
            ring.SetPosition(i, position + rotation * offset);
        }

        ring.startWidth = ring.endWidth = contact ? 0.004f : 0.0025f;
        ring.startColor = ring.endColor = completed
            ? new Color32(0x52, 0xB7, 0x71, 0xFF)
            : contact
                ? new Color32(0x5C, 0xCF, 0xFF, 0xFF)
                : new Color32(0x19, 0x85, 0xFF, 0xFF);
        ring.enabled = true;
    }

    public void Hide()
    {
        if (ring != null) ring.enabled = false;
    }

    public void Dispose()
    {
        if (ring != null) Object.Destroy(ring.gameObject);
        if (material != null) Object.Destroy(material);
    }
}
