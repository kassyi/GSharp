// The scheduler process (JobServer): listens on 127.0.0.1, keeps the jobs, grants slots through Scheduler, records
// run times and outcomes, and keeps the slot of a lost client until its command has exited. The connections and the
// handlers of their messages are in server-connection.ts and server-*-messages.ts, the state file in server-store.ts.

import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import {
  DefaultCompilerReserveMb,
  DefaultCompilerUnknownMb,
  ForecastNoticeMs,
  IdleExitMs,
  KeptOutcomes,
  OrphanPollMs,
  ProtocolVersion,
  RegrantMs,
  StartupGraceMs,
  UnknownTypicalMs,
  type Policy,
} from "./constants.ts";
import { loadConfig, type QueueConfig } from "./config.ts";
import { differingNames } from "./environment-hash.ts";
import type { EstimateLevel } from "./estimate-fallback.ts";
import { RunHistory, type CompileMemory } from "./history.ts";
import {
  compilesField,
  idField,
  keysField,
  markField,
  memoryMbField,
  numberField,
  offloadField,
  optionalNumberField,
  placesField,
  quarantineField,
  remoteField,
  resourceField,
  send,
  shareField,
  shareReasonField,
  type Incoming,
  type Outcome,
  type Outlook,
  type QuarantineSummary,
  type ServerMessage,
} from "./protocol.ts";
import { MachineProfile } from "./machine.ts";
import { MemoryWatch } from "./memory-watch.ts";
import { remoteSpecsFromConfig } from "./remote/spec.ts";
import { resourceOf, specsFromConfig, usageOf } from "./resources.ts";
import { Scheduler, type Estimate, type Expected, type MemoryHeadroom } from "./scheduler.ts";
import { Connection } from "./server-connection.ts";
import type { ServerJob } from "./server-job.ts";
import { cancelTargets, type Phase } from "./server-job-state.ts";
import { commandProcesses, DetachedObserver } from "./server-observe.ts";
import { describeProbe, ProbeRunner } from "./server-probe.ts";
import { JobStore } from "./server-store.ts";
import { ProcessTable, resolveStateDirectory, worktreeKey } from "./system.ts";
import { formatJobId } from "./job-id.ts";

/** The environments kept for the comparison (environmentChange): one per command and worktree, the newest. */
const KeptEnvironments = 500;
/** The differing names a log line lists; more are counted. */
const MaxDifferingNames = 20;

export interface ServeOptions {
  slots: number;
  /** The memory pool for test runs, in MB. */
  memoryMb: number;
  policy: Policy;
  port: number;
  /** '' for the default (resolveStateDirectory); a scheduler started through WMI gets it on its command line. */
  stateDir: string;
  /** Optional explicit path to job-queue.config.json (--config). */
  configPath?: string;
  /** The shared slots of the "gpu" resource (--gpu-slots); absent or 0: the configuration's. */
  gpuSlots?: number;
  /** Samples no build servers (--no-memory-watch; CURIUS_JOB_QUEUE_MEMORY_WATCH=0 does it for an inheriting scheduler). */
  noMemoryWatch?: boolean;
  /**
   * The memory the machine has free now, in MB: the memory headroom of the scheduler reads it. Absent: no headroom (a job
   * is granted by the slots and the test pool alone), as in the self-test's in-process schedulers; the serve command
   * gives the machine's own (machineAvailableMb) unless --no-memory-headroom or CURIUS_JOB_QUEUE_MEMORY_HEADROOM=0.
   */
  availableMb?: () => number;
  /** Where the log lines go; stdout (server.log) by default. The self-test's in-process schedulers drop them. */
  log?: (text: string) => void;
}

/** The memory the machine has free now, in MB. */
export function machineAvailableMb(): number {
  return process.availableMemory() / 1048576;
}

export function serve(options: ServeOptions): void {
  new JobServer(options).start();
}

/** The share of a GPU turn on its `grant` line: `shared` or `exclusive`, with its reason in parentheses when known. */
function shareFlag(job: ServerJob): string {
  const share = job.share === "shared" ? "shared" : "exclusive";
  return job.shareReason !== undefined ? `${share}(${job.shareReason})` : share;
}

