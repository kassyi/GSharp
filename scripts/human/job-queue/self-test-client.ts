// Checks of the client (QueuedRun) in the self-test's own process: a fake RunHost hands out the connections and the
// command's end when a check says so, and a net.Server on an ephemeral port plays the scheduler. No child processes.

import type * as Assert from "node:assert";
import { EventEmitter } from "node:events";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import type { ChildProcess, spawn } from "node:child_process";
import type { RunOptions } from "./client.ts";
import { runBuildStep } from "./client-build-step.ts";
import { isSelfConnection, SchedulerLauncher } from "./client-connect.ts";
import { QueuedRun } from "./client-queued-run.ts";
import { commandEnd, type RunHost } from "./client-run-host.ts";
import {
  CancelledExitCode,
  JobVariable,
  MarkVariable,
  ProtocolVersion,
  StateDirectoryVariable,
  TurnMarkVariable,
} from "./constants.ts";
import { onMessages, type Incoming } from "./protocol.ts";
import type { ShareMode } from "./resources.ts";
import { getSelfTestWaitMs, withActiveWait } from "./self-test-support.ts";
import { schedulerFiles } from "./system.ts";
import type { ShellResult } from "./shell.ts";

type AssertModule = typeof Assert;

/** A promise with its resolve, for the steps a check holds back. */
function deferred<T>(): { promise: Promise<T>; resolve: (value: T) => void } {
  let resolve: (value: T) => void = () => {};
  const promise = new Promise<T>((done) => (resolve = done));
  return { promise, resolve };
}

/**
 * Polls until `ready` holds (an event of the client or the fake scheduler has arrived), at most `ms`; past it, fails
 * with what it waited for and the last state `lastState` describes.
 */
export async function until(
  what: string,
  ready: () => boolean,
  lastState?: () => string,
  ms = getSelfTestWaitMs(),
): Promise<void> {
  await withActiveWait(what, async () => {
    const deadline = Date.now() + ms;
    while (!ready()) {
      if (Date.now() > deadline) {
        throw new Error(`within ${ms} ms: ${what} (last state: ${lastState?.() ?? "not ready"})`);
      }
      await new Promise((resolve) => setTimeout(resolve, 25));
    }
  });
}

/** One connection the fake scheduler accepted: what it received, and whether it has closed. */
interface Accepted {
  socket: net.Socket;
  messages: Incoming[];
  closed: boolean;
}

/** The fake scheduler: accepts connections and records them; the check answers on them. */
export class FakeScheduler {
  readonly server = net.createServer((socket) => {
    const accepted: Accepted = { socket, messages: [], closed: false };
    socket.on("error", () => socket.destroy());
    socket.on("close", () => (accepted.closed = true));
    onMessages(socket, (message) => accepted.messages.push(message));
    this.accepted.push(accepted);
  });
  readonly accepted: Accepted[] = [];
  port = 0;

  async listen(): Promise<void> {
    await new Promise<void>((resolve) => this.server.listen(0, "127.0.0.1", resolve));
    this.port = (this.server.address() as net.AddressInfo).port;
  }

  /** A client socket to this scheduler, for the fake host to hand out. */
  connect(): Promise<net.Socket> {
    return new Promise((resolve) => {
      const socket = net.connect(this.port, "127.0.0.1", () => resolve(socket));
      socket.on("error", () => socket.destroy());
    });
  }

  static send(accepted: Accepted, message: Record<string, unknown>): void {
    accepted.socket.write(`${JSON.stringify(message)}\n`);
  }

  close(): void {
    this.accepted.forEach((a) => a.socket.destroy());
    this.server.close();
  }
}

/** A stand-in for the command's process: a pid, and the "close" a real child emits when it ends. */
function fakeChild(): ChildProcess {
  return Object.assign(new EventEmitter(), {
    pid: 424242,
    exitCode: null,
    signalCode: null,
  }) as unknown as ChildProcess;
}

/** Starts a fake command: `end` ends it as a real one ends (its exit code, "close", then the promise of the run). */
function fakeStart(onChild: (child: ChildProcess) => void): {
  child: ChildProcess;
  end: (result: ShellResult) => void;
  ended: Promise<ShellResult>;
} {
  const child = fakeChild();
  const ended = deferred<ShellResult>();
  onChild(child);
  const end = (result: ShellResult): void => {
    Object.assign(child, { exitCode: result.code });
    child.emit("close", result.code, null);
    ended.resolve(result);
  };
  return { child, end, ended: ended.promise };
}

