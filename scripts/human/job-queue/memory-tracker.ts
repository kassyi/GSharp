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
  /** The queued command text and the directory it runs in: what a holder's `buildRoot` reads. */
  command: string;
  cwd: string;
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
  /** The holder's key: growth of a key that turned ambiguous is no job's. */
  key: string;
  start: number;
  peak: number;
  /** How many samples taken during the job showed this process: the first is the start, which alone tells no growth. */
  samples: number;
}

/** Where a key's worktree came from: the command's own build root (`buildRoot`), or the job that started the holder. */
type MappingSource = "build-root" | "job";

interface Mapping {
  worktree: string;
  source: MappingSource;
}

interface JobTrack {
  /** The job, to ask again for its build worktree when the holders load after its grant. */
  job: TrackedJob;
  /** The worktree the job builds for (the holder's `buildRoot` of its command, else its own), found at its grant. */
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
   * The worktree each attributable holder key belongs to, remembered while the scheduler runs. The key (the pipe)
   * follows where the project's Directory.Build.targets is, so the worktree is the one the command builds for when the
   * holder can read it from the command (`buildRoot`), else the one of the job that started the holder. A worktree read
   * from a command outranks one taken from the job.
   */
  private readonly worktreeOf = new Map<string, Mapping>();
  /**
   * The keys that were started for two worktrees by claims of the same kind: the same holder serves both, so no job is
   * blamed for it. A key made ambiguous by claims from the jobs' worktrees is settled by the first build root read from
   * a command (it replaces the job's mapping).
   */
  private readonly ambiguous = new Set<string>();
  private readonly tracks = new Map<number, JobTrack>();
  private readonly failed = new Set<string>();
  /** True once a sample has been read: the scheduler then knows what its grant log line can say about the holders. */
  sampled = false;

  constructor(log: (text: string) => void) {
    this.log = log;
  }

  setHolders(holders: readonly ExternalMemoryHolder[]): void {
    this.holders = holders;
    // A job granted before the holders were loaded (a restarted scheduler adopts running jobs) was given its own
    // worktree: ask again, and drop what was recorded for the worktree it does not build for
    let changed = false;
    for (const track of this.tracks.values()) {
      const worktree = this.buildWorktreeOf(track.job);
      if (worktree !== track.worktree) {
        this.moveTrack(track, worktree);
        changed = true;
      }
    }
    if (changed) {
      // What was shared was judged by the jobs' own worktrees: judge again by the ones they build for
      for (const track of this.tracks.values()) {
        track.shared = false;
      }
      this.markShared();
    }
  }

