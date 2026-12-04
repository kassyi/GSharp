// Unit checks of the job record decisions (server-job-state.ts), run by the self-test beside the scheduler checks, and
// checks of the records against a scheduler in the self-test's own process (JobServerChecks).

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { newMarker } from "./command-marker.ts";
import { CancelledExitCode, ClientGraceMs } from "./constants.ts";
import {
  cancelTargets,
  isSameClient,
  outcomeOfEnd,
  planClose,
  planObservation,
  planRegistration,
  planReport,
  type ClientIdentity,
  type JobFacts,
} from "./server-job-state.ts";
import { JobServer } from "./server.ts";
import { ProcessTable } from "./system.ts";
import { checkRecords, describeJob } from "./server-job.ts";
import { connectRaw, deadPid, registration, removeDirectory } from "./self-test-support.ts";
import { until } from "./self-test-client.ts";

type AssertModule = typeof Assert;

const client: ClientIdentity = { pid: 100, queuedAt: 1000, commandPid: 0, spawnedAt: 0 };

/** A record for the checks: attached, not done, with the client above. */
function facts(phase: JobFacts["phase"], extra: Partial<JobFacts> = {}): JobFacts {
  return {
    ...client,
    phase,
    stub: false,
    detached: false,
    detachedAt: 0,
    provisionalAt: 0,
    done: false,
    completed: false,
    exitCode: null,
    cancelPending: false,
    ...extra,
  };
}

const ended = (completed: boolean, exitCode: number | null, cancelled = false) => ({ completed, exitCode, cancelled });

/** Identity: the pid, the time it queued, and the command when both sides know it. */
export function checkIdentity(assert: AssertModule): void {
  const command = { ...client, commandPid: 7, spawnedAt: 70 };
  assert.strictEqual(isSameClient(client, client), true);
  assert.strictEqual(isSameClient(client, { ...client, pid: 101 }), false, "another pid");
  assert.strictEqual(isSameClient(client, { ...client, queuedAt: 2000 }), false, "a reused pid queued at another time");
  assert.strictEqual(isSameClient(client, { ...client, queuedAt: 0 }), true, "a protocol 2 client sends no queuedAt");
  assert.strictEqual(isSameClient(command, { ...command, commandPid: 8 }), false, "another command");
  assert.strictEqual(isSameClient(command, { ...command, spawnedAt: 71 }), false, "a command started at another time");
  assert.strictEqual(isSameClient(client, command), true, "the record does not know the command yet");
  assert.strictEqual(isSameClient(command, client), true, "the message does not name the command");
  assert.strictEqual(isSameClient(command, { ...command, queuedAt: 0, commandPid: 8 }), false, "no queuedAt: command");
}

/** The end of a job: the client's cancel, a cancel that the command's success crosses, a missing exit code. */
export function checkOutcomeOfEnd(assert: AssertModule): void {
  assert.strictEqual(outcomeOfEnd(ended(true, 0), false), "succeeded");
  assert.strictEqual(outcomeOfEnd(ended(true, 3), false), "failed");
  assert.strictEqual(outcomeOfEnd(ended(false, 0), false), "failed", "stopped early");
  assert.strictEqual(outcomeOfEnd(ended(true, null), false), "lost", "a protocol 2 done");
  assert.strictEqual(outcomeOfEnd(ended(false, CancelledExitCode, true), false), "cancelled", "the client says so");
  assert.strictEqual(outcomeOfEnd(ended(true, 0), true), "succeeded", "a success that crosses the cancel wins");
  assert.strictEqual(outcomeOfEnd(ended(true, 1), true), "cancelled", "the scheduler asked, the command failed");
  assert.strictEqual(outcomeOfEnd(ended(false, null), true), "cancelled");
}

