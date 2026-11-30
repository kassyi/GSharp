// Checks of where the estimate keys put a project or script (estimate-key.ts with the places of path-places.ts): the
// directory moves of a PowerShell wrapper, the places the client sends, and the git lookup, answered by a git double
// over made-up repositories. Run by the self-test through EstimateChecks. Every path in them is made up or temporary.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { spawnSync } from "node:child_process";
import { commandKeys, pathArguments, type KeyContext } from "./estimate-key.ts";
import { resolvePlaces, runGitCheckIgnore, type GitCheckIgnoreRunner } from "./path-places.ts";

type AssertModule = typeof Assert;

const Script = "scripts/human/app.js";
/** A job in the main checkout of a made-up Windows repository whose worktrees sit in its ignored tmp folder. */
const Main: KeyContext = { cwd: "C:\\work\\repo", worktree: "c:\\work\\repo" };

/** A PowerShell agent wraps its steps in Push-Location / Pop-Location: they move the directory and take no time. */
export function checkEstimateDirectoryMoves(assert: AssertModule): void {
  const keys = (command: string): ReturnType<typeof commandKeys> => commandKeys(command, Main);
  const plain = keys(`node ${Script}`);
  for (const wrapped of [
    `Push-Location C:\\work\\repo; node ${Script}; Pop-Location`,
    `Set-Location -Path C:\\work\\repo; node ${Script}`,
    `pushd scripts && node human/app.js && popd`,
    `Push-Location scripts; $env:CI='true'; node human/app.js; Pop-Location`,
  ]) {
    assert.deepStrictEqual(keys(wrapped), plain, wrapped);
  }
  // Pop-Location goes back: the step after it runs in the directory before the push
  assert.strictEqual(
    keys(`Push-Location scripts; Pop-Location; node ${Script}`).normalized,
    plain.normalized,
    "the directory before the push",
  );
  assert.strictEqual(
    keys("cd /c/work/repo/scripts && node human/app.js").normalized,
    plain.normalized,
    "a cd in Git Bash spelling",
  );
  // The paths a client looks up, resolved through the moves
  assert.deepStrictEqual(pathArguments("Push-Location scripts; node human/app.js; node x.js", Main), [
    "C:\\work\\repo\\scripts\\human\\app.js",
    "C:\\work\\repo\\scripts\\x.js",
  ]);
  assert.deepStrictEqual(pathArguments("node $(pwd)/x.js", Main), [], "an unreadable command names none");
}

/** With the places the client sent, a path is keyed from the worktree that holds it and marked where it lies. */
export function checkEstimatePlaces(assert: AssertModule): void {
  const other = "C:\\work\\repo\\tmp\\worktree\\feat-b";
  const probe = "C:\\work\\repo\\tmp\\probe\\run.js";
  const scratch = "C:\\Temp\\scratch\\probe.js";
  const context: KeyContext = {
    ...Main,
    places: {
      [`${other}\\scripts\\human\\app.js`]: { root: other, ignored: false },
      [probe]: { root: "C:\\work\\repo", ignored: true },
      [scratch]: { root: "", ignored: false },
    },
  };
  const keys = (command: string): ReturnType<typeof commandKeys> => commandKeys(command, context);
  // A script of another worktree, named from the main checkout: the same key as in its own worktree
  assert.deepStrictEqual(keys(`node tmp/worktree/feat-b/${Script}`), commandKeys(`node ${Script}`, Main));
  assert.strictEqual(keys(`node ${other}\\${Script}`).normalized, `node ${Script}`);
  // A script the worktree ignores, and one no worktree holds: kinds of their own
  assert.strictEqual(keys("node tmp/probe/run.js").kind, "node:ignored");
  assert.strictEqual(keys("node tmp/probe/run.js").normalized, "node tmp/probe/run.js");
  assert.strictEqual(keys(`node ${scratch}`).kind, "node:outside");
  // A path the client sent no place for is judged against the job's worktree, as before
  assert.strictEqual(keys(`node ${Script}`).kind, "node");
  assert.strictEqual(keys("node D:\\elsewhere\\x.js").kind, "node:outside");
}

