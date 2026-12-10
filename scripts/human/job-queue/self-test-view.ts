// The self-test of the live view (status --watch): the screen drawn from a fixed status at the size of a small terminal
// pane, the narrow and short layouts, and the keys. No scheduler and no terminal: view.ts and reduceKey are pure.

import * as assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { EntryScript } from "./constants.ts";
import { loadConfig } from "./config.ts";
import { PluginHost } from "./plugin-host.ts";
import type { ResourceStatus, StatusJob, StatusReply } from "./protocol.ts";
import {
  FlashMs,
  displayWidth,
  fit,
  helpLines,
  initialViewState,
  panelJobs,
  renderScreen,
  screenJobs,
  shortCommand,
  timelineCells,
  timeWindow,
  type ShortNameProvider,
  type ViewState,
} from "./view.ts";
import { describeResult, reduceKey, splitKeys } from "./watch.ts";
import { Campbell, CellWidth, LineHeight, Padding, Screenshots, terminalSvg, writeScreenshots } from "./screenshot.ts";
import { Minute, Now, job, samplePanel, sampleReply } from "./view-sample.ts";
import { chatLegend } from "./plugins/agents/view-chats.ts";

const plain = (lines: string[]): string[] => lines;

function checkLayout(plugins: ShortNameProvider): void {
  const reply = sampleReply();
  // The pane of a split VS Code panel: 70 columns, 13 rows; j0812 selected
  const state: ViewState = { ...initialViewState(), selectedId: 812 };
  const lines = plain(renderScreen(reply, state, { columns: 70, rows: 13, now: Now }, false, null, plugins));
  assert.strictEqual(lines.length, 13, "the screen fills the rows exactly, so nothing scrolls");
  lines.forEach((line, i) => assert.ok(displayWidth(line) <= 70, `line ${i} fits 70 columns: ${line}`));
  // Now is one column, marked on the axis and in every job line, past on its left and the expected rest on its right
  const nowColumn = [...(lines[1] ?? "")].indexOf("▼");
  assert.ok(nowColumn > 0 && (lines[1] ?? "").includes("▼now"), `the axis marks now: ${lines[1]}`);
  lines
    .slice(2, 8) // the six jobs
    .forEach((line) => assert.match([...line][nowColumn] ?? "", /[│┃]/, `now in every job line: ${line}`));
  const first = [...(lines[2] ?? "")];
  assert.ok(
    first.slice(0, nowColumn).includes("█") && first.slice(nowColumn + 1).includes("▓"),
    "run left, rest right",
  );
  assert.match(lines[0] ?? "", /CPU ■■■■□□□□ 4\/8 {2}MEM ■□□□□□□ 19% {2}GPU j0812 \+1/);
  assert.match(lines[2] ?? "", /^▸j0812g test-category Runtime/, "running jobs first, the shared GPU turn flagged g");
  assert.ok((lines[2] ?? "").includes("█") && (lines[2] ?? "").includes("▓"), "run so far and the expected rest");
  assert.ok((lines[4] ?? "").includes("?"), "a job without history shows no expected rest");
  assert.ok((lines[6] ?? "").includes("⋯") && (lines[6] ?? "").includes("▒"), "waits for the GPU, then runs");
  assert.ok(!(lines[5] ?? "").includes("⋯"), "a job that only waits for slots shows no ⋯");
  assert.match(lines[7] ?? "", /⋯▒+ +$/, "the window reaches the last expected end");
  assert.match(lines[12] ?? "", /^ j0812 70% ends ~\d\d:\d\d {2}w2 6\.0GB gpu {2}just test-category Runtime/);

  // Colors: the selected line in reverse video, the late job in red; no color codes without color
  const selected812: ViewState = { ...initialViewState(), selectedId: 812 };
  const colored = renderScreen(reply, selected812, { columns: 70, rows: 13, now: Now }, true);
  assert.ok((colored[2] ?? "").includes("\x1b[7"), "the selected job is drawn in reverse video");
  assert.ok((colored[3] ?? "").includes("\x1b[31m█"), "a job past its typical time is red");
  assert.ok(!lines.join("").includes("\x1b"), "no escape codes without color");

  // Nothing selected (the start): no marker, no reverse video, the queue summed up at the bottom
  const full = { columns: 70, rows: 13, now: Now };
  const none = renderScreen(reply, initialViewState(), full, false);
  assert.ok(!none.join("").includes("▸"), "no job is marked");
  assert.ok(!renderScreen(reply, initialViewState(), full, true).join("").includes("\x1b[7"), "no reverse video");
  assert.match(none[12] ?? "", /^ 3 running, 3 waiting; next end ~\d\d:\d\d j0817 {2}red = longer than usual/);
  assert.ok(
    (renderScreen(reply, initialViewState(), full, true)[12] ?? "").includes("\x1b[31m  red = longer than usual"),
    "the legend of the red bar is red itself",
  );
  // Without a late job the bottom line says how to select one instead
  const onTime = { ...reply, running: reply.running.map((j) => ({ ...j, grantedAt: Now - Minute })) };
  assert.match(plain(renderScreen(onTime, initialViewState(), full, false))[12] ?? "", / {2}↑↓ select a job/);
  // A selected job that ended selects nothing, instead of moving the selection to another job
  assert.deepStrictEqual(renderScreen(reply, { ...initialViewState(), selectedId: 700 }, full, false), none);

  // Fewer rows than jobs: the list follows the selection and the rule says how many are hidden
  const scrolled: ViewState = { ...initialViewState(), selectedId: 822 };
  const short = renderScreen(reply, scrolled, { columns: 70, rows: 7, now: Now }, false);
  assert.strictEqual(short.length, 7);
  assert.match(short[4] ?? "", /^▸j0822/, "the selected job stays on screen");
  assert.match(short[5] ?? "", /^── \+3 more /);
  assert.strictEqual(scrolled.offset, 3);

  // Narrow: no timeline, the progress as text
  const narrow = renderScreen(reply, initialViewState(), { columns: 40, rows: 13, now: Now }, false);
  narrow.forEach((line) => assert.ok(displayWidth(line) <= 40, line));
  assert.ok(!narrow.join("").includes("▒"), "no timeline at 40 columns");
  assert.match(narrow[3] ?? "", /j0815.*14m \+4m/);
  assert.match(narrow[7] ?? "", /j0822.*after j0821/);

  // Very short: the header and the bottom line only; no scheduler
  assert.strictEqual(renderScreen(reply, initialViewState(), { columns: 70, rows: 3, now: Now }, false).length, 2);
  const idle = renderScreen(null, initialViewState(), { columns: 70, rows: 13, now: Now }, false);
  assert.match(idle[0] ?? "", /no scheduler \(idle\)/);
  assert.match(idle[12] ?? "", /no jobs/);

  // Remote CPU job: shows jNNNN@ubuntu in job row, summary line, detail line, and keeps timeline aligned
  const remoteReply: StatusReply = {
    ...reply,
    remotes: [
      {
        name: "ubuntu",
        host: "jobrunner@ubuntu-server.lan",
        slots: 1,
        cpus: 4,
        memoryMb: 6144,
        mode: "prefer-remote",
        running: [817],
        probe: { ok: true, value: 6400, at: Now - 1000 },
      },
    ],
    running: reply.running.map((j) => (j.id === 817 ? { ...j, remote: "ubuntu" } : j)),
  };
  const remoteLines = plain(
    renderScreen(
      remoteReply,
      { ...initialViewState(), selectedId: 817 },
      { columns: 100, rows: 13, now: Now },
      false,
      null,
      plugins,
    ),
  );
  assert.match(remoteLines[0] ?? "", /UBUNTU j0817/);
  assert.match(remoteLines[4] ?? "", /^▸j0817@ubuntuR /, "remote job row shows jNNNN@ubuntu and R marker");
  assert.match(remoteLines[12] ?? "", /^ j0817@ubuntu /, "selected remote detail line shows jNNNN@ubuntu");
  const remoteNowCol = [...(remoteLines[1] ?? "")].indexOf("▼");
  remoteLines
    .slice(2, 8)
    .forEach((line) =>
      assert.match([...line][remoteNowCol] ?? "", /[│┃]/, `aligned now column with remote id: ${line}`),
    );
  const remoteSummary = plain(
    renderScreen(remoteReply, initialViewState(), { columns: 100, rows: 13, now: Now }, false, null, plugins),
  );
  assert.match(remoteSummary[12] ?? "", /next end ~\d\d:\d\d j0817@ubuntu/);
}