/** request and adopt: every cell of the table in the design. */
export function checkRegistration(assert: AssertModule): void {
  const rebind = (to: "waiting" | "running", resendGrant = false, resendCancel = false) => ({
    kind: "rebind",
    to,
    resendGrant,
    resendCancel,
  });
  for (const type of ["request", "adopt"] as const) {
    assert.deepStrictEqual(planRegistration(type, undefined, undefined, client), { kind: "create" });
    assert.deepStrictEqual(planRegistration(type, undefined, "cancelled", client), { kind: "refuse-cancelled" });
    assert.deepStrictEqual(
      planRegistration(type, undefined, "succeeded", client),
      { kind: "create-as-new-id", finalize: false },
      "a final outcome is never overwritten",
    );
    assert.deepStrictEqual(planRegistration(type, facts("waiting", { stub: true }), undefined, client), {
      kind: "create",
    });
    assert.deepStrictEqual(
      planRegistration(type, facts("running"), undefined, { ...client, queuedAt: 2000 }),
      { kind: "create-as-new-id", finalize: false },
      "another client's record is not touched",
    );
  }
  assert.deepStrictEqual(planRegistration("request", facts("waiting"), undefined, client), rebind("waiting"));
  assert.deepStrictEqual(planRegistration("adopt", facts("waiting"), undefined, client), rebind("running"));
  assert.deepStrictEqual(planRegistration("request", facts("running"), undefined, client), rebind("running", true));
  assert.deepStrictEqual(planRegistration("adopt", facts("running"), undefined, client), rebind("running"));
  assert.deepStrictEqual(planRegistration("adopt", facts("ended"), undefined, client), rebind("running"));
  assert.deepStrictEqual(planRegistration("request", facts("ended"), undefined, client), {
    kind: "create-as-new-id",
    finalize: true,
  });
  assert.deepStrictEqual(
    planRegistration("adopt", facts("running", { cancelPending: true }), undefined, client),
    rebind("running", false, true),
    "a cancel the client may have missed is sent again",
  );
}

/** A closed connection ends a record only on evidence. */
export function checkClose(assert: AssertModule): void {
  assert.strictEqual(planClose(facts("running"), true, true), "ignore", "the stop ended the connection");
  assert.strictEqual(planClose(facts("waiting"), false, true), "detach", "a waiting job keeps its place");
  assert.deepStrictEqual(planClose(facts("waiting"), false, false), { end: "cancelled" }, "its client is gone");
  assert.strictEqual(planClose(facts("running"), false, false), "detach", "held, also without a known command");
  assert.strictEqual(planClose(facts("running", { commandPid: 7, spawnedAt: 70 }), false, false), "detach");
  assert.deepStrictEqual(planClose(facts("running", { cancelPending: true }), false, true), { end: "cancelled" });
  const done = facts("running", { done: true, completed: true, exitCode: 0 });
  assert.deepStrictEqual(planClose(done, false, true), { end: "succeeded" });
  assert.deepStrictEqual(planClose(done, true, true), { end: "succeeded" }, "a done reached the stopping scheduler");
  assert.deepStrictEqual(planClose({ ...done, cancelPending: true }, false, true), { end: "succeeded" });
  assert.deepStrictEqual(planClose(facts("waiting", { done: true, exitCode: 3 }), false, true), { end: "cancelled" });
  assert.strictEqual(planClose(facts("ended", { detached: true }), false, true), "ignore");
}

/** What the processes of a detached record say. */
export function checkObservation(assert: AssertModule): void {
  const now = 1_000_000;
  const detached = { detached: true, detachedAt: now - 1000, provisionalAt: now - 1000 };
  const late = { detached: true, detachedAt: now - ClientGraceMs, provisionalAt: now - ClientGraceMs };
  const alive = { clientAlive: true, commandAlive: true };
  const gone = { clientAlive: true, commandAlive: false };
  const seen = (clientAlive: boolean, commandAlive: boolean | null) => ({ clientAlive, commandAlive });
  // waiting
  assert.strictEqual(planObservation(facts("waiting", detached), alive, now), "keep");
  assert.deepStrictEqual(planObservation(facts("waiting", detached), seen(false, null), now), { finalize: "lost" });
  assert.deepStrictEqual(planObservation(facts("waiting", late), alive, now), { finalize: "lost" }, "grace over");
  assert.strictEqual(planObservation(facts("waiting", { ...detached, stub: true }), seen(false, null), now), "keep");
  assert.deepStrictEqual(planObservation(facts("waiting", { ...late, stub: true }), seen(false, null), now), {
    finalize: "lost",
  });
  // running with a known command
  const command = { commandPid: 7, spawnedAt: 70 };
  assert.strictEqual(planObservation(facts("running", { ...detached, ...command }), alive, now), "keep");
  assert.strictEqual(
    planObservation(facts("running", { ...late, ...command }), seen(false, null), now),
    "keep",
    "a process table that could not be read counts as alive",
  );
  assert.deepStrictEqual(
    planObservation(facts("running", { ...detached, ...command }), gone, now),
    { freeSlots: true, final: false },
    "the client may still report",
  );
  assert.deepStrictEqual(
    planObservation(facts("running", { ...detached, ...command }), seen(false, false), now),
    { freeSlots: true, final: true },
    "nobody can report any more",
  );
  // running without a known command
  assert.strictEqual(planObservation(facts("running", detached), seen(true, false), now), "keep");
  assert.deepStrictEqual(planObservation(facts("running", detached), seen(false, false), now), {
    freeSlots: true,
    final: true,
  });
  assert.deepStrictEqual(planObservation(facts("running", late), seen(true, false), now), {
    freeSlots: true,
    final: true,
  });
  // provisional
  assert.strictEqual(planObservation(facts("ended", detached), seen(true, false), now), "keep");
  assert.deepStrictEqual(planObservation(facts("ended", detached), seen(false, false), now), { finalize: "lost" });
  assert.deepStrictEqual(
    planObservation(facts("ended", late), seen(true, false), now),
    { finalize: "lost" },
    "a provisional outcome becomes final after the grace",
  );
}