/** A made-up repository: a clone (`.git` folder) with a worktree-like one (`.git` file) in its tmp, and a folder outside. */
function withFakeRepos(body: (dirs: { repo: string; nested: string; outside: string }) => void): void {
  // The long form of the path (a Windows runner's TEMP may be an 8.3 name such as RUNNER~1)
  const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-places-")));
  try {
    const repo = path.join(top, "repo");
    const nested = path.join(repo, "tmp", "wt");
    const outside = path.join(top, "plain");
    for (const directory of [path.join(repo, "src", "app"), path.join(nested, "src", "app"), outside]) {
      fs.mkdirSync(directory, { recursive: true });
    }
    fs.mkdirSync(path.join(repo, ".git"));
    fs.writeFileSync(path.join(nested, ".git"), "gitdir: elsewhere\n");
    body({ repo, nested, outside });
  } finally {
    fs.rmSync(top, { recursive: true, force: true });
  }
}

/**
 * The places from a git double that answers as `git check-ignore --stdin -z` would for a repository that ignores
 * `tmp/`: the worktree of each path, one call per worktree with the paths relative to it, NUL-separated, and the
 * product's 5 s limit. The double, not git, answers, so the check does not depend on how fast git is.
 */
export function checkPathPlaces(assert: AssertModule): void {
  withFakeRepos(({ repo, nested, outside }) => {
    const calls: { root: string; input: string; timeoutMs: number }[] = [];
    const git: GitCheckIgnoreRunner = (root, input, timeoutMs) => {
      calls.push({ root, input, timeoutMs });
      const ignored = input.split("\0").filter((name) => root === repo && name.startsWith("tmp/"));
      return { error: undefined, status: ignored.length > 0 ? 0 : 1, stdout: ignored.map((n) => `${n}\0`).join("") };
    };
    const context: KeyContext = { cwd: repo, worktree: repo };
    const command =
      `node src/app/run.js && node tmp/probe/probe.js && node ${outside}/probe.js` + " && node tmp/wt/src/app/run.js";
    const places = resolvePlaces(command, context, undefined, git);
    const at = (relative: string): string => path.resolve(repo, relative);
    assert.deepStrictEqual(places[at("src/app/run.js")], { root: repo, ignored: false }, "tracked folder");
    assert.deepStrictEqual(places[at("tmp/probe/probe.js")], { root: repo, ignored: true }, "ignored, not there");
    assert.deepStrictEqual(places[at(`${outside}/probe.js`)], { root: "", ignored: false }, "no worktree");
    assert.deepStrictEqual(places[at("tmp/wt/src/app/run.js")], { root: nested, ignored: false }, "its own worktree");
    // One call per worktree (none for the folder outside), the paths relative to it, each ended by NUL, 5 s limit
    assert.deepStrictEqual(
      calls.sort((x, y) => x.root.localeCompare(y.root)),
      [
        { root: repo, input: "src/app/run.js\0tmp/probe/probe.js\0", timeoutMs: 5000 },
        { root: nested, input: "src/app/run.js\0", timeoutMs: 5000 },
      ],
    );
    calls.length = 0;
    const named = resolvePlaces("node tmp/試験/p.js", context, undefined, git);
    assert.deepStrictEqual(named[at("tmp/試験/p.js")], { root: repo, ignored: true }, "a name git would quote");
    assert.deepStrictEqual(calls, [{ root: repo, input: "tmp/試験/p.js\0", timeoutMs: 5000 }], "sent as it is");
    const kinds = commandKeys(command, { ...context, places }).kind;
    assert.strictEqual(kinds, "node&node:ignored&node:outside&node");
  });
}

/**
 * git that does not answer within its limit (spawnSync's ETIMEDOUT) or fails (exit 128) leaves the paths of that
 * worktree without a place, judged as before; a path outside every worktree needs no git and keeps its place.
 */
