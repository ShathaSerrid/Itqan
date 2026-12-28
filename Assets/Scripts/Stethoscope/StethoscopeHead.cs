using UnityEngine;

/// Put on the chest piece (diaphragm) of the stethoscope, on the object that has its small collider.
/// Hook OnGrabbed / OnReleased to the XR Grab Interactable's Select Entered / Select Exited events.
public class StethoscopeHead : MonoBehaviour
{
    [Tooltip("Only play sounds while the student is holding the stethoscope.")]
    public bool requireHeld = true;

    bool held;
    AuscultationPoint touching;

    AuscultationManager M => AuscultationManager.Instance;

    public void OnGrabbed()
    {
        held = true;
        if (touching != null && M != null) M.StartListening(touching);
    }

    public void OnReleased()
    {
        held = false;
        if (touching != null && M != null) M.StopListening(touching);
    }

    public void Enter(AuscultationPoint p)
    {
        touching = p;
        if ((!requireHeld || held) && M != null) M.StartListening(p);
    }

    public void Exit(AuscultationPoint p)
    {
        if (touching != p) return;
        touching = null;
        if (M != null) M.StopListening(p);
    }
}
