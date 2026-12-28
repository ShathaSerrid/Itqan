using Convai.Runtime.Components;
using Convai.Runtime.Room;
using ConvaiTranscriptsRef = Convai.Runtime.Facades.ConvaiTranscripts;
using TranscriptTimelineRef = Convai.Domain.Models.TranscriptTimeline;
using TranscriptTurnRef = Convai.Domain.Models.TranscriptTurn;
using TranscriptSpeakerTypeRef = Convai.Domain.Models.TranscriptSpeakerType;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Routes ordinary uGUI/XR clicks through the existing Convai push-to-talk controller.
/// Tap once to start speaking, tap again to send. The button is only enabled when the
/// patient can actually hear the student (room connected AND character ready), and a
/// discreet status line reports Connecting / Connected / Listening / Sending /
/// Processing / Patient speaking from Convai's own session and push-to-talk state.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class ConvaiMicrophoneButton : MonoBehaviour
{
    [SerializeField] private ConvaiPushToTalkController microphone;
    [SerializeField] private TMP_Text label;
    [SerializeField] private TMP_Text feedback;

    [Header("Status indicator")]
    [Tooltip("Optional. Created next to the button at runtime when empty.")]
    [SerializeField] private TMP_Text statusText;
    [Tooltip("Optional. Created next to the button at runtime when empty.")]
    [SerializeField] private Graphic statusDot;
    [SerializeField] private bool createStatusIndicator = true;

    [Header("Automatic send")]
    [Tooltip("Send the question automatically if the student forgets to tap again.")]
    [SerializeField] private bool autoSend = true;
    [Tooltip("Seconds without new words (after the student has spoken) before sending.")]
    [SerializeField, Min(1f)] private float silenceSeconds = 2.5f;
    [Tooltip("Seconds with no words at all before the open microphone is closed.")]
    [SerializeField, Min(3f)] private float noSpeechSeconds = 12f;
    [Tooltip("Longest a single question can stay open.")]
    [SerializeField, Min(5f)] private float maxListenSeconds = 45f;
    [Tooltip("Send at once when the same word repeats this many times in a row (speech-to-text loop).")]
    [SerializeField, Min(2)] private int repeatedWordLimit = 3;

    private static readonly Color ColorIdle = new Color32(0x9A, 0x85, 0x74, 0xFF);
    private static readonly Color ColorReady = new Color32(0x5E, 0x7D, 0x5A, 0xFF);
    private static readonly Color ColorListening = new Color32(0xA6, 0x4A, 0x35, 0xFF);
    private static readonly Color ColorBusy = new Color32(0xA8, 0x77, 0x2F, 0xFF);

    internal ConvaiPushToTalkController PushToTalk => microphone;
    internal event System.Action<System.DateTime> RecordingStarted;
    internal event System.Action RecordingSent;

    private Button button;
    private bool ownsCapture;
    private bool conversationClosed;
    private string lastStatus;

    public enum ConversationStatus
    {
        Unavailable, Connecting, Connected, Listening, Sending, Processing, PatientSpeaking, Closed
    }

    /// <summary>Current status as shown to the student (also useful for tests).</summary>
    public ConversationStatus Status { get; private set; } = ConversationStatus.Unavailable;

    private void Awake()
    {
        button = GetComponent<Button>();
        EnsureStatusIndicator();
    }

    private void OnEnable()
    {
        if (!button) button = GetComponent<Button>();
        button.onClick.AddListener(ToggleRecording);
        Refresh();
    }

    private void OnDisable()
    {
        button.onClick.RemoveListener(ToggleRecording);
        ReleaseOwnedCapture();
    }

    private void Update()
    {
        if (!HasOpenCapture()) ownsCapture = false;
        if (autoSend) UpdateAutoSend();
        Refresh();
    }

    // ------------------------------------------------------------ auto send

    private float listenStartedAt = -1f, lastTextChangeAt, nextTranscriptPoll;
    private string lastPlayerText = string.Empty;

    /// <summary>
    /// Tap-to-talk stays open until the student taps again. If they forget, the
    /// speech-to-text keeps listening to room noise and can loop on the last word.
    /// This closes the turn automatically after a pause, a repeated-word loop,
    /// a long silence or a maximum length.
    /// </summary>
    private void UpdateAutoSend()
    {
        bool capturing = ownsCapture && microphone && microphone.IsPressed &&
                         microphone.State == PttState.Capturing;
        if (!capturing)
        {
            listenStartedAt = -1f;
            return;
        }

        float now = Time.unscaledTime;
        if (listenStartedAt < 0f)
        {
            listenStartedAt = lastTextChangeAt = now;
            lastPlayerText = CurrentPlayerText();
            nextTranscriptPoll = now + 0.25f;
            return;
        }

        if (now >= nextTranscriptPoll)
        {
            nextTranscriptPoll = now + 0.25f;
            string text = CurrentPlayerText();
            if (text != lastPlayerText)
            {
                lastPlayerText = text;
                lastTextChangeAt = now;
                if (EndsWithRepeatedWord(text, repeatedWordLimit))
                {
                    AutoSend();
                    return;
                }
            }
        }

        bool spoke = !string.IsNullOrWhiteSpace(lastPlayerText);
        if ((spoke && now - lastTextChangeAt >= silenceSeconds) ||
            (!spoke && now - listenStartedAt >= noSpeechSeconds) ||
            now - listenStartedAt >= maxListenSeconds)
            AutoSend();
    }

    private void AutoSend()
    {
        listenStartedAt = -1f;
        if (conversationClosed || !HasOpenCapture()) return;
        if (microphone.SetPressed(false))
        {
            ownsCapture = false;
            RecordingSent?.Invoke();
            ShowFeedback("Sent automatically after a pause.");
        }
        Refresh();
    }

    /// <summary>The student's in-progress words for the current turn (empty when none).</summary>
    private static string CurrentPlayerText()
    {
        ConvaiManager manager = ConvaiManager.ActiveManager;
        if (manager == null || !manager.TryGetTranscripts(out ConvaiTranscriptsRef transcripts) || transcripts == null)
            return string.Empty;
        try
        {
            TranscriptTimelineRef timeline = transcripts.CurrentTimeline;
            if (timeline == null) return string.Empty;
            for (int i = timeline.ActiveTurns.Count - 1; i >= 0; i--)
            {
                TranscriptTurnRef turn = timeline.ActiveTurns[i];
                if (turn?.Speaker != null && turn.Speaker.Type == TranscriptSpeakerTypeRef.Player)
                    return turn.DisplayText ?? string.Empty;
            }
        }
        catch (System.Exception)
        {
            // Transcript engine not ready yet; the time limits still apply.
        }
        return string.Empty;
    }

    private static bool EndsWithRepeatedWord(string text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text) || limit < 2) return false;
        string[] words = text.ToLowerInvariant().Split(new[] { ' ', '\t', '\n', ',', '.', '!', '?', ';', ':' },
            System.StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < limit) return false;
        string last = words[words.Length - 1];
        for (int i = 2; i <= limit; i++)
            if (words[words.Length - i] != last) return false;
        return true;
    }

    /// <summary>
    /// Called when the station ends: the button stops accepting input permanently and any
    /// capture this button opened is abandoned (the conversation itself is stopped by
    /// OSCESimulationFlow, which also drops the capture without committing it).
    /// </summary>
    public void SetConversationClosed(bool closed)
    {
        conversationClosed = closed;
        if (closed) ownsCapture = false;
        Refresh();
    }

    /// <summary>
    /// If this button opened a capture that is still listening, send it now (used when
    /// the panel hosting the button is about to be hidden). Returns true when sent.
    /// </summary>
    public bool SendIfListening()
    {
        if (conversationClosed || !HasOpenCapture()) return false;
        bool sent = microphone.SetPressed(false);
        ownsCapture = false;
        Refresh();
        return sent;
    }

    // A complete trigger click starts capture; a second click stops it and commits the turn.
    // There is deliberately no keyboard polling here: ConvaiManager keeps its desktop binding.
    public void ToggleRecording()
    {
        if (conversationClosed || !isActiveAndEnabled || !microphone || !microphone.isActiveAndEnabled) return;

        bool start = !HasOpenCapture();
        if (start && !CanStartCapture(out string reason))
        {
            ShowFeedback(reason);
            Refresh();
            return;
        }

        System.DateTime actionStarted = System.DateTime.UtcNow;
        if (microphone.SetPressed(start))
        {
            ownsCapture = start;
            if (start) RecordingStarted?.Invoke(actionStarted);
            else RecordingSent?.Invoke();
            ShowFeedback(string.Empty);
        }
        else
        {
            string blocked = microphone.BlockedReason;
            ShowFeedback(blocked);
            Debug.LogWarning($"Convai microphone: {blocked}", this);
        }
        Refresh();
    }

    private bool CanStartCapture(out string reason)
    {
        ConvaiCharacter character = ResolveCharacter();
        if (character == null || !character.IsSessionConnected)
        {
            reason = "Connecting to the patient...";
            return false;
        }
        if (!character.CanAcceptPlayerInput)
        {
            reason = character.IsSpeaking ? "Please wait for the patient to finish." : "The patient is joining...";
            return false;
        }
        PttState state = microphone.State;
        if (state is PttState.Preparing or PttState.Draining or PttState.AwaitingCommit)
        {
            reason = "Sending your last question...";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private ConvaiCharacter ResolveCharacter()
    {
        ConvaiManager manager = ConvaiManager.ActiveManager;
        if (manager == null) return null;
        if (manager.AddressedCharacter != null) return manager.AddressedCharacter;
        return manager.Characters.Count > 0 ? manager.Characters[0] : null;
    }

    private bool HasOpenCapture()
    {
        if (!microphone) return false;
        PttState state = microphone.State;
        return microphone.IsPressed || state is PttState.Capturing or PttState.Preparing;
    }

    private void Refresh()
    {
        if (!button) return;

        Status = ComputeStatus(out bool interactable, out string labelText);
        button.interactable = interactable;
        if (label) label.text = labelText;
        UpdateStatusIndicator();
    }

    private ConversationStatus ComputeStatus(out bool interactable, out string labelText)
    {
        interactable = false;
        if (conversationClosed)
        {
            labelText = "Consultation ended";
            return ConversationStatus.Closed;
        }

        if (!microphone || !microphone.isActiveAndEnabled)
        {
            labelText = "Microphone unavailable";
            return ConversationStatus.Unavailable;
        }

        ConvaiCharacter character = ResolveCharacter();
        PttState ptt = microphone.State;

        // An open capture can always be closed, whatever else is happening.
        if (microphone.IsPressed || ptt == PttState.Capturing || ptt == PttState.Preparing)
        {
            // Keep the button enabled while capture is opening. The user can still
            // cancel/send during this transition, even before IsPressed turns true.
            interactable = true;
            labelText = ptt == PttState.Preparing ? "Opening microphone..." : "Tap to send";
            return ConversationStatus.Listening;
        }

        if (character == null || !character.IsSessionConnected)
        {
            labelText = "Connecting...";
            return ConversationStatus.Connecting;
        }

        if (ptt is PttState.Draining or PttState.AwaitingCommit)
        {
            labelText = "Sending...";
            return ConversationStatus.Sending;
        }

        // CanAcceptPlayerInput is Convai's readiness signal. IsSpeaking can briefly
        // remain true across remote audio teardown, so let readiness clear stale
        // speaking/processing states once Convai says the patient can hear input.
        if (character.CanAcceptPlayerInput)
        {
            interactable = true;
            labelText = "Tap to speak";
            return ConversationStatus.Connected;
        }

        if (ptt == PttState.AwaitingBotTurn)
        {
            labelText = "Patient is thinking...";
            return ConversationStatus.Processing;
        }

        if (character.IsSpeaking)
        {
            labelText = "Patient is speaking";
            return ConversationStatus.PatientSpeaking;
        }

        labelText = "Patient is joining...";
        return ConversationStatus.Connecting;
    }

    private void UpdateStatusIndicator()
    {
        string text;
        Color color;
        switch (Status)
        {
            case ConversationStatus.Connecting: text = "CONNECTING"; color = ColorBusy; break;
            case ConversationStatus.Connected: text = "CONNECTED"; color = ColorReady; break;
            case ConversationStatus.Listening: text = "LISTENING"; color = ColorListening; break;
            case ConversationStatus.Sending: text = "SENDING"; color = ColorBusy; break;
            case ConversationStatus.Processing: text = "PROCESSING"; color = ColorBusy; break;
            case ConversationStatus.PatientSpeaking: text = "PATIENT SPEAKING"; color = ColorReady; break;
            case ConversationStatus.Closed: text = "ENDED"; color = ColorIdle; break;
            default: text = "OFFLINE"; color = ColorIdle; break;
        }

        if (statusDot)
        {
            // Gentle pulse while listening so the student knows the mic is open.
            float alpha = Status == ConversationStatus.Listening
                ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3f))
                : 1f;
            color.a = alpha;
            statusDot.color = color;
        }

        if (statusText && text != lastStatus)
        {
            statusText.text = text;
            lastStatus = text;
        }
    }

    private void ShowFeedback(string message)
    {
        if (feedback) feedback.text = message ?? string.Empty;
    }

    private void EnsureStatusIndicator()
    {
        if (!createStatusIndicator || (statusText && statusDot)) return;

        RectTransform anchor = (RectTransform)transform;
        GameObject row = new GameObject("Conversation Status", typeof(RectTransform));
        row.layer = gameObject.layer;
        RectTransform rowRect = (RectTransform)row.transform;
        rowRect.SetParent(anchor.parent, false);
        rowRect.anchorMin = rowRect.anchorMax = anchor.anchorMin;
        rowRect.pivot = new Vector2(0f, 0.5f);
        rowRect.sizeDelta = new Vector2(150f, 30f);
        rowRect.anchoredPosition = anchor.anchoredPosition +
                                   new Vector2(anchor.rect.width * 0.5f + 16f, 0f);

        if (!statusDot)
        {
            GameObject dotObject = new GameObject("Status Dot", typeof(RectTransform), typeof(Image));
            dotObject.layer = gameObject.layer;
            RectTransform dotRect = (RectTransform)dotObject.transform;
            dotRect.SetParent(rowRect, false);
            dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
            dotRect.pivot = new Vector2(0f, 0.5f);
            dotRect.sizeDelta = new Vector2(12f, 12f);
            dotRect.anchoredPosition = Vector2.zero;
            Image dot = dotObject.GetComponent<Image>();
            dot.sprite = MakeCircleSprite();
            dot.raycastTarget = false;
            statusDot = dot;
        }

        if (!statusText)
        {
            GameObject textObject = new GameObject("Status Text", typeof(RectTransform));
            textObject.layer = gameObject.layer;
            RectTransform textRect = (RectTransform)textObject.transform;
            textRect.SetParent(rowRect, false);
            textRect.anchorMin = textRect.anchorMax = new Vector2(0f, 0.5f);
            textRect.pivot = new Vector2(0f, 0.5f);
            textRect.sizeDelta = new Vector2(150f, 28f);
            textRect.anchoredPosition = new Vector2(20f, 0f);
            TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
            if (label is TextMeshProUGUI labelTmp && labelTmp.font) text.font = labelTmp.font;
            text.fontSize = 16f;
            text.fontStyle = FontStyles.Bold;
            text.characterSpacing = 4f;
            text.color = new Color32(0x6B, 0x54, 0x44, 0xFF);
            text.alignment = TextAlignmentOptions.Left;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            statusText = text;
        }
    }

    private static Sprite MakeCircleSprite()
    {
        const int size = 32;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - size * 0.5f, dy = y + 0.5f - size * 0.5f;
            float a = Mathf.Clamp01(size * 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private void ReleaseOwnedCapture()
    {
        if (ownsCapture && microphone && microphone.IsPressed) microphone.Release();
        ownsCapture = false;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) ReleaseOwnedCapture();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) ReleaseOwnedCapture();
    }
}
