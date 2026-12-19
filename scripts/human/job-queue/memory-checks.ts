// Checks of the compile memory the queue learns from the build servers (history.ts, memory-tracker.ts, memory-sampler.ts,
// memory-watch.ts): the update of the learned value and its fallbacks, the walk from a server up to the job that started
// it, the growth a job is blamed for, the sampler child, and the server that learns from a run. Every path and pid is made
// up, except those of the sampler's own smoke test.

import type * as Assert from "node:assert";
import { spawn, type spawn as SpawnFunction } from "node:child_process";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { SchedulerLauncher } from "./client-connect.ts";
import {
  BudgetedSampleMaxAgeMs,
  MemoryHeadroomVariable,
  MemoryWatchVariable,
  StateDirectoryVariable,
} from "./constants.ts";
import type { KeyContext } from "./estimate-key.ts";
import { learnCompileMb, RunHistory } from "./history.ts";
import { MemorySampler, parseSampleLine, samplerScript, spawnPowerShell, type SpawnSampler } from "./memory-sampler.ts";
import {
  MemoryTracker,
  ownerJob,
  type MemorySample,
  type ProcessRow,
  type SampledProcess,
  type TrackedJob,
} from "./memory-tracker.ts";
import { validateHolder } from "./memory-watch.ts";
import type { ExternalMemoryHolder } from "./plugin-api.ts";
import { until } from "./self-test-client.ts";
import { connectRaw, registration, removeDirectory, type RawClient } from "./self-test-support.ts";
import type { ServerJob } from "./server-job.ts";
import { JobServer } from "./server.ts";

type AssertModule = typeof Assert;

const Windows: KeyContext = { cwd: "X:\\__dummy__\\repo\\wt\\feat-a", worktree: "x:\\__dummy__\\repo\\wt\\feat-a" };
const ScriptA = "scripts/human/app.js";
const ScriptB = "scripts/human/other.ts";

/** A holder for the checks: "srv:<key>" is a server of that key, "srv:shared-<x>" one that belongs to no job. */
const Stand: ExternalMemoryHolder = {
  name: "srv",
  processNames: ["Srv"],
  identify: (command) =>
    command.startsWith("srv:") ? { key: command.slice(4), attributable: !command.startsWith("srv:shared") } : undefined,
};

