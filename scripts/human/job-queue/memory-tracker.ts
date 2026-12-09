// What holds memory outside the job budgets (the build servers that outlive the commands using them), seen from the
// samples of its processes: which holder belongs to which worktree, and how far the holders of a job's worktree grew while
// the job ran. Pure: the sampler (memory-sampler.ts) feeds it, the server reads it. Nothing here changes a grant.

import { createRequire } from "node:module";
import { errorMessage } from "./history.ts";
import { formatJobId } from "./job-id.ts";
import type { ExternalMemoryHolder, ExternalMemoryIdentity } from "./plugin-api.ts";
import type { ProcessLivenessModule } from "./lib/types.ts";

const require = createRequire(import.meta.url);
const { SpawnToleranceMs } = require("./lib/process-liveness.js") as ProcessLivenessModule;

/** How many parents the walk up from a holder follows (a process tree is never this deep; a loop stops there). */
const MaxWalkDepth = 64;
const BytesPerMb = 1048576;

/** One process of a sample. */
export interface SampledProcess {
  pid: number;
  /** Creation time in ms since the epoch (-1 when unknown): with the pid it names the process, so a reused pid is new. */
  startMs: number;
  name: string;
  privateMb: number;
  workingSetMb: number;
}

/** A process of the machine's table: its parent and creation time (-1 when unknown), as lib/process-liveness.js reads it. */
export interface ProcessRow {
  ppid: number;
  created: number;
}

/**
 * One reading. `commands` and `table` come only when a process was seen for the first time: its command line, and
 * every process of the machine to walk up from it.
 */
export interface MemorySample {
  processes: SampledProcess[];
  /** When the memory was read, in ms since the epoch (the clock of `grantedAt`); absent: counts for every job. */
  readAtMs?: number;
  commands?: ReadonlyMap<number, string>;
  table?: ReadonlyMap<number, ProcessRow>;
}

/** What the tracker needs of a running job (the server's record has all of it). */
export interface TrackedJob {
  id: number;
  worktree: string;
  /** The client process. */
  pid: number;
  /** The shell of the command; 0 while unknown. */
  commandPid: number;
  spawnedAt: number;
  grantedAt: number;
  remote?: string;
  gpuTurn?: boolean;
}

/** How a job's run went for the holders of its worktree. */
export interface JobMemory {
  /** How far they grew while it ran, in MB; null when no holder of its worktree was in two samples taken during the run. */
  growthMb: number | null;
  /** Another job of the same worktree ran at once: the growth cannot be told apart and must not be learned from. */
  shared: boolean;
}

interface Held {
  pid: number;
  /** The holder's own key, with the holder's name in front. */
  key: string;
  holder: string;
  attributable: boolean;
  privateMb: number;
  workingSetMb: number;
}

interface Growth {
  start: number;
  peak: number;
  /** How many samples taken during the job showed this process: the first is the start, which alone tells no growth. */
  samples: number;
}

interface JobTrack {
  worktree: string;
  shared: boolean;
  /** By process (`pid:startMs`): the private MB in the first sample taken during the job, the largest since, and the count. */
  holders: Map<string, Growth>;
}

/** True when the process `parent` (made at `created`) is the client or the command of the job. */
function isJobProcess(job: TrackedJob, parent: number, created: number): boolean {
  if (job.pid === parent) {
    // The client ran before its job was granted: a process made after that only reuses the pid
    return created < 0 || job.grantedAt <= 0 || created <= job.grantedAt + SpawnToleranceMs;
  }
  return (
    job.commandPid > 0 &&
    job.commandPid === parent &&
    (created < 0 || job.spawnedAt <= 0 || created <= job.spawnedAt + SpawnToleranceMs)
  );
}

/**
 * The running job whose client or command is the nearest ancestor of `pid`, or undefined when the walk reaches none:
 * a parent that is gone, or made after its child (the pid of the dead parent, reused), ends it. Creation times in ms,
 * -1 where Windows reported none.
 */
