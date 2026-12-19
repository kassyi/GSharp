// Checks of the memory headroom (#2661): the scheduler's grant, backfill and wait reason with a stand-in MemoryHeadroom,
// the charges the server counts (compile memory of a job that compiles, minus what its compiler server has grown), the
// grant and held log lines, and the configuration. Run by the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import {
  DefaultCompilerReserveMb,
  DefaultCompilerUnknownMb,
  HeadroomDrainMs,
  MemoryHeadroomVariable,
} from "./constants.ts";
import { parseArgs, withMemoryHeadroom } from "./cli.ts";
import { validateConfig } from "./config.ts";
import { Scheduler, type Estimate, type MemoryHeadroom, type SchedulerJob } from "./scheduler.ts";
import { job, times } from "./scheduler-checks.ts";
import { connectRaw, registration, removeDirectory } from "./self-test-support.ts";
import { JobServer, machineAvailableMb, type ServeOptions } from "./server.ts";
import type { ServerJob } from "./server-job.ts";
import { formatJobId } from "./job-id.ts";
import type { Policy } from "./constants.ts";
import type * as net from "node:net";

type AssertModule = typeof Assert;

/** A job with the memory it is charged on the machine's free memory. */
interface Charged extends SchedulerJob {
  charge?: number;
}

const charged = (
  id: number,
  weight: number,
  charge: number,
  queuedAt = id,
  estimate: Estimate | null = null,
): Charged => Object.assign(job(id, weight, queuedAt, false, estimate), { charge });

/**
 * A machine for the checks: `state.availableMb` is what it has free (a check changes it between grants, with no event),
 * `state.growth` how far each running job's compiler server has grown, which the job no longer owes.
 */
function machine(availableMb: number, reserveMb = 1000) {
  const state = { availableMb, growth: new Map<number, number>() };
  const headroom: MemoryHeadroom<Charged> = {
    availableMb: () => state.availableMb,
    chargeMb: (other) => other.charge ?? 0,
    outstandingMb: (other) => Math.max(0, (other.charge ?? 0) - (state.growth.get(other.id) ?? 0)),
    reserveMb,
  };
  return { state, headroom };
}

const scheduler = (policy: Policy, headroom?: MemoryHeadroom<Charged>): Scheduler<Charged> =>
  new Scheduler<Charged>(4, 0, policy, Infinity, undefined, undefined, headroom);

/** A job whose charge no free memory covers waits while another runs, and is granted when none does. */
export function checkHeadroomHolds(assert: AssertModule): void {
  const { headroom } = machine(100);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 3000);
  const b = charged(2, 1, 500);
  assert.deepStrictEqual(s.enqueue(a), [a], "nothing runs: it is granted though the machine has less than it takes");
  assert.deepStrictEqual(s.enqueue(b), [], "100 free - 3000 still to take - 1000 reserve leaves nothing for 500");
  assert.strictEqual(s.waitFor(b), "headroom", "and it says what it waits for");
  assert.deepStrictEqual(s.remove(a), [b], "the running job ends: none runs, so the held job is granted");
}

/** Two jobs of one grant: what the first takes is out of the budget when the second is judged. */
export function checkHeadroomSameGrant(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 2000);
  assert.deepStrictEqual(s.enqueue(a), [a]);
  const [b, c] = [charged(2, 1, 4000), charged(3, 1, 4000)];
  s.add(b);
  s.add(c);
  // 10000 free - 2000 still to take - 1000 reserve = 7000: the first takes 4000, 3000 is left for the second
  assert.deepStrictEqual(s.grant(), [b], "the second does not fit what the first left");
  assert.deepStrictEqual(
    s.headroomNotes.get(b),
    { availableMb: 10000, outstandingMb: 2000, reserveMb: 1000, budgetMb: 7000, chargeMb: 4000 },
    "the grant keeps what it saw, for the log line",
  );
  assert.strictEqual(s.headroomNotes.get(a)?.budgetMb, 10000 - 0 - 1000, "the first job saw the whole reading");
  assert.strictEqual(s.waitFor(c), "headroom");
}

/** A job that has grown its compiler server owes less: the next grant counts that. */
export function checkHeadroomGrowth(assert: AssertModule): void {
  const { state, headroom } = machine(9000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 6000);
  const b = charged(2, 1, 3000);
  assert.deepStrictEqual(s.enqueue(a), [a]);
  assert.deepStrictEqual(s.enqueue(b), [], "9000 - 6000 - 1000 = 2000 is less than 3000");
  state.growth.set(a.id, 4000);
  assert.deepStrictEqual(s.grant(), [b], "a owes 2000 now: 9000 - 2000 - 1000 = 6000");
}

/** Backfilling: a later job may not take what the first job needs of the free memory. */
export function checkHeadroomBackfill(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("backfill", headroom);
  const a = charged(1, 2, 0, 0, times(80, 100));
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  // The first job waits for slots (it needs 3, 2 are free) and will need 3000 of the free memory
  const first = charged(2, 3, 3000, 1);
  const eats = charged(3, 1, 6500, 2, times(400, 500));
  const leaves = charged(4, 1, 5000, 3, times(400, 500));
  assert.deepStrictEqual(s.enqueue(first, 1), []);
  assert.deepStrictEqual(s.enqueue(eats, 2), [], "9000 - 6500 leaves 2500: the first job's 3000 would not fit");
  assert.deepStrictEqual(s.enqueue(leaves, 3), [leaves], "9000 - 5000 leaves 4000 for the first job");

  // A first job that takes nothing leaves nothing to keep: the candidate only has to fit now
  const t = scheduler("backfill", machine(10000).headroom);
  t.enqueue(charged(1, 2, 0, 0, times(80, 100)), 0);
  t.enqueue(charged(2, 3, 0, 1), 1);
  const toobig = charged(3, 1, 9500, 2, times(400, 500));
  const fits = charged(4, 1, 8000, 3, times(400, 500));
  assert.deepStrictEqual(t.enqueue(toobig, 2), [], "9500 is more than the 9000 left");
  assert.deepStrictEqual(t.enqueue(fits, 3), [fits], "8000 fits, and the first job takes nothing");
}

