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
  StartupGraceMs,
  TurnMarkVariable,
} from "./constants.ts";
import {
  findMarkedProcesses,
  isMarker,
  markEnvironment,
  markerEntry,
  newMarker,
  unmarkedEnvironment,
} from "./command-marker.ts";
import { ProcessRunHost } from "./client-run-host.ts";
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

/** Windows: the ids of the processes whose command line matches the regular expression. */
function windowsProcesses(pattern: string): number[] {
  const query =
    `Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match '${pattern}' } | ` +
    "ForEach-Object { $_.ProcessId }";
  const found = spawnSync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", query], {
    encoding: "utf8",
    windowsHide: true,
  });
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

/** WSL: the ids (inside Linux) of the processes that run `sleep <seconds>`. */
function wslProcesses(seconds: readonly number[]): number[] {
  const script = `ps -eo pid=,args= | grep -E '^ *[0-9]+ sleep (${seconds.join("|")})$'`;
  const found = spawnSync("wsl.exe", ["-e", "sh", "-c", script], { encoding: "utf8", windowsHide: true });
  return found.stdout
    .split(/\r?\n/)
    .map((line) => Number(line.trim().split(" ")[0]))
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
  const client = fixture.track(
    spawn(
      process.execPath,
      [EntryScript, "run", "--port", String(port), "--slots", "2", "--shell", shell, "--", command],
      // No pipes: a survivor that held one would keep the client's "close" from coming
      { stdio: "ignore", windowsHide: true, env: fixture.env },
    ),
  );
  const ended = new Promise<number | null>((resolve) => client.on("exit", resolve));
  return { jobId: (await fixture.jobWith(port, command)).id, ended, client };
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
 * The marker file reader on a made-up /proc: a whole entry only, the process group read from stat, this process left
 * out, and the build servers that jobs share left alone (a compiler server, an MSBuild node kept for reuse; an MSBuild
 * node that is not kept is the job's own).
 */
function checkFindMarkedProcesses(): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-proc-"));
  try {
    const addProcess = (pid: number, pgid: number, marker: string | null, comm = "tool", args = ["tool"]): void => {
      fs.mkdirSync(path.join(root, String(pid)));
      const entries = ["PATH=/bin", ...(marker === null ? [] : [markerEntry(marker)]), "HOME=/home/x"];
      fs.writeFileSync(path.join(root, String(pid), "environ"), `${entries.join("\0")}\0`);
      fs.writeFileSync(path.join(root, String(pid), "cmdline"), `${args.join("\0")}\0`);
      // The command name may hold spaces and parentheses
      fs.writeFileSync(path.join(root, String(pid), "stat"), `${pid} (${comm}) S 1 ${pgid} ${pgid} 0 -1 0\n`);
    };
    const a = "5:1:aaaaaaaaaaaa";
    const b = "5:1:bbbbbbbbbbbb"; // the same job id, another run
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
    fs.writeFileSync(path.join(root, "not-a-process"), "x");
    assert.deepStrictEqual(
      findMarkedProcesses([a], root).map((f) => [f.pid, f.pgid]),
      [
        [101, 100],
        [102, 7],
        [110, 100],
      ],
      "the exact entry only (not 5:11, not 55:1, not another run), the group of a name that holds parentheses, " +
        "and not the shared build servers",
    );
    assert.deepStrictEqual(
      findMarkedProcesses([a, b], root).map((f) => f.pid),
      [101, 102, 106, 110],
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
  if (process.platform === "win32") {
    assert.strictEqual(marked.WSLENV, `X/p:Y:${MarkVariable}`, "WSLENV keeps its entries and gains the marker");
    assert.strictEqual(markEnvironment(marked, marker).WSLENV, `X/p:Y:${MarkVariable}`, "no duplicate entry");
    assert.strictEqual(markEnvironment({}, marker).WSLENV, MarkVariable, "WSLENV that was not set");
  } else {
    assert.strictEqual(marked.WSLENV, "X/p:Y", "WSLENV is a Windows variable: untouched elsewhere");
  }
  // A scheduler started from inside a job gets this environment: neither marker of the job may reach it
  const unmarked = unmarkedEnvironment({ ...marked, [TurnMarkVariable]: marker });
  assert.strictEqual(unmarked[MarkVariable], undefined, "the command marker is removed");
  assert.strictEqual(unmarked[TurnMarkVariable], undefined, "the turn marker is removed");
  assert.strictEqual(unmarked.A, "1", "other variables stay");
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
 * table shows nothing of the command) while processes that carry its marker run on, as msys forks do. The scheduler
 * frees the job's slots and searches for the marker it recorded, so those processes are stopped. `clientAlive` picks the
 * branch: the client is gone (the job ends as lost) or alive (the job waits for its report, as provisionally lost).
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
    await untilProcesses("the processes of the lost command are stopped", find, 0);
    assert.strictEqual(await fixture.usedWithin(port, 0), 0, "the slots of the lost command came back");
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
  await checkExitWaitsForStops();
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
