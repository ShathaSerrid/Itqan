using System;
using UnityEngine;

/// <summary>
/// VISUAL-ONLY skin for the blood-pressure cuff that OSCEPhysicalExaminationController
/// generates at runtime ("ITQAN Blood Pressure Cuff", a scaled cube).
///
/// It never adds, removes or reconfigures colliders, rigidbodies, interactables,
/// examination logging, timing or scoring, and it never moves the functional cube.
///   * Hides only the placeholder cube's MeshRenderer.
///   * Shows a realistic cuff model that follows the cube. The model is a separate
///     scene object (not a child) because the cube is non-uniformly scaled, which
///     would skew any rotated child.
///   * While the held cube is within <see cref="fitDistance"/> of the controller's
///     measurement point, the model settles around the patient's left upper arm so
///     correct placement is obvious. Grab, completion and scoring are unchanged.
///   * Gives the controller's BP readout text a uniform scale so it is not squashed.
///
/// Integration note for Codex: once CreateBloodPressureCuff() instantiates the
/// visual prefab itself, this adapter can be removed from the scene.
/// </summary>
[DisallowMultipleComponent]
public sealed class ITQANInstrumentVisualAdapter : MonoBehaviour
{
    private const string ReadoutChildName = "Blood Pressure Readout";

    [Header("Blood-pressure cuff")]
    [Tooltip("Visual-only prefab (no colliders): Assets/ITQAN_Visuals/Prefabs/ITQAN_BP_Cuff_Visual.prefab")]
    [SerializeField] private GameObject bloodPressureCuffVisual;
    [Tooltip("Uniform world scale of the controller's BP readout text.")]
    [SerializeField, Min(0.005f)] private float readoutWorldScale = 0.045f;
    [Tooltip("Readout offset in metres in the cuff's frame (-Z faces the student when the cuff is handed over).")]
    [SerializeField] private Vector3 readoutWorldOffset = new Vector3(0f, 0.115f, -0.09f);

    [Header("Visual fit around the upper arm")]
    [SerializeField] private bool fitToArmWhenPlaced = true;
    [Tooltip("Matches OSCEPhysicalExaminationController.BloodPressurePlacementRadius (0.12 m).")]
    [SerializeField, Min(0.01f)] private float fitDistance = 0.12f;
    [Tooltip("Must match the controller's measurement point: Lerp(LeftUpperArm, LeftLowerArm, 0.38).")]
    [SerializeField, Range(0f, 1f)] private float measurementPointAlongArm = 0.38f;
    [Tooltip("Where the cuff model settles, as a fraction from shoulder to elbow (mid upper arm).")]
    [SerializeField, Range(0f, 1f)] private float fittedPointAlongArm = 0.45f;
    [Tooltip("Offset of the settled cuff in the upper-arm bone's local space (metres). The CC4 upper-arm bone runs behind the arm's visual centre; +Z ~3 cm centres the cuff on the 4K patient's arm (tuned visually).")]
    [SerializeField] private Vector3 fittedOffsetInUpperArmSpace = new Vector3(0.004f, 0f, 0.03f);
    [SerializeField, Min(1f)] private float settleSpeed = 14f;

    private OSCEPhysicalExaminationController controller;
    private Transform cuff;
    private Transform visual;
    private Transform upperArm;
    private Transform lowerArm;
    private bool fitted;
    private float nextSearchTime;

    /// <summary>True while the visual is settled on the arm (for UI/feedback styling only).</summary>
    public bool CuffVisuallyFitted => fitted;

    private void LateUpdate()
    {
        if (bloodPressureCuffVisual == null)
            return;

        if (cuff == null)
        {
            if (visual != null)
                Destroy(visual.gameObject);
            visual = null;
            if (Time.unscaledTime < nextSearchTime)
                return;
            nextSearchTime = Time.unscaledTime + 0.5f;
            if (controller == null)
                controller = FindFirstObjectByType<OSCEPhysicalExaminationController>(FindObjectsInactive.Include);
            if (controller == null || controller.BloodPressureEquipment == null)
                return;
            Skin(controller.BloodPressureEquipment);
            if (cuff == null || visual == null)
                return;
        }

        bool show = cuff.gameObject.activeInHierarchy;
        if (visual.gameObject.activeSelf != show)
            visual.gameObject.SetActive(show);
        if (!show)
        {
            fitted = false;
            return;
        }

        Vector3 position = cuff.position;
        Quaternion rotation = cuff.rotation;
        fitted = false;
        if (fitToArmWhenPlaced && ResolveArm())
        {
            Vector3 measurePoint = Vector3.Lerp(upperArm.position, lowerArm.position, measurementPointAlongArm);
            if (Vector3.Distance(cuff.position, measurePoint) <= fitDistance)
            {
                Vector3 armUp = (upperArm.position - lowerArm.position).normalized;
                // Keep the student's chosen rotation around the arm so the gauge faces them.
                Vector3 facing = Vector3.ProjectOnPlane(cuff.forward, armUp);
                if (facing.sqrMagnitude < 1e-4f)
                    facing = Vector3.ProjectOnPlane(cuff.up, armUp);
                position = Vector3.Lerp(upperArm.position, lowerArm.position, fittedPointAlongArm) +
                           upperArm.TransformVector(fittedOffsetInUpperArmSpace);
                rotation = Quaternion.LookRotation(facing.normalized, armUp);
                fitted = true;
            }
        }

        float t = 1f - Mathf.Exp(-settleSpeed * Time.deltaTime);
        visual.SetPositionAndRotation(
            Vector3.Lerp(visual.position, position, t),
            Quaternion.Slerp(visual.rotation, rotation, t));
    }

    private void Skin(Transform target)
    {
        Vector3 s = target.localScale;
        if (Mathf.Abs(s.x) < 1e-5f || Mathf.Abs(s.y) < 1e-5f || Mathf.Abs(s.z) < 1e-5f)
            return;

        GameObject instance = Instantiate(bloodPressureCuffVisual, target.position, target.rotation);
        instance.name = "ITQAN BP Cuff Visual";
        // Defensive: the visual must never add grab or physics volumes.
        foreach (Collider c in instance.GetComponentsInChildren<Collider>(true))
            Destroy(c);
        visual = instance.transform;

        // Hide only the placeholder cube's renderer; keep the GameObject, collider,
        // rigidbody and interactables exactly as the controller created them.
        MeshRenderer placeholder = target.GetComponent<MeshRenderer>();
        if (placeholder != null)
            placeholder.enabled = false;

        Transform readout = target.Find(ReadoutChildName);
        if (readout != null)
        {
            readout.localPosition = Divide(readoutWorldOffset, s);
            readout.localScale = Divide(Vector3.one * readoutWorldScale, s);
        }

        cuff = target;
    }

    private bool ResolveArm()
    {
        if (upperArm != null && lowerArm != null)
            return true;
        foreach (Animator candidate in FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (candidate == null || !candidate.isHuman)
                continue;
            for (Transform t = candidate.transform; t != null; t = t.parent)
            {
                if (t.name.IndexOf("patient", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                upperArm = candidate.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                lowerArm = candidate.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                return upperArm != null && lowerArm != null;
            }
        }
        return false;
    }

    private void OnDestroy()
    {
        if (visual != null)
            Destroy(visual.gameObject);
    }

    private static Vector3 Divide(Vector3 a, Vector3 b) =>
        new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);
}
