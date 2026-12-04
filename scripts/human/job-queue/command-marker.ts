// Finding the processes of a queued command by a marker in their environment, for the cancel that must leave none.
//
// A process tree is walked through parent pids (Windows taskkill /T) or one process group (Unix), and both lose
// processes: Git Bash (msys) forks leave no parent link that taskkill follows, a process under WSL ignores the SIGHUP
// of the closing session, and a Unix child that calls setsid leaves the group. Every process inherits the environment
// of its parent, so each command gets `GSHARP_JOB_QUEUE_MARK=<port>:<job id>:<random>` (new for every run of a
// command), and the stop looks for the exact entry. The scheduler keeps the string the client reports (never one it
// computes again), so that a stop only ever names the command it was made for.
// What it cannot see: a native Windows program started from msys (dotnet.exe) shows no environment to msys; taskkill /T
// still covers it while its parent chain holds.
// What it leaves alone on purpose: build servers that other jobs share (SharedServerPattern), which inherit the marker of
// the job that happened to start them.

import * as fs from "node:fs";
import { randomBytes } from "node:crypto";
import { spawn } from "node:child_process";
import { MarkVariable, OuterMarksVariable, SweepTimeoutMs, TurnMarkVariable, TurnOuterVariable } from "./constants.ts";
import { gitBashPath } from "./git-bash.ts";

/** A marker is `<port>:<job id>:<12 hex digits>`; anything else never reaches a shell. */
const MarkerPattern = /^\d+:\d+:[0-9a-f]{12}$/;

/** A new marker for a run of a command of job `jobId` under the scheduler on `port`. */
export function newMarker(port: number, jobId: number): string {
  return `${port}:${jobId}:${randomBytes(6).toString("hex")}`;
}

/** True for a string that newMarker could have made (it comes from a socket or a state file: check before use). */
export function isMarker(text: unknown): text is string {
  return typeof text === "string" && MarkerPattern.test(text);
}

/** The environment entry that a marked process holds, as /proc/<pid>/environ spells it. */
export function markerEntry(marker: string): string {
  return `${MarkVariable}=${marker}`;
}

/**
 * Build servers that jobs share: a compiler server or an MSBuild node kept for reuse outlives the job that started it
 * and serves the next ones, so a cancel must not take it down with the marker it inherited. An extended regular
 * expression over the command line (arguments joined by spaces), read the same way by the Node search and by the
 * `grep -E` of the WSL search: VBCSCompiler (the Roslyn compiler server), rzc.dll (the Razor server) and the MSBuild
 * nodes started with node reuse. An MSBuild node with `/nodeReuse:false` is the job's own and is stopped.
 */
export const SharedServerPattern = "VBCSCompiler|rzc\\.dll|MSBuild\\.dll.*[nN]ode[rR]euse:[tT]rue";

const SharedServer = new RegExp(SharedServerPattern);

/** True for the command line of a build server that jobs share. */
export function isSharedBuildServer(commandLine: string): boolean {
  return SharedServer.test(commandLine);
}

/**
 * The markers of the jobs that enclose a run that starts inside a job: the marker its environment already carries and
 * the outer marks that one carries (nearest first). Whatever is not a marker is dropped.
 */
export function enclosingMarkers(env: NodeJS.ProcessEnv): string[] {
  const all = [
    env[MarkVariable],
    ...(env[OuterMarksVariable] ?? "").split(","),
    // Handed to gpu-lock.js by a --gpu turn, for the command inside its lock
    ...(env[TurnOuterVariable] ?? "").split(","),
  ].filter(isMarker);
  return all.filter((marker, at) => all.indexOf(marker) === at);
}

/**
 * The environment of a command with its marker. A command that starts inside another job (a `run --gpu` in a job's
 * command, which queues a job of its own) keeps the markers of the jobs around it in OuterMarksVariable, so that the
 * stop of the outer job finds the processes of the inner one as well, while the inner job's own stop (its own marker)
 * never reaches the outer one. On Windows the names are also listed in WSLENV (existing entries kept, no duplicate), so
 * that a command that starts WSL passes them into Linux.
 */
export function markEnvironment(env: NodeJS.ProcessEnv, marker: string): NodeJS.ProcessEnv {
  const outer = enclosingMarkers(env).filter((enclosing) => enclosing !== marker);
  const marked: NodeJS.ProcessEnv = { ...env, [MarkVariable]: marker };
  delete marked[OuterMarksVariable];
  if (outer.length > 0) {
    marked[OuterMarksVariable] = outer.join(",");
  }
  if (process.platform === "win32") {
    const key = Object.keys(marked).find((name) => name.toUpperCase() === "WSLENV") ?? "WSLENV";
    const entries = (marked[key] ?? "").split(":").filter((entry) => entry !== "");
    for (const name of outer.length > 0 ? [MarkVariable, OuterMarksVariable] : [MarkVariable]) {
      if (!entries.some((entry) => entry.split("/")[0] === name)) {
        entries.push(name);
      }
    }
    marked[key] = entries.join(":");
  }
  return marked;
}

