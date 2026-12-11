// The fixture of the job queue self-test (QueueFixture): a private state directory and environment, test schedulers
// on private ports, clients, polling of the schedulers' status, and the commands the checks run; and raw
// registrations for the protocol checks.

import * as assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { spawn, spawnSync, type ChildProcess } from "node:child_process";
import {
  CpusVariable,
  EntryScript,
  GpuLockHeldVariable,
  InGpuLockVariable,
  JobVariable,
  ProtocolVersion,
  ShellVariable,
  StateDirectoryVariable,
  DigestVariable,
  MemoryHeadroomVariable,
  MemoryWatchVariable,
  TurnVariable,
} from "./constants.ts";
import { connect, request } from "./client-connect.ts";
import { errorCode } from "./history.ts";
import { formatJobId } from "./job-id.ts";
import { onMessages, type Incoming, type StatusJob, type StatusReply } from "./protocol.ts";
import { removeReadOnlyTree } from "./remote/artifact-collector.ts";
import { ProcessTable } from "./system.ts";

export const delay = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * How long a check waits for a state it expects (a positive wait) before it fails. A positive wait returns as soon as
 * the state holds, so the limit only passes when the state never comes; it is long so that a busy machine (every core
 * taken, a CI runner) does not fail a check that is only slow. A wait that checks that something does not happen keeps
 * its own short window.
 */
export const DefaultSelfTestWaitMs = 60_000;

/** Overrides DefaultSelfTestWaitMs (a positive integer of milliseconds), for a slow machine or to see a wait fail. */
export const SelfTestWaitEnvVar = "GSHARP_JOB_QUEUE_SELFTEST_WAIT_MS";

/** How long the whole self-test may take; past it the self-test fails, naming the check and the wait it was in. */
export const SelfTestOverallTimeoutMs = 45 * 60 * 1000;

/** The largest limit setTimeout takes (2^31 - 1 ms): a longer delay fires at once, so a larger value is refused. */
export const MaxSelfTestWaitMs = 2147483647;

/** The value of GSHARP_JOB_QUEUE_SELFTEST_WAIT_MS: unset is the default; anything but a positive integer is an error. */
export function parseSelfTestWaitMs(raw: string | undefined): number {
  if (raw === undefined) {
    return DefaultSelfTestWaitMs;
  }
  const value = Number(raw);
  if (!/^[1-9]\d*$/.test(raw) || !Number.isSafeInteger(value) || value > MaxSelfTestWaitMs) {
    throw new Error(
      `${SelfTestWaitEnvVar} must be a positive integer of at most ${MaxSelfTestWaitMs} milliseconds, not ${JSON.stringify(raw)}`,
    );
  }
  return value;
}

let selfTestWaitMs = DefaultSelfTestWaitMs;

/** The limit of every positive wait of the self-test (DefaultSelfTestWaitMs unless the variable set another). */
export function getSelfTestWaitMs(): number {
  return selfTestWaitMs;
}

/** Sets the limit of the positive waits; the self-test sets it from its variable before any check runs. */
export function setSelfTestWaitMs(ms: number): void {
  selfTestWaitMs = ms;
}

/** The positive waits in progress, so that a self-test that runs out of time can say what it waited for. */
const activeWaits: { what: string; since: number }[] = [];

/** Runs `wait` as an active wait named `what` (currentSelfTestWait names it until it settles). */
export async function withActiveWait<T>(what: string, wait: () => Promise<T>): Promise<T> {
  const entry = { what, since: Date.now() };
  activeWaits.push(entry);
  try {
    return await wait();
  } finally {
    activeWaits.splice(activeWaits.indexOf(entry), 1);
  }
}

/** The positive waits in progress and how long each has waited, or null when none is. */
export function currentSelfTestWait(): string | null {
  if (activeWaits.length === 0) {
    return null;
  }
  const now = Date.now();
  return activeWaits.map((entry) => `${entry.what} (for ${now - entry.since} ms)`).join("; ");
}

/**
 * Runs `body` and fails once `timeoutMs` has passed without it settling, with what `where` says (the check that runs)
 * and the positive waits in progress. `onTimeout` runs first (stopping what the self-test started); the timer is
 * cleared however the body ends, so that it never keeps the process alive.
 */