/** One backfill pass takes the budget job by job: two jobs that fit alone but not together are not both chosen. */
export function checkHeadroomBackfillTogether(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("backfill", headroom);
  const a = charged(1, 2, 0, 0, times(80, 100));
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  // The first job waits for slots (it needs 3, 2 are free) and takes nothing; 10000 - 1000 = 9000 is the budget
  const first = charged(2, 3, 0, 1);
  const [one, two] = [charged(3, 1, 5000, 2, times(40, 50)), charged(4, 1, 5000, 3, times(40, 50))];
  s.add(first);
  s.add(one);
  s.add(two);
  assert.deepStrictEqual(s.grant(4), [one], "5000 fits 9000, and so does 5000, but not 10000 together");
  assert.strictEqual(s.headroomNotes.get(one)?.budgetMb, 9000, "the first backfilled job saw the whole budget");
  assert.strictEqual(s.waitFor(two, 4), "headroom", "the other one waits for what is left");
}

/** A job with no charge (it does not compile, a GPU turn) is granted whatever is left. */
export function checkHeadroomNoCharge(assert: AssertModule): void {
  const { headroom } = machine(100);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 3000);
  assert.deepStrictEqual(s.enqueue(a), [a]);
  const plain = charged(2, 1, 0);
  assert.deepStrictEqual(s.enqueue(plain), [plain], "a job with no charge needs no free memory");
  const turn = Object.assign(charged(3, 1, 0), { gpuTurn: true });
  assert.deepStrictEqual(s.enqueue(turn), [turn], "a GPU turn that does not compile is charged nothing");
  assert.strictEqual(s.headroomNotes.get(turn)?.chargeMb, 0);
  // A running remote job takes nothing of this machine
  const { headroom: roomy } = machine(2000);
  const t = scheduler("fifo", roomy);
  const local = charged(5, 1, 100);
  t.enqueue(local);
  t.adopt(Object.assign(charged(6, 1, 50000), { remote: "ubuntu" }));
  const next = charged(7, 1, 500);
  assert.deepStrictEqual(t.enqueue(next), [next], "2000 - 100 - 1000 = 900: the remote job's 50000 is not counted");
}

/** Without a headroom, or with plenty of memory, the grants are the ones the slots and the pool make. */
export function checkHeadroomAbsent(assert: AssertModule): void {
  const play = (s: Scheduler<Charged>): number[][] => {
    const jobs = [
      charged(1, 2, 50000, 0, times(80, 100)),
      charged(2, 3, 50000, 1),
      charged(3, 1, 5000, 2, times(400, 500)),
      charged(4, 1, 5000, 3, times(10, 20)),
    ];
    return jobs.map((j) => s.enqueue(j, j.queuedAt).map((granted) => granted.id));
  };
  const without = play(scheduler("backfill"));
  const roomy = play(scheduler("backfill", machine(1e9).headroom));
  assert.deepStrictEqual(without, [[1], [], [3], [4]], "the slots alone decide");
  assert.deepStrictEqual(roomy, without, "plenty of free memory changes nothing");
  assert.notDeepStrictEqual(play(scheduler("backfill", machine(0).headroom)), without, "a machine with none does");
}

/** The free memory grows with no event: the next grant sees it. */
export function checkHeadroomRegrant(assert: AssertModule): void {
  const { state, headroom } = machine(5000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 3000);
  const b = charged(2, 1, 2000);
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  assert.deepStrictEqual(s.enqueue(b, 0), [], "5000 - 3000 - 1000 = 1000 is less than 2000");
  assert.deepStrictEqual(s.grant(5000), [], "nothing changed");
  state.availableMb = 6500;
  assert.deepStrictEqual(s.grant(10000), [b], "6500 - 3000 - 1000 = 2500: the regrant takes it");
}

/** The forecast does not know the free memory of the future: it does not hold a job for it. */
export function checkHeadroomForecast(assert: AssertModule): void {
  const { headroom } = machine(0);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 3000, 0, times(100, 100));
  const b = charged(2, 1, 1000, 1, times(10, 10));
  s.enqueue(a, 1);
  s.enqueue(b, 1);
  assert.strictEqual(s.waitFor(b, 1), "headroom");
  assert.strictEqual(s.forecast(5000).get(b)?.startAt, 5000, "the replay starts it at once, as the slots allow");
}

/**
 * A job that has waited for the machine's free memory for HeadroomDrainMs stops the backfilling behind it, so that the
 * running jobs drain and it is granted alone; a wait that was interrupted starts again.
 */
