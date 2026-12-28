# ITQAN V3 station and feedback contract

V3 runs in the Case 01 scene. The practice tutorial keeps its existing flow. The
V2 assets, backend response shape and historical feedback JSON remain available.

## Desktop and Quest

Install Node.js 22 or newer on the Windows desktop. For one-time local setup,
run `powershell -NoProfile -File EvaluatorBackend/scripts/configure-local-gemini.ps1`
from the workspace. Enter the key only at the masked prompt. Windows DPAPI
protects it for the current user under `%LOCALAPPDATA%\ItqanEvaluatorBackend`.
Unity starts the loopback backend on port 8788 on evaluation and uses an
already-running compatible server if available. This leaves V2's default
port 8787 available for existing local processes. A Windows player distribution needs the
`EvaluatorBackend`, `EvaluatorReference` and `Assets/Resources/EvaluatorConfig`
trees next to its executable, with Node.js installed on the system.

For a hosted service, run `node EvaluatorBackend/server.mjs` with the same
reference directories, and supply `GEMINI_API_KEY` through the host secret
manager. Hosted mode requires `ITQAN_EVALUATOR_TOKEN` and only accepts V3 requests.
Use a restricted team network or managed access gateway and a persistent
private storage volume. Run a single backend process per ledger.
See [Railway deployment](../EvaluatorBackend/RAILWAY.md) for the allowlisted
upload and environment configuration.
To build the OCI image locally, run
`docker build -f EvaluatorBackend/Dockerfile.v3 -t itqan-evaluator:v3 .`.
Map container port 8787 to a host loopback port only and attach a private volume
at `/data`. Inject the provider credential at runtime.
Do not expose the loopback service directly or put service keys in Unity.
Set **V3 Backend Url** on the case's evaluator component to the hosted HTTPS
`/evaluate` URL, or use `ITQAN_EVALUATOR_URL` on desktop. Use the
[instructor-approved pairing workflow](../EvaluatorBackend/RAILWAY.md#pair-unity-for-the-demonstration)
for both desktop and Quest. Quest requires network access to the host.

## Runtime flow

1. Open Case 01 in desktop Play mode and select **Start Simulation**.
2. Read **Assessment instructions** and choose **Begin Consultation**.
3. Choose **Examination**, try physical procedures, then open **12-lead ECG**.
   Choose **Order ECG**, wait for readiness, and choose **View result**.
4. Choose **Finish Consultation**, then confirm. Check that the patient
   interaction ends. Answer the four reasoning prompts and submit, or allow
   the two-minute stage to expire. Confirm that retained answers reach
   feedback in either path.
5. View feedback. For a failed/provisional attempt, use **Retry Evaluation**.
   After restarting, use **Saved Evaluation** on Assessment Instructions.

## Data for feedback UI

The completed input is saved under Unity's persistent data directory in
`OSCEEvaluationSessions`. It carries session and case IDs, V3 rubric version,
the frozen Stage 1 transcript and structured examination records, and the
separate Stage 2 option IDs. Missing answers receive zero. Timeouts preserve
the choices already made.

Under `OSCEEvaluationResults/V3`, the `<session>.state.json` file records the
current evaluation state. A `<session>.result.json` envelope holds the input
hash, `result`, provider usage and response metadata. The result contract is
`OSCEV3Result` in `OSCEV3Scorer.cs`. It includes:

- `state`, nullable `grade`, `total`, `clinical` and `communication`.
- Category `raw`, `maximum`, `applicableMaximum` and nullable `normalized`.
- Criterion and component `points`, evidence references, status and reason.
- Examination selection/execution points, record IDs, distinct irrelevant
  procedure IDs and the capped deduction.
- Instructor-review safety flags and assessment opportunities excluded from
  the applicable denominator. A zero applicable maximum has no normalized score.

The current UI adapts the contract into `OSCEFeedbackData` through
`OSCEEvaluatorController.V3.cs`. Visual redesign can target
`ITQANWelcomeUI.V3.cs` (instructions, examination menu, ECG and reasoning)
and the existing completion/feedback builders in `ITQANWelcomeUI.cs`. Keep
the existing callbacks and preserve nullable/official grade semantics.

## Gemini and spend

The default is `gemini-3.5-flash-lite`. A verified deployment can set
`ITQAN_V3_FALLBACK_MODEL=gemini-3.1-flash-lite` after a structured-output smoke
test on its Google Cloud project. Published model support is separate from
project-specific access. The V3 backend logs actual reported input, output
and thinking tokens when available. The rates are from
[Google's standard API pricing](https://ai.google.dev/gemini-api/docs/pricing).
Estimated cost is not the provider's billing statement.

Set `ITQAN_V3_BUDGET_USD` at or below 20, and tune
`ITQAN_V3_MAX_REQUESTS_PER_SESSION`, `ITQAN_V3_MAX_ESTIMATED_TOKENS_PER_SESSION`
and `ITQAN_V3_BATCH_SIZE` as needed. The ledger reserves an estimate before
each request, including retries. Retain the ledger across restarts and set
provider-side quota/budget controls for a shared deployment. Validated batches
and successful responses are cached locally and contain private evidence.
