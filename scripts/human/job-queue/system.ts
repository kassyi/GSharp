// What the job queue reads and changes outside itself: the state directory, and the processes of the machine
// (ProcessTable: a snapshot of the Windows processes, liveness, stopping a process tree).

import * as fs from "node:fs";
import * as path from "node:path";
import { spawn, spawnSync, type ChildProcess } from "node:child_process";
import { createRequire } from "node:module";
import {
  KeepBuildServersWarmVariable,
  KillGraceMs,
  MemoryHeadroomVariable,
  MemoryVariable,
  MemoryWatchVariable,
  PolicyVariable,
  PortVariable,
  SlotsVariable,
  StateDirectoryVariable,
} from "./constants.ts";
import { findMarkedProcesses, stopMarkedWindows } from "./command-marker.ts";
import { errorCode, errorMessage } from "./history.ts";
import type { MainCheckoutModule, ProcessEntry, ProcessLivenessModule } from "./lib/types.ts";

const require = createRequire(import.meta.url);
const { mainCheckout } = require("./lib/main-checkout.js") as MainCheckoutModule;
const {
  WindowsProcessQuery,
  isGone,
  parseProcessTable,
  commandProcesses: commandProcessesHelper,
} = require("./lib/process-liveness.js") as ProcessLivenessModule;

/** Writes a line to stderr, marked as the queue's own output among the command's. */
export function prefix(text: string): void {
  process.stderr.write(`[job-queue] ${text}\n`);
}

/** What a client starts the scheduler from: the entry script and the config path it passes. */
export interface SchedulerFiles {
  script: string;
  configPath: string;
}

/**
 * The files a client starts the scheduler from. The scheduler every checkout shares (no state directory of its own set)
 * runs the main checkout's code and config, whichever worktree's client starts it: otherwise a client of an old branch
 * would bring the old scheduler back each time the shared one exits idle. A private state directory (the self-test)
 * keeps the client's own files, and so does a config path that is neither this checkout's default one nor the main
 * checkout's, or a main checkout without the script.
 */
export function schedulerFiles(input: {
  ownRoot: string;
  mainRoot: string;
  privateState: boolean;
  configPath: string;
  exists: (file: string) => boolean;
}): SchedulerFiles {
  const ownScript = path.join(input.ownRoot, "scripts", "human", "job-queue.js");
  const own = { script: ownScript, configPath: input.configPath };
  const mainScript = path.join(input.mainRoot, "scripts", "human", "job-queue.js");
  if (input.privateState || worktreeKey(input.mainRoot) === worktreeKey(input.ownRoot) || !input.exists(mainScript)) {
    return own;
  }
  const ownConfig = path.join(input.ownRoot, "job-queue.config.json");
  const mainConfig = path.join(input.mainRoot, "job-queue.config.json");
  const configKey = worktreeKey(input.configPath);
  if (configKey === "" || configKey === worktreeKey(ownConfig) || configKey === worktreeKey(mainConfig)) {
    return { script: mainScript, configPath: input.exists(mainConfig) ? mainConfig : "" };
  }
  return own;
}

/** schedulerFiles for this client: its checkout, the main checkout and the state directory it uses. */
export function currentSchedulerFiles(configPath: string): SchedulerFiles {
  const ownRoot = path.resolve(import.meta.dirname, "..", "..", "..");
  return schedulerFiles({
    ownRoot,
    mainRoot: mainCheckout(import.meta.dirname, ownRoot),
    privateState: Boolean(process.env[StateDirectoryVariable]),
    configPath,
    exists: (file) => fs.existsSync(file),
  });
}

/** Queue overrides under the former project name, each with the name that replaced it. */
const FormerQueueVariables = [
  ["GSHARP_JOB_QUEUE_STATE_DIR", StateDirectoryVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_PORT", PortVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_SLOTS", SlotsVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_MEMORY_MB", MemoryVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_POLICY", PolicyVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_MEMORY_WATCH", MemoryWatchVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_MEMORY_HEADROOM", MemoryHeadroomVariable], // curius-rename: keep
  ["GSHARP_JOB_QUEUE_REMOTE_WARM_SERVERS", KeepBuildServersWarmVariable], // curius-rename: keep
] as const;

/**
 * The refusal when a queue override is still set under the former project name, or null. The client reads only the
 * new names, so it would otherwise ignore the override and join the main checkout's scheduler.
 */
export function formerQueueVariableError(env: Readonly<NodeJS.ProcessEnv> = process.env): string | null {
  for (const [former, current] of FormerQueueVariables) {
    const value = env[former];
    if (value !== undefined && value !== "") {
      return `${former} is set, but Curius reads ${current}. Rename the variable to ${current}.`;
    }
  }
  return null;
}

