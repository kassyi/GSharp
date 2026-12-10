// Checks of how a --gpu run shares the GPU (QueuedRun with a fake RunHost and a fake scheduler, as in
// self-test-client.ts): the turn asks for the share its plugins classify, once, on request and adopt alike; it takes
// the GPU lock as shared only when it asked for "shared" and the grant echoes exactly "shared"; every other case,
// an older scheduler included, takes it exclusively.

import type * as Assert from "node:assert";
import { parseArgs } from "./cli.ts";
import type { RunOptions } from "./client.ts";
import { runGpuTurn } from "./client.ts";
import { QueuedRun } from "./client-queued-run.ts";
import { gpuLockArguments } from "./client-run-host.ts";
import { ProtocolVersion } from "./constants.ts";
import { PluginApiVersion, type QueuePlugin } from "./plugin-api.ts";
import { PluginHost } from "./plugin-host.ts";
import { sanitizeShareReason, shareReasonField, type Incoming } from "./protocol.ts";
import { FakeHost, FakeScheduler, quietly, until } from "./self-test-client.ts";

type AssertModule = typeof Assert;

/** A plugin that answers "shared" for every command that asks for the GPU, and names a chat session for every job. */
const SharingPlugin: QueuePlugin = {
  name: "sharing",
  apiVersion: PluginApiVersion,
  classify: (_command, resource) => (resource?.name === "gpu" ? { share: "shared" } : undefined),
  session: () => "chat-of-the-plugin",
};

function sharingHost(): PluginHost {
  return new PluginHost([SharingPlugin], [undefined], process.cwd(), () => {});
}

function runOptions(extra: Partial<RunOptions> = {}): RunOptions {
  return {
    port: 0,
    slots: 2,
    memoryMb: 1024,
    policy: "hrrn",
    command: "dotnet test X --filter Name~Foo",
    commandWords: null,
    weight: 1,
    gpu: true,
    shell: "",
    timeoutMinutes: 0,
    after: 0,
    keepIfFailed: false,
    ...extra,
  };
}

interface Started {
  host: FakeHost;
  messages: Incoming[];
  registration: Incoming;
  send: (message: Record<string, unknown>) => void;
  drop: () => void;
}

/** Starts a QueuedRun against the fake scheduler and returns its first registration (connection `index`). */
async function startRun(
  scheduler: FakeScheduler,
  index: number,
  options: RunOptions,
  inGpuLock: boolean,
  gpuTurn: boolean,
  plugins: PluginHost | undefined,
): Promise<Started> {
  const host = new FakeHost();
  void new QueuedRun(options, { weight: 1, pin: null, before: null }, inGpuLock, gpuTurn, host, plugins).run();
  await until("the client connects", () => host.connects.length === 1);
  host.connects[0]?.resolve(await scheduler.connect());
  await until("the fake scheduler accepts", () => scheduler.accepted.length === index + 1);
  const accepted = scheduler.accepted[index];
  if (accepted === undefined) {
    throw new Error("no connection");
  }
  await until("the registration arrives", () => accepted.messages.length > 0);
  return {
    host,
    messages: accepted.messages,
    registration: accepted.messages[0] as Incoming,
    send: (message) => FakeScheduler.send(accepted, message),
    drop: () => accepted.socket.destroy(),
  };
}

function granted(id: number, share?: unknown): Record<string, unknown> {
  return {
    type: "granted",
    id,
    cpus: 1,
    capacity: 2,
    protocol: ProtocolVersion,
    ...(share !== undefined ? { share } : {}),
  };
}

/** The mode of the GPU lock a turn takes once granted with `grantShare` (absent when undefined). */
async function lockModeAfterGrant(
  scheduler: FakeScheduler,
  index: number,
  options: RunOptions,
  grantShare: unknown,
): Promise<{ registration: Incoming; mode: string | undefined; turn: number | undefined }> {
  const run = await startRun(scheduler, index, options, false, true, sharingHost());
  run.send(granted(30 + index, grantShare));
  await until("the turn takes the GPU lock", () => run.host.locks.length === 1);
  run.drop();
  return { registration: run.registration, mode: run.host.locks[0]?.mode, turn: run.host.locks[0]?.turn };
}

/**
 * A turn that asked for "shared" takes the lock as shared only when the grant echoes exactly "shared": no echo (an
 * older scheduler, or one that counts it as exclusive) or any other value takes it exclusively. --gpu-exclusive asks
 * for "exclusive" although the plugin answers "shared", and an echo then does not make it shared.
 */
