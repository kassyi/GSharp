// Constants and environment variable names of the job queue, shared by the scheduler, the server and the client.

import * as path from "node:path";

/** The entry script (scripts/human/job-queue.js): the scheduler and the GPU wrapper start it again. */
export const EntryScript = path.join(import.meta.dirname, "..", "job-queue.js");
/** The GPU lock, which the --gpu path takes before it asks for its CPU slot. */
export const GpuLockScript = path.join(import.meta.dirname, "..", "gpu-lock.js");

/** Version 3 adds placement (move, set-weight), dependencies (--after, await) and the exit code in "done". */
export const ProtocolVersion = 3;
/** Version 2 clients (checkouts from before version 3) send a subset of version 3; the scheduler serves them too. */
export const BaseProtocolVersion = 2;
export const AcceptedProtocolVersions: readonly number[] = [BaseProtocolVersion, ProtocolVersion];

export const DefaultPort = 47117;

export const IdleExitMs = 30 * 60 * 1000;
export const NoticeIntervalMs = 5 * 60 * 1000;
/** A waiting client tells a new wait reason no sooner than this after its last notice. */
export const ReasonNoticeMs = 30 * 1000;
export const StartupGraceMs = 1500;
export const OrphanPollMs = 2000;
/** How often the memory sampler reads the processes of the external memory holders (the compiler servers). */
export const MemorySampleMs = 2000;

/**
 * How long a reading of the processes that a test budget counts stands for what they hold now, in ms. After it (the
 * sampler stopped or hangs) the whole budget counts as still to be taken: a process may have ended since.
 */
export const BudgetedSampleMaxAgeMs = 15 * 1000;
/** The compile memory of a command with no learned value anywhere, in MB (about what one Tests.Cpu compile adds). */
export const DefaultCompilerUnknownMb = 3800;
/** The free memory of the machine kept back from the grants of jobs that compile, in MB (memory headroom). */
export const DefaultCompilerReserveMb = 2048;
/**
 * How long the first waiting job may wait for the machine's free memory before the grants behind it stop, in ms: the
 * running jobs then drain and the job is granted alone (memory held outside the queue never comes back by itself).
 */
export const HeadroomDrainMs = 10 * 60 * 1000;
/** The share of the distance to a lower sample that a learned compile memory moves (a higher one is taken at once). */
export const CompileMemoryDecay = 0.2;
export const LogRotateBytes = 5 * 1024 * 1024;
export const CancelledExitCode = 4;
export const UsageExitCode = 2;
export const TimedOutExitCode = 3;
/** wait: the job's client died and its command's result is unknown. */
export const LostExitCode = 5;

export const Policies = ["fifo", "backfill", "hrrn"] as const;
export type Policy = (typeof Policies)[number];
export const DefaultPolicy: Policy = "hrrn";

// the typical run time of a command with no recorded run, for its response ratio
export const UnknownTypicalMs = 60 * 1000;
// hrrn: a job that has waited longer than this, and longer than its typical run time, goes ahead of the others
export const OverdueMs = 10 * 60 * 1000;
export const HistoryRunsPerCommand = 9;
export const HistoryCommands = 500;
export const RegrantMs = 5 * 1000; // how often the scheduler re-orders and grants while jobs wait
// A probe result of a turn resource serves a grant for this long; an older one is measured again
export const ProbeFreshMs = 5 * 1000;
// A remote worker's health probe stays fresh for this long (avoids frequent SSH handshakes / ufw limit 22/tcp)
export const RemoteProbeFreshMs = 60 * 1000;
// After a failed remote probe, wait this long before probing again so jobs fall back to local at once
export const RemoteProbeRetryMs = 15 * 1000;
// The least time between two probes of one resource (the server starts them)
export const ProbeIntervalMs = 5 * 1000;
// How long a probe may run when the configuration gives no timeout
export const ProbeTimeoutMs = 3000;
export const ForecastNoticeMs = 60 * 1000; // a waiting client is told again when its expected start moved this much
// forecast: the rest of a running job that has run longer than any recorded run
export const OverrunGuessMs = 30 * 1000;
export const LongestRunMs = 7 * 24 * 60 * 60 * 1000; // run times and starts beyond this are taken as damaged input
export const ForecastSteps = 2000; // the forecast replays at most this many steps; jobs it does not reach get no times
export const KeptOutcomes = 500; // the outcomes of ended jobs kept for --after (also across a restart)
/**
 * How long a job whose client is away is waited for (to come back, or to report its end) before it counts as lost: a
 * job of the earlier scheduler, or one whose connection dropped.
 */
export const ClientGraceMs = 60 * 1000;