/**
 * The main checkout's tmp/job-queue, whichever worktree runs the script (as gpu-lock.js finds its lock);
 * CURIUS_JOB_QUEUE_STATE_DIR overrides it (self-test).
 */
export function resolveStateDirectory(): string {
  const configured = process.env[StateDirectoryVariable];
  if (configured) {
    return path.resolve(configured);
  }
  const fallbackRoot = path.resolve(import.meta.dirname, "..", "..", "..");
  const base = mainCheckout(import.meta.dirname, fallbackRoot);
  return path.join(base, "tmp", "job-queue");
}

/**
 * A directory as the key of the scheduler's round-robin: absolute, and on Windows in one letter case (git prints
 * `P:/x`, a shell may be in `p:\x`). An empty directory stays empty.
 */
export function worktreeKey(directory: string): string {
  if (directory === "") {
    return "";
  }
  const resolved = path.resolve(directory);
  return process.platform === "win32" ? resolved.toLowerCase() : resolved;
}

/** The root of the worktree that holds `directory` (git rev-parse --show-toplevel), or the directory itself. */
export function resolveWorktree(directory: string): string {
  const git = spawnSync("git", ["rev-parse", "--show-toplevel"], {
    cwd: directory,
    encoding: "utf8",
    windowsHide: true,
  });
  const top = !git.error && git.status === 0 ? git.stdout.trim() : "";
  return worktreeKey(top !== "" ? top : directory);
}

export type ProcessInfo = ProcessEntry;

/** The processes of the machine: a snapshot read on Windows, and the liveness and stopping of processes anywhere. */
export class ProcessTable {
  /** pid -> { ppid, created } */
  readonly processes: ReadonlyMap<number, ProcessInfo>;

  constructor(processes: ReadonlyMap<number, ProcessInfo>) {
    this.processes = processes;
  }