async function checkTurnShare(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const plain = await lockModeAfterGrant(scheduler, 0, runOptions(), undefined);
    assert.deepStrictEqual(
      [plain.registration.type, plain.registration.resource, plain.registration.share],
      ["request", "gpu", "shared"],
      "the turn asks for the share its plugins classify, for the GPU",
    );
    assert.strictEqual(
      plain.registration.session,
      "chat-of-the-plugin",
      "the registration carries the plugins' session",
    );
    assert.deepStrictEqual([plain.mode, plain.turn], ["exclusive", 30], "no echo: the lock is exclusive");
    const echoed = await lockModeAfterGrant(scheduler, 1, runOptions(), "shared");
    assert.strictEqual(echoed.mode, "shared", "echo of shared: the lock is shared");
    for (const [index, value] of [
      [2, "exclusive"],
      [3, "Shared"],
      [4, true],
    ] as const) {
      const odd = await lockModeAfterGrant(scheduler, index, runOptions(), value);
      assert.strictEqual(odd.mode, "exclusive", `an echo of ${JSON.stringify(value)} is not shared`);
    }
    const forced = await lockModeAfterGrant(scheduler, 5, runOptions({ gpuExclusive: true }), "shared");
    assert.strictEqual(forced.registration.share, "exclusive", "--gpu-exclusive asks for exclusive");
    assert.strictEqual(forced.registration.shareReason, "forced-exclusive");
    assert.strictEqual(forced.mode, "exclusive", "an echo it did not ask for does not make the lock shared");

    const reasonedPlugin: QueuePlugin = {
      name: "reasoned",
      apiVersion: PluginApiVersion,
      classify: (_command, resource) =>
        resource?.name === "gpu" ? { share: "shared", shareReason: "categories" } : undefined,
    };
    const reasonedHost = new PluginHost([reasonedPlugin], [undefined], process.cwd(), () => {});
    const reasoned = await startRun(scheduler, 6, runOptions(), false, true, reasonedHost);
    assert.deepStrictEqual(
      [reasoned.registration.share, reasoned.registration.shareReason],
      ["shared", "categories"],
      "plugin classify shareReason is sent on request",
    );
    reasoned.drop();
    const forcedReasoned = await startRun(scheduler, 7, runOptions({ gpuExclusive: true }), false, true, reasonedHost);
    assert.deepStrictEqual(
      [forcedReasoned.registration.share, forcedReasoned.registration.shareReason],
      ["exclusive", "forced-exclusive"],
      "--gpu-exclusive overrides plugin shareReason",
    );
    forcedReasoned.drop();
    const timed = await startRun(
      scheduler,
      8,
      runOptions({ gpuExclusive: true, exclusiveReason: "timing" }),
      false,
      true,
      reasonedHost,
    );
    assert.deepStrictEqual(
      [timed.registration.share, timed.registration.shareReason],
      ["exclusive", "forced-exclusive:timing"],
      "--exclusive-reason reaches the scheduler in the share reason",
    );
    timed.drop();
  } finally {
    scheduler.close();
  }
}

/** A scheduler of an older checkout (error code "version"): the turn waits for the GPU lock directly, exclusively. */
async function checkOlderSchedulerLock(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const run = await startRun(scheduler, 0, runOptions(), false, true, sharingHost());
    assert.strictEqual(run.registration.share, "shared");
    run.send({ type: "error", code: "version", message: "unsupported protocol version" });
    await until("the turn takes the GPU lock directly", () => run.host.locks.length === 1);
    assert.deepStrictEqual(
      [run.host.locks[0]?.mode, run.host.locks[0]?.turn],
      ["exclusive", 0],
      "an older scheduler: exclusive, without a turn",
    );
  } finally {
    scheduler.close();
  }
}

/**
 * The turn's re-registration after a scheduler restart (adopt) carries the same resource and share. A GPU holder
 * (the client inside the lock) and a job without a turn carry neither, and without plugins (JOB_QUEUE_PLUGINS=0) the
 * turn asks for no share, which the scheduler reads as exclusive.
 */
async function checkShareRegistrations(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const reasonedHost = new PluginHost(
      [
        {
          name: "reasoned",
          apiVersion: PluginApiVersion,
          classify: (_command, resource) =>
            resource?.name === "gpu" ? { share: "shared", shareReason: "categories" } : undefined,
        },
      ],
      [undefined],
      process.cwd(),
      () => {},
    );
    const turn = await startRun(scheduler, 0, runOptions(), false, true, reasonedHost);
    turn.send(granted(40, "shared"));
    await until("the turn takes the GPU lock", () => turn.host.locks.length === 1);
    turn.drop();
    await until("the turn connects again", () => turn.host.connects.length === 2);
    turn.host.connects[1]?.resolve(await scheduler.connect());
    await until("the re-registration arrives", () => (scheduler.accepted[1]?.messages.length ?? 0) > 0);
    const adopt = scheduler.accepted[1]?.messages[0];
    assert.deepStrictEqual(
      [adopt?.type, adopt?.resource, adopt?.share, adopt?.shareReason],
      ["adopt", "gpu", "shared", "categories"],
      "adopt carries the same resource, share, and shareReason",
    );
    scheduler.accepted[1]?.socket.destroy();

    const holder = await startRun(scheduler, 2, runOptions({ gpu: false }), true, false, reasonedHost);
    assert.deepStrictEqual(
      ["resource" in holder.registration, "share" in holder.registration, "shareReason" in holder.registration],
      [false, false, false],
      "a GPU holder carries none of resource, share, shareReason",
    );
    holder.drop();
    const plain = await startRun(scheduler, 3, runOptions({ gpu: false }), false, false, reasonedHost);
    assert.deepStrictEqual(
      ["resource" in plain.registration, "share" in plain.registration, "shareReason" in plain.registration],
      [false, false, false],
      "a job without a turn carries none of resource, share, shareReason",
    );
    plain.drop();
    const none = new PluginHost([], [], process.cwd(), () => {});
    const bare = await startRun(scheduler, 4, runOptions(), false, true, none);
    assert.deepStrictEqual(
      [bare.registration.resource, "share" in bare.registration, "shareReason" in bare.registration],
      ["gpu", false, false],
      "without plugins: no share or shareReason",
    );
    bare.drop();
    const absent = await startRun(scheduler, 5, runOptions(), false, true, undefined);
    assert.deepStrictEqual(
      ["share" in absent.registration, "shareReason" in absent.registration],
      [false, false],
      "no plugin host: no share or shareReason",
    );
    absent.drop();
    const silentPlugin: QueuePlugin = { name: "silent", apiVersion: PluginApiVersion, classify: () => ({}) };
    const silentHost = new PluginHost([silentPlugin], [undefined], process.cwd(), () => {});
    const silent = await startRun(scheduler, 6, runOptions(), false, true, silentHost);
    assert.deepStrictEqual(
      [silent.registration.share, silent.registration.shareReason],
      ["exclusive", "no-opinion"],
      "plugins that answer no share: exclusive with no-opinion reason",
    );
    silent.drop();
  } finally {
    scheduler.close();
  }
}