/** A RunHost whose connections and command end come when the check releases them, and that records every effect. */
export class FakeHost implements RunHost {
  readonly connects: { promise: Promise<net.Socket>; resolve: (socket: net.Socket) => void }[] = [];
  readonly commands: {
    command: string;
    env: NodeJS.ProcessEnv;
    child: ChildProcess;
    end: (result: ShellResult) => void;
  }[] = [];
  /** The GPU locks a turn took, with the mode it asked gpu-lock.js for; `end` ends the command as runCommand's. */
  readonly locks: { weight: number; turn: number; mode: ShareMode; end: (result: ShellResult) => void }[] = [];
  readonly reports: unknown[][] = [];
  readonly stops: (ChildProcess | null)[] = [];
  readonly exits: number[] = [];

  connect(): Promise<net.Socket> {
    const next = deferred<net.Socket>();
    this.connects.push(next);
    return next.promise;
  }

  reportEnd(...args: unknown[]): Promise<void> {
    this.reports.push(args.slice(0, 4));
    return Promise.resolve();
  }

  runCommand(command: string, env: NodeJS.ProcessEnv, onChild: (child: ChildProcess) => void): Promise<ShellResult> {
    const { child, end, ended } = fakeStart(onChild);
    this.commands.push({ command, env, child, end });
    return ended;
  }

  runUnderGpuLock(
    weight: number,
    turn: number,
    mode: ShareMode,
    onChild: (child: ChildProcess) => void,
  ): Promise<ShellResult> {
    const { end, ended } = fakeStart(onChild);
    this.locks.push({ weight, turn, mode, end });
    return ended;
  }

  stop(child: ChildProcess | null): void {
    this.stops.push(child);
  }

  exit(code: number): void {
    this.exits.push(code);
  }

  onSignal(): void {}
}

const options: RunOptions = {
  port: 0,
  slots: 2,
  memoryMb: 1024,
  policy: "hrrn",
  command: "the command",
  commandWords: null,
  weight: 1,
  gpu: false,
  shell: "",
  timeoutMinutes: 0,
  after: 0,
  keepIfFailed: false,
};

/** Runs `body` with the client's notices (stderr) held back, so that they do not read as the self-test's output. */
export async function quietly(body: () => Promise<void>): Promise<void> {
  const write = process.stderr.write;
  process.stderr.write = (() => true) as typeof process.stderr.write;
  try {
    await body();
  } finally {
    process.stderr.write = write;
  }
}

/** Starts a client against the fake scheduler, through its first connection, and grants it twice. */
async function grantedClient(scheduler: FakeScheduler, host: FakeHost, id: number): Promise<Accepted> {
  void new QueuedRun({ ...options }, { weight: 1, pin: null, before: null }, false, false, host).run();
  await until("the client connects", () => host.connects.length === 1);
  host.connects[0]?.resolve(await scheduler.connect());
  await until("the fake scheduler accepts", () => scheduler.accepted.length === 1);
  const first = scheduler.accepted[0] as Accepted;
  await until("the request arrives", () => first.messages.some((m) => m.type === "request"));
  const granted = { type: "granted", id, cpus: 1, capacity: 2, protocol: ProtocolVersion };
  FakeScheduler.send(first, { type: "queued", id, state: "waiting", ahead: 0, position: 1 });
  FakeScheduler.send(first, granted);
  FakeScheduler.send(first, granted); // sent again, as to a client that may not have seen it
  await until("the command starts", () => host.commands.length === 1);
  return first;
}

/**
 * The command ends while the client reconnects after its connection dropped: the client reports the end and exits,
 * and the connection that comes afterwards stays silent (a request now would queue a job that no longer exists).
 * A grant that arrives twice starts the command once.
 */
