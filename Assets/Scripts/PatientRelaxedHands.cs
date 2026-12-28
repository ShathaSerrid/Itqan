using UnityEngine;

/// <summary>
/// DISABLED. This rewrote the whole humanoid pose every frame, which twisted the
/// patient's head and is the likely cause of an editor crash. It now does nothing;
/// relaxed fingers will be done with an animation layer instead.
/// The component can be removed from the patient.
/// </summary>
[DisallowMultipleComponent]
public sealed class PatientRelaxedHands : MonoBehaviour
{
    [SerializeField] private Animator rig;
    [SerializeField, Range(0f, 1f)] private float weight;
    [SerializeField, Range(0f, 0.2f)] private float liveliness;

    private void OnEnable() => enabled = false;
}