/** The scheduler process: the job table, the outcomes, the settle step, the timers and the TCP server. */
export class JobServer {
  readonly options: ServeOptions;
  readonly config: QueueConfig;
  readonly scheduler: Scheduler<ServerJob>;
  readonly history: RunHistory;
  /** Per-remote run-time histories (history-remote-<name>.json + accuracy-remote-<name>.json), separate from local. */
  readonly remoteHistories = new Map<string, RunHistory>();
  private readonly stateDirectory: string;
  readonly store: JobStore;
  private readonly legacyTestPattern: RegExp | null;
  nextId: number;
  idleSince = Date.now();
  /**
   * Every job record without a final outcome, by id: the one index of the jobs (the scheduler's lists hold the waiting
   * and running ones). An id is here or in `outcomes`, never in both.
   */
  readonly records = new Map<number, ServerJob>();
  /** How the jobs that ended went, oldest first, for --after (also across a restart, through jobs-<port>.json). */
  readonly outcomes = new Map<number, Outcome>();
  /** Quarantine summaries of ended remote jobs, bounded to KeptOutcomes (also across restarts). */
  readonly quarantines = new Map<number, QuarantineSummary>();
  /** The connections waiting for a job to end (await, wait). */
  readonly awaiters = new Map<number, net.Socket[]>();
  /**
   * Connections that asked to await a job during the startup grace (a start without a current state file), when it
   * may not have re-registered yet.
   */
  readonly pendingAwaits: { socket: net.Socket; id: number }[] = [];
  /** Set by stop: the connections that close from then on were ended by the stop itself. */
  stopping = false;
  /** Ends, frees or keeps the records whose client is away, on what the processes show (server-observe.ts). */
  readonly observer: DetachedObserver;
  readonly server: net.Server;
  /**
   * The environment of the last job queued per command and worktree (environment-hash.ts), in memory only and at most
   * KeptEnvironments of them, for the log line that says which variables differ from the run before.
   */
  readonly environments = new Map<string, { id: number; keys: Record<string, string> }>();
  /** Measures what a second shared turn needs (server-probe.ts); stopped with the scheduler. */
  readonly probes = new ProbeRunner();
  /** Watches the build servers and test hosts (memory-watch.ts) for the headroom; runs as long as the scheduler. */
  readonly memory: MemoryWatch;

  constructor(options: ServeOptions) {
    this.options = options;
    // Several schedulers may write to one log for a moment (one stopping, the next starting): tag each line
    this.log =
      options.log ??
      ((text: string): void => void process.stdout.write(`${new Date().toISOString()} [${process.pid}] ${text}\n`));
    const stateDirectory = options.stateDir || resolveStateDirectory();
    this.stateDirectory = stateDirectory;
    // Scheduler reads only configuration data (never loads plugin code).
    const loaded = loadConfig({
      mode: "serve",
      configPath: options.configPath || undefined,
      stateDir: stateDirectory,
      warn: (text) => this.log(text),
    });
    this.config = loaded.config;
    this.legacyTestPattern = this.config.legacyClients?.testPattern
      ? new RegExp(this.config.legacyClients.testPattern)
      : null;
    const machine =
      options.slots === 0 || options.memoryMb === 0
        ? new MachineProfile(undefined, undefined, this.config.pools)
        : null;
    const slots = options.slots > 0 ? options.slots : (machine as MachineProfile).slots;
    const memoryMb = options.memoryMb > 0 ? options.memoryMb : (machine as MachineProfile).memoryPoolMb;
    // nothing is granted before listening (see listen)
    const resources = specsFromConfig(this.config, options.gpuSlots ?? 0);
    const remotes = remoteSpecsFromConfig(this.config);
    this.scheduler = new Scheduler<ServerJob>(
      slots,
      Infinity,
      options.policy,
      memoryMb,
      resources,
      remotes,
      this.memoryHeadroom(),
    );
    this.history = new RunHistory(path.join(stateDirectory, "history.json"), this.log);
    this.nextId = this.history.nextId;
    for (const remote of remotes) {
      const rh = this.remoteHistory(remote.name);
      this.nextId = Math.max(this.nextId, rh.nextId);
    }
    // The scheduler grants a job --after another on this record alone
    this.scheduler.outcomes = this.outcomes;
    this.store = new JobStore(this, stateDirectory, options.port);
    this.observer = new DetachedObserver(this);
    this.memory = new MemoryWatch({
      config: this.config,
      configRoot: loaded.configRoot,
      log: this.log,
      running: () => this.scheduler.running,
      disabled: options.noMemoryWatch === true,
    });
    this.server = net.createServer((socket) => new Connection(this, socket));
  }

  readonly log: (text: string) => void;

  /** The record of a job that has no final outcome yet. */
  find(id: number): ServerJob | undefined {
    return this.records.get(id);
  }

  /** Sends a message to the client of a job, when one is bound. */
  tell(job: ServerJob, message: ServerMessage): void {
    send(job.connection?.socket ?? null, message);
  }

  /**
   * Binds a connection to a record: the connection bound before (a re-registration that came before its close) is
   * unbound and ended, so that its close changes nothing.
   */
  bind(job: ServerJob, connection: Connection): void {
    const old = job.connection;
    if (old !== null && old !== connection) {
      old.job = null;
      old.socket.destroy();
    }
    job.connection = connection;
    connection.job = job;
    job.detached = false;
    job.detachedAt = 0;
    job.epoch++;
  }