function withDirectory(run: (directory: string) => void): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-compile-"));
  try {
    run(directory);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** The learned value goes up at once and down by a fifth of the distance, in memory and through the history file. */
export function checkCompileMemoryLearning(assert: AssertModule): void {
  assert.strictEqual(learnCompileMb(undefined, 100), 100, "the first sample is the value");
  assert.strictEqual(learnCompileMb(100, 200), 200, "up at once");
  assert.strictEqual(learnCompileMb(200, 100), 180, "down by a fifth of the distance");
  assert.strictEqual(learnCompileMb(180, 180), 180, "the same stays");
  assert.strictEqual(learnCompileMb(180, 0), 144, "a run that grew nothing still moves it only a fifth");
  assert.strictEqual(learnCompileMb(200, 100, false), 200, "a run that may not lower it leaves it");
  assert.strictEqual(learnCompileMb(100, 200, false), 200, "but may raise it");
  assert.strictEqual(learnCompileMb(undefined, 100, false), 100, "or give the first value");
  withDirectory((directory) => {
    const file = path.join(directory, "history.json");
    const history = new RunHistory(file, () => {});
    const command = `node ${ScriptA}`;
    history.record(command, 1000, undefined, 1, Windows, undefined, 200);
    history.record(command, 1000, undefined, 2, Windows, undefined, 100);
    assert.strictEqual(history.commands[RunHistory.key(command)]?.compileMb, 180);
    history.record(command, 1000, undefined, 3, Windows);
    assert.strictEqual(history.commands[RunHistory.key(command)]?.compileMb, 180, "a run without a sample leaves it");
    history.record(command, 1000, undefined, 3, Windows, undefined, 10, false);
    assert.strictEqual(history.commands[RunHistory.key(command)]?.compileMb, 180, "a failed run does not lower it");
    history.record(command, 1000, undefined, 3, Windows, undefined, 190, false);
    assert.strictEqual(history.commands[RunHistory.key(command)]?.compileMb, 190, "a failed run may raise it");
    history.record(command, 1000, undefined, 3, Windows, undefined, 180);
    assert.strictEqual(
      history.commands[RunHistory.key(command)]?.compileMb,
      188,
      "a succeeded run lowers it by a fifth",
    );
    history.record(command, 1000, undefined, 4, Windows, undefined, 500);
    assert.strictEqual(
      new RunHistory(file, () => {}).commands[RunHistory.key(command)]?.compileMb,
      500,
      "kept on disk",
    );
    history.record(command, 1000, undefined, 5, Windows, undefined, Number.NaN);
    history.record(command, 1000, undefined, 6, Windows, undefined, -4);
    assert.strictEqual(
      history.commands[RunHistory.key(command)]?.compileMb,
      500,
      "NaN and a negative sample are dropped",
    );
  });
}

/** A command with no learned value takes the similar commands' median, else the largest learned, else the configured one. */
export function checkCompileMemoryFallback(assert: AssertModule): void {
  withDirectory((directory) => {
    const history = new RunHistory(path.join(directory, "history.json"), () => {});
    const memory = (command: string) => history.compileMemory(command, Windows, 3800);
    assert.deepStrictEqual(
      memory(`node ${ScriptA}`),
      { mb: 3800, from: "default" },
      "nothing learned: the config value",
    );
    const record = (command: string, sampleMb: number | undefined): void =>
      history.record(command, 1000, undefined, 1, Windows, undefined, sampleMb);
    record(`node ${ScriptA} > a.log`, 4000);
    record(`node ${ScriptB} > c.log`, 1000);
    record("python make-art.py", undefined);
    assert.deepStrictEqual(memory(`node ${ScriptA} > a.log`), { mb: 4000, from: "exact" });
    // The same text but for a log file: the narrowest level that has a value
    assert.deepStrictEqual(memory(`node ${ScriptA} > other.log`), { mb: 4000, from: "normalized" });
    assert.deepStrictEqual(memory(`node ${ScriptA} --case B`), { mb: 4000, from: "shape" });
    // The kind (node) has both values: the median of the commands that have one
    assert.deepStrictEqual(memory("node scripts/human/never-run.js"), { mb: 2500, from: "kind" });
    // A command that is like none (and one that ran with no sample) takes the largest value learned
    assert.deepStrictEqual(memory("ruby other.rb"), { mb: 4000, from: "largest" });
    assert.deepStrictEqual(memory("python make-art.py"), { mb: 4000, from: "largest" });
  });
}

/** A history written before the learned value (and one with a damaged value) loads, and learns from its next sample. */
export function checkHistoryWithoutCompileMemory(assert: AssertModule): void {
  withDirectory((directory) => {
    const file = path.join(directory, "history.json");
    fs.writeFileSync(
      file,
      JSON.stringify({
        nextId: 5,
        commands: {
          "node x/a.js": { runs: [100, 300], lastUsed: 1 },
          "node x/b.js": { runs: [10], lastUsed: 2, compileMb: "lots" },
          "node x/c.js": { runs: [10], lastUsed: 3, compileMb: -5 },
          "node x/d.js": { runs: [10], lastUsed: 4, compileMb: 700 },
        },
      }),
    );
    const history = new RunHistory(file, () => {});
    assert.strictEqual(history.nextId, 5);
    assert.deepStrictEqual(history.estimate("node x/a.js"), { typicalMs: 200, longestMs: 300 }, "the runs load");
    assert.strictEqual(history.commands["node x/a.js"]?.compileMb, undefined);
    assert.strictEqual(history.commands["node x/b.js"]?.compileMb, undefined, "a text is dropped");
    assert.strictEqual(history.commands["node x/c.js"]?.compileMb, undefined, "a negative value is dropped");
    assert.strictEqual(history.commands["node x/d.js"]?.compileMb, 700);
    assert.deepStrictEqual(history.compileMemory("node x/a.js", Windows, 3800), { mb: 700, from: "kind" });
    assert.deepStrictEqual(history.compileMemory("python q.py", Windows, 3800), { mb: 700, from: "largest" });
    history.record("node x/a.js", 100, undefined, 5, Windows, undefined, 50);
    assert.strictEqual(new RunHistory(file, () => {}).commands["node x/a.js"]?.compileMb, 50);
  });
}

const job = (extra: Partial<TrackedJob> = {}): TrackedJob => ({
  id: 1,
  worktree: "wa",
  command: "node x.js",
  cwd: "X:\\__dummy__\\wa",
  pid: 100,
  commandPid: 200,
  spawnedAt: 2000,
  grantedAt: 1500,
  ...extra,
});

/** pid -> [parent, created]: a client (100) under which a shell, dotnet, an MSBuild node and a server run. */
const chain = (): Map<number, ProcessRow> =>
  new Map([
    [100, { ppid: 1, created: 1000 }],
    [200, { ppid: 100, created: 2000 }],
    [300, { ppid: 200, created: 3000 }],
    [400, { ppid: 300, created: 4000 }],
    [500, { ppid: 400, created: 5000 }],
    [1, { ppid: 0, created: 10 }],
  ]);

/** The walk up from a server: a client or command of a running job ends it; a reused pid and a missing parent do not. */
export function checkOwnerWalk(assert: AssertModule): void {
  assert.strictEqual(ownerJob(500, chain(), [job()])?.id, 1, "the walk reaches the client");
  const withoutClient = chain();
  withoutClient.delete(100);
  assert.strictEqual(ownerJob(500, withoutClient, [job()])?.id, 1, "the command's shell is enough");
  assert.strictEqual(ownerJob(500, chain(), [job({ pid: 7, commandPid: 8 })]), undefined, "no job on the way");
  assert.strictEqual(ownerJob(500, chain(), []), undefined, "no running job");
  // The parent of the server is gone: its row is missing, and the walk ends there
  const orphan = chain();
  orphan.delete(400);
  assert.strictEqual(ownerJob(500, orphan, [job()]), undefined, "a dead parent");
  // The pid of the dead parent was reused by a process made after the server: not its parent
  const reused = chain();
  reused.set(400, { ppid: 300, created: 6000 });
  assert.strictEqual(ownerJob(500, reused, [job()]), undefined, "a parent made after its child");
  // The client's pid was reused long after the job was granted: not the job's client
  const late = new Map<number, ProcessRow>([
    [500, { ppid: 100, created: 100000 }],
    [100, { ppid: 99, created: 90000 }],
  ]);
  assert.strictEqual(ownerJob(500, late, [job()]), undefined, "a client made after the grant");
  // The nearest job wins (a job queued inside another job's command)
  const inner = job({ id: 2, pid: 300, commandPid: 0 });
  assert.strictEqual(ownerJob(500, chain(), [job(), inner])?.id, 2, "the inner job");
  // A loop in the table ends the walk
  const loop = new Map<number, ProcessRow>([
    [500, { ppid: 400, created: -1 }],
    [400, { ppid: 500, created: -1 }],
  ]);
  assert.strictEqual(ownerJob(500, loop, [job()]), undefined, "a loop");
}

const proc = (pid: number, startMs: number, privateMb: number, name = "Srv"): SampledProcess => ({
  pid,
  startMs,
  privateMb,
  workingSetMb: privateMb / 2,
  name,
});

const reading = (
  processes: SampledProcess[],
  commands: Record<number, string> = {},
  table?: Map<number, ProcessRow>,
  readAtMs?: number,
): MemorySample => ({
  processes,
  ...(readAtMs !== undefined ? { readAtMs } : {}),
  ...(Object.keys(commands).length > 0
    ? { commands: new Map(Object.entries(commands).map(([pid, command]) => [Number(pid), command])) }
    : {}),
  ...(table !== undefined ? { table } : {}),
});

function tracker(): { tracker: MemoryTracker; lines: string[] } {
  const lines: string[] = [];
  const t = new MemoryTracker((text) => lines.push(text));
  t.setHolders([Stand]);
  return { tracker: t, lines };
}

/** The growth of a worktree's server while a job runs: from the grant (or first sight) to the peak. */
export function checkMemoryTracker(assert: AssertModule): void {
  {
    const { tracker: t, lines } = tracker();
    const jobs = [job()];
    t.observe(jobs); // the grant
    assert.strictEqual(t.growthMb(1), null, "no server seen: nothing to learn from");
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain()), jobs);
    assert.ok(
      lines.some((line) => line.includes("srv:k1") && line.includes("wa")),
      "the mapping is logged",
    );
    t.ingest(reading([proc(500, 5000, 400)]), jobs);
    t.ingest(reading([proc(500, 5000, 300)]), jobs);
    assert.strictEqual(t.growthMb(1), 300, "peak 400 minus the 100 it was first seen at");
    assert.strictEqual(t.heldMb("wa"), 300, "what the server holds now");
    assert.strictEqual(t.heldMb("wb"), null, "another worktree has none");
    assert.deepStrictEqual(t.finish(1), { growthMb: 300, shared: false });
    assert.strictEqual(t.finish(1), null, "a finished job is forgotten");
    // The next job of the worktree starts from the first sample taken while it runs
    const next = [job({ id: 2 })];
    t.observe(next);
    t.ingest(reading([proc(500, 5000, 350)]), next);
    t.ingest(reading([proc(500, 5000, 410)]), next);
    assert.deepStrictEqual(t.finish(2), { growthMb: 60, shared: false });
  }
  {
    // What an earlier job left unseen is nobody's growth: the cached 100 MB is not the start of the next job
    const { tracker: t } = tracker();
    const first = [job()];
    t.observe(first);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain()), first);
    // The server grows to 500 MB and the job ends before the next sample
    t.finish(1);
    const second = [job({ id: 2 })];
    t.observe(second);
    assert.strictEqual(t.growthMb(2), null, "no sample since the grant: nothing is measured yet");
    t.ingest(reading([proc(500, 5000, 500)]), second);
    t.ingest(reading([proc(500, 5000, 520)]), second);
    assert.strictEqual(t.growthMb(2), 20, "counted from the first sample taken in the run, not from the cached 100");
  }
  {
    // A job that ends before two samples of a server reached it has no growth to learn from (null); a flat one has 0
    const { tracker: t } = tracker();
    const first = [job()];
    t.observe(first);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain()), first);
    t.finish(1);
    const short = [job({ id: 2 })];
    t.observe(short);
    assert.deepStrictEqual(t.finish(2), { growthMb: null, shared: false }, "no sample during the run");
    const flat = [job({ id: 3 })];
    t.observe(flat);
    t.ingest(reading([proc(500, 5000, 100)]), flat);
    assert.deepStrictEqual(t.finish(3), { growthMb: null, shared: false }, "one sample is only the start");
    const twice = [job({ id: 4 })];
    t.observe(twice);
    t.ingest(reading([proc(500, 5000, 100)]), twice);
    t.ingest(reading([proc(500, 5000, 100)]), twice);
    assert.deepStrictEqual(t.finish(4), { growthMb: 0, shared: false }, "two samples, flat");
  }
  {
    // A server on the default pipe is measured but never blamed on a job, however its parents lead
    const { tracker: t } = tracker();
    const jobs = [job()];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:shared-default" }, chain()), jobs);
    t.ingest(reading([proc(500, 5000, 900)]), jobs);
    assert.strictEqual(t.growthMb(1), null);
    assert.strictEqual(t.heldMb("wa"), null);
  }
  {
    // A server whose walk reaches no job (started outside the queue, or its parent is gone) is not attributed
    const { tracker: t, lines } = tracker();
    const jobs = [job()];
    t.observe(jobs);
    const orphan = chain();
    orphan.delete(400);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k2" }, orphan), jobs);
    t.ingest(reading([proc(500, 5000, 800)]), jobs);
    assert.ok(lines.some((line) => line.includes("tied to no running job")));
    assert.strictEqual(t.growthMb(1), null);
    assert.strictEqual(t.finish(1)?.growthMb, null);
  }
  {
    // A process that the holder does not claim is asked once and left alone
    const { tracker: t } = tracker();
    const jobs = [job()];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "something else" }, chain()), jobs);
    t.ingest(reading([proc(500, 5000, 900)]), jobs);
    assert.strictEqual(t.heldMb("wa"), null);
    // A name that no holder samples is never asked
    t.ingest(reading([proc(501, 5000, 900, "Other")], { 501: "srv:k1" }, chain()), jobs);
    assert.strictEqual(t.heldMb("wa"), null);
  }
  {
    // Two jobs of one worktree at once: neither is learned from, even after the first has ended
    const { tracker: t } = tracker();
    const first = job();
    const second = job({ id: 2, pid: 101, commandPid: 0 });
    t.observe([first]);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain()), [first]);
    t.observe([first, second]);
    t.ingest(reading([proc(500, 5000, 600)]), [first, second]);
    assert.strictEqual(t.finish(1)?.shared, true);
    t.ingest(reading([proc(500, 5000, 700)]), [second]);
    assert.strictEqual(t.finish(2)?.shared, true, "still shared when the other one ended first");
    // Jobs of two worktrees at once are not shared
    t.observe([job({ id: 3 }), job({ id: 4, worktree: "wb", pid: 102, commandPid: 0 })]);
    assert.strictEqual(t.finish(3)?.shared, false);
    assert.strictEqual(t.finish(4)?.shared, false);
  }
  {
    // A server that starts during the job counts from its first sight; one that restarts under the key stays tied
    const { tracker: t, lines } = tracker();
    const jobs = [job()];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 120)], { 500: "srv:k1" }, chain()), jobs);
    t.ingest(reading([proc(500, 5000, 220)]), jobs);
    t.ingest(reading([]), jobs); // the server ends (idle timeout)
    assert.strictEqual(t.heldMb("wa"), null, "a server that is gone holds nothing");
    const lone = new Map<number, ProcessRow>([[600, { ppid: 9, created: 9000 }]]);
    t.ingest(reading([proc(600, 9000, 90)], { 600: "srv:k1" }, lone), jobs);
    assert.ok(lines.some((line) => line.includes("stays with its worktree")));
    assert.strictEqual(t.heldMb("wa"), 90, "the same key is the same worktree");
    t.ingest(reading([proc(600, 9000, 150)]), jobs);
    assert.strictEqual(t.growthMb(1), 100 + 60, "the first server grew 100, the restarted one 60 from its first sight");
    // The same pid made again (another start time) is a new process
    t.ingest(reading([proc(600, 9999, 40)], { 600: "srv:shared-x" }, lone), jobs);
    assert.strictEqual(t.heldMb("wa"), null, "a reused pid is not the old server");
  }
  {
    // A reading taken before the grant but delivered after it shows what the earlier job left, not this job's start
    const { tracker: t } = tracker();
    const earlier = [job({ grantedAt: 1000 })];
    t.observe(earlier);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain(), 1100), earlier);
    t.ingest(reading([proc(500, 5000, 100)], {}, undefined, 1200), earlier);
    t.finish(1);
    const next = [job({ id: 2, grantedAt: 5000 })];
    t.observe(next);
    // Read at 4900 (the server held 100 MB), the line reaches the tracker after the grant; the server grew meanwhile
    t.ingest(reading([proc(500, 5000, 100)], {}, undefined, 4900), next);
    assert.strictEqual(t.growthMb(2), null, "the early reading is neither the start nor one of the two samples");
    t.ingest(reading([proc(500, 5000, 500)], {}, undefined, 5100), next);
    assert.strictEqual(t.growthMb(2), null, "the first reading taken in the run is the start");
    t.ingest(reading([proc(500, 5000, 500)], {}, undefined, 7100), next);
    assert.strictEqual(t.growthMb(2), 0, "the 400 MB of the earlier job are not this job's growth");
    // A reading with no time counts for every job
    t.ingest(reading([proc(500, 5000, 530)]), next);
    assert.strictEqual(t.growthMb(2), 30);
  }
  {
    // A job that waits for the GPU, and one that runs remotely, hold no local compiler server
    const { tracker: t } = tracker();
    t.observe([job({ gpuTurn: true }), job({ id: 2, remote: "box" })]);
    assert.strictEqual(t.finish(1), null);
    assert.strictEqual(t.finish(2), null);
  }
  {
    // A holder that throws counts as "not mine", with one line
    const lines: string[] = [];
    const t = new MemoryTracker((text) => lines.push(text));
    t.setHolders([
      {
        ...Stand,
        identify: () => {
          throw new Error("boom");
        },
      },
    ]);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chain()), [job()]);
    t.ingest(reading([proc(501, 5000, 100)], { 501: "srv:k1" }, chain()), [job()]);
    assert.strictEqual(lines.filter((line) => line.includes("boom")).length, 1, "reported once");
  }
}