/** True when the environment entry names `marker`: it is the marker of the process's own job or one of its outer ones. */
export function entryCarries(entry: string, marker: string): boolean {
  if (entry.startsWith(`${MarkVariable}=`)) {
    return entry.slice(MarkVariable.length + 1) === marker;
  }
  if (entry.startsWith(`${OuterMarksVariable}=`)) {
    return entry
      .slice(OuterMarksVariable.length + 1)
      .split(",")
      .includes(marker);
  }
  return false;
}

/**
 * An environment without the markers of a job: for the programs that look for marked processes (so they never match),
 * and for a scheduler started from inside a job (so a cancel of that job never stops the scheduler every client uses).
 */
export function unmarkedEnvironment(env: NodeJS.ProcessEnv = process.env): NodeJS.ProcessEnv {
  const unmarked = { ...env };
  delete unmarked[MarkVariable];
  delete unmarked[TurnMarkVariable];
  delete unmarked[OuterMarksVariable];
  delete unmarked[TurnOuterVariable];
  return unmarked;
}

function searcherEnvironment(): NodeJS.ProcessEnv {
  return unmarkedEnvironment();
}

/**
 * Git Bash: kills, as soon as it finds it, every msys process whose environment carries one of the markers `$@` (as its
 * own marker or among its outer ones), and prints its Windows pid. It reads /proc/<pid>/exename to skip the native
 * programs msys lists under a drive path (`/c/Program Files/dotnet/dotnet`: reading their environment can crash msys
 * itself) and a process whose name it cannot read, and /proc/<pid>/winpid for the pid taskkill needs, so no column of
 * `ps` is parsed. taskkill gets /T: a native program that msys started (dotnet.exe) shows no environment to msys, and
 * once its msys parent escaped the stop of the job, the parent's tree is the only way to reach it. The parent is alive
 * when it is killed, so its pid is not reused; the risk left is a process whose parent died earlier and whose pid is
 * the same (rare). The loop forks nothing but taskkill: `read -d ''` is a builtin.
 */
const MsysScript = [
  "for dir in /proc/[0-9]*; do",
  "  pid=${dir#/proc/}",
  '  [ "$pid" = "$$" ] && continue',
  "  exe=",
  '  read -r exe < "$dir/exename" 2>/dev/null',
  "  case $exe in ''|/[a-zA-Z]/*) continue ;; esac",
  "  found=",
  "  while IFS= read -r -d '' entry; do",
  "    case $entry in",
  `      ${MarkVariable}=*|${OuterMarksVariable}=*) list=",\${entry#*=}," ;;`,
  "      *) continue ;;",
  "    esac",
  '    for mark in "$@"; do',
  '      case $list in *",$mark,"*) found=1; break 2 ;; esac',
  "    done",
  '  done < "$dir/environ" 2>/dev/null',
  '  [ -n "$found" ] || continue',
  "  winpid=",
  '  read -r winpid < "$dir/winpid" 2>/dev/null',
  "  case $winpid in ''|*[!0-9]*) continue ;; esac",
  `  MSYS2_ARG_CONV_EXCL='*' taskkill.exe /PID "$winpid" /T /F > /dev/null 2>&1 && echo "$winpid"`,
  "done",
].join("\n");

/**
 * WSL: kills every Linux process whose environment carries one of the markers `$2...` (as its own marker or among its
 * outer ones, whole elements, so another job's never) except the shared build servers (the pattern `$1`), and prints its
 * pid.
 */
const LinuxScript = [
  "pattern=$1; shift",
  'for mark in "$@"; do',
  `  for f in $(grep -l -a -x -z -E -e "(${MarkVariable}|${OuterMarksVariable})=([^,]*,)*$mark(,[^,]*)*" /proc/[0-9]*/environ 2>/dev/null); do`,
  "    p=${f#/proc/}; p=${p%/environ}",
  '    [ "$p" = "$$" ] && continue',
  '    if tr "\\0" " " < "/proc/$p/cmdline" 2>/dev/null | grep -Eq "$pattern"; then continue; fi',
  '    kill -9 "$p" 2>/dev/null && echo "$p"',
  "  done",
  "done",
].join("\n");

export interface Ran {
  stdout: Buffer;
  /** Set when the program did not start, or ran past the limit and was killed. */
  failure?: string;
  status: number | null;
}

/** After the program has exited, how long a survivor that still holds its output may delay the answer. */
const DrainMs = 500;

/**
 * Runs a program without blocking the event loop, with a time limit; never rejects. It answers when the output closes,
 * or shortly after the program has exited (a process that the program started and that holds the output open must not
 * hold the answer, or the stop that waits for it, back), or after the limit (the program is killed first).
 */