export async function checkClientReconnect(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const host = new FakeHost();
    const first = await grantedClient(scheduler, host, 5);
    first.socket.destroy();
    await until("the client connects again", () => host.connects.length === 2);
    host.commands[0]?.end({ code: 0, signaled: false });
    await until("the client exits", () => host.exits.length > 0);
    assert.deepStrictEqual(host.reports, [[5, true, 0, false]], "the end is reported once");
    assert.deepStrictEqual(host.exits, [0]);
    host.connects[1]?.resolve(await scheduler.connect());
    await until("the late connection arrives", () => scheduler.accepted.length === 2);
    const late = scheduler.accepted[1] as Accepted;
    await until("the client ends the late connection", () => late.closed);
    assert.deepStrictEqual(late.messages, [], "nothing is registered after the command ended");
    assert.strictEqual(host.commands.length, 1, "a grant that arrives twice starts the command once");
  } finally {
    scheduler.close();
  }
}

/** The command's result decides how a job ends after a cancel: only a success by itself is not the cancel's. */
export function checkCommandEnd(assert: AssertModule): void {
  const end = (code: number, signaled: boolean, cancelRequested: boolean) =>
    commandEnd({ code, signaled }, cancelRequested);
  assert.deepStrictEqual(end(0, false, false), { exitCode: 0, completed: true, cancelled: false });
  assert.deepStrictEqual(end(3, false, false), { exitCode: 3, completed: true, cancelled: false });
  assert.deepStrictEqual(end(1, true, false), { exitCode: 1, completed: false, cancelled: false }, "a signal");
  assert.deepStrictEqual(
    end(0, false, true),
    { exitCode: 0, completed: true, cancelled: false },
    "a success that the cancel crossed",
  );
  assert.deepStrictEqual(
    end(1, false, true),
    { exitCode: CancelledExitCode, completed: false, cancelled: true },
    "taskkill /F ends a command with 1",
  );
  assert.deepStrictEqual(end(0, true, true), { exitCode: CancelledExitCode, completed: false, cancelled: true });
}

/**
 * A cancel reaches the client after its command ended with 0 by itself, before the client saw the end: the command's
 * result decides, so the job succeeded and run exits with 0.
 */
export async function checkCancelCrossesEnd(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const host = new FakeHost();
    const first = await grantedClient(scheduler, host, 6);
    FakeScheduler.send(first, { type: "cancelled", id: 6, reason: "cancel requested" });
    await until("the client stops the command", () => host.stops.length === 1);
    host.commands[0]?.end({ code: 0, signaled: false });
    await until("the client sends done", () => first.messages.some((m) => m.type === "done"));
    FakeScheduler.send(first, { type: "done-ok", id: 6 });
    await until("the client exits", () => host.exits.length > 0);
    const done = first.messages.find((m) => m.type === "done");
    assert.deepStrictEqual(
      [done?.completed, done?.exitCode, done?.cancelled],
      [true, 0, false],
      "the command's success decides",
    );
    assert.strictEqual(host.exits[0], 0, "run exits with 0");
  } finally {
    scheduler.close();
  }
}

/**
 * The build step of run --gpu: the builds queue as a job without the GPU turn, and the step resolves to their exit code
 * instead of ending the process; a cancel while it waits resolves to the cancel's code.
 */