function checkPieces(plugins: ShortNameProvider): void {
  assert.strictEqual(fit("abcdef", 4), "abc…");
  assert.strictEqual(fit("ab", 4), "ab  ");
  assert.strictEqual(fit("日本語の名前", 7), "日本語…", "a wide character takes two cells");
  assert.strictEqual(displayWidth(fit("日本語の名前", 7)), 7);
  assert.strictEqual(fit("日本語の名前", 6), "日本… ", "a wide character that would pass the width is left out");
  // Emoji a terminal draws in two cells (East Asian Width W): counted as one, a chat line with ✅ wraps the screen
  assert.strictEqual(displayWidth("☑ と ✅"), 7, "U+2611 is narrow, U+2705 wide");
  assert.strictEqual(displayWidth("⌚🚀😀"), 6, "wide emoji in and above the Basic Multilingual Plane");
  assert.strictEqual(displayWidth("🛠ᄀ"), 3, "U+1F6E0 is narrow (no column shift after it), U+1100 wide");
  assert.strictEqual(fit("ok ✅ done", 5), "ok … ", "a wide emoji that would pass the width is left out");
  // Assignments, export steps and redirections are dropped
  assert.strictEqual(shortCommand("export X=1; node a.js > l 2>&1"), "a.js");
  assert.strictEqual(shortCommand("a=1 b=2", plugins), "a=1 b=2", "nothing left: the command as it is");
  // Without plugins, generic stripping keeps unknown commands and drops node/env/dirs/redirections
  assert.strictEqual(shortCommand("CI=true tool run dir/App -x > a.log"), "tool run App -x");
  assert.strictEqual(
    shortCommand("node scripts/human/fuzz-differential.js --minutes 5"),
    "fuzz-differential.js --minutes 5",
  );
  // The timeline of a running job: █ up to now, ▓ to its expected end, nothing after
  const running = job(1, { state: "running", grantedAt: Now - 5 * Minute, endAt: Now + 5 * Minute });
  const window = timeWindow([running], Now, 40);
  const cells = timelineCells(running, window, Now)
    .map((c) => c.char)
    .join("");
  assert.match(cells, /^ *█+┃▓+ *$/, cells);
  // A waiting job with no forecast draws nothing but the now marker
  const unknown = timelineCells(job(2, {}), window, Now)
    .map((c) => c.char)
    .join("");
  assert.match(unknown, /^ *│ *$/, unknown);
  // A waiting run shorter than a cell shows as one ▒ wherever it falls inside the cell
  for (const offset of [0.1, 0.5, 0.9]) {
    const startAt = Now + 3 * window.msPerCell + offset * window.msPerCell;
    const short = job(3, { gpuTurn: true, startAt, endAt: startAt + window.msPerCell / 10 });
    const drawn = timelineCells(short, window, Now)
      .map((c) => c.char)
      .join("");
    assert.match(drawn, /^ *┃?│?⋯*▒ *$/, `offset ${offset}: ${drawn}`);
    assert.strictEqual(drawn.split("▒").length - 1, 1, `offset ${offset}: one cell: ${drawn}`);
  }
}

