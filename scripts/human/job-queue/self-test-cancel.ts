// Part 17 of the job queue self-test: a cancel leaves no process of the command. The processes that taskkill /T and a
// process group do not reach are found by the marker in their environment (command-marker.ts):
//   - Windows with Git Bash: `bash -c 'sleep A & sleep B'` (msys forks that taskkill /T loses);
//   - Windows with WSL: a `nohup` process that ignores the SIGHUP of the closing session;
//   - Linux: a command that ignores SIGTERM (SIGKILL after the grace) and a `setsid` grandchild (outside the group);
//   - everywhere: the marker of one job never reaches the processes of another, and the marker file reader is exact.
// A check that cannot run here (no Git Bash, no WSL, not Linux) says so and is skipped.

import * as assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { spawn, spawnSync, type ChildProcess } from "node:child_process";
import {
  CancelledExitCode,
  EntryScript,
  KillGraceMs,
  MarkVariable,
  OrphanPollMs,
  OuterMarksVariable,
  StartupGraceMs,
  TurnMarkVariable,
  TurnOuterVariable,
} from "./constants.ts";
import {
  entryCarries,
  findMarkedProcesses,
  isMarker,
  markEnvironment,
  markerEntry,
  newMarker,
  runProgram,
  unmarkedEnvironment,
} from "./command-marker.ts";
import { gpuLockEnvironment, ProcessRunHost } from "./client-run-host.ts";
import type { RunOptions } from "./client.ts";
import { gitBashPath } from "./git-bash.ts";
import { request } from "./client-connect.ts";
import { ProcessTable } from "./system.ts";
import {
  deadPid,
  delay,
  getSelfTestWaitMs,
  registration,
  stopAndWait,
  withActiveWait,
  type QueueFixture,
} from "./self-test-support.ts";

/** A sleep length no other process uses: a random one in the range of an hour or more. */
function uniqueSleep(): number {
  return 700000 + Math.floor(Math.random() * 200000) * 2;
}

/** Windows: the ids of the processes whose command line matches the regular expression; fails when the query fails. */
function windowsProcesses(pattern: string): number[] {
  const query =
    // Stop: without it a query that fails (a bad pattern) still exits with 0 and counts as "no process"
    `$ErrorActionPreference = 'Stop'; Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match '${pattern}' } | ` +
    "ForEach-Object { $_.ProcessId }";
  const found = spawnSync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", query], {
    encoding: "utf8",
    windowsHide: true,
  });
  assert.ok(
    found.error === undefined && found.status === 0,
    `the process query failed: ${found.error?.message ?? found.status}`,
  );
  return found.stdout
    .split(/\r?\n/)
    .map((line) => Number(line.trim()))
    .filter((pid) => Number.isInteger(pid) && pid > 0);
}

/** Linux: the ids of the processes that run `sleep <seconds>` (compared with the whole command line). */
function linuxProcesses(seconds: readonly number[]): number[] {
  const wanted = new Set(seconds.map((s) => `sleep\0${s}\0`));
  const found: number[] = [];
  for (const name of fs.readdirSync("/proc")) {
    if (!/^\d+$/.test(name)) {
      continue;
    }
    try {
      if (wanted.has(fs.readFileSync(`/proc/${name}/cmdline`, "latin1"))) {
        found.push(Number(name));
      }
    } catch {
      continue; // ended meanwhile
    }
  }
  return found;
}

/** WSL: the ids (inside Linux) of the processes that run `sleep <seconds>`; fails when the query fails. */
function wslProcesses(seconds: readonly number[]): number[] {
  const lengths = seconds.map((s) => `$3 == "${s}"`).join(" || ");
  const script = `ps -eo pid=,args= | awk '$2 == "sleep" && NF == 3 && (${lengths}) { print $1 }'`;
  const found = spawnSync("wsl.exe", ["-e", "sh", "-c", script], { encoding: "utf8", windowsHide: true });
  assert.ok(
    found.error === undefined && found.status === 0,
    `the WSL process query failed: ${found.error?.message ?? found.status}`,
  );
  return found.stdout
    .split(/\r?\n/)
    .map((line) => Number(line.trim()))
    .filter((pid) => Number.isInteger(pid) && pid > 0);
}

interface Scenario {
  /** What the check is, for the messages. */
  name: string;
  command: string;
  shell: string;
  /** The sleeps the command starts, and how to find them. */
  seconds: number[];
  find: (seconds: readonly number[]) => number[];
  kill: (pids: readonly number[]) => void;
  /** Checked once nothing of the command is left. */
  verify?: () => void;
  /** Runs whatever happened. */
  cleanup?: () => void;
}

