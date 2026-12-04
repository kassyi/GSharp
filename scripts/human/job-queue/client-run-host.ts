// The effects of a queued run behind one interface (RunHost): the scheduler connection, the command's process and
// the client process. ProcessRunHost is the real one; the self-test drives a QueuedRun with a fake. Also how a
// command's end is reported after a cancel (commandEnd) and how a GPU turn runs its command under gpu-lock.js.

import type * as net from "node:net";
import { spawn, type ChildProcess } from "node:child_process";
import {
  CancelledExitCode,
  CommandVariable,
  EntryScript,
  GpuLockScript,
  InGpuLockVariable,
  ShellVariable,
  TurnMarkVariable,
  TurnOuterVariable,
  TurnVariable,
} from "./constants.ts";
import { SchedulerLauncher } from "./client-connect.ts";
import { enclosingMarkers, unmarkedEnvironment } from "./command-marker.ts";
import type { RunOptions } from "./client.ts";
import type { QuarantineSummary } from "./protocol.ts";
import type { RemoteCommandPlan } from "./remote/command-translator.ts";
import type { ResolvedRemoteRules } from "./remote/rules.ts";
import { executeRemotePlan, type RemoteRunResult } from "./remote/runner.ts";
import type { RemoteSpec } from "./remote/spec.ts";
import type { ShareMode } from "./resources.ts";
import { CommandShell, type ShellResult } from "./shell.ts";
import { ProcessTable, prefix } from "./system.ts";

/**
 * Windows: stops the process trees that `parent` started, and not `parent` itself; falls back to the whole tree when
 * the processes cannot be read or `parent` started nothing yet. The processes that carry `marker` go too: gpu-lock.js
 * does not carry it, so it still releases its lock and ends.
 */
async function stopUnder(parent: ChildProcess, marker: string | undefined): Promise<void> {
  const table = await ProcessTable.query();
  const children = table === null ? [] : table.childrenOf(parent.pid);
  if (children.length === 0) {
    ProcessTable.killChild(parent, marker);
    return;
  }
  children.forEach((child) => ProcessTable.killTree(child));
  if (marker !== undefined) {
    await ProcessTable.killMarked([marker]);
  }
}

/**
 * The arguments of gpu-lock.js for a GPU turn that runs `inner`: `--mode shared` for `mode` "shared" alone, so that
 * gpu-lock.js takes every seat (its default, exclusive) in any other case.
 */
export function gpuLockArguments(options: RunOptions, mode: ShareMode, inner: string): string[] {
  const args = [GpuLockScript];
  if (options.timeoutMinutes > 0) {
    args.push("--timeout-minutes", String(options.timeoutMinutes));
  }
  if (mode === "shared") {
    args.push("--mode", "shared");
  }
  args.push("--", inner);
  return args;
}

/**
 * The environment of gpu-lock.js for a GPU turn: the caller's, without any marker (gpu-lock.js is not a process to stop
 * by the marker of a job this run started in: a stop of that job must not kill it and leave its lock behind), plus what
 * the inner client reads; the turn's marker goes to the command through the holder (TurnMarkVariable).
 */
export function gpuLockEnvironment(
  options: RunOptions,
  turn: number,
  mark?: string,
  base: NodeJS.ProcessEnv = process.env,
): NodeJS.ProcessEnv {
  const enclosing = enclosingMarkers(base);
  return {
    ...unmarkedEnvironment(base),
    // The markers around the turn, in a name no search matches: gpu-lock.js is not stopped by them, and the holder gives
    // them to the command inside the lock
    ...(enclosing.length > 0 ? { [TurnOuterVariable]: enclosing.join(",") } : {}),
    [InGpuLockVariable]: "1",
    [TurnVariable]: turn > 0 ? String(turn) : "",
    ...(mark !== undefined ? { [TurnMarkVariable]: mark } : {}),
    [CommandVariable]: options.command,
    [ShellVariable]: CommandShell.resolve(options.shell).name, // gpu-lock.js runs the inner client through cmd.exe
  };
}

/**
 * --gpu, once the turn came: runs this script again for the same command under gpu-lock.js, which then registers the
 * command's slots as a GPU holder (granted at once). Resolves to its exit like CommandShell.run; `onChild` receives
 * gpu-lock.js. `mode` "shared" takes one seat of the lock (--mode shared); anything else takes it exclusively. `mark`
 * is the turn's marker (TurnMarkVariable), which the command inside the lock carries.
 */
function runGpuLocked(
  options: RunOptions,
  weight: number,
  turn: number,
  mode: ShareMode,
  onChild: (child: ChildProcess) => void,
  mark?: string,
): Promise<ShellResult> {
  const innerArgs = [`"${process.execPath}"`, `"${EntryScript}"`, "run", "--weight", String(weight)];
  innerArgs.push("--port", String(options.port));
  if (options.timeoutMinutes > 0) {
    innerArgs.push("--timeout-minutes", String(options.timeoutMinutes));
  }
  innerArgs.push("--command-from-env");
  const env = gpuLockEnvironment(options, turn, mark);
  const args = gpuLockArguments(options, mode, innerArgs.join(" "));
  return new Promise((resolve) => {
    // Unix: its own process group, so that a cancel stops gpu-lock.js and everything under it (Windows: taskkill /T)
    const child = spawn(process.execPath, args, { stdio: "inherit", env, detached: process.platform !== "win32" });
    child.on("error", (error) => {
      prefix(`could not start gpu-lock.js: ${error.message}`);
      resolve({ code: 1, signaled: false });
    });
    if (child.pid !== undefined) {
      onChild(child);
    }
    child.on("close", (code, signal) => resolve({ code: code === null ? 1 : code, signaled: signal !== null }));
  });
}

