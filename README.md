<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.png">
    <img src="docs/logo.png" alt="Itqan" width="380">
  </picture>
</p>

<p align="center">
  <strong>A virtual patient for medical students, in VR.</strong><br>
  Talk to the patient, examine them with real tools, and get feedback on your consultation.
</p>

<p align="center">
  <a href="#how-it-works">How it works</a> ·
  <a href="#open-the-project">Open the project</a> ·
  <a href="https://itqanvr.com">itqanvr.com</a> ·
  <a href="https://www.instagram.com/itqan.vr">@itqan.vr</a>
</p>

![The virtual patient answering a student's questions](docs/patient.jpg)

Medical students are tested in an OSCE, a practical exam where they examine a patient while an examiner watches. Practice is hard to get. Itqan is an OSCE station on the Meta Quest 3 that students can use at any time.

Built by **Chada** (team leader), **Entessar**, **Hadeel**, **Jannah** and **Mariam** as their Computer Engineering capstone (CpE 495) at Kuwait University, supervised by Dr. Mehmet Karaata and Eng. Tareek Al-Melhem, 2026.

## In the station

| | |
|---|---|
| ![Examination menu](docs/examination.jpg)<br>**Examine.** Stethoscope, blood pressure, pulse, pulse oximeter, thermometer and 12-lead ECG | ![Clinical reasoning questions](docs/reasoning.jpg)<br>**Decide.** Answer the clinical reasoning questions |
| ![Results out of 100](docs/results.jpg)<br>**Learn.** A score out of 100, what went well and what to improve | **Two cases**<br>Michael Turner, 58, with chest discomfort.<br>Emma Collins, with breathlessness.<br><br>There is also a tutorial that teaches the controls. |

## How it works

```mermaid
flowchart LR
  S["Student<br>(Meta Quest 3)"] <-->|voice| P["Virtual patient<br>(Unity, Convai)"]
  S -->|tools and answers| R["Session record"]
  P -->|conversation| R
  R --> E["Evaluator server<br>(Node.js, Gemini)"]
  E -->|evidence| C["Score by fixed rules"]
  C --> F["Feedback in VR<br>and on the website"]
```

1. **Patient**: Convai listens to the student and answers in the patient's voice, with lip sync and facial expressions.
2. **Examination**: the app records which tools were used and where they were placed.
3. **Evaluation**: Gemini finds evidence for each criterion in the session. It doesn't give the score. Fixed rules calculate it from a rubric, so the same evidence always gets the same score.

| Area | Points |
|---|---|
| History | 25 |
| Physical examination | 15 |
| Diagnosis and reasoning | 15 |
| Red flags and safety | 15 |
| Communication | 30 |

## Open the project

You need Unity **6000.2.10f1** with Android Build Support, and about 10 GB of free space.

1. Press **Code**, then **Download ZIP**, and extract it. Or clone it:

   ```bash
   git clone https://github.com/ShathaSerrid/Itqan.git
   ```

2. In Unity Hub, choose **Add**, then **Add project from disk**, and select the folder.
3. Open the project. The first time takes a while, because Unity downloads the packages, including the Convai SDK.
4. Open `Assets/Scenes/ITQAN_Home.unity`.

You can now read the code and open the scenes, but the room and the patients will be missing. Their files are licensed, so they can't be shared here.

### Add the 3D models

| Missing | What to use |
|---|---|
| Hospital room | HQ Hospital Room, from the Unity Asset Store, in `Assets/HQ Hospital Room` |
| Patients | Your own Character Creator characters, or any humanoid character |
| Medical tools | Your own models of a stethoscope, pulse oximeter, thermometer and ECG cart |
| Talking animation | "Sitting Talking", from Mixamo. `PatientSeatedTalking.anim` is a still placeholder |

The stethoscope tube code is turned off without its model. If you have the Stethoscope asset that contains `SplineRope`, add `ITQAN_STETHOSCOPE` in **Project Settings > Player > Scripting Define Symbols**.

### Make the patient talk

1. Create an account and a character on [convai.com](https://convai.com). The case details are in `Assets/Resources/EvaluatorConfig`.
2. In Unity, add your key in **Edit > Project Settings > Convai SDK > Credentials**.
3. Put your character's ID on the patient in the scene.

### Run the evaluator

You need Node.js 20 or newer and a Gemini API key. In PowerShell:

```powershell
cd EvaluatorBackend
$env:GEMINI_API_KEY = "your key"
npm start
```

It runs at `http://127.0.0.1:8787`. More details are in [EvaluatorBackend/README.md](EvaluatorBackend/README.md).

Never commit your keys.

## Folders

| Folder | Contents |
|---|---|
| `Assets/Scenes`, `Assets/OSCE_Room_Patient*.unity` | Home, tutorial and the two cases |
| `Assets/Scripts`, `Assets/Scripts 1` | Station, examination tools, menus and scoring |
| `Assets/PatientRealism` | Facial expressions, gaze and pain |
| `Assets/Resources/EvaluatorConfig` | Cases and rubrics |
| `EvaluatorBackend` | Evaluation server and accounts |
| `EvaluatorReference` | Prompts, evidence format and rubric notes |

## Notes

- For education only, not medical advice. The patients are fictional.
- The website's code is not in this repository.
- There is no open-source licence yet, so please ask the team before reusing the code.
- The project uses Unity's XR packages and samples, the Convai SDK, LiveKit (Apache 2.0) and the Poppins font (`Assets/Resources/ITQANBrand/OFL.txt`).
