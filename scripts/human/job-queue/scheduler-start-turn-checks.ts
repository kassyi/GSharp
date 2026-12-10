// Checks of `start <id>` on a waiting GPU turn: the scheduler makes it the next turn of its resource and grants it when
// the resource has room, also while the queue is paused; the server says what a started turn still waits for.
// Run by the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { formatJobId } from "./job-id.ts";
import type { ProbeResult, ResourceSpec } from "./resources.ts";
import { Scheduler, type MemoryHeadroom, type SchedulerJob } from "./scheduler.ts";
import { job } from "./scheduler-checks.ts";
import { until } from "./self-test-client.ts";
import { connectRaw, registration, removeDirectory } from "./self-test-support.ts";
import { JobServer } from "./server.ts";

type AssertModule = typeof Assert;

/** A GPU turn (exclusive unless `share` says shared): arrival order by id. */
const turn = (id: number, share?: "shared"): SchedulerJob =>
  Object.assign(job(id, 1, id), { gpuTurn: true }, share !== undefined ? { share } : {});

const started = (j: SchedulerJob): SchedulerJob => Object.assign(j, { startNow: true });

const ids = (jobs: readonly SchedulerJob[]): number[] => jobs.map((j) => j.id);

/** Paused, the GPU free: a started turn is granted at once and the waiting CPU job is not. */
export function checkStartedTurnWhilePaused(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  s.paused = true;
  const [c, t] = [job(1, 1, 1), turn(2)];
  assert.deepStrictEqual(s.enqueue(c), [], "paused: the CPU job waits");
  assert.deepStrictEqual(s.enqueue(t), [], "paused: the turn waits");
  assert.strictEqual(s.waitFor(t), "paused", "not started: it waits for the pause");
  assert.strictEqual(s.turnWaitsFor(t), undefined, "the GPU is free for it");
  started(t);
  assert.strictEqual(s.waitFor(t), undefined, "started: the next grant takes it");
  assert.deepStrictEqual(ids(s.grant()), [2], "start grants the turn while paused");
  assert.deepStrictEqual(ids(s.waiting), [1], "and nothing else starts");
  assert.strictEqual(s.paused, true, "the queue is still paused");
  assert.notStrictEqual(t.startNow, true, "a granted turn has no start request left");
  assert.strictEqual(s.stateOf("gpu").generation, 1, "a grant ages the probe result, as the turn loop does");
  assert.strictEqual(s.rotation.grants, 1, "and counts for the round-robin");
}

/** Paused, a turn runs: a started turn waits for the GPU, never for the pause, and is granted when the GPU frees. */
export function checkStartedTurnWaitsForGpu(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  const r = turn(1);
  assert.deepStrictEqual(ids(s.enqueue(r)), [1]);
  s.paused = true;
  const [c, t] = [job(2, 1, 2), started(turn(3))];
  s.add(c);
  s.add(t);
  assert.deepStrictEqual(s.grant(), [], "a turn runs: the started turn is not granted");
  assert.strictEqual(s.waitFor(t), "gpu", "it waits for the GPU, not for the pause");
  assert.strictEqual(s.turnWaitsFor(t), "gpu");
  assert.strictEqual(s.waitFor(c), "paused", "the CPU job waits for the pause");
  assert.deepStrictEqual(ids(s.remove(r)), [3], "the GPU frees: the started turn is granted while paused");
  assert.deepStrictEqual(ids(s.waiting), [2], "the CPU job still waits");
  assert.strictEqual(s.paused, true);
}

/** Not paused: a started turn goes before the turns ahead of it; several started ones keep their waiting order. */
export function checkStartedTurnGoesFirst(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  const r = turn(1);
  s.enqueue(r);
  const [a, b, c] = [turn(2), turn(3), turn(4)];
  [a, b, c].forEach((j) => s.add(j));
  started(b);
  assert.strictEqual(s.waitFor(a), "gpu", "a waits behind the started b");
  assert.strictEqual(s.turnWaitsFor(b), "gpu", "b waits while r runs");
  assert.deepStrictEqual(ids(s.remove(r)), [3], "the GPU frees: b is granted before a");
  assert.deepStrictEqual(ids(s.remove(b)), [2], "then the order goes on");
  // Two started turns, the GPU free: the first in waiting order is granted, the other waits for the GPU
  const t = new Scheduler<SchedulerJob>(2, 0, "fifo");
  t.paused = true;
  const [x, y] = [turn(5), turn(6)];
  t.add(x);
  t.add(y);
  started(y);
  started(x);
  assert.strictEqual(t.turnWaitsFor(x), undefined, "the first of them is the next turn");
  assert.strictEqual(t.turnWaitsFor(y), "gpu", "the second waits for the first");
  assert.deepStrictEqual(ids(t.grant()), [5], "waiting order: x, then y waits");
  assert.strictEqual(t.waitFor(y), "gpu");
  assert.deepStrictEqual(ids(t.remove(x)), [6]);
}