/** A report ends a held or provisional record, never a final outcome or another client's record. */
export function checkReport(assert: AssertModule): void {
  const success = ended(true, 0);
  const reporter = { pid: client.pid, queuedAt: client.queuedAt };
  assert.strictEqual(planReport(undefined, "failed", reporter, success), "ignore", "final is final");
  assert.strictEqual(planReport(facts("ended"), "lost", reporter, success), "ignore");
  assert.deepStrictEqual(planReport(undefined, undefined, reporter, success), { end: "succeeded" });
  assert.deepStrictEqual(
    planReport(facts("ended", { detached: true }), undefined, reporter, success),
    { end: "succeeded" },
    "the report replaces a provisional lost",
  );
  assert.deepStrictEqual(planReport(facts("running", { detached: true }), undefined, reporter, success), {
    end: "succeeded",
  });
  assert.deepStrictEqual(planReport(facts("running", { cancelPending: true }), undefined, reporter, ended(true, 1)), {
    end: "cancelled",
  });
  assert.strictEqual(planReport(facts("waiting"), undefined, reporter, success), "ignore", "a job that never ran");
  assert.strictEqual(
    planReport(facts("running"), undefined, { pid: client.pid, queuedAt: 2000 }, success),
    "ignore",
    "another client's record",
  );
  assert.deepStrictEqual(
    planReport(facts("running"), undefined, { pid: 0, queuedAt: 0 }, ended(true, 2)),
    { end: "failed" },
    "an older client sends no identity",
  );
}

/** A cancel of a GPU holder reaches the --gpu run that started it, and a cancel of the run reaches its holder. */
export function checkCancelTargets(assert: AssertModule): void {
  const turn = { id: 1, turn: null };
  const holder = { id: 2, turn: 1 };
  const other = { id: 3, turn: null };
  const older = { id: 4, turn: null }; // a holder of an older client names no turn
  const all = [turn, holder, other, older];
  assert.deepStrictEqual(cancelTargets([holder], all), [holder, turn]);
  assert.deepStrictEqual(cancelTargets([turn], all), [turn, holder], "a turn reaches the holder it started");
  assert.deepStrictEqual(cancelTargets([holder, turn], all), [holder, turn], "no job twice");
  assert.deepStrictEqual(cancelTargets([older], all), [older]);
}

export const JobStateChecks: Record<string, (assert: AssertModule) => void> = {
  checkIdentity,
  checkOutcomeOfEnd,
  checkRegistration,
  checkClose,
  checkObservation,
  checkReport,
  checkCancelTargets,
};

/**
 * Runs `body` against a scheduler in this process (no timers, no restore; nothing is held back), so that a check can
 * read its records between the messages it sends.
 */
async function withServer(slots: number, body: (server: JobServer, port: number) => Promise<void>): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-self-test-server-"));
  const server = new JobServer({ slots, memoryMb: 1e9, policy: "fifo", port: 0, stateDir: directory, log: () => {} });
  server.scheduler.holdUntil = 0;
  await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
  const port = (server.server.address() as net.AddressInfo).port;
  try {
    await body(server, port);
  } finally {
    server.stopping = true; // no state file is written while the connections close
    server.server.close();
    removeDirectory(directory);
  }
}

