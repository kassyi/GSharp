// A job as the scheduler process keeps it (the scheduler's view plus the connection and the command), and how status
// and the state file show it.

import type { CommandKeys, PathPlace } from "./estimate-key.ts";
import type { JobView, Outcome, QuarantineSummary } from "./protocol.ts";
import { Scheduler, type SchedulerJob } from "./scheduler.ts";
import type { Connection } from "./server-connection.ts";
import type { JobFacts } from "./server-job-state.ts";
import type { JobServer } from "./server.ts";
import { formatJobId } from "./job-id.ts";

/**
 * A job as the server keeps it: the scheduler's view plus the connection and the command. One record per id, from the
 * first request (or its restore) until a final outcome is recorded.
 */
export interface ServerJob extends SchedulerJob, JobFacts {
  /** The one connection bound to the record; null while detached (the client is away). */
  connection: Connection | null;
  /** Mirrors connection === null, for the scheduler (a detached waiting job is not granted). */
  detached: boolean;
  /** A "lost" that a report may still replace (phase "ended"). */
  provisional: Outcome | null;
  /** Incremented on every re-bind and phase change: an asynchronous observation applies only to the epoch it read. */
  epoch: number;
  /** For a GPU holder: the id of the --gpu turn whose command registered it; null otherwise. */
  turn: number | null;
  pid: number;
  commandPid: number;
  spawnedAt: number;
  /** The marker the running command carries (command-marker.ts), as its client reported it; absent when none was. */
  mark?: string;
  /** Cancels (a count: they may overlap) are stopping the command of this detached job: the observer does not end or free it meanwhile. */
  cancelling?: number;
  cwd: string;
  /** The round-robin key: the root of the job's worktree, resolved once by its client (or its cwd). */
  worktree: string;
  /** The client sent no worktree (an older client): `worktree` is its directory, maybe below the worktree's root. */
  worktreeFromCwd?: boolean;
  /** Where its project and script arguments lie (JobRequest.places), for the estimate keys; absent when none came. */
  places?: Record<string, PathPlace>;
  /** Estimate fallback keys sent by the client (JobRequest.keys); absent when none came. */
  keys?: CommandKeys;
  /** Whether its command compiles, as the plugins of its client said (JobRequest.compiles); absent when unknown. */
  compiles?: boolean;
  /** The agent chat that queued it (JobRequest.session), kept for the chat panel; absent when none was sent. */
  session?: string;
  command: string;
  /** Short reason token for the share decision of a GPU turn (absent when none was sent). */
  shareReason?: string;
  keepIfFailed: boolean;
  lastPosition: number;
  lastStartAt: number | null;
  /** What it was last told it waits for (Outlook.waitFor), so that a change is told. */
  lastWaitFor?: string;
  done: boolean;
  completed: boolean;
  /** The command's exit code from "done"; null when the client did not send one (protocol 2, or no "done"). */
  exitCode: number | null;
  cancelPending: boolean;
  /** Quarantine summary attached when remote artifacts were pulled or `--results-directory` redirected. */
  quarantine?: QuarantineSummary;
}

export function describeJob(job: ServerJob): JobView {
  const estimate = Scheduler.estimateOf(job);
  return {
    id: job.id,
    weight: job.weight,
    gpu: job.gpu,
    pid: job.pid,
    commandPid: job.commandPid || null,
    orphan: job.connection === null,
    cwd: job.cwd,
    worktree: job.worktree,
    ...(job.worktreeFromCwd === true ? { worktreeFromCwd: true as const } : {}),
    session: job.session,
    command: job.command,
    queuedAt: job.queuedAt,
    grantedAt: job.grantedAt || null,
    typicalMs: estimate ? estimate.typicalMs : null,
    estimateFrom: estimate?.from ?? "none",
    pin: job.pin,
    before: job.before,
    after: job.after,
    keepIfFailed: job.keepIfFailed,
    gpuTurn: job.gpuTurn === true,
    memoryMb: job.memoryMb ?? 0,
    ...(job.compiles !== undefined ? { compiles: job.compiles } : {}),
    ...(job.resource !== undefined ? { resource: job.resource } : {}),
    ...(job.share === "shared" ? { share: "shared" as const } : {}),
    ...(job.gpuTurn === true && job.shareReason !== undefined ? { shareReason: job.shareReason } : {}),
    ...(job.turn !== null ? { turn: job.turn } : {}),
    ...(job.remote !== undefined ? { remote: job.remote } : {}),
    ...(job.offload !== undefined ? { offload: job.offload } : {}),
  };
}

/**
 * The invariant of the records, for the self-test: null when it holds, else what breaks it. A record is waiting iff
 * it is in the scheduler's waiting list, running iff in its running list, ended iff in neither and provisional; an
 * id is a record or an outcome, never both; detached mirrors a missing connection.
 */
export function checkRecords(server: JobServer): string | null {
  const scheduler = server.scheduler;
  for (const [id, job] of server.records) {
    const where = `${formatJobId(id)} (${job.phase})`;
    if (job.id !== id) {
      return `${where} is filed under another id`;
    }
    if ((job.phase === "waiting") !== scheduler.waiting.includes(job)) {
      return `${where} and the waiting list disagree`;
    }
    if ((job.phase === "running") !== scheduler.running.includes(job)) {
      return `${where} and the running list disagree`;
    }
    if ((job.phase === "ended") !== (job.provisional !== null)) {
      return `${where} and its provisional outcome disagree`;
    }
    if (server.outcomes.has(id)) {
      return `${where} also has a final outcome`;
    }
    if (job.detached !== (job.connection === null) || (job.connection !== null && job.connection.job !== job)) {
      return `${where} and its connection disagree`;
    }
  }
  const listed = scheduler.waiting.concat(scheduler.running).find((job) => server.records.get(job.id) !== job);
  return listed === undefined ? null : `${formatJobId(listed.id)} is scheduled without a record`;
}
