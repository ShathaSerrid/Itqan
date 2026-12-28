# Examination instrument integration

Status: evaluator-side integration for the clinically approved V2 rubric. This does not
change the rubric, its weights, or the clinician-approval gate.

## One shared logger

Use the `OSCEExaminationLog` component already attached to **OSCE Session Data**.
Do not create another logger. Register availability once per station, after the
station has called `OSCEExaminationLog.BeginSession(...)`.

Never call a completion method from a menu selection, hover, grab, socket attach,
or proximity event alone. A completed record requires the instrument's real
completion signal and a non-empty actual finding.

The returned `recordId` belongs to one attempt. Keep it until that attempt is
completed or abandoned. A repeated begin call for the same still-active
instrument/type/location returns the same ID, which prevents duplicate records.

## Common lifecycle

```csharp
OSCEExaminationLog log = FindFirstObjectByType<OSCEExaminationLog>();

// Once, after the station session has begun:
log.RegisterInstrumentAvailability(
    "your_instrument_id",
    "your_examination_type",
    "anatomical_location",
    isAvailable: true);

// Only when actual examination activity begins (not on grab/select):
string recordId = log.BeginInstrumentExamination(
    "your_instrument_id",
    "your_examination_type",
    "anatomical_location");

// Only after the instrument confirms a real result:
log.CompleteInstrumentExamination(
    recordId,
    "Actual finding produced by the instrument",
    correctPlacement: true,   // null if the instrument cannot detect this
    correctTechnique: true);  // null if the instrument cannot detect this

// If an attempt ends without a valid result:
log.MarkInstrumentExaminationNotCompleted(
    recordId,
    "Measurement ended before a valid result was produced.");
```

Pass `false` for placement or technique only when the instrument can detect that
it was wrong. Pass `null` when it cannot detect it; do not guess. A detected
`false` produces an `incorrect` record and cannot earn credit.

If an instrument is not usable in a build, register it explicitly:

```csharp
log.RegisterInstrumentAvailability(
    "your_instrument_id",
    "your_examination_type",
    "anatomical_location",
    isAvailable: false,
    reason: "Not enabled in this build.");
```

At station end, an available registered examination with no attempt is written
as `skipped`. An unavailable examination remains `unavailable`.

## Exact instrument calls

### Pulse oximeter

```csharp
log.RegisterPulseOximeterAvailability(true);

// Call when the sensor is actually placed and a measurement cycle starts.
string attemptId = log.BeginPulseOximeterExamination("right_index_finger");

// Call after a stable reading, not when the device is merely held.
log.CompletePulseOximeterExamination(
    attemptId,
    "SpO2 98%; pulse 76 bpm.",
    correctPlacement: true,
    correctTechnique: true);
```

The existing `PulseOximeterPatientReadout` proximity/held state is not by itself
a verified completed examination. Use its stable-reading signal when the
instrument implementation provides one.

### Blood pressure

```csharp
log.RegisterBloodPressureAvailability(true);

// Call when a correctly fitted cuff begins a measurement cycle.
string attemptId = log.BeginBloodPressureExamination("right_upper_arm");

// Call only after the cycle returns a valid result.
log.CompleteBloodPressureExamination(
    attemptId,
    "Blood pressure 128/78 mmHg.",
    correctPlacement: cuffPlacementWasCorrect,
    correctTechnique: measurementCycleWasValid);
```

### ECG

```csharp
log.RegisterEcgAvailability(true);

// Call when the required electrodes/leads are placed and acquisition starts.
string attemptId = log.BeginEcgExamination("chest_and_limbs");

// Call after a valid trace/result is produced.
log.CompleteEcgExamination(
    attemptId,
    "ECG finding supplied by the instrument.",
    correctPlacement: allRequiredLeadsCorrect,
    correctTechnique: traceQualityWasValid);
```

### Stethoscope: cardiac

```csharp
log.RegisterStethoscopeCardiacAvailability(true);

// Store this ID when the first valid cardiac auscultation point begins.
string attemptId = log.BeginStethoscopeCardiacExamination("cardiac_valve_areas");

// Call from the verified cardiac group-completion signal, after every required
// valve area and dwell/technique condition is satisfied.
log.CompleteStethoscopeExamination(
    attemptId,
    "Cardiac auscultation finding supplied by the examination system.",
    correctPlacement: allRequiredValveAreasCompleted,
    correctTechnique: requiredListeningDurationMet);
```

`AuscultationManager.onGroupCompleted(string)` is the appropriate existing hook
for completion. `StethoscopeHead` grab and trigger-enter events are not completion
signals.

### Stethoscope: respiratory

```csharp
log.RegisterStethoscopeRespiratoryAvailability(true);

string attemptId = log.BeginStethoscopeRespiratoryExamination("lung_fields");

log.CompleteStethoscopeExamination(
    attemptId,
    "Respiratory auscultation finding supplied by the examination system.",
    correctPlacement: allRequiredLungFieldsCompleted,
    correctTechnique: requiredListeningDurationMet);
```

## Current rubric mapping (unchanged)

| Criterion | Current requirement | Instrument mapping | Integration state |
|---|---|---|---|
| P01 | General inspection | None | Needs a future observable action source |
| P02 | Hands and capillary refill | None | Needs a future observable action source |
| P03 | Manual radial pulse, including rate and rhythm | None | Pulse oximeter is not accepted as a substitute |
| P04 | Blood pressure | Blood-pressure monitor | Direct mapping |
| P05 | Carotid examination with safe technique | None | Needs a future observable action source |
| P06 | JVP | None | Needs a future observable action source |
| P07 | Apex beat | None | Needs a future observable action source |
| P08 | Heaves and thrills | None | Needs a future observable action source |
| P09 | All four cardiac valve areas | Stethoscope cardiac group | Direct mapping only after the complete group |
| P10 | Lung auscultation | Stethoscope respiratory group | Direct mapping only after the complete group |
| P11 | Ankle oedema | None | Needs a future observable action source |

Pulse oximetry and ECG records are preserved in the session for evaluator
context and future rubric review, but they have no direct criterion in the
current rubric and therefore cannot earn proxy credit. Do not map pulse-oximeter
heart rate to P03: the approved rubric asks for a manual radial pulse assessment,
including rhythm.

## Record meaning

Every structured record includes session ID, unique record ID, instrument,
examination type, anatomical location, lifecycle status, actual findings, UTC
times, availability, detected placement/technique status, and the conservative
rubric mapping. Old five-field records remain readable.

Only `completed` can support positive rubric evidence. `available`,
`unavailable`, `selected`, `started`, `skipped`, `not_completed`, `failed`, and
`incorrect` cannot. The validator also rejects:

- an instrument mapped to the wrong criterion;
- pulse oximetry or ECG used as proxy evidence;
- a record from another session;
- a completed record with no findings;
- detected incorrect placement or technique;
- duplicate record IDs or one record credited to multiple criteria.

Because these four instrument pathways do not cover every physical-examination
criterion, the session remains `partially_instrumented` unless the existing
station explicitly declares full instrumentation. The deterministic scorer
continues to withhold a final total/pass-fail when required source data is
incomplete, and the approved incomplete-assessment safeguard withholds the
official total and pass/fail.

## Testing

Editor-only synthetic coverage is in
`Assets/Tests/Editor/OSCEExaminationIntegrationTests.cs`. It exercises combined
conversation/examination validation for completed, incorrect, skipped,
unavailable, unmapped, and duplicate evidence. Its runtime test records are
explicitly marked `editorOnlyTestData` and do not represent a student result.