/** One record per id: the records follow the jobs through queue, grant and end, and the invariant holds throughout. */
export async function checkRecordsFollowTheJobs(assert: AssertModule): Promise<void> {
  await withServer(1, async (server, port) => {
    const holds = (when: string): void => assert.strictEqual(checkRecords(server), null, when);
    const a = await connectRaw(port);
    a.send(registration("A", 1, process.pid));
    const granted = await a.until("granted");
    assert.ok(granted !== null);
    const aId = Number(granted.id);
    assert.deepStrictEqual([server.find(aId)?.phase, server.find(aId)?.detached], ["running", false]);
    holds("A runs");
    const b = await connectRaw(port);
    b.send(registration("B", 1, process.pid));
    const queued = await b.until("queued");
    assert.ok(queued !== null);
    const bId = Number(queued.id);
    assert.strictEqual(server.find(bId)?.phase, "waiting");
    holds("B waits");
    a.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await a.until("done-ok")) !== null && (await b.until("granted")) !== null);
    assert.deepStrictEqual([server.find(aId), server.outcomes.get(aId)], [undefined, "succeeded"]);
    assert.strictEqual(server.find(bId)?.phase, "running");
    holds("A ended, B runs");
    b.send({ type: "done", completed: true, exitCode: 2 });
    assert.ok((await b.until("done-ok")) !== null);
    assert.deepStrictEqual([server.records.size, server.outcomes.get(bId)], [0, "failed"]);
    holds("both ended");
    a.close();
    b.close();
  });
}

/** An observation read before the record was re-bound is not applied: the record stays bound and running. */
export async function checkObservationEpoch(assert: AssertModule): Promise<void> {
  await withServer(2, async (server, port) => {
    const requestA = registration("A", 1, process.pid);
    const a = await connectRaw(port);
    a.send(requestA);
    const granted = await a.until("granted");
    assert.ok(granted !== null);
    const job = server.find(Number(granted.id));
    assert.ok(job !== undefined);
    const command = { commandPid: deadPid(), spawnedAt: Date.now() };
    a.send({ type: "started", ...command });
    a.close();
    await until("A is detached", () => job.detached);
    const epoch = job.epoch;
    const back = await connectRaw(port);
    back.send({ ...requestA, type: "adopt", id: job.id, ...command });
    assert.strictEqual((await back.until("adopted"))?.id, job.id);
    server.observer.apply([{ job, epoch, seen: { clientAlive: true, commandAlive: false } }], Date.now());
    assert.deepStrictEqual([job.phase, job.detached, server.find(job.id) === job], ["running", false, true]);
    assert.strictEqual(checkRecords(server), null);
    back.close();
  });
}

/**
 * A cancel that is still stopping an orphan's command (the marker search awaits) claims the job: an observation that
 * sees the dead client and no process of the command in that time does not end it as lost, so the outcome is
 * "cancelled" and the cancel reports the id. Forced: the observation is applied between the start of the cancel and
 * its end.
 */
export async function checkObserverSparesCancelledOrphan(assert: AssertModule): Promise<void> {
  await withServer(2, async (server, port) => {
    const a = await connectRaw(port);
    a.send(registration("A", 1, deadPid()));
    const granted = await a.until("granted");
    assert.ok(granted !== null);
    const job = server.find(Number(granted.id));
    assert.ok(job !== undefined);
    a.send({ type: "started", commandPid: deadPid(), spawnedAt: Date.now(), mark: newMarker(port, job.id) });
    a.close();
    await until("A is detached", () => job.detached && job.mark !== undefined);
    const cancelling = server.cancel([job]); // claims the job before its first wait
    server.observer.apply([{ job, epoch: job.epoch, seen: { clientAlive: false, commandAlive: false } }], Date.now());
    assert.deepStrictEqual(
      [job.phase, server.outcomes.has(job.id)],
      ["running", false],
      "the observer leaves a job that a cancel is stopping",
    );
    assert.deepStrictEqual(await cancelling, [job.id], "the cancel reports the job");
    assert.strictEqual(server.outcomes.get(job.id), "cancelled", "and its outcome is cancelled, not lost");
    assert.strictEqual(job.cancelling, 0, "the claim is released");
    assert.strictEqual(checkRecords(server), null);
  });
}