const probeSpec = (): ResourceSpec => ({
  name: "gpu",
  slots: 2,
  probe: { argv: ["probe"], min: 3072, timeoutMs: 2000, settleMs: 15000 },
});

/** Paused, a shared turn runs and the resource has a second slot and a probe: a started shared turn gets its probe. */
export function checkStartedSharedTurnProbes(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [probeSpec()]);
  const s1 = turn(1, "shared");
  assert.deepStrictEqual(ids(s.enqueue(s1, 0)), [1]);
  const holder = Object.assign(job(2, 1, 2, true), { turn: 1 });
  assert.deepStrictEqual(ids(s.enqueue(holder, 0)), [2]);
  s.paused = true;
  const s2 = turn(3, "shared");
  s.add(s2);
  assert.deepStrictEqual(s.probeWanted(20000), [], "paused and not started: nothing is measured");
  started(s2);
  assert.deepStrictEqual(s.probeWanted(1000), [], "the running shared turn has not settled yet");
  assert.deepStrictEqual(s.probeWanted(20000), ["gpu"], "started: measured while paused, once settled");
  assert.strictEqual(s.waitFor(s2, 20000), "gpu-memory", "it waits for the probe, not for the pause");
  assert.deepStrictEqual(s.grant(20000), [], "no probe result yet");
  const result: ProbeResult = { ok: true, value: 4000, at: 20000, generation: s.stateOf("gpu").generation };
  s.recordProbe("gpu", result);
  assert.deepStrictEqual(ids(s.grant(20000)), [3], "a passing probe grants it while paused");
}

/** Started shared turns join each other up to the slots of the resource, in one grant, also while paused. */
export function checkStartedSharedTurnsJoin(assert: AssertModule): void {
  const spec: ResourceSpec = { name: "gpu", slots: 2, probe: null };
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [spec]);
  s.paused = true;
  const [a, b, c] = [started(turn(1, "shared")), started(turn(2, "shared")), started(turn(3, "shared"))];
  [a, b, c].forEach((j) => s.add(j));
  assert.deepStrictEqual(ids(s.grant()), [1, 2], "two slots: two started shared turns run, the third waits");
  assert.strictEqual(s.waitFor(c), "gpu");
  assert.deepStrictEqual(ids(s.remove(a)), [3], "a slot frees: the third joins");
}

/** A detached turn and a turn waiting for its predecessor are not granted, started or not. */
export function checkStartedTurnStaysBlocked(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  s.paused = true;
  const away = started(Object.assign(turn(1), { detached: true }));
  const later = started(Object.assign(turn(2), { after: 99 }));
  s.add(away);
  s.add(later);
  assert.deepStrictEqual(s.grant(), [], "neither is granted");
  assert.deepStrictEqual([s.waitFor(away), s.waitFor(later)], ["away", "after"]);
  const free = started(turn(3));
  s.add(free);
  assert.deepStrictEqual(ids(s.grant()), [3], "a blocked turn does not hold up the one behind it");
}

interface Charged extends SchedulerJob {
  charge?: number;
}

/** The memory headroom does not hold a started turn: it is granted on a GPU that is free, over what is left. */
export function checkStartedTurnOverHeadroom(assert: AssertModule): void {
  const headroom: MemoryHeadroom<Charged> = {
    availableMb: () => 10000,
    chargeMb: (j) => j.charge ?? 0,
    outstandingMb: (j) => j.charge ?? 0,
    reserveMb: 1000,
  };
  const make = (extra: Partial<Charged>): Charged => ({ ...turn(2), ...extra }) as Charged;
  for (const paused of [false, true]) {
    const s = new Scheduler<Charged>(4, 0, "fifo", Infinity, undefined, undefined, headroom);
    const running: Charged = Object.assign(job(1, 1, 1), { charge: 6000 });
    assert.deepStrictEqual(s.enqueue(running), [running]);
    s.paused = paused;
    // 10000 - 6000 - 1000 = 3000 is left, and the turn compiles 4000
    const plain = make({ charge: 4000 });
    s.add(plain);
    if (!paused) {
      assert.deepStrictEqual(s.grant(), [], "not started: the headroom holds the turn");
      assert.strictEqual(s.waitFor(plain), "headroom");
    }
    plain.startNow = true;
    assert.strictEqual(s.waitFor(plain), undefined, "started: nothing but the GPU holds it");
    assert.deepStrictEqual(ids(s.grant()), [2], `started (paused ${paused}): granted over the headroom`);
  }
}