  /**
   * Windows: reads every process as pid -> { ppid, created } through PowerShell, without blocking the scheduler.
   * Resolves to null when the query fails or looks incomplete; callers then treat commands as alive.
   */
  static query(): Promise<ProcessTable | null> {
    return new Promise((resolve) => {
      let output = "";
      const query = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", WindowsProcessQuery], {
        windowsHide: true,
      });
      const timer = setTimeout(() => query.kill(), 60000);
      query.stdout.setEncoding("utf8");
      query.stdout.on("data", (chunk: string) => (output += chunk));
      query.on("error", () => resolve(null));
      query.on("close", (code) => {
        clearTimeout(timer);
        if (code !== 0) {
          resolve(null);
          return;
        }
        const processes = parseProcessTable(output);
        resolve(processes.has(process.pid) ? new ProcessTable(processes) : null);
      });
    });
  }

  /** The processes whose parent is `pid`. */
  childrenOf(pid: number | undefined): number[] {
    return [...this.processes].filter(([, info]) => info.ppid === pid).map(([child]) => child);
  }

  /**
   * The live processes that belong to a command started as `pid` at `spawnedAt`: the shell itself and its direct
   * children (Win32_Process keeps a dead parent's pid in ParentProcessId; when the client dies, Windows ends the shell
   * but not what it started). Creation times exclude processes that only reuse the pid.
   */
  commandProcesses(pid: number, spawnedAt: number): number[] {
    return commandProcessesHelper(this.processes, pid, spawnedAt);
  }

  /** True unless the process is known to be gone. EPERM means alive. */
  static isAlive(pid: number): boolean {
    return Number.isInteger(pid) && pid > 0 && ProcessTable.signalZero(pid);
  }

  /** Unix: true unless the command's process group is known to be gone. EPERM means alive. */
  static isGroupAlive(pid: number): boolean {
    return Number.isInteger(pid) && pid > 0 && ProcessTable.signalZero(-pid);
  }

  private static signalZero(target: number): boolean {
    if (!Number.isInteger(target) || target === 0) {
      return false;
    }
    return !isGone(target);
  }

  /** SIGKILL escalations and marker searches that a stop started and that have not finished (see `settled`). */
  private static readonly pending = new Set<Promise<void>>();

  /** Registers work that a stop started, so that `settled` waits for it. */
  static track(work: Promise<void>): Promise<void> {
    // A stop that fails says so and is done: it never stays pending, so that a client that waits for it still exits
    const entry = work.catch((error: unknown) =>
      prefix(`a stop of the command did not finish: ${errorMessage(error)}`),
    );
    ProcessTable.pending.add(entry);
    void entry.finally(() => ProcessTable.pending.delete(entry));
    return entry;
  }

  /**
   * Stops a process and everything it started (Unix: its process group, which the command leads). With the `marker` of
   * its job (command-marker.ts) it also stops the processes that left the tree: on Windows the msys and WSL processes
   * that taskkill /T does not reach (a search that runs on, see `settled`), on Linux the ones that called setsid.
   * Unix: SIGTERM first, SIGKILL for what is left after KillGraceMs.
   */
  static killTree(pid: number | undefined, marker?: string): void {
    ProcessTable.killTrees(pid === undefined ? [] : [pid], marker);
  }

  /**
   * killTree for several roots of one command: every root is stopped first (Unix: the SIGTERM of each process group),
   * and only then one search for the marker, which leaves the members of every root's group to their grace.
   */
  static killTrees(pids: readonly number[], marker?: string): void {
    const roots = pids.filter((pid) => Number.isInteger(pid) && pid > 0);
    if (roots.length === 0) {
      return;
    }
    if (process.platform === "win32") {
      for (const pid of roots) {
        spawnSync("taskkill", ["/PID", String(pid), "/T", "/F"], { stdio: "ignore", windowsHide: true });
      }
      if (marker !== undefined) {
        void ProcessTable.killMarked([marker]);
      }
      return;
    }
    for (const pid of roots) {
      try {
        process.kill(-pid, "SIGTERM");
      } catch (error) {
        if (errorCode(error) !== "ESRCH") {
          prefix(`could not stop the command's process group ${pid}: ${errorMessage(error)}`);
        }
      }
    }
    if (marker !== undefined) {
      // Outside every root's group the SIGTERM did not reach them, and nothing waits for them: no grace
      ProcessTable.killMarkedProcesses(findMarkedProcesses([marker]).filter((found) => !roots.includes(found.pgid)));
    }
    ProcessTable.track(
      new Promise<void>((resolve) => {
        setTimeout(() => {
          ProcessTable.escalate(roots, marker);
          resolve();
        }, KillGraceMs);
      }),
    );
  }

  /**
   * Stops every process that carries one of the markers, whether or not it is in the command's process tree (the shared
   * build servers excepted). Never blocks the event loop; resolves once the search has finished.
   */
  static killMarked(markers: readonly string[]): Promise<void> {
    if (process.platform !== "win32") {
      ProcessTable.killMarkedProcesses(findMarkedProcesses(markers));
      return Promise.resolve();
    }
    return ProcessTable.track(
      stopMarkedWindows(markers, prefix).then((stopped) => {
        if (stopped > 0) {
          prefix(`stopped ${stopped} process(es) of the command that its process tree did not lead to`);
        }
      }),
    );
  }

  /** True while a stop has work that is not done: a SIGKILL that waits for its grace, a search for marked processes. */
  static hasPending(): boolean {
    return ProcessTable.pending.size > 0;
  }

  /** Resolves once every SIGKILL escalation and marker search that a stop started is done; a process that ends waits for it. */
  static async settled(): Promise<void> {
    while (ProcessTable.pending.size > 0) {
      await Promise.allSettled([...ProcessTable.pending]);
    }
  }

  /** Unix: after the grace, SIGKILL for the groups that are still alive and for the marked processes left. */
  private static escalate(pids: readonly number[], marker: string | undefined): void {
    for (const pid of pids) {
      if (ProcessTable.isGroupAlive(pid)) {
        prefix(`the command's process group ${pid} ignored SIGTERM for ${KillGraceMs} ms; sending SIGKILL`);
        ProcessTable.signal(-pid, "SIGKILL");
      }
    }
    if (marker !== undefined) {
      ProcessTable.killMarkedProcesses(findMarkedProcesses([marker]));
    }
  }

  private static killMarkedProcesses(found: readonly { pid: number }[]): void {
    for (const { pid } of found) {
      ProcessTable.signal(pid, "SIGKILL");
    }
    if (found.length > 0) {
      prefix(`stopped ${found.length} process(es) of the command that its process group did not hold`);
    }
  }

  private static signal(target: number, signal: NodeJS.Signals): void {
    try {
      process.kill(target, signal);
    } catch (error) {
      if (errorCode(error) !== "ESRCH") {
        prefix(`could not send ${signal} to ${target}: ${errorMessage(error)}`);
      }
    }
  }

  static killChild(child: ChildProcess | null, marker?: string): void {
    if (child !== null && child.exitCode === null) {
      ProcessTable.killTree(child.pid, marker);
    }
  }
}