/**
 * The asynchronous checkShare hook: asked once, before the first registration, for a turn that classify did not
 * share and that did not ask for --gpu-exclusive; "shared" makes the registration (and the adopt after a scheduler
 * restart) ask for "shared"; a throw, a time out, an invalid value or no answer leaves it exclusive; the next plugin
 * is asked when one answers undefined.
 */
async function checkCheckShare(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  let index = 0;
  try {
    const asked: string[] = [];
    const warnings: string[] = [];
    const hostOf = (
      checkShare: ((command: string) => Promise<unknown>) | undefined,
      classifyShared: boolean | "exclusive" = false,
      extra: QueuePlugin[] = [],
    ): PluginHost => {
      const plugin: QueuePlugin = {
        name: "late",
        apiVersion: PluginApiVersion,
        classify: () =>
          classifyShared === "exclusive" ? { share: "exclusive" } : classifyShared ? { share: "shared" } : {},
        ...(checkShare !== undefined
          ? {
              checkShare: (command: string) => {
                asked.push(command);
                return checkShare(command) as Promise<"shared" | undefined>;
              },
            }
          : {}),
      };
      const host = new PluginHost(
        [plugin, ...extra],
        [undefined, ...extra.map(() => undefined)],
        process.cwd(),
        (text) => warnings.push(text),
      );
      host.checkShareTimeoutMs = 100;
      return host;
    };
    const shareOf = async (plugins: PluginHost, options: RunOptions = runOptions()): Promise<unknown> => {
      const run = await startRun(scheduler, index++, options, false, true, plugins);
      run.drop();
      return run.registration.share;
    };
    const registrationOf = async (plugins: PluginHost, options: RunOptions = runOptions()): Promise<Incoming> => {
      const run = await startRun(scheduler, index++, options, false, true, plugins);
      run.drop();
      return run.registration;
    };

    const legacyStr = await registrationOf(hostOf(() => Promise.resolve("shared")));
    assert.strictEqual(legacyStr.share, "shared", "checkShare shared");
    assert.strictEqual("shareReason" in legacyStr, false, "legacy string answer omits shareReason");
    assert.deepStrictEqual(asked, ["dotnet test X --filter Name~Foo"], "asked with the command, once");
    assert.strictEqual(await shareOf(hostOf(() => Promise.resolve("exclusive"))), "exclusive");
    const noAnswerReg = await registrationOf(hostOf(() => Promise.resolve(undefined)));
    assert.deepStrictEqual([noAnswerReg.share, noAnswerReg.shareReason], ["exclusive", "no-opinion"], "no answer");
    const noHookReg = await registrationOf(hostOf(undefined));
    assert.deepStrictEqual([noHookReg.share, noHookReg.shareReason], ["exclusive", "no-opinion"], "no checkShare hook");

    warnings.length = 0;
    const rejectedReg = await registrationOf(hostOf(() => Promise.reject(new Error("boom"))));
    assert.deepStrictEqual([rejectedReg.share, rejectedReg.shareReason], ["exclusive", "error"], "a rejection");
    const thrownReg = await registrationOf(
      hostOf(() => {
        throw new Error("sync boom");
      }),
    );
    assert.deepStrictEqual([thrownReg.share, thrownReg.shareReason], ["exclusive", "error"], "a throw");
    const timeoutReg = await registrationOf(hostOf(() => new Promise<never>(() => {})));
    assert.deepStrictEqual([timeoutReg.share, timeoutReg.shareReason], ["exclusive", "timeout"], "a time out");
    const invalidReg = await registrationOf(hostOf(() => Promise.resolve("Shared")));
    assert.deepStrictEqual([invalidReg.share, invalidReg.shareReason], ["exclusive", "invalid"], "an invalid value");
    assert.strictEqual(warnings.length, 4, "each of the four says why on one line");
    assert.match(warnings.join("\n"), /checkShare failed: boom.*exclusively/);
    assert.match(warnings.join("\n"), /timed out after 100 ms/);
    assert.match(warnings.join("\n"), /invalid value/);

    // The host itself answers "exclusive" (not undefined) for a failure, a time out and an invalid value, with reason
    const direct = { cwd: ".", worktree: ".", configRoot: ".", shell: "bash" as const, env: {}, log: () => {} };
    assert.deepStrictEqual(await hostOf(() => Promise.reject(new Error("timed out"))).checkShare("c", direct), {
      share: "exclusive",
      reason: "error",
    });
    assert.deepStrictEqual(await hostOf(() => new Promise<never>(() => {})).checkShare("c", direct), {
      share: "exclusive",
      reason: "timeout",
    });
    assert.deepStrictEqual(await hostOf(() => Promise.resolve(true)).checkShare("c", direct), {
      share: "exclusive",
      reason: "invalid",
    });
    assert.strictEqual(await hostOf(() => Promise.resolve(undefined)).checkShare("c", direct), undefined);
    // An answer may carry reason; invalid reason or "shared" on exclusive is dropped while share and stillValid stay
    const sharedReasoned = await registrationOf(hostOf(() => Promise.resolve({ share: "shared", reason: "list:0" })));
    assert.deepStrictEqual([sharedReasoned.share, sharedReasoned.shareReason], ["shared", "list:0"]);
    const exclReasoned = await registrationOf(hostOf(() => Promise.resolve({ share: "exclusive", reason: "list:3" })));
    assert.deepStrictEqual([exclReasoned.share, exclReasoned.shareReason], ["exclusive", "list:3"]);
    const badExclReason = await registrationOf(
      hostOf(() => Promise.resolve({ share: "exclusive", reason: "not-shared" })),
    );
    assert.strictEqual(badExclReason.share, "exclusive");
    assert.strictEqual("shareReason" in badExclReason, false, "exclusive reason containing 'shared' is dropped");
    const badCharsReason = await registrationOf(
      hostOf(() => Promise.resolve({ share: "shared", reason: "bad reason\n" })),
    );
    assert.strictEqual(badCharsReason.share, "shared");
    assert.strictEqual("shareReason" in badCharsReason, false, "invalid characters in reason are dropped");
    // An answer may be an object: a shared one keeps its stillValid; an exclusive one, or one that is no function, drops it
    const valid = (): Promise<boolean> => Promise.resolve(true);
    const kept = await hostOf(() => Promise.resolve({ share: "shared", stillValid: valid })).checkShare("c", direct);
    assert.deepStrictEqual([kept?.share, kept?.reason, kept?.stillValid === valid], ["shared", undefined, true]);
    const legacyObjReg = await registrationOf(hostOf(() => Promise.resolve({ share: "shared", stillValid: valid })));
    assert.strictEqual("shareReason" in legacyObjReg, false, "object answer without reason omits shareReason");
    const dropped = await hostOf(() => Promise.resolve({ share: "exclusive", stillValid: valid })).checkShare(
      "c",
      direct,
    );
    assert.deepStrictEqual([dropped?.share, dropped?.stillValid], ["exclusive", undefined]);
    const noFunction = await hostOf(() => Promise.resolve({ share: "shared", stillValid: 5 })).checkShare("c", direct);
    assert.deepStrictEqual([noFunction?.share, noFunction?.stillValid], ["shared", undefined]);
    // host.stillValid: only exactly true holds; a throw, a time out and any other value do not
    const judge = hostOf(undefined);
    judge.stillValidTimeoutMs = 100;
    for (const [check, expected] of [
      [valid, true],
      [() => Promise.resolve(false), false],
      [() => Promise.resolve(1 as unknown as boolean), false],
      [() => Promise.reject(new Error("no file")), false],
      [() => new Promise<boolean>(() => {}), false],
    ] as const) {
      assert.strictEqual(await judge.stillValid({ share: "shared", stillValid: check }), expected);
    }
    assert.strictEqual(await judge.stillValid({ share: "shared" }), true, "nothing to check: valid");
    asked.length = 0;
    assert.strictEqual(await shareOf(hostOf(() => Promise.resolve("shared"), true)), "shared", "classify shared");
    // A failing or invalid answer ends the asking: a later plugin that would say "shared" is not asked
    const later: QueuePlugin = {
      name: "later",
      apiVersion: PluginApiVersion,
      checkShare: () => Promise.resolve("shared"),
    };
    assert.strictEqual(await shareOf(hostOf(() => Promise.reject(new Error("x")), false, [later])), "exclusive");
    assert.strictEqual(await shareOf(hostOf(() => Promise.resolve("Shared"), false, [later])), "exclusive");
    asked.length = 0;
    assert.strictEqual(
      await shareOf(
        hostOf(() => Promise.resolve("shared")),
        runOptions({ gpuExclusive: true }),
      ),
      "exclusive",
      "--gpu-exclusive wins",
    );
    const afterReg = await registrationOf(
      hostOf(() => Promise.resolve("shared")),
      runOptions({ after: 1 }),
    );
    assert.deepStrictEqual(
      [afterReg.share, afterReg.shareReason],
      ["exclusive", "after"],
      "--after: the predecessor may still build what a list would read",
    );
    const vetoHost = new PluginHost(
      [
        {
          name: "veto",
          apiVersion: PluginApiVersion,
          classify: () => ({ share: "exclusive", shareReason: "env-prefix" }),
          checkShare: () => {
            asked.push("should-not-run");
            return Promise.resolve("shared");
          },
        },
      ],
      [undefined],
      process.cwd(),
      () => {},
    );
    const vetoReg = await registrationOf(vetoHost);
    assert.deepStrictEqual(
      [vetoReg.share, vetoReg.shareReason],
      ["exclusive", "env-prefix"],
      "an explicit exclusive of classify is a veto and keeps its shareReason",
    );
    assert.strictEqual(
      await shareOf(hostOf(() => Promise.resolve("shared"), "exclusive")),
      "exclusive",
      "an explicit exclusive of classify is a veto",
    );
    assert.deepStrictEqual(asked, [], "not asked when classify answered, --gpu-exclusive or --after");
    // Direct protocol sanitizer checks
    assert.strictEqual(sanitizeShareReason("list:0", "shared"), "list:0");
    assert.strictEqual(sanitizeShareReason("shared-foo", "shared"), "shared-foo");
    assert.strictEqual(sanitizeShareReason("a_b-c:1", "exclusive"), "a_b-c:1");
    assert.strictEqual(sanitizeShareReason("x".repeat(64), "exclusive"), "x".repeat(64));
    assert.strictEqual(sanitizeShareReason("", "shared"), undefined);
    assert.strictEqual(sanitizeShareReason("x".repeat(65), "shared"), undefined);
    assert.strictEqual(sanitizeShareReason("not-shared", "exclusive"), undefined);
    assert.strictEqual(sanitizeShareReason("not-shared", undefined), undefined);
    assert.strictEqual(sanitizeShareReason("bad reason", "shared"), undefined);
    assert.strictEqual(sanitizeShareReason("bad(reason)", "shared"), undefined);
    assert.strictEqual(sanitizeShareReason("bad\nreason", "shared"), undefined);
    assert.strictEqual(sanitizeShareReason(42, "shared"), undefined);
    assert.strictEqual(shareReasonField({ share: "exclusive", shareReason: "not-shared" }, "exclusive"), undefined);
    // The share passed counts, not the message's own: undefined is not shared
    assert.strictEqual(shareReasonField({ share: "shared", shareReason: "not-shared" }, undefined), undefined);
    assert.strictEqual(shareReasonField({ share: "shared", shareReason: "not-shared" }, "exclusive"), undefined);
    assert.strictEqual(shareReasonField({ share: "exclusive", shareReason: "shared-foo" }, "shared"), "shared-foo");
    assert.strictEqual(shareReasonField({ shareReason: "env-prefix" }, undefined), "env-prefix");
    const second: QueuePlugin = {
      name: "second",
      apiVersion: PluginApiVersion,
      checkShare: () => Promise.resolve("shared"),
    };
    assert.strictEqual(await shareOf(hostOf(() => Promise.resolve(undefined), false, [second])), "shared", "next");
    const ends: QueuePlugin = { ...second, name: "never", checkShare: () => Promise.reject(new Error("not asked")) };
    assert.strictEqual(
      await shareOf(hostOf(() => Promise.resolve("exclusive"), false, [ends])),
      "exclusive",
      "the first answer ends the asking",
    );

    // A holder (the client inside the lock) and a job without a turn are never asked
    asked.length = 0;
    const holder = await startRun(
      scheduler,
      index++,
      runOptions({ gpu: false }),
      true,
      false,
      hostOf(() => Promise.resolve("shared")),
    );
    holder.drop();
    assert.deepStrictEqual(asked, [], "a GPU holder is not asked");

    // The adopt after a scheduler restart carries the answer without asking again
    const turn = await startRun(
      scheduler,
      index++,
      runOptions(),
      false,
      true,
      hostOf(() => Promise.resolve("shared")),
    );
    assert.strictEqual(turn.registration.share, "shared");
    turn.send(granted(60, "shared"));
    await until("the turn takes the GPU lock", () => turn.host.locks.length === 1);
    turn.drop();
    await until("the turn connects again", () => turn.host.connects.length === 2);
    turn.host.connects[1]?.resolve(await scheduler.connect());
    const reconnected = scheduler.accepted[index];
    index++;
    await until("the re-registration arrives", () => (reconnected?.messages.length ?? 0) > 0);
    assert.deepStrictEqual(
      [reconnected?.messages[0]?.type, reconnected?.messages[0]?.share, asked.length],
      ["adopt", "shared", 1],
      "adopt keeps the share and does not ask again",
    );
    reconnected?.socket.destroy();
  } finally {
    scheduler.close();
  }
}

