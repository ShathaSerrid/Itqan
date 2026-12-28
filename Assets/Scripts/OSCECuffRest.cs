using UnityEngine;

/// <summary>Desktop testing only: keeps a dropped cuff on the arm while it measures.</summary>
public sealed class OSCECuffRest : MonoBehaviour, IOSCEHoldInPlace
{
    public bool HoldInPlace { get; set; }
}