export function checkHeadroomDrain(assert: AssertModule): void {
  {
    const { state, headroom } = machine(10000);
    const s = scheduler("backfill", headroom);
    // A job that runs for a long time, and takes 6000: 10000 - 6000 - 1000 = 3000 is left
    const a = charged(1, 1, 6000, 0, times(80000, 100000));
    assert.deepStrictEqual(s.enqueue(a, 0), [a]);
    const big = charged(2, 1, 4000, 1);
    assert.deepStrictEqual(s.enqueue(big, 1000), [], "4000 does not fit 3000: it waits, from 1000");
    const early = charged(3, 1, 0, 2, times(10, 20));
    assert.deepStrictEqual(
      s.enqueue(early, 1000 + HeadroomDrainMs - 1),
      [early],
      "before HeadroomDrainMs the job that needs nothing is backfilled",
    );
    const late = charged(4, 1, 0, 3, times(10, 20));
    assert.deepStrictEqual(s.enqueue(late, 1000 + HeadroomDrainMs), [], "at HeadroomDrainMs it is not");
    assert.strictEqual(s.waitFor(late, 1000 + HeadroomDrainMs), "headroom", "and it says what it waits for");
    // The memory is held outside the queue and does not come back; the running jobs end one by one
    state.availableMb = 100;
    assert.deepStrictEqual(s.remove(a, 1000 + HeadroomDrainMs + 1), [], "one job still runs: the big one is not alone");
    assert.deepStrictEqual(
      s.remove(early, 1000 + HeadroomDrainMs + 2),
      [big, late],
      "the running jobs ended: the job that waited is granted alone, ahead of the one that needs nothing",
    );
  }
  {
    // The memory is there while the slots are not: the job waits for slots alone, and that is no drain
    const { state, headroom } = machine(10000);
    const s = scheduler("backfill", headroom);
    const a = charged(1, 1, 6000, 0, times(80000, 100000));
    assert.deepStrictEqual(s.enqueue(a, 0), [a]);
    const big = charged(2, 3, 4000, 1);
    assert.deepStrictEqual(s.enqueue(big, 1000), [], "it waits for the memory alone, from 1000");
    s.adopt(Object.assign(charged(9, 1, 0, 0, times(80000, 100000)), { grantedAt: 1 }));
    state.availableMb = 20000;
    assert.deepStrictEqual(s.grant(2000), [], "the memory is there and the slots are taken: the wait ends");
    const again = 1000 + HeadroomDrainMs;
    state.availableMb = 10000;
    assert.deepStrictEqual(s.grant(again), [], "short of both the memory and the slots: no wait begins");
    const filler = charged(3, 1, 0, 3, times(10, 20));
    assert.deepStrictEqual(s.enqueue(filler, again + 1), [filler], "so the backfilling goes on");
  }
  {
    // Short of the memory and the slots at once: a wait that has begun goes on
    const { state, headroom } = machine(10000);
    const s = scheduler("backfill", headroom);
    const a = charged(1, 1, 6000, 0, times(80000, 100000));
    assert.deepStrictEqual(s.enqueue(a, 0), [a]);
    const big = charged(2, 3, 4000, 1);
    assert.deepStrictEqual(s.enqueue(big, 1000), [], "it waits for the memory alone, from 1000");
    s.adopt(Object.assign(charged(9, 1, 0, 0, times(80000, 100000)), { grantedAt: 1 }));
    assert.deepStrictEqual(s.grant(2000), [], "the slots are taken, and the memory is still short");
    const filler = charged(3, 1, 0, 3, times(10, 20));
    assert.deepStrictEqual(s.enqueue(filler, 1000 + HeadroomDrainMs), [], "the wait went on from 1000: it drains");
    assert.strictEqual(s.waitFor(filler, 1000 + HeadroomDrainMs), "headroom");
    state.availableMb = 20000;
    assert.strictEqual(s.waitFor(filler, 1000 + HeadroomDrainMs), "headroom", "until the job is looked at again");
  }
  {
    // A job that leaves the queue and comes back waits afresh
    const { headroom } = machine(10000);
    const s = scheduler("backfill", headroom);
    const a = charged(1, 1, 6000, 0, times(80000, 100000));
    assert.deepStrictEqual(s.enqueue(a, 0), [a]);
    const big = charged(2, 1, 4000, 1);
    assert.deepStrictEqual(s.enqueue(big, 1000), [], "it waits for the memory, from 1000");
    s.remove(big, 1000 + HeadroomDrainMs);
    assert.deepStrictEqual(s.enqueue(big, 1001 + HeadroomDrainMs), [], "it comes back and waits again");
    const filler = charged(3, 1, 0, 3, times(10, 20));
    assert.deepStrictEqual(s.enqueue(filler, 1002 + HeadroomDrainMs), [filler], "from the start: nothing is held");
  }
}

/**
 * Under hrrn a short job that queues later is ordered ahead of the long one that drains; the drain must not lift
 * (the long job is not looked at while another is first), and the long one is granted alone once the running end.
 */
export function checkHeadroomDrainOrdered(assert: AssertModule): void {
  const { state, headroom } = machine(10000);
  const s = scheduler("hrrn", headroom);
  const a = charged(1, 1, 6000, 0, times(80000, 100000));
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  // 20 minutes typically: it never becomes overdue within the 10 that it drains
  const long = charged(2, 1, 4000, 1000, times(1200, 1500));
  assert.deepStrictEqual(s.enqueue(long, 1000), [], "4000 does not fit 3000: it waits, from 1000");
  const start = 1000 + HeadroomDrainMs;
  const quick = charged(3, 1, 0, start, times(10, 20));
  assert.deepStrictEqual(s.enqueue(quick, start), [], "the drain has begun: a job that needs nothing is not granted");
  // 30 s later its response ratio is 4 against 1.5: by the policy alone it goes first
  assert.deepStrictEqual(s.grant(start + 30000), [], "it is still not granted, whatever the policy says");
  assert.strictEqual(s.waiting[0], long, "the job that drains is first");
  const next = charged(4, 1, 0, start + 30000, times(10, 20));
  assert.deepStrictEqual(s.enqueue(next, start + 30000), [], "nor is a job that queues later");
  // The memory is held outside the queue and does not come back; the running job ends
  state.availableMb = 100;
  const granted = s.remove(a, start + 40000);
  assert.strictEqual(granted[0], long, "nothing runs: the job that waited is granted alone, first");
  assert.deepStrictEqual(granted.map((job) => job.id).sort(), [2, 3, 4], "and the jobs that need nothing follow it");

  // A job that cannot be granted (its client is away) does not drain: nothing is held for it
  const u = scheduler("backfill", machine(10000).headroom);
  u.enqueue(charged(1, 1, 6000, 0, times(80000, 100000)), 0);
  const away = charged(2, 1, 4000, 1000, times(1200, 1500));
  u.enqueue(away, 1000);
  away.detached = true;
  const free = charged(3, 1, 0, start, times(10, 20));
  assert.deepStrictEqual(u.enqueue(free, start), [free], "a job that is away holds up no other");

  // A job a person put first is granted as the person chose, drain or not
  const t = scheduler("hrrn", machine(10000).headroom);
  const b = charged(1, 1, 6000, 0, times(80000, 100000));
  t.enqueue(b, 0);
  t.enqueue(charged(2, 1, 4000, 1000, times(1200, 1500)), 1000);
  const manual = Object.assign(charged(3, 1, 0, start, times(10, 20)), { pin: 1 });
  assert.deepStrictEqual(t.enqueue(manual, start), [manual], "a manual place wins over the drain");
}

/**
 * A job that a person placed (move --before) never owns a drain: it is not promoted, so the jobs held for it would wait
 * for a job that is never looked at. Its wait for the memory is dropped, and the queue runs on.
 */