/** Overlapping cancels of one orphan each hold a claim: the first to end does not release the other's. */
export async function checkOverlappingCancelsKeepTheClaim(assert: AssertModule): Promise<void> {
  await withServer(2, async (server, port) => {
    const a = await connectRaw(port);
    a.send(registration("A", 1, deadPid()));
    const granted = await a.until("granted");
    assert.ok(granted !== null);
    const job = server.find(Number(granted.id));
    assert.ok(job !== undefined);
    a.send({ type: "started", commandPid: deadPid(), spawnedAt: Date.now(), mark: newMarker(port, job.id) });
    a.close();
    await until("A is detached", () => job.detached && job.mark !== undefined);
    const first = server.cancel([job]);
    const second = server.cancel([job]);
    assert.strictEqual(job.cancelling, 2, "each cancel holds a claim");
    await first;
    await second;
    assert.strictEqual(job.cancelling, 0, "and releases only its own");

    // The window after the first cancel has ended while the second is still stopping: the claim of the second stands, and
    // an observation in that window does not end the job as lost. Forced with a search that fails for the first caller
    // and waits for the second (so the first cancel ends without having cancelled the job).
    const b = await connectRaw(port);
    b.send(registration("B", 1, deadPid()));
    const grantedB = await b.until("granted");
    assert.ok(grantedB !== null);
    const orphan = server.find(Number(grantedB.id));
    assert.ok(orphan !== undefined);
    b.send({ type: "started", commandPid: deadPid(), spawnedAt: Date.now(), mark: newMarker(port, orphan.id) });
    b.close();
    await until("B is detached", () => orphan.detached && orphan.mark !== undefined);
    const realSearch = ProcessTable.killMarked;
    let searches = 0;
    let release: () => void = () => {};
    ProcessTable.killMarked = (() => {
      searches++;
      return searches === 1
        ? Promise.reject(new Error("a probe of a failing search"))
        : new Promise<void>((resolve) => (release = resolve));
    }) as typeof ProcessTable.killMarked;
    try {
      const settled = [server.cancel([orphan]), server.cancel([orphan])].map((cancel) =>
        cancel.then(
          (ids) => ({ failed: false, ids }),
          () => ({ failed: true, ids: [] as number[] }),
        ),
      );
      await until("both cancels reached the search", () => searches === 2);
      const ended = await Promise.race(settled);
      assert.strictEqual(ended.failed, true, "the cancel whose search failed has ended");
      assert.strictEqual(orphan.cancelling, 1, "the other cancel still holds its claim");
      server.observer.apply(
        [{ job: orphan, epoch: orphan.epoch, seen: { clientAlive: false, commandAlive: false } }],
        Date.now(),
      );
      assert.deepStrictEqual(
        [orphan.phase, server.outcomes.has(orphan.id)],
        ["running", false],
        "an observation in that window does not end the job as lost",
      );
      release();
      const results = await Promise.all(settled);
      assert.deepStrictEqual(
        results.map((result) => result.ids),
        results.map((result) => (result.failed ? [] : [orphan.id])),
        "the other cancel cancels the job",
      );
      assert.strictEqual(server.outcomes.get(orphan.id), "cancelled");
      assert.strictEqual(orphan.cancelling, 0);
    } finally {
      ProcessTable.killMarked = realSearch;
    }
  });
}

/** An adopt that reports another marker than the record holds replaces it: the command carries what the client says. */
export async function checkAdoptTakesTheReportedMark(assert: AssertModule): Promise<void> {
  await withServer(2, async (server, port) => {
    const requestA = registration("A", 1, process.pid);
    const a = await connectRaw(port);
    a.send(requestA);
    const granted = await a.until("granted");
    assert.ok(granted !== null);
    const job = server.find(Number(granted.id));
    assert.ok(job !== undefined);
    const command = { commandPid: deadPid(), spawnedAt: Date.now() };
    const stale = newMarker(port, job.id);
    const reported = newMarker(port, job.id);
    a.send({ type: "started", ...command, mark: stale });
    a.close();
    await until("A is detached", () => job.detached && job.mark === stale);
    const back = await connectRaw(port);
    back.send({ ...requestA, type: "adopt", id: job.id, ...command, mark: reported });
    assert.strictEqual((await back.until("adopted"))?.id, job.id);
    assert.strictEqual(job.mark, reported, "the marker the adopt reports replaces the stale one");
    back.close();
  });
}