export async function runWithOverallTimeout<T>(
  body: () => Promise<T>,
  where: () => string,
  timeoutMs = SelfTestOverallTimeoutMs,
  onTimeout: () => Promise<void> = async () => {},
): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const limit = new Promise<never>((_resolve, reject) => {
    timer = setTimeout(() => {
      const message =
        `the self-test did not finish within ${timeoutMs} ms: it was in ${where()}, ` +
        `waiting for ${currentSelfTestWait() ?? "nothing (no positive wait in progress)"}`;
      void onTimeout()
        .catch(() => undefined)
        .then(() => reject(new Error(message)));
    }, timeoutMs);
  });
  try {
    return await Promise.race([body(), limit]);
  } finally {
    clearTimeout(timer);
  }
}

/** A short summary of a status reply, for the message of a wait that ran out. */
function statusSummary(status: StatusReply): string {
  const ids = (jobs: StatusJob[]): string => jobs.map((j) => formatJobId(j.id)).join(", ");
  return (
    `used=${status.used}, running=[${ids(status.running)}], waiting=[${ids(status.waiting)}], ` +
    `paused=${String(status.paused ?? false)}`
  );
}

// The test schedulers listen on fixed ports (a stopped one is started again on its port, and a client starts the next
// one there), taken from below the ports an operating system gives to outgoing connections: 32768 and up on Linux,
// 49152 and up on Windows and macOS. Every status request of the test is such a connection, and on Linux a port one
// of them has as its local port, or had within the last minute, cannot be listened on (EADDRINUSE): a scheduler
// started there exits at once.
const FirstTestPort = 20000;
const LastTestPort = 32000;

/** How many ports a self-test run uses, from its first one. */
const TestPortSpan = 24;

/** The first port of a self-test run; the run uses this one and the ports after it, `TestPortSpan` in all. */
export function firstTestPort(): number {
  return FirstTestPort + Math.floor(Math.random() * (LastTestPort - TestPortSpan - FirstTestPort));
}

/**
 * Stops a process the test started, with what it started: Windows ends the tree; on Unix a client stops its command's
 * process group on SIGTERM (the test does not start its children as group leaders, so a group kill would miss them).
 */
export function stopChild(child: ChildProcess): void {
  if (process.platform === "win32") {
    ProcessTable.killTree(child.pid);
  } else {
    child.kill("SIGTERM");
  }
}

/**
 * Removes a test directory. A scheduler that has not exited yet can still hold it open on Windows: retry, and only warn
 * when it stays, so that a cleanup failure never hides the failure of the test itself.
 */
export function removeDirectory(directory: string): void {
  for (let attempt = 0; ; attempt++) {
    try {
      removeReadOnlyTree(directory);
      return;
    } catch (error) {
      const code = errorCode(error);
      if (attempt < 10 && (code === "EBUSY" || code === "EPERM" || code === "ENOTEMPTY")) {
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 200);
        continue;
      }
      process.stderr.write(
        `could not remove ${directory}: ${error instanceof Error ? error.message : String(error)}\n`,
      );
      return;
    }
  }
}

/** A child process with a promise of its exit code, and for a `run` client what it printed to stderr so far. */
export type Client = ChildProcess & { done: Promise<number | null>; said?: () => string };

/**
 * The exit codes of `clients`, and what each printed (for the message of a check that compares the codes: a client
 * that ends otherwise than expected then says why).
 */
export async function exitsOf(
  clients: Client[],
  limitMs = getSelfTestWaitMs(),
): Promise<{ codes: (number | null | "no exit")[]; said: string }> {
  // A client that does not end within the limit counts as "no exit", so that the check fails instead of hanging
  // The timer keeps the process alive until the client ends or the limit passes, and is cleared then
  const codes = await withActiveWait(`${clients.length} clients exit`, () =>
    Promise.all(
      clients.map(async (client) => {
        let timer: ReturnType<typeof setTimeout> | undefined;
        const limit = new Promise<"no exit">((resolve) => (timer = setTimeout(() => resolve("no exit"), limitMs)));
        try {
          return await Promise.race([client.done, limit]);
        } finally {
          clearTimeout(timer);
        }
      }),
    ),
  );
  const said = clients
    .map((client, i) => `client ${i} (exit ${String(codes[i])}): ${client.said?.() ?? ""}`)
    .join("\n");
  return { codes, said };
}