export async function checkBuildStep(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  const job = process.env[JobVariable];
  delete process.env[JobVariable]; // the self-test may itself run as a queued job
  try {
    const host = new FakeHost();
    const gpuOptions = { ...options, gpu: true, after: 7 };
    const placement = { weight: 2, pin: null, before: null };
    const failed = runBuildStep(gpuOptions, placement, "node build.js P", host);
    await until("the step connects", () => host.connects.length === 1);
    host.connects[0]?.resolve(await scheduler.connect());
    await until("the fake scheduler accepts", () => scheduler.accepted.length === 1);
    const first = scheduler.accepted[0] as Accepted;
    await until("the request arrives", () => first.messages.some((m) => m.type === "request"));
    const request = first.messages.find((m) => m.type === "request");
    assert.deepStrictEqual(
      [request?.command, request?.gpuTurn, request?.gpu, request?.weight, request?.after],
      ["node build.js P", false, false, 2, 7],
      "the builds queue on CPU slots, after the run's predecessor",
    );
    const notices: string[] = [];
    const write = process.stderr.write;
    process.stderr.write = ((text: string | Uint8Array) =>
      notices.push(String(text)) > 0) as typeof process.stderr.write;
    try {
      FakeScheduler.send(first, { type: "queued", id: 8, state: "running" });
      await until("the queued line", () => notices.some((n) => n.includes("queued j0008")));
    } finally {
      process.stderr.write = write;
    }
    assert.ok(
      notices.some((n) => n.includes("queued j0008 (build, no GPU)")),
      "the build's queued line says that it is the build, so that its id is not taken for the tests",
    );
    FakeScheduler.send(first, { type: "granted", id: 8, cpus: 1, capacity: 2, protocol: ProtocolVersion });
    await until("the build starts", () => host.commands.length === 1);
    host.commands[0]?.end({ code: 2, signaled: false });
    await until("the client sends done", () => first.messages.some((m) => m.type === "done"));
    FakeScheduler.send(first, { type: "done-ok", id: 8 });
    assert.strictEqual(await failed, 2, "the step resolves to the build's exit code");
    assert.deepStrictEqual(host.exits, [], "the step never ends the process");

    const cancelled = runBuildStep(gpuOptions, placement, "node build.js P", host);
    await until("the second step connects", () => host.connects.length === 2);
    host.connects[1]?.resolve(await scheduler.connect());
    await until("the fake scheduler accepts again", () => scheduler.accepted.length === 2);
    const second = scheduler.accepted[1] as Accepted;
    await until("the second request arrives", () => second.messages.some((m) => m.type === "request"));
    FakeScheduler.send(second, { type: "cancelled", id: 9, reason: "cancel requested" });
    assert.strictEqual(await cancelled, CancelledExitCode, "a cancel while the build waits ends the run");
    assert.strictEqual(host.commands.length, 1, "the cancelled build never ran");
  } finally {
    if (job !== undefined) {
      process.env[JobVariable] = job;
    }
    scheduler.close();
  }
}

/**
 * A connection to itself (Linux picks the destination port as the local one while nothing listens there) is no
 * scheduler; a connection to another port or another address is.
 */
function checkSelfConnection(assert: AssertModule): void {
  const at = (localPort: number, remotePort: number, remoteAddress = "127.0.0.1") => ({
    localAddress: "127.0.0.1",
    localPort,
    remoteAddress,
    remotePort,
  });
  assert.strictEqual(isSelfConnection(at(47118, 47118)), true, "same address and port: itself");
  assert.strictEqual(isSelfConnection(at(51234, 47117)), false, "another local port: a scheduler");
  assert.strictEqual(isSelfConnection(at(47117, 47117, "127.0.0.2")), false, "another address: a scheduler");
  assert.strictEqual(isSelfConnection({}), false, "a socket that never connected");
}

/**
 * When another starting scheduler already holds server.log (EBUSY / EPERM / EACCES), SchedulerLauncher.start returns
 * after a notice without spawning a child; other open errors still throw, and a free log spawns and closes its fd.
 */