function checkKeys(): void {
  const reply = sampleReply();
  let state = initialViewState();
  const press = (key: string): ReturnType<typeof reduceKey> => {
    const result = reduceKey(state, key, reply, Now);
    state = result.state;
    return result;
  };
  assert.deepStrictEqual(splitKeys("j\x1b[Bq\x1b"), ["j", "\x1b[B", "q", "\x1b"]);
  assert.strictEqual(state.selectedId, null, "nothing is selected at the start");
  assert.match(press("c").state.message?.text ?? "", /no job selected/, "c does nothing without a selection");
  assert.strictEqual(state.prompt, null);
  press("\x1b[A");
  assert.strictEqual(state.selectedId, 822, "up from no selection selects the last job");
  press("\x1b");
  assert.strictEqual(state.selectedId, null, "Esc clears the selection");
  press("\x1b[B");
  assert.strictEqual(state.selectedId, 812, "down from no selection selects the first job");
  press("\x1b[B");
  assert.strictEqual(state.selectedId, 815, "down selects the next job");
  press("k");
  press("k");
  assert.strictEqual(state.selectedId, 812, "up stops at the first job");
  press("G");
  assert.strictEqual(state.selectedId, 822);

  // cancel asks first; anything but y drops it
  press("c");
  assert.deepStrictEqual(state.prompt, { kind: "cancel", id: 822 });
  assert.strictEqual(press("n").action, undefined);
  press("c");
  assert.strictEqual(press("\r").action, undefined, "only y confirms");
  press("c");
  assert.deepStrictEqual(press("y").action, { type: "cancel", id: 822 });

  // move: f, r, or an id + Enter; Esc leaves it
  press("m");
  assert.deepStrictEqual(press("f").action, { type: "move", id: 822, first: true });
  press("m");
  assert.deepStrictEqual(press("r").action, { type: "move", id: 822, reset: true });
  press("m");
  press("8");
  press("2");
  press("1");
  press("\x7f");
  press("0");
  assert.deepStrictEqual(press("\r").action, { type: "move", id: 822, before: 820 });
  press("m");
  press("\x1b");
  assert.strictEqual(state.prompt, null);

  // weight; a running job can neither move nor change its slots
  press("w");
  press("3");
  assert.deepStrictEqual(press("\r").action, { type: "set-weight", id: 822, weight: 3 });
  press("g");
  press("m");
  assert.strictEqual(state.prompt, null);
  assert.match(state.message?.text ?? "", /j0812 already runs/);

  // ? pages through the help (two pages on a narrow screen) and closes it after the last one; Esc closes it at once
  assert.strictEqual(press("?").state.help, 1);
  assert.strictEqual(press("?").state.help, 2);
  assert.strictEqual(press("?").state.help, 0);
  assert.strictEqual(reduceKey({ ...state, helpPages: 1 }, "?", null, Now).state.help, 1);
  assert.strictEqual(reduceKey({ ...state, help: 1, helpPages: 1 }, "?", null, Now).state.help, 0);
  press("?");
  // While the help is open only ?, Esc, q and Ctrl+C act: every other key leaves the jobs, the selection and the queue
  // as they are and says how to leave the help
  for (const key of ["\x1b[A", "\x1b[B", "j", "k", "g", "G", "c", "m", "w", "s", " ", "a", "r", "\r"]) {
    const result = reduceKey(state, key, reply, Now);
    assert.strictEqual(result.action, undefined, `${JSON.stringify(key)} does nothing under the help`);
    assert.deepStrictEqual(
      { ...result.state, message: null },
      { ...state, message: null },
      `${JSON.stringify(key)} keeps the state`,
    );
    assert.match(result.state.message?.text ?? "", /Esc closes it/);
  }
  assert.strictEqual(reduceKey(state, "q", reply, Now).action, "quit", "q quits from the help");
  assert.strictEqual(reduceKey(state, "\x03", reply, Now).action, "quit", "Ctrl+C quits from the help");
  assert.strictEqual(press("\x1b").state.help, 0);
  assert.strictEqual(state.selectedId, 812, "Esc closes the help first and keeps the selection");
  assert.strictEqual(press("q").action, "quit");
  assert.strictEqual(press("\x03").action, "quit");
  assert.strictEqual(
    reduceKey(initialViewState(), "c", null, Now).state.message?.text,
    "no job selected; pick one with ↑↓",
  );

  assert.strictEqual(
    describeResult({ type: "cancel", id: 1 }, { type: "cancel-result", cancelled: [1] }).text,
    "cancelled j0001",
  );
  assert.strictEqual(
    describeResult({ type: "cancel", id: 9 }, { type: "cancel-result", cancelled: [] }).text,
    "no job j0009",
  );
  assert.match(
    describeResult({ type: "move", id: 1, first: true }, { type: "error", message: "x" }).text,
    /scheduler: x/,
  );
  assert.strictEqual(describeResult({ type: "status" }, null).text, "no scheduler running");
}

