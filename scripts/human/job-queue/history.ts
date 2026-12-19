// The run times of earlier commands, kept on disk, so that the scheduler can order, backfill and forecast by them.

import * as fs from "node:fs";
import * as path from "node:path";
import { CompileMemoryDecay, HistoryCommands, HistoryRunsPerCommand, LongestRunMs } from "./constants.ts";
import { AccuracyLog, FallbackIndex, type EstimateLevel } from "./estimate-fallback.ts";
import { commandKeys, type CommandKeys, type KeyContext } from "./estimate-key.ts";
import type { Estimate } from "./scheduler.ts";

interface HistoryEntry {
  runs: number[];
  lastUsed: number;
  /** The keys of the fallback, made when the run was recorded; absent from a history of an older version. */
  keys?: CommandKeys;
  /** The learned compile memory in MB (learnCompileMb); absent until a run with a measured compiler server ended. */
  compileMb?: number;
}

/** Where the compile memory of a command came from: its own entry, a fallback level, the largest learned, or the config. */
export type CompileMemoryFrom = EstimateLevel | "largest" | "default";

export interface CompileMemory {
  mb: number;
  from: CompileMemoryFrom;
}

/** The most compile memory one entry may carry (a damaged file's value beyond it is dropped), in MB. */
export const LargestCompileMb = 1_000_000;

/**
 * The learned compile memory after a run that measured `sampleMb`: a larger sample is taken at once, a smaller one moves
 * the value by CompileMemoryDecay of the distance (so one cheap run does not forget what a full compile needs).
 * `mayLower` false (a run that failed, which often stops before the whole compile): a smaller sample leaves the value.
 */
export function learnCompileMb(previous: number | undefined, sampleMb: number, mayLower = true): number {
  if (previous === undefined || sampleMb > previous) {
    return sampleMb;
  }
  if (!mayLower) {
    return previous;
  }
  return previous + CompileMemoryDecay * (sampleMb - previous);
}

/**
 * The last runs of each command text that ran to the end (not cancelled, not lost), in <state dir>/history.json, with a
 * second copy of the next job id for when jobs-<port>.json is lost.
 */
export class RunHistory {
  readonly file: string;
  readonly log: (text: string) => void;
  /**
   * Keyed by command text: a plain object without a prototype, so that "constructor" or "__proto__" stay plain keys.
   */
  commands: Record<string, HistoryEntry> = Object.create(null) as Record<string, HistoryEntry>;
  nextId = 1;
  readonly accuracy: AccuracyLog;
  private readonly _fallback: FallbackIndex;

  constructor(file: string, log: (text: string) => void, accuracyFile?: string) {
    this.file = file;
    this.log = log;
    this.accuracy = new AccuracyLog(accuracyFile ?? path.join(path.dirname(file), "accuracy.json"), log);
    this._fallback = new FallbackIndex(this.commands);
    try {
      // Keep only well-formed entries, so that a damaged file costs its records, never the scheduler
      const saved: unknown = JSON.parse(fs.readFileSync(file, "utf8"));
      const record = isObject(saved) ? saved : null;
      const commands = record !== null && isObject(record.commands) ? record.commands : null;
      if (commands !== null) {
        for (const [key, entry] of Object.entries(commands)) {
          const runs = isObject(entry) && Array.isArray(entry.runs) ? (entry.runs as unknown[]) : [];
          const valid = runs.filter(isRunTime).slice(-HistoryRunsPerCommand);
          if (valid.length > 0) {
            const lastUsed = isObject(entry) && Number.isFinite(entry.lastUsed) ? (entry.lastUsed as number) : 0;
            const keys = isObject(entry) ? readKeys(entry.keys) : undefined;
            const compileMb = isObject(entry) ? readCompileMb(entry.compileMb) : undefined;
            this.commands[key] = {
              runs: valid,
              lastUsed,
              ...(keys !== undefined ? { keys } : {}),
              ...(compileMb !== undefined ? { compileMb } : {}),
            };
          }
        }
      }
      const nextId = record !== null ? record.nextId : undefined;
      if (typeof nextId === "number" && Number.isInteger(nextId) && nextId > 0) {
        this.nextId = nextId;
      }
    } catch (error) {
      if (errorCode(error) !== "ENOENT") {
        log(`could not read ${file}: ${errorMessage(error)}`);
      }
    }
  }

  static key(command: string): string {
    return command.trim().replace(/\s+/g, " ");
  }

  /** The median and the longest of the command's recorded runs, or null when it has none. */
  estimate(command: string): Estimate | null {
    const entry = this.commands[RunHistory.key(command)];
    if (entry === undefined || entry.runs.length === 0) {
      return null;
    }
    const runs = [...entry.runs].sort((a, b) => a - b);
    const middle = runs.length >> 1;
    const typicalMs =
      runs.length % 2 === 1 ? (runs[middle] as number) : ((runs[middle - 1] as number) + (runs[middle] as number)) / 2;
    return { typicalMs, longestMs: runs[runs.length - 1] as number };
  }