function checkLauncherBusyLog(assert: AssertModule): void {
  const stateDir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-launcher-"));
  const prevStateDir = process.env[StateDirectoryVariable];
  process.env[StateDirectoryVariable] = stateDir;
  const endpoint = { port: 47117, slots: 2, memoryMb: 1024, policy: "hrrn" as const };
  try {
    for (const code of ["EBUSY", "EPERM"] as const) {
      let spawned = 0;
      const said: string[] = [];
      const write = process.stderr.write;
      process.stderr.write = ((text: string | Uint8Array) =>
        said.push(String(text)) > 0) as typeof process.stderr.write;
      try {
        const launcher = new SchedulerLauncher(endpoint, {
          platform: "win32",
          startThroughWmi: () => false,
          openLog: () => {
            throw Object.assign(new Error(`locked (${code})`), { code });
          },
          spawnChild: (() => {
            spawned++;
            throw new Error("must not spawn when server.log is locked");
          }) as unknown as typeof spawn,
        });
        launcher.start();
      } finally {
        process.stderr.write = write;
      }
      assert.strictEqual(spawned, 0, `${code}: child must not spawn when log is locked`);
      const notice = said.join("");
      assert.ok(notice.includes(code), `${code}: notice mentions ${code}`);
      assert.ok(notice.includes("another starting scheduler holds the log"), `${code}: notice explains why`);
    }

    // Not a sharing violation: EACCES anywhere, EBUSY and EPERM off Windows (a real permission problem)
    for (const [code, platform] of [
      ["EIO", "win32"],
      ["ENOENT", "win32"],
      ["EACCES", "win32"],
      ["EBUSY", "linux"],
      ["EPERM", "darwin"],
    ] as const) {
      let spawned = 0;
      const launcher = new SchedulerLauncher(endpoint, {
        platform,
        startThroughWmi: () => false,
        openLog: () => {
          throw Object.assign(new Error(`open failed (${code})`), { code });
        },
        spawnChild: (() => {
          spawned++;
          throw new Error("must not spawn when log open throws");
        }) as unknown as typeof spawn,
      });
      assert.throws(
        () => launcher.start(),
        (error: unknown) => error instanceof Error && (error as NodeJS.ErrnoException).code === code,
        `${code} on ${platform}: the log error still throws`,
      );
      assert.strictEqual(spawned, 0, `${code} on ${platform}: child did not spawn`);
    }

    let spawned = 0;
    let unreffed = false;
    let closedFd = -1;
    let schedulerEnv: NodeJS.ProcessEnv | undefined;
    const launcher = new SchedulerLauncher(endpoint, {
      startThroughWmi: () => false,
      openLog: () => 42,
      closeLog: (fd) => {
        closedFd = fd;
      },
      spawnChild: ((_file: string, _args: string[], options: { env?: NodeJS.ProcessEnv }) => {
        spawned++;
        schedulerEnv = options.env === undefined ? undefined : { ...options.env }; // a copy: the test restores process.env afterwards
        return {
          unref: () => {
            unreffed = true;
          },
        };
      }) as unknown as typeof spawn,
    });
    // A client inside a job carries that job's markers; the scheduler it starts must not, or a cancel of the job stops it
    const prevMark = process.env[MarkVariable];
    const prevTurnMark = process.env[TurnMarkVariable];
    process.env[MarkVariable] = "1:2:ab";
    process.env[TurnMarkVariable] = "1:3:cd";
    try {
      launcher.start();
    } finally {
      for (const [name, value] of [
        [MarkVariable, prevMark],
        [TurnMarkVariable, prevTurnMark],
      ] as const) {
        if (value === undefined) {
          delete process.env[name];
        } else {
          process.env[name] = value;
        }
      }
    }
    assert.strictEqual(spawned, 1, "happy path spawns child once");
    assert.strictEqual(unreffed, true, "happy path unrefs child");
    assert.strictEqual(closedFd, 42, "happy path closes opened log fd");
    assert.ok(schedulerEnv !== undefined, "the scheduler gets an explicit environment");
    assert.strictEqual(schedulerEnv?.[MarkVariable], undefined, "the scheduler carries no command marker");
    assert.strictEqual(schedulerEnv?.[TurnMarkVariable], undefined, "the scheduler carries no turn marker");
  } finally {
    if (prevStateDir === undefined) {
      delete process.env[StateDirectoryVariable];
    } else {
      process.env[StateDirectoryVariable] = prevStateDir;
    }
    fs.rmSync(stateDir, { recursive: true, force: true });
  }
}

/**
 * The shared scheduler starts from the main checkout's script and config, whichever worktree's client starts it; a
 * private state directory, a config of its own, or a main checkout without the script keep the client's files. The
 * launcher passes what schedulerFiles answers.
 */
