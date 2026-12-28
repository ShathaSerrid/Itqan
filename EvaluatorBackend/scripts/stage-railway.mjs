import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = await fs.realpath(fileURLToPath(new URL("../../", import.meta.url)));
const files = [
  ["EvaluatorBackend/Dockerfile.v3", "Dockerfile"],
  ["EvaluatorBackend/Dockerfile.v3.dockerignore", ".dockerignore"],
  ["EvaluatorBackend/server.mjs"],
  ["EvaluatorBackend/lib/evaluator-core.mjs"],
  ["EvaluatorBackend/lib/evaluator-v3.mjs"],
  ["EvaluatorBackend/lib/local-credentials.mjs"],
  ["EvaluatorBackend/lib/device-pairing.mjs"],
  ["EvaluatorBackend/lib/accounts.mjs"],
  ["EvaluatorBackend/lib/convai-token.mjs"],
  ["EvaluatorBackend/scripts/manage-accounts.mjs"],
  ["EvaluatorReference/GEMINI_EVIDENCE_PROMPT_V2.txt"],
  ["EvaluatorReference/GEMINI_EVIDENCE_PROMPT_V3.txt"],
  ["EvaluatorReference/gemini_evidence_schema_v2.json"],
  ["EvaluatorReference/gemini_evidence_schema_v3.json"],
  ["Assets/Resources/EvaluatorConfig/stable_angina_rubric_v2.json"],
  ["Assets/Resources/EvaluatorConfig/stable_angina_rubric_v3.json"],
  ["Assets/Resources/EvaluatorConfig/stable_angina_case_v3.json"],
  ["Assets/Resources/EvaluatorConfig/mitral_stenosis_rubric_v3.json"],
  ["Assets/Resources/EvaluatorConfig/mitral_stenosis_case_v3.json"]
];

const checked = await Promise.all(files.map(async ([source, target = source]) => {
  const file = path.join(root, source);
  const info = await fs.lstat(file);
  if (!info.isFile() || await fs.realpath(file) !== file)
    throw new Error("Deployment input must be a regular workspace file: " + source);
  return { file, target };
}));
const staging = await fs.mkdtemp(path.join(os.tmpdir(), "itqan-railway-"));
for (const { file, target } of checked) {
  const destination = path.join(staging, target);
  await fs.mkdir(path.dirname(destination), { recursive: true });
  await fs.copyFile(file, destination);
}
console.log(staging);
