using System;
using Convai.Domain.DomainEvents.Session;
using Convai.Runtime.Components;
using Convai.Runtime.Room;
using Unity.XR.CoreUtils;
using UnityEngine;

// Scene-specific start action. The welcome screen owns the existing fade and teleport.
public sealed class OSCESimulationFlow : MonoBehaviour
{
    public GameObject patientRoot;
    public XROrigin xrOrigin;
    public ConvaiCharacter character;
    public ConvaiPlayer player;

    [Header("Connection")]
    [Tooltip("If the Convai session drops into an error during the consultation, retry this often (seconds).")]
    [Min(2f)]
    [SerializeField] private float reconnectRetrySeconds = 5f;
    [Tooltip("If the SDK connects to the room but never receives character-ready, restart the room after this many seconds.")]
    [Min(10f)]
    [SerializeField] private float connectingRecoverySeconds = 35f;
    [Tooltip("Maximum bounded restarts for a room that remains in Connecting after character-ready times out.")]
    [Range(0, 3)]
    [SerializeField] private int maxConnectingRecoveryAttempts = 2;

    private bool started;
    private bool ended;
    private bool conversationStopped;
    private float nextReconnectAttempt;
    private float connectingSince = -1f;
    private int connectingRecoveryAttempts;
    private bool connectingRecoveryInProgress;
    private bool connectingRecoveryExhaustedLogged;
    private bool playerPlacementCaptured;
    private Transform playerOriginalParent;
    private Vector3 playerOriginalLocalPosition;
    private Quaternion playerOriginalLocalRotation;
    private Vector3 playerOriginalLocalScale;
    private bool v3ConcernPending;
    private float v3ConcernAfter;

    internal void EnableV3PatientConcern()
    {
        v3ConcernPending = true;
        v3ConcernAfter = Time.unscaledTime + 15f;
    }

    /// <summary>True while the consultation is running and the patient may be spoken to.</summary>
    public bool ConversationOpen => started && !ended && !conversationStopped;

    /// <summary>True once the patient is connected and able to hear the student.</summary>
    internal bool PatientReady => ConversationOpen && character != null && character.IsSessionConnected &&
                                  (character.CanAcceptPlayerInput || character.IsSpeaking);
    internal System.Threading.Tasks.Task ConversationShutdown { get; private set; }

    public void BeginSimulation()
    {
        if (started || ended) return;
        started = true;
        if (patientRoot) patientRoot.SetActive(true);
        if (player && xrOrigin && xrOrigin.Camera)
        {
            if (!playerPlacementCaptured)
            {
                playerOriginalParent = player.transform.parent;
                playerOriginalLocalPosition = player.transform.localPosition;
                playerOriginalLocalRotation = player.transform.localRotation;
                playerOriginalLocalScale = player.transform.localScale;
                playerPlacementCaptured = true;
            }

            player.transform.SetParent(xrOrigin.Camera.transform, false);
            player.transform.localPosition = Vector3.zero;
            player.transform.localRotation = Quaternion.identity;
        }
        Debug.Log("OSCE_SIMULATION_STARTED: patient and conversation enabled in the current room.");
        if (!ITQANConvaiAccess.Configured)
        {
            Debug.LogWarning("OSCE: enter the Convai API key locally in Edit > Project Settings > Convai SDK before testing speech.");
            return;
        }

        ConnectPatient("station_start");
    }

    private void Update()
    {
        // Keep the consultation connected without any student-facing Connect button.
        if (!ConversationOpen || character == null || Time.unscaledTime < nextReconnectAttempt)
            return;

        SessionState state = character.SessionState;
        if (state == SessionState.Connected)
        {
            connectingSince = -1f;
            connectingRecoveryAttempts = 0;
            connectingRecoveryExhaustedLogged = false;
            PresentV3ConcernIfReady();
            return;
        }

        if (state == SessionState.Connecting)
        {
            if (connectingSince < 0f)
                connectingSince = Time.unscaledTime;

            if (IsConnectingRecoveryDue(
                    state, connectingSince, Time.unscaledTime,
                    connectingRecoverySeconds, connectingRecoveryInProgress,
                    connectingRecoveryAttempts, maxConnectingRecoveryAttempts))
            {
                RecoverStuckConnectingSession();
            }
            else if (!connectingRecoveryInProgress &&
                     connectingRecoveryAttempts >= maxConnectingRecoveryAttempts &&
                     !connectingRecoveryExhaustedLogged &&
                     Time.unscaledTime - connectingSince >= connectingRecoverySeconds)
            {
                connectingRecoveryExhaustedLogged = true;
                Debug.LogError(
                    "OSCE_CONVAI_CONNECTION_UNAVAILABLE: character-ready did not arrive after bounded recovery attempts. Check Convai character access/quota and try again.");
            }
            return;
        }

        connectingSince = -1f;
        if (connectingRecoveryInProgress)
            return;

        if (state is SessionState.Error or SessionState.Disconnected)
            ConnectPatient(state == SessionState.Error ? "error_retry" : "reconnect");
    }

