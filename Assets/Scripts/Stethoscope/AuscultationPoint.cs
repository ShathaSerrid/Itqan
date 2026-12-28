using UnityEngine;

/// Put on a small trigger sphere on the patient's chest/back (e.g. Aortic, Pulmonic, Tricuspid, Mitral).
[RequireComponent(typeof(Collider))]
public class AuscultationPoint : MonoBehaviour
{
    public string pointName = "Mitral";
    [Tooltip("Points with the same group complete together, e.g. Heart or PosteriorChest.")]
    public string group = "Heart";
    public AudioClip sound;

    void Reset() { GetComponent<Collider>().isTrigger = true; }

    void Start()
    {
        GetComponent<Collider>().isTrigger = true;
        if (AuscultationManager.Instance != null) AuscultationManager.Instance.Register(this);
        else Debug.LogWarning("[Auscultation] No AuscultationManager in the scene");
    }

    void OnTriggerEnter(Collider other)
    {
        var head = other.GetComponent<StethoscopeHead>();
        if (head != null) head.Enter(this);
    }

    void OnTriggerExit(Collider other)
    {
        var head = other.GetComponent<StethoscopeHead>();
        if (head != null) head.Exit(this);
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        Gizmos.color = group == "Heart" ? new Color(1, 0, 0, 0.5f) : new Color(0, 0.6f, 1, 0.5f);
        Gizmos.DrawSphere(transform.position, 0.015f);
    }
#endif
}