/**
 * The re-check of a shared answer (ShareAnswer.stillValid): called once the shared turn is granted (not before, and not
 * for a grant the scheduler does not echo as shared), before the lock is taken. When it says no, throws or takes too
 * long, the turn gives the grant back (a "done" that records no run) and queues again as exclusive under a new id; after
 * a lost connection the turn is checked again at its next grant.
 */
async function checkStillValid(assert: AssertModule): Promise<void> {
  // A grant of a scheduler that knows "downgrade" says so
  const modern = (id: number): Record<string, unknown> => ({ ...granted(id, "shared"), downgrade: true });
  const hostFor = (stillValid: () => Promise<boolean>): PluginHost => {
    const plugin: QueuePlugin = {
      name: "fingerprint",
      apiVersion: PluginApiVersion,
      checkShare: () => Promise.resolve({ share: "shared", reason: "list:0", stillValid }),
    };
    const host = new PluginHost([plugin], [undefined], process.cwd(), () => {});
    host.stillValidTimeoutMs = 100;
    return host;
  };
  const withScheduler = async (body: (scheduler: FakeScheduler) => Promise<void>): Promise<void> => {
    const scheduler = new FakeScheduler();
    await scheduler.listen();
    try {
      await body(scheduler);
    } finally {
      scheduler.close();
    }
  };
  const count = (calls: { n: number }, answer: boolean) => (): Promise<boolean> => {
    calls.n++;
    return Promise.resolve(answer);
  };
  // Holds: the lock is taken as shared, after the grant
  await withScheduler(async (scheduler) => {
    const calls = { n: 0 };
    const run = await startRun(scheduler, 0, runOptions(), false, true, hostFor(count(calls, true)));
    assert.deepStrictEqual([run.registration.share, calls.n], ["shared", 0], "not checked while the turn waits");
    run.send(granted(90, "shared"));
    run.send(granted(90, "shared")); // twice: the turn still starts, and is checked, once
    await until("the turn takes the GPU lock", () => run.host.locks.length === 1);
    assert.deepStrictEqual([run.host.locks[0]?.mode, calls.n], ["shared", 1], "checked once, then shared");
    run.drop();
  });
  // Does not hold, throws, times out: the turn asks to be downgraded and, under the same id, waits again as exclusive
  const stale: [string, () => Promise<boolean>][] = [
    ["says no", () => Promise.resolve(false)],
    ["throws", () => Promise.reject(new Error("file gone"))],
    ["takes too long", () => new Promise<boolean>(() => {})],
  ];
  for (const [name, check] of stale) {
    await withScheduler(async (scheduler) => {
      const run = await startRun(scheduler, 0, runOptions(), false, true, hostFor(check));
      run.send({ type: "queued", id: 91, state: "waiting", position: 1 });
      await new Promise((resolve) => setTimeout(resolve, 50));
      run.send(modern(91));
      await until(`the turn asks to be downgraded (${name})`, () =>
        Boolean(scheduler.accepted[0]?.messages.some((message) => message.type === "downgrade")),
      );
      const downgradeMsg = scheduler.accepted[0]?.messages.find((message) => message.type === "downgrade");
      assert.strictEqual(downgradeMsg?.shareReason, "stale", `${name}: downgrade carries shareReason stale`);
      assert.strictEqual(run.host.connects.length, 1, `${name}: the same connection, the same job`);
      assert.strictEqual(run.host.locks.length, 0, `${name}: the lock is not taken`);
      assert.ok(
        !scheduler.accepted[0]?.messages.some((message) => message.type === "done"),
        `${name}: nothing is ended or cancelled`,
      );
      run.send(modern(91)); // the old grant again, before the answer: not started
      await new Promise((resolve) => setTimeout(resolve, 100));
      assert.strictEqual(run.host.locks.length, 0, `${name}: the old grant is not started`);
      run.send({ type: "queued", id: 91, state: "waiting", position: 1 }); // the scheduler's answer
      await new Promise((resolve) => setTimeout(resolve, 50));
      run.send(granted(91)); // granted again, now as an exclusive turn
      await until(`the exclusive turn takes the lock (${name})`, () => run.host.locks.length === 1);
      assert.deepStrictEqual(
        [run.host.locks[0]?.mode, run.host.locks[0]?.turn],
        ["exclusive", 91],
        `${name}: exclusive, under the same id`,
      );
      run.drop();
    });
  }
  // The connection is lost while the downgrade is pending: no grant is ignored for ever; the turn registers again as
  // exclusive under the same id, and the grant that follows (the restored scheduler may still say shared) starts it
  // once, under an exclusive lock
  await withScheduler(async (scheduler) => {
    const run = await startRun(
      scheduler,
      0,
      runOptions(),
      false,
      true,
      hostFor(() => Promise.resolve(false)),
    );
    run.send({ type: "queued", id: 91, state: "waiting", position: 1 });
    await new Promise((resolve) => setTimeout(resolve, 50));
    run.send(modern(91));
    await until("the turn asks to be downgraded", () =>
      Boolean(scheduler.accepted[0]?.messages.some((message) => message.type === "downgrade")),
    );
    run.drop();
    await until("the turn connects again", () => run.host.connects.length === 2);
    run.host.connects[1]?.resolve(await scheduler.connect());
    await until("the second registration arrives", () => (scheduler.accepted[1]?.messages.length ?? 0) > 0);
    const again = scheduler.accepted[1]?.messages[0];
    assert.deepStrictEqual(
      [again?.type, again?.share, again?.shareReason, again?.id],
      ["request", "exclusive", "stale", 91],
      "registered again as exclusive with stale shareReason, under the same id",
    );
    const second = scheduler.accepted[1];
    if (second === undefined) {
      throw new Error("no second connection");
    }
    FakeScheduler.send(second, modern(91)); // the restored scheduler grants it again, still as shared
    await until("the turn takes the lock", () => run.host.locks.length === 1);
    FakeScheduler.send(second, modern(91)); // and once more
    await new Promise((resolve) => setTimeout(resolve, 150));
    assert.deepStrictEqual(
      [run.host.locks.length, run.host.locks[0]?.mode, run.host.locks[0]?.turn],
      [1, "exclusive", 91],
      "started once, exclusively",
    );
    run.drop();
  });
  // A scheduler that does not know "downgrade" (its grant does not say so) is not asked: the grant is given back (a
  // "done" that records no run) and the turn queues again as a new exclusive job; one that refuses is treated the same
  for (const refused of [false, true]) {
    await withScheduler(async (scheduler) => {
      const run = await startRun(
        scheduler,
        0,
        runOptions(),
        false,
        true,
        hostFor(() => Promise.resolve(false)),
      );
      const firstQueuedAt = run.registration.queuedAt;
      run.send({ type: "queued", id: 91, state: "waiting", position: 1 });
      await new Promise((resolve) => setTimeout(resolve, 50));
      run.send(refused ? modern(91) : granted(91, "shared"));
      if (refused) {
        await until("the turn asks to be downgraded", () =>
          Boolean(scheduler.accepted[0]?.messages.some((message) => message.type === "downgrade")),
        );
        // The refusal and, behind it on the same connection, a grant: the connection is replaced by then, so it is not read
        run.send({ type: "error", code: "not-downgradable", message: "no" });
        run.send(granted(91, "shared"));
      }
      await until("the turn connects again", () => run.host.connects.length === 2);
      assert.strictEqual(
        scheduler.accepted[0]?.messages.some((message) => message.type === "downgrade"),
        refused,
        "an older scheduler is not asked",
      );
      assert.strictEqual(run.host.locks.length, 0, "the lock is not taken");
      await until("the grant is given back", () =>
        Boolean(scheduler.accepted[0]?.messages.some((message) => message.type === "done")),
      );
      const given = scheduler.accepted[0]?.messages.find((message) => message.type === "done");
      assert.deepStrictEqual([given?.completed, given?.exitCode, given?.cancelled], [false, 0, true]);
      run.host.connects[1]?.resolve(await scheduler.connect());
      await until("the new registration arrives", () => (scheduler.accepted[1]?.messages.length ?? 0) > 0);
      const again = scheduler.accepted[1]?.messages[0];
      assert.deepStrictEqual(
        [again?.type, again?.resource, again?.share, again?.shareReason, again?.id],
        ["request", "gpu", "exclusive", "stale", 0],
        "queued again as exclusive with stale shareReason, as a new job",
      );
      assert.notStrictEqual(again?.queuedAt, firstQueuedAt, "a new client identity");
      // The old connection has closed by now (the client ended it): that must not start a third connection
      await until("the old connection closes", () => scheduler.accepted[0]?.closed === true);
      await new Promise((resolve) => setTimeout(resolve, 1200));
      assert.strictEqual(run.host.connects.length, 2, "the close of the replaced connection is no lost scheduler");
      assert.strictEqual(run.host.locks.length, 0, "a grant of the replaced connection starts nothing");
      const second = scheduler.accepted[1];
      if (second === undefined) {
        throw new Error("no second connection");
      }
      FakeScheduler.send(second, granted(92, "shared"));
      await until("the exclusive turn takes the lock", () => run.host.locks.length === 1);
      assert.strictEqual(run.host.locks[0]?.mode, "exclusive", "the lock is exclusive");
      run.drop();
    });
  }
  // A grant that is not echoed as shared (an older scheduler) is not checked: the lock is exclusive anyway
  await withScheduler(async (scheduler) => {
    const calls = { n: 0 };
    const run = await startRun(scheduler, 0, runOptions(), false, true, hostFor(count(calls, false)));
    run.send(granted(93));
    await until("the turn takes the GPU lock", () => run.host.locks.length === 1);
    assert.deepStrictEqual([run.host.locks[0]?.mode, calls.n], ["exclusive", 0]);
    run.drop();
  });
  // After a lost connection the waiting turn registers again as shared and is checked at its next grant
  await withScheduler(async (scheduler) => {
    const calls = { n: 0 };
    const run = await startRun(scheduler, 0, runOptions(), false, true, hostFor(count(calls, true)));
    run.drop();
    await until("the turn connects again", () => run.host.connects.length === 2);
    run.host.connects[1]?.resolve(await scheduler.connect());
    await until("the second registration arrives", () => (scheduler.accepted[1]?.messages.length ?? 0) > 0);
    assert.deepStrictEqual([scheduler.accepted[1]?.messages[0]?.share, calls.n], ["shared", 0]);
    const second = scheduler.accepted[1];
    if (second === undefined) {
      throw new Error("no second connection");
    }
    FakeScheduler.send(second, granted(94, "shared"));
    await until("the turn takes the GPU lock", () => run.host.locks.length === 1);
    assert.deepStrictEqual([run.host.locks[0]?.mode, calls.n], ["shared", 1]);
    second.socket.destroy();
  });
}