    private void PresentV3ConcernIfReady()
    {
        if (!v3ConcernPending || Time.unscaledTime < v3ConcernAfter || character.IsSpeaking ||
            !character.CanAcceptPlayerInput) return;
        var microphone = FindFirstObjectByType<ConvaiMicrophoneButton>();
        if (microphone != null && microphone.Status != ConvaiMicrophoneButton.ConversationStatus.Connected)
            return;
        v3ConcernPending = false;
        string concern = OSCECaseProfile.Current.concern;
        if (!string.IsNullOrWhiteSpace(concern)) character.SendNarrativeSpeech(concern);
    }

    private static bool IsConnectingRecoveryDue(
        SessionState state, float startedAt, float now, float timeout,
        bool recoveryInProgress, int attempts, int maximumAttempts)
    {
        return state == SessionState.Connecting &&
               startedAt >= 0f &&
               !recoveryInProgress &&
               attempts < maximumAttempts &&
               now - startedAt >= Mathf.Max(10f, timeout);
    }

    private async void RecoverStuckConnectingSession()
    {
        if (connectingRecoveryInProgress || !ConversationOpen || character == null)
            return;

        connectingRecoveryInProgress = true;
        connectingRecoveryAttempts++;
        int attempt = connectingRecoveryAttempts;
        try
        {
            Debug.LogWarning(
                $"OSCE_CONVAI_READY_RECOVERY: restarting stalled Connecting session (attempt {attempt}/{maxConnectingRecoveryAttempts}).");
            await character.StopConversationAsync();
            if (!ConversationOpen || character == null)
                return;

            connectingSince = Time.unscaledTime;
            nextReconnectAttempt = Time.unscaledTime + reconnectRetrySeconds;
            character.StartConversationAsync();
        }
        catch (Exception exception)
        {
            connectingSince = Time.unscaledTime;
            Debug.LogWarning(
                $"OSCE_CONVAI_READY_RECOVERY_FAILED: attempt {attempt} could not restart the session ({exception.GetType().Name}).");
        }
        finally
        {
            connectingRecoveryInProgress = false;
        }
    }

    private void ConnectPatient(string reason)
    {
        if (character == null) return;
        nextReconnectAttempt = Time.unscaledTime + reconnectRetrySeconds;

        // StartConversationAsync is idempotent ("connects if not already connected").
        // ToggleSpeech is not: called on a live session it disconnects, and it is
        // ignored while a connection attempt is still in flight.
        if (character.SessionState == SessionState.Error)
            character.ResetAndRetryAsync();
        else if (character.SessionState == SessionState.Disconnected)
        {
            connectingSince = Time.unscaledTime;
            character.StartConversationAsync();
        }

        Debug.Log("OSCE_CONVAI_CONNECT_REQUESTED: " + reason + " (state " + character.SessionState + ").");
    }

    /// <summary>
    /// Ends the conversation at station completion while leaving the patient in the room.
    /// Any open microphone capture is muted and abandoned (never committed), the patient's
    /// voice is silenced, and the Convai session is closed so no reply arrives afterwards.
    /// Call this only after the session transcript snapshot has been taken.
    /// </summary>
    public void StopConversation()
    {
        if (conversationStopped) return;
        conversationStopped = true;
        connectingRecoveryInProgress = false;

        foreach (ConvaiMicrophoneButton button in FindObjectsByType<ConvaiMicrophoneButton>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            button.SetConversationClosed(true);

        ConvaiManager manager = ConvaiManager.ActiveManager;
        if (manager != null && manager.TryGetRoomAudioService(out IConvaiRoomAudioService audio) && audio != null)
            audio.SetMicMuted(true);

        if (character)
        {
            character.DisableRemoteAudio();
            if (character.SessionState is not (SessionState.Disconnected or SessionState.Error))
                ConversationShutdown = character.StopConversationAsync().AsTask();
        }

        Debug.Log("OSCE_CONVAI_CONVERSATION_STOPPED: microphone muted, patient audio silenced, session closing.");
    }

    /// <summary>
    /// Ends this scene's consultation without unloading the hospital room.
    /// Feedback/session data is owned elsewhere and is intentionally untouched.
    /// </summary>
    public void EndSimulation()
    {
        if (ended) return;
        StopConversation();
        ended = true;

        // BeginSimulation temporarily follows the headset with this helper.
        // Put it back under the patient so hiding the patient also removes all
        // remaining consultation input objects from the room.
        if (player && playerPlacementCaptured)
        {
            player.transform.SetParent(playerOriginalParent, false);
            player.transform.localPosition = playerOriginalLocalPosition;
            player.transform.localRotation = playerOriginalLocalRotation;
            player.transform.localScale = playerOriginalLocalScale;
        }

        if (patientRoot)
            patientRoot.SetActive(false);

        Debug.Log("OSCE_SIMULATION_ENDED: conversation stopped and patient hidden; hospital room remains loaded.");
    }
}