/** A --gpu job and the client it runs under the GPU lock are one line; a waiting line says what it waits for. */
function checkGpuPairsAndReasons(): void {
  const turn = job(900, {
    state: "running",
    gpuTurn: true,
    weight: 0,
    command: "node t.js X",
    grantedAt: Now - Minute,
  });
  const holder = job(901, {
    state: "running",
    gpu: true,
    weight: 2,
    command: "node t.js X",
    grantedAt: Now - Minute / 2,
    endAt: Now + 5 * Minute,
  });
  const other = job(902, { state: "running", command: "node b.js Y", grantedAt: Now - Minute, endAt: Now + Minute });
  const reply: StatusReply = {
    ...sampleReply(),
    resources: undefined, // an older scheduler: the holder pairs by command, the header counts the GPU jobs
    capacity: 3,
    used: 3,
    running: [turn, holder, other],
    waiting: [
      job(910, { gpuTurn: true, startAt: Now + 5 * Minute, endAt: Now + 9 * Minute }),
      job(911, { startAt: Now + Minute, endAt: Now + 2 * Minute }),
    ],
  };
  const jobs = screenJobs(reply);
  assert.deepStrictEqual(
    jobs.map((j) => [j.id, j.holderId, j.gpu, j.weight, j.reason]),
    [
      [900, 901, true, 2, ""],
      [902, null, false, 1, ""],
      [910, null, true, 1, "GPU busy"],
      [911, null, false, 1, "CPU full"],
    ],
    "the holder joins the line of its --gpu job, which keeps the id its caller knows",
  );
  // With free slots: a test run whose budget does not fit waits for memory, any other for the jobs ahead of it
  const roomy: StatusReply = {
    ...reply,
    used: 1,
    memoryCapacity: 1000,
    memoryUsed: 900,
    waiting: [job(912, { memoryMb: 200 }), job(913, { memoryMb: 50 }), job(914, { blockedBy: 911 })],
  };
  assert.deepStrictEqual(
    screenJobs(roomy)
      .filter((j) => j.state === "waiting")
      .map((j) => j.reason),
    ["mem full", "in line", "after j0911"],
  );
  // The scheduler's own answer wins over the guess from the totals (which would say "mem full" and "in line")
  const told: StatusReply = {
    ...roomy,
    waiting: [job(912, { memoryMb: 200, waitFor: "in-line" }), job(913, { memoryMb: 50, waitFor: "restart" })],
  };
  assert.deepStrictEqual(
    screenJobs(told)
      .filter((j) => j.state === "waiting")
      .map((j) => j.reason),
    ["in line", "restart"],
  );
  const lines = renderScreen(
    reply,
    { ...initialViewState(), selectedId: 900 },
    { columns: 70, rows: 9, now: Now },
    false,
  );
  assert.match(lines[0] ?? "", /GPU j0900 \+1/, "the GPU belongs to j0900; one job waits for its turn");
  assert.match(lines[2] ?? "", /^▸j0900G/);
  assert.match(lines[4] ?? "", /^ j0910G.*GPU busy [│┃]/, "a waiting line names what it waits for, left of now");
  assert.match(lines[5] ?? "", /^ j0911 .*CPU full [│┃]/);
  assert.match(lines[8] ?? "", /^ j0900 .* runs as j0901 /);
  // A --gpu job whose holder has not registered yet (the lock is being taken) is still a GPU line
  const alone = screenJobs({ ...reply, running: [turn] });
  assert.deepStrictEqual(
    alone.map((j) => [j.id, j.holderId, j.gpu]),
    [
      [900, null, true],
      [910, null, true],
      [911, null, false],
    ],
  );
  // A holder whose command differs from every --gpu job is its own line (a run --gpu inside gpu-lock.js)
  const unpaired = screenJobs({ ...reply, running: [turn, { ...holder, command: "node t.js Z" }] });
  assert.deepStrictEqual(
    unpaired.map((j) => j.id),
    [900, 901, 910, 911],
  );
}

