using UnityEngine;
using System.Linq;
using Convai.Domain.Models;
using Convai.Runtime.Components;
using Convai.Modules.LipSync;
public sealed class PatientConversationPanel : MonoBehaviour
{
  
        public bool showConversationUI = false;

        [Tooltip("Developer-only Convai overlay (Connect, microphone, send-text, conversation log). " +
                 "Keep OFF for student sessions. Speech, lip sync and transcript logging keep running either way.")]
        [SerializeField] private bool showDebugControls = false;

        public void ShowConversationUI()
        {
            showConversationUI = true;
        }

       
        public ConvaiCharacter character;
 public ConvaiPlayer player;
 public ConvaiPushToTalkController microphone;
 public ConvaiLipSyncComponent lipSync;
 string message="Hello. Please introduce yourself in one sentence.";
 string feedback="Press Connect, then wait for Ready.";
 bool heardSpeech; bool sawLipSync;
 string studentText="Your words will appear here.";
 string patientText="The patient response will appear here.";
 float nextTranscriptRead; Vector2 transcriptScroll; GUIStyle transcriptStyle;
 void ReadTranscript(){if(Time.unscaledTime<nextTranscriptRead)return;nextTranscriptRead=Time.unscaledTime+.1f;var manager=ConvaiManager.ActiveManager;if(!manager||!manager.TryGetTranscripts(out var transcripts))return;var turns=transcripts.CurrentTimeline.Turns;var student=turns.LastOrDefault(t=>t.Speaker?.Type==TranscriptSpeakerType.Player&&!string.IsNullOrWhiteSpace(t.DisplayText));var patient=turns.LastOrDefault(t=>t.Speaker?.Type==TranscriptSpeakerType.Character&&!string.IsNullOrWhiteSpace(t.DisplayText));if(student!=null)studentText=student.DisplayText;if(patient!=null)patientText=patient.DisplayText;}
 void Update(){ReadTranscript();if(character&&character.IsSpeaking&&!heardSpeech){heardSpeech=true;Debug.Log("PATIENT_REMOTE_SPEECH_RECEIVED");System.IO.File.AppendAllText(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath,"ConvaiPatientVerification.txt"),System.DateTime.UtcNow.ToString("o")+" Remote patient speech received.\\n");}if(lipSync&&lipSync.IsTalking&&!sawLipSync){sawLipSync=true;Debug.Log("PATIENT_LIPSYNC_STREAM_RECEIVED");System.IO.File.AppendAllText(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath,"ConvaiPatientVerification.txt"),System.DateTime.UtcNow.ToString("o")+" Lip sync stream received.\\n");}}
 void OnGUI()
 {
  if(!showDebugControls)return;
  GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,Vector3.one*(Screen.width/1200f));
  GUILayout.BeginArea(new Rect(15,15,350,230),GUI.skin.box);
  GUILayout.Label("CONVAI PATIENT - 4K AVATAR");
  GUILayout.Label(character?"Connection: "+character.SessionState+" | Ready: "+character.IsCharacterReady:"Character unavailable");
  if(GUILayout.Button(character&&character.IsSessionConnected?"Disconnect":"Connect"))character.ToggleSpeech();
  GUI.enabled=character&&character.CanAcceptPlayerInput;
  if(GUILayout.Button(microphone&&microphone.IsPressed?"Stop microphone and send":"Start microphone")) {if(microphone) {if(!microphone.SetPressed(!microphone.IsPressed))feedback=microphone.BlockedReason;}}
  message=GUILayout.TextField(message);
  if(GUILayout.Button("Send text (test voice and lip sync)")){if(player.TrySendTextMessage(message,out var reason))feedback="Sent. Waiting for patient response.";else feedback=reason;}
  GUI.enabled=true;
  GUILayout.Label(feedback);
  GUILayout.Label("Speech received: "+heardSpeech+" | Lip sync received: "+sawLipSync);
  GUILayout.EndArea();
  if(transcriptStyle==null)transcriptStyle=new GUIStyle(GUI.skin.label){fontSize=18,wordWrap=true,richText=true};
  float uiScale=Screen.width/1200f;
  GUILayout.BeginArea(new Rect(80,Screen.height/uiScale-205,1040,190),GUI.skin.box);
  GUILayout.Label("CONVERSATION",transcriptStyle);
  transcriptScroll=GUILayout.BeginScrollView(transcriptScroll,GUILayout.Height(145));
  GUILayout.Label("<color=#9FE3B0>You:</color> "+Escape(studentText),transcriptStyle);
  GUILayout.Space(8);
  GUILayout.Label("<color=#9FD7FF>Patient:</color> "+Escape(patientText),transcriptStyle);
  GUILayout.EndScrollView();GUILayout.EndArea();
 }
 static string Escape(string text)=>text.Replace("<","‹").Replace(">","›");
 void OnDisable(){if(microphone&&microphone.IsPressed)microphone.Release();}
}