/** The pid of the scheduler on `port` from its status, or 0 when it gave none. */
export async function schedulerPid(port: number): Promise<number> {
  const status = await request(port, { type: "status" }).catch(() => null);
  return status !== null && status.type === "status" && typeof status.pid === "number" ? status.pid : 0;
}

/**
 * Waits until the scheduler that ran on `port` as `pid` has exited (with no pid: until nothing listens on the port).
 * A stopped scheduler closes its port at once but exits only once its clients have closed their side, or after a
 * second; the next one is then started over the state file it wrote last.
 */
export function untilStopped(port: number, pid: number, ms = getSelfTestWaitMs()): Promise<void> {
  const what = `the scheduler on port ${port} has stopped`;
  return withActiveWait(what, async () => {
    const deadline = Date.now() + ms;
    for (;;) {
      let state: string;
      if (pid > 0) {
        if (!ProcessTable.isAlive(pid)) {
          return;
        }
        state = `its process ${pid} still runs`;
      } else {
        const probe = await connect(port).catch(() => null);
        if (probe === null) {
          return;
        }
        probe.destroy();
        state = "a scheduler still listens";
      }
      assert.ok(Date.now() < deadline, `within ${ms} ms: ${what} (last state: ${state})`);
      await delay(50);
    }
  });
}

/** Stops the scheduler on `port` and waits until it has exited (untilStopped). */
export async function stopAndWait(port: number): Promise<void> {
  const pid = await schedulerPid(port);
  await request(port, { type: "stop" }).catch(() => null);
  await untilStopped(port, pid);
}

/** The pid of a process that has exited: a client or a command that is gone. */
export function deadPid(): number {
  const pid = Number(spawnSync(process.execPath, ["-e", "process.stdout.write(String(process.pid))"]).stdout);
  assert.ok(pid > 0 && !ProcessTable.isAlive(pid), "a pid of a process that has exited");
  return pid;
}

/** A request message as a client sends it, for the raw protocol checks. */
export function registration(command: string, weight: number, pid: number) {
  return {
    type: "request" as const,
    weight,
    gpu: false,
    pid,
    commandPid: 0,
    spawnedAt: 0,
    cwd: "",
    command,
    queuedAt: Date.now(),
    id: 0,
    pin: null,
    before: null,
    after: null,
    keepIfFailed: false,
    gpuTurn: false,
  };
}

/** A raw protocol connection for the checks: what it received, and a wait for a message of a type. */
export interface RawClient {
  readonly socket: net.Socket;
  /** Every message received so far, in order. */
  readonly messages: Incoming[];
  /** Resolves once the socket has closed. */
  readonly closed: Promise<void>;
  /** Sends one message, with protocol version 3 unless another is given. */
  send(message: Record<string, unknown>, version?: number): void;
  /**
   * Resolves to the first message of this type, or null once the socket closed or `ms` passed without one. Without
   * `ms` it is a positive wait (getSelfTestWaitMs): when it runs out, it says on stderr what it waited for and what the
   * connection received, before the check that expected the message fails. A check that a message does not come
   * passes its own short `ms`.
   */
  until(type: string, ms?: number): Promise<Incoming | null>;
  /** The same for the first message of any of these types (an answer that is either a result or an error). */
  untilAny(types: readonly string[], ms?: number): Promise<Incoming | null>;
  close(): void;
}