/** A shared turn is drawn `g`, an exclusive one `G`; the header lists the turns of each resource; the wait is named. */
export function checkSharedView(): void {
  const turn = (id: number, share: "shared" | undefined, extra: Partial<StatusJob> = {}): StatusJob =>
    job(id, {
      state: "running",
      gpuTurn: true,
      weight: 0,
      command: `node t.js ${id}`,
      grantedAt: Now - Minute,
      endAt: Now + Minute,
      ...(share !== undefined ? { share } : {}),
      ...extra,
    });
  const resource = (shared: number[], exclusive: number[], slots = 2) => ({ name: "gpu", slots, shared, exclusive });
  const reply = (running: StatusJob[], waiting: StatusJob[], resources?: ResourceStatus[]): StatusReply => ({
    ...sampleReply(),
    running,
    waiting,
    resources, // undefined for an older scheduler, whatever the sample has
  });
  const waitingTurn = (id: number, share: "shared" | undefined) =>
    job(id, {
      gpuTurn: true,
      ...(share !== undefined ? { share } : {}),
      startAt: Now + Minute,
      endAt: Now + 2 * Minute,
    });
  const reasonOf = (r: StatusReply, id: number): string | undefined => screenJobs(r).find((j) => j.id === id)?.reason;
  const screen = (r: StatusReply): string[] =>
    renderScreen(r, initialViewState(), { columns: 80, rows: 10, now: Now }, false);

  // The marks and the header: a shared turn is g, an exclusive one G; the turns of the resource are listed
  const both = reply(
    [turn(900, "shared"), turn(901, "shared")],
    [waitingTurn(910, "shared")],
    [resource([900, 901], [])],
  );
  const lines = screen(both);
  assert.match(lines[0] ?? "", /GPU j0900 j0901 \+1/, "every running turn of the resource, then the waiting ones");
  assert.ok(
    lines.some((line) => /^[ ▸]j0900g /.test(line)),
    `a shared turn is g: ${lines.join("|")}`,
  );
  const exclusive = reply([turn(902, undefined)], [], [resource([], [902])]);
  assert.ok(
    screen(exclusive).some((line) => /^[ ▸]j0902G /.test(line)),
    "an exclusive turn is G",
  );
  assert.match(screen(exclusive)[0] ?? "", /GPU j0902(?! j)/);
  // Without `resources` (an older scheduler): the header and the mark as before
  const older = reply([turn(900, "shared")], [waitingTurn(910, "shared")]);
  assert.match(screen(older)[0] ?? "", /GPU j0900 \+1/);
  // What a waiting turn waits for: memory (the probe) only when a shared turn could take the free slot
  assert.strictEqual(reasonOf(both, 910), "GPU busy", "both slots are taken");
  const room = reply([turn(900, "shared")], [waitingTurn(910, "shared")], [resource([900], [])]);
  assert.strictEqual(reasonOf(room, 910), "GPU memory", "a slot is free: the probe decides");
  const held = reply([turn(900, "shared")], [waitingTurn(910, "shared")], [resource([900], [77])]);
  assert.strictEqual(reasonOf(held, 910), "GPU busy", "an exclusive user holds the GPU");
  const exclusiveWaits = reply([turn(900, "shared")], [waitingTurn(910, undefined)], [resource([900], [])]);
  assert.strictEqual(reasonOf(exclusiveWaits, 910), "GPU busy", "an exclusive turn waits for the shared one");
  assert.strictEqual(reasonOf(older, 910), "GPU busy", "no resources: as before");
  // Only the first waiting turn of the resource lacks the probe: the ones behind it wait for that turn
  const behindExclusive = reply(
    [turn(900, "shared")],
    [waitingTurn(910, undefined), waitingTurn(911, "shared")],
    [resource([900], [])],
  );
  assert.strictEqual(reasonOf(behindExclusive, 911), "GPU busy", "a shared turn behind an exclusive head");
  const behindShared = reply(
    [turn(900, "shared")],
    [waitingTurn(910, "shared"), waitingTurn(911, "shared")],
    [resource([900], [], 3)],
  );
  assert.deepStrictEqual([reasonOf(behindShared, 910), reasonOf(behindShared, 911)], ["GPU memory", "GPU busy"]);
  // The legend names it
  const legend = helpLines(100).map((line) => line.text);
  assert.ok(
    legend.some((line) => /GPU memory +a shared turn waits for the probe/.test(line)),
    "GPU memory is explained",
  );
  assert.ok(
    legend.some((line) => /g +a shared GPU turn/.test(line)),
    "g is explained",
  );
  // A holder is paired with its turn by the turn id, whatever its command
  const holder = job(901, { state: "running", gpu: true, weight: 2, command: "node other.js", turn: 900 });
  const paired = screenJobs(reply([turn(900, "shared"), holder], [], [resource([900], [])]));
  assert.deepStrictEqual(
    paired.map((j) => [j.id, j.holderId, j.share]),
    [[900, 901, "shared"]],
    "one line, with the share of the turn",
  );
  // Without a turn id the command and the directory pair them, as before; another turn's holder never does
  const bare = job(901, { state: "running", gpu: true, command: "node t.js 900" });
  assert.deepStrictEqual(
    screenJobs(reply([turn(900, undefined), bare], [])).map((j) => [j.id, j.holderId]),
    [[900, 901]],
  );
  const foreign = { ...bare, turn: 555 };
  assert.deepStrictEqual(
    screenJobs(reply([turn(900, undefined), foreign], [])).map((j) => [j.id, j.holderId]),
    [
      [900, null],
      [901, null],
    ],
    "a holder of another turn is not this turn's",
  );
}

/** s asks before it starts a waiting job (a GPU turn too), and says at once why a blocked or a running job cannot. */
function checkStartKey(): void {
  const reply = sampleReply();
  const at = (id: number): ViewState => ({ ...initialViewState(), selectedId: id });
  const asked = reduceKey(at(820), "s", reply, Now).state;
  assert.deepStrictEqual(asked.prompt, { kind: "start", id: 820 });
  assert.deepStrictEqual(reduceKey(asked, "y", reply, Now).action, { type: "start", id: 820 });
  assert.strictEqual(reduceKey(asked, "n", reply, Now).action, undefined);
  const lines = renderScreen(reply, asked, { columns: 90, rows: 13, now: Now }, false);
  assert.match(lines[12] ?? "", /start j0820 now, over the pool \(it waits: in line\)\? y\/n/);
  assert.deepStrictEqual(
    reduceKey(at(821), "s", reply, Now).state.prompt,
    { kind: "start", id: 821 },
    "a GPU turn too",
  );
  assert.match(reduceKey(at(822), "s", reply, Now).state.message?.text ?? "", /j0822 waits for j0821 to end/);
  assert.match(reduceKey(at(812), "s", reply, Now).state.message?.text ?? "", /j0812 already runs; .* can start/);
  assert.strictEqual(
    describeResult({ type: "start", id: 820 }, { type: "start-result", id: 820 }).text,
    "j0820 started over the pool",
  );
  assert.strictEqual(
    describeResult({ type: "start", id: 821 }, { type: "start-result", id: 821, waitsFor: "gpu" }).text,
    "j0821 starts as soon as gpu has room (the pause does not hold it)",
  );
}

