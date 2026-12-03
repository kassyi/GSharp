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
  InGpuLockVariable,
  KillGraceMs,
  MarkVariable,
  StartupGraceMs,
  TurnVariable,
} from "./constants.ts";
import { commandMarker, findMarkedProcesses, markEnvironment, markerEntry, markerJobId } from "./command-marker.ts";
import { gitBashPath } from "./git-bash.ts";
import { delay, getSelfTestWaitMs, withActiveWait, type QueueFixture } from "./self-test-support.ts";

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
  } finally {
    scenario.kill(find());
  }
}

/** The marker file reader: a whole entry only, the process group read from stat, this process left out. */
function checkFindMarkedProcesses(): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-proc-"));
  try {
    const addProcess = (pid: number, pgid: number, marker: string | null, comm = "tool"): void => {
      fs.mkdirSync(path.join(root, String(pid)));
      const entries = ["PATH=/bin", ...(marker === null ? [] : [markerEntry(marker)]), "HOME=/home/x"];
      fs.writeFileSync(path.join(root, String(pid), "environ"), `${entries.join("\0")}\0`);
      // The command name may hold spaces and parentheses
      fs.writeFileSync(path.join(root, String(pid), "stat"), `${pid} (${comm}) S 1 ${pgid} ${pgid} 0 -1 0\n`);
    };
    addProcess(101, 100, "5:1");
    addProcess(102, 7, "5:1", "a (b) c");
    addProcess(103, 100, "5:11"); // another job whose id starts like this one
    addProcess(104, 100, "55:1"); // another scheduler
    addProcess(105, 100, null);
    fs.writeFileSync(path.join(root, "not-a-process"), "x");
    const found = findMarkedProcesses("5:1", root);
    assert.deepStrictEqual(
      found.map((f) => [f.pid, f.pgid]),
      [
        [101, 100],
        [102, 7],
      ],
      "the exact entry only (not 5:11, not 55:1), with the process group of a name that holds parentheses",
    );
    assert.deepStrictEqual(findMarkedProcesses("5:1", path.join(root, "missing")), [], "no /proc: nothing found");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

/** The marker of a command and its environment. */
function checkMarkerEnvironment(): void {
  assert.strictEqual(commandMarker(47117, 12), "47117:12");
  assert.strictEqual(markerEntry("47117:12"), `${MarkVariable}=47117:12`);
  assert.strictEqual(markerJobId(12, {}), 12, "a job's own id");
  assert.strictEqual(markerJobId(12, { [InGpuLockVariable]: "1", [TurnVariable]: "9" }), 9, "a holder");
  assert.strictEqual(markerJobId(12, { [InGpuLockVariable]: "1" }), 12, "a holder without a turn");
  const marked = markEnvironment({ A: "1", WSLENV: "X/p:Y" }, "47117:12");
  assert.strictEqual(marked[MarkVariable], "47117:12");
  if (process.platform === "win32") {
    assert.strictEqual(marked.WSLENV, `X/p:Y:${MarkVariable}`, "WSLENV keeps its entries and gains the marker");
    assert.strictEqual(markEnvironment(marked, "47117:13").WSLENV, `X/p:Y:${MarkVariable}`, "no duplicate entry");
    assert.strictEqual(markEnvironment({}, "47117:12").WSLENV, MarkVariable, "WSLENV that was not set");
  } else {
    assert.strictEqual(marked.WSLENV, "X/p:Y", "WSLENV is a Windows variable: untouched elsewhere");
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
 * A client that is killed alone leaves its command running (the job becomes an orphan the scheduler watches); the
 * scheduler's cancel then stops what the command started, by the marker too.
 */
async function cancelOrphan(fixture: QueueFixture, port: number, family: Family): Promise<void> {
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
    cancelJob(fixture, port, jobId);
    await untilProcesses("no process of the orphan's command is left", find, 0);
    assert.strictEqual(await fixture.usedWithin(port, 0), 0, "its slot came back");
  } finally {
    family.kill(find());
  }
}

/** Processes the checks can start and look for by their sleep length: msys on Windows, Linux processes on Linux. */
interface Family {
  shell: string;
  /** A command that starts two sleeps of these lengths and waits for one of them. */
  twoSleeps: (first: number, second: number) => string;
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
    const a = uniqueSleep();
    const b = a + 1;
    scenarios.push({
      name: "WSL processes that ignore SIGHUP",
      command: `wsl -e bash -lc 'nohup sleep ${a} >/dev/null 2>&1 & sleep ${b}'`,
      shell: "bash",
      seconds: [a, b],
      find: wslProcesses,
      kill: (pids) => {
        if (pids.length > 0) {
          spawnSync("wsl.exe", ["-e", "kill", "-9", ...pids.map(String)], { windowsHide: true });
        }
      },
    });
  } else {
    process.stdout.write("self-test: no working WSL here, the WSL cancel check is skipped\n");
  }
  return scenarios;
}

function linuxScenarios(): Scenario[] {
  if (spawnSync("setsid", ["--version"], { stdio: "ignore" }).error !== undefined) {
    process.stdout.write("self-test: no setsid here, the Linux cancel checks are skipped\n");
    return [];
  }
  const a = uniqueSleep();
  const b = a + 2;
  const c = a + 4;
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
  ];
}

export async function checkCancelLeavesNothing(fixture: QueueFixture, port: number): Promise<void> {
  const { startScheduler, ports } = fixture;
  checkFindMarkedProcesses();
  checkMarkerEnvironment();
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
      ? { shell: "bash", twoSleeps: (a, b) => `bash -c 'sleep ${a} & sleep ${b}'`, find: msysFind, kill: killWindows }
      : process.platform === "linux"
        ? { shell: "sh", twoSleeps: (a, b) => `sleep ${a} & sleep ${b}`, find: linuxProcesses, kill: killLinux }
        : null;
  if (family !== null) {
    await cancelSparesOtherJob(fixture, port, family);
    await cancelOrphan(fixture, port, family);
  } else {
    process.stdout.write(
      "self-test: no msys or Linux processes here, the check that a cancel spares another job is skipped\n",
    );
  }
}
