using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ITQAN motion system. One easing family, a small set of durations and
/// interruptible tweens keyed by the object they animate, so a new animation
/// on the same element always replaces the previous one (no stacking, no
/// duplicate callbacks). Motion is cosmetic only: state changes happen
/// immediately and animations never delay functional actions or timers.
/// Reduced motion (ITQANFeedback.ReducedMotion) snaps every tween to its end.
/// </summary>
public partial class ITQANWelcomeUI
{
    // Durations (seconds), tuned in desktop Play mode against Meta's guidance:
    // short, eased, small travel, nothing large in the periphery.
    private const float MotionLogo = 0.8f;
    private const float MotionScreen = 0.3f;
    private const float MotionMenu = 0.24f;
    private const float MotionFeedback = 0.36f;
    private const float MotionSubtitle = 0.18f;
    private const float MotionScore = 0.85f;
    private const float MotionStagger = 0.06f;
    private const float ScreenTravel = 22f;   // canvas units (~3.5 cm at consultation width)

    private readonly Dictionary<int, Coroutine> activeTweens = new Dictionary<int, Coroutine>();
    private readonly Dictionary<int, Vector2> restPositions = new Dictionary<int, Vector2>();

    private static float EaseOut(float x) => 1f - Mathf.Pow(1f - Mathf.Clamp01(x), 3f);

    private static float EaseInOut(float x)
    {
        x = Mathf.Clamp01(x);
        return x < 0.5f ? 4f * x * x * x : 1f - Mathf.Pow(-2f * x + 2f, 3f) * 0.5f;
    }

    /// <summary>Gentle overshoot used only for small completion marks.</summary>
    private static float EaseOutBack(float x)
    {
        x = Mathf.Clamp01(x);
        const float c1 = 1.2f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    private bool MotionAvailable => Application.isPlaying && isActiveAndEnabled && !ITQANFeedback.ReducedMotion;

    /// <summary>
    /// Runs step(0..1, eased) over duration. A tween with the same key is
    /// stopped first. done runs exactly once, when the tween completes.
    /// </summary>
    private Coroutine Tween(UnityEngine.Object key, float duration, Action<float> step,
        Func<float, float> ease = null, float delay = 0f, Action done = null)
    {
        int id = key != null ? key.GetInstanceID() : 0;
        if (id != 0 && activeTweens.TryGetValue(id, out Coroutine running) && running != null)
            StopCoroutine(running);

        if (!MotionAvailable || duration <= 0f)
        {
            step(1f);
            done?.Invoke();
            if (id != 0) activeTweens.Remove(id);
            return null;
        }
        Coroutine routine = StartCoroutine(TweenRoutine(id, duration, delay, ease ?? EaseOut, step, done));
        if (id != 0) activeTweens[id] = routine;
        return routine;
    }

    /// <summary>Backwards-compatible helper used by existing screens.</summary>
    private Coroutine RunTween(float duration, Action<float> step) => Tween(null, duration, step);

    private IEnumerator TweenRoutine(int id, float duration, float delay, Func<float, float> ease,
        Action<float> step, Action done)
    {
        step(0f);
        if (delay > 0f)
        {
            float wait = 0f;
            while (wait < delay)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
        }
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            step(ease(t / duration));
            yield return null;
        }
        step(1f);
        if (id != 0) activeTweens.Remove(id);
        done?.Invoke();
    }

    private Vector2 RestPosition(RectTransform rect)
    {
        int id = rect.GetInstanceID();
        if (!restPositions.TryGetValue(id, out Vector2 rest))
        {
            rest = rect.anchoredPosition;
            restPositions[id] = rest;
        }
        return rest;
    }

    private static CanvasGroup GroupOf(GameObject target)
    {
        CanvasGroup group = target.GetComponent<CanvasGroup>();
        return group != null ? group : target.AddComponent<CanvasGroup>();
    }

    /// <summary>Screen entrance: fade with a small settle. direction -1/0/+1 slides from left/none/right.</summary>
    private void PlayPageIn(GameObject page) => PlayPageIn(page, 0);

    private void PlayPageIn(GameObject page, int direction, float duration = MotionScreen)
    {
        if (page == null) return;
        CanvasGroup fade = GroupOf(page);
        RectTransform rect = page.transform as RectTransform;
        Vector2 rest = rect != null ? RestPosition(rect) : Vector2.zero;
        Tween(page, duration, k =>
        {
            if (fade == null) return;
            fade.alpha = k;
            page.transform.localScale = Vector3.one * Mathf.Lerp(direction == 0 ? 0.975f : 1f, 1f, k);
            if (rect != null)
                rect.anchoredPosition = rest + new Vector2(direction * ScreenTravel * (1f - k), 0f);
        });
    }

    /// <summary>Staggered fade-and-rise for a small group of elements (briefing facts, dock rows).</summary>
    private void PlayStagger(IList<GameObject> items, float firstDelay = 0.08f)
    {
        for (int i = 0; i < items.Count; i++)
        {
            GameObject item = items[i];
            if (item == null) continue;
            CanvasGroup fade = GroupOf(item);
            RectTransform rect = item.transform as RectTransform;
            Vector2 rest = rect != null ? RestPosition(rect) : Vector2.zero;
            Tween(item, MotionScreen, k =>
            {
                if (fade == null) return;
                fade.alpha = k;
                if (rect != null) rect.anchoredPosition = rest + new Vector2(0f, -10f * (1f - k));
            }, EaseOut, firstDelay + i * MotionStagger);
        }
    }

    /// <summary>Small completion mark: scales in with a gentle overshoot.</summary>
    private void PlayPop(GameObject mark)
    {
        if (mark == null) return;
        Transform t = mark.transform;
        Tween(mark, MotionFeedback, k => { if (t != null) t.localScale = Vector3.one * Mathf.LerpUnclamped(0.55f, 1f, k); },
            EaseOutBack);
    }

    /// <summary>Fade a single text or group to make a state change read as a calm transition.</summary>
    private void PlayFadeIn(GameObject target, float duration = MotionMenu)
    {
        if (target == null) return;
        CanvasGroup fade = GroupOf(target);
        Tween(target, duration, k => { if (fade != null) fade.alpha = k; });
    }
}