/**
 * Space pauses or resumes at once and flashes its mark for a second; the header and the wait reasons show the pause.
 */
function checkPauseKey(): void {
  const reply = sampleReply();
  const paused: StatusReply = { ...reply, paused: true, pausedAt: Now - 4 * Minute };
  const state = initialViewState();
  const pressed = reduceKey(state, " ", reply, Now);
  assert.deepStrictEqual(pressed.action, { type: "pause" }, "Space pauses at once, with no question");
  assert.deepStrictEqual(pressed.state.flash, { kind: "pause", until: Now + FlashMs });
  assert.strictEqual(pressed.state.prompt, null);
  const again = reduceKey(state, " ", paused, Now);
  assert.deepStrictEqual(again.action, { type: "resume" }, "Space on a paused queue resumes");
  assert.deepStrictEqual(again.state.flash, { kind: "resume", until: Now + FlashMs });
  assert.match(reduceKey(state, " ", null, Now).state.message?.text ?? "", /no scheduler/);
  const cancelAsked = reduceKey({ ...state, selectedId: 820 }, "c", reply, Now).state;
  assert.strictEqual(reduceKey(cancelAsked, " ", reply, Now).action, undefined, "Space answers no question");
  // The screen: the header marker stays while paused, the mark floats for FlashMs
  const size = { columns: 120, rows: 17, now: Now };
  const normal = renderScreen(reply, state, size, false);
  const stopped = renderScreen(paused, state, size, false);
  assert.ok(!(normal[0] ?? "").includes("paused") && (stopped[0] ?? "").includes("|| paused"), "the header says it");
  assert.ok(
    stopped.some((line) => /j0820 .*paused [│┃]/.test(line)),
    "a waiting job waits because it is paused",
  );
  assert.ok(!normal.some((line) => /paused/.test(line)), "nothing of it while running as usual");
  // The mark is what changes against the screen without it: the five cells-wide rows from its column on
  const markRows = (lines: string[], base = stopped): string[] =>
    lines.flatMap((line, i) => (line === base[i] ? [] : [line.slice(54, 66).trim()]));
  const pauseMark = renderScreen(paused, pressed.state, size, false);
  assert.deepStrictEqual(markRows(pauseMark), Array(5).fill("████   ████"), "two equal bars with a gap");
  const playMark = renderScreen(reply, again.state, size, false);
  // Each row holds two half rows: the upper half is drawn by █ and ▀, the lower by █ and ▄
  const halfRows = markRows(playMark, normal).flatMap((row) => [
    [...row].filter((c) => c === "█" || c === "▀").length,
    [...row].filter((c) => c === "█" || c === "▄").length,
  ]);
  assert.deepStrictEqual(halfRows, [2, 4, 6, 8, 10, 10, 8, 6, 4, 2], "the play mark is a triangle pointing right");
  assert.ok(
    pauseMark.every((line) => displayWidth(line) <= 120),
    "inside the width",
  );
  const at = pauseMark.findIndex((line, i) => line !== stopped[i]);
  assert.ok(at >= 2 && at + 4 <= 14, "inside the job rows, in the middle");
  const colored = renderScreen(paused, pressed.state, size, true);
  assert.ok(
    colored.some((line) => line.includes("[1;33m  ████   ████")),
    "drawn bold yellow",
  );
  // How many lines the flash changes on a screen: none once it expired, on the help or on a screen too small for it
  const changed = (extra: Partial<ViewState>, at = size): number => {
    const withMark = renderScreen(paused, { ...pressed.state, ...extra }, at, false);
    const without = renderScreen(paused, { ...pressed.state, ...extra, flash: null }, at, false);
    return withMark.filter((line, i) => line !== without[i]).length;
  };
  assert.strictEqual(changed({}), 5, "the mark changes five lines");
  assert.strictEqual(changed({}, { ...size, now: Now + FlashMs }), 0, "gone after a second");
  assert.strictEqual(changed({ help: 1 }), 0, "not on the help");
  assert.strictEqual(changed({}, { ...size, rows: 10 }), 0, "not on a screen too short for it");
  assert.strictEqual(changed({}, { ...size, columns: 20 }), 0, "not on a screen too narrow for it");
  assert.strictEqual(
    describeResult(
      { type: "pause" },
      { type: "pause-result", paused: true, changed: true, running: 1, waiting: 2, pausedAt: Now },
    ).text,
    "paused: nothing new starts until resume (Space)",
  );
  assert.strictEqual(
    describeResult({ type: "resume" }, { type: "pause-result", paused: false, changed: true }).text,
    "resumed",
  );
}

