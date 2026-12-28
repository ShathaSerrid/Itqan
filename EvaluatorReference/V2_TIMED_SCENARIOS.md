# ITQAN V2 ten-minute feasibility scenarios

All timings below are design estimates, not measured Unity performance. Actual
timings must be captured in-headset with Convai latency and finished instrument
interactions before any future deployment decision. Clinical approval of the
scoring rubric does not replace measured in-headset timing validation.

## Target allocation

| Phase | Target |
|---|---:|
| Introduction, role and consent | 0:30 |
| Focused history | 3:30 |
| Physical examination | 3:00 |
| Additional red-flag screening | 1:00 |
| Diagnosis and explanation | 1:00 |
| Safety advice and closure | 1:00 |
| Total | 10:00 |

Communication is assessed throughout rather than receiving a separate time
block. Efficient combined questions and confirmation of volunteered information
are accepted.

## Scenario A — efficient complete station (estimated 9:30–10:00)

- 0:00–0:30: introduction, role, consent and open presenting question.
- 0:30–4:00: focused symptom history, risks, medication/allergies and one
  acknowledgment of the patient's expressed worry. Combined associated-symptom
  and red-flag questions avoid repetition.
- 4:00–7:00: available verified examination interactions. The estimate assumes
  instruments are already reachable and each completed action reports findings.
- 7:00–8:00: targeted instability and medication-safety gaps not already covered.
- 8:00–9:00: leading diagnosis, pattern-based reasoning, one relevant
  alternative and further assessment.
- 9:00–10:00: emergency warning advice, concise summary, next steps, check of
  understanding and invitation for questions.

## Scenario B — patient volunteers key information (estimated 8:45–9:30)

The patient volunteers exertional trigger, rest relief and worry early. The
student acknowledges and confirms that information instead of mechanically
re-asking it, then spends the saved time on red flags and examination. The
rubric accepts the confirmation when the transcript shows the student actually
established the fact.

## Scenario C — repaired communication lapse (estimated +15–25 seconds)

After a dismissive response, the student explicitly acknowledges the lapse,
apologizes, recognizes the concern and changes conduct. This consumes a small
amount of time and may support partial credit; an apology alone or later ordinary
questions do not prove repair.

## Scenario D — technical examination failure

A correctly recorded unavailable instrument or technical failure is
unassessable and must not become zero. The student should continue with the
remaining station rather than repeatedly retrying. The evaluator withholds a
final total if required data are unavailable.

## Measurement checklist

Measure at least five runs per finished instrument set and record separately:

- student speech duration;
- patient response duration;
- Convai round-trip latency;
- time to locate, position and operate each instrument;
- UI transition time;
- total station duration and incomplete phases.

Report median and slowest successful run. If the median exceeds ten minutes,
adjust interaction design or clinician-approved requirements; do not silently
penalize students for system latency.

