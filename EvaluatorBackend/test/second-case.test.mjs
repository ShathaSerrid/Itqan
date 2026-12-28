import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { v3Rubrics } from "../lib/evaluator-core.mjs";
import { createV3Evaluator, loadV3References } from "../lib/evaluator-v3.mjs";

const mitral = "ITQAN-MITRAL-STENOSIS-V3";
const turns = [
  ["student", "Were you ever seriously ill as a child?"],
  ["patient", "Yes, I had rheumatic fever when I was nine."]
];
const request = (sessionId, caseId, rubricId) => ({
  schemaVersion: "1.0.0", rubricSchemaVersion: "3.0.0", rubricId, sessionId,
  session: { sessionId, rubricVersion: "3.0.0", caseId, completionStatus: "completed",
    reasoningCompletionReason: "submitted", reasoningAnswers: [], transcriptCollectionStatus: "captured",
    examinationSystemStatus: "instrumented", examinationRecords: [],
    conversationTranscript: turns.map(([speaker, text], i) => ({ turnId: "t" + i, speaker, text })) }
});

test("every case has the same scoring shape and its own case number", async () => {
  const all = await Promise.all([...v3Rubrics.keys()].map(id => loadV3References(id)));
  assert.equal(new Set(all.map(r => r.rubric.caseId)).size, all.length);
  const ids = r => r.rubric.categories.flatMap(c => c.items.map(i => i.id)).join();
  for (const references of all) {
    assert.equal(ids(references), ids(all[0]));
    assert.equal(references.schema.properties.rubricId.const, references.rubric.rubricId);
    for (const item of references.rubric.categories.flatMap(c => c.items)) assert.ok(item.creditEvidence, item.id);
  }
});

test("the second case is marked with its own rules and refuses the first patient", async () => {
  const directory = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-second-"));
  const prompts = [];
  const evaluate = createV3Evaluator({
    references: await loadV3References(mitral), directory, apiKey: "fixture", model: "gemini-3.5-flash-lite",
    timeoutMs: 1000, maxAttempts: 1, retryBaseDelayMs: 1, writeLog: async () => {},
    fetchImplementation: async (_url, options) => {
      const text = JSON.parse(options.body).contents[0].parts[0].text;
      prompts.push(text);
      const meta = JSON.parse(text.slice(text.indexOf("\n\n") + 2)).authoritativeCollectionMetadata;
      const assessments = meta.targetCriterionIds.map(criterionId => criterionId === "H03_1"
        ? { criterionId, rating: "met", feedbackClassification: "demonstrated_strength",
            evidence: [{ source: "transcript", referenceId: "t0", quote: turns[0][1] }], explanation: "Asked." }
        : { criterionId, rating: "not_met", feedbackClassification: "omitted_requirement", evidence: [], explanation: "Omitted." });
      return Response.json({ modelVersion: "gemini-3.5-flash-lite",
        usageMetadata: { promptTokenCount: 20, candidatesTokenCount: 10, thoughtsTokenCount: 0 },
        candidates: [{ content: { parts: [{ text: JSON.stringify({ schemaVersion: "3.0.0", sessionId: meta.sessionId,
          rubricId: mitral, transcriptQuality: meta.requiredTranscriptQuality,
          examinationLogQuality: meta.requiredExaminationLogQuality, safetyFlags: [], assessments }) }] } }] });
    }
  });
  const result = await evaluate(request("second-case", "CASE NO. 02", mitral));
  assert.equal(result.evidence.rubricId, mitral);
  assert.equal(result.evidence.assessments.find(a => a.criterionId === "H03_1").rating, "met");
  assert.match(prompts.join(), /rheumatic fever/);
  await assert.rejects(evaluate(request("wrong-case", "CASE NO. 01", mitral)), /caseId/);
});