/** The help: keys and legend side by side when they fit, else one per page; the samples in their screen colors. */
function checkHelp(): void {
  const plainText = (lines: { text: string }[]): string[] => lines.map((line) => line.text);
  const chatPart = chatLegend(null); // the legend the agents plugin adds
  const wide = plainText(helpLines(100, chatPart));
  assert.match(wide[0] ?? "", /^ Keys +Timeline/, "both columns on one screen");
  assert.ok(
    wide.some((line) => /^ c +cancel it \(y\/n\) +█ +past its usual run time/.test(line)),
    wide.join("\n"),
  );
  assert.ok(
    wide.some((line) => /CPU full +every slot in use/.test(line)),
    "the wait reasons are listed",
  );
  wide.forEach((line) => assert.ok(displayWidth(line) <= 100, `fits 100 columns: ${line}`));
  const narrow = plainText(helpLines(70, chatPart));
  const blank = narrow.findIndex((line) => line.trim() === "");
  assert.ok(blank > 0 && narrow.slice(0, blank).some((line) => /^ q +quit/.test(line)), "the keys first");
  assert.match(narrow[blank + 1] ?? "", /^ Timeline/, "then the legend");
  narrow.forEach((line) => assert.ok(displayWidth(line) <= 70, `fits 70 columns: ${line}`));
  // At 70x13 the help takes the 9 job rows a page at a time; ? turns the page, the rule says which one
  const reply = sampleReply();
  const small = { columns: 70, rows: 13, now: Now };
  const state = { ...initialViewState(), help: 1 };
  const first = plain(renderScreen(reply, state, small, false, samplePanel(null)));
  assert.strictEqual(state.helpPages, Math.ceil(narrow.length / 9));
  assert.match(first[11] ?? "", /── help 1\/\d, \? next/);
  const last = plain(renderScreen(reply, { ...state, help: state.helpPages }, small, false, samplePanel(null)));
  assert.ok(
    last.some((line) => /jnnnn +a job it queued/.test(line)),
    "the last page ends the legend",
  );
  const colored = helpLines(100, chatPart).map((line) => line.render(true));
  assert.ok(
    colored.some((line) => line.includes("\x1b[31m█\x1b[0m")),
    "the late sample is red, as on the timeline",
  );
  assert.ok(
    colored.some((line) => line.includes("\x1b[32m█\x1b[0m")),
    "the run sample is green",
  );
  assert.ok(
    colored.some((line) => line.includes("\x1b[33mCPU full")),
    "a wait reason in its warning color",
  );
  assert.ok(colored[1]?.includes("\x1b[1m ↑↓ j k"), "the keys are bold");
}