export function checkHeadroomDrainManual(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 6000);
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  const d = charged(2, 1, 4000, 1000);
  assert.deepStrictEqual(s.enqueue(d, 1000), [], "D waits for the memory alone, from 1000");
  const f = charged(3, 4, 0, 2000);
  const t = charged(4, 1, 0, 3000);
  assert.deepStrictEqual(s.enqueue(f, 2000), [], "F needs every slot");
  assert.deepStrictEqual(s.enqueue(t, 3000), [], "and T waits behind it");
  assert.strictEqual(s.placeBefore(d, t), null);
  s.order(4000);
  assert.deepStrictEqual(
    s.waiting.map((job) => job.id),
    [3, 2, 4],
    "the order is F, D, T",
  );
  const late = 1000 + HeadroomDrainMs + 1;
  assert.deepStrictEqual(s.remove(a, late), [f], "ten minutes on, A ends: D is manual and owns no drain, F is granted");
  // A job that waited for the memory and was then placed by hand loses its wait: placed again by the policy, it starts
  // a new one, and nothing is held for it yet
  const v = scheduler("fifo", machine(10000).headroom);
  v.enqueue(charged(1, 1, 6000), 0);
  const g = charged(2, 1, 4000, 1000);
  assert.deepStrictEqual(v.enqueue(g, 1000), [], "G waits for the memory alone, from 1000");
  const big = charged(3, 4, 0, 2000);
  const last = charged(4, 1, 0, 3000);
  v.enqueue(big, 2000);
  v.enqueue(last, 3000);
  assert.strictEqual(v.placeBefore(g, last), null);
  assert.deepStrictEqual(v.grant(late), [], "ten minutes on, G is placed by hand: its wait is dropped");
  v.resetPlace(g);
  const turn = Object.assign(charged(5, 0, 0, late + 1), { gpuTurn: true });
  assert.deepStrictEqual(v.enqueue(turn, late + 1), [turn], "G drains from now on, not from 1000: a turn runs");
  // A job put first by hand that waits for the memory starts no wait: the jobs behind it are still backfilled
  const u = scheduler("backfill", machine(10000).headroom);
  u.enqueue(charged(1, 1, 6000, 0, times(80000, 100000)), 0);
  const e = Object.assign(charged(2, 1, 4000, 1000, times(1200, 1500)), { pin: 1 });
  assert.deepStrictEqual(u.enqueue(e, 1000), [], "E is first, by hand, and short of the memory");
  const free = charged(3, 1, 0, late, times(10, 20));
  assert.deepStrictEqual(
    u.enqueue(free, late),
    [free],
    "ten minutes on, nothing drains for it: a job that needs nothing runs",
  );
  // Put back to the policy order, it waits from now on, not from the time it was looked at as a manual place
  const w = scheduler("fifo", machine(10000).headroom);
  w.enqueue(charged(1, 1, 6000), 0);
  const h = Object.assign(charged(2, 1, 4000, 1000), { pin: 1 });
  assert.deepStrictEqual(w.enqueue(h, 1000), [], "H is first, by hand, and short of the memory");
  w.resetPlace(h);
  const turn2 = Object.assign(charged(5, 0, 0, late + 1), { gpuTurn: true });
  assert.deepStrictEqual(
    w.enqueue(turn2, late + 1),
    [turn2],
    "H starts a wait when the policy places it: no drain yet",
  );
}

/**
 * The job that drains is promoted together with the jobs a person chained before it (move M --before D): M stays
 * right before D, so D is not started ahead of M.
 */
export function checkHeadroomDrainChain(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("hrrn", headroom);
  const a = charged(1, 1, 6000, 0, times(80000, 100000));
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  const d = charged(2, 1, 4000, 1000, times(1200, 1500));
  assert.deepStrictEqual(s.enqueue(d, 1000), [], "D waits for the memory alone, from 1000");
  const m = charged(3, 4, 0, 1500, times(1200, 1500));
  const f = charged(4, 4, 0, 2000, times(10, 20));
  assert.deepStrictEqual(s.enqueue(m, 1500), [], "M needs every slot");
  assert.deepStrictEqual(s.enqueue(f, 2000), [], "and so does F");
  assert.strictEqual(s.placeBefore(m, d), null);
  s.order(3000);
  assert.deepStrictEqual(
    s.waiting.map((job) => job.id),
    [4, 3, 2],
    "the response ratio puts F first, and M stays right before D",
  );
  const late = 1000 + HeadroomDrainMs + 1;
  assert.deepStrictEqual(s.grant(late), [], "ten minutes on: D drains, and nothing is granted ahead of it");
  assert.deepStrictEqual(
    s.waiting.map((job) => job.id),
    [3, 2, 4],
    "D is first of the free jobs, with M in front of it, and F behind",
  );
}

/**
 * A job that waits for slots alone does not drain: with the memory there, a turn and the jobs that need nothing are
 * granted whatever the time it has waited, and it says "slots", not "headroom".
 */
export function checkHeadroomSlotsOnly(assert: AssertModule): void {
  const { state, headroom } = machine(3000);
  const s = scheduler("hrrn", headroom);
  // A job that takes every slot for a day
  const holder = charged(1, 4, 0, 0, times(80000, 100000));
  assert.deepStrictEqual(s.enqueue(holder, 0), [holder]);
  const j = charged(2, 1, 4000, 1000, times(1200, 1500));
  assert.deepStrictEqual(s.enqueue(j, 1000), [], "short of the memory and of the slots");
  assert.strictEqual(s.waitFor(j, 1000), "slots");
  state.availableMb = 50000;
  assert.deepStrictEqual(s.grant(2000), [], "the memory is back: only the slots hold it");
  for (const offset of [-1, 0, 1, 3600000]) {
    const at = 1000 + HeadroomDrainMs + offset;
    assert.strictEqual(s.waitFor(j, at), "slots", `at ${offset}: it waits for slots, never for headroom`);
  }
  // A job that is short of the memory and of the slots for ten minutes does not drain either
  {
    const { headroom: short } = machine(3000);
    const t = scheduler("hrrn", short);
    assert.deepStrictEqual(t.enqueue(charged(1, 4, 0, 0, times(80000, 100000)), 0).length, 1);
    const waits = charged(2, 1, 4000, 1000, times(1200, 1500));
    assert.deepStrictEqual(t.enqueue(waits, 1000), []);
    const at10 = 1000 + HeadroomDrainMs + 1;
    const free = Object.assign(charged(3, 0, 0, at10), { gpuTurn: true });
    assert.deepStrictEqual(t.enqueue(free, at10), [free], "no wait for the memory began: a turn is granted");
    assert.strictEqual(t.waitFor(waits, at10), "slots");
  }
  const turn = Object.assign(charged(3, 0, 0, 3000), { gpuTurn: true });
  const at = 1000 + HeadroomDrainMs + 1;
  assert.deepStrictEqual(s.enqueue(turn, at), [turn], "ten minutes on, a turn that needs nothing is granted");
  const compiling = Object.assign(charged(4, 0, 4000, at), { gpuTurn: true });
  assert.deepStrictEqual(s.enqueue(compiling, at), [], "a turn that compiles waits for the GPU");
  assert.strictEqual(s.waitFor(compiling, at), "gpu", "behind the turn at the GPU, not for memory");
  assert.deepStrictEqual(
    s.remove(turn, at + 1),
    [compiling],
    "and one that compiles is granted once the GPU is free: the memory is back",
  );
}

