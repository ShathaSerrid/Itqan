# ITQAN Gemini evaluator backend

This is a loopback-only development backend. It sends a completed ITQAN session to Gemini for evidence extraction and returns evidence JSON to Unity. It never calculates scores and never stores an API key.

The authoritative V2 rubric is `CLINICIAN_APPROVED` for deterministic numerical grading. Gemini still extracts evidence only. Unity shows a final score and pass/fail only when all required evidence is assessable; incomplete assessments withhold the official grade. Automatic-failure rules remain disabled because no separate approval is documented for them.

## Requirements

- Windows with Node.js 20 or newer (`node --version`)
- A Gemini API key supplied only through the backend process environment

## Start in PowerShell

```powershell
cd EvaluatorBackend
$secureKey = Read-Host "Gemini API key" -AsSecureString
$env:GEMINI_API_KEY = [System.Net.NetworkCredential]::new("", $secureKey).Password
npm start
```

The server listens only on `http://127.0.0.1:8787`. Closing that PowerShell window removes the process-local environment variable.

Optional settings:

```powershell
$env:GEMINI_MODEL = "gemini-3.5-flash-lite"
$env:GEMINI_TIMEOUT_MS = "90000"
$env:GEMINI_BATCH_SIZE = "8"
$env:GEMINI_MAX_ATTEMPTS = "3"
$env:GEMINI_RETRY_BASE_DELAY_MS = "750"
$env:ITQAN_EVALUATOR_PORT = "8787"
```

The default is the stable, low-cost `gemini-3.5-flash-lite` model. Set
`GEMINI_MODEL` before starting the backend only when the API key's project is
known to support another Gemini model. The health response reports the exact
configured model.

Production evidence extraction is split into sequential eight-criterion
batches. Each batch is retried at most three times for timeouts, connection
failures, HTTP 429, and HTTP 5xx responses, using bounded exponential backoff.
Non-transient 4xx errors are never retried. Batch results are combined in rubric
order and rejected unless all 34 unique V2 criteria are present. The backend
loads the authoritative V2 rubric from
`Assets/Resources/EvaluatorConfig/stable_angina_rubric_v2.json`; Unity loads the
same asset at runtime. V1 assets remain available for historical audits. The
authoritative schema and Unity evidence validation remain strict.

Safe backend error diagnostics are appended to
`%LOCALAPPDATA%\ItqanEvaluatorBackend\backend-events.jsonl`. This log contains
only success/failure categories, HTTP/status codes, retryability, the configured
model and the sanitized model version returned by Gemini. It never contains the
API key, transcript, examination findings or Google's raw error message.

## Test a saved session

Keep the backend running. Open a second PowerShell window:

```powershell
cd EvaluatorBackend
$sessionFolder = Join-Path $env:USERPROFILE "AppData\LocalLow\DefaultCompany\itqan_finallllll\OSCEEvaluationSessions"
$session = Get-ChildItem $sessionFolder -Filter "osce_session_*.json" |
  Sort-Object LastWriteTime -Descending |
  Select-Object -First 1
node .\scripts\evaluate-saved-session.mjs $session.FullName
```

Evidence is saved outside the Unity project under `%LOCALAPPDATA%\ItqanEvaluatorBackend`. This command sends the selected transcript and examination data to the Gemini API.

## Diagnose Gemini request compatibility

The staged diagnostic sends, in order, a minimal text request, a tiny structured
request, the full evaluator input with a tiny schema, the complete single-call
evaluator request, and the production batched evaluator request. A transient
failure of the single-call stage does not prevent the batched stage. It prints
only stage names, HTTP/status categories and the sanitized returned model
version. It never prints or stores the key, transcript, Gemini output, or
Google's raw error text.

Run it from the same PowerShell process where `GEMINI_API_KEY` is configured:

```powershell
$sessionFolder = Join-Path $env:USERPROFILE "AppData\LocalLow\DefaultCompany\itqan_finallllll\OSCEEvaluationSessions"
$session = Get-ChildItem $sessionFolder -Filter "osce_session_*.json" |
  Sort-Object LastWriteTime -Descending |
  Select-Object -First 1
node .\scripts\diagnose-gemini-request.mjs $session.FullName
```

## Unity integration

The scene's backend URL is `http://127.0.0.1:8787/evaluate`. Set `OSCE Evaluator Controller > Mode` to `HttpsBackend`, run a station, and end it normally. Unity validates every citation against the captured session, runs the deterministic scorer, applies the clinical-approval and completeness gates, saves the audit JSON, and sends evidence-based feedback to the existing Feedback UI.

## Tests

```powershell
cd EvaluatorBackend
npm test
```

The tests use a fake key and a mocked Gemini response. They make no network calls.