/** Connects a raw protocol client to a scheduler. */
export function connectRaw(port: number): Promise<RawClient> {
  return new Promise((resolve, reject) => {
    const socket = net.connect(port, "127.0.0.1");
    // Named: a bare "connect ECONNREFUSED" does not say that the scheduler of a check is gone
    const refused = (error: Error): void =>
      reject(new Error(`no connection to the test scheduler on port ${port}: ${error.message}`, { cause: error }));
    const messages: Incoming[] = [];
    const wakers: (() => void)[] = [];
    const wake = (): void => wakers.splice(0).forEach((w) => w());
    const closed = new Promise<void>((done) => socket.on("close", () => done()));
    void closed.then(wake);
    onMessages(socket, (message) => {
      messages.push(message);
      wake();
    });
    const untilAny = async (types: readonly string[], ms?: number): Promise<Incoming | null> => {
      const limit = ms ?? getSelfTestWaitMs();
      const what = `a ${types.map((t) => JSON.stringify(t)).join(" or ")} message from port ${port}`;
      const wait = async (): Promise<Incoming | null> => {
        const deadline = Date.now() + limit;
        for (;;) {
          const found = messages.find((m) => typeof m.type === "string" && types.includes(m.type));
          if (found !== undefined) {
            return found;
          }
          if (socket.destroyed) {
            return null;
          }
          if (Date.now() > deadline) {
            if (ms === undefined) {
              const received = messages.map((m) => m.type).join(", ");
              process.stderr.write(`within ${limit} ms: ${what} (last state: received [${received}])\n`);
            }
            return null;
          }
          await new Promise<void>((woken) => {
            wakers.push(woken);
            setTimeout(woken, 100);
          });
        }
      };
      // Only a positive wait is named: a short negative one is meant to run out
      return ms === undefined ? withActiveWait(what, wait) : wait();
    };
    socket.once("error", refused);
    socket.once("connect", () => {
      socket.removeListener("error", refused);
      socket.on("error", () => socket.destroy());
      resolve({
        socket,
        messages,
        closed,
        send: (message, version = ProtocolVersion) => {
          socket.write(`${JSON.stringify({ version, ...message })}
`);
        },
        until: (type, ms) => untilAny([type], ms),
        untilAny,
        close: () => socket.destroy(),
      });
    });
  });
}

/**
 * What the self-test runs against: a private state directory and environment, the schedulers and clients it started
 * (stopped by cleanup), and the helpers that start a scheduler, ask its status and wait for a state. The helpers are
 * bound, so that a part can take the ones it uses out of the fixture.
 */
export class QueueFixture {
  readonly dir: string;
  readonly env: NodeJS.ProcessEnv;
  readonly children: ChildProcess[] = [];
  readonly servers: ChildProcess[] = [];
  readonly ports: number[] = [];
  /** The check that runs now; the self-test names it when it fails. */
  part = "the start of the end-to-end checks";
  /** The log of the scheduler started last. */
  private lastLog = "";

  constructor() {
    this.dir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-self-test-"));
    const env: NodeJS.ProcessEnv = { ...process.env };
    delete env[JobVariable];
    delete env[InGpuLockVariable];
    delete env[CpusVariable];
    delete env[TurnVariable];
    delete env[GpuLockHeldVariable]; // a self-test run under gpu-lock.js must still queue its GPU-less clients
    env[StateDirectoryVariable] = this.dir; // a scheduler that a client starts logs here, not into the main checkout
    // The test commands below are written for cmd / sh; the shells themselves are checked in part 6.
    env[ShellVariable] = process.platform === "win32" ? "cmd" : "sh";
    // --gpu jobs take a private GPU lock, never the machine's (gpu-lock.js reads GSHARP_GPU_LOCK_PATH), without the
    // pool readings and the GPU hold record
    env.GSHARP_GPU_LOCK_PATH = path.join(this.dir, "gpu-lock");
    env.GSHARP_GPU_POOL_WATCH = "0";
    env.GSHARP_GPU_HOLD_WATCH = "0";
    env[DigestVariable] = "0"; // the clients run in the developer's worktree: no git add -A over it for every job
    env[MemoryWatchVariable] = "0"; // the schedulers of the self-test sample no compiler servers of the machine
    env[MemoryHeadroomVariable] = "0"; // and do not hold a job for the free memory of the machine
    this.env = env;
  }

