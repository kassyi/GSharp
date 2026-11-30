// Checks of the waits of the self-test itself: the value of GSHARP_JOB_QUEUE_SELFTEST_WAIT_MS, the limit of the whole
// self-test, and what a positive wait says when it runs out (what it waited for and the last state it saw). A fake
// scheduler on an ephemeral port answers status; no child processes.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as path from "node:path";
import { onMessages } from "./protocol.ts";
import { until } from "./self-test-client.ts";
import {
  connectRaw,
  currentSelfTestWait,
  DefaultSelfTestWaitMs,
  getSelfTestWaitMs,
  parseSelfTestWaitMs,
  QueueFixture,
  runWithOverallTimeout,
  SelfTestWaitEnvVar,
  setSelfTestWaitMs,
  withActiveWait,
} from "./self-test-support.ts";

type AssertModule = typeof Assert;

/** Only a positive integer of milliseconds is a limit; anything else fails, naming the variable and the value. */
function checkParseSelfTestWaitMs(assert: AssertModule): void {
  assert.strictEqual(parseSelfTestWaitMs(undefined), DefaultSelfTestWaitMs, "unset: the default");
  assert.strictEqual(DefaultSelfTestWaitMs, 60_000);
  assert.strictEqual(parseSelfTestWaitMs("1"), 1, "the smallest limit");
  assert.strictEqual(parseSelfTestWaitMs("90000"), 90000);
  assert.strictEqual(parseSelfTestWaitMs("2147483647"), 2147483647, "the largest setTimeout takes");
  for (const bad of [
    "",
    "0",
    "-5",
    "abc",
    "1.5",
    "01",
    " 5",
    "5 ",
    "1e3",
    "+5",
    "0x10",
    "2147483648",
    "9007199254740992",
  ]) {
    assert.throws(
      () => parseSelfTestWaitMs(bad),
      (error: unknown) =>
        error instanceof Error &&
        error.message.includes(SelfTestWaitEnvVar) &&
        error.message.includes(JSON.stringify(bad)),
      `refused: ${JSON.stringify(bad)}`,
    );
  }
}

/** A promise with its resolve, for a body a check holds back. */
function deferred(): { promise: Promise<void>; resolve: () => void } {
  let resolve: () => void = () => {};
  const promise = new Promise<void>((done) => (resolve = done));
  return { promise, resolve };
}

/**
 * The whole self-test fails once its limit passes, naming where it was and the positive wait in progress, after
 * stopping what it started; a body that settles in time keeps its result or its error.
 */
async function checkOverallTimeout(assert: AssertModule): Promise<void> {
  const held = deferred();
  let stopped = false;
  await assert.rejects(
    runWithOverallTimeout(
      () => withActiveWait("the held wait", () => held.promise),
      () => "part 99 (the held check)",
      50,
      async () => {
        stopped = true;
      },
    ),
    (error: unknown) =>
      error instanceof Error &&
      /did not finish within 50 ms: it was in part 99 \(the held check\), waiting for the held wait \(for \d+ ms\)/.test(
        error.message,
      ),
  );
  assert.strictEqual(stopped, true, "what the self-test started is stopped before it fails");
  held.resolve();
  await held.promise;
  await Promise.resolve();
  assert.strictEqual(currentSelfTestWait(), null, "a wait that settled is no longer named");
  assert.strictEqual(
    await runWithOverallTimeout(
      async () => 7,
      () => "nowhere",
      50,
    ),
    7,
    "a body in time",
  );
  await assert.rejects(
    runWithOverallTimeout(
      async () => {
        throw new Error("the body's own failure");
      },
      () => "nowhere",
      50,
    ),
    /the body's own failure/,
  );
}

/** A fake scheduler that answers every status with `used` 1, job 5 running and nothing waiting; and error to resolve. */
async function fakeScheduler(): Promise<net.Server> {
  const server = net.createServer((socket) => {
    socket.on("error", () => socket.destroy());
    onMessages(socket, (message) => {
      if (message.type === "status") {
        const job = { id: 5, command: "x" };
        socket.end(`${JSON.stringify({ type: "status", used: 1, running: [job], waiting: [], paused: false })}\n`);
      } else if (message.type === "resolve") {
        socket.write(`${JSON.stringify({ type: "error", code: "no-match" })}\n`);
      }
    });
  });
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  return server;
}