/**
 * run --gpu with a build step: the share check of the turn (which reads what the build wrote) starts only after the
 * build job has ended, and the turn then registers the command after the split (runGpuTurn, with a fake host).
 */
async function checkBuildBeforeShareCheck(assert: AssertModule): Promise<void> {
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    const order: string[] = [];
    const note = (text: string): number => order.push(text);
    const plugin: QueuePlugin = {
      name: "split",
      apiVersion: PluginApiVersion,
      splitBeforeTurn: (command) => ({
        before: "dotnet build X",
        after: `${command} --no-build`,
        beforeRole: "build, no GPU",
        afterRole: "tests",
      }),
      checkShare: (command) => {
        order.push(`share check of: ${command}`);
        return Promise.resolve({ share: "shared", reason: "list:0" });
      },
    };
    const plugins = new PluginHost([plugin], [undefined], process.cwd(), () => {});
    const host = new FakeHost();
    const context = {
      cwd: process.cwd(),
      worktree: process.cwd(),
      configRoot: process.cwd(),
      shell: "bash" as const,
      env: {},
      log: () => {},
    };
    const done = runGpuTurn(runOptions(), { weight: 1, pin: null, before: null }, host, plugins, context);
    await until("the build job connects", () => host.connects.length === 1);
    host.connects[0]?.resolve(await scheduler.connect());
    await until("the build job registers", () => (scheduler.accepted[0]?.messages.length ?? 0) > 0);
    const build = scheduler.accepted[0];
    if (build === undefined) {
      throw new Error("no build connection");
    }
    FakeScheduler.send(build, granted(80));
    await until("the build command runs", () => host.commands.length === 1);
    assert.strictEqual(host.commands[0]?.command, "dotnet build X");
    await new Promise((resolve) => setTimeout(resolve, 100));
    assert.deepStrictEqual(order, [], "no share check while the build runs, and no turn registered yet");
    assert.strictEqual(host.connects.length, 1, "the turn does not connect while the build runs");
    note("build ended");
    host.commands[0]?.end({ code: 0, signaled: false });
    await until("the turn connects", () => host.connects.length === 2);
    host.connects[1]?.resolve(await scheduler.connect());
    await until("the turn registers", () => (scheduler.accepted[1]?.messages.length ?? 0) > 0);
    assert.deepStrictEqual(
      order,
      ["build ended", "share check of: dotnet test X --filter Name~Foo --no-build"],
      "the share check runs after the build and reads the command after the split",
    );
    const turn = scheduler.accepted[1]?.messages[0];
    assert.deepStrictEqual([turn?.resource, turn?.share, turn?.shareReason], ["gpu", "shared", "list:0"]);
    scheduler.accepted[1]?.socket.destroy();
    void done;
  } finally {
    scheduler.close();
  }
}