  /**
   * Starts a scheduler on a private port and resolves once a scheduler accepts connections there: this one, or one
   * that a waiting client started first (this one then exits, as the port is in use). Fails, with what this scheduler
   * logged, when none listens in time.
   */
  readonly startScheduler = async (port: number, slots: number, env = this.env): Promise<ChildProcess> => {
    const logPath = path.join(this.dir, `scheduler-${port}.log`);
    const logFd = fs.openSync(logPath, "a");
    this.lastLog = logPath;
    const server = spawn(process.execPath, [EntryScript, "serve", "--port", String(port), "--slots", String(slots)], {
      stdio: ["ignore", logFd, logFd],
      windowsHide: true,
      env,
    });
    fs.closeSync(logFd);
    this.servers.push(server);
    // It listens within a second on an idle machine; node takes several when every core is busy (a CI runner, a
    // machine that builds), and the limit only passes when it never listens
    const limit = getSelfTestWaitMs();
    const deadline = Date.now() + limit;
    return withActiveWait(`a scheduler listens on port ${port}`, async () => {
      for (;;) {
        const probe = await connect(port);
        if (probe !== null) {
          probe.destroy();
          return server;
        }
        if (Date.now() > deadline) {
          const state =
            server.exitCode === null && server.signalCode === null
              ? "it still runs"
              : `it exited with ${server.signalCode ?? `code ${server.exitCode}`}`;
          const log = fs.readFileSync(logPath, "utf8").trim().split("\n").slice(-5).join("\n");
          assert.fail(
            `within ${limit} ms: a scheduler listens on port ${port} (last state: nothing listens; ${state}); ` +
              `its log:\n${log === "" ? "(empty)" : log}`,
          );
        }
        await delay(100);
      }
    });
  };

  /**
   * For a failure: the end of the log of the scheduler started last, and of server.log, which the schedulers write
   * that clients start. The state directory is removed with the run, and what the scheduler queued, granted and ended
   * just before says why a check saw what it saw.
   */
  schedulerLogTail(): string {
    const tail = (file: string, lines: number): string => {
      if (file === "" || !fs.existsSync(file)) {
        return "";
      }
      const text = fs.readFileSync(file, "utf8").trim().split("\n").slice(-lines).join("\n");
      return `the end of ${path.basename(file)}:\n${text}\n`;
    };
    return tail(this.lastLog, 40) + tail(path.join(this.dir, "server.log"), 15);
  }

  /** A raw protocol connection to the scheduler on `port`. */
  readonly rawClient = (port: number): Promise<RawClient> => connectRaw(port);

  /** Records a process the test started, so that cleanup stops it. */
  readonly track = <T extends ChildProcess>(child: T): T => {
    this.children.push(child);
    return child;
  };

  // --slots: a scheduler that a client restarts gets the same capacity as the test one.
  readonly client = (port: number, command: string, extra: string[] = []): Client => {
    const args = [EntryScript, "run", "--port", String(port), "--slots", "2", "--weight", "1", ...extra, "--", command];
    const child = spawn(process.execPath, args, {
      stdio: ["ignore", "ignore", "pipe"],
      windowsHide: true,
      env: this.env,
    }) as Client;
    this.children.push(child);
    // Read all along, so that the pipe never fills and holds the client up
    let said = "";
    child.stderr?.on("data", (data: Buffer) => (said += data.toString()));
    child.said = () => said;
    child.done = new Promise((resolve) => child.on("close", resolve));
    return child;
  };

  /** Runs `wait <id> --json` against the scheduler on `port`; output() is what it printed. */
  readonly waiter = (port: number, id: number): Client & { output: () => string } => {
    let output = "";
    const child = spawn(
      process.execPath,
      [EntryScript, "wait", String(id), "--json", "--port", String(port), "--slots", "2"],
      {
        stdio: ["ignore", "pipe", "ignore"],
        windowsHide: true,
        env: this.env,
      },
    ) as Client & { output: () => string };
    this.children.push(child);
    child.stdout?.on("data", (data: Buffer) => (output += data.toString()));
    child.done = new Promise((resolve) => child.on("close", resolve));
    child.output = () => output;
    return child;
  };

  readonly sleeper = (ms: number): string => `"${process.execPath}" -e "setTimeout(function(){},${ms})"`;

  // A command that ends with `code` once `file` exists, so that a check decides when a job ends
  readonly gated = (code: number, file: string): string =>
    `"${process.execPath}" -e "var f=process.argv[1];` +
    `setInterval(function(){if(require('fs').existsSync(f))process.exit(${code})},50)" "${file}"`;

  readonly open = (file: string): void => fs.writeFileSync(file, "");