  /**
   * The estimate of a command: its own runs, else those of similar commands (same text without redirections, paths and
   * the like; same shape; same kinds of step), else null. `from` says which.
   */
  estimateWithFallback(
    command: string,
    context: KeyContext,
    keys?: CommandKeys,
  ): (Estimate & { from: EstimateLevel }) | null {
    const own = this.estimate(command);
    return own !== null ? { ...own, from: "exact" } : this._fallback.lookup(command, context, keys);
  }

  /**
   * The compile memory of a command in MB: its own learned value, else the median of the similar commands' (the
   * fallback levels), else the largest value learned for any command, else `unknownMb`.
   */
  compileMemory(command: string, context: KeyContext, unknownMb: number, keys?: CommandKeys): CompileMemory {
    const own = this.commands[RunHistory.key(command)]?.compileMb;
    if (own !== undefined) {
      return { mb: own, from: "exact" };
    }
    const similar = this._fallback.lookupValue(command, context, (entry) => entry.compileMb, keys);
    if (similar !== null) {
      return { mb: similar.value, from: similar.from };
    }
    const learned = Object.values(this.commands)
      .map((entry) => entry.compileMb)
      .filter((value): value is number => value !== undefined);
    return learned.length > 0 ? { mb: Math.max(...learned), from: "largest" } : { mb: unknownMb, from: "default" };
  }

  /**
   * `context`: the directory and worktree the command ran in, in which its keys are made (none: paths as written).
   * `compileSampleMb`: how far the compiler server of its worktree grew while it ran (absent: nothing was measured).
   * `compileMayLower`: false for a run that did not succeed, whose sample may raise the learned value but not lower it.
   */
  record(
    command: string,
    ms: number,
    nextId = this.nextId,
    now = Date.now(),
    context: KeyContext = { cwd: "", worktree: "" },
    keys?: CommandKeys,
    compileSampleMb?: number,
    compileMayLower = true,
  ): void {
    this.nextId = Math.max(this.nextId, nextId);
    const key = RunHistory.key(command);
    const entry = this.commands[key] ?? { runs: [], lastUsed: 0 };
    entry.runs = entry.runs.concat(Math.min(Math.round(ms), LongestRunMs)).slice(-HistoryRunsPerCommand);
    entry.lastUsed = now;
    entry.keys = keys ?? entry.keys ?? commandKeys(command, context);
    if (compileSampleMb !== undefined && Number.isFinite(compileSampleMb) && compileSampleMb >= 0) {
      entry.compileMb = learnCompileMb(entry.compileMb, Math.min(compileSampleMb, LargestCompileMb), compileMayLower);
    }
    this.commands[key] = entry;
    this._fallback.invalidate();
    const commandNames = Object.keys(this.commands);
    if (commandNames.length > HistoryCommands) {
      const lastUsed = (name: string): number => (this.commands[name] as HistoryEntry).lastUsed;
      commandNames
        .sort((a, b) => lastUsed(a) - lastUsed(b))
        .slice(0, commandNames.length - HistoryCommands)
        .forEach((old) => delete this.commands[old]);
      this._fallback.invalidate();
    }
    const temporary = `${this.file}.${process.pid}.tmp`;
    try {
      fs.mkdirSync(path.dirname(this.file), { recursive: true });
      fs.writeFileSync(temporary, JSON.stringify({ nextId: this.nextId, commands: this.commands }));
      replaceFile(temporary, this.file);
    } catch (error) {
      this.log(`could not write ${this.file}: ${errorMessage(error)}`);
      fs.rmSync(temporary, { force: true });
    }
  }
}

/**
 * Renames `from` over `to`. Windows refuses to replace a file that another process has open (a reader, a virus
 * scanner): retry briefly.
 */
export function replaceFile(from: string, to: string): void {
  for (let attempt = 1; ; attempt++) {
    try {
      fs.renameSync(from, to);
      return;
    } catch (error) {
      const code = errorCode(error);
      if (attempt >= 10 || (code !== "EPERM" && code !== "EACCES" && code !== "EBUSY")) {
        throw error;
      }
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20 * attempt);
    }
  }
}

/** The stored keys of an entry, or undefined when they are missing or damaged (they are then made from the text). */
function readKeys(value: unknown): CommandKeys | undefined {
  return isObject(value) &&
    typeof value.normalized === "string" &&
    typeof value.shape === "string" &&
    typeof value.kind === "string"
    ? { normalized: value.normalized, shape: value.shape, kind: value.kind }
    : undefined;
}

/** The stored compile memory of an entry, or undefined when it is missing or damaged (an older history has none). */
function readCompileMb(value: unknown): number | undefined {
  return typeof value === "number" && Number.isFinite(value) && value >= 0 && value <= LargestCompileMb
    ? value
    : undefined;
}

function isRunTime(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value) && value >= 0 && value <= LongestRunMs;
}

export function isObject(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

export function errorCode(error: unknown): string | undefined {
  return isObject(error) && typeof error.code === "string" ? error.code : undefined;
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
