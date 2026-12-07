// How a queued command runs (CommandShell): the shell that runs it and the quoting of words already split by the
// caller's shell.

import { spawn, type ChildProcess } from "node:child_process";
import { ShellVariable, isShellName, type ShellName } from "./constants.ts";
import { gitBashPath } from "./git-bash.ts";
import { prefix } from "./system.ts";

export { gitBashPath };

/** Quotes one argument for a shell, so that the shell passes it on as one unchanged word. */
export function quoteArgument(shell: ShellName, word: string): string {
  const powerShell = shell === "pwsh" || shell === "powershell";
  // PowerShell splits -Name.Part=1 at the dot and a word with a leading or trailing comma into an array; bash and sh
  // read \ as an escape outside quotes (C:\dir\file). cmd needs no quotes for \ in a path.
  const needsQuotes =
    (powerShell && ((/^-/.test(word) && word.includes(".")) || /^,|,$/.test(word))) ||
    ((shell === "bash" || shell === "sh") && word.includes("\\"));
  if (/^[\w+=:,./\\-]+$/.test(word) && !needsQuotes) {
    return word;
  }
  if (shell === "cmd") {
    return `"${word.replace(/"/g, '""')}"`;
  }
  if (powerShell) {
    return `'${word.replace(/'/g, "''")}'`;
  }
  return `'${word.replace(/'/g, "'\\''")}'`;
}

export interface ShellInvocation {
  file: string;
  args: string[];
  verbatim: boolean;
}

export interface ShellResult {
  code: number;
  /** A signal ended the command (Unix; on Windows `taskkill /F` gives exit code 1, which looks like a failure). */
  signaled: boolean;
}

/** The shell a queued command runs in. */
export class CommandShell {
  readonly name: ShellName;

  constructor(name: ShellName) {
    this.name = name;
  }

  /**
   * The shell that runs the command: --shell, else the one an outer run chose (GSHARP_JOB_QUEUE_SHELL), else the
   * caller's: Git Bash on Windows when MSYSTEM or SHELL is set (the Claude Code Bash tool), PowerShell otherwise on
   * Windows (the Claude Code PowerShell tool, Antigravity), /bin/sh elsewhere.
   */
  static resolve(requested: ShellName | ""): CommandShell {
    if (requested !== "") {
      return new CommandShell(requested);
    }
    const inherited = process.env[ShellVariable] ?? "";
    if (isShellName(inherited)) {
      return new CommandShell(inherited);
    }
    if (process.platform !== "win32") {
      return new CommandShell("sh");
    }
    return new CommandShell(process.env.MSYSTEM || process.env.SHELL ? "bash" : "pwsh");
  }

  static isPowerShell(shell: ShellName): boolean {
    return shell === "pwsh" || shell === "powershell";
  }

  get isPowerShell(): boolean {
    return CommandShell.isPowerShell(this.name);
  }

  /**
   * Joins words that the caller's shell already split into one command for this shell, each quoted to reach the
   * program unchanged. PowerShell runs a quoted first word only through the call operator.
   */
  join(words: readonly string[]): string {
    const quoted = words.map((word) => quoteArgument(this.name, word));
    return this.isPowerShell && quoted[0] !== words[0] ? `& ${quoted.join(" ")}` : quoted.join(" ");
  }

  /** The program and arguments that run `command` in `shell`, keeping the command's exit code. */
  static invocation(shell: ShellName, command: string): ShellInvocation {
    switch (shell) {
      case "bash":
        return { file: gitBashPath(), args: ["-c", command], verbatim: false };
      case "sh":
        return { file: "/bin/sh", args: ["-c", command], verbatim: false };
      case "cmd":
        return {
          file: process.env.ComSpec || "cmd.exe",
          args: ["/d", "/s", "/v:off", "/c", `"${command}"`],
          verbatim: true,
        };
      case "pwsh":
      case "powershell": {
        // -Command exits with 0 or 1 only; pass the exit code of the last native program on.
        const script =
          `${command}\n$gsharpOk = $?; ` + "if ($LASTEXITCODE) { exit $LASTEXITCODE }; if (-not $gsharpOk) { exit 1 }";
        return { file: shell, args: ["-NoProfile", "-NonInteractive", "-Command", script], verbatim: false };
      }
    }
  }

  /** Runs the command in this shell with the given environment; `onChild` gets the shell process once it started. */
  run(command: string, env: NodeJS.ProcessEnv, onChild: (child: ChildProcess) => void): Promise<ShellResult> {
    const shell = this.name;
    return new Promise((resolve) => {
      const start = (name: ShellName): void => {
        const { file, args, verbatim } = CommandShell.invocation(name, command);
        const child = spawn(file, args, {
          stdio: "inherit",
          env: { ...env, [ShellVariable]: shell },
          windowsVerbatimArguments: verbatim,
          // Unix: the command leads its own process group, so the scheduler can watch and stop it after this client
          // dies.
          detached: process.platform !== "win32",
        });
        let replaced = false;
        child.on("error", (error: NodeJS.ErrnoException) => {
          if (error.code === "ENOENT" && name === "pwsh") {
            // Windows PowerShell when PowerShell 7 is not installed. The failed child still emits 'close'; that close
            // must not end the run while the replacement runs.
            replaced = true;
            start("powershell");
            return;
          }
          prefix(`could not start the command with ${file}: ${error.message}`);
          resolve({ code: 1, signaled: false });
        });
        if (child.pid !== undefined) {
          onChild(child);
        }
        child.on("close", (code, signal) => {
          if (!replaced) {
            // A shell reports a command that signal n killed as 128 + n (Unix)
            const bySignal =
              signal !== null || (process.platform !== "win32" && code !== null && code > 128 && code < 160);
            resolve({ code: code === null ? 1 : code, signaled: bySignal });
          }
        });
      };
      start(shell);
    });
  }
}