/** Queues the command in the given shell and resolves to its job and a promise of the client's exit code. */
async function startRun(
  fixture: QueueFixture,
  port: number,
  shell: string,
  command: string,
): Promise<{ jobId: number; ended: Promise<number | null>; client: ChildProcess }> {
  // The client's output goes to a file, not a pipe: a survivor that held a pipe would keep the client's "close" from
  // coming. The file says why a client never queued its job.
  const logPath = path.join(fixture.dir, `client-${process.hrtime.bigint()}.log`);
  const log = fs.openSync(logPath, "w");
  let client: ChildProcess;
  try {
    client = fixture.track(
      spawn(
        process.execPath,
        [EntryScript, "run", "--port", String(port), "--slots", "2", "--shell", shell, "--", command],
        { stdio: ["ignore", log, log], windowsHide: true, env: fixture.env },
      ),
    );
  } finally {
    fs.closeSync(log);
  }
  const ended = new Promise<number | null>((resolve) => client.on("exit", resolve));
  const output = (): string => `its output:\n${fs.readFileSync(logPath, "utf8")}`;
  // A client that ends before its job is known fails at once, with its exit code and output, instead of after the wait
  const endedFirst = ended.then((code) => {
    throw new assert.AssertionError({
      message: `the client of "${command}" ended with ${code} before its job was known; ${output()}`,
    });
  });
  endedFirst.catch(() => undefined); // once the job is known, the client's end is the caller's to check
  const known = fixture.jobWith(port, command).catch((error: unknown) => {
    // The wait ran out with the client still running: what it printed says where it stands
    throw new assert.AssertionError({
      message: `${error instanceof Error ? error.message : String(error)}; ${output()}`,
    });
  });
  known.catch(() => undefined); // the race reports it; a late failure after the client ended is not a second error
  const job = await Promise.race([known, endedFirst]);
  return { jobId: job.id, ended, client };
}

/** Polls until `find` gives the expected number of processes (or no more than it, for 0). */
async function untilProcesses(what: string, find: () => number[], count: number): Promise<void> {
  await withActiveWait(what, async () => {
    const deadline = Date.now() + getSelfTestWaitMs();
    for (;;) {
      const found = find().length;
      if (count === 0 ? found === 0 : found >= count) {
        return;
      }
      assert.ok(Date.now() < deadline, `within ${getSelfTestWaitMs()} ms: ${what} (last state: ${found} found)`);
      await delay(250);
    }
  });
}

function cancelJob(fixture: QueueFixture, port: number, jobId: number): void {
  const cancel = spawnSync(process.execPath, [EntryScript, "cancel", String(jobId), "--port", String(port)], {
    env: fixture.env,
    encoding: "utf8",
    windowsHide: true,
  });
  assert.strictEqual(cancel.status, 0, `cancel ${jobId}: ${cancel.stdout}${cancel.stderr}`);
}

/**
 * Queues the command, waits until all its sleeps run, cancels the job, and checks that the client ends as cancelled and
 * that no sleep is left. Whatever is left is stopped by the check itself, by pid, so that a failure leaves nothing.
 */
async function cancelLeavesNothing(fixture: QueueFixture, port: number, scenario: Scenario): Promise<void> {
  const { jobId, ended } = await startRun(fixture, port, scenario.shell, scenario.command);
  const find = (): number[] => scenario.find(scenario.seconds);
  try {
    await untilProcesses(`${scenario.name}: the sleeps of the command run`, find, scenario.seconds.length);
    cancelJob(fixture, port, jobId);
    assert.strictEqual(await ended, CancelledExitCode, `${scenario.name}: the client ends as cancelled`);
    // The client has stopped the command before it left; a process that is ending may take a moment to disappear
    await untilProcesses(`${scenario.name}: no process of the command is left`, find, 0);
    scenario.verify?.();
  } finally {
    scenario.kill(find());
    scenario.cleanup?.();
  }
}

/**
 * The marker file reader on a made-up /proc: a whole marker only (as the process's own or among its outer ones), the
 * process group read from stat, this process left out, and the build servers that jobs share left alone (a compiler
 * server, an MSBuild node kept for reuse; an MSBuild node that is not kept is the job's own).
 */
