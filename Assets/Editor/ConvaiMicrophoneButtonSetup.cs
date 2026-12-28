using System.Linq;
using Convai.Runtime.Components;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>Creates a scene override without editing the installed Convai transcript prefab.</summary>
public static class ConvaiMicrophoneButtonSetup
{
    [MenuItem("GameObject/Praxis/Add Convai Microphone Button", false, 10)]
    private static void Create()
    {
        var selected = Selection.activeGameObject;
        var canvas = selected ? selected.GetComponentInParent<Canvas>() : null;
        if (!canvas || EditorUtility.IsPersistent(canvas) || canvas.renderMode != RenderMode.WorldSpace)
        {
            Debug.LogError("Select the world-space transcript Canvas instance in the scene first.");
            return;
        }

        if (canvas.GetComponentInChildren<ConvaiMicrophoneButton>(true))
        {
            Debug.LogWarning("This Canvas already has a Convai microphone button.", canvas);
            return;
        }

        if (!canvas.TryGetComponent<TrackedDeviceGraphicRaycaster>(out _))
            Undo.AddComponent<TrackedDeviceGraphicRaycaster>(canvas.gameObject);

        // Use the visible panel's bounds; Convai's stock Canvas RectTransform has zero size.
        var parent = canvas.transform.Find("Panel") as RectTransform;
        if (!parent) parent = (RectTransform)canvas.transform;
        var go = new GameObject("Convai Microphone Button", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(ConvaiMicrophoneButton));
        Undo.RegisterCreatedObjectUndo(go, "Add Convai microphone button");
        go.layer = canvas.gameObject.layer;
        go.transform.SetParent(parent, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, -44f);
        rect.sizeDelta = new Vector2(300f, 64f);
        var image = go.GetComponent<Image>();
        image.color = new Color(0.08f, 0.28f, 0.4f, 1f);
        image.raycastTarget = true;
        go.GetComponent<Button>().targetGraphic = image;

        var label = CreateText("Label", rect, "Start microphone", 22);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(8f, 4f);
        label.rectTransform.offsetMax = new Vector2(-8f, -4f);

        var feedback = CreateText("Microphone Feedback", rect, string.Empty, 18);
        feedback.rectTransform.anchorMin = feedback.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        feedback.rectTransform.anchoredPosition = new Vector2(0f, -42f);
        feedback.rectTransform.sizeDelta = new Vector2(560f, 76f);

        // Assign only an unambiguous controller from this scene; never silently choose another patient.
        var controllers = Object.FindObjectsByType<ConvaiPushToTalkController>(
            FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(c => c.gameObject.scene == canvas.gameObject.scene).ToArray();
        var adapter = new SerializedObject(go.GetComponent<ConvaiMicrophoneButton>());
        adapter.FindProperty("microphone").objectReferenceValue = controllers.Length == 1 ? controllers[0] : null;
        adapter.FindProperty("label").objectReferenceValue = label;
        adapter.FindProperty("feedback").objectReferenceValue = feedback;
        adapter.ApplyModifiedProperties();
        Selection.activeGameObject = go;
        if (controllers.Length != 1)
            Debug.LogWarning("Assign the patient's existing ConvaiPushToTalkController to Microphone in the Inspector.", go);
    }

    private static TextMeshProUGUI CreateText(string name, Transform parent, string text, float fontSize)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var label = go.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
        label.richText = false;
        return label;
    }
}