/** A port nobody listens on: one the system gave out and that was closed again. */
async function closedPort(): Promise<number> {
  const server = net.createServer();
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  const port = (server.address() as net.AddressInfo).port;
  await new Promise<void>((resolve) => server.close(() => resolve()));
  return port;
}

/**
 * With a limit of 1 ms every positive wait runs out, and its message says what it waited for and the last state it
 * saw: `until`, `waitFor` (a status, or no reply), `whenExists`, and a raw client's `until` (on stderr).
 */
async function checkWaitLimitMessages(assert: AssertModule): Promise<void> {
  const previous = getSelfTestWaitMs();
  const server = await fakeScheduler();
  const port = (server.address() as net.AddressInfo).port;
  const fixture = new QueueFixture();
  setSelfTestWaitMs(1);
  try {
    await assert.rejects(
      until(
        "the flag is set",
        () => false,
        () => "flag=false",
      ),
      /^Error: within 1 ms: the flag is set \(last state: flag=false\)$/,
    );
    await assert.rejects(
      fixture.waitFor(port, "a job waits", () => undefined),
      /within 1 ms: a job waits \(last state: used=1, running=\[j0005\], waiting=\[\], paused=false\)/,
    );
    await assert.rejects(
      fixture.waitFor(await closedPort(), "a job runs", () => undefined),
      /within 1 ms: a job runs \(last state: no status reply\)/,
    );
    const missing = path.join(fixture.dir, "never-written");
    await assert.rejects(fixture.whenExists(missing), (error: unknown) => {
      return (
        error instanceof Error &&
        error.message === `within 1 ms: the command started: ${missing} (last state: missing)` &&
        !fs.existsSync(missing)
      );
    });
    // A raw client's positive wait returns null (the check asserts on it) and says on stderr what it waited for
    const raw = await connectRaw(port);
    const said: string[] = [];
    const write = process.stderr.write;
    process.stderr.write = ((text: string | Uint8Array) => said.push(String(text)) > 0) as typeof write;
    try {
      assert.strictEqual(await raw.until("granted"), null);
    } finally {
      process.stderr.write = write;
    }
    assert.match(
      said.join(""),
      new RegExp(`within 1 ms: a "granted" message from port ${port} \\(last state: received \\[\\]\\)`),
    );
    // A short negative wait passes its own limit and says nothing
    said.length = 0;
    process.stderr.write = ((text: string | Uint8Array) => said.push(String(text)) > 0) as typeof write;
    try {
      assert.strictEqual(await raw.until("granted", 1), null);
    } finally {
      process.stderr.write = write;
    }
    assert.deepStrictEqual(said, [], "a negative wait is meant to run out");
    raw.close();
  } finally {
    setSelfTestWaitMs(previous);
    server.close();
    await fixture.cleanup();
  }
  assert.strictEqual(currentSelfTestWait(), null, "no wait is left named");
}

/** untilAny returns the first of either answer without waiting out the limit on the other. */
async function checkUntilAny(assert: AssertModule): Promise<void> {
  const server = await fakeScheduler();
  try {
    const raw = await connectRaw((server.address() as net.AddressInfo).port);
    raw.send({ type: "resolve", digits: "1" });
    const started = Date.now();
    const reply = await raw.untilAny(["resolved", "error"]);
    assert.strictEqual(reply?.type, "error", "the error answer");
    // Far below the limit: it did not wait for "resolved" first
    assert.ok(Date.now() - started < getSelfTestWaitMs(), "returned when the error came");
    raw.close();
  } finally {
    server.close();
  }
}

export const SelfTestWaitChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkParseSelfTestWaitMs,
  checkOverallTimeout,
  checkWaitLimitMessages,
  checkUntilAny,
};
