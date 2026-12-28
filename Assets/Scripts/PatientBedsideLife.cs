using UnityEngine;
using Convai.Runtime.Components;

// Small respiratory movement only. Convai owns facial expression, gaze and speech.
[DefaultExecutionOrder(19300)]
[DisallowMultipleComponent]
public sealed class PatientBedsideLife : MonoBehaviour
{
    public Animator rig;
    public ConvaiCharacter character;
    [Range(0f, 1f)] public float breathingDegrees = .38f;
    [HideInInspector] public Transform[] originalBones;
    [HideInInspector] public Vector3[] originalPositions;
    [HideInInspector] public Quaternion[] originalRotations;
    Transform chest;
    Quaternion chestRest;
    void OnEnable()
    {
        if (!rig) rig=GetComponent<Animator>();
        if (rig && rig.isHuman) { chest=rig.GetBoneTransform(HumanBodyBones.Chest); if(chest)chestRest=chest.localRotation; }
    }
    void LateUpdate()
    {
        if(!chest)return;
        float breath=Mathf.Sin(Time.time*1.45f)*breathingDegrees;
        chest.localRotation=chestRest*Quaternion.Euler(breath,0f,0f);
    }
    void OnDisable(){if(chest)chest.localRotation=chestRest;}
}