export function runProgram(file: string, args: readonly string[], limitMs = SweepTimeoutMs): Promise<Ran> {
  return new Promise((resolve) => {
    const out: Buffer[] = [];
    let failure: string | undefined;
    let status: number | null = null;
    let answered = false;
    const answer = (): void => {
      if (!answered) {
        answered = true;
        clearTimeout(timer);
        resolve({ stdout: Buffer.concat(out), status, ...(failure !== undefined ? { failure } : {}) });
      }
    };
    const child = spawn(file, args, {
      windowsHide: true,
      env: searcherEnvironment(),
      stdio: ["ignore", "pipe", "ignore"],
    });
    const timer = setTimeout(() => {
      failure = `no answer within ${limitMs} ms`;
      child.kill();
      setTimeout(answer, DrainMs);
    }, limitMs);
    child.stdout.on("data", (chunk: Buffer) => out.push(chunk));
    child.on("error", (error) => {
      failure = error.message;
      answer();
    });
    child.on("exit", (code) => {
      status = code;
      setTimeout(answer, DrainMs);
    });
    child.on("close", (code) => {
      status = code;
      answer();
    });
  });
}

function pidLines(text: string): number[] {
  return text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => /^\d+$/.test(line))
    .map(Number);
}

/** Windows: ends the msys processes that carry one of the markers; returns how many it stopped. */
async function stopMarkedMsys(markers: readonly string[], log: (text: string) => void): Promise<number> {
  const bash = gitBashPath();
  if (bash === "bash") {
    return 0; // no Git Bash: no msys processes either
  }
  const swept = await runProgram(bash, ["-c", MsysScript, "sweep", ...markers]);
  if (swept.failure !== undefined || swept.status !== 0) {
    log(
      `could not look for msys processes of the command: ${swept.failure ?? `exit ${swept.status}`}; ` +
        "a process Git Bash started may still run",
    );
  }
  return pidLines(swept.stdout.toString("utf8")).length;
}

/**
 * Windows: ends the Linux processes that carry one of the markers in each running WSL distribution; returns how many
 * it stopped. Distributions that are not running are not started (`wsl -l --running`), so a machine that never uses WSL
 * pays about 0.1 s and no virtual machine starts.
 */
async function stopMarkedWsl(markers: readonly string[], log: (text: string) => void): Promise<number> {
  const running = await runProgram("wsl.exe", ["-l", "-q", "--running"]);
  if (running.failure !== undefined || running.status !== 0) {
    return 0; // no wsl.exe, or nothing to list
  }
  // wsl.exe writes UTF-16LE; names may carry a NUL or BOM remnant after decoding
  const names = running.stdout
    .toString("utf16le")
    .split(/\r?\n/)
    .map((name) => name.replace(/[\0﻿]/g, "").trim())
    .filter((name) => name !== "");
  let stopped = 0;
  for (const name of names) {
    const swept = await runProgram("wsl.exe", [
      "-d",
      name,
      // As root: the search must read and signal processes of every user of the distribution, not only the default one
      "-u",
      "root",
      "-e",
      "sh",
      "-c",
      LinuxScript,
      "sweep",
      SharedServerPattern,
      ...markers,
    ]);
    if (swept.failure !== undefined) {
      log(`could not look for Linux processes of the command in WSL ${name}: ${swept.failure}`);
      continue;
    }
    stopped += pidLines(swept.stdout.toString("utf8")).length;
  }
  return stopped;
}

/** A process that carries a marker: its pid and its process group. */
export interface MarkedProcess {
  pid: number;
  pgid: number;
}

/**
 * Linux: the processes whose /proc/<pid>/environ holds one of the marker entries, this process and the shared build
 * servers (SharedServerPattern) left out. Where /proc does not exist (macOS) or cannot be listed, none. A process that
 * ends while it is read is skipped.
 */
export function findMarkedProcesses(markers: readonly string[], procRoot = "/proc"): MarkedProcess[] {
  let names: string[];
  try {
    names = fs.readdirSync(procRoot);
  } catch {
    return []; // no /proc here: nothing to look at
  }
  const found: MarkedProcess[] = [];
  for (const name of names) {
    const pid = Number(name);
    if (!/^\d+$/.test(name) || pid === process.pid) {
      continue;
    }
    try {
      const environment = fs.readFileSync(`${procRoot}/${name}/environ`, "latin1");
      if (!environment.split("\0").some((entry) => markers.some((marker) => entryCarries(entry, marker)))) {
        continue;
      }
      if (isSharedBuildServer(fs.readFileSync(`${procRoot}/${name}/cmdline`, "latin1").replaceAll("\0", " "))) {
        continue;
      }
      // "pid (comm) S ppid pgrp ...": the name may hold spaces and parentheses, so count from the last ")"
      const stat = fs.readFileSync(`${procRoot}/${name}/stat`, "latin1");
      const fields = stat.slice(stat.lastIndexOf(")") + 2).split(" ");
      found.push({ pid, pgid: Number(fields[2]) });
    } catch {
      continue; // ended meanwhile, or not ours to read
    }
  }
  return found;
}

/** Windows: ends every process that carries one of the markers (msys and WSL ones); returns how many it stopped. */
export async function stopMarkedWindows(markers: readonly string[], log: (text: string) => void): Promise<number> {
  const valid = markers.filter(isMarker);
  if (process.platform !== "win32" || valid.length === 0) {
    return 0;
  }
  const [msys, wsl] = await Promise.all([stopMarkedMsys(valid, log), stopMarkedWsl(valid, log)]);
  return msys + wsl;
}