export const JobVariable = "CURIUS_JOB_QUEUE_JOB";
/**
 * In the environment of every process of a queued command: `<scheduler port>:<job id>`. A cancel finds the processes
 * that left the process tree (msys forks, WSL, setsid) by this exact entry (command-marker.ts).
 */
export const MarkVariable = "CURIUS_JOB_QUEUE_MARK";
/**
 * The markers of the jobs that enclose a run that queues a job inside another job's command (comma separated, nearest
 * first), so that a stop of the outer job also finds the inner job's processes. The inner job's own stop never uses it.
 */
export const OuterMarksVariable = "CURIUS_JOB_QUEUE_OUTER_MARKS";
/**
 * Set by the client of a --gpu turn for gpu-lock.js: the marker of the turn, which the holder that runs the command
 * inside the lock gives the command, so that a stop of the turn finds it. gpu-lock.js itself carries no MarkVariable and
 * is never stopped by a search for it.
 */
export const TurnMarkVariable = "CURIUS_JOB_QUEUE_TURN_MARK";
/**
 * Set by the client of a --gpu turn for gpu-lock.js: the markers of the jobs around the turn (comma separated, as
 * OuterMarksVariable), which gpu-lock.js must not carry as a marker (a stop of those jobs would kill it and leave its lock
 * behind). The holder gives them to the command inside the lock as its OuterMarksVariable. No search matches this name.
 */
export const TurnOuterVariable = "CURIUS_JOB_QUEUE_TURN_OUTER";
/** Unix: a command that ignores SIGTERM gets SIGKILL for its process group after this long. */
export const KillGraceMs = 2000;
/** The longest a search for marked processes may take in one step (Git Bash, one WSL distribution). */
export const SweepTimeoutMs = 15000;
export const InGpuLockVariable = "CURIUS_JOB_QUEUE_IN_GPU_LOCK";
/**
 * The id of the --gpu run whose turn started gpu-lock.js: the GPU holder that its command registers names it, so that a
 * cancel of the holder cancels the run.
 */
export const TurnVariable = "CURIUS_JOB_QUEUE_GPU_TURN";
/** Set by gpu-lock.js for the command it runs (the lock directory): that command already holds the GPU lock. */
export const GpuLockHeldVariable = "CURIUS_GPU_LOCK_HELD";
export const CommandVariable = "CURIUS_JOB_QUEUE_COMMAND";
export const MsbuildArgsVariable = "CURIUS_JOB_QUEUE_MSBUILD_ARGS";
export const CpusVariable = "CURIUS_JOB_QUEUE_CPUS";
/** "0": run takes no digest of the worktree (contentDigest), as for the self-test's clients in a developer's worktree. */
export const DigestVariable = "CURIUS_JOB_QUEUE_DIGEST";
export const StateDirectoryVariable = "CURIUS_JOB_QUEUE_STATE_DIR";
export const ShellVariable = "CURIUS_JOB_QUEUE_SHELL";
export const PolicyVariable = "CURIUS_JOB_QUEUE_POLICY";
export const PortVariable = "CURIUS_JOB_QUEUE_PORT";
export const SlotsVariable = "CURIUS_JOB_QUEUE_SLOTS";
export const MemoryVariable = "CURIUS_JOB_QUEUE_MEMORY_MB";
/** "0": the scheduler does not sample the memory of the compiler servers (the self-test's schedulers set it). */
export const MemoryWatchVariable = "CURIUS_JOB_QUEUE_MEMORY_WATCH";
/**
 * "0": the scheduler does not count the machine's free memory in its grants (memory headroom; the self-test's
 * schedulers set it, as the machine's memory is no business of their checks).
 */
export const MemoryHeadroomVariable = "CURIUS_JOB_QUEUE_MEMORY_HEADROOM";
/** "0": disable transparent remote offload; "1": allow (default when configured). */
export const OffloadVariable = "CURIUS_JOB_QUEUE_OFFLOAD";
/** "0": keep --disable-build-servers / -nodeReuse:false on remote Linux runs instead of keeping VBCSCompiler warm. */
export const KeepBuildServersWarmVariable = "CURIUS_JOB_QUEUE_REMOTE_WARM_SERVERS";

export const RemoteModes = ["prefer-remote", "remote-only", "spillover", "off"] as const;
export type RemoteMode = (typeof RemoteModes)[number];

export function isRemoteMode(text: unknown): text is RemoteMode {
  return typeof text === "string" && (RemoteModes as readonly string[]).includes(text);
}

export const Shells = ["bash", "pwsh", "powershell", "cmd", "sh"] as const;
export type ShellName = (typeof Shells)[number];

export function isShellName(text: string): text is ShellName {
  return (Shells as readonly string[]).includes(text);
}

export function isPolicy(text: string | undefined): text is Policy {
  return text !== undefined && (Policies as readonly string[]).includes(text);
}