/** A turn that compiles keeps the rule of the wait for headroom: it ends when the memory fits, held by the GPU or not. */
export function checkHeadroomTurnClock(assert: AssertModule): void {
  const { state, headroom } = machine(10000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 6000);
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  const turn = Object.assign(charged(2, 0, 4000, 1), { gpuTurn: true });
  assert.deepStrictEqual(s.enqueue(turn, 1000), [], "the turn waits for the memory alone, from 1000");
  const holder = Object.assign(charged(5, 1, 0), { gpu: true });
  assert.deepStrictEqual(s.enqueue(holder, 1500), [holder], "a GPU holder starts at once and holds the GPU");
  state.availableMb = 50000;
  assert.deepStrictEqual(s.grant(2000), [], "the memory fits and the GPU is held: the wait ends");
  state.availableMb = 10000;
  const again = 1000 + HeadroomDrainMs;
  assert.deepStrictEqual(s.remove(holder, again), [], "the GPU is free and the memory is short: a wait begins now");
  const cheap = charged(3, 1, 0, again);
  assert.deepStrictEqual(s.enqueue(cheap, again + 1), [cheap], "so nothing is held yet");
}

/** The time of a pause is not time spent waiting for the free memory. */
export function checkHeadroomDrainPause(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("backfill", headroom);
  const a = charged(1, 1, 6000, 0, times(80000, 100000));
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  assert.deepStrictEqual(s.enqueue(charged(2, 1, 4000, 1), 1000), [], "it waits for the memory, from 1000");
  const pausedAt = 1000 + HeadroomDrainMs - 10;
  s.setPaused(true, pausedAt);
  assert.strictEqual(s.pausedAt, pausedAt);
  const resumedAt = pausedAt + 3600000;
  s.setPaused(false, resumedAt);
  assert.strictEqual(s.pausedAt, 0);
  const filler = charged(3, 1, 0, 3, times(10, 20));
  assert.deepStrictEqual(
    s.enqueue(filler, resumedAt),
    [filler],
    "an hour of pause: it has waited 10 ms short of the 10 min",
  );
  const later = charged(4, 1, 0, 4, times(10, 20));
  assert.deepStrictEqual(s.enqueue(later, resumedAt + 10), [], "and when the 10 minutes are up, it drains");
}

/** The drain holds a job of slots behind a turn that waits for the free memory too long, and the other way round. */
export function checkHeadroomDrainAcrossQueues(assert: AssertModule): void {
  const turnOf = (id: number, charge: number): Charged => Object.assign(charged(id, 0, charge), { gpuTurn: true });
  const waitUntil = (offset: number): number => 1000 + HeadroomDrainMs + offset;
  for (const [offset, held] of [
    [-1, false],
    [0, true],
  ] as const) {
    const label = held ? "after" : "before";
    {
      // A turn that compiles 4000 waits for 3000, from 1000: a job that needs nothing is held behind it when it is old
      const { state, headroom } = machine(10000);
      const s = scheduler("fifo", headroom);
      const a = charged(1, 1, 6000);
      const turn = turnOf(2, 4000);
      assert.deepStrictEqual(s.enqueue(a, 0), [a]);
      assert.deepStrictEqual(s.enqueue(turn, 1000), []);
      const cheap = charged(3, 1, 0);
      assert.deepStrictEqual(s.enqueue(cheap, waitUntil(offset)), held ? [] : [cheap], `${label} HeadroomDrainMs`);
      if (held) {
        assert.strictEqual(s.waitFor(cheap, waitUntil(offset)), "headroom");
        state.availableMb = 100;
        assert.deepStrictEqual(
          s.remove(a, waitUntil(offset) + 1),
          [turn, cheap],
          "nothing runs: the turn, then the job",
        );
      }
    }
    {
      // A job of slots waits for 3000, from 1000: a turn that needs nothing is held behind it when it is old
      const { headroom } = machine(10000);
      const s = scheduler("fifo", headroom);
      const a = charged(1, 1, 6000);
      const big = charged(2, 1, 4000);
      assert.deepStrictEqual(s.enqueue(a, 0), [a]);
      assert.deepStrictEqual(s.enqueue(big, 1000), []);
      const plain = turnOf(3, 0);
      assert.deepStrictEqual(s.enqueue(plain, waitUntil(offset)), held ? [] : [plain], `${label} HeadroomDrainMs`);
      if (held) {
        assert.strictEqual(s.waitFor(plain, waitUntil(offset)), "headroom");
      }
    }
  }
}