  // A command that writes `file` once it runs, then sleeps: the client reports its shell's process at once, and a
  // client killed before the shell started the command ends the shell with it, so that no command is left to hold a
  // slot
  readonly started = (ms: number, file: string): string =>
    `"${process.execPath}" -e "require('fs').writeFileSync(process.argv[1],'');` +
    `setTimeout(function(){},${ms})" "${file}"`;

  /** Polls until `file` exists (a command the check started has written it). */
  readonly whenExists = (file: string, ms = getSelfTestWaitMs()): Promise<void> => {
    const what = `the command started: ${file}`;
    return withActiveWait(what, async () => {
      const deadline = Date.now() + ms;
      while (!fs.existsSync(file)) {
        assert.ok(Date.now() < deadline, `within ${ms} ms: ${what} (last state: missing)`);
        await delay(100);
      }
    });
  };

  readonly exiting = (code: number, ms = 0): string =>
    `"${process.execPath}" -e "setTimeout(function(){process.exit(${code})},${ms})"`;

  readonly statusOf = async (port: number): Promise<StatusReply> => {
    const reply = await request(port, { type: "status" });
    assert.ok(reply !== null && reply.type === "status", `a status reply from port ${port}`);
    return reply as unknown as StatusReply;
  };

  /** Polls the scheduler until `used` reaches the expected value or the time is up; resolves to the last value. */
  readonly usedWithin = (port: number, expected: number, ms = getSelfTestWaitMs()): Promise<number> =>
    withActiveWait(`${expected} slots are used on port ${port}`, async () => {
      const deadline = Date.now() + ms;
      for (;;) {
        const used = (await this.statusOf(port)).used;
        if (used === expected || Date.now() > deadline) {
          return used;
        }
        await delay(250);
      }
    });

  /**
   * Polls the scheduler until `probe` finds what it looks for. The checks wait for states, not for fixed times: a
   * client can take seconds to start where the scripts are slow to load (WSL reading /mnt), and the scheduler a client
   * starts after a stop may not listen yet.
   */
  readonly waitFor = async <T>(
    port: number,
    what: string,
    probe: (status: StatusReply) => T | undefined,
    ms = getSelfTestWaitMs(),
  ): Promise<T> =>
    withActiveWait(what, async () => {
      const deadline = Date.now() + ms;
      let last = "no status reply";
      for (;;) {
        const reply = await request(port, { type: "status" }).catch(() => null);
        const status = reply !== null && reply.type === "status" ? (reply as unknown as StatusReply) : null;
        const found = status !== null ? probe(status) : undefined;
        if (found !== undefined) {
          return found;
        }
        last = status !== null ? statusSummary(status) : "no status reply";
        assert.ok(Date.now() < deadline, `within ${ms} ms: ${what} (last state: ${last})`);
        await delay(100);
      }
    });

  /** Polls until a job with this command is known (running or waiting) and resolves to it. */
  readonly jobWith = (port: number, command: string): Promise<StatusJob> =>
    this.waitFor(port, `a job runs or waits: ${command}`, (s) =>
      s.running.concat(s.waiting).find((j) => j.command === command),
    );

  /** Polls until a job with this command runs and its client has reported the command's process. */
  readonly runningWith = (port: number, command: string): Promise<StatusJob> =>
    this.waitFor(port, `the command runs: ${command}`, (s) =>
      s.running.find((j) => j.command === command && j.commandPid !== null),
    );

  /** Polls until `count` jobs with this command run or wait. */
  readonly jobsWith = (port: number, command: string, count: number): Promise<StatusJob[]> =>
    this.waitFor(port, `${count} jobs run or wait: ${command}`, (s) => {
      const jobs = s.running.concat(s.waiting).filter((j) => j.command === command);
      return jobs.length >= count ? jobs : undefined;
    });

  /** Stops every client and scheduler the test started and removes the state directory. */
  async cleanup(): Promise<void> {
    this.children.forEach((child) => child.exitCode === null && stopChild(child));
    this.servers.forEach((server) => server.kill("SIGKILL"));
    for (const port of this.ports) {
      await request(port, { type: "stop" }).catch(() => null);
    }
    await delay(200);
    removeDirectory(this.dir);
  }
}