function checkSchedulerFiles(assert: AssertModule): void {
  const root = process.platform === "win32" ? "X:\\__dummy__" : "/__dummy__";
  const main = path.join(root, "main");
  const own = path.join(root, "main", "tmp", "worktree", "lane");
  const script = (base: string): string => path.join(base, "scripts", "human", "job-queue.js");
  const config = (base: string): string => path.join(base, "job-queue.config.json");
  const all = (): boolean => true;
  const base = { ownRoot: own, mainRoot: main, privateState: false, exists: all };
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: config(own) }),
    { script: script(main), configPath: config(main) },
    "a worktree's client starts the shared scheduler from the main checkout, with its config",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: "" }),
    { script: script(main), configPath: config(main) },
    "no config named: the main checkout's",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: "", exists: (file) => file !== config(main) }),
    { script: script(main), configPath: "" },
    "a main checkout without a config: none passed",
  );
  const elsewhere = path.join(root, "custom.json");
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: elsewhere }),
    { script: script(own), configPath: elsewhere },
    "a config of its own keeps the client's own files",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: config(main) }),
    { script: script(main), configPath: config(main) },
    "the main checkout's config named: the main checkout's files",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, privateState: true, configPath: config(own) }),
    { script: script(own), configPath: config(own) },
    "a private state directory (the self-test) keeps the client's own files",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, configPath: config(own), exists: (file) => file !== script(main) }),
    { script: script(own), configPath: config(own) },
    "a main checkout without the script keeps the client's own files",
  );
  assert.deepStrictEqual(
    schedulerFiles({ ...base, ownRoot: main, configPath: config(main) }),
    { script: script(main), configPath: config(main) },
    "the main checkout's own client",
  );
  // The launcher starts what schedulerFiles answers, with the slots and memory the caller gave and no others
  const launch = (slots: number, memoryMb: number, selected = config(main)) => {
    let started: string[] = [];
    let startedEnv: NodeJS.ProcessEnv = {};
    const launcher = new SchedulerLauncher(
      { port: 47117, slots, memoryMb, policy: "hrrn", configPath: config(own) },
      {
        startThroughWmi: () => false,
        openLog: () => 42,
        closeLog: () => undefined,
        schedulerFiles: () => ({ script: script(main), configPath: selected }),
        spawnChild: ((_file: string, args: string[], options: { env: NodeJS.ProcessEnv }) => {
          started = args;
          startedEnv = options.env;
          return { unref: () => undefined };
        }) as unknown as typeof spawn,
      },
    );
    const stateDir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-launcher-"));
    const prevStateDir = process.env[StateDirectoryVariable];
    const prevConfig = process.env.JOB_QUEUE_CONFIG;
    process.env[StateDirectoryVariable] = stateDir;
    process.env.JOB_QUEUE_CONFIG = config(own);
    try {
      launcher.start();
    } finally {
      if (prevConfig === undefined) {
        delete process.env.JOB_QUEUE_CONFIG;
      } else {
        process.env.JOB_QUEUE_CONFIG = prevConfig;
      }
      if (prevStateDir === undefined) {
        delete process.env[StateDirectoryVariable];
      } else {
        process.env[StateDirectoryVariable] = prevStateDir;
      }
      fs.rmSync(stateDir, { recursive: true, force: true });
    }
    return { args: started, env: startedEnv };
  };
  const { args: given, env: givenEnv } = launch(2, 1024);
  assert.strictEqual(given[0], script(main), "the launcher starts the script schedulerFiles names");
  assert.strictEqual(given[given.indexOf("--config") + 1], config(main), "and passes its config");
  assert.strictEqual(given[given.indexOf("--slots") + 1], "2", "and the slots the caller gave");
  assert.strictEqual(given[given.indexOf("--memory-mb") + 1], "1024", "and the memory the caller gave");
  assert.strictEqual(givenEnv.JOB_QUEUE_CONFIG, config(own), "a selected config leaves JOB_QUEUE_CONFIG as it was");
  const unset = launch(0, 0).args;
  assert.ok(
    !unset.includes("--slots") && !unset.includes("--memory-mb"),
    `slots and memory nobody gave are left to the scheduler: ${unset.join(" ")}`,
  );
  const none = launch(0, 0, "");
  assert.ok(!none.args.includes("--config"), "no config selected: no --config");
  assert.strictEqual(
    none.env.JOB_QUEUE_CONFIG,
    undefined,
    "and no inherited JOB_QUEUE_CONFIG names the client's config",
  );
}

export const ClientChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkSchedulerFiles: async (assert) => checkSchedulerFiles(assert),
  checkClientReconnect: (assert) => quietly(() => checkClientReconnect(assert)),
  checkCancelCrossesEnd: (assert) => quietly(() => checkCancelCrossesEnd(assert)),
  checkCommandEnd: async (assert) => checkCommandEnd(assert),
  checkSelfConnection: async (assert) => checkSelfConnection(assert),
  checkLauncherBusyLog: async (assert) => checkLauncherBusyLog(assert),
  checkBuildStep: (assert) => quietly(() => checkBuildStep(assert)),
};