function checkFindMarkedProcesses(): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-proc-"));
  try {
    const addProcess = (
      pid: number,
      pgid: number,
      marker: string | null,
      comm = "tool",
      args = ["tool"],
      outer: readonly string[] = [],
    ): void => {
      fs.mkdirSync(path.join(root, String(pid)));
      const entries = [
        "PATH=/bin",
        ...(marker === null ? [] : [markerEntry(marker)]),
        ...(outer.length > 0 ? [`${OuterMarksVariable}=${outer.join(",")}`] : []),
        "HOME=/home/x",
      ];
      fs.writeFileSync(path.join(root, String(pid), "environ"), `${entries.join("\0")}\0`);
      fs.writeFileSync(path.join(root, String(pid), "cmdline"), `${args.join("\0")}\0`);
      // The command name may hold spaces and parentheses
      fs.writeFileSync(path.join(root, String(pid), "stat"), `${pid} (${comm}) S 1 ${pgid} ${pgid} 0 -1 0\n`);
    };
    const a = "5:1:aaaaaaaaaaaa";
    const b = "5:1:bbbbbbbbbbbb"; // the same job id, another run
    const inner = "5:2:cccccccccccc"; // a job queued inside job a's command
    addProcess(101, 100, a);
    addProcess(102, 7, a, "a (b) c");
    addProcess(103, 100, "5:11:aaaaaaaaaaaa"); // another job whose id starts like this one
    addProcess(104, 100, "55:1:aaaaaaaaaaaa"); // another scheduler
    addProcess(105, 100, null);
    addProcess(106, 100, b);
    addProcess(107, 100, a, "dotnet", ["dotnet", "/sdk/Roslyn/bincore/VBCSCompiler.dll", "-pipename:x"]);
    addProcess(108, 100, a, "dotnet", ["dotnet", "/sdk/MSBuild.dll", "/nodemode:1", "/nodeReuse:true", "/low:false"]);
    addProcess(109, 100, a, "dotnet", ["dotnet", "/sdk/Razor/rzc.dll", "server", "-p", "x"]);
    addProcess(110, 100, a, "dotnet", ["dotnet", "/sdk/MSBuild.dll", "/nodemode:1", "/nodeReuse:false"]); // its own
    addProcess(111, 100, inner, "tool", ["tool"], [a]); // inside a: a stop of a reaches it, a stop of inner only inner
    addProcess(112, 100, inner, "tool", ["tool"], ["5:9:dddddddddddd", a, b]); // a deeper chain
    addProcess(113, 100, inner, "tool", ["tool"], ["5:9:dddddddddddd", "5:1:aaaaaaaaaaaaX"]); // an element that only starts like a
    fs.writeFileSync(path.join(root, "not-a-process"), "x");
    assert.deepStrictEqual(
      findMarkedProcesses([a], root).map((f) => [f.pid, f.pgid]),
      [
        [101, 100],
        [102, 7],
        [110, 100],
        [111, 100],
        [112, 100],
      ],
      "the whole marker only (not 5:11, not 55:1, not another run, not an element that starts like it), as the own " +
        "marker or among the outer ones, the group of a name that holds parentheses, and not the shared build servers",
    );
    assert.deepStrictEqual(
      findMarkedProcesses([inner], root).map((f) => f.pid),
      [111, 112, 113],
      "a stop of the inner job reaches only its own processes, never the outer job's",
    );
    assert.deepStrictEqual(
      findMarkedProcesses([a, b], root).map((f) => f.pid),
      [101, 102, 106, 110, 111, 112],
      "several markers at once",
    );
    assert.deepStrictEqual(findMarkedProcesses([a], path.join(root, "missing")), [], "no /proc: nothing found");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

/** The marker of a command and its environment. */
function checkMarkerEnvironment(): void {
  const marker = newMarker(47117, 12);
  assert.match(marker, /^47117:12:[0-9a-f]{12}$/, "port, job id and a random part");
  assert.notStrictEqual(newMarker(47117, 12), marker, "new for every run");
  assert.ok(isMarker(marker));
  for (const bad of [
    "",
    "47117:12",
    "47117:12:XYZ",
    `${marker}; rm -rf x`,
    `${marker}\n`,
    "$(id):1:aaaaaaaaaaaa",
    5,
    null,
  ]) {
    assert.ok(!isMarker(bad), `not a marker: ${String(bad)}`);
  }
  assert.strictEqual(markerEntry(marker), `${MarkVariable}=${marker}`);
  const marked = markEnvironment({ A: "1", WSLENV: "X/p:Y" }, marker);
  assert.strictEqual(marked[MarkVariable], marker);
  assert.strictEqual(marked[OuterMarksVariable], undefined, "a run outside any job has no outer marks");
  if (process.platform === "win32") {
    assert.strictEqual(marked.WSLENV, `X/p:Y:${MarkVariable}`, "WSLENV keeps its entries and gains the marker");
    assert.strictEqual(markEnvironment(marked, marker).WSLENV, `X/p:Y:${MarkVariable}`, "no duplicate entry");
    assert.strictEqual(markEnvironment({}, marker).WSLENV, MarkVariable, "WSLENV that was not set");
  } else {
    assert.strictEqual(marked.WSLENV, "X/p:Y", "WSLENV is a Windows variable: untouched elsewhere");
  }
  // A run that queues a job inside another job's command keeps the markers around it, its own stays the first
  const outerMarker = newMarker(47117, 5);
  const farMarker = newMarker(47117, 3);
  const inside = markEnvironment({ [MarkVariable]: outerMarker, [OuterMarksVariable]: farMarker, WSLENV: "X" }, marker);
  assert.strictEqual(inside[MarkVariable], marker, "its own marker");
  assert.strictEqual(inside[OuterMarksVariable], `${outerMarker},${farMarker}`, "the outer ones, nearest first");
  assert.strictEqual(
    markEnvironment({ [MarkVariable]: marker }, marker)[OuterMarksVariable],
    undefined,
    "never itself as an outer one",
  );
  assert.strictEqual(
    markEnvironment({ [OuterMarksVariable]: `${farMarker},junk;rm` }, marker)[OuterMarksVariable],
    farMarker,
    "what is not a marker is dropped",
  );
  if (process.platform === "win32") {
    assert.strictEqual(inside.WSLENV, `X:${MarkVariable}:${OuterMarksVariable}`, "WSL gets the outer marks too");
  }
  const bare = unmarkedEnvironment({
    ...inside,
    [TurnMarkVariable]: marker,
    [TurnOuterVariable]: outerMarker,
    KEEP: "1",
  });
  assert.deepStrictEqual(
    [bare[MarkVariable], bare[OuterMarksVariable], bare[TurnMarkVariable], bare[TurnOuterVariable], bare.KEEP],
    [undefined, undefined, undefined, undefined, "1"],
    "an unmarked environment has no marker of any kind",
  );
}

/**
 * gpu-lock.js carries no marker, not even the one of a job this --gpu run started inside (a stop of that job would kill
 * it and leave its lock behind); its command gets the turn's marker through the holder.
 */
function checkGpuLockEnvironment(): void {
  const outer = newMarker(47117, 5);
  const turn = newMarker(47117, 6);
  const far = newMarker(47117, 3);
  const env = gpuLockEnvironment({ command: "x", shell: "" } as RunOptions, 6, turn, {
    [MarkVariable]: outer,
    [OuterMarksVariable]: far,
    KEEP: "1",
  });
  assert.deepStrictEqual(
    [env[MarkVariable], env[OuterMarksVariable], env[TurnMarkVariable], env.KEEP],
    [undefined, undefined, turn, "1"],
    "no marker for gpu-lock.js; the turn's marker for its command",
  );
  for (const [name, value] of Object.entries(env)) {
    for (const marker of [outer, far, turn]) {
      assert.ok(!entryCarries(`${name}=${value}`, marker), `gpu-lock.js's ${name} is a marker that a search matches`);
    }
  }
  assert.strictEqual(env[TurnOuterVariable], `${outer},${far}`, "the enclosing markers are handed over, unsearchable");
  // What the inner client builds for the command under the lock (it runs with the lock's environment): its own marker
  // is the turn's, and the enclosing markers come back as its outer marks, so that a stop of the outer job reaches it
  const command = markEnvironment(env, turn);
  assert.deepStrictEqual(
    [command[MarkVariable], command[OuterMarksVariable]],
    [turn, `${outer},${far}`],
    "the command under the lock carries the outer marks",
  );
}

/** runProgram answers soon after the program has exited, though a process it started still holds its output. */
async function checkRunProgramDoesNotWaitForSurvivors(): Promise<void> {
  const script =
    "const c=require('child_process').spawn(process.execPath,['-e','setTimeout(function(){},30000)']," +
    "{stdio:['ignore','inherit','ignore'],detached:true});console.log(c.pid);c.unref()";
  const started = Date.now();
  const ran = await runProgram(process.execPath, ["-e", script], 20000);
  const survivor = Number(ran.stdout.toString("utf8").trim());
  try {
    assert.ok(Date.now() - started < 10000, "answered long before the survivor that holds the output ended");
    assert.strictEqual(ran.status, 0);
    assert.strictEqual(ran.failure, undefined);
  } finally {
    if (Number.isInteger(survivor) && survivor > 0) {
      try {
        process.kill(survivor);
      } catch {
        // gone already
      }
    }
  }
}

/** A failed query of the processes fails the check that asked, instead of reading as "no process is left". */
function checkProcessQueryFailsLoudly(): void {
  if (process.platform === "win32") {
    assert.throws(
      () => windowsProcesses("("),
      /the process query failed/,
      "a bad pattern is an error, not an empty list",
    );
  }
}

/** Work that a stop leaves pending (a marker search on Windows, the SIGKILL that waits for its grace elsewhere). */
function startPendingStop(): void {
  if (process.platform === "win32") {
    void ProcessTable.killMarked([newMarker(1, 1)]); // finds nothing: no process carries a marker of this run
  } else {
    ProcessTable.killTree(2147483000); // no such process group; the escalation is still scheduled
  }
}

/**
 * A stop's pending work is waited for: `settled` resolves only once it is done (the grace of a SIGKILL passed, the
 * search ended), and a client that exits meanwhile exits after it, once, with the first code. With nothing pending it
 * exits at once, as before.
 */
async function checkExitWaitsForStops(): Promise<void> {
  assert.strictEqual(ProcessTable.hasPending(), false, "nothing is pending before the check");
  const realExit = process.exit;
  const codes: number[] = [];
  process.exit = ((code?: number) => {
    codes.push(code ?? 0);
  }) as typeof process.exit;
  try {
    const options = { port: 1 } as RunOptions; // the host reads nothing else before it connects
    new ProcessRunHost(options).exit(7);
    assert.deepStrictEqual(codes, [7], "nothing pending: exits at once");
    const started = Date.now();
    startPendingStop();
    assert.strictEqual(ProcessTable.hasPending(), true, "a stop has work left");
    const host = new ProcessRunHost(options);
    host.exit(9);
    host.exit(11);
    assert.deepStrictEqual(codes, [7], "pending: does not exit yet");
    await ProcessTable.settled();
    assert.strictEqual(ProcessTable.hasPending(), false, "settled: the work is done");
    if (process.platform !== "win32") {
      assert.ok(Date.now() - started >= KillGraceMs - 100, "the SIGKILL waited for its grace");
    }
    await delay(0);
    assert.deepStrictEqual(codes, [7, 9], "exits once, with the first code, after the work");
    // A stop that fails is not pending for ever: it says so, and a client that waits for it still exits
    void ProcessTable.track(Promise.reject(new Error("a probe of a failing stop")));
    assert.strictEqual(ProcessTable.hasPending(), true, "the failing stop is pending until it has failed");
    new ProcessRunHost(options).exit(13);
    await ProcessTable.settled();
    await delay(0);
    assert.strictEqual(ProcessTable.hasPending(), false, "a failed stop is no longer pending");
    assert.deepStrictEqual(codes, [7, 9, 13], "the client exits after a stop that failed");
    if (process.platform === "win32") {
      // The stop under gpu-lock.js first reads the process table, which can take long: that step is pending too, so that
      // a client does not exit before the marker search has even started
      const child = spawn(process.execPath, ["-e", "setTimeout(function(){},30000)"], {
        stdio: "ignore",
        windowsHide: true,
      });
      try {
        new ProcessRunHost(options).stop(child, true, newMarker(1, 1));
        assert.strictEqual(ProcessTable.hasPending(), true, "the stop under gpu-lock.js is pending as a whole");
        await ProcessTable.settled();
      } finally {
        child.kill();
      }
    }
  } finally {
    process.exit = realExit;
  }
}

/**
 * Several roots of one command (Unix: process groups) are all sent their SIGTERM before the marker search, and the
 * search spares every root's group: a member of one group that handles SIGTERM still runs its handler. Linux only.
 */
async function checkKillTreesKeepsGrace(): Promise<void> {
  if (process.platform === "win32" || !fs.existsSync("/proc/self/environ")) {
    process.stdout.write("self-test: no /proc here, the check of several process groups is skipped\n");
    return;
  }
  const marker = newMarker(1, 2);
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-roots-"));
  const children = [0, 1].map((i) =>
    spawn("sh", ["-c", `trap 'echo graceful > ${path.join(dir, String(i))}; exit 0' TERM; sleep 600 & wait`], {
      env: markEnvironment(process.env, marker),
      detached: true,
      stdio: "ignore",
    }),
  );
  try {
    await delay(500); // the traps are installed
    ProcessTable.killTrees(
      children.map((child) => child.pid ?? 0),
      marker,
    );
    await ProcessTable.settled();
    for (const i of [0, 1]) {
      assert.ok(
        fs.existsSync(path.join(dir, String(i))),
        `the SIGTERM handler of root ${i} ran before anything was killed`,
      );
    }
  } finally {
    children.forEach((child) => child.kill("SIGKILL"));
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

/**
 * A job queued inside another job's command carries its own marker and the outer one: a stop by the outer marker
 * reaches the inner job's processes too, and a stop by the inner one leaves the outer job's alone.
 */
async function nestedJobIsStoppedByTheOuterOne(family: Family): Promise<void> {
  const outer = newMarker(1, 10);
  const inner = newMarker(1, 11);
  const outerSleeps = [uniqueSleep(), uniqueSleep() + 20];
  const innerSleeps = [uniqueSleep() + 40, uniqueSleep() + 60];
  const outerEnv = markEnvironment(process.env, outer);
  const innerEnv = markEnvironment(outerEnv, inner);
  const own = family.launch(outerSleeps[0] as number, outerSleeps[1] as number, outerEnv);
  const nested = family.launch(innerSleeps[0] as number, innerSleeps[1] as number, innerEnv);
  const findOuter = (): number[] => family.find(outerSleeps);
  const findInner = (): number[] => family.find(innerSleeps);
  // A --gpu turn inside the outer job: the command under its lock gets the environment the real path builds (gpu-lock.js's
  // environment hands the outer marker over, the inner client marks the command with the turn's marker)
  const lockSleeps = [uniqueSleep() + 80, uniqueSleep() + 100];
  const turnMarker = newMarker(1, 12);
  const lockEnv = markEnvironment(
    gpuLockEnvironment({ command: "x", shell: "" } as RunOptions, 12, turnMarker, outerEnv),
    turnMarker,
  );
  const findLocked = (): number[] => family.find(lockSleeps);
  try {
    await untilProcesses("the outer job's sleeps run", findOuter, 2);
    await untilProcesses("the inner job's sleeps run", findInner, 2);
    await ProcessTable.killMarked([inner]);
    await untilProcesses("the inner job's sleeps are stopped by its own marker", findInner, 0);
    await delay(500);
    assert.strictEqual(findOuter().length, 2, "a stop of the inner job leaves the outer job's processes");
    // Start the inner ones again: the outer stop must reach them
    const again = family.launch(innerSleeps[0] as number, innerSleeps[1] as number, innerEnv);
    let locked: ChildProcess | undefined;
    try {
      await untilProcesses("the inner job's sleeps run again", findInner, 2);
      locked = family.launch(lockSleeps[0] as number, lockSleeps[1] as number, lockEnv);
      await untilProcesses("the sleeps under the turn's lock run", findLocked, 2);
      await ProcessTable.killMarked([outer]);
      await untilProcesses(
        "the outer marker stops the outer job's, the inner job's and the lock's processes",
        () => [...findOuter(), ...findInner(), ...findLocked()],
        0,
      );
    } finally {
      again.kill();
      locked?.kill();
    }
  } finally {
    family.kill([...findOuter(), ...findInner(), ...findLocked()]);
    own.kill();
    nested.kill();
  }
}

/**
 * Two jobs whose commands are processes of the family (msys on Windows, Linux processes elsewhere): the cancel of one
 * stops its sleep and leaves the other job's sleep running, also after the grace of a SIGKILL has passed.
 */
async function cancelSparesOtherJob(fixture: QueueFixture, port: number, family: Family): Promise<void> {
  const keep = uniqueSleep();
  const stop = keep + 2;
  const kept = await startRun(fixture, port, family.shell, `sleep ${keep}`);
  const stopped = await startRun(fixture, port, family.shell, `sleep ${stop}`);
  const both = (): number[] => family.find([keep, stop]);
  try {
    await untilProcesses("both sleeps run", both, 2);
    cancelJob(fixture, port, stopped.jobId);
    assert.strictEqual(await stopped.ended, CancelledExitCode, "the cancelled job ends as cancelled");
    await untilProcesses("the cancelled job's sleep is gone", () => family.find([stop]), 0);
    await delay(KillGraceMs + 500); // past the grace: a stray SIGKILL would have come by now
    assert.strictEqual(family.find([keep]).length, 1, "the other job's sleep still runs");
    cancelJob(fixture, port, kept.jobId);
    assert.strictEqual(await kept.ended, CancelledExitCode);
    await untilProcesses("the other sleep is gone after its own cancel", () => family.find([keep]), 0);
  } finally {
    family.kill(both());
  }
}

/**
 * A client that is killed alone leaves its command running (the job becomes an orphan the scheduler watches). Either the
 * scheduler's cancel reaches the orphan first and stops what the command started by the marker the client reported
 * (also when the scheduler was restarted meanwhile, so that the marker came from the state file), or its observer ends
 * the orphan first because its process table shows no process of the command (msys forks hide them) and then searches
 * for the same marker. Which of the two comes first is a matter of seconds, so the check is the same for both: no
 * process of the command is left and its slot came back. Each path is also checked alone, without any race, by
 * lostCommandIsSwept (the observer) and by the cancel rows above (the cancel of a job whose client lives).
 */
async function cancelOrphan(fixture: QueueFixture, port: number, family: Family, restart: boolean): Promise<void> {
  const first = uniqueSleep();
  const second = first + 2;
  const { jobId, ended, client } = await startRun(fixture, port, family.shell, family.twoSleeps(first, second));
  const find = (): number[] => family.find([first, second]);
  try {
    await untilProcesses("the sleeps of the orphan's command run", find, 2);
    client.kill("SIGKILL"); // the client only
    await ended;
    await fixture.waitFor(port, "the job of the killed client is seen as an orphan", (s) =>
      s.running.find((j) => j.id === jobId && j.orphan),
    );
    if (restart) {
      // The record comes back from the state file with the marker the client reported
      await stopAndWait(port);
      await fixture.startScheduler(port, 2);
      await fixture.waitFor(
        port,
        "the job comes back from the state file",
        (s) => s.running.find((j) => j.id === jobId) ?? (s.running.length === 0 ? "gone" : undefined),
      );
    }
    // Over the connection, not through a new node process: the race is a matter of seconds
    await request(port, { type: "cancel", id: jobId });
    await untilProcesses("no process of the orphan's command is left", find, 0);
    assert.strictEqual(await fixture.usedWithin(port, 0), 0, "its slot came back");
  } finally {
    family.kill(find());
  }
}

/**
 * The observer's path, forced: a job whose recorded command pid is that of a process that has exited (so the process
 * table shows nothing of the command) while processes that carry its marker run on, as msys forks do. With the client
 * gone the job ends as lost, and the scheduler searches for the marker it recorded: those processes are stopped. With
 * the client alive (as right after a scheduler restart, before it adopts the command again) the scheduler only frees the
 * slots and does not search: the marked processes keep running (the check stops them itself).
 */
async function lostCommandIsSwept(
  fixture: QueueFixture,
  port: number,
  family: Family,
  clientAlive: boolean,
): Promise<void> {
  const first = uniqueSleep();
  const second = first + 2;
  const marker = newMarker(port, 99);
  const survivors = fixture.track(family.launch(first, second, markEnvironment(process.env, marker)));
  const find = (): number[] => family.find([first, second]);
  try {
    await untilProcesses("the marked processes run", find, 2);
    const raw = await fixture.rawClient(port);
    raw.send(registration(`lost sweep ${first}`, 1, clientAlive ? process.pid : deadPid()));
    assert.ok((await raw.until("granted")) !== null, "the raw job is granted");
    raw.send({ type: "started", commandPid: deadPid(), spawnedAt: Date.now(), mark: marker });
    await delay(200); // the scheduler reads "started" before the close
    raw.socket.destroy();
    if (clientAlive) {
      assert.strictEqual(await fixture.usedWithin(port, 0), 0, "the slots of the command came back");
      await delay(OrphanPollMs + 1500); // past the observations that freed them, and one more
      assert.strictEqual(find().length, 2, "a freed slot does not stop the command's background processes");
    } else {
      await untilProcesses("the processes of the lost command are stopped", find, 0);
      assert.strictEqual(await fixture.usedWithin(port, 0), 0, "the slots of the lost command came back");
    }
  } finally {
    family.kill(find());
    survivors.kill();
  }
}

/** Processes the checks can start and look for by their sleep length: msys on Windows, Linux processes on Linux. */
interface Family {
  shell: string;
  /** A command that starts two sleeps of these lengths and waits for one of them. */
  twoSleeps: (first: number, second: number) => string;
  /** Starts the same two sleeps directly, with this environment (a marker in it), as a process of its own. */
  launch: (first: number, second: number, env: NodeJS.ProcessEnv) => ChildProcess;
  find: (seconds: readonly number[]) => number[];
  kill: (pids: readonly number[]) => void;
}

const killWindows = (pids: readonly number[]): void => {
  pids.forEach((pid) => spawnSync("taskkill", ["/PID", String(pid), "/F"], { stdio: "ignore", windowsHide: true }));
};

const killLinux = (pids: readonly number[]): void => {
  for (const pid of pids) {
    try {
      process.kill(pid, "SIGKILL");
    } catch {
      continue; // gone already
    }
  }
};

const msysFind = (seconds: readonly number[]): number[] => windowsProcesses(`sleep(\\.exe")? (${seconds.join("|")})$`);

function windowsScenarios(): Scenario[] {
  const scenarios: Scenario[] = [];
  if (gitBashPath() !== "bash") {
    const a = uniqueSleep();
    const b = a + 1;
    scenarios.push({
      name: "Git Bash children",
      command: `bash -c 'sleep ${a} & sleep ${b}'`,
      shell: "bash",
      seconds: [a, b],
      find: (seconds) => windowsProcesses(`sleep(\\.exe")? (${seconds.join("|")})$`),
      kill: killWindows,
    });
  } else {
    process.stdout.write("self-test: no Git Bash here, the msys cancel check is skipped\n");
  }
  const wsl = spawnSync("wsl.exe", ["-e", "true"], { windowsHide: true, timeout: 120000 });
  if (wsl.error === undefined && wsl.status === 0) {
    const killWsl = (pids: readonly number[]): void => {
      if (pids.length > 0) {
        spawnSync("wsl.exe", ["-u", "root", "-e", "kill", "-9", ...pids.map(String)], { windowsHide: true });
      }
    };
    const a = uniqueSleep();
    const b = a + 1;
    scenarios.push({
      name: "WSL processes that ignore SIGHUP",
      command: `wsl -e bash -lc 'nohup sleep ${a} >/dev/null 2>&1 & sleep ${b}'`,
      shell: "bash",
      seconds: [a, b],
      find: wslProcesses,
      kill: killWsl,
    });
    // The search runs as root: a process of another user of the distribution (here root, the default user is not) would
    // otherwise be unreadable and unsignalable to it
    const c = uniqueSleep() + 20;
    const d = c + 1;
    scenarios.push({
      name: "WSL processes of another user",
      command: `wsl -u root -e bash -lc 'nohup sleep ${c} >/dev/null 2>&1 & sleep ${d}'`,
      shell: "bash",
      seconds: [c, d],
      find: wslProcesses,
      kill: killWsl,
    });
  } else {
    process.stdout.write("self-test: no working WSL here, the WSL cancel check is skipped\n");
  }
  return scenarios;
}

function linuxScenarios(): Scenario[] {
  if (!fs.existsSync("/proc/self/environ")) {
    process.stdout.write("self-test: no /proc here, the Linux cancel checks are skipped\n");
    return [];
  }
  if (spawnSync("setsid", ["--version"], { stdio: "ignore" }).error !== undefined) {
    process.stdout.write("self-test: no setsid here, the Linux cancel checks are skipped\n");
    return [];
  }
  const a = uniqueSleep();
  const [b, c, d, e] = [a + 2, a + 4, a + 6, a + 8];
  const graceful = path.join(os.tmpdir(), `job-queue-grace-${a}`);
  return [
    {
      name: "a command that ignores SIGTERM",
      command: `trap '' TERM; sleep ${a}`,
      shell: "sh",
      seconds: [a],
      find: linuxProcesses,
      kill: killLinux,
    },
    {
      name: "a setsid grandchild",
      command: `setsid sleep ${b} & sleep ${c}`,
      shell: "sh",
      seconds: [b, c],
      find: linuxProcesses,
      kill: killLinux,
    },
    {
      // Without the marker only the SIGKILL of the process group after the grace can stop it; the shell that started it
      // ends at the SIGTERM, so a client that exited before that SIGKILL would leave it
      name: "a child that drops the marker and ignores SIGTERM",
      command: `env -u ${MarkVariable} sh -c 'trap "" TERM; sleep ${d}'`,
      shell: "sh",
      seconds: [d],
      find: linuxProcesses,
      kill: killLinux,
    },
    {
      // A member of the group that handles SIGTERM is left to run its handler (no SIGKILL before the grace); it exits
      // with 143, as a process that SIGTERM ended does, so that the command ends as stopped and not as a success
      name: "a group member that handles SIGTERM",
      command: `trap 'echo graceful > ${graceful}; exit 143' TERM; sleep ${e} & wait`,
      shell: "sh",
      seconds: [e],
      find: linuxProcesses,
      kill: killLinux,
      verify: () => assert.ok(fs.existsSync(graceful), "the SIGTERM handler ran before anything was killed"),
      cleanup: () => fs.rmSync(graceful, { force: true }),
    },
  ];
}

export async function checkCancelLeavesNothing(fixture: QueueFixture, port: number): Promise<void> {
  const { startScheduler, ports } = fixture;
  checkFindMarkedProcesses();
  checkMarkerEnvironment();
  checkGpuLockEnvironment();
  checkProcessQueryFailsLoudly();
  await checkRunProgramDoesNotWaitForSurvivors();
  await checkExitWaitsForStops();
  await checkKillTreesKeepsGrace();
  ports.push(port);
  await startScheduler(port, 2);
  await delay(StartupGraceMs);
  const scenarios =
    process.platform === "win32" ? windowsScenarios() : process.platform === "linux" ? linuxScenarios() : [];
  for (const scenario of scenarios) {
    await cancelLeavesNothing(fixture, port, scenario);
  }
  // Two jobs of one kind of process: the marker of one never reaches the other
  const family: Family | null =
    process.platform === "win32" && gitBashPath() !== "bash"
      ? {
          shell: "bash",
          twoSleeps: (a, b) => `bash -c 'sleep ${a} & sleep ${b}'`,
          launch: (a, b, env) =>
            spawn(gitBashPath(), ["-c", `sleep ${a} & sleep ${b}`], { env, stdio: "ignore", windowsHide: true }),
          find: msysFind,
          kill: killWindows,
        }
      : process.platform === "linux"
        ? {
            shell: "sh",
            twoSleeps: (a, b) => `sleep ${a} & sleep ${b}`,
            launch: (a, b, env) =>
              spawn("sh", ["-c", `sleep ${a} & sleep ${b}`], { env, stdio: "ignore", detached: true }),
            find: linuxProcesses,
            kill: killLinux,
          }
        : null;
  if (family !== null) {
    await cancelSparesOtherJob(fixture, port, family);
    await nestedJobIsStoppedByTheOuterOne(family);
    await cancelOrphan(fixture, port, family, false);
    await cancelOrphan(fixture, port, family, true);
    await lostCommandIsSwept(fixture, port, family, false);
    await lostCommandIsSwept(fixture, port, family, true);
  } else {
    process.stdout.write(
      "self-test: no msys or Linux processes here, the check that a cancel spares another job is skipped\n",
    );
  }
}
