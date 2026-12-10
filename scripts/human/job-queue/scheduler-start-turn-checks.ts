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
import { HeadroomDrainMs } from "./constants.ts";
import { job } from "./scheduler-checks.ts";
import { until } from "./self-test-client.ts";
import { connectRaw, registration, removeDirectory, type RawClient } from "./self-test-support.ts";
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
  assert.strictEqual(t.startNow, true, "the mark stays while the turn runs, for a downgrade");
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

/** A started exclusive turn waits while shared turns run; a started shared turn waits while an exclusive one runs. */
export function checkStartedTurnWaitsForTheOtherKind(assert: AssertModule): void {
  const spec: ResourceSpec = { name: "gpu", slots: 2, probe: null };
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [spec]);
  const [shared, exclusive] = [turn(1, "shared"), turn(2)];
  s.enqueue(shared);
  s.paused = true;
  s.add(started(exclusive));
  assert.deepStrictEqual(s.grant(), [], "shared turns run: the started exclusive turn waits");
  assert.strictEqual(s.waitFor(exclusive), "gpu");
  assert.deepStrictEqual(ids(s.remove(shared)), [2], "they end: it is granted, while paused");
  const t = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [spec]);
  const [running, joiner] = [turn(3), turn(4, "shared")];
  t.enqueue(running);
  t.paused = true;
  t.add(started(joiner));
  assert.deepStrictEqual(t.grant(), [], "an exclusive turn runs: the started shared turn waits");
  assert.strictEqual(t.waitFor(joiner), "gpu");
  assert.deepStrictEqual(ids(t.remove(running)), [4], "it ends: the shared turn is granted, while paused");
}

/** A GPU holder that no turn started is exclusive and is granted first in the same grant: the started turn waits. */
export function checkStartedTurnBehindAHolder(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  s.paused = true;
  const [holder, t] = [job(1, 1, 1, true), started(turn(2))];
  s.add(t);
  s.add(holder);
  assert.deepStrictEqual(ids(s.grant()), [1], "the holder is granted at once, and the turn finds the GPU taken");
  assert.strictEqual(s.waitFor(t), "gpu");
  assert.deepStrictEqual(ids(s.remove(holder)), [2], "the holder ends: the turn is granted");
}

/** The place, the move result and the grant agree: a started turn is first of its resource, whatever is moved. */
export function checkStartedTurnKeepsFirstPlace(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo");
  const r = turn(1);
  s.enqueue(r);
  const [a, b] = [turn(2), turn(3)];
  s.add(a);
  s.add(b);
  started(b);
  s.pinFirst(a);
  s.order();
  assert.deepStrictEqual(ids(s.waiting), [3, 2], "a was moved first, but the started b is still ahead of it");
  assert.deepStrictEqual(ids(s.remove(r)), [3], "and b is granted first");
  // move --reset takes the start off
  const t = new Scheduler<SchedulerJob>(2, 0, "fifo");
  const q = turn(4);
  t.enqueue(q);
  const [c, d] = [turn(5), turn(6)];
  t.add(c);
  t.add(d);
  started(d);
  t.order();
  assert.deepStrictEqual(ids(t.waiting), [6, 5]);
  t.resetPlace(d);
  t.order();
  assert.deepStrictEqual(ids(t.waiting), [5, 6], "reset: back to the policy order");
  assert.deepStrictEqual(ids(t.remove(q)), [5]);
  // The reply to start comes before the settle sets the order: it names the turn the next grant takes all the same
  const v = new Scheduler<SchedulerJob>(2, 0, "fifo");
  const [e, f] = [turn(11), started(turn(12))];
  v.add(e);
  v.add(f);
  assert.deepStrictEqual([v.turnWaitsFor(f), v.turnWaitsFor(e)], [undefined, "gpu"], "the started f is the head");
  // The jobs that are no turn of the resource keep their places
  const u = new Scheduler<SchedulerJob>(1, 0, "fifo");
  const [cpu, x, y] = [job(8, 1, 8), turn(9), started(turn(10))];
  [cpu, x, y].forEach((j) => u.add(j));
  u.order();
  assert.deepStrictEqual(ids(u.waiting), [8, 10, 9], "the CPU job stays first, the started turn passes only the turn");
}

/** A started shared turn that is downgraded (it waits again as exclusive) is queued as started again. */
export function checkStartedTurnSurvivesDowngrade(assert: AssertModule): void {
  const spec: ResourceSpec = { name: "gpu", slots: 2, probe: null };
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [spec]);
  s.paused = true;
  const t = started(turn(1, "shared"));
  s.add(t);
  assert.deepStrictEqual(ids(s.grant()), [1]);
  // What the downgrade message does
  s.detach(t);
  t.share = "exclusive";
  s.add(t);
  assert.deepStrictEqual(ids(s.grant()), [1], "granted again while paused: the start was not forgotten");
}

