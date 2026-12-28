using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Visual-only hover cue for grabbable instruments. While a controller ray or
/// hand hovers the instrument, its base colour brightens slightly (eased,
/// ~150 ms); it settles back when hover ends. It listens to the existing
/// interactable's hover events and changes nothing about grabbing, colliders,
/// placement thresholds or examination logging. Uses MaterialPropertyBlocks,
/// so shared materials are never modified, and clears them when disabled.
/// </summary>
[DisallowMultipleComponent]
public sealed class ITQANGrabHighlight : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private const float HoverBoost = 0.16f;
    private const float Seconds = 0.15f;

    private XRBaseInteractable interactable;
    private readonly List<(Renderer renderer, int index, Color baseColor)> targets =
        new List<(Renderer, int, Color)>();
    private MaterialPropertyBlock block;
    private float current, goal;

    public static void AttachTo(Transform root)
    {
        if (root == null) return;
        foreach (XRBaseInteractable found in root.GetComponentsInChildren<XRBaseInteractable>(true))
            if (found.GetComponent<ITQANGrabHighlight>() == null)
                found.gameObject.AddComponent<ITQANGrabHighlight>();
    }

    private void Awake()
    {
        interactable = GetComponent<XRBaseInteractable>();
        block = new MaterialPropertyBlock();
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is ParticleSystemRenderer || renderer is LineRenderer || renderer is TrailRenderer) continue;
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && materials[i].HasProperty(BaseColorId))
                    targets.Add((renderer, i, materials[i].GetColor(BaseColorId)));
        }
    }

    private void OnEnable()
    {
        if (interactable == null) return;
        interactable.hoverEntered.AddListener(OnHoverChanged);
        interactable.hoverExited.AddListener(OnHoverChanged);
    }

    private void OnDisable()
    {
        if (interactable != null)
        {
            interactable.hoverEntered.RemoveListener(OnHoverChanged);
            interactable.hoverExited.RemoveListener(OnHoverChanged);
        }
        current = goal = 0f;
        Apply(0f, clear: true);
    }

    private void OnHoverChanged(BaseInteractionEventArgs _)
    {
        // Brighten while hovered but not yet held; a held instrument needs no cue.
        goal = interactable.isHovered && !interactable.isSelected ? 1f : 0f;
        enabled = true;
    }

    private void Update()
    {
        if (interactable != null && interactable.isSelected) goal = 0f;
        if (Mathf.Approximately(current, goal)) return;
        current = ITQANFeedback.ReducedMotion
            ? goal
            : Mathf.MoveTowards(current, goal, Time.unscaledDeltaTime / Seconds);
        Apply(current, clear: current <= 0f);
    }

    private void Apply(float amount, bool clear)
    {
        foreach (var (renderer, index, baseColor) in targets)
        {
            if (renderer == null) continue;
            if (clear)
            {
                renderer.SetPropertyBlock(null, index);
                continue;
            }
            renderer.GetPropertyBlock(block, index);
            Color lifted = Color.Lerp(baseColor, Color.white, HoverBoost * amount);
            lifted.a = baseColor.a;
            block.SetColor(BaseColorId, lifted);
            renderer.SetPropertyBlock(block, index);
        }
    }
}