/** pid -> [parent, created] of a client under which a shell, dotnet, an MSBuild node and a server (`server`) run. */
const chainFor = (client: number, server: number): Map<number, ProcessRow> =>
  new Map([
    [client, { ppid: 1, created: 1000 }],
    [client + 100, { ppid: client, created: 2000 }],
    [client + 200, { ppid: client + 100, created: 3000 }],
    [server, { ppid: client + 200, created: 4000 }],
    [1, { ppid: 0, created: 10 }],
  ]);

/** The jobs of two worktrees at once: wa is run by client 100, wb by client 101. */
const twoJobs = (): TrackedJob[] => [
  job(),
  job({ id: 2, worktree: "wb", pid: 101, commandPid: 201, command: "node y.js" }),
];

/** A server that two worktrees started is nobody's; one restarted under its own worktree stays; buildRoot corrects the owner. */
export function checkMemoryWorktreeMapping(assert: AssertModule): void {
  const ambiguity = (line: string): boolean => line.includes("was started from") && line.includes("not attributed");
  {
    // The same key claimed for two worktrees: not attributed to either, one line, whatever grew meanwhile
    const { tracker: t, lines } = tracker();
    const jobs = twoJobs();
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 300)]), jobs);
    assert.strictEqual(t.heldMb("wa"), 300, "while it is known for one worktree only, it is that worktree's");
    assert.strictEqual(t.growthMb(1), 200);
    t.ingest(reading([]), jobs); // the server ends
    t.ingest(reading([proc(600, 6000, 50)], { 600: "srv:k1" }, chainFor(101, 600)), jobs);
    assert.strictEqual(lines.filter(ambiguity).length, 1, "one line");
    assert.ok(
      lines.some((line) => line.includes("srv:k1") && line.includes("pid 600") && line.includes("wa and wb")),
      "it names the key, the process and both worktrees",
    );
    t.ingest(reading([proc(600, 6000, 900)]), jobs);
    t.ingest(reading([proc(600, 6000, 950)]), jobs);
    assert.strictEqual(t.heldMb("wa"), null, "the first worktree no longer holds it");
    assert.strictEqual(t.heldMb("wb"), null, "nor the second");
    assert.strictEqual(t.growthMb(1), null, "what it grew before it turned ambiguous is not job 1's");
    assert.strictEqual(t.growthMb(2), null, "and what it grows now is nobody's");
    // Another start under either worktree: still ambiguous, and no second line
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(700, 7000, 60)], { 700: "srv:k1" }, chainFor(100, 700)), jobs);
    t.ingest(reading([proc(700, 7000, 80)]), jobs);
    assert.strictEqual(t.heldMb("wa"), null, "the key stays ambiguous for the scheduler's lifetime");
    assert.strictEqual(lines.filter(ambiguity).length, 1, "the line is written once per key");
    assert.ok(
      lines.some((line) => line.includes("pid 700") && line.includes("is ambiguous; not attributed")),
      "a claim that lands on an ambiguous key says so, not that it belongs to a worktree",
    );
    assert.ok(
      !lines.some((line) => line.includes("pid 700") && line.includes("belongs to")),
      "and does not say it belongs to one",
    );
    const lone = new Map<number, ProcessRow>([[950, { ppid: 9, created: 9000 }]]);
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(950, 9500, 60)], { 950: "srv:k1" }, lone), jobs);
    assert.ok(
      lines.some((line) => line.includes("pid 950") && line.includes("is ambiguous; not attributed")),
      "also when no running job started it, not that it stays with its worktree",
    );
    assert.ok(!lines.some((line) => line.includes("pid 950") && line.includes("stays with its worktree")));
    // Started again for the worktree that differs from the first one: the key is told once, not at every start
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(900, 9000, 60)], { 900: "srv:k1" }, chainFor(101, 900)), jobs);
    assert.strictEqual(lines.filter(ambiguity).length, 1, "and not again for the second worktree");
    assert.strictEqual(t.heldMb("wb"), null, "the second worktree does not get it either");
    // Another key is not touched
    t.ingest(reading([proc(800, 8000, 40)], { 800: "srv:k2" }, chainFor(100, 800)), jobs);
    t.ingest(reading([proc(800, 8000, 70)]), jobs);
    assert.strictEqual(t.heldMb("wa"), 70, "another key of the same worktree is attributed");
  }
  {
    // The same key restarted under the same worktree (another job of it, another process) is no conflict
    const { tracker: t, lines } = tracker();
    const first = [job()];
    t.observe(first);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), first);
    t.ingest(reading([]), first);
    const second = [job({ id: 2, pid: 102, commandPid: 202 })];
    t.observe(second);
    t.ingest(reading([proc(600, 6000, 70)], { 600: "srv:k1" }, chainFor(102, 600)), second);
    t.ingest(reading([proc(600, 6000, 170)]), second);
    assert.strictEqual(lines.filter(ambiguity).length, 0, "no line");
    assert.strictEqual(t.heldMb("wa"), 170, "still attributed");
    assert.strictEqual(t.growthMb(2), 100, "and the job is blamed for its growth");
  }
  {
    // buildRoot: a job of wa that builds a project of wb starts wb's server; the next job of wb is no conflict
    const lines: string[] = [];
    const t = new MemoryTracker((text) => lines.push(text));
    t.setHolders([{ ...Stand, buildRoot: (command) => (command.startsWith("build:") ? command.slice(6) : undefined) }]);
    const builder = job({ command: "build:wb" });
    t.observe([builder]);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), [builder]);
    assert.ok(
      lines.some((line) => line.includes("belongs to wb") && line.includes("(built from wa)")),
      "the log names the corrected worktree and where it was built from",
    );
    t.ingest(reading([proc(500, 5000, 300)]), [builder]);
    assert.strictEqual(t.heldMb("wa"), null, "not the building job's worktree");
    assert.strictEqual(t.heldMb("wb"), 300, "the built one's");
    assert.strictEqual(t.growthMb(1), 200, "the building job is blamed for the growth of what it built, in wb");
    assert.strictEqual(t.finish(1)?.shared, false, "wb has no other job");
    t.ingest(reading([]), []);
    const owner = [job({ id: 2, worktree: "wb", pid: 101, commandPid: 201, command: "node y.js" })];
    t.observe(owner);
    t.ingest(reading([proc(600, 6000, 90)], { 600: "srv:k1" }, chainFor(101, 600)), owner);
    t.ingest(reading([proc(600, 6000, 190)]), owner);
    assert.strictEqual(lines.filter(ambiguity).length, 0, "the corrected key agrees with the next job of wb");
    assert.strictEqual(t.growthMb(2), 100, "and wb's own job is blamed for its growth");
    // An answer of undefined takes the job's worktree
    const plain = [job({ id: 3, pid: 102, commandPid: 202, command: "node z.js" })];
    t.observe(plain);
    t.ingest(reading([proc(700, 7000, 20)], { 700: "srv:k3" }, chainFor(102, 700)), plain);
    t.ingest(reading([proc(700, 7000, 25)]), plain);
    assert.strictEqual(t.heldMb("wa"), 25, "no answer: the worktree of the job that started it");
  }
  const stand = (calls?: string[]): ExternalMemoryHolder => ({
    ...Stand,
    buildRoot: (command) => {
      calls?.push(command);
      return command.startsWith("build:") ? command.slice(6) : undefined;
    },
  });
  /** A job of `worktree` that runs `command` under client `client` (its shell is client + 100). */
  const jobOf = (id: number, worktree: string, client: number, command: string): TrackedJob =>
    job({ id, worktree, pid: client, commandPid: client + 100, command });
  {
    // A worktree read from a command outranks the one of the job that started the holder, in either order
    const lines: string[] = [];
    const t = new MemoryTracker((text) => lines.push(text));
    t.setHolders([stand()]);
    const jobs = [jobOf(1, "wa", 100, "node x.js"), jobOf(2, "wc", 101, "build:wb"), jobOf(3, "wd", 102, "node q.js")];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    assert.strictEqual(t.heldMb("wa"), 100, "first it is the job's worktree");
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(600, 6000, 70)], { 600: "srv:k1" }, chainFor(101, 600)), jobs);
    assert.strictEqual(t.heldMb("wb"), 70, "a build root read from a command replaces it");
    assert.strictEqual(t.heldMb("wa"), null, "and it is no longer the job's");
    assert.strictEqual(lines.filter(ambiguity).length, 0, "no ambiguity");
    // A claim from the job's worktree does not undo it
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(700, 7000, 80)], { 700: "srv:k1" }, chainFor(100, 700)), jobs);
    assert.strictEqual(t.heldMb("wb"), 80, "a later claim taken from a job's worktree is ignored");
    assert.strictEqual(t.heldMb("wa"), null);
    assert.strictEqual(lines.filter(ambiguity).length, 0, "and is no ambiguity");
    assert.ok(
      lines.some((line) => line.includes("pid 700") && line.includes("ignored in favor of the build root wb")),
      "the line says why",
    );
    // Two claims of the same kind for two worktrees are ambiguous; a build root read later settles one made of job claims
    const other = [jobOf(1, "wa", 100, "node x.js"), jobOf(3, "wd", 102, "node q.js"), jobOf(2, "wc", 101, "build:wb")];
    const u = new MemoryTracker((text) => lines.push(text));
    u.setHolders([stand()]);
    u.observe(other);
    u.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k9" }, chainFor(100, 500)), other);
    u.ingest(reading([]), other);
    u.ingest(reading([proc(550, 5500, 100)], { 550: "srv:k9" }, chainFor(102, 550)), other);
    assert.strictEqual(u.heldMb("wa"), null, "two job worktrees: ambiguous");
    assert.strictEqual(u.heldMb("wd"), null);
    u.ingest(reading([]), other);
    u.ingest(reading([proc(600, 6000, 70)], { 600: "srv:k9" }, chainFor(101, 600)), other);
    assert.strictEqual(u.heldMb("wb"), 70, "a build root read from a command clears an ambiguity made of job claims");
    u.ingest(reading([]), other);
    u.ingest(reading([proc(650, 6500, 71)], { 650: "srv:k9" }, chainFor(100, 650)), other);
    assert.strictEqual(u.heldMb("wb"), 71, "and it stays settled");
    // Two build roots for two worktrees are ambiguous for good
    const v = new MemoryTracker((text) => lines.push(text));
    v.setHolders([stand()]);
    const roots = [jobOf(1, "wa", 100, "build:wx"), jobOf(2, "wc", 101, "build:wy"), jobOf(3, "wd", 102, "node q.js")];
    v.observe(roots);
    v.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k8" }, chainFor(100, 500)), roots);
    v.ingest(reading([]), roots);
    v.ingest(reading([proc(600, 6000, 70)], { 600: "srv:k8" }, chainFor(101, 600)), roots);
    v.ingest(reading([]), roots);
    v.ingest(reading([proc(700, 7000, 70)], { 700: "srv:k8" }, chainFor(100, 700)), roots);
    assert.strictEqual(v.heldMb("wx"), null);
    assert.strictEqual(v.heldMb("wy"), null);
    assert.ok(
      lines.some((line) => line.includes("srv:k8") && line.includes("wx and wy")),
      "told once",
    );
  }
  {
    // A job that builds another worktree's project, beside a job of that worktree: one growth, so neither is learned from
    const calls: string[] = [];
    const t = new MemoryTracker(() => {});
    t.setHolders([stand(calls)]);
    const jobs = [jobOf(1, "wa", 100, "build:wb"), jobOf(2, "wb", 101, "node y.js")];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 300)]), jobs);
    t.ingest(reading([proc(500, 5000, 320)]), jobs);
    t.observe(jobs);
    assert.strictEqual(t.heldMbFor(jobs[0] as TrackedJob), 320, "the grant line counts the server of what it builds");
    assert.strictEqual(t.heldMbFor(jobs[1] as TrackedJob), 320);
    assert.strictEqual(t.heldMb("wa"), null);
    assert.strictEqual(
      calls.filter((command) => command === "build:wb").length,
      2,
      "read at the grant and at the claim",
    );
    assert.deepStrictEqual(t.finish(1), { growthMb: 220, shared: true }, "shared: it cannot be told apart");
    assert.deepStrictEqual(t.finish(2), { growthMb: 220, shared: true }, "for either job");
    // The same job alone is learned from, with the growth of what it built
    const lone = new MemoryTracker(() => {});
    lone.setHolders([stand()]);
    const alone = [jobOf(1, "wa", 100, "build:wb")];
    lone.observe(alone);
    lone.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), alone);
    lone.ingest(reading([proc(500, 5000, 300)]), alone);
    assert.deepStrictEqual(lone.finish(1), { growthMb: 200, shared: false });
  }
  {
    // Holders that load after a job's grant (a restarted scheduler adopts running jobs): the job is asked again
    const t = new MemoryTracker(() => {});
    const jobs = [jobOf(1, "wa", 100, "build:wb"), jobOf(2, "wb", 101, "node y.js")];
    t.observe(jobs);
    assert.strictEqual(t.heldMbFor(jobs[0] as TrackedJob), null, "nothing known yet");
    t.setHolders([stand()]);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 300)]), jobs);
    assert.strictEqual(t.heldMbFor(jobs[0] as TrackedJob), 300, "the job builds for wb, as the holders now say");
    assert.deepStrictEqual(t.finish(1), { growthMb: 200, shared: true }, "and shares wb with the job of wb");
    assert.strictEqual(t.finish(2)?.shared, true);
  }
  {
    // Two jobs of one worktree that build for two others, seen before the holders loaded, are not shared once they load
    const t = new MemoryTracker(() => {});
    const jobs = [jobOf(1, "wa", 100, "build:wb"), jobOf(2, "wa", 101, "build:wc"), jobOf(3, "wa", 102, "build:wb")];
    t.observe(jobs);
    t.setHolders([stand()]);
    assert.strictEqual(t.finish(2)?.shared, false, "wc has no other job: it is learned from");
    // The two that build for wb still overlap, so they stay shared
    assert.strictEqual(t.finish(1)?.shared, true, "real overlap after the holders loaded");
    assert.strictEqual(t.finish(3)?.shared, true);
  }
  {
    // A job whose command could not be read at its grant (the folder it cds into was made by the command) is tied at the claim
    const t = new MemoryTracker(() => {});
    let made = false;
    t.setHolders([
      { ...Stand, buildRoot: (command) => (made && command.startsWith("build:") ? command.slice(6) : undefined) },
    ]);
    const jobs = [jobOf(1, "wa", 100, "build:wb"), jobOf(2, "wb", 101, "node y.js")];
    t.observe(jobs);
    made = true;
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 300)]), jobs);
    assert.strictEqual(t.heldMbFor(jobs[0] as TrackedJob), 300, "the job builds for wb, as its command now says");
    assert.deepStrictEqual(t.finish(1), { growthMb: 200, shared: true }, "it is blamed for wb's growth, with wb's job");
    assert.strictEqual(t.finish(2)?.shared, true);
  }
  {
    // A job that moves to the worktree its command builds for leaves what it was recorded for behind, even when that
    // holder's key is later tied to the new worktree
    const t = new MemoryTracker(() => {});
    let made = false;
    t.setHolders([
      { ...Stand, buildRoot: (command) => (made && command.startsWith("build:") ? command.slice(6) : undefined) },
    ]);
    const jobs = [jobOf(1, "wa", 100, "build:wb"), jobOf(2, "wb", 101, "build:wb")];
    t.observe(jobs);
    t.ingest(reading([proc(400, 4000, 100)], { 400: "srv:k0" }, chainFor(100, 400)), jobs);
    t.ingest(reading([proc(400, 4000, 500)]), jobs);
    assert.strictEqual(t.growthMb(1), 400, "while the command could not be read, k0 was wa's");
    made = true;
    t.ingest(reading([proc(400, 4000, 500), proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 100)]), jobs); // k0's server ends
    t.ingest(reading([proc(500, 5000, 100), proc(700, 7000, 50)], { 700: "srv:k0" }, chainFor(101, 700)), jobs);
    t.ingest(reading([proc(500, 5000, 300), proc(700, 7000, 60)]), jobs);
    assert.strictEqual(t.growthMb(1), 210, "k1 grew 200 and the new k0 10; the 400 of the old k0 is not wb's");
  }
  {
    // What a job's holder grew counts only while the key is still tied to the job's worktree
    const t = new MemoryTracker(() => {});
    t.setHolders([stand()]);
    const jobs = [jobOf(1, "wa", 100, "node x.js"), jobOf(2, "wc", 101, "build:wb")];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 400)]), jobs);
    assert.strictEqual(t.growthMb(1), 300, "while the key is tied to wa, the script job is blamed for it");
    t.ingest(reading([]), jobs);
    t.ingest(reading([proc(600, 6000, 70)], { 600: "srv:k1" }, chainFor(101, 600)), jobs);
    assert.strictEqual(t.growthMb(1), null, "a build root then ties the key to wb: what it grew is no longer wa's");
  }
  {
    // A buildRoot that throws counts as "no answer", with one line
    const lines: string[] = [];
    const t = new MemoryTracker((text) => lines.push(text));
    t.setHolders([
      {
        ...Stand,
        buildRoot: () => {
          throw new Error("kaboom");
        },
      },
    ]);
    const jobs = [job()];
    t.observe(jobs);
    t.ingest(reading([proc(500, 5000, 100)], { 500: "srv:k1" }, chainFor(100, 500)), jobs);
    t.ingest(reading([proc(500, 5000, 100), proc(501, 5000, 100)], { 501: "srv:k2" }, chainFor(100, 501)), jobs);
    assert.strictEqual(lines.filter((line) => line.includes("kaboom")).length, 1, "reported once");
    assert.strictEqual(t.heldMb("wa"), 200, "both servers stay with the job's worktree");
  }
}