/** The look of the screenshots: the Windows Terminal defaults, blocks as merged shapes, shades as dots, selection. */
function checkTerminalLook(): void {
  const esc = "\x1b";
  assert.deepStrictEqual(
    Campbell.join(" "),
    "#0c0c0c #c50f1f #13a10e #c19c00 #0037da #881798 #3a96dd #cccccc #767676 #e74856 #16c60c #f9f1a5 #3b78ff #b4009e #61d6d6 #f2f2f2",
    "the Campbell scheme of Windows Terminal",
  );
  const colors = terminalSvg([`${esc}[31mr${esc}[0m ${esc}[36mc${esc}[0m ${esc}[1;32mg${esc}[0m`], 10);
  assert.ok(colors.includes('<rect width="100%" height="100%" rx="6" fill="#0c0c0c"/>'), "the Campbell background");
  assert.ok(colors.includes('fill="#c50f1f"') && colors.includes('fill="#3a96dd"'), "red and cyan of Campbell");
  assert.ok(colors.includes('fill="#16c60c"'), "bold green is the bright green");
  assert.ok(colors.includes(`font-family="'Cascadia Mono', 'Cascadia Code', Consolas,`), "Cascadia Mono comes first");

  // A run of full blocks is one rectangle of the cell height; the rows below touch it
  const bars = terminalSvg([`${esc}[32m████████${esc}[0m`, `${esc}[32m████████${esc}[0m`], 10);
  const rects = [
    ...bars.matchAll(/<rect x="([\d.]+)" y="([\d.]+)" width="([\d.]+)" height="([\d.]+)" fill="#13a10e"/g),
  ];
  assert.strictEqual(rects.length, 2, "one rectangle per row of blocks");
  assert.strictEqual(Number(rects[0]?.[3]), Number((8 * CellWidth).toFixed(1)), "as wide as the eight cells");
  assert.strictEqual(Number(rects[0]?.[4]), LineHeight, "as high as a cell");
  assert.strictEqual(Number(rects[0]?.[2]) + LineHeight, Number(rects[1]?.[2]), "the next row starts where it ends");
  assert.ok(!bars.includes("<tspan"), "no glyphs for blocks");

  // Shades are dot patterns of one, two and three dots in four, not glyphs
  const shades = terminalSvg([`${esc}[33m░▒▓${esc}[0m`], 10);
  const tiles = [...shades.matchAll(/<pattern [^>]*>(.*?)<\/pattern>/g)].map(
    (m) => (m[1]?.match(/<rect /g) ?? []).length,
  );
  assert.deepStrictEqual(tiles, [1, 2, 3], "the dots of the light, medium and dark shade");
  assert.ok(shades.includes('fill="#c19c00"') && !shades.includes("<tspan"), "dots in the foreground color");

  // A selected job: the id and command in reverse video, the bar in its own color on a dim highlight
  const line = renderScreen(
    sampleReply(),
    { ...initialViewState(), selectedId: 812 },
    { columns: 70, rows: 13, now: Now },
    true,
  )[2] as string;
  assert.ok(line.includes(`${esc}[7;1mj0812${esc}[0m`), "the id is in reverse video");
  assert.ok(line.includes(`${esc}[7mjust test-category`), "the command is in reverse video");
  assert.ok(line.includes(`${esc}[48;5;237;32m█${esc}[0m`), "the bar keeps its green on the highlight");
  assert.ok(!line.includes(`${esc}[7;32m█`), "the bar is not reversed");
  assert.ok(line.endsWith(`${esc}[48;5;237m ${esc}[0m`), "the rest of the line is the dim highlight");
  // A selected job that waits: the dim cells of its timeline (⋯ and the now column) stay on the highlight, and the
  // last reversed part is the command, so that nothing of the timeline is reversed
  for (const id of [820, 822]) {
    const waiting = renderScreen(
      sampleReply(),
      { ...initialViewState(), selectedId: id },
      { columns: 120, rows: 17, now: Now },
      true,
    ).find((l) => l.includes(`${esc}[7mj0${id}`)) as string;
    const reversed = [...waiting.matchAll(/\[7(?:;[\d;]*)?m([^]*)\[0m/g)].map((m) => m[1] ?? "");
    assert.ok(
      reversed.length > 0 && !reversed.slice(-1)[0]?.includes("│"),
      `#${id}: the last reversed part is a column`,
    );
    assert.ok(
      reversed.every((text) => text.trim() !== "" && !/[│⋯█▒▓┃]/.test(text)),
      `#${id}: no timeline cell reversed`,
    );
    assert.ok(waiting.includes(`${esc}[48;5;237;2m`), `#${id}: dim timeline cells on the highlight`);
  }
  // The first timeline cell is not always blank: at 50 columns the bar of j0815 starts in it, and stays unreversed
  const firstCell = renderScreen(
    sampleReply(),
    { ...initialViewState(), selectedId: 815 },
    { columns: 50, rows: 13, now: Now },
    true,
  ).find((l) => l.includes(`${esc}[7;1mj0815`)) as string;
  assert.ok(firstCell.includes(`${esc}[48;5;237;31m█`), "j0815: the first timeline cell keeps its red");
  assert.ok(!firstCell.includes(`${esc}[7;31m█`), "j0815: the first timeline cell is not reversed");
  // Without a timeline (a narrow screen) the progress text of a late job is reversed like the other columns
  const narrowSelected = renderScreen(
    sampleReply(),
    { ...initialViewState(), selectedId: 815 },
    { columns: 40, rows: 13, now: Now },
    true,
  ).find((l) => l.includes(`${esc}[7;1mj0815`)) as string;
  assert.ok(!narrowSelected.includes(`${esc}[48;5;237;31m`), "no highlight on the progress text of a narrow line");
  assert.ok(narrowSelected.includes(`${esc}[7;31m`), "the late progress text is reversed");
  const selected = terminalSvg([line], 70);
  assert.ok(selected.includes('fill="#13a10e"') && selected.includes('fill="#3a3a3a"'), "green bar, grey highlight");
}

/** The SVG of the screenshots: text escaped, wide characters on their cells, and the files of the README written. */
function checkScreenshots(plugins: ShortNameProvider): void {
  const svg = terminalSvg(["a<b&c>d", "[1;33m日本[0mx [7msel[0m"], 10);
  assert.ok(svg.includes(">a&lt;b&amp;c&gt;d</tspan>"), `markup in the text is escaped: ${svg}`);
  assert.ok(!svg.includes("a<b") && !svg.includes("&c"), "no raw < or & from the text");
  const x = (column: number): string => `x="${Number((Padding + column * CellWidth).toFixed(1))}"`;
  assert.ok(svg.includes(`<tspan ${x(0)}`) && svg.includes(`<tspan ${x(2)}`), "each wide character on its own cells");
  assert.ok(svg.includes(`<tspan ${x(4)}`) && svg.includes(">x</tspan>"), "the text after two wide ones at column 4");
  assert.ok(svg.includes('fill="#f9f1a5"') && !svg.includes("font-weight"), "bold yellow is the bright yellow");
  assert.ok(svg.includes(`<rect ${x(6)}`), "reverse video draws its background");
  checkTerminalLook();
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-screenshots-"));
  try {
    const files = writeScreenshots(dir, plugins);
    assert.deepStrictEqual(
      files.map((file) => path.basename(file)),
      Screenshots.map((shot) => shot.file),
    );
    for (const file of files) {
      const text = fs.readFileSync(file, "utf8");
      assert.ok(text.startsWith("<svg ") && text.trimEnd().endsWith("</svg>"), `${file} is an SVG`);
      assert.ok(text.includes(">14:32:00</tspan>"), `${file} shows the sample at its fixed time and zone`);
    }
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

/** The jobs handed to the panel: the worktree, or the directory when an older scheduler sends no worktree. */
function checkPanelJobs(): void {
  const jobs = screenJobs({
    ...sampleReply(),
    running: [],
    waiting: [
      job(1, { cwd: "here/sub", worktree: "here" }),
      job(2, { cwd: "older/sub", worktree: undefined, session: "chat-b" }),
    ],
  });
  assert.deepStrictEqual(
    panelJobs(jobs)
      .filter((panelJob) => panelJob.id <= 2)
      .map((panelJob) => [panelJob.id, panelJob.worktree, panelJob.cwd, panelJob.session]),
    [
      [1, "here", "here/sub", undefined],
      [2, "older/sub", "older/sub", "chat-b"],
    ],
    "an older scheduler's job falls back to its directory",
  );
}

export async function checkView(): Promise<void> {
  const loaded = loadConfig({ mode: "status", fromDirectory: path.dirname(EntryScript), warn: () => {} });
  const plugins = await PluginHost.load(loaded.config, loaded.configRoot, () => {}, {
    ...process.env,
    JOB_QUEUE_PLUGINS: undefined,
  });
  checkHelp();
  checkStartKey();
  checkPauseKey();
  checkPieces(plugins);
  checkLayout(plugins);
  checkKeys();
  checkGpuPairsAndReasons();
  checkSharedView();
  checkPanelJobs();
  checkScreenshots(plugins);
}