export function ownerJob(
  pid: number,
  table: ReadonlyMap<number, ProcessRow>,
  jobs: readonly TrackedJob[],
): TrackedJob | undefined {
  const visited = new Set<number>([pid]);
  let child = pid;
  for (let depth = 0; depth < MaxWalkDepth; depth++) {
    const row = table.get(child);
    const parentRow = row === undefined ? undefined : table.get(row.ppid);
    if (row === undefined || parentRow === undefined || visited.has(row.ppid)) {
      return undefined;
    }
    if (parentRow.created >= 0 && row.created >= 0 && parentRow.created > row.created) {
      return undefined;
    }
    const job = jobs.find((candidate) => isJobProcess(candidate, row.ppid, parentRow.created));
    if (job !== undefined) {
      return job;
    }
    visited.add(row.ppid);
    child = row.ppid;
  }
  return undefined;
}

/** The jobs whose growth is measured: local ones that run commands (a GPU turn only waits for the GPU). */
function measured(jobs: readonly TrackedJob[]): TrackedJob[] {
  return jobs.filter((job) => job.remote === undefined && job.gpuTurn !== true);
}

export class MemoryTracker {
  private holders: readonly ExternalMemoryHolder[] = [];
  private readonly log: (text: string) => void;
  /** The holders alive now, by `pid:startMs`. */
  private readonly live = new Map<string, Held>();
  /** The processes of the sampled names that no holder claims, by `pid:startMs` (not asked again). */
  private readonly unclaimed = new Set<string>();
  /**
   * The worktree each attributable holder key belongs to, remembered while the scheduler runs. Known limit: the key (the
   * pipe) follows where the project's Directory.Build.targets is, but the worktree is the one of the client that
   * started the build, so a build of another worktree's project run from here maps its pipe to here.
   */
  private readonly worktreeOf = new Map<string, string>();
  private readonly tracks = new Map<number, JobTrack>();
  private readonly failed = new Set<string>();
  /** True once a sample has been read: the scheduler then knows what its grant log line can say about the holders. */
  sampled = false;

  constructor(log: (text: string) => void) {
    this.log = log;
  }

  setHolders(holders: readonly ExternalMemoryHolder[]): void {
    this.holders = holders;
  }

  /**
   * Takes one reading: starts to know the new holders (and ties each to the worktree of the running job that started it),
   * forgets the ones gone, and moves the peaks of the running jobs.
   */
  ingest(sample: MemorySample, running: readonly TrackedJob[]): void {
    this.sampled = true;
    const present = new Set<string>();
    for (const item of sample.processes) {
      const id = `${item.pid}:${item.startMs}`;
      present.add(id);
      let held = this.live.get(id);
      if (held === undefined && !this.unclaimed.has(id)) {
        // Without its command line (the sampler could not read it) it is looked at again in the next sample
        const command = sample.commands?.get(item.pid);
        if (command !== undefined) {
          held = this.claim(item, command, sample.table, running);
          if (held === undefined) {
            this.unclaimed.add(id);
          } else {
            this.live.set(id, held);
          }
        }
      }
      if (held !== undefined) {
        held.privateMb = item.privateMb;
        held.workingSetMb = item.workingSetMb;
      }
    }
    for (const id of [...this.live.keys()]) {
      if (!present.has(id)) {
        this.live.delete(id);
      }
    }
    for (const id of [...this.unclaimed]) {
      if (!present.has(id)) {
        this.unclaimed.delete(id);
      }
    }
    this.observe(running, true, sample.readAtMs);
  }

  private claim(
    item: SampledProcess,
    command: string,
    table: ReadonlyMap<number, ProcessRow> | undefined,
    running: readonly TrackedJob[],
  ): Held | undefined {
    const name = item.name.toLowerCase();
    for (const holder of this.holders) {
      if (!holder.processNames.some((candidate) => candidate.toLowerCase() === name)) {
        continue;
      }
      const identity = this.identify(holder, command);
      if (identity === undefined) {
        continue;
      }
      const key = `${holder.name}:${identity.key}`;
      const held: Held = {
        pid: item.pid,
        key,
        holder: holder.name,
        attributable: identity.attributable,
        privateMb: item.privateMb,
        workingSetMb: item.workingSetMb,
      };
      if (!identity.attributable) {
        this.log(`memory: ${key} (pid ${item.pid}) is shared; its memory belongs to no job`);
        return held;
      }
      // A holder started again under a known key walks again: the job that started it may be another one
      const owner = table === undefined ? undefined : ownerJob(item.pid, table, measured(running));
      if (owner !== undefined) {
        this.worktreeOf.set(key, owner.worktree);
        this.log(
          `memory: ${key} (pid ${item.pid}) belongs to ${owner.worktree} (started under ${formatJobId(owner.id)})`,
        );
      } else if (this.worktreeOf.has(key)) {
        this.log(`memory: ${key} (pid ${item.pid}) started again under no running job; stays with its worktree`);
      } else {
        this.log(`memory: ${key} (pid ${item.pid}) is tied to no running job; not attributed`);
      }
      return held;
    }
    return undefined;
  }