  /** The job builds for `worktree` after all: what was recorded for the one it was given no longer counts. */
  private moveTrack(track: JobTrack, worktree: string): void {
    track.worktree = worktree;
    track.holders.clear();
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
        this.tie(key, item.pid, holder, owner);
      } else if (this.ambiguous.has(key)) {
        this.log(`memory: ${key} (pid ${item.pid}) started again under no running job; is ambiguous; not attributed`);
      } else if (this.worktreeOf.has(key)) {
        this.log(`memory: ${key} (pid ${item.pid}) started again under no running job; stays with its worktree`);
      } else {
        this.log(`memory: ${key} (pid ${item.pid}) is tied to no running job; not attributed`);
      }
      return held;
    }
    return undefined;
  }

  /**
   * Ties a key to the worktree of the job that started its holder: the one its command builds for when the holder can
   * read it, else the job's own. A worktree read from a command outranks one taken from the job (the job's may only be
   * where it ran, not what it built); two claims of the same kind for different worktrees make the key ambiguous.
   */
  private tie(key: string, pid: number, holder: ExternalMemoryHolder, owner: TrackedJob): void {
    const root = this.buildRootOf(holder, owner);
    const claim: Mapping = { worktree: root ?? owner.worktree, source: root !== undefined ? "build-root" : "job" };
    const from = claim.worktree === owner.worktree ? "" : ` (built from ${owner.worktree})`;
    const under = `(started under ${formatJobId(owner.id)})`;
    // A job whose command could not be read at its grant (a folder it `cd`s into is made by the command itself) is
    // read now: it builds for the root the command names
    const track = this.tracks.get(owner.id);
    if (root !== undefined && track !== undefined && track.worktree !== root) {
      // The sample's `observe` groups the jobs again right after the claims
      this.moveTrack(track, root);
    }
    const known = this.worktreeOf.get(key);
    if (known === undefined || (claim.source === "build-root" && known.source === "job")) {
      this.worktreeOf.set(key, claim);
      this.ambiguous.delete(key);
      this.log(`memory: ${key} (pid ${pid}) belongs to ${claim.worktree}${from} ${under}`);
    } else if (this.ambiguous.has(key)) {
      this.log(`memory: ${key} (pid ${pid}) is ambiguous; not attributed`);
    } else if (known.worktree === claim.worktree) {
      this.log(`memory: ${key} (pid ${pid}) belongs to ${claim.worktree}${from} ${under}`);
    } else if (claim.source === "job" && known.source === "build-root") {
      this.log(
        `memory: ${key} (pid ${pid}) started from ${claim.worktree}; ignored in favor of the build root ${known.worktree} read from a command`,
      );
    } else {
      this.ambiguous.add(key);
      this.log(
        `memory: ${key} (pid ${pid}) was started from ${known.worktree} and ${claim.worktree}${from}; not attributed`,
      );
    }
  }

  /** The worktree the job's command builds for, as the holder reads it; a throw is logged once per holder (identify's). */
  private buildRootOf(holder: ExternalMemoryHolder, owner: TrackedJob): string | undefined {
    try {
      return holder.buildRoot?.(owner.command, owner.cwd);
    } catch (error) {
      if (!this.failed.has(`${holder.name}.buildRoot`)) {
        this.failed.add(`${holder.name}.buildRoot`);
        this.log(`memory: ${holder.name}.buildRoot failed: ${errorMessage(error)}; continuing without it`);
      }
      return undefined;
    }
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
    for (const job of jobs) {
      if (!this.tracks.has(job.id)) {
        this.tracks.set(job.id, { job, worktree: this.buildWorktreeOf(job), shared: false, holders: new Map() });
      }
    }
    this.markShared();
    if (!fromSample) {
      return;
    }
    for (const [jobId, track] of this.tracks) {
      const grantedAt = jobs.find((job) => job.id === jobId)?.grantedAt ?? 0;
      if (readAtMs !== undefined && readAtMs < grantedAt) {
        continue;
      }
      for (const [id, held] of this.live) {
        if (!this.attributedTo(held, track.worktree)) {
          continue;
        }
        const growth = track.holders.get(id);
        if (growth === undefined) {
          track.holders.set(id, { key: held.key, start: held.privateMb, peak: held.privateMb, samples: 1 });
        } else {
          growth.peak = Math.max(growth.peak, held.privateMb);
          growth.samples++;
        }
      }
    }
  }

  /** Marks the jobs that build for the same worktree at once as shared (and keeps them so). */
  private markShared(): void {
    const perWorktree = new Map<string, JobTrack[]>();
    for (const track of this.tracks.values()) {
      perWorktree.set(track.worktree, [...(perWorktree.get(track.worktree) ?? []), track]);
    }
    for (const tracks of perWorktree.values()) {
      if (tracks.length > 1) {
        tracks.forEach((track) => (track.shared = true));
      }
    }
  }

  /**
   * How far the holders of the job's worktree grew while it ran (null: none was in two samples taken during it). A holder
   * counts only while its key is still tied to the job's worktree: one remapped to another since (a build root read from
   * a command) or made ambiguous is no longer this job's.
   */
  growthMb(jobId: number): number | null {
    const track = this.tracks.get(jobId);
    if (track === undefined) {
      return null;
    }
    // A process seen once in the run has only its start: a sample that lands mid-compile would read 0 growth
    let growth: number | null = null;
    for (const { key, start, peak, samples } of track.holders.values()) {
      if (samples >= 2 && !this.ambiguous.has(key) && this.worktreeOf.get(key)?.worktree === track.worktree) {
        growth = (growth ?? 0) + Math.max(0, peak - start);
      }
    }
    return growth;
  }

  /**
   * The growth of the job's holders that the memory headroom may count as already taken (null: none known). The holders
   * of a worktree are one set of processes however many jobs build for it, and every one of those jobs sees the same
   * growth (growthMb); counted for each, it would be taken from the free memory once per job. So it is given to one job
   * of the worktree: the earliest granted of those that have a growth to tell, and the others get 0.
   */
  creditedGrowthMb(jobId: number): number | null {
    const track = this.tracks.get(jobId);
    const growth = this.growthMb(jobId);
    if (track === undefined || growth === null) {
      return growth;
    }
    const grantedBefore = (first: TrackedJob, second: TrackedJob): boolean =>
      first.grantedAt !== second.grantedAt ? first.grantedAt < second.grantedAt : first.id < second.id;
    for (const [otherId, other] of this.tracks) {
      if (otherId !== jobId && other.worktree === track.worktree && this.growthMb(otherId) !== null) {
        if (grantedBefore(other.job, track.job)) {
          return 0;
        }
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

  /** True when the holder is tied to `worktree`: attributable, mapped to it, and not started for two worktrees. */
  private attributedTo(held: Held, worktree: string): boolean {
    return held.attributable && !this.ambiguous.has(held.key) && this.worktreeOf.get(held.key)?.worktree === worktree;
  }

  /** The worktree a job builds for: the first holder's `buildRoot` that answers for its command, else its own worktree. */
  private buildWorktreeOf(job: TrackedJob): string {
    for (const holder of this.holders) {
      const root = this.buildRootOf(holder, job);
      if (root !== undefined) {
        return root;
      }
    }
    return job.worktree;
  }

  /** The private memory the holders of the worktree a running job builds for hold now (heldMb of the job's track). */
  heldMbFor(job: TrackedJob): number | null {
    return this.heldMb(this.tracks.get(job.id)?.worktree ?? job.worktree);
  }

  /** The private memory the holders tied to `worktree` hold now, in MB; null when none is alive. */
  heldMb(worktree: string): number | null {
    let total = 0;
    let found = false;
    for (const held of this.live.values()) {
      if (this.attributedTo(held, worktree)) {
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
