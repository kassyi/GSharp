// Where Git for Windows keeps its bash.exe (kept apart from shell.ts so that system.ts can use it without a cycle).

import * as fs from "node:fs";
import * as path from "node:path";

/**
 * Windows: the bash.exe of Git for Windows. A bare `bash` on the PATH may be the WSL launcher (System32\bash.exe),
 * which would run the command in Linux.
 */
export function gitBashPath(): string {
  if (process.platform !== "win32") {
    return "bash";
  }
  const programs = process.env.LOCALAPPDATA ? path.join(process.env.LOCALAPPDATA, "Programs") : undefined;
  for (const root of [process.env.ProgramW6432, process.env.ProgramFiles, programs]) {
    if (root) {
      const candidate = path.join(root, "Git", "bin", "bash.exe");
      if (fs.existsSync(candidate)) {
        return candidate;
      }
    }
  }
  return "bash";
}
