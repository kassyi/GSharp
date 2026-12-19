// The scheduler's watch on the memory that build servers hold outside the job budgets: loads what the plugins say about
// their holders (plugins/<name>/memory-holder.ts), runs the sampler (Windows only) and keeps the tracker up to date. It
// only observes; the memory headroom of the scheduler reads the tracker (server.ts). Every failure is logged and ends
// the watch, never the scheduler.

import * as fs from "node:fs";
import * as path from "node:path";
import { pathToFileURL } from "node:url";
import type { QueueConfig } from "./config.ts";
import { MemoryWatchVariable } from "./constants.ts";
import { errorMessage } from "./history.ts";
import { MemorySampler, isSafeProcessName, type SamplerOptions } from "./memory-sampler.ts";
import { MemoryTracker, type TrackedJob } from "./memory-tracker.ts";
import type { ExternalMemoryHolder } from "./plugin-api.ts";
import {
  DefaultImportTimeoutMs,
  DefaultPluginsRoot,
  importWithTimeout,
  isPlainObject,
  resolvePluginFolder,
} from "./plugin-checks-runner.ts";

/** The file of a plugin folder that names its external memory holder (default export: ExternalMemoryHolder). */
export const MemoryHolderFile = "memory-holder.ts";

/** The holder as a plugin offers it, or the reason it cannot be used. */
export function validateHolder(value: unknown): ExternalMemoryHolder | string {
  if (!isPlainObject(value)) {
    return "no default export object";
  }
  const { name, processNames, identify } = value;
  if (typeof name !== "string" || name === "" || /[\s:]/.test(name)) {
    return "name must be a word without spaces or colons";
  }
  if (
    !Array.isArray(processNames) ||
    processNames.length === 0 ||
    !processNames.every((item) => typeof item === "string" && isSafeProcessName(item))
  ) {
    return "processNames must be a list of plain process names";
  }
  const own = new Set(processNames.map((item: string) => item.toLowerCase()));
  const budgeted = value["budgetedProcessNames"];
  if (
    budgeted !== undefined &&
    !(
      Array.isArray(budgeted) &&
      budgeted.every((item) => typeof item === "string" && isSafeProcessName(item) && !own.has(item.toLowerCase()))
    )
  ) {
    return "budgetedProcessNames must be a list of plain process names that processNames does not have";
  }
  if (typeof identify !== "function") {
    return "identify must be a function";
  }
  if (value["buildRoot"] !== undefined && typeof value["buildRoot"] !== "function") {
    return "buildRoot must be a function when given";
  }
  return value as unknown as ExternalMemoryHolder;
}

/** The process names the sampler reads for the holders: their own and those that a test budget counts. */
export function sampledNames(holders: readonly ExternalMemoryHolder[]): string[] {
  return [...new Set(holders.flatMap((holder) => [...holder.processNames, ...(holder.budgetedProcessNames ?? [])]))];
}

/** The holders the plugins of the configuration offer; a plugin whose file fails is logged and left out. */
export async function loadHolders(
  config: QueueConfig,
  configRoot: string,
  log: (text: string) => void,
  pluginsRoot = DefaultPluginsRoot,
): Promise<ExternalMemoryHolder[]> {
  const holders: ExternalMemoryHolder[] = [];
  for (const entry of config.plugins) {
    const folder = resolvePluginFolder(entry.name, configRoot, pluginsRoot);
    const file = folder === null ? null : path.join(folder, MemoryHolderFile);
    if (file === null || !fs.existsSync(file)) {
      continue;
    }
    try {
      const loaded = await importWithTimeout(pathToFileURL(fs.realpathSync.native(file)).href, DefaultImportTimeoutMs);
      const holder = validateHolder(isPlainObject(loaded) ? loaded.default : undefined);
      if (typeof holder === "string") {
        log(`memory: plugin ${entry.name} offers no usable holder (${holder}); skipping`);
      } else if (holders.some((other) => other.name === holder.name)) {
        log(`memory: plugin ${entry.name} offers holder ${holder.name} again; skipping`);
      } else {
        holders.push(holder);
      }
    } catch (error) {
      log(`memory: plugin ${entry.name} holder failed to load: ${errorMessage(error)}; skipping`);
    }
  }
  return holders;
}

export interface MemoryWatchOptions {
  config: QueueConfig;
  configRoot: string;
  log: (text: string) => void;
  /** The jobs that run now (the scheduler's running list). */
  running: () => readonly TrackedJob[];
  /** A self-test starts a stand-in for the PowerShell child and shortens the waits. */
  sampler?: Pick<SamplerOptions, "spawnChild" | "periodMs" | "restartMs" | "silentMs">;
  pluginsRoot?: string;
  /** Run on any platform (a self-test of the wiring with a stand-in child). */
  anyPlatform?: boolean;
  /** serve --no-memory-watch: never start the sampler. */
  disabled?: boolean;
}

/** The watch: the tracker the server reads, and the sampler that feeds it once `start` has found a holder. */
export class MemoryWatch {
  readonly tracker: MemoryTracker;
  private readonly options: MemoryWatchOptions;
  private sampler: MemorySampler | null = null;
  private stopped = false;

  constructor(options: MemoryWatchOptions) {
    this.options = options;
    this.tracker = new MemoryTracker(options.log);
  }

  /** True while a sampler child runs. */
  get active(): boolean {
    return this.sampler?.running ?? false;
  }

  /** Loads the holders and starts the sampler: Windows only, not with CURIUS_JOB_QUEUE_MEMORY_WATCH=0 or --no-memory-watch. */
  async start(): Promise<void> {
    const { options } = this;
    if (
      options.disabled === true ||
      (process.platform !== "win32" && options.anyPlatform !== true) ||
      process.env[MemoryWatchVariable] === "0"
    ) {
      return;
    }
    try {
      const holders = await loadHolders(options.config, options.configRoot, options.log, options.pluginsRoot);
      if (holders.length === 0 || this.stopped) {
        return;
      }
      this.tracker.setHolders(holders);
      const names = sampledNames(holders);
      this.sampler = new MemorySampler({
        names,
        log: options.log,
        onSample: (sample) => this.tracker.ingest(sample, options.running()),
        ...options.sampler,
      });
      this.sampler.start();
      options.log(`memory: sampling ${names.join(", ")} for ${holders.map((holder) => holder.name).join(", ")}`);
    } catch (error) {
      options.log(`memory: the watch could not start: ${errorMessage(error)}`);
    }
  }

  stop(): void {
    this.stopped = true;
    this.sampler?.stop();
    this.sampler = null;
  }
}