  /** The holder's answer; a throw is logged once per holder and counts as "not mine". */
  private identify(holder: ExternalMemoryHolder, command: string): ExternalMemoryIdentity | undefined {
    try {
      return holder.identify(command);
    } catch (error) {
      if (!this.failed.has(holder.name)) {
        this.failed.add(holder.name);
        this.log(`memory: ${holder.name}.identify failed: ${errorMessage(error)}; continuing without it`);
      }
      return undefined;
    }
  }

  /**
   * Brings the per-job records up to date with the jobs that run now: one that is gone is dropped, and a worktree with
   * two jobs at once is marked shared. Also called when jobs are granted (`fromSample` false), so that a job has its
   * record from its grant; its start is never read from what an earlier sample held, which an earlier job may have
   * grown or left (an unseen change would be credited to this job). A holder's start is the first sample (`fromSample`
   * true) taken while the job runs, and a job with fewer than two such samples of a holder has no growth to tell
   * (null), not zero. `readAtMs`: when that sample's memory was read; a job that was granted after it ignores the
   * sample (the line may reach the tracker after the grant, but it shows what an earlier job left).
   */
  observe(running: readonly TrackedJob[], fromSample = false, readAtMs?: number): void {
    const jobs = measured(running);
    for (const id of [...this.tracks.keys()]) {
      if (!jobs.some((job) => job.id === id)) {
        this.tracks.delete(id);
      }
    }
    const perWorktree = new Map<string, JobTrack[]>();
    for (const job of jobs) {
      let track = this.tracks.get(job.id);
      if (track === undefined) {
        track = { worktree: job.worktree, shared: false, holders: new Map() };
        this.tracks.set(job.id, track);
      }
      perWorktree.set(job.worktree, [...(perWorktree.get(job.worktree) ?? []), track]);
    }
    for (const tracks of perWorktree.values()) {
      if (tracks.length > 1) {
        tracks.forEach((track) => (track.shared = true));
      }
    }
    if (!fromSample) {
      return;
    }
    for (const [jobId, track] of this.tracks) {
      const grantedAt = jobs.find((job) => job.id === jobId)?.grantedAt ?? 0;
      if (readAtMs !== undefined && readAtMs < grantedAt) {
        continue;
      }
      for (const [id, held] of this.live) {
        if (!held.attributable || this.worktreeOf.get(held.key) !== track.worktree) {
          continue;
        }
        const growth = track.holders.get(id);
        if (growth === undefined) {
          track.holders.set(id, { start: held.privateMb, peak: held.privateMb, samples: 1 });
        } else {
          growth.peak = Math.max(growth.peak, held.privateMb);
          growth.samples++;
        }
      }
    }
  }

  /** How far the holders of the job's worktree grew while it ran (null: none was in two samples taken during it). */
  growthMb(jobId: number): number | null {
    const track = this.tracks.get(jobId);
    if (track === undefined) {
      return null;
    }
    // A process seen once in the run has only its start: a sample that lands mid-compile would read 0 growth
    let growth: number | null = null;
    for (const { start, peak, samples } of track.holders.values()) {
      if (samples >= 2) {
        growth = (growth ?? 0) + Math.max(0, peak - start);
      }
    }
    return growth;
  }

  /** The job ended: its record is dropped and what it saw is returned (null when the tracker never saw it run). */
  finish(jobId: number): JobMemory | null {
    const track = this.tracks.get(jobId);
    if (track === undefined) {
      return null;
    }
    const memory = { growthMb: this.growthMb(jobId), shared: track.shared };
    this.tracks.delete(jobId);
    return memory;
  }

  /** The private memory the holders tied to `worktree` hold now, in MB; null when none is alive. */
  heldMb(worktree: string): number | null {
    let total = 0;
    let found = false;
    for (const held of this.live.values()) {
      if (held.attributable && this.worktreeOf.get(held.key) === worktree) {
        total += held.privateMb;
        found = true;
      }
    }
    return found ? total : null;
  }
}

/** Bytes as the MB the tracker keeps. */
export function bytesToMb(bytes: number): number {
  return bytes / BytesPerMb;
}