/** During the startup grace nothing is granted: the reply says the turn waits, and no probe is asked for it. */
export function checkStartedTurnInTheStartupGrace(assert: AssertModule): void {
  const s = new Scheduler<SchedulerJob>(2, 0, "fifo", Infinity, [probeSpec()]);
  const s1 = turn(1, "shared");
  s.enqueue(s1, 0);
  s.enqueue(Object.assign(job(2, 1, 2, true), { turn: 1 }), 0);
  s.paused = true;
  const s2 = started(turn(3, "shared"));
  s.add(s2);
  assert.deepStrictEqual(s.probeWanted(20000), ["gpu"], "after the grace: measured");
  s.holdUntil = 100000;
  assert.deepStrictEqual(s.probeWanted(20000), [], "before the end of the grace: nothing is measured");
  assert.strictEqual(s.turnWaitsFor(s2, 20000), "gpu", "and the turn is said to wait for the resource");
  assert.strictEqual(s.turnWaitsFor(s2, 100000), "gpu", "(after it, the probe is still to come)");
  const free = new Scheduler<SchedulerJob>(2, 5000, "fifo");
  const t = started(turn(4));
  free.add(t);
  assert.strictEqual(free.turnWaitsFor(t, 1000), "gpu", "the GPU is free, but nothing is granted yet");
  assert.strictEqual(free.turnWaitsFor(t, 6000), undefined);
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

/** A machine with 10000 MB free and a reserve of 1000: a job is charged its `charge`, and owes all of it while it runs. */
const headroom: MemoryHeadroom<Charged> = {
  availableMb: () => 10000,
  chargeMb: (j) => j.charge ?? 0,
  outstandingMb: (j) => j.charge ?? 0,
  reserveMb: 1000,
};

/** The memory headroom does not hold a started turn: it is granted on a GPU that is free, over what is left. */
export function checkStartedTurnOverHeadroom(assert: AssertModule): void {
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

/**
 * A turn that waited for the machine's free memory and was then started and granted during a pause leaves no wait
 * behind: when it is queued again (a downgrade) and the queue resumes, it does not own a drain that holds the jobs
 * that need no memory.
 */
export function checkStartedTurnLeavesNoHeadroomWait(assert: AssertModule): void {
  const spec: ResourceSpec = { name: "gpu", slots: 2, probe: null };
  const s = new Scheduler<Charged>(4, 0, "fifo", Infinity, [spec], undefined, headroom);
  const running = Object.assign(turn(1, "shared"), { charge: 6000 });
  assert.deepStrictEqual(ids(s.enqueue(running, 1000)), [1]);
  // 10000 - 6000 - 1000 = 3000 is left, and the second shared turn compiles 4000: it waits for the headroom
  const compiling = Object.assign(turn(2, "shared"), { charge: 4000 });
  assert.deepStrictEqual(s.enqueue(compiling, 1000), []);
  assert.strictEqual(s.waitFor(compiling, 1000), "headroom");
  const late = 1000 + HeadroomDrainMs;
  s.setPaused(true, late);
  compiling.startNow = true;
  assert.deepStrictEqual(ids(s.grant(late)), [2], "started during the pause: granted over the headroom");
  // The downgrade: the same object waits again, exclusive, behind the running shared turn
  s.detach(compiling);
  compiling.share = "exclusive";
  s.add(compiling);
  s.setPaused(false, late);
  const cpu = Object.assign(job(3, 1, 3), { charge: 0 });
  assert.deepStrictEqual(
    ids(s.enqueue(cpu, late + 1)),
    [3],
    "the turn waits for the running shared turn, not for the headroom: nothing drains for it",
  );
}

interface Running {
  server: JobServer;
  port: number;
}

/** A scheduler of this process on a free port, its state in `directory`; the grace after a start is over. */
async function startServer(directory: string): Promise<Running> {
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

function stopServer(running: Running): void {
  running.server.stopping = true; // no state file is written while the connections close
  running.server.server.close();
}

async function withQueue(body: (running: Running, directory: string) => Promise<void>): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-self-test-start-turn-"));
  const running = await startServer(directory);
  try {
    await body(running, directory);
  } finally {
    stopServer(running);
    removeDirectory(directory);
  }
}

const turnRequest = (command: string, extra: Record<string, unknown> = {}) => ({
  ...registration(command, 1, process.pid),
  gpu: true,
  gpuTurn: true,
  ...extra,
});

/** One request on a connection of its own, and its answer. */
async function ask(port: number, message: Record<string, unknown>, types = ["start-result", "error"]) {
  const client = await connectRaw(port);
  client.send(message);
  const reply = await client.untilAny(types);
  client.close();
  return reply;
}

/** Queues a turn and returns its client and id. */
async function queueTurn(port: number, command: string, extra: Record<string, unknown> = {}) {
  const client = await connectRaw(port);
  const request = turnRequest(command, extra);
  client.send(request);
  const id = Number((await client.until("queued"))?.id);
  return { client, id, request };
}

const grants = (client: RawClient): number => client.messages.filter((message) => message.type === "granted").length;

/** What start answers for a turn, and what it does: waitsFor names the resource, the settle grants, refusals stay. */
export async function checkStartedTurnOnTheWire(assert: AssertModule): Promise<void> {
  await withQueue(async ({ server, port }) => {
    // A turn runs; a second one waits and is started: the answer names the resource, the end of the first grants it
    const first = await connectRaw(port);
    first.send(turnRequest("first"));
    assert.ok((await first.until("granted")) !== null);
    const second = await queueTurn(port, "second");
    const answer = await ask(port, { type: "start", id: second.id });
    assert.deepStrictEqual([answer?.type, answer?.waitsFor], ["start-result", "gpu"], "it waits for the GPU");
    assert.strictEqual(server.find(second.id)?.phase, "waiting");
    first.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await first.until("done-ok")) !== null);
    assert.ok((await second.client.until("granted")) !== null, "the GPU frees: the started turn is granted");
    first.close();
    second.client.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await second.client.until("done-ok")) !== null);
    second.client.close();

    // Paused, the GPU free: the answer has no waitsFor, the settle grants the turn, and the CPU job still waits
    assert.ok((await ask(port, { type: "pause" }, ["pause-result"])) !== null);
    const cpu = await connectRaw(port);
    cpu.send(registration("cpu", 1, process.pid));
    const cpuId = Number((await cpu.until("queued"))?.id);
    const third = await queueTurn(port, "third");
    const free = await ask(port, { type: "start", id: third.id });
    assert.deepStrictEqual([free?.type, free?.waitsFor], ["start-result", undefined], "the GPU is free for it");
    assert.ok((await third.client.until("granted")) !== null, "granted while the queue is paused");
    assert.strictEqual(server.find(cpuId)?.phase, "waiting", "the CPU job waits for the resume");
    assert.strictEqual(server.scheduler.paused, true);

    // The refusals stay: a turn whose client is away, and a turn that waits for its predecessor
    const away = await queueTurn(port, "away");
    away.client.close();
    await until("its record is detached", () => server.find(away.id)?.detached === true);
    assert.match(String((await ask(port, { type: "start", id: away.id }))?.message), /away/);
    const dependent = await queueTurn(port, "dependent", { after: third.id });
    assert.match(
      String((await ask(port, { type: "start", id: dependent.id }))?.message),
      new RegExp(`${formatJobId(dependent.id)} waits for ${formatJobId(third.id)} to end`),
    );
    [cpu, third.client, dependent.client].forEach((client) => client.close());
  });
}