/**
 * How a command's end is reported after a cancel may have reached it: the command's result decides. A command that
 * ended with 0 by itself succeeded, also when the cancel crossed its end (a killed command never ends with 0 without a
 * signal: Windows' taskkill /F ends it with 1, Unix a signal); any other end after a cancel is the cancel's.
 */
export function commandEnd(
  result: ShellResult & { timedOut?: boolean },
  cancelRequested: boolean,
): { exitCode: number; completed: boolean; cancelled: boolean } {
  const cancelled = cancelRequested && !(result.code === 0 && !result.signaled);
  return {
    exitCode: cancelled ? CancelledExitCode : result.code,
    completed: !result.signaled && !cancelled && result.timedOut !== true,
    cancelled,
  };
}

/**
 * The effects of a queued run: the scheduler connection, the command's process and the client process itself. The run
 * passes ProcessRunHost; the self-test passes a fake, so that it can drive a client in its own process.
 */
export interface RunHost {
  /** Connects to the scheduler, starting it when none listens (SchedulerLauncher.connectOrStart). */
  connect(): Promise<net.Socket>;
  /** Reports the end of a job to the next scheduler (SchedulerLauncher.reportEnd). */
  reportEnd(
    id: number,
    completed: boolean,
    exitCode: number,
    cancelled: boolean,
    reporter: { pid: number; queuedAt: number },
    quarantine?: QuarantineSummary,
  ): Promise<void>;
  /** Runs the command in the caller's shell (CommandShell.run). */
  runCommand(command: string, env: NodeJS.ProcessEnv, onChild: (child: ChildProcess) => void): Promise<ShellResult>;
  /** Syncs the worktree and runs the translated command on a configured remote Linux worker over SSH. */
  runRemoteCommand?(
    remote: RemoteSpec,
    plan: RemoteCommandPlan,
    onChild: (child: ChildProcess) => void,
    remoteRules?: ResolvedRemoteRules,
    signal?: AbortSignal,
    jobId?: number,
  ): Promise<RemoteRunResult>;
  /**
   * Runs the command under gpu-lock.js for a GPU turn (`turn`: the run's job id, 0 when unknown), on one seat of the
   * lock for `mode` "shared", else on all of them.
   */
  runUnderGpuLock(
    weight: number,
    turn: number,
    mode: ShareMode,
    onChild: (child: ChildProcess) => void,
    mark?: string,
  ): Promise<ShellResult>;
  /**
   * Stops the command: what runs under gpu-lock.js when `underGpuLock` (Windows), else the whole tree; with the
   * command's `marker` also the processes that left the tree.
   */
  stop(child: ChildProcess | null, underGpuLock: boolean, marker?: string): void;
  /** Ends the process (process.exit); a fake records the code and returns. */
  exit(code: number): void;
  onSignal(signal: NodeJS.Signals, handler: () => void): void;
}

/** The RunHost of a real run: the scheduler of the endpoint, the caller's shell, this process. */
export class ProcessRunHost implements RunHost {
  private readonly options: RunOptions;
  private readonly launcher: SchedulerLauncher;
  private exiting = false;

  constructor(options: RunOptions) {
    this.options = options;
    this.launcher = new SchedulerLauncher(options);
  }

  connect(): Promise<net.Socket> {
    return this.launcher.connectOrStart();
  }

  reportEnd(
    id: number,
    completed: boolean,
    exitCode: number,
    cancelled: boolean,
    reporter: { pid: number; queuedAt: number },
    quarantine?: QuarantineSummary,
  ): Promise<void> {
    return this.launcher.reportEnd(id, completed, exitCode, cancelled, reporter, quarantine);
  }

  runCommand(command: string, env: NodeJS.ProcessEnv, onChild: (child: ChildProcess) => void): Promise<ShellResult> {
    return CommandShell.resolve(this.options.shell).run(command, env, onChild);
  }

  runRemoteCommand(
    remote: RemoteSpec,
    plan: RemoteCommandPlan,
    onChild: (child: ChildProcess) => void,
    remoteRules?: ResolvedRemoteRules,
    signal?: AbortSignal,
    jobId?: number,
  ): Promise<RemoteRunResult> {
    return executeRemotePlan(remote, plan, onChild, undefined, remoteRules, signal, jobId);
  }

  runUnderGpuLock(
    weight: number,
    turn: number,
    mode: ShareMode,
    onChild: (child: ChildProcess) => void,
    mark?: string,
  ): Promise<ShellResult> {
    return runGpuLocked(this.options, weight, turn, mode, onChild, mark);
  }

  stop(child: ChildProcess | null, underGpuLock: boolean, marker?: string): void {
    if (underGpuLock && process.platform === "win32" && child !== null) {
      // Stop what runs under gpu-lock.js, not gpu-lock.js itself (taskkill /F would leave its lock behind): it then
      // releases the lock and ends
      // Tracked as a whole: its first step reads the process table, which can take a while, and exit() waits for it
      void ProcessTable.track(stopUnder(child, marker));
    } else {
      ProcessTable.killChild(child, marker);
    }
  }

  exit(code: number): void {
    if (this.exiting) {
      return; // the first code stands
    }
    if (!ProcessTable.hasPending()) {
      process.exit(code);
    } else {
      // A stop that has work left (a SIGKILL that waits for its grace, a search for marked processes) finishes it first.
      // QueuedRun is done by then (finish ran once), so what runs meanwhile only closes sockets.
      this.exiting = true;
      void ProcessTable.settled().then(() => process.exit(code));
    }
  }

  onSignal(signal: NodeJS.Signals, handler: () => void): void {
    process.on(signal, handler);
  }
}
