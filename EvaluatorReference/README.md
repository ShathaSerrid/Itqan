# Itqan AI Evaluator — Versioned implementation package

**Status:** `CLINICIAN_APPROVED`. V2 is authorized for deterministic numerical
grading when the assessment is complete; V1 remains preserved for historical
evaluation compatibility. Automatic-failure rules are not approved and remain
disabled.

## Files
- `../Assets/Resources/EvaluatorConfig/stable_angina_rubric_v2.json` — single authoritative runtime V2 rubric: 34 criteria, 100 points, 60 pass threshold, fixed 25/15/15/15/30 categories and 5/7/6/5/4/3 communication split.
- `stable_angina_rubric_v1.json` — historical V1 reference; the matching runtime V1 asset remains under `Assets/EvaluatorConfig`.
- `stable_angina_rubric_v2_clinician_review.md` — readable V2 anchors, evidence rules and unresolved clinical decisions.
- `STRUCTURED_FEEDBACK_CONTRACT_V2.md` — evaluator payload contract for UI integration.
- `V2_TIMED_SCENARIOS.md` — estimated ten-minute feasibility scenarios and measurement plan.
- `gemini_evidence_schema_v1.json` — Gemini structured-output contract.
- `gemini_evidence_schema_v2.json` and `GEMINI_EVIDENCE_PROMPT_V2.txt` — active 34-criterion evidence contract and semantic communication instructions.
- `GEMINI_EVIDENCE_PROMPT.txt` — evidence-only instructions (LLM never assigns scores).
- `../Assets/Resources/EvaluatorConfig/scorer_test_vectors_v2.json` — active Editor-only deterministic V2 vectors. V1 vectors remain preserved.
- `CODEX_IMPLEMENT_NEXT.txt` — historical V1 implementation request; do not use it as the active V2 specification.

## Source mapping
- Worksheet pp. 1–2: patient profile, stable chest-pain symptoms, risks, exam list/findings, suggested differentials, management questions.
- Worksheet p. 2 handwritten comment: learner verbally requests physical exam, then the app offers tool/result. Verbal selection/request is NOT verified performance.
- Worksheet p. 3 handwritten comment: 20% introductory behavior/clarity/empathy and 10% logic/flow. This aligns with the 30% communication category. The historical V1 split was 5/7/8/10; clinically approved V2 uses 5/7/6/5/4/3.
- Worksheet p. 3 *printed* 30/20/20/20/10 are older suggestions and NOT used; project-approved 25/15/15/15/30 with 60/100 pass mark takes precedence.
- Worksheet pp. 3–4: automatic-failure answers and formal signoff blank. No automatic fail coded. Safety concerns produce manual-review flags.

## Scoring
- Gemini returns evidence and `met`, `partially_met`, `not_met`, or `insufficient_evidence` for every criterion.
- Local deterministic code computes 1.0 / 0.5 / 0.0 times maxPoints; never trust model-provided points.
- Confirm `sum(categories)=100`, each category sums to correct weight, no duplicate criterion IDs, no hallucinated evidence references.
- **Missing data:** If transcript absent/partial or physical actions unavailable, show INCOMPLETE with any trustworthy component/category scores, and **no final total/pass-fail**. Do not penalize a student with zero for a feature the VR program does not yet provide.
- V2 is approved for official deterministic grading only when every required criterion is assessable. Missing technical evidence withholds total and pass/fail.
- Patient statements do not earn student-history credit unless student elicited them. A menu 'selected' event does not earn physical credit.
- Safety concerns such as combining nitrates with sildenafil are for clinician/manual review; no automatic fail has been authorized.

## Medical cautions
- The case is a scripted *suspected stable-angina* encounter; do not claim a diagnosis is confirmed without appropriate assessment.
- Clinical pattern: constricting discomfort, brought on by exertion, relieved by rest within about five minutes.
- Worsening/rest/prolonged pain, marked breathlessness, syncope, sweating or nausea may suggest ACS and require emergency assessment.
- Avoid nitrate administration with sildenafil/PDE5 inhibitors.
- A normal resting ECG does not by itself exclude angina.
- Do not hardcode local referral or prescribing rules: the worksheet leaves them blank.

## Integration order
1. Confirm Phase 1 `OSCEEvaluationSessionData` saves real/synthetic session JSON correctly.
2. Create deterministic score calculator, input validation, and tests from rubric/test vectors.
3. Build a local mock-evidence mode (offline; zero API cost).
4. Add an HTTPS backend calling Gemini with an API key held in server environment only, return structured evidence.
5. Validate model output/evidence IDs against actual session; compute final grade locally or trusted server.
6. Populate the existing `ReceiveEvaluationResults(OSCEFeedbackData)` interface and add score display only for valid final results.
7. Test timeouts, offline errors, incomplete data, unsupported exams, case ID mismatch, and missing/invalid keys.
8. Keep UI and patient prefab untouched except small necessary integrations.

## Medical references
- NICE CG95: https://www.nice.org.uk/guidance/cg95/chapter/recommendations
- ESC 2024 CCS: https://www.escardio.org/guidelines/clinical-practice-guidelines/all-esc-practice-guidelines/chronic-coronary-syndromes
- NICE CG126: https://www.nice.org.uk/guidance/cg126/chapter/Recommendations
- NHS GTN interactions: https://www.nhs.uk/medicines/glyceryl-trinitrate-gtn/common-questions-about-glyceryl-trinitrate-gtn/

**Do not check in any API key.** Never commit ConvaiSettings with live credentials or Gemini secrets.