/** A GPU turn whose command compiles is held for the free memory like a job of slots; one that does not is not. */
export function checkHeadroomTurn(assert: AssertModule): void {
  const turnOf = (id: number, charge: number): Charged => Object.assign(charged(id, 0, charge), { gpuTurn: true });
  const { state, headroom } = machine(10000);
  const s = scheduler("fifo", headroom);
  const a = charged(1, 1, 6000);
  assert.deepStrictEqual(s.enqueue(a), [a]);
  // 10000 - 6000 - 1000 = 3000 is left
  const compiling = turnOf(2, 4000);
  assert.deepStrictEqual(s.enqueue(compiling), [], "a turn that compiles 4000 is held while 3000 is left");
  assert.strictEqual(s.waitFor(compiling), "headroom", "and it says what it waits for");
  state.availableMb = 20000;
  assert.strictEqual(s.waitFor(compiling), undefined, "the free memory grows: the next grant takes the turn");
  state.availableMb = 10000;
  assert.deepStrictEqual(s.grant(), [], "3000 is left again: the turn waits");
  assert.deepStrictEqual(s.remove(a), [compiling], "no local job runs: the turn is granted alone, though it is short");
  assert.strictEqual(s.headroomNotes.get(compiling)?.chargeMb, 4000);
  // The running turn is a local job: it is not alone for a job that is short, and what it still owes is counted
  const small = charged(3, 1, 500);
  const large = charged(4, 1, 20000);
  assert.deepStrictEqual(s.enqueue(small), [small], "10000 - 4000 - 1000 = 5000 leaves room for 500");
  assert.deepStrictEqual(s.enqueue(large), [], "a turn runs: the large job is not alone");
  assert.strictEqual(s.waitFor(large), "headroom");

  // A GPU holder and a job started by hand are granted at once, whatever is left
  const u = scheduler("fifo", machine(0).headroom);
  const running = charged(1, 1, 3000);
  const holder = Object.assign(charged(2, 1, 9000), { gpu: true });
  const byHand = Object.assign(charged(3, 1, 9000), { startNow: true });
  assert.deepStrictEqual(u.enqueue(running), [running]);
  assert.deepStrictEqual(u.enqueue(holder), [holder], "a GPU holder keeps its immediate grant");
  assert.deepStrictEqual(u.enqueue(byHand), [byHand], "so does a job started by hand");

  // A turn that does not compile is not affected, whatever the machine has free
  const t = scheduler("fifo", machine(0).headroom);
  const busy = charged(1, 1, 3000);
  const plain = turnOf(2, 0);
  assert.deepStrictEqual(t.enqueue(busy), [busy]);
  assert.deepStrictEqual(t.enqueue(plain), [plain], "no charge: granted");
  const next = turnOf(3, 7000);
  assert.deepStrictEqual(t.enqueue(next), [], "the turn after it waits for the GPU first");
  assert.strictEqual(t.waitFor(next), "gpu");
}

/** A stand-in that reads a number the machine cannot give (NaN) owes nothing: the budget stays a number. */
export function checkHeadroomNonFinite(assert: AssertModule): void {
  const { headroom } = machine(10000);
  const s = scheduler("fifo", { ...headroom, outstandingMb: () => Number.NaN });
  const a = charged(1, 1, 100);
  const b = charged(2, 1, 500);
  assert.deepStrictEqual(s.enqueue(a), [a]);
  assert.deepStrictEqual(s.enqueue(b), [b], "an outstanding that is not a number counts as none");
  assert.strictEqual(s.headroomReading()?.outstandingMb, 0);
}

/** The switches of the scheduler's memory headroom: absent from the options it has none; serve gives the machine's. */
export function checkHeadroomSwitch(assert: AssertModule): void {
  const base: ServeOptions = { slots: 1, memoryMb: 1, policy: "fifo", port: 0, stateDir: "" };
  assert.strictEqual(base.availableMb, undefined, "the options of an in-process scheduler carry none");
  assert.ok(Number.isFinite(machineAvailableMb()) && machineAvailableMb() > 0, "the machine's own reading");
  assert.strictEqual(withMemoryHeadroom(base, {}).availableMb, machineAvailableMb, "serve counts it by default");
  assert.strictEqual(withMemoryHeadroom(base, { [MemoryHeadroomVariable]: "1" }).availableMb, machineAvailableMb);
  assert.strictEqual(withMemoryHeadroom(base, { [MemoryHeadroomVariable]: "0" }).availableMb, undefined, "env 0: off");
  assert.strictEqual(
    withMemoryHeadroom({ ...base, noMemoryHeadroom: true }, {}).availableMb,
    undefined,
    "the flag: off",
  );
  assert.strictEqual(parseArgs(["serve", "--no-memory-headroom"]).noMemoryHeadroom, true);
  assert.strictEqual(parseArgs(["serve"]).noMemoryHeadroom, false, "off unless asked for");
}

function withDirectory(run: (directory: string) => Promise<void>): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-headroom-"));
  return run(directory).finally(() => removeDirectory(directory));
}

