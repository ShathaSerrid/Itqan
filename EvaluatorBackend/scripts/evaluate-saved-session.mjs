import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { loadReferenceBundle } from "../lib/evaluator-core.mjs";

const sessionPath = process.argv[2];
if (!sessionPath) {
  console.error("Usage: node scripts/evaluate-saved-session.mjs <osce_session_*.json>");
  process.exitCode = 2;
} else {
  const session = JSON.parse(await fs.readFile(path.resolve(sessionPath), "utf8"));
  const { rubric } = await loadReferenceBundle();
  const endpoint = process.env.ITQAN_EVALUATOR_URL || "http://127.0.0.1:8787/evaluate";
  const response = await fetch(endpoint, {
    method: "POST",
    headers: { "Content-Type": "application/json", "Accept": "application/json" },
    body: JSON.stringify({
      schemaVersion: "1.0.0",
      rubricId: rubric.rubricId,
      rubricSchemaVersion: rubric.schemaVersion,
      sessionId: session.sessionId,
      session
    })
  });
  const responseText = await response.text();
  if (!response.ok) {
    console.error(`Evaluator backend returned HTTP ${response.status}: ${responseText}`);
    process.exitCode = 1;
  } else {
    const evidence = JSON.parse(responseText);
    const localDataRoot = process.env.LOCALAPPDATA || path.join(os.homedir(), "AppData", "Local");
    const outputDirectory = path.join(localDataRoot, "ItqanEvaluatorBackend");
    await fs.mkdir(outputDirectory, { recursive: true });
    const safeSessionId = String(session.sessionId || "unknown").replace(/[^A-Za-z0-9._-]/g, "_");
    const outputPath = path.join(outputDirectory, `gemini_evidence_${safeSessionId}.json`);
    await fs.writeFile(outputPath, JSON.stringify(evidence, null, 2), "utf8");
    console.log(`Gemini evidence saved locally: ${outputPath}`);
    console.log("No score or pass/fail was calculated by this backend client.");
  }
}
