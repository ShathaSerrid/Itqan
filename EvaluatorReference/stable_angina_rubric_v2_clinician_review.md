# ITQAN stable-angina rubric V2 — clinician review copy

Status: **CLINICIAN_APPROVED**. This document mirrors the machine-readable V2
rubric; the JSON remains authoritative for implementation. Clinical approval
covers all 34 criteria, the 25/15/15/15/30 category weights, deterministic
full = 100% / partial = 50% / zero = 0% scoring, and the 60/100 pass threshold.
Gemini extracts evidence only. `insufficient_evidence` is unassessable, not
zero, and withholds the official total and pass/fail. No automatic-failure rule
is approved or active.

## History taking — 25 points

| ID | Pts | Criterion | Full | Partial | Zero / evidence rule |
|---|---:|---|---|---|---|
| H01 | 3 | Location, nature, severity | All three established. | One or two meaningfully established. | Omitted when assessable. Accept equivalent wording, combined questions and confirmation. |
| H02 | 4 | Onset, duration, frequency/pattern | All three established. | Meaningful incomplete timing/pattern. | No baseline timing/pattern. Do not substitute R02 unless the same question independently covers both. |
| H03 | 4 | Exertional relationship | Exertion–discomfort relationship established. | General trigger question only. | No trigger assessment. Accept stairs, hills, walking, hurrying or equivalents. |
| H04 | 3 | Relief with rest | Relevant rest-relief pattern established. | General relief question only. | No relief assessment. Accept confirmation of volunteered information. |
| H05 | 2 | Radiation | Checks whether discomfort spreads. | Indirect/incomplete check. | No radiation assessment. |
| H06 | 3 | Associated symptoms | Breathlessness, sweating, nausea and dizziness/near-fainting screened. | Some groups screened. | None screened. May share a combined question with R03 if both rules are met. |
| H07 | 3 | Cardiovascular risks | At least three groups: smoking, hypertension, cholesterol, diabetes, family cardiac history, previous cardiac disease. | One or two groups. | No relevant screening. Exhaustive screening and fixed sequence are unnecessary. |
| H08 | 3 | Medication and allergies | Both checked. | One checked. | Neither checked. Distinct from R05 medication safety. |

## Physical examination — 15 points (unchanged from V1)

For every item, a verified completed examination with actual findings is
required. Selecting, grabbing, verbally claiming or merely starting an
instrument earns no credit. Available-and-skipped or incorrectly performed is
assessable zero; unavailable/technical failure is unassessable. Existing
lifecycle mappings remain authoritative.

| ID | Pts | Criterion | Full evidence | Special constraint |
|---|---:|---|---|---|
| P01 | 1 | General inspection | Verified completed inspection. | Existing lifecycle only. |
| P02 | 1 | Hands and capillary refill | Verified completed peripheral-signs/capillary-refill assessment. | Existing lifecycle only. |
| P03 | 2 | Radial pulse | Verified rate and rhythm assessment. | Pulse oximetry is not a substitute. |
| P04 | 2 | Blood pressure | Completed mapped record, findings, valid placement/technique where detectable. | Empty findings cannot earn credit. |
| P05 | 1 | Carotid pulse | Verified assessment with safe technique. | Existing lifecycle only. |
| P06 | 1 | Jugular venous pressure | Verified completed JVP assessment. | Existing lifecycle only. |
| P07 | 1 | Apex beat | Verified completed assessment. | Existing lifecycle only. |
| P08 | 1 | Heaves and thrills | Verified completed palpation. | Existing lifecycle only. |
| P09 | 3 | Four valve areas | Completed mapped cardiac-group auscultation with findings across all four areas. | No proxy credit from an unrelated record. |
| P10 | 1 | Lung auscultation | Completed mapped respiratory-group auscultation with findings. | No proxy credit from an unrelated record. |
| P11 | 1 | Ankle oedema | Verified completed assessment. | Existing lifecycle only. |

V2 does not introduce pulse-oximetry or ECG scoring.

## Diagnosis and reasoning — 15 points