/** What the server charges a job and counts it still owes, by what its client's plugins said and what was learned. */
export async function checkHeadroomCharges(assert: AssertModule): Promise<void> {
  await withDirectory(async (directory) => {
    const options = { slots: 2, memoryMb: 1e9, policy: "fifo" as const, port: 0, stateDir: directory, log: () => {} };
    assert.strictEqual(
      new JobServer(options).scheduler.headroom,
      undefined,
      "an in-process scheduler has no headroom unless it is given the machine's free memory",
    );
    const server = new JobServer({ ...options, availableMb: () => 100000 });
    const headroom = server.scheduler.headroom as MemoryHeadroom<ServerJob>;
    assert.ok(headroom !== undefined, "the memory headroom is on when the options give the free memory");
    assert.strictEqual(headroom.availableMb(), 100000);
    assert.strictEqual(headroom.reserveMb, DefaultCompilerReserveMb);
    const made = (command: string, extra: Record<string, unknown> = {}): ServerJob =>
      server.createJob(
        { ...registration(command, 1, process.pid), cwd: directory, memoryMb: 100, ...extra },
        1,
        "waiting",
      );
    const unknown = DefaultCompilerUnknownMb;
    assert.strictEqual(headroom.chargeMb(made("ruby a.rb", { compiles: true })), 100 + unknown, "compiles: the guess");
    assert.strictEqual(headroom.chargeMb(made("ruby a.rb", { compiles: false })), 100, "does not compile: the budget");
    assert.strictEqual(headroom.chargeMb(made("ruby a.rb")), 100, "no plugin knew, nothing learned: the budget");
    // A job that does not compile has no compile memory looked up at all
    let lookups = 0;
    const lookup = server.history.compileMemory.bind(server.history);
    Object.assign(server.history, {
      compileMemory: (...args: Parameters<typeof lookup>) => {
        lookups++;
        return lookup(...args);
      },
    });
    headroom.chargeMb(made("ruby a.rb", { compiles: false }));
    assert.strictEqual(lookups, 0, "a plugin that says no: nothing is looked up");
    headroom.chargeMb(made("ruby a.rb", { compiles: true }));
    assert.strictEqual(lookups, 1, "one that says yes: the learned value is");

    // Learned for a command: counted for it and the like of it; for another command only a guess (the largest)
    const learnedCommand = "node scripts/b.js";
    const context = { cwd: directory, worktree: directory };
    server.history.record(learnedCommand, 1000, undefined, 1, context, undefined, 700);
    assert.strictEqual(headroom.chargeMb(made("ruby a.rb")), 100, "the largest learned value is no reason to charge");
    assert.strictEqual(headroom.chargeMb(made("ruby a.rb", { compiles: true })), 100 + 700, "unless it compiles");
    assert.strictEqual(headroom.chargeMb(made(learnedCommand)), 100 + 700, "the command's own value is counted");
    assert.strictEqual(headroom.chargeMb(made("node scripts/other.js")), 100 + 700, "so is that of a similar command");
    assert.strictEqual(headroom.chargeMb(made(learnedCommand, { compiles: false })), 100, "a plugin that says no wins");

    // What a running job still owes: the learned value less how far its server has grown
    const running = made(learnedCommand, { compiles: true });
    assert.strictEqual(headroom.outstandingMb(running), 100 + 700, "no growth seen: all of it");
    const tracker = server.memory.tracker;
    let growth: number | null = 300;
    Object.assign(tracker, { growthMb: () => growth });
    assert.strictEqual(headroom.outstandingMb(running), 100 + 400, "300 of the 700 is in the server already");
    growth = 900;
    assert.strictEqual(headroom.outstandingMb(running), 100, "more growth than learned: the budget remains");

    // The test hosts of the job: what they hold is gone from the free memory, and no more than the budget is taken off
    let taken = 60;
    Object.assign(tracker, { budgetTakenMb: (id: number) => (id === running.id ? taken : 0) });
    assert.strictEqual(headroom.outstandingMb(running), 40, "60 of the budget of 100 is taken");
    growth = 300;
    assert.strictEqual(headroom.outstandingMb(running), 40 + 400, "beside what the compile still takes");
    taken = 500;
    assert.strictEqual(headroom.outstandingMb(running), 400, "hosts over their budget take nothing off the compile");
    assert.strictEqual(headroom.chargeMb(running), 100 + 700, "what a grant takes is the whole of both");
    Object.assign(tracker, { budgetTakenMb: () => 0 });
    growth = 900;

    // A GPU turn is charged when its command compiles (`just test --gpu` is not split), and for nothing else
    const turnOf = (extra: Record<string, unknown>): ServerJob =>
      made(learnedCommand, { gpuTurn: true, memoryMb: 0, ...extra });
    assert.strictEqual(headroom.chargeMb(turnOf({ compiles: true })), 700, "a turn that compiles: its compile memory");
    assert.strictEqual(headroom.chargeMb(turnOf({ compiles: false })), 0, "one that does not compile: nothing");
    assert.strictEqual(headroom.chargeMb(turnOf({})), 0, "one that nobody has classified: nothing, however learned");
    // The command of a running turn registers as a holder, which carries the compile memory from then on
    const turn = server.createJob(
      { ...registration(learnedCommand, 1, process.pid), cwd: directory, gpuTurn: true, compiles: true },
      41,
      "running",
    );
    growth = null;
    assert.strictEqual(headroom.outstandingMb(turn), 700, "a turn that runs alone still owes its compile memory");
    const holder = server.createJob(
      { ...registration(learnedCommand, 1, process.pid), cwd: directory, gpu: true, turn: 41, memoryMb: 100 },
      42,
      "running",
    );
    server.scheduler.running.push(holder);
    assert.strictEqual(headroom.outstandingMb(turn), 0, "its holder runs: the holder owes it");
    server.scheduler.running.pop();
    // Two builds of one worktree share one compiler server: its growth is credited once, not for each of them
    const sharedCommand = "node scripts/c.js";
    server.history.record(sharedCommand, 1000, undefined, 1, context, undefined, 3700);
    const first = server.createJob(
      { ...registration(sharedCommand, 1, process.pid), cwd: directory, memoryMb: 100, compiles: true },
      51,
      "running",
    );
    const second = server.createJob(
      { ...registration(sharedCommand, 1, process.pid), cwd: directory, memoryMb: 100, compiles: true },
      52,
      "running",
    );
    first.grantedAt = 1000;
    second.grantedAt = 2000;
    server.scheduler.running.push(second, first);
    tracker.observe(server.scheduler.running);
    growth = 3000;
    assert.strictEqual(headroom.chargeMb(first), 3800);
    assert.strictEqual(headroom.outstandingMb(first), 800, "the earlier job takes the 3000 of growth");
    assert.strictEqual(headroom.outstandingMb(second), 3800, "the later one gets none: it is the same server");
    assert.strictEqual(
      headroom.outstandingMb(first) + headroom.outstandingMb(second),
      4600,
      "two 3800 charges and 3000 of growth leave 4600 to come, not 1600",
    );
    // The earlier job has no growth to tell (fewer than two samples): the credit goes to the one that has
    Object.assign(tracker, { growthMb: (id: number) => (id === 52 ? 3000 : null) });
    assert.strictEqual(headroom.outstandingMb(second), 800, "the earlier job has none: the later one takes the credit");
    assert.strictEqual(headroom.outstandingMb(first), 3800, "and the earlier owes all of it");
    Object.assign(tracker, { growthMb: () => growth });
    // A build of another worktree has a server of its own: its growth is its own to credit
    const other = server.createJob(
      {
        ...registration(sharedCommand, 1, process.pid),
        cwd: path.join(directory, "other"),
        memoryMb: 100,
        compiles: true,
      },
      53,
      "running",
    );
    other.grantedAt = 3000;
    server.scheduler.running.push(other);
    tracker.observe(server.scheduler.running);
    assert.strictEqual(headroom.outstandingMb(other), 800, "another worktree: its own credit");
    assert.strictEqual(headroom.outstandingMb(first), 800, "and the first worktree's is unchanged");
    server.scheduler.running.pop();
    tracker.observe(server.scheduler.running);
    growth = null;
    assert.strictEqual(headroom.outstandingMb(second), 3800, "no growth known: all of it, for each");
    growth = 3000;
    server.scheduler.running.splice(server.scheduler.running.indexOf(first), 1);
    tracker.observe(server.scheduler.running);
    assert.strictEqual(headroom.outstandingMb(second), 800, "the earlier job ended: the later one has the credit");
    server.scheduler.running.length = 0;
    tracker.observe(server.scheduler.running);

    const remote = made(learnedCommand, { compiles: true });
    remote.remote = "ubuntu";
    assert.strictEqual(headroom.chargeMb(remote), 100, "its worker's memory is not this machine's");
    assert.strictEqual(headroom.outstandingMb(remote), 100);
  });

  await withDirectory(async (directory) => {
    const configPath = path.join(directory, "job-queue.config.json");
    const write = (compilerMemory: object): void =>
      fs.writeFileSync(
        configPath,
        JSON.stringify({ version: 1, entry: "scripts/human/job-queue.js", plugins: [], compilerMemory }),
      );
    const open = (): JobServer =>
      new JobServer({
        slots: 2,
        memoryMb: 1e9,
        policy: "fifo",
        port: 0,
        stateDir: directory,
        configPath,
        availableMb: () => 100000,
        log: () => {},
      });
    write({ grant: false });
    assert.strictEqual(open().scheduler.headroom, undefined, "grant false: the decision as before the headroom");
    write({ reserveMb: 4096 });
    assert.strictEqual(open().scheduler.headroom?.reserveMb, 4096, "the reserve is configured");
  });
}