/** gpu-lock.js gets --mode shared for a shared lock alone; without --mode it takes every seat. */
function checkGpuLockArguments(assert: AssertModule): void {
  const options = runOptions({ timeoutMinutes: 5 });
  const shared = gpuLockArguments(options, "shared", "inner");
  assert.deepStrictEqual(shared.slice(1), ["--timeout-minutes", "5", "--mode", "shared", "--", "inner"]);
  const exclusive = gpuLockArguments(options, "exclusive", "inner");
  assert.deepStrictEqual(exclusive.slice(1), ["--timeout-minutes", "5", "--", "inner"], "exclusive: no --mode");
}

/** run --gpu-exclusive: a GPU run (--gpu set too) that asks for the GPU exclusively. */
function checkGpuExclusiveFlag(assert: AssertModule): void {
  const options = parseArgs(["run", "--gpu-exclusive", "--", "dotnet test X"]);
  assert.deepStrictEqual([options.gpu, options.gpuExclusive], [true, true], "--gpu-exclusive implies --gpu");
  const plain = parseArgs(["run", "--gpu", "--", "dotnet test X"]);
  assert.deepStrictEqual([plain.gpu, plain.gpuExclusive === true], [true, false]);
}

/**
 * What the plugins say about compiling goes to the scheduler in the registration, for a GPU turn as for a job of slots
 * (`just test --gpu` compiles inside its turn); a command no plugin knows sends nothing.
 */