| ID | Pts | Criterion | Full | Partial | Zero / evidence rule |
|---|---:|---|---|---|---|
| D01 | 8 | Leading diagnosis | Final leading diagnosis is stable angina. | Myocardial ischaemia recognized but diagnosis imprecise. | Final diagnosis absent/incorrect. Allow correction of earlier assumptions. |
| D02 | 4 | Supporting reasoning | Connects discomfort, exertion and rest relief. | Some valid pattern reasoning. | None/incorrect. Score independently of D01. |
| D03 | 2 | Alternative diagnosis | Relevant alternative plus relative-likelihood explanation. | Relevant alternative without explanation. | None or irrelevant/unsafe differential. No extensive list required. |
| D04 | 1 | Further assessment | Specific appropriate investigation/assessment. | Further assessment mentioned but unspecified. | None appropriate. Treatment plan is not required. |

## Red flags and safety — 15 points

| ID | Pts | Criterion | Full | Partial | Zero / evidence rule |
|---|---:|---|---|---|---|
| R01 | 3 | Current/rest/nocturnal pain | Checks current pain and rest or sleep occurrence. | Meaningful partial coverage. | None. May share a question with H02 if both are independently covered. |
| R02 | 4 | Instability/worsening | Prolonged episodes, worsening and minimal-activity symptoms checked. | One or two elements. | None. Baseline H02 timing alone is insufficient. |
| R03 | 3 | Dangerous associated symptoms | Fainting, severe breathlessness, marked sweating and nausea/vomiting screened. | Some groups. | None. Distinct from H06, but a combined question may support both. |
| R04 | 3 | Emergency warning/advice | Relevant warning signs and clear emergency escalation. | Some advice but important warning/escalation gaps. | Omitted or advice against emergency care despite clear danger. No country-specific number required. |
| R05 | 2 | Medication safety | Applicable contraindication checked and unsafe advice avoided. | Meaningful incomplete safety check, no unsafe advice. | Unsafe recommendation or omitted applicable check. If genuinely non-applicable, use `insufficient_evidence`; no denominator adjustment/automatic credit is authorized. |

Safety flags require exact validated source references and human review. A short,
student-ended consultation, ordinary omission, or poor courtesy is not by itself
a clinical safety event.

## Communication — 30 points

| ID | Pts | Criterion | Full | Partial | Zero / evidence rule |
|---|---:|---|---|---|---|
| C01 | 5 | Introduction and consent | Self, role and consent. | Any element incomplete. | None demonstrated. Efficient combined wording accepted. |
| C02 | 7 | Clarity and understanding | Clear/accurate/understandable explanation plus understanding check. | Generally clear but incomplete, or no check. | Seriously confusing/misleading or entirely omitted when assessable. Neutral acknowledgments are not automatic failure. |
| C03 | 6 | Empathy | Appropriately acknowledges expressed concern/emotional cue. | Missed cues or minor sincerely repaired lapse. | Clear unrepaired dismissal or complete disregard of available cues. If no cue/opportunity exists, use `insufficient_evidence`. |
| C04 | 5 | Courtesy/professionalism | Consistently respectful/professional. | Minor sincerely repaired lapse. | Explicit unrepaired disrespect, hostility, demeaning language or repetition. Neutral language is not disrespect. |
| C05 | 4 | Active listening | Relevant follow-up, acknowledgment and demonstrated understanding. | Inconsistent/incomplete listening. | Repeatedly ignores answers or disregards relevant information. Politeness/empathy alone is insufficient. |
| C06 | 3 | Structure and closure | Coherent flow, summary, next steps and question opportunity. | Some elements missing. | No meaningful organization/closure. Fixed sequence not required. |

Semantic assessment must consider meaning, speaker, surrounding turns, repair and
repetition—not keyword matches. Do not infer tone, sarcasm, interruption or
facial expression without evidence. One statement may affect multiple criteria
only when it independently demonstrates each skill or failure.

## Ten-minute feasibility target (estimated, not measured)

Introduction/consent 0:30; history 3:30; physical examination 3:00; additional
red flags 1:00; diagnosis/explanation 1:00; safety/closure 1:00. Communication
is assessed throughout. See `V2_TIMED_SCENARIOS.md` for scenarios and measurement
requirements.

## Approved implementation policy and remaining separate decisions

1. C03 remains `insufficient_evidence` when no emotional cue or empathy
   opportunity is observable.
2. A genuinely non-applicable R05 remains `insufficient_evidence`; no
   denominator adjustment or automatic credit is authorized.
3. Proposed clinical automatic-failure rules require separate explicit
   approval. Current implementation activates none and keeps validated safety
   flags for human review.
4. Ten-minute feasibility remains an estimated interaction-design target and
   still requires measured in-headset trials; it does not change scoring.