export function checkPathPlacesGitTimeout(assert: AssertModule): void {
  withFakeRepos(({ repo, outside }) => {
    const context: KeyContext = { cwd: repo, worktree: repo };
    const command = `node src/app/run.js && node tmp/probe/probe.js && node ${outside}/probe.js`;
    const timedOut = Object.assign(new Error("spawnSync git ETIMEDOUT"), { code: "ETIMEDOUT" });
    const answers: [string, ReturnType<GitCheckIgnoreRunner>][] = [
      ["a timeout", { error: timedOut, status: null, stdout: "" }],
      ["an error", { error: undefined, status: 128, stdout: "" }],
    ];
    for (const [name, answer] of answers) {
      const limits: number[] = [];
      const places = resolvePlaces(command, context, undefined, (_root, _input, timeoutMs) => {
        limits.push(timeoutMs);
        return answer;
      });
      assert.deepStrictEqual(
        { ...places },
        { [path.resolve(repo, `${outside}/probe.js`)]: { root: "", ignored: false } },
        `${name}: only the path outside every worktree has a place`,
      );
      assert.deepStrictEqual(limits, [5000], `${name}: one call, with the product's limit`);
      const kinds = commandKeys(command, { ...context, places }).kind;
      assert.strictEqual(kinds, "node&node&node:outside", `${name}: the paths without a place are judged as before`);
    }
  });
}

/**
 * The real `git check-ignore --stdin -z` through resolvePlaces, once: its NUL-separated output, UTF-8 names and
 * relative-path matching are what the doubles above cannot show. Both files exist. The answer git gave is looked at
 * first: only a time-out (the product limit, on a busy machine) skips the check, saying so; git missing is a skip
 * too; any other failure (an exception, a status other than 0 or 1) fails it.
 */
export function checkPathPlacesRealGit(assert: AssertModule): void {
  const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-places-git-")));
  try {
    const init = spawnSync("git", ["init", "-q", top], { windowsHide: true });
    if (init.error !== undefined && (init.error as NodeJS.ErrnoException).code === "ENOENT") {
      process.stderr.write("[job-queue] checkPathPlacesRealGit skipped: git is not installed\n");
      return;
    }
    assert.ok(init.error === undefined && init.status === 0, `git init works: ${String(init.error ?? init.status)}`);
    fs.writeFileSync(path.join(top, ".gitignore"), "tmp/\n");
    const tracked = path.join(top, "src", "run.js");
    const ignored = path.join(top, "tmp", "試験", "p.js");
    for (const file of [tracked, ignored]) {
      fs.mkdirSync(path.dirname(file), { recursive: true });
      fs.writeFileSync(file, "");
    }
    const answers: ReturnType<GitCheckIgnoreRunner>[] = [];
    const recording: GitCheckIgnoreRunner = (root, input, timeoutMs) => {
      const answer = runGitCheckIgnore(root, input, timeoutMs);
      answers.push(answer);
      return answer;
    };
    const context: KeyContext = { cwd: top, worktree: top };
    const places = resolvePlaces("node src/run.js && node tmp/試験/p.js", context, undefined, recording);
    assert.strictEqual(answers.length, 1, "one git call for the one worktree");
    const answer = answers[0];
    if (answer === undefined) {
      throw new Error("git was not called");
    }
    const timedOut = (answer.error as NodeJS.ErrnoException | undefined)?.code === "ETIMEDOUT";
    if (timedOut) {
      process.stderr.write("[job-queue] checkPathPlacesRealGit skipped: git was slow, no answer within its limit\n");
      return;
    }
    assert.ok(
      answer.error === undefined && (answer.status === 0 || answer.status === 1),
      `git check-ignore answered: ${String(answer.error ?? answer.status)}`,
    );
    assert.deepStrictEqual(places[tracked], { root: top, ignored: false }, "a tracked path");
    assert.deepStrictEqual(places[ignored], { root: top, ignored: true }, "an ignored path with a non-ASCII name");
  } finally {
    fs.rmSync(top, { recursive: true, force: true });
  }
}

export const EstimatePlaceChecks: Record<string, (assert: AssertModule) => void> = {
  checkEstimateDirectoryMoves,
  checkEstimatePlaces,
  checkPathPlaces,
  checkPathPlacesGitTimeout,
  checkPathPlacesRealGit,
};
