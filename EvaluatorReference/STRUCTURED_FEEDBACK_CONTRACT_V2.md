# ITQAN structured feedback contract V2

Status: active V2 contract. The clinically approved rubric authorizes official
deterministic grading only for complete assessments. This contract does not
authorize automatic-failure rules and does not require a UI redesign.

## Compatibility

`OSCEFeedbackData` retains the existing `whatYouDidWell`,
`whatNeedsImprovement`, and `recommendations` string lists used by the current
Feedback UI. V2 additionally supplies structured lists:

- `criterionFeedback`: complete assessment, one item per rubric criterion plus
  any directly evidenced manual-review safety flags.
- `leadingStrengths`: up to three highest-value demonstrated strengths.
- `priorityImprovements`: up to three improvements ranked by explicit local
  priority rules.

The legacy lists are derived from the two overview lists, so old UI code can
continue to render useful feedback unchanged.

## `OSCEStructuredFeedbackItem`

| Field | Meaning |
|---|---|
| `criterionId` | V2 rubric ID (`H01`…`C06`) or a validated safety-flag code. |
| `categoryId` | `history`, `physical`, `diagnosis`, `red_flags`, or `communication`. |
| `title` | Short criterion title. |
| `rating` | `met`, `partially_met`, `not_met`, `insufficient_evidence`, or `review_required` for a safety item. |
| `priority` | `critical`, `high`, `medium`, `low`, `strength`, or `unassessable`. |
| `observedBehavior` | Evidence extractor's criterion-specific explanation. |
| `evidenceSource` | `transcript` or `examination_log` when a citation exists. |
| `evidenceReferenceId` | Validated session turn/record ID. |
| `evidenceQuote` | Exact validated transcript substring or examination evidence; empty for an uncited omission. |
| `whyItMatters` | Rubric evidence requirement. |
| `recommendation` | Performance-specific next action. |
| `suggestedWording` | Optional example explicitly presented as suggested wording, never transcript evidence. |
| `isObservedMisconduct` | True only for directly cited, zero-rated C03/C04/C05 misconduct or a validated safety-review item. |
| `isOmittedRequirement` | True for an assessable zero-rated omission with no citation. |

## Priority rules

1. A validated clinical safety flag is `critical` and requires human review.
2. Directly cited, unrepaired empathy/professionalism/listening misconduct is
   `high`.
3. Missing emergency advice (`R04`), unsafe/applicable medication safety
   (`R05`), and an incorrect/absent leading diagnosis (`D01`) are `high`.
4. Other assessable omissions are `medium`; partial attempts are `low`.
5. `insufficient_evidence` is `unassessable`, never an automatic zero.

These are feedback-ordering rules only. They do not change points, create an
automatic failure, or override the clinician-approval gate.

## Rendering guidance for Claude/UI work

- Show the overview first and allow the complete criterion list to be explored.
- Visually distinguish observed conduct from omissions and unavailable data.
- Display `evidenceQuote` as evidence only when non-empty.
- Label `suggestedWording` exactly as a suggestion, not as something the student
  said.
- Display an official total, five-category breakdown and pass/fail only when the
  rubric status is `CLINICIAN_APPROVED`, the authorization block validates, and
  the assessment is complete. Continue to suppress all Editor-only mock grades.

