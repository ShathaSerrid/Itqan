import { execFile } from "node:child_process";
import { promisify } from "node:util";
import fs from "node:fs/promises";
import path from "node:path";

export async function loadEvaluatorCredential() {
  if (process.env.GEMINI_API_KEY) return process.env.GEMINI_API_KEY;
  if (process.platform !== "win32" || !process.env.LOCALAPPDATA) return undefined;
  const file = path.join(process.env.LOCALAPPDATA, "ItqanEvaluatorBackend", "gemini-key.dpapi");
  try { await fs.access(file); }
  catch (error) { if (error.code === "ENOENT") return undefined; throw error; }
  try {
    const { stdout } = await promisify(execFile)("powershell.exe", [
      "-NoProfile", "-NonInteractive", "-Command",
      "$ErrorActionPreference='Stop'; " +
      "$p=Join-Path $env:LOCALAPPDATA 'ItqanEvaluatorBackend/gemini-key.dpapi'; " +
      "$s=Get-Content -LiteralPath $p -Raw | ConvertTo-SecureString; " +
      "[Console]::Write([System.Net.NetworkCredential]::new('', $s).Password)"
    ], { windowsHide: true, timeout: 10_000 });
    return stdout.trim() || undefined;
  } catch {
    throw new Error("Could not read the current Windows user's encrypted Gemini credential.");
  }
}