  /** The client of a record is away: the record keeps its place or its slots until evidence ends it. */
  unbind(job: ServerJob): void {
    const connection = job.connection;
    if (connection !== null && connection.job === job) {
      connection.job = null;
    }
    job.connection = null;
    job.detached = true;
    job.detachedAt = Date.now();
    job.epoch++;
  }

  /**
   * Keeps the environment of a queued job and returns the log line for it when the last job of the same command and
   * worktree had another: the names that differ, never their values. Null for the first such job and an equal one.
   */
  environmentChange(job: ServerJob, keys: Record<string, string>): string | null {
    const key = `${job.worktree}\0${job.command}`;
    const before = this.environments.get(key);
    this.environments.delete(key);
    this.environments.set(key, { id: job.id, keys });
    while (this.environments.size > KeptEnvironments) {
      this.environments.delete(this.environments.keys().next().value as string);
    }
    const names = before === undefined ? [] : differingNames(before.keys, keys);
    if (before === undefined || names.length === 0) {
      return null;
    }
    const shown = names.slice(0, MaxDifferingNames).join(", ");
    const more = names.length > MaxDifferingNames ? ` and ${names.length - MaxDifferingNames} more` : "";
    const diffSummary = `${shown}${more}`;
    const prefixText = `${formatJobId(job.id)}: env differs from ${formatJobId(before.id)}`;
    return `${prefixText} (same command and worktree): ${diffSummary}`;
  }

  /** A job's place and expected times: ahead = waiting jobs before it (0 once it runs). */
  outlook(job: ServerJob, forecast: Map<ServerJob, Expected>): Outlook {
    const expected = forecast.get(job);
    const index = this.scheduler.waiting.indexOf(job);
    const waitFor = this.scheduler.waitFor(job);
    const onTurn = waitFor === "gpu" || waitFor === "gpu-memory";
    return {
      state: index >= 0 ? "waiting" : "running",
      ahead: Math.max(0, index),
      position: index + 1,
      startAt: expected ? expected.startAt : null,
      endAt: expected ? expected.endAt : null,
      ...(expected?.latestEndAt !== undefined ? { latestEndAt: expected.latestEndAt } : {}),
      blockedBy: this.scheduler.awaitsPredecessor(job) ? job.after : null,
      ...(waitFor !== undefined ? { waitFor } : {}),
      ...(onTurn ? { waitResource: resourceOf(job) } : {}),
    };
  }

  /** The first answer to a client that queues: its place and expected times, and that the queue is paused, if it is. */
  queuedMessage(job: ServerJob): ServerMessage {
    const scheduler = this.scheduler;
    return {
      type: "queued",
      id: job.id,
      ...(scheduler.paused && !scheduler.isStartedTurn(job) ? { paused: true } : {}),
      ...this.outlook(job, scheduler.forecast()),
    };
  }

  // Tells each waiting client its place and expected times when the place changed or the start moved by a minute
  private notifyWaiting(): void {
    const scheduler = this.scheduler;
    if (scheduler.waiting.length === 0) {
      return;
    }
    const forecast = scheduler.forecast();
    scheduler.waiting.forEach((job, index) => {
      const view = this.outlook(job, forecast);
      const moved = Math.abs((view.startAt ?? 0) - (job.lastStartAt ?? 0)) >= ForecastNoticeMs;
      if (job.lastPosition !== index || moved || job.lastWaitFor !== view.waitFor) {
        // Once per wait for it, not at every re-grant: the reason is logged when it begins
        if (view.waitFor === "headroom" && job.lastWaitFor !== "headroom") {
          this.logHeld(job);
        }
        job.lastPosition = index;
        job.lastStartAt = view.startAt;
        job.lastWaitFor = view.waitFor;
        this.tell(job, { type: "waiting", id: job.id, ...view, used: scheduler.used, capacity: scheduler.capacity });
      }
    });
  }

  /** Logs that a job is held for the machine's free memory, with what it needs and what is left. */
  private logHeld(job: ServerJob): void {
    const reading = this.scheduler.headroomReading();
    const charge = this.scheduler.headroom?.chargeMb(job) ?? 0;
    const left =
      reading !== undefined
        ? ` headroom ${Math.round(reading.budgetMb)} MB (available ${Math.round(reading.availableMb)} MB, ` +
          `outstanding ${Math.round(reading.outstandingMb)} MB, reserve ${Math.round(reading.reserveMb)} MB)`
        : "";
    this.log(`held ${formatJobId(job.id)} for memory headroom: charge ${Math.round(charge)} MB${left}: ${job.command}`);
  }