/**
 * What the processes that a test budget counts hold now, per job: it follows them down, and an old sample tells
 * nothing.
 */
export function checkBudgetTaken(assert: AssertModule): void {
  const host = (pid: number, privateMb: number, workingSetMb: number, startMs = 5000): SampledProcess => ({
    ...proc(pid, startMs, privateMb, "Host"),
    workingSetMb,
  });
  const gone = new Set<number>();
  const made = (): MemoryTracker => {
    const t = new MemoryTracker(
      () => {},
      (pid) => gone.has(pid),
    );
    t.setHolders([{ ...Stand, budgetedProcessNames: ["hOST"] }]);
    return t;
  };
  const jobs = [job(), job({ id: 2, pid: 110, commandPid: 210 })];
  const at = 10000;
  {
    const t = made();
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "no sample yet");
    t.ingest(reading([host(500, 900, 700)], {}, undefined, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "no process table yet: nobody's");
    t.ingest(reading([host(500, 900, 700)], {}, chain(), at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 700, "found in a later sample; the smaller of private and resident");
    assert.strictEqual(t.budgetTakenMb(2, at), 0, "the other job has none");
    assert.strictEqual(t.growthMb(1), null, "and it is no growth of a build server");
    t.ingest(reading([host(500, 300, 700)], {}, undefined, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 300, "what it gave back it may take again: not the peak");
    assert.strictEqual(t.budgetTakenMb(1, at + BudgetedSampleMaxAgeMs), 300, "recent enough");
    assert.strictEqual(t.budgetTakenMb(1, at + BudgetedSampleMaxAgeMs + 1), 0, "too old: the sampler has stopped");
    assert.strictEqual(t.budgetTakenMb(1, at + 60000), 0, "a minute is too old whatever the limit is");
    gone.add(500);
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "ended since the sample: its memory is free again");
    gone.clear();
    assert.strictEqual(t.budgetTakenMb(1, at), 300);
    t.ingest(reading([], {}, undefined, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "the process is gone");
  }
  {
    // Two hosts of one job add up; one that no job started, and a reused pid, are credited to nobody
    const t = made();
    const table = chain();
    table.set(501, { ppid: 400, created: 5000 });
    table.set(502, { ppid: 1, created: 5000 });
    t.ingest(reading([host(500, 100, 100), host(501, 200, 200), host(502, 400, 400)], {}, table, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 300);
    t.ingest(reading([host(500, 1000, 1000, 9000)], {}, undefined, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "the same pid made later is another process");
  }
  {
    // A host that a test of host 500 started, through a runner: the budget is the peak of one host
    const t = made();
    const table = chain();
    table.set(600, { ppid: 500, created: 6000 });
    table.set(601, { ppid: 600, created: 6100 });
    t.ingest(reading([host(500, 1500, 1500), host(601, 350, 350, 6100)], {}, table, at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 1500, "only the outer host");
  }
  {
    // The client's next job does not take over a host of the one before, and an unknown start names no process
    const t = made();
    t.ingest(reading([host(500, 100, 100)], {}, chain(), at), [job({ id: 3, grantedAt: 5001 })]);
    assert.strictEqual(t.budgetTakenMb(3, at), 0, "made before the grant");
    const same = made();
    same.ingest(reading([host(500, 100, 100)], {}, chain(), at), [job({ id: 3, grantedAt: 5000 })]);
    assert.strictEqual(same.budgetTakenMb(3, at), 100, "made at the grant");
    t.ingest(reading([host(500, 100, 100, -1)], {}, chain(), at), jobs);
    assert.strictEqual(t.budgetTakenMb(1, at), 0, "no known start");
  }
}

/**
 * A restart of the scheduler: the next one reads from the state file which worktree a running server belongs to and how
 * far it grew during each running job. The server's parent is gone by then, so that no walk could tell it again.
 */
export function checkMemoryRestore(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-memory-restore-"));
  const made = (): JobServer =>
    new JobServer({
      slots: 4,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: directory,
      availableMb: () => 100000,
      log: () => {},
    });
  const add = (server: JobServer, id: number, worktree: string, pid: number): void => {
    const saved = { command: "node a.js", cwd: worktree, worktree, pid, compiles: true, grantedAt: 1000 * id };
    const record = server.createJob(saved, id, "running");
    server.records.set(id, record);
    server.scheduler.adopt(record);
  };
  const growths = (server: JobServer): (number | null)[] => [1, 2].map((id) => server.memory.tracker.growthMb(id));
  try {
    const server = made();
    server.memory.tracker.setHolders([Stand]);
    add(server, 1, "wa", 110);
    add(server, 2, "wb", 210);
    const table = new Map<number, ProcessRow>([
      [110, { ppid: 1, created: 500 }],
      [210, { ppid: 1, created: 500 }],
      [500, { ppid: 110, created: 5000 }],
      [600, { ppid: 210, created: 5000 }],
      [700, { ppid: 110, created: 5000 }],
      [701, { ppid: 210, created: 5000 }],
    ]);
    const servers = (a: number, b: number): SampledProcess[] => [
      proc(500, 5000, a),
      proc(600, 5000, b),
      proc(700, 5000, 50),
      proc(701, 5000, 50),
    ];
    const commands = { 500: "srv:ka", 600: "srv:kb", 700: "srv:both", 701: "srv:both" };
    server.memory.tracker.ingest(reading(servers(100, 200), commands, table), server.scheduler.running);
    server.memory.tracker.ingest(reading(servers(400, 250)), server.scheduler.running);
    assert.deepStrictEqual(growths(server), [300, 50]);
    server.store.persist();
    server.stopping = true;

    // One that is stopped again before its first sample hands on all it read, also for a server of no running job
    const between = made();
    assert.strictEqual(between.store.restore(), "current");
    [1, 2].forEach((id) => between.finish(between.find(id) as ServerJob, "succeeded", "done"));
    assert.deepStrictEqual(between.memory.tracker.snapshot().worktrees, server.memory.tracker.snapshot().worktrees);
    between.stopping = true;

    const next = made();
    assert.strictEqual(next.store.restore(), "current");
    next.memory.tracker.setHolders([Stand]);
    assert.deepStrictEqual(growths(next), [300, 50], "known before the first sample");
    // The parents of the servers are gone: a walk reaches no job
    const orphans = new Map<number, ProcessRow>([500, 600, 700, 701].map((pid) => [pid, { ppid: 1, created: 5000 }]));
    next.memory.tracker.ingest(reading(servers(350, 900), commands, orphans), next.scheduler.running);
    assert.deepStrictEqual(growths(next), [300, 700], "the peak stays, and more growth counts from the first start");
    assert.strictEqual(
      next.memory.tracker.heldMbFor(next.find(1) as ServerJob),
      350,
      "the server is still its worktree's",
    );
    // A job granted after the restart is credited with what the old server grows for it
    add(next, 3, "wc", 310);
    next.finish(next.find(1) as ServerJob, "succeeded", "done");
    add(next, 4, "wa", 410);
    next.memory.tracker.ingest(reading(servers(350, 900)), next.scheduler.running);
    next.memory.tracker.ingest(reading(servers(850, 900)), next.scheduler.running);
    assert.strictEqual(next.memory.tracker.growthMb(4), 500);
    assert.strictEqual(next.memory.tracker.growthMb(3), null);
    // Servers that are gone leave the file, so that it does not grow with every worktree there ever was
    next.finish(next.find(2) as ServerJob, "succeeded", "done");
    next.finish(next.find(4) as ServerJob, "succeeded", "done");
    const keys = (): string[] => next.memory.tracker.snapshot().worktrees.map(([key]) => key);
    assert.deepStrictEqual(keys(), ["srv:ka", "srv:kb", "srv:both"], "a server alive between two jobs is kept");
    next.memory.tracker.ingest(reading([]), next.scheduler.running);
    assert.deepStrictEqual(keys(), []);
    next.stopping = true;

    // Jobs that build another worktree than their own: the saved worktree counts, a build root still outranks a job's
    // claim, and the growth of a server that ended during the job is kept
    const elsewhere = { ...Stand, buildRoot: (text: string) => (text === "node a.js" ? "built" : undefined) };
    const first = made();
    first.memory.tracker.setHolders([elsewhere]);
    add(first, 1, "wa", 110);
    first.memory.tracker.ingest(reading([proc(500, 5000, 100)], { 500: "srv:ka" }, table), first.scheduler.running);
    first.memory.tracker.ingest(reading([proc(500, 5000, 400)]), first.scheduler.running);
    first.memory.tracker.ingest(reading([]), first.scheduler.running);
    first.store.persist();
    first.stopping = true;
    const second = made();
    assert.strictEqual(second.store.restore(), "current");
    assert.strictEqual(second.memory.tracker.growthMb(1), 300, "the server ended, the job runs on");
    second.memory.tracker.setHolders([Stand]);
    add(second, 2, "wb", 210);
    second.memory.tracker.ingest(reading([proc(600, 6000, 10)], { 600: "srv:ka" }, table), second.scheduler.running);
    assert.deepStrictEqual(
      second.memory.tracker.snapshot().worktrees,
      [["srv:ka", "built", "build-root", false]],
      "a job's claim does not move it",
    );
    second.stopping = true;

    // A damaged part is left out, and the rest of the file still counts
    const saved = JSON.parse(fs.readFileSync(server.store.path, "utf8")) as Record<string, unknown>;
    const good = { worktree: "wa", shared: false, holders: [["1:1", { key: "srv:x", start: 1, peak: 2, samples: 2 }]] };
    for (const memory of [
      7,
      { worktrees: "x", jobs: {} },
      { worktrees: [null, ["k"], ["k", "w", "other", false], [1, "w", "job", false]], jobs: [null, 5, { id: 1 }] },
      {
        worktrees: [["srv:x", "wa", "job", false]],
        jobs: [{ ...good, id: 1, holders: [["1:1", { key: "srv:x", samples: 2 }], 3] }],
      },
      { worktrees: [["srv:x", "wa", "job", false]], jobs: [{ ...good, id: 99 }] },
      ...[
        { start: -5, peak: 2, samples: 2 },
        { start: 3, peak: 2, samples: 2 },
        { start: 1, peak: 1e12, samples: 2 },
        { start: 1, peak: 2, samples: 2.5 },
        { start: "1", peak: 2, samples: 2 },
      ].map((growth) => ({
        worktrees: [["srv:x", "wa", "job", false]],
        jobs: [{ id: 1, worktree: "wa", shared: false, holders: [["1:1", { key: "srv:x", ...growth }]] }],
      })),
    ]) {
      fs.writeFileSync(server.store.path, JSON.stringify({ ...saved, memory }));
      const damaged = made();
      assert.strictEqual(damaged.store.restore(), "current");
      assert.deepStrictEqual(growths(damaged), [null, null], JSON.stringify(memory));
      damaged.stopping = true;
    }
  } finally {
    removeDirectory(directory);
  }
}

/** What a plugin must give to be a holder. */
export function checkHolderValidation(assert: AssertModule): void {
  assert.strictEqual(typeof validateHolder({ ...Stand, budgetedProcessNames: "Host" }), "string", "a list");
  assert.strictEqual(typeof validateHolder({ ...Stand, budgetedProcessNames: ["a'b"] }), "string", "plain names");
  assert.strictEqual(typeof validateHolder({ ...Stand, budgetedProcessNames: ["srv"] }), "string", "not a holder's");
  assert.notStrictEqual(typeof validateHolder({ ...Stand, budgetedProcessNames: ["Host"] }), "string");
  assert.strictEqual(typeof validateHolder(null), "string");
  assert.strictEqual(typeof validateHolder({ ...Stand, name: "" }), "string");
  assert.strictEqual(typeof validateHolder({ ...Stand, name: "a b" }), "string");
  assert.strictEqual(typeof validateHolder({ ...Stand, processNames: [] }), "string");
  assert.strictEqual(
    typeof validateHolder({ ...Stand, processNames: ["a'b"] }),
    "string",
    "a quote would end the script",
  );
  assert.strictEqual(typeof validateHolder({ ...Stand, processNames: ["*"] }), "string", "no wildcard");
  assert.strictEqual(typeof validateHolder({ ...Stand, identify: "no" }), "string");
  assert.strictEqual(
    typeof validateHolder({ ...Stand, buildRoot: "no" }),
    "string",
    "buildRoot is a function if given",
  );
  assert.notStrictEqual(typeof validateHolder({ ...Stand, buildRoot: () => undefined }), "string");
  assert.strictEqual(validateHolder(Stand), Stand, "a good holder is taken as it is");
}

/** The lines of the child: samples, its own errors, and what is not a sample. */
export function checkSampleLines(assert: AssertModule): void {
  const line = JSON.stringify({
    t: 1,
    p: [
      [10, 5000, 1048576 * 3, 1048576, "VBCSCompiler"],
      [11, "x", 1, 1, "bad"],
    ],
    new: { 10: "cmd text", x: "no" },
    table: [
      [10, 4, 4000],
      [4, 0, -1],
      ["z", 1, 1],
    ],
  });
  const sample = parseSampleLine(line) as MemorySample;
  assert.deepStrictEqual(sample.processes, [
    { pid: 10, startMs: 5000, privateMb: 3, workingSetMb: 1, name: "VBCSCompiler" },
  ]);
  assert.deepStrictEqual([...(sample.commands ?? [])], [[10, "cmd text"]]);
  assert.deepStrictEqual(
    [...(sample.table ?? [])],
    [
      [10, { ppid: 4, created: 4000 }],
      [4, { ppid: 0, created: -1 }],
    ],
  );
  assert.strictEqual(sample.readAtMs, 1, "the time the memory was read");
  assert.deepStrictEqual(
    parseSampleLine('{"t":1,"p":[]}'),
    { processes: [], readAtMs: 1 },
    "no new process: no commands or table",
  );
  assert.deepStrictEqual(parseSampleLine('{"p":[]}'), { processes: [] }, "no time: it counts for every job");
  assert.deepStrictEqual(parseSampleLine('{"t":"x","p":[]}'), { processes: [] }, "a time that is no number is dropped");
  assert.deepStrictEqual(parseSampleLine('{"error":"no access"}'), { error: "no access" });
  assert.deepStrictEqual(
    parseSampleLine('\uFEFF{"t":1,"p":[]}'),
    { processes: [], readAtMs: 1 },
    "a byte order mark is skipped",
  );
  for (const text of ["", "not json", "[1]", "null", '{"t":1}', '{"p":3}']) {
    assert.strictEqual(parseSampleLine(text), null, JSON.stringify(text));
  }
  const script = samplerScript(["VBCSCompiler", "Srv"], 4242, 2000);
  assert.ok(script.includes("$parentPid = 4242") && script.includes("@('VBCSCompiler','Srv')"), "the script's inputs");
  assert.ok(script.includes("Start-Sleep -Milliseconds 2000"));
  // The time of a line is when the processes were read, before the table query that delays the line, and in epoch ms
  const readAt = script.indexOf("$readAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()");
  assert.ok(
    readAt > 0 && readAt < script.indexOf("Get-Process -Name"),
    "the time is taken before the processes are read",
  );
  assert.ok(script.indexOf("Get-Process -Name") < script.indexOf("Get-CimInstance"), "and the table query comes after");
  assert.ok(script.includes(`'{"t":' + $readAt + ',"p":[`), "the line carries that time, not the time it is written");
}

/** A stand-in for the PowerShell child: node writes one sample line and then waits or ends. */
const nodeChild =
  (code: string, started?: () => void): SpawnSampler =>
  () => {
    started?.();
    return spawn(process.execPath, ["-e", code], { stdio: ["ignore", "pipe", "pipe"], windowsHide: true });
  };

const OneLine = String.raw`process.stdout.write('{"t":1,"p":[[7,1,1048576,1048576,"Srv"]]}\n')`;

/** The sampler keeps its child: lines in pieces, a failing handler, the restart with a wait, and the stop. */
export async function checkMemorySamplerChild(assert: AssertModule): Promise<void> {
  {
    // Lines that arrive in pieces and several at once; a handler that throws costs one sample, not the child
    const samples: MemorySample[] = [];
    const logs: string[] = [];
    let spawned = 0;
    const code = String.raw`
      const line = JSON.stringify({ t: 1, p: [[7, 1, 1048576 * 5, 1048576, "Srv"]] });
      process.stdout.write(line.slice(0, 10));
      setTimeout(() => process.stdout.write(line.slice(10) + "\n" + line + "\n" + "garbage\n" + line + "\n"), 100);
      setInterval(() => {}, 1000);`;
    const sampler = new MemorySampler({
      names: ["Srv"],
      log: (text) => logs.push(text),
      onSample: (sample) => {
        samples.push(sample);
        if (samples.length === 2) {
          throw new Error("handler failure");
        }
      },
      spawnChild: nodeChild(code, () => spawned++),
    });
    sampler.start();
    try {
      await until("three samples from the stand-in child", () => samples.length >= 3);
      assert.strictEqual(samples[0]?.processes[0]?.privateMb, 5, "a line cut in two arrives whole");
      assert.strictEqual(spawned, 1, "one child, however many lines");
      assert.ok(
        logs.some((text) => text.includes("handler failure")),
        "the failing handler is logged",
      );
      assert.strictEqual(sampler.running, true);
    } finally {
      sampler.stop();
    }
    assert.strictEqual(sampler.running, false);
    await new Promise((resolve) => setTimeout(resolve, 300));
    assert.strictEqual(spawned, 1, "no restart after the stop");
  }
  {
    // A child that ends is started again, after a wait that doubles
    const starts: number[] = [];
    const waits: number[] = [];
    let samples = 0;
    const sampler = new MemorySampler({
      names: ["Srv"],
      log: () => {},
      onSample: () => samples++,
      onRestartWait: (ms) => waits.push(ms),
      spawnChild: nodeChild(OneLine, () => starts.push(Date.now())),
      restartMs: { first: 60, longest: 200 },
    });
    sampler.start();
    try {
      await until("four starts of the stand-in child", () => starts.length >= 4 && samples >= 4);
    } finally {
      sampler.stop();
    }
    assert.deepStrictEqual(waits.slice(0, 3), [60, 120, 200], "the wait doubles, and stops at the longest");
  }
  {
    // A child that cannot be started is tried again; one that goes silent is stopped and started again
    const logs: string[] = [];
    let tries = 0;
    const failing = new MemorySampler({
      names: ["Srv"],
      log: (text) => logs.push(text),
      onSample: () => {},
      spawnChild: () => {
        tries++;
        throw new Error("no powershell");
      },
      restartMs: { first: 30, longest: 60 },
    });
    failing.start();
    try {
      await until("two tries to start the child", () => tries >= 2);
    } finally {
      failing.stop();
    }
    assert.ok(logs.some((text) => text.includes("no powershell")));
    let silentStarts = 0;
    const silent = new MemorySampler({
      names: ["Srv"],
      log: (text) => logs.push(text),
      onSample: () => {},
      spawnChild: nodeChild("setInterval(() => {}, 1000)", () => silentStarts++),
      restartMs: { first: 30, longest: 60 },
      silentMs: 100,
    });
    silent.start();
    try {
      await until("the silent child to be started again", () => silentStarts >= 2, undefined, 30000);
    } finally {
      silent.stop();
    }
    assert.ok(logs.some((text) => text.includes("wrote nothing")));
  }
}

/** The real child: PowerShell reads this very process, its command line and the process table (Windows). */
export async function checkMemorySamplerPowerShell(assert: AssertModule): Promise<void> {
  if (process.platform !== "win32") {
    return;
  }
  const samples: MemorySample[] = [];
  const logs: string[] = [];
  const startedAt = Date.now();
  // A process whose command line has a character that Shift_JIS ends with a backslash byte (the console of a Japanese
  // Windows writes that code page unless the sampler sets UTF-8): the line it is in must still parse
  const wide = spawn(process.execPath, ["-e", "setInterval(() => {}, 1000)", "\u8868"], {
    stdio: "ignore",
    windowsHide: true,
  });
  const sampler = new MemorySampler({
    names: ["node"],
    log: (text) => logs.push(text),
    onSample: (sample) => samples.push(sample),
    spawnChild: spawnPowerShell,
    periodMs: 200,
  });
  sampler.start();
  try {
    await until(
      "PowerShell to report this process and then a second sample",
      () => samples.length >= 3,
      () => logs.join(" | "),
      60000,
    );
  } finally {
    sampler.stop();
    wide.kill();
  }
  const first = samples.find((sample) => sample.commands?.has(process.pid));
  assert.ok(first !== undefined, `this process is new in one sample (${logs.join(" | ")})`);
  const own = first.processes.find((item) => item.pid === process.pid);
  assert.ok(own !== undefined && own.privateMb > 10 && own.workingSetMb > 10, "its memory is read");
  assert.ok(own.startMs > 0 && own.startMs <= Date.now(), "and its start time");
  assert.ok((first.commands?.get(process.pid) ?? "").length > 0, "with its command line");
  assert.ok(
    first.readAtMs !== undefined && first.readAtMs >= startedAt && first.readAtMs <= Date.now(),
    `and the time it was read, in epoch ms like the clock of the scheduler (${first.readAtMs}, from ${startedAt})`,
  );
  assert.ok(
    (first.commands?.get(wide.pid ?? -1) ?? "").endsWith("\u8868"),
    `a command line with a non-ASCII character arrives whole (${first.commands?.get(wide.pid ?? -1)})`,
  );
  assert.ok(
    first.table?.get(process.pid)?.ppid !== undefined && (first.table?.size ?? 0) > 10,
    "and the process table",
  );
  assert.ok(
    samples.filter((sample) => sample.commands !== undefined && sample.commands.has(process.pid)).length === 1,
    "a process is announced once",
  );
  const after = samples[samples.length - 1];
  assert.ok(
    after?.processes.some((item) => item.pid === process.pid),
    "and measured in every sample",
  );
}

/** The scheduler learns from a run: the grant, the samples, the end, the next job's estimate and the log line. */
export async function checkCompileMemoryInServer(assert: AssertModule): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-compile-server-"));
  const lines: string[] = [];
  const server = new JobServer({
    slots: 2,
    memoryMb: 1e9,
    policy: "fifo",
    port: 0,
    stateDir: directory,
    log: (text) => lines.push(text),
  });
  server.scheduler.holdUntil = 0;
  server.memory.tracker.setHolders([Stand]);
  await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
  const port = (server.server.address() as net.AddressInfo).port;
  const clients: RawClient[] = [];
  const command = "node -e 1 # compile memory";
  // This very process is the client of the jobs, so a table that names it as the parent of a server ties that server
  const table = (): Map<number, ProcessRow> =>
    new Map([
      [process.pid, { ppid: 1, created: -1 }],
      [9001, { ppid: process.pid, created: -1 }],
    ]);
  const run = async (samples: MemorySample[], exitCode = 0, text = command) => {
    const c = await connectRaw(port);
    clients.push(c);
    c.send({ ...registration(text, 1, process.pid), cwd: directory });
    const granted = await c.until("granted");
    assert.ok(granted !== null);
    const record = server.find(Number(granted.id)) as NonNullable<ReturnType<JobServer["find"]>>;
    for (const sample of samples) {
      server.memory.tracker.ingest(sample, server.scheduler.running);
    }
    const view = server.compileView(record);
    c.send({ type: "done", completed: true, exitCode });
    await c.until("done-ok");
    c.close();
    return { view, record };
  };
  try {
    const first = await run([
      reading([proc(9001, 5000, 100)], { 9001: "srv:k1" }, table()),
      reading([proc(9001, 5000, 400)]),
      reading([proc(9001, 5000, 300)]),
    ]);
    assert.strictEqual(first.view.compileGrowthMb, 300, "status shows the growth of the running job");
    assert.strictEqual(first.view.compileMb, undefined, "nothing learned, no test budget: no guess");
    const key = RunHistory.key(command);
    assert.strictEqual(server.history.commands[key]?.compileMb, 300, "the run's growth is learned at its end");
    const second = await run([reading([proc(9001, 5000, 300)]), reading([proc(9001, 5000, 300)])]);
    assert.strictEqual(second.view.compileMb, 300, "the next run shows what was learned");
    assert.strictEqual(second.view.compileFrom, "exact");
    assert.strictEqual(second.view.compileGrowthMb, 0);
    assert.strictEqual(server.history.commands[key]?.compileMb, 240, "a run that grew nothing moves it a fifth down");
    assert.ok(
      lines.some((line) => line.startsWith("grant ") && line.includes("compiler-server 300 MB")),
      "the grant line says what the server held",
    );
    // A failed run stops early: it may raise the learned value, never lower it
    await run([reading([proc(9001, 5000, 300)]), reading([proc(9001, 5000, 300)])], 1);
    assert.strictEqual(
      server.history.commands[key]?.compileMb,
      240,
      "a failed run that grew nothing does not lower it",
    );
    await run([reading([proc(9001, 5000, 300)]), reading([proc(9001, 5000, 700)])], 1);
    assert.strictEqual(server.history.commands[key]?.compileMb, 400, "a failed run that grew more raises it");
    // A run that ended before any sample reached it learns nothing, though the tracker still holds the server's last size
    await run([]);
    assert.strictEqual(server.history.commands[key]?.compileMb, 400, "a succeeded run with no sample leaves the value");
    // One sample is only the start: a short job whose sample lands mid-compile would read 0
    await run([reading([proc(9001, 5000, 300)])]);
    assert.strictEqual(
      server.history.commands[key]?.compileMb,
      400,
      "a succeeded run with one sample leaves the value",
    );
    // A run whose worktree had two jobs at once learns nothing
    const a = await connectRaw(port);
    const b = await connectRaw(port);
    clients.push(a, b);
    a.send({ ...registration(command, 1, process.pid), cwd: directory });
    const grantedA = await a.until("granted");
    b.send({ ...registration(command, 1, process.pid + 1), cwd: directory });
    const grantedB = await b.until("granted");
    assert.ok(grantedA !== null && grantedB !== null);
    server.memory.tracker.ingest(reading([proc(9001, 5000, 2000)]), server.scheduler.running);
    a.send({ type: "done", completed: true, exitCode: 0 });
    await a.until("done-ok");
    b.send({ type: "done", completed: true, exitCode: 0 });
    await b.until("done-ok");
    assert.strictEqual(server.history.commands[key]?.compileMb, 400, "two jobs of one worktree: not learned from");
    // A job that builds another worktree's project: its grant line counts the server of that worktree
    const elsewhere = "x:\\__dummy__\\elsewhere";
    server.memory.tracker.setHolders([
      { ...Stand, buildRoot: (text) => (text.includes("builds elsewhere") ? elsewhere : undefined) },
    ]);
    const elsewhereTable = new Map<number, ProcessRow>([
      [process.pid, { ppid: 1, created: -1 }],
      [9002, { ppid: process.pid, created: -1 }],
    ]);
    const building = "node -e 1 # builds elsewhere";
    await run([reading([proc(9002, 5000, 200)], { 9002: "srv:k5" }, elsewhereTable)], 0, building);
    await run([reading([proc(9002, 5000, 210)])], 0, building);
    assert.ok(
      lines.some(
        (line) =>
          line.startsWith("grant ") && line.includes("builds elsewhere") && line.includes("compiler-server 200 MB"),
      ),
      "the grant line of a job that builds in another worktree counts the server of that worktree",
    );
  } finally {
    server.stopping = true;
    for (const c of clients) {
      c.close();
    }
    for (const record of server.records.values()) {
      record.connection?.socket.destroy();
    }
    await new Promise<void>((resolve) => server.server.close(() => resolve()));
    removeDirectory(directory);
  }
}

/**
 * A scheduler that a client starts through WMI does not inherit the environment, so the client puts
 * `--no-memory-watch` on the command line of both starts (WMI and a plain child) when its own CURIUS_JOB_QUEUE_MEMORY_WATCH
 * is 0, and serve reads it.
 */
export function checkMemoryWatchSwitch(assert: AssertModule): void {
  assert.strictEqual(parseArgs(["serve", "--no-memory-watch"]).noMemoryWatch, true);
  assert.strictEqual(parseArgs(["serve"]).noMemoryWatch, false, "off unless asked for");
  const stateDir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-memory-switch-"));
  const saved = { state: process.env[StateDirectoryVariable], watch: process.env[MemoryWatchVariable] };
  const restore = (name: string, value: string | undefined): void => {
    if (value === undefined) {
      delete process.env[name];
    } else {
      process.env[name] = value;
    }
  };
  const endpoint = { port: 47117, slots: 2, memoryMb: 1024, policy: "hrrn" as const };
  // The arguments of the start: through WMI (as on Windows) or as a plain child (as elsewhere, and when WMI fails)
  const argumentsOf = (platform: NodeJS.Platform): string[] => {
    let seen: string[] = [];
    const launcher = new SchedulerLauncher(endpoint, {
      platform,
      startThroughWmi: (args) => {
        seen = args;
        return true;
      },
      openLog: () => 42,
      closeLog: () => {},
      spawnChild: ((_file: string, args: string[]) => {
        seen = args;
        return { unref: () => {} };
      }) as unknown as typeof SpawnFunction,
    });
    launcher.start();
    return seen;
  };
  try {
    process.env[StateDirectoryVariable] = stateDir;
    for (const platform of ["win32", "linux"] as const) {
      process.env[MemoryWatchVariable] = "0";
      assert.ok(
        argumentsOf(platform).includes("--no-memory-watch"),
        `${platform}: the switch goes on the command line`,
      );
      delete process.env[MemoryWatchVariable];
      assert.ok(
        !argumentsOf(platform).includes("--no-memory-watch"),
        `${platform}: and only when the client has it set`,
      );
      process.env[MemoryWatchVariable] = "1";
      assert.ok(
        !argumentsOf(platform).includes("--no-memory-watch"),
        `${platform}: any value but 0 leaves the watch on`,
      );
    }
  } finally {
    restore(StateDirectoryVariable, saved.state);
    restore(MemoryWatchVariable, saved.watch);
    removeDirectory(stateDir);
  }
}

/**
 * The same for `--no-memory-headroom`: a client that has CURIUS_JOB_QUEUE_MEMORY_HEADROOM=0 puts it on the command line
 * of both starts, so that the scheduler it starts does not count the machine's free memory in its grants.
 */
export function checkMemoryHeadroomSwitch(assert: AssertModule): void {
  const stateDir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-headroom-switch-"));
  const saved = { state: process.env[StateDirectoryVariable], headroom: process.env[MemoryHeadroomVariable] };
  const restore = (name: string, value: string | undefined): void => {
    if (value === undefined) {
      delete process.env[name];
    } else {
      process.env[name] = value;
    }
  };
  const endpoint = { port: 47118, slots: 2, memoryMb: 1024, policy: "hrrn" as const };
  const argumentsOf = (platform: NodeJS.Platform): string[] => {
    let seen: string[] = [];
    const launcher = new SchedulerLauncher(endpoint, {
      platform,
      startThroughWmi: (args) => {
        seen = args;
        return true;
      },
      openLog: () => 42,
      closeLog: () => {},
      spawnChild: ((_file: string, args: string[]) => {
        seen = args;
        return { unref: () => {} };
      }) as unknown as typeof SpawnFunction,
    });
    launcher.start();
    return seen;
  };
  try {
    process.env[StateDirectoryVariable] = stateDir;
    for (const platform of ["win32", "linux"] as const) {
      process.env[MemoryHeadroomVariable] = "0";
      assert.ok(
        argumentsOf(platform).includes("--no-memory-headroom"),
        `${platform}: the switch goes on the command line`,
      );
      delete process.env[MemoryHeadroomVariable];
      assert.ok(
        !argumentsOf(platform).includes("--no-memory-headroom"),
        `${platform}: and only when the client has it set`,
      );
      process.env[MemoryHeadroomVariable] = "1";
      assert.ok(!argumentsOf(platform).includes("--no-memory-headroom"), `${platform}: any value but 0 leaves it on`);
    }
  } finally {
    restore(StateDirectoryVariable, saved.state);
    restore(MemoryHeadroomVariable, saved.headroom);
    removeDirectory(stateDir);
  }
}

export const MemoryChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkCompileMemoryLearning,
  checkCompileMemoryFallback,
  checkHistoryWithoutCompileMemory,
  checkOwnerWalk,
  checkMemoryTracker,
  checkMemoryWorktreeMapping,
  checkBudgetTaken,
  checkMemoryRestore,
  checkHolderValidation,
  checkSampleLines,
  checkMemorySamplerChild,
  checkMemorySamplerPowerShell,
  checkCompileMemoryInServer,
  checkMemoryWatchSwitch,
  checkMemoryHeadroomSwitch,
};
