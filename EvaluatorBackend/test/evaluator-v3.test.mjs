import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { createV3Evaluator, loadV3References, v3Id } from "../lib/evaluator-v3.mjs";

function request() {
  return {
    schemaVersion: "1.0.0", rubricSchemaVersion: "3.0.0", rubricId: v3Id,
    sessionId: "fixture-v3",
    session: {
      sessionId: "fixture-v3", rubricVersion: "3.0.0", caseId: "CASE-01",
      completionStatus: "completed", reasoningCompletionReason: "submitted",
      reasoningAnswers: [{ questionId: "D01", optionId: "stable" }],
      transcriptCollectionStatus: "captured", examinationSystemStatus: "instrumented",
      conversationTranscript: [
        { turnId: "s1", speaker: "student", text: "Where is your discomfort?" },
        { turnId: "p1", speaker: "patient", text: "I have discomfort in my chest." }
      ],
      examinationRecords: [{ recordId: "exam1", startedAtUtc: "2026-12-04T11:00:00Z",
        actualFindings: "FIXTURE FINDING MUST STAY LOCAL" }]
    }
  };
}

test("V3 excludes local scores, caches batches across retries, and deduplicates submissions", async () => {
  const refs = await loadV3References();
  assert.ok(refs.rubric.categories.every(c => !["physical_examination", "diagnosis_reasoning"].includes(c.id)));
  const directory = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-v3-fixture-"));
  const calls = [];
  let failSecond = true;
  const evaluate = createV3Evaluator({
    references: refs, directory, apiKey: "fixture", model: "gemini-3.5-flash-lite",
    timeoutMs: 1000, maxAttempts: 1, retryBaseDelayMs: 1, writeLog: async () => {},
    fetchImplementation: async (_url, options) => {
      const body = JSON.parse(options.body);
      const text = body.contents[0].parts[0].text;
      assert.doesNotMatch(text, /reasoningAnswers|FIXTURE FINDING MUST STAY LOCAL/);
      const task = JSON.parse(text.slice(text.indexOf("\n\n") + 2));
      const meta = task.authoritativeCollectionMetadata;
      const ids = meta.targetCriterionIds;
      calls.push(ids[0]);
      if (failSecond && calls.length === 2) return new Response("{}", { status: 503 });
      const evidence = { schemaVersion: "3.0.0", sessionId: meta.sessionId, rubricId: v3Id,
        transcriptQuality: meta.requiredTranscriptQuality,
        examinationLogQuality: meta.requiredExaminationLogQuality, safetyFlags: [],
        assessments: ids.map(id => ({
          criterionId: id, rating: "not_met", feedbackClassification: "omitted_requirement",
          evidence: [], explanation: "Fixture omission."
        }))
      };
      return Response.json({
        modelVersion: "gemini-3.5-flash-lite",
        usageMetadata: { promptTokenCount: 20, candidatesTokenCount: 10, thoughtsTokenCount: 0 },
        candidates: [{ content: { parts: [{ text: JSON.stringify(evidence) }] } }]
      });
    }
  });
  const input = request();
  const partial = await evaluate(input);
  assert.equal(partial.partial, true);
  assert.ok(partial.evidence.assessments.length > 0);
  assert.ok(partial.evidence.assessments.length < refs.groups.flat().length);
  failSecond = false;
  const results = await Promise.all([evaluate(input), evaluate(input)]);
  assert.deepEqual(results[0], results[1]);
  assert.equal(results[0].partial, false);
  assert.equal(results[0].evidence.assessments.length, refs.groups.flat().length);
  assert.equal(calls.filter(id => id === calls[0]).length, 1, "already validated batch must not rerun");
  const callCount = calls.length;
  assert.equal((await evaluate(input)).cached, true);
  assert.equal(calls.length, callCount);
  input.session.reasoningAnswers[0].optionId = "unstable";
  await assert.rejects(evaluate(input), { code: "session_input_conflict" });
  const secondStudent = await evaluate(input, "different-student");
  assert.equal(secondStudent.partial, false);
  assert.ok(calls.length > callCount);
  const separateCallCount = calls.length;
  assert.equal((await evaluate(input, "different-student")).cached, true);
  assert.equal(calls.length, separateCallCount);
});
