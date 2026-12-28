using UnityEngine;

/// <summary>
/// Extends the bedside table by one labelled slot, so the blood pressure cuff
/// rests beside the stethoscope, oximeter and thermometer instead of in the air.
/// </summary>
public static class OSCETableExtension
{
    private const string ObjectName = "Bedside Table Extension";
    private const float SlabThickness = 0.03f, LegWidth = 0.03f;
    private static readonly Color TableColor = new Color(0.93f, 0.92f, 0.90f);

    /// <summary>Returns the point on the table surface at the centre of the new slot.</summary>
    public static Vector3 AddSlot(OSCEToolSlots slots, string label, float floorY, Vector3 patientPosition)
    {
        // Extend the end of the table that is farther from the patient.
        Vector3 farEnd = slots.SlotCenter(slots.Count), nearEnd = slots.SlotCenter(-1);
        bool positive = (farEnd - patientPosition).sqrMagnitude >= (nearEnd - patientPosition).sqrMagnitude;
        Vector3 center = positive ? farEnd : nearEnd;

        GameObject existing = GameObject.Find(ObjectName);
        if (existing != null) return center;

        Transform source = slots.transform;
        var root = new GameObject(ObjectName);
        root.transform.SetPositionAndRotation(center, source.rotation); // local x along the table, y across, z down

        float length = slots.Pitch + 0.04f, width = slots.Depth + 0.06f;
        const float topInset = 0.004f; // labels sit 3 mm above the table top
        AddBox(root.transform, "Top", new Vector3(0f, 0f, topInset + SlabThickness * 0.5f),
            new Vector3(length, width, SlabThickness));

        float legTop = topInset + SlabThickness;
        float legLength = center.y - floorY - legTop;
        if (legLength > 0.05f)
        {
            float outer = (positive ? 1f : -1f) * (length - LegWidth) * 0.5f;
            foreach (float side in new[] { -1f, 1f })
                AddBox(root.transform, "Leg", new Vector3(outer, side * (width - LegWidth) * 0.5f, legTop + legLength * 0.5f),
                    new Vector3(LegWidth, LegWidth, legLength));
        }

        var slotObject = new GameObject("Tool Slot");
        slotObject.SetActive(false); // configure before it draws itself
        slotObject.transform.SetParent(root.transform, false);
        slotObject.AddComponent<OSCEToolSlots>().ConfigureLabels(slots, label);
        slotObject.SetActive(true);
        return center;
    }

    private static void AddBox(Transform parent, string name, Vector3 localPosition, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        Object.Destroy(box.GetComponent<Collider>()); // never block the controller ray to a tool
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPosition;
        box.transform.localScale = size;
        box.GetComponent<Renderer>().material.color = TableColor;
    }
}