/**
 * A re-registration and the close of the old connection commute: whichever reaches the scheduler first, the record
 * ends up bound to the new connection, in the same place, with the same slots.
 */
export async function checkCloseCommutes(assert: AssertModule): Promise<void> {
  const outcomeOf = async (phase: "waiting" | "running", closeFirst: boolean): Promise<unknown[]> => {
    let result: unknown[] = [];
    await withServer(1, async (server, port) => {
      const holder = await connectRaw(port);
      if (phase === "waiting") {
        holder.send(registration("holder", 1, process.pid));
        assert.ok((await holder.until("granted")) !== null);
      }
      const requestA = registration("A", 1, process.pid);
      const a = await connectRaw(port);
      a.send(requestA);
      const first = await a.until(phase === "waiting" ? "queued" : "granted");
      assert.ok(first !== null);
      const id = Number(first.id);
      const back = await connectRaw(port);
      const again = { ...requestA, id, type: phase === "waiting" ? "request" : "adopt" };
      if (closeFirst) {
        a.close();
        await until("A is detached", () => server.find(id)?.detached === true);
        back.send(again);
      } else {
        back.send(again);
        await a.closed; // the scheduler ends the old connection; its close arrives after the re-registration
      }
      assert.ok((await back.until(phase === "waiting" ? "queued" : "adopted")) !== null);
      await new Promise((resolve) => setTimeout(resolve, 100)); // a late close would be handled by now
      const job = server.find(id);
      result = [job?.id, job?.phase, job?.detached, job?.connection?.socket.destroyed, server.scheduler.used];
      result.push(server.records.size, checkRecords(server));
      [holder, back].forEach((c) => c.close());
    });
    return result;
  };
  for (const phase of ["waiting", "running"] as const) {
    const closeFirst = await outcomeOf(phase, true);
    assert.deepStrictEqual(closeFirst.slice(1, 4), [phase, false, false], `${phase}: bound to the new connection`);
    assert.deepStrictEqual(await outcomeOf(phase, false), closeFirst, `${phase}: both orders end the same`);
  }
}

/** A final outcome survives a re-registration under its id, and a late report. */
export async function checkFinalOutcomeStays(assert: AssertModule): Promise<void> {
  await withServer(2, async (server, port) => {
    server.recordOutcome(50, "succeeded");
    server.recordOutcome(51, "failed");
    server.nextId = 52;
    const c = await connectRaw(port);
    c.send({ ...registration("again", 1, process.pid), id: 50 });
    const queued = await c.until("queued");
    assert.ok(queued !== null && queued.id !== 50, "a new id, not the one that has a final outcome");
    const report = await connectRaw(port);
    report.send({ type: "report", id: 51, completed: true, exitCode: 0 });
    assert.ok((await report.until("reported")) !== null);
    assert.deepStrictEqual(
      [server.outcomes.get(50), server.outcomes.get(51)],
      ["succeeded", "failed"],
      "final outcomes are never overwritten",
    );
    assert.strictEqual(checkRecords(server), null);
    [c, report].forEach((x) => x.close());
  });
}

/**
 * start refuses a waiting record whose client is away (nobody would receive the grant). A start is kept in the state
 * file with the other placement fields; a restored record that carries one is still not granted while detached. The
 * chat that queued a job (session) is shown by status and kept across a restart; a job without one has none.
 */
export async function checkStartAndRestore(assert: AssertModule): Promise<void> {
  await withServer(1, async (server, port) => {
    const holder = await connectRaw(port);
    holder.send(registration("holder", 1, process.pid));
    const holderGrant = await holder.until("granted");
    assert.ok(holderGrant !== null);
    const away = await connectRaw(port);
    away.send({ ...registration("away", 1, process.pid), session: "chat-1" });
    const awayId = Number((await away.until("queued"))?.id);
    away.close();
    await until("its record is detached", () => server.find(awayId)?.detached === true);
    const refused = await connectRaw(port);
    refused.send({ type: "start", id: awayId });
    assert.match(String((await refused.until("error"))?.message), /away/, "start refuses a job whose client is away");
    const record = server.find(awayId);
    assert.ok(record !== undefined && record.startNow !== true && record.phase === "waiting");
    const holderRecord = server.find(Number(holderGrant.id));
    assert.deepStrictEqual(
      [describeJob(record).session, holderRecord && describeJob(holderRecord).session],
      ["chat-1", undefined],
    );
    // The flag as a start leaves it (it lives until the settle of its event), saved and restored with the record
    record.startNow = true;
    server.store.persist();
    const next = new JobServer({
      slots: 1,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: path.dirname(server.store.path),
      log: () => {},
    });
    assert.strictEqual(next.store.restore(), "current");
    const restored = next.find(awayId);
    assert.deepStrictEqual([restored?.startNow, restored?.detached, restored?.phase], [true, true, "waiting"]);
    assert.strictEqual(restored?.session, "chat-1", "the chat of a job survives a restart");
    next.scheduler.holdUntil = 0;
    const granted = next.scheduler.grant();
    assert.ok(restored !== undefined && !granted.includes(restored), "not granted while its client is away");
    [holder, refused].forEach((c) => c.close());
  });
}