/** During the startup grace nothing is granted, and the reply says the turn waits for its resource. */
export async function checkStartedTurnReplyInTheGrace(assert: AssertModule): Promise<void> {
  await withQueue(async ({ server, port }) => {
    server.scheduler.holdUntil = Date.now() + 60_000;
    const turn = await queueTurn(port, "turn");
    const answer = await ask(port, { type: "start", id: turn.id });
    assert.deepStrictEqual([answer?.type, answer?.waitsFor], ["start-result", "gpu"], "nothing is granted yet");
    assert.strictEqual(await turn.client.until("granted", 100), null);
    turn.client.close();
  });
}

/** The pause is not told to the client of a started turn; the move result and the grant agree on its place. */
export async function checkStartedTurnPlaceAndPauseNotice(assert: AssertModule): Promise<void> {
  await withQueue(async ({ server, port }) => {
    const running = await queueTurn(port, "running");
    const a = await queueTurn(port, "a");
    const b = await queueTurn(port, "b");
    const other = await queueTurn(port, "other");
    assert.ok((await ask(port, { type: "start", id: b.id }))?.type === "start-result");
    assert.deepStrictEqual(
      (await ask(port, { type: "move", id: a.id, first: true }, ["move-result", "error"]))?.position,
      2,
      "a was moved first, but the started b is ahead of it",
    );
    assert.deepStrictEqual(
      server.scheduler.waiting.slice(0, 2).map((j) => j.id),
      [b.id, a.id],
    );
    // The pause: told to the waiting turns, not to the started one
    assert.ok((await ask(port, { type: "pause" }, ["pause-result"])) !== null);
    assert.ok((await other.client.until("paused")) !== null, "a waiting turn is told of the pause");
    assert.strictEqual(await b.client.until("paused", 150), null, "the started turn is not");
    // reset undoes the start
    const reset = await ask(port, { type: "move", id: b.id, reset: true }, ["move-result", "error"]);
    assert.strictEqual(reset?.position, 2, "back behind a, which was moved first");
    assert.notStrictEqual(server.find(b.id)?.startNow, true);
    running.client.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await running.client.until("done-ok")) !== null);
    assert.strictEqual(await b.client.until("granted", 150), null, "paused, no longer started: nothing is granted");
    [running, a, b, other].forEach((turn) => turn.client.close());
  });
}

