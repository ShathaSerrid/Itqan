using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// One per scene. Plays the sound "in the student's ears" and tracks which points were listened to.
[RequireComponent(typeof(AudioSource))]
public class AuscultationManager : MonoBehaviour
{
    public static AuscultationManager Instance { get; private set; }

    [Tooltip("How long the stethoscope must stay on a point before it counts as examined.")]
    public float minListenSeconds = 2f;

    public UnityEvent<string> onPointCompleted;   // e.g. "Mitral"
    public UnityEvent<string> onGroupCompleted;   // e.g. "Heart" when all 4 valves are done

    AudioSource src;
    AuscultationPoint current;
    float listenTime;
    readonly List<AuscultationPoint> all = new List<AuscultationPoint>();
    readonly HashSet<AuscultationPoint> done = new HashSet<AuscultationPoint>();

    void Awake()
    {
        Instance = this;
        src = GetComponent<AudioSource>();
        src.loop = true;
        src.playOnAwake = false;
        src.spatialBlend = 0f; // 2D: sounds like it's in the earpieces
    }

    public void Register(AuscultationPoint p) { if (!all.Contains(p)) all.Add(p); }

    public void StartListening(AuscultationPoint p)
    {
        if (current == p) return;
        current = p;
        listenTime = 0f;
        src.clip = p.sound;
        if (p.sound != null) src.Play();
    }

    public void StopListening(AuscultationPoint p)
    {
        if (current != p) return;
        current = null;
        src.Stop();
    }

    void Update()
    {
        if (current == null || done.Contains(current)) return;
        listenTime += Time.deltaTime;
        if (listenTime < minListenSeconds) return;

        done.Add(current);
        Debug.Log($"[Auscultation] {current.group} - {current.pointName} examined");
        onPointCompleted?.Invoke(current.pointName);

        string g = current.group;
        if (all.FindAll(x => x.group == g).TrueForAll(done.Contains))
        {
            Debug.Log($"[Auscultation] All {g} points done");
            onGroupCompleted?.Invoke(g);
        }
    }

    public bool IsDone(string pointName) => System.Linq.Enumerable.Any(done, x => x.pointName == pointName);
    public void ResetAll() => done.Clear();
}