  /** Returns the dedicated RunHistory for remote worker `name`, separate from local history.json / accuracy.json. */
  remoteHistory(name: string): RunHistory {
    let history = this.remoteHistories.get(name);
    if (history === undefined) {
      history = new RunHistory(
        path.join(this.stateDirectory, `history-remote-${name}.json`),
        this.log,
        path.join(this.stateDirectory, `accuracy-remote-${name}.json`),
      );
      this.remoteHistories.set(name, history);
    }
    return history;
  }

  private cpus(job: ServerJob): number {
    if (job.remote !== undefined) {
      const remote = this.scheduler.remoteStateOf(job.remote);
      if (remote !== undefined) {
        return remote.spec.cpus;
      }
    }
    return Math.max(1, Math.floor((os.cpus().length / this.scheduler.capacity) * job.weight));
  }

  /** The grant message of a job (also sent again to a client that never saw it). */
  grantMessage(job: ServerJob): ServerMessage {
    return {
      type: "granted",
      id: job.id,
      cpus: this.cpus(job),
      capacity: this.scheduler.capacity,
      protocol: ProtocolVersion,
      // Told only of a turn that counts as shared: the client then takes the lock as shared, so that both agree
      ...(job.gpuTurn === true && job.share === "shared" ? { share: "shared" as const, downgrade: true as const } : {}),
      ...(job.remote !== undefined ? { remote: job.remote } : {}),
    };
  }

  /** The compile memory of the job's command in MB and where it came from (RunHistory.compileMemory). */
  private compileMemoryOf(job: ServerJob): CompileMemory {
    const unknownMb = this.config.compilerMemory?.unknownMb ?? DefaultCompilerUnknownMb;
    const context = { cwd: job.cwd, worktree: job.worktree, places: job.places };
    return this.history.compileMemory(job.command, context, unknownMb, job.keys);
  }

  /**
   * The compile memory the memory headroom counts for the job, in MB: what the command's learned value says when it
   * compiles. Whether it does is the answer of its client's plugins (`compiles`); when no plugin knew, a value learned
   * for the command or a similar one (a guess, the largest or the default, is not counted for a command nobody
   * says compiles). A GPU turn is charged only when its client says its command compiles (`just test --gpu` is not
   * split into a build and its tests: the compile starts inside the turn). Nothing for a remote job.
   */
  private compileChargeMb(job: ServerJob): number {
    if (job.remote !== undefined || job.compiles === false || (job.gpuTurn === true && job.compiles !== true)) {
      return 0;
    }
    const memory = this.compileMemoryOf(job);
    const learned = memory.from !== "default" && memory.from !== "largest";
    return (job.compiles ?? learned) ? memory.mb : 0;
  }

  /**
   * The memory headroom of the scheduler: none without options.availableMb, nor with config compilerMemory.grant false,
   * so that jobs are granted as before.
   */
  private memoryHeadroom(): MemoryHeadroom<ServerJob> | undefined {
    const compilerMemory = this.config.compilerMemory;
    const availableMb = this.options.availableMb;
    if (compilerMemory?.grant === false || availableMb === undefined) {
      return undefined;
    }
    return {
      availableMb,
      chargeMb: (job) => (job.memoryMb ?? 0) + this.compileChargeMb(job),
      outstandingMb: (job) => {
        // The command of a running GPU turn registers as a holder that carries the compile memory from then on
        if (job.gpuTurn === true && this.scheduler.running.some((other) => other.turn === job.id)) {
          return 0;
        }
        // The growth of one physical server is credited to one job of its worktree, not to each of them
        const growth = this.memory.tracker.creditedGrowthMb(job.id) ?? 0;
        // What its test hosts hold is gone from the free memory already
        const test = Math.max(0, (job.memoryMb ?? 0) - this.memory.tracker.budgetTakenMb(job.id));
        return test + Math.max(0, this.compileChargeMb(job) - growth);
      },
      reserveMb: compilerMemory?.reserveMb ?? DefaultCompilerReserveMb,
    };
  }

  /** The compile memory of the job's command in MB, as `status` shows it: learned, or what stands in for it. */
  compileView(job: ServerJob): { compileMb?: number; compileFrom?: string; compileGrowthMb?: number } {
    if (job.remote !== undefined || job.gpuTurn === true) {
      return {};
    }
    const memory = this.compileMemoryOf(job);
    const growth = this.memory.tracker.growthMb(job.id);
    // A guess (the largest learned, the configured default) is shown for the jobs that take a test budget alone
    const learned = memory.from !== "default" && memory.from !== "largest";
    return {
      ...(learned || (job.memoryMb ?? 0) > 0 ? { compileMb: Math.round(memory.mb), compileFrom: memory.from } : {}),
      ...(growth !== null ? { compileGrowthMb: Math.round(growth) } : {}),
    };
  }