async function checkCompilesRegistration(assert: AssertModule): Promise<void> {
  const plugin: QueuePlugin = {
    name: "compiles",
    apiVersion: PluginApiVersion,
    compiles: (command) => (command.includes("compile") ? true : command.includes("quiet") ? false : undefined),
  };
  const host = new PluginHost([plugin], [undefined], process.cwd(), () => {});
  const scheduler = new FakeScheduler();
  await scheduler.listen();
  try {
    let index = 0;
    const registered = async (command: string, gpuTurn: boolean): Promise<unknown> => {
      const run = await startRun(scheduler, index++, runOptions({ command, gpu: false }), false, gpuTurn, host);
      run.drop();
      return run.registration.compiles;
    };
    for (const gpuTurn of [true, false]) {
      const kind = gpuTurn ? "a GPU turn" : "a job of slots";
      assert.strictEqual(await registered("just test compile", gpuTurn), true, `${kind} that compiles says so`);
      assert.strictEqual(await registered("just test quiet", gpuTurn), false, `${kind} that does not says so`);
      assert.strictEqual(await registered("just test other", gpuTurn), undefined, `${kind} nobody knows sends nothing`);
    }
  } finally {
    scheduler.close();
  }
}

export const ShareClientChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkTurnShare: (assert) => quietly(() => checkTurnShare(assert)),
  checkOlderSchedulerLock: (assert) => quietly(() => checkOlderSchedulerLock(assert)),
  checkShareRegistrations: (assert) => quietly(() => checkShareRegistrations(assert)),
  checkCheckShare: (assert) => quietly(() => checkCheckShare(assert)),
  checkStillValid: (assert) => quietly(() => checkStillValid(assert)),
  checkBuildBeforeShareCheck: (assert) => quietly(() => checkBuildBeforeShareCheck(assert)),
  checkCompilesRegistration: (assert) => quietly(() => checkCompilesRegistration(assert)),
  checkGpuExclusiveFlag: async (assert) => checkGpuExclusiveFlag(assert),
  checkGpuLockArguments: async (assert) => checkGpuLockArguments(assert),
};