/** A started shared turn that is downgraded waits again as an exclusive turn, still started: granted while paused. */
export async function checkStartedTurnDowngradeOnTheWire(assert: AssertModule): Promise<void> {
  await withQueue(async ({ server, port }) => {
    assert.ok((await ask(port, { type: "pause" }, ["pause-result"])) !== null);
    const turn = await queueTurn(port, "shared", { share: "shared" });
    assert.ok((await ask(port, { type: "start", id: turn.id }))?.type === "start-result");
    assert.ok((await turn.client.until("granted")) !== null, "granted while paused");
    turn.client.send({ type: "downgrade", shareReason: "stale" });
    await until("it is granted again", () => grants(turn.client) === 2);
    assert.strictEqual(server.find(turn.id)?.share, "exclusive");
    assert.strictEqual(server.find(turn.id)?.phase, "running");
    turn.client.close();
  });
}

/** A started turn survives a scheduler restart: restored, rebound, it is granted while the queue is still paused. */
export async function checkStartedTurnAcrossARestart(assert: AssertModule): Promise<void> {
  await withQueue(async ({ server, port }, directory) => {
    const first = await queueTurn(port, "first");
    assert.ok((await first.client.until("granted")) !== null);
    assert.ok((await ask(port, { type: "pause" }, ["pause-result"])) !== null);
    const second = await queueTurn(port, "second");
    assert.strictEqual((await ask(port, { type: "start", id: second.id }))?.waitsFor, "gpu");
    server.store.persist();
    const next = await startServer(directory);
    try {
      assert.strictEqual(next.server.store.restore(), "current");
      assert.strictEqual(next.server.scheduler.paused, true, "the pause is restored");
      assert.strictEqual(next.server.find(second.id)?.startNow, true, "and so is the start");
      const first2 = await connectRaw(next.port);
      first2.send({ ...first.request, type: "adopt", id: first.id });
      assert.ok((await first2.until("adopted")) !== null);
      const second2 = await connectRaw(next.port);
      second2.send({ ...second.request, id: second.id });
      const queued = await second2.until("queued");
      assert.ok(queued !== null && queued.paused === undefined, "the rebound client is not told of the pause");
      first2.send({ type: "done", completed: true, exitCode: 0 });
      assert.ok((await first2.until("done-ok")) !== null);
      assert.ok((await second2.until("granted")) !== null, "granted while the queue is paused");
      [first2, second2].forEach((client) => client.close());
    } finally {
      stopServer(next);
    }
    [first.client, second.client].forEach((client) => client.close());
  });
}

export const StartTurnChecks: Record<string, (assert: AssertModule) => void> = {
  checkStartedTurnWhilePaused,
  checkStartedTurnWaitsForGpu,
  checkStartedTurnGoesFirst,
  checkStartedSharedTurnProbes,
  checkStartedSharedTurnsJoin,
  checkStartedTurnStaysBlocked,
  checkStartedTurnOverHeadroom,
  checkStartedTurnLeavesNoHeadroomWait,
  checkStartedTurnWaitsForTheOtherKind,
  checkStartedTurnBehindAHolder,
  checkStartedTurnKeepsFirstPlace,
  checkStartedTurnSurvivesDowngrade,
  checkStartedTurnInTheStartupGrace,
};

export const StartTurnServerChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkStartedTurnOnTheWire,
  checkStartedTurnReplyInTheGrace,
  checkStartedTurnPlaceAndPauseNotice,
  checkStartedTurnDowngradeOnTheWire,
  checkStartedTurnAcrossARestart,
};