/**
 * pause and resume on a scheduler in this process: the waiting clients are told once, a client that queues while
 * paused is told in its "queued", a freed slot is not taken, status shows the pause, the state file keeps it (a
 * restored scheduler is paused too), and resume grants the waiting jobs in their order.
 */
export async function checkPauseAndRestore(assert: AssertModule): Promise<void> {
  await withServer(1, async (server, port) => {
    const a = await connectRaw(port);
    a.send(registration("A", 1, process.pid));
    const aId = Number((await a.until("granted"))?.id);
    const b = await connectRaw(port);
    b.send(registration("B", 1, process.pid));
    assert.strictEqual((await b.until("queued"))?.paused, undefined, "not paused yet: no pause in its queued");
    const first = await connectRaw(port);
    first.send({ type: "pause" });
    const paused = await first.until("pause-result");
    assert.deepStrictEqual(
      [paused?.paused, paused?.changed, paused?.running, paused?.waiting],
      [true, true, 1, 1],
      "pause says what it holds",
    );
    assert.strictEqual(typeof (await b.until("paused"))?.at, "number", "a waiting client is told once");
    const again = await connectRaw(port);
    again.send({ type: "pause" });
    assert.strictEqual((await again.until("pause-result"))?.changed, false, "a second pause changes nothing");
    const c = await connectRaw(port);
    c.send(registration("C", 1, process.pid));
    assert.strictEqual((await c.until("queued"))?.paused, true, "a client that queues while paused is told");
    a.send({ type: "done", completed: true, exitCode: 0 });
    await a.until("done-ok");
    await until("A has ended", () => server.find(aId) === undefined);
    assert.strictEqual(server.scheduler.running.length, 0, "the freed slot is not taken");
    assert.strictEqual(server.scheduler.waiting.length, 2, "B and C keep waiting");
    assert.strictEqual(
      b.messages.some((m) => m.type === "granted"),
      false,
    );
    const status = await connectRaw(port);
    status.send({ type: "status" });
    const shown = await status.until("status");
    assert.deepStrictEqual([shown?.paused, typeof shown?.pausedAt], [true, "number"], "status shows the pause");
    // The state file keeps it: a scheduler restored from it is paused
    const next = new JobServer({
      slots: 1,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: path.dirname(server.store.path),
      log: () => {},
    });
    assert.strictEqual(next.store.restore(), "current");
    assert.deepStrictEqual(
      [next.scheduler.paused, next.scheduler.pausedAt],
      [true, server.scheduler.pausedAt],
      "the pause survives a restart",
    );
    const resumed = await connectRaw(port);
    resumed.send({ type: "resume" });
    assert.deepStrictEqual(
      [(await resumed.until("pause-result"))?.paused, (await b.until("granted")) !== null],
      [false, true],
      "resume grants the first waiting job",
    );
    server.store.persist();
    const afterResume = new JobServer({
      slots: 1,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: path.dirname(server.store.path),
      log: () => {},
    });
    afterResume.store.restore();
    assert.strictEqual(afterResume.scheduler.paused, false, "a resume is saved as well");
    [a, b, c, first, again, status, resumed].forEach((client) => client.close());
  });
}

export const JobServerChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkRecordsFollowTheJobs,
  checkObservationEpoch,
  checkObserverSparesCancelledOrphan,
  checkOverlappingCancelsKeepTheClaim,
  checkAdoptTakesTheReportedMark,
  checkCloseCommutes,
  checkFinalOutcomeStays,
  checkStartAndRestore,
  checkPauseAndRestore,
};