  private announce(granted: ServerJob[]): void {
    // The jobs get their record at their grant; the growth of the build servers counts from the first sample taken after it
    this.memory.tracker.observe(this.scheduler.running);
    for (const job of granted) {
      job.phase = "running";
      job.epoch++;
      const share = job.gpuTurn === true ? ` share=${shareFlag(job)}` : "";
      const gpu = `${job.gpu ? " gpu" : ""}${job.gpuTurn ? " gpu-turn" : ""}${share}`;
      const remote = job.remote !== undefined ? ` remote=${job.remote}` : "";
      const flags = `${gpu}${remote}${job.backfilled ? " backfilled" : ""}`;
      // The machine's available memory at the grant: the compiler server that builds share holds memory no budget
      // counts, and the log shows how low it gets while builds overlap
      const available = `available ${Math.round(process.availableMemory() / 1048576)} MB`;
      // And what the compiler server of its worktree holds, once it is known (builds only grow it; nothing counts it yet)
      const held = job.remote === undefined ? this.memory.tracker.heldMbFor(job) : null;
      const server = held !== null ? ` compiler-server ${Math.round(held)} MB` : "";
      // What the memory headroom said when it granted a job that takes some of it (a job with no charge is not told)
      const note = this.scheduler.headroomNotes.get(job);
      const headroom =
        note !== undefined && note.chargeMb > 0
          ? ` headroom ${Math.round(note.budgetMb)} MB (available ${Math.round(note.availableMb)} MB, ` +
            `outstanding ${Math.round(note.outstandingMb)} MB, reserve ${Math.round(note.reserveMb)} MB), ` +
            `charge ${Math.round(note.chargeMb)} MB`
          : "";
      this.log(
        `grant ${formatJobId(job.id)} weight ${job.weight}${flags} pid ${job.pid} ${available}${server}${headroom}: ${job.command}`,
      );
      this.tell(job, this.grantMessage(job));
    }
    this.notifyWaiting();
    if (!this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  // Job ids stay the same across a scheduler restart, so that `cancel <id>` read from an earlier `status` never hits
  // another job: a re-registering client brings its id, and the next new id continues from the saved one.
  chooseId(wanted: number | null): number {
    if (wanted !== null && !this.records.has(wanted)) {
      this.nextId = Math.max(this.nextId, wanted + 1);
      return wanted;
    }
    return this.nextId++;
  }

  private legacyMemoryMb(command: string): number {
    if (this.legacyTestPattern === null || this.config.legacyClients?.testMemoryMb === undefined) {
      return 0;
    }
    return this.legacyTestPattern.test(command) ? this.config.legacyClients.testMemoryMb : 0;
  }

  /** A record from a registration or a saved record, not bound to a connection yet (bind attaches it). */
  createJob(message: Incoming, id: number, phase: Phase): ServerJob {
    const command = String(message.command ?? "");
    const cwd = String(message.cwd ?? "");
    const worktree = worktreeKey(String(message.worktree ?? "") || cwd);
    const places = placesField(message);
    const keys = keysField(message);
    const memoryMb = memoryMbField(message);
    const compiles = compilesField(message);
    const resource = resourceField(message);
    const gpuTurn = message.gpuTurn === true;
    const share = gpuTurn ? shareField(message) : undefined;
    const shareReason = gpuTurn ? shareReasonField(message, share) : undefined;
    const offload = offloadField(message);
    const remote = remoteField(message);
    const quarantine = quarantineField(message);
    const remoteEstimates = new Map<string, Estimate | null>();
    for (const state of this.scheduler.remoteStates()) {
      remoteEstimates.set(
        state.spec.name,
        this.remoteHistory(state.spec.name).estimateWithFallback(command, { cwd, worktree, places }, keys),
      );
    }
    return {
      id,
      phase,
      connection: null,
      detached: true,
      detachedAt: 0,
      provisional: null,
      provisionalAt: 0,
      epoch: 0,
      turn: idField(message, "turn"),
      stub: false,
      weight: numberField(message, "weight", 1) || 1,
      gpu: message.gpu === true,
      pid: numberField(message, "pid"),
      commandPid: numberField(message, "commandPid"),
      spawnedAt: numberField(message, "spawnedAt"),
      ...(markField(message) !== undefined ? { mark: markField(message) } : {}),
      cwd,
      // Resolved once by the client; an older client sends none, and its directory stands for its worktree
      worktree,
      ...(String(message.worktree ?? "") === "" ? { worktreeFromCwd: true } : {}),
      ...(places !== undefined ? { places } : {}),
      ...(keys !== undefined ? { keys } : {}),
      ...(compiles !== undefined ? { compiles } : {}),
      ...(resource !== undefined ? { resource } : {}),
      ...(share !== undefined ? { share } : {}),
      ...(shareReason !== undefined ? { shareReason } : {}),
      ...(offload !== undefined ? { offload } : {}),
      ...(remote !== undefined ? { remote } : {}),
      ...(remoteEstimates.size > 0 ? { remoteEstimates } : {}),
      session: typeof message.session === "string" && message.session !== "" ? message.session : undefined,
      command,
      queuedAt: numberField(message, "queuedAt") || Date.now(),
      grantedAt: numberField(message, "grantedAt"),
      estimate: this.history.estimateWithFallback(command, { cwd, worktree, places }, keys),
      pin: optionalNumberField(message, "pin"),
      before: idField(message, "before"),
      after: idField(message, "after"),
      keepIfFailed: message.keepIfFailed === true,
      gpuTurn,
      memoryMb: gpuTurn ? 0 : (memoryMb ?? this.legacyMemoryMb(command)),
      lastPosition: -1,
      lastStartAt: null,
      done: false,
      completed: false,
      exitCode: null,
      cancelPending: false,
      ...(quarantine !== undefined ? { quarantine } : {}),
    };
  }

  /** Records an ended job's quarantine summary, bounded to KeptOutcomes entries. */
  recordQuarantine(id: number, quarantine: QuarantineSummary): void {
    const quarantines = this.quarantines;
    quarantines.delete(id);
    quarantines.set(id, quarantine);
    while (quarantines.size > KeptOutcomes) {
      quarantines.delete(quarantines.keys().next().value as number);
    }
  }

  /**
   * Records how a job ended and tells the connections that wait for it. The jobs --after it follow in settle: they are
   * granted or cancelled on this record, never while an event is still being handled.
   */
  recordOutcome(id: number, outcome: Outcome): void {
    const outcomes = this.outcomes;
    outcomes.delete(id);
    outcomes.set(id, outcome);
    while (outcomes.size > KeptOutcomes) {
      outcomes.delete(outcomes.keys().next().value as number);
    }
    for (const socket of this.awaiters.get(id) ?? []) {
      send(socket, { type: "ended", id, outcome });
      socket.end();
    }
    this.awaiters.delete(id);
  }

  /**
   * Ends a job with a final outcome: frees its slots, removes its record, unbinds its connection and tells the
   * connections that wait for it. It grants nothing: settle does, once per event.
   */
  finish(job: ServerJob, outcome: Outcome, why: string): void {
    this.log(`end ${formatJobId(job.id)}: ${outcome} (${why}${outcome === "failed" ? this.sharedWith(job) : ""})`);
    const compile = this.memory.tracker.finish(job.id);
    if (this.records.get(job.id) === job) {
      this.records.delete(job.id);
    }
    const connection = job.connection;
    if (connection !== null && connection.job === job) {
      connection.job = null;
    }
    job.connection = null;
    // Only a run seen from its grant to its end: the command ended by itself (not stopped by a signal or a cancel), and
    // the job was not lost or adopted after a restart. Not a GPU turn: its time includes the wait for the GPU lock, and
    // the command under the lock records its own run under the same command text.
    if (
      (why === "done" || why === "client closed") &&
      job.phase === "running" &&
      !job.gpuTurn &&
      job.completed &&
      outcome !== "cancelled" &&
      !job.adopted &&
      job.grantedAt > 0
    ) {
      const actualMs = Date.now() - job.grantedAt;
      const targetHistory = job.remote !== undefined ? this.remoteHistory(job.remote) : this.history;
      const estimate = Scheduler.estimateOf(job);
      targetHistory.accuracy.add(
        (estimate?.from ?? "none") as EstimateLevel,
        estimate ? estimate.typicalMs : UnknownTypicalMs,
        actualMs,
      );
      const context = { cwd: job.cwd, worktree: job.worktree, places: job.places };
      // The growth of the worktree's compiler server is learned only from a run that had it to itself; a failed run
      // often stops before the whole compile, so it may raise the learned value but not lower it
      const compileMb = compile !== null && !compile.shared ? (compile.growthMb ?? undefined) : undefined;
      targetHistory.record(
        job.command,
        actualMs,
        this.nextId,
        Date.now(),
        context,
        job.keys,
        compileMb,
        outcome === "succeeded",
      );
    }
    this.scheduler.detach(job);
    if (job.quarantine !== undefined) {
      this.recordQuarantine(job.id, job.quarantine);
    }
    this.recordOutcome(job.id, outcome);
    if (this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  /** For a failed shared turn: the shared turns that run beside it ("; shared with #15"), which may explain it. */
  private sharedWith(job: ServerJob): string {
    if (job.phase !== "running" || job.gpuTurn !== true || job.share !== "shared") {
      return "";
    }
    const others = usageOf(this.scheduler.running, resourceOf(job)).sharedTurns.filter((turn) => turn !== job);
    return others.length > 0 ? `; shared with ${others.map((turn) => `${formatJobId(turn.id)}`).join(", ")}` : "";
  }

  /**
   * The command of a detached running record is gone, but its client may still report how it ended: free the slots and
   * keep the record as provisionally lost (not an outcome: dependents and wait keep waiting).
   */
  freeSlots(job: ServerJob, why: string): void {
    this.log(`${formatJobId(job.id)}: ${why}; lost unless its client reports`);
    this.scheduler.detach(job);
    job.phase = "ended";
    job.provisional = "lost";
    job.provisionalAt = Date.now();
    job.epoch++;
    if (this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  /**
   * The end of every event (a message, a closed connection, a timer): cancels the waiting jobs whose predecessor did
   * not succeed (along chains), records an unknown predecessor as lost, then grants once and saves the state. Nothing
   * grants while an event changes the jobs, so that no job starts on a state that is half updated.
   */
  settle(): void {
    if (this.stopping) {
      return;
    }
    const scheduler = this.scheduler;
    for (let changed = true; changed; ) {
      changed = false;
      for (const job of [...scheduler.waiting]) {
        if (job.after === null || !scheduler.waiting.includes(job)) {
          continue;
        }
        const after = job.after;
        if (!this.outcomes.has(after) && Date.now() >= scheduler.holdUntil && this.find(after) === undefined) {
          // Not here, not ended, not expected back (a state file that was lost, an outcome dropped as too old)
          this.log(`${formatJobId(after)} is unknown; counting it as lost for ${formatJobId(job.id)}`);
          this.recordOutcome(after, "lost");
        }
        const outcome = this.outcomes.get(after);
        if (outcome !== undefined && outcome !== "succeeded" && !job.keepIfFailed) {
          this.cancelJob(job, `${formatJobId(after)} ${outcome}`);
          changed = true;
        }
      }
    }
    this.announce(scheduler.grant());
    this.store.persist();
    this.startProbes();
  }

  /**
   * Measures each resource whose first waiting turn waits for a probe (Scheduler.probeWanted); the result is recorded
   * and settles again, so that the turn is granted at once when the probe passed.
   */
  private startProbes(): void {
    const now = Date.now();
    for (const name of this.scheduler.probeWanted(now)) {
      const state = this.scheduler.stateOf(name);
      const probe = state.spec.probe;
      if (probe === null) {
        continue;
      }
      this.probes.start(name, probe, state.generation, (result) => {
        this.scheduler.recordProbe(name, result);
        this.log(describeProbe(name, probe, result));
        this.settle();
      });
    }
    for (const name of this.scheduler.remoteProbesWanted(now)) {
      const state = this.scheduler.remoteStateOf(name);
      const probe = state?.spec.probe ?? null;
      if (probe === null) {
        continue;
      }
      this.probes.start(`remote:${name}`, probe, 0, (result) => {
        this.scheduler.recordRemoteProbe(name, result);
        this.log(describeProbe(`remote:${name}`, probe, result));
        this.settle();
      });
    }
  }

  /** Cancels one job: a waiting job leaves at once; a running one keeps its slot until its client has stopped it. */
  cancelJob(job: ServerJob, reason: string): void {
    this.log(`cancel ${formatJobId(job.id)} (${reason}): ${job.command}`);
    this.tell(job, { type: "cancelled", id: job.id, reason });
    if (job.phase === "running" && job.connection !== null && !job.connection.socket.destroyed) {
      // The client stops its command and then closes: keep the slot until then, so that the next job does not start
      // beside a command that is still being stopped
      job.cancelPending = true;
      return;
    }
    if (job.phase === "running" || job.phase === "waiting") {
      this.finish(job, "cancelled", "cancelled");
    }
  }

  /** Cancels jobs and resolves to the ids it cancelled: a job that ended meanwhile (while the processes of lost
   * clients were read) is left out. */
  async cancel(requested: ServerJob[]): Promise<number[]> {
    // A GPU holder and the --gpu run whose turn started it are cancelled together (cancelTargets)
    requested = cancelTargets(requested, this.scheduler.running.concat(this.scheduler.waiting));
    const orphans = requested.filter((job) => job.connection === null && job.phase === "running");
    // Claimed before the first wait: the observer leaves a job that is being cancelled alone, so that it cannot end it
    // as lost (the dead client, the roots just killed) while the stop is still searching, and the outcome is "cancelled"
    orphans.forEach((job) => (job.cancelling = (job.cancelling ?? 0) + 1));
    try {
      return await this.cancelClaimed(requested, orphans);
    } finally {
      orphans.forEach((job) => (job.cancelling = (job.cancelling ?? 1) - 1));
    }
  }

  private async cancelClaimed(requested: ServerJob[], orphans: ServerJob[]): Promise<number[]> {
    const live = await commandProcesses(orphans);
    // The command's own processes, and the ones that left its tree, found by the marker its client reported (a string it
    // recorded, never one it computes: a job that registered again under another id still carries the old one). Unix:
    // the group gets its grace through killTree; Windows: one search for all the markers, which does not block the loop.
    const sweep: string[] = [];
    orphans.forEach((job, index) => {
      const roots = live[index] ?? [];
      if (process.platform === "win32") {
        roots.forEach((pid) => ProcessTable.killTree(pid));
      } else {
        ProcessTable.killTrees(roots, job.mark); // every group first, then one search that spares their grace
      }
      if (job.mark !== undefined && (process.platform === "win32" || roots.length === 0)) {
        sweep.push(job.mark);
      }
    });
    if (sweep.length > 0) {
      await ProcessTable.killMarked(sweep);
    }
    // A job that ended meanwhile has no record; a provisional one has no command left to stop
    const jobs = requested.filter(
      (job) => this.records.get(job.id) === job && (job.phase === "running" || job.phase === "waiting"),
    );
    jobs.forEach((job) => this.cancelJob(job, "cancel requested"));
    this.settle();
    return jobs.map((job) => job.id);
  }

  awaitJob(socket: net.Socket, id: number): void {
    // The job first: a job that runs or waits has not ended, whatever an older record says
    const outcome = this.outcomes.get(id);
    if (this.find(id) !== undefined) {
      this.awaiters.set(id, [...(this.awaiters.get(id) ?? []), socket]);
    } else if (outcome !== undefined) {
      send(socket, { type: "ended", id, outcome });
      socket.end();
    } else if (Date.now() < this.scheduler.holdUntil) {
      this.pendingAwaits.push({ socket, id });
    } else {
      this.reply(socket, {
        type: "error",
        code: "unknown-job",
        message: `no job ${id} (never queued, or ended too long ago)`,
      });
    }
  }

  reply(socket: net.Socket, message: ServerMessage): void {
    send(socket, message);
    socket.end();
  }

  /** Tells the client its job's new placement, grants by the new order and answers with the job's place. */
  placed(job: ServerJob): ServerMessage {
    this.tell(job, { type: "updated", id: job.id, weight: job.weight, pin: job.pin, before: job.before });
    this.settle();
    return { type: "move-result", id: job.id, position: this.scheduler.waiting.indexOf(job) + 1 };
  }

  /** Starts the timers and listens; the state file is restored once the port is ours. */
  start(): void {
    const { options, scheduler } = this;
    setInterval(() => void this.observer.observe(), OrphanPollMs).unref();
    void this.memory.start();
    this.server.on("error", (error: NodeJS.ErrnoException) => {
      if (error.code === "EADDRINUSE") {
        this.log(`port ${options.port} is in use; another scheduler runs`);
        process.exit(0);
      }
      this.log(`server error: ${error.message}`);
      process.exit(1);
    });
    this.server.listen(options.port, "127.0.0.1", () => {
      this.log(
        `scheduler pid ${process.pid} on 127.0.0.1:${options.port}, ${scheduler.capacity} slots, ` +
          `${os.cpus().length} cores, ${Math.round(scheduler.memoryCapacity)} MB for test runs, ` +
          `policy ${scheduler.policy}`,
      );
      // Only the scheduler that owns the port restores. A current state file holds every job: the slots of the running
      // ones count from the first event, so nothing needs to wait.
      if (this.store.restore() === "current") {
        scheduler.holdUntil = Date.now();
        this.settle();
        return;
      }
      // Without one (a first start, a deleted file, an older scheduler's file) nothing is known about the running jobs:
      // nothing is granted on that absence while they re-register. The grace ends in the timer, not at a time, so that
      // nothing is granted (holdUntil stays Infinity) before settle has run with the re-registered jobs.
      setTimeout(() => {
        scheduler.holdUntil = Date.now();
        this.pendingAwaits.splice(0).forEach(({ socket, id }) => this.awaitJob(socket, id));
        this.settle();
      }, StartupGraceMs);
    });
    // The response ratios change with time alone: a waiting job can overtake the first one and fit in the free slots
    // between two events, so grant again now and then while jobs wait
    setInterval(() => this.settle(), RegrantMs).unref();
    setInterval(() => {
      // A paused queue stays: the scheduler would forget the pause when it exits
      if (scheduler.isIdle() && !scheduler.paused && Date.now() - this.idleSince >= IdleExitMs) {
        this.log("idle; exiting");
        process.exit(0);
      }
    }, 60 * 1000).unref();
  }
}