/** A scheduler of this process on a free port, its state in `directory`; the grace after a start is over. */
async function startServer(directory: string): Promise<{ server: JobServer; port: number }> {
  const server = new JobServer({
    slots: 2,
    memoryMb: 1e9,
    policy: "fifo",
    port: 0,
    stateDir: directory,
    log: () => {},
  });
  server.scheduler.holdUntil = 0;
  await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
  return { server, port: (server.server.address() as net.AddressInfo).port };
}

/** What start answers for a turn, and what it does: waitsFor names the resource, the settle grants, refusals stay. */
export async function checkStartedTurnOnTheWire(assert: AssertModule): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-self-test-start-turn-"));
  const { server, port } = await startServer(directory);
  try {
    const turnRequest = (command: string, extra: Record<string, unknown> = {}) => ({
      ...registration(command, 1, process.pid),
      gpu: true,
      gpuTurn: true,
      ...extra,
    });
    const ask = async (message: Record<string, unknown>) => {
      const client = await connectRaw(port);
      client.send(message);
      const reply = await client.untilAny(["start-result", "error"]);
      client.close();
      return reply;
    };
    // A turn runs; a second one waits and is started: the answer names the resource, the end of the first grants it
    const first = await connectRaw(port);
    first.send(turnRequest("first"));
    assert.ok((await first.until("granted")) !== null);
    const second = await connectRaw(port);
    second.send(turnRequest("second"));
    const secondId = Number((await second.until("queued"))?.id);
    const answer = await ask({ type: "start", id: secondId });
    assert.deepStrictEqual([answer?.type, answer?.waitsFor], ["start-result", "gpu"], "it waits for the GPU");
    assert.strictEqual(server.find(secondId)?.phase, "waiting");
    first.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await first.until("done-ok")) !== null);
    assert.ok((await second.until("granted")) !== null, "the GPU frees: the started turn is granted");
    first.close();
    second.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await second.until("done-ok")) !== null);
    second.close();

    // Paused, the GPU free: the answer has no waitsFor, the settle grants the turn, and the CPU job still waits
    const pause = await connectRaw(port);
    pause.send({ type: "pause" });
    assert.ok((await pause.until("pause-result")) !== null);
    pause.close();
    const cpu = await connectRaw(port);
    cpu.send(registration("cpu", 1, process.pid));
    const cpuId = Number((await cpu.until("queued"))?.id);
    const third = await connectRaw(port);
    third.send(turnRequest("third"));
    const thirdId = Number((await third.until("queued"))?.id);
    const free = await ask({ type: "start", id: thirdId });
    assert.deepStrictEqual([free?.type, free?.waitsFor], ["start-result", undefined], "the GPU is free for it");
    assert.ok((await third.until("granted")) !== null, "granted while the queue is paused");
    assert.strictEqual(server.find(cpuId)?.phase, "waiting", "the CPU job waits for the resume");
    assert.strictEqual(server.scheduler.paused, true);

    // The refusals stay: a turn whose client is away, and a turn that waits for its predecessor
    const away = await connectRaw(port);
    away.send(turnRequest("away"));
    const awayId = Number((await away.until("queued"))?.id);
    away.close();
    await until("its record is detached", () => server.find(awayId)?.detached === true);
    assert.match(String((await ask({ type: "start", id: awayId }))?.message), /away/);
    const dependent = await connectRaw(port);
    dependent.send(turnRequest("dependent", { after: thirdId }));
    const dependentId = Number((await dependent.until("queued"))?.id);
    assert.match(
      String((await ask({ type: "start", id: dependentId }))?.message),
      new RegExp(`${formatJobId(dependentId)} waits for ${formatJobId(thirdId)} to end`),
    );
    [cpu, third, dependent].forEach((client) => client.close());
  } finally {
    server.stopping = true;
    server.server.close();
    removeDirectory(directory);
  }
}

export const StartTurnChecks: Record<string, (assert: AssertModule) => void> = {
  checkStartedTurnWhilePaused,
  checkStartedTurnWaitsForGpu,
  checkStartedTurnGoesFirst,
  checkStartedSharedTurnProbes,
  checkStartedSharedTurnsJoin,
  checkStartedTurnStaysBlocked,
  checkStartedTurnOverHeadroom,
};

export const StartTurnServerChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkStartedTurnOnTheWire,
};