/** Config compilerMemory.reserveMb and grant: valid values are kept, invalid ones refused. */
export function checkHeadroomConfig(assert: AssertModule): void {
  const config = (compilerMemory: unknown) =>
    validateConfig({ version: 1, entry: "scripts/human/job-queue.js", plugins: [], compilerMemory });
  assert.deepStrictEqual(config({ reserveMb: 0, grant: false }).compilerMemory, { reserveMb: 0, grant: false });
  assert.deepStrictEqual(config({}).compilerMemory, {}, "both are optional");
  for (const bad of [{ reserveMb: -1 }, { reserveMb: "1" }, { reserveMb: Infinity }, { grant: "no" }, { grant: 0 }]) {
    assert.throws(() => config(bad), /compilerMemory\.(reserveMb|grant)/, `refused: ${JSON.stringify(bad)}`);
  }
  const warnings: string[] = [];
  validateConfig(
    { version: 1, entry: "x", plugins: [], compilerMemory: { reserveMb: 1, grant: true, nope: 1 } },
    (message) => warnings.push(message),
  );
  assert.strictEqual(warnings.length, 1, "an unknown key is warned about, the known ones are not");
}

/** The grant line says what the headroom saw; a held job is logged once, not at every regrant. */
export async function checkHeadroomLog(assert: AssertModule): Promise<void> {
  await withDirectory(async (directory) => {
    const lines: string[] = [];
    const server = new JobServer({
      slots: 4,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: directory,
      log: (text) => lines.push(text),
    });
    server.scheduler.holdUntil = 0;
    const state = { availableMb: 3000 };
    server.scheduler.headroom = {
      availableMb: () => state.availableMb,
      chargeMb: (other) => other.memoryMb ?? 0,
      outstandingMb: (other) => other.memoryMb ?? 0,
      reserveMb: 1000,
    };
    await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
    const port = (server.server.address() as net.AddressInfo).port;
    const a = await connectRaw(port);
    const b = await connectRaw(port);
    try {
      a.send({ ...registration("node -e 1 # headroom a", 1, process.pid), memoryMb: 100 });
      const grantedA = await a.until("granted");
      assert.ok(grantedA !== null);
      const lineA = lines.find((line) => line.startsWith(`grant ${formatJobId(Number(grantedA.id))} `)) ?? "";
      assert.match(
        lineA,
        / headroom 2000 MB \(available 3000 MB, outstanding 0 MB, reserve 1000 MB\), charge 100 MB: /,
      );

      b.send({ ...registration("node -e 1 # headroom b", 1, process.pid), memoryMb: 5000 });
      const queued = await b.until("queued");
      assert.ok(queued !== null);
      const idB = Number(queued.id);
      const record = server.find(idB) as ServerJob;
      assert.strictEqual(server.scheduler.waitFor(record), "headroom");
      for (let i = 0; i < 3; i++) {
        server.settle();
      }
      // A change of place with the same reason is told to the client again, but the reason is not logged again
      record.lastPosition = -1;
      server.settle();
      const held = lines.filter((line) => line.startsWith(`held ${formatJobId(idB)} for memory headroom`));
      assert.strictEqual(held.length, 1, `held is logged once: ${JSON.stringify(held)}`);
      assert.match(
        held[0] as string,
        /charge 5000 MB headroom 1900 MB \(available 3000 MB, outstanding 100 MB, reserve 1000 MB\)/,
      );

      state.availableMb = 20000;
      server.settle();
      assert.ok((await b.until("granted")) !== null, "the regrant takes the freed memory");
      const lineB = lines.find((line) => line.startsWith(`grant ${formatJobId(idB)} `)) ?? "";
      assert.match(
        lineB,
        / headroom 18900 MB \(available 20000 MB, outstanding 100 MB, reserve 1000 MB\), charge 5000 MB: /,
      );
    } finally {
      server.stopping = true;
      a.close();
      b.close();
      for (const record of server.records.values()) {
        record.connection?.socket.destroy();
      }
      await new Promise<void>((resolve) => server.server.close(() => resolve()));
    }
  });
}

export const HeadroomChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkHeadroomHolds,
  checkHeadroomSameGrant,
  checkHeadroomGrowth,
  checkHeadroomBackfill,
  checkHeadroomBackfillTogether,
  checkHeadroomNoCharge,
  checkHeadroomAbsent,
  checkHeadroomRegrant,
  checkHeadroomForecast,
  checkHeadroomDrain,
  checkHeadroomDrainOrdered,
  checkHeadroomDrainManual,
  checkHeadroomDrainChain,
  checkHeadroomDrainPause,
  checkHeadroomSlotsOnly,
  checkHeadroomTurnClock,
  checkHeadroomDrainAcrossQueues,
  checkHeadroomTurn,
  checkHeadroomNonFinite,
  checkHeadroomSwitch,
  checkHeadroomCharges,
  checkHeadroomConfig,
  checkHeadroomLog,
};
