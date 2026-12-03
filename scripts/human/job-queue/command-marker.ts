// Finding the processes of a queued command by a marker in their environment, for the cancel that must leave none.
//
// A process tree is walked through parent pids (Windows taskkill /T) or one process group (Unix), and both lose
// processes: Git Bash (msys) forks leave no parent link that taskkill follows, a process under WSL ignores the SIGHUP
// of the closing session, and a Unix child that calls setsid leaves the group. Every process inherits the environment
// of its parent, so each command gets `GSHARP_JOB_QUEUE_MARK=<port>:<job id>`, and the stop looks for the exact entry.
// What it cannot see: a native Windows program started from msys (dotnet.exe) shows no environment to msys; taskkill /T
// still covers it while its parent chain holds.

import * as fs from "node:fs";
import { spawnSync } from "node:child_process";
import { InGpuLockVariable, MarkVariable, SweepTimeoutMs, TurnVariable } from "./constants.ts";
import { gitBashPath } from "./git-bash.ts";

/** A marker is digits, a colon and digits; anything else never reaches a shell. */
const MarkerPattern = /^\d+:\d+$/;

/** The marker value of a job: the scheduler's port tells two schedulers apart (the self-test's from the machine's). */
export function commandMarker(port: number, jobId: number): string {
  return `${port}:${jobId}`;
}

/**
 * The job id whose marker a command carries: the --gpu turn's id inside its GPU lock (the turn and the holder that
 * runs its command are one run, so that a stop of either finds the command), else the job's own id.
 */
export function markerJobId(jobId: number, env: NodeJS.ProcessEnv = process.env): number {
  const turn = env[InGpuLockVariable] === "1" ? Number(env[TurnVariable]) : 0;
  return Number.isInteger(turn) && turn > 0 ? turn : jobId;
}

/** The environment entry that a marked process holds, as /proc/<pid>/environ spells it. */
export function markerEntry(marker: string): string {
  return `${MarkVariable}=${marker}`;
}

/**
 * The environment of a command with its marker. On Windows the name is also listed in WSLENV (existing entries kept,
 * no duplicate), so that a command that starts WSL passes it into Linux.
 */
export function markEnvironment(env: NodeJS.ProcessEnv, marker: string): NodeJS.ProcessEnv {
  const marked: NodeJS.ProcessEnv = { ...env, [MarkVariable]: marker };
  if (process.platform === "win32") {
    const key = Object.keys(marked).find((name) => name.toUpperCase() === "WSLENV") ?? "WSLENV";
    const entries = (marked[key] ?? "").split(":").filter((entry) => entry !== "");
    if (!entries.some((entry) => entry.split("/")[0] === MarkVariable)) {
      entries.push(MarkVariable);
    }
    marked[key] = entries.join(":");
  }
  return marked;
}

/** The environment for the programs that look for marked processes: without the marker, so they never match. */
function searcherEnvironment(): NodeJS.ProcessEnv {
  const env = { ...process.env };
  delete env[MarkVariable];
  return env;
}

/**
 * Git Bash: prints the Windows pid of every msys process whose environment holds the entry `$1`. `ps` lists only msys
 * processes; reading the environment of a native program that msys lists under a drive path (`/c/Program
 * Files/dotnet/dotnet`) can crash msys itself, so those are skipped. The loop forks nothing: `read -d ''` is a builtin.
 */
const MsysScript = [
  "mark=$1; table=$(ps)",
  "while read -r pid _ _ winpid _ _ _ cmd; do",
  "  case $pid in ''|*[!0-9]*) continue ;; esac",
  "  case $cmd in /[a-zA-Z]/*) continue ;; esac",
  '  [ "$pid" = "$$" ] && continue',
  "  while IFS= read -r -d '' entry; do",
  '    if [ "$entry" = "$mark" ]; then echo "$winpid"; break; fi',
  '  done < "/proc/$pid/environ" 2>/dev/null',
  'done <<< "$table"',
].join("\n");

/** WSL: kills every Linux process whose environment holds the entry `$1` (whole entry, so another job's never) and prints its pid. */
const LinuxScript = [
  'for f in $(grep -l -a -x -z -F -e "$1" /proc/[0-9]*/environ 2>/dev/null); do',
  "  p=${f#/proc/}; p=${p%/environ}",
  '  [ "$p" = "$$" ] && continue',
  '  kill -9 "$p" 2>/dev/null && echo "$p"',
  "done",
].join("\n");

function pidLines(text: string): number[] {
  return text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => /^\d+$/.test(line))
    .map(Number);
}

/** Windows: ends the msys processes that carry the marker; returns how many it stopped. */
function stopMarkedMsys(marker: string, log: (text: string) => void): number {
  const bash = gitBashPath();
  if (bash === "bash") {
    return 0; // no Git Bash: no msys processes either
  }
  const found = spawnSync(bash, ["-c", MsysScript, "sweep", markerEntry(marker)], {
    encoding: "utf8",
    windowsHide: true,
    timeout: SweepTimeoutMs,
    env: searcherEnvironment(),
  });
  if (found.error !== undefined || found.status !== 0) {
    log(
      `could not look for msys processes of the command: ${found.error?.message ?? `exit ${found.status}`}; ` +
        "a process Git Bash started may still run",
    );
  }
  let stopped = 0;
  for (const winPid of pidLines(found.stdout ?? "")) {
    const killed = spawnSync("taskkill", ["/PID", String(winPid), "/T", "/F"], { stdio: "ignore", windowsHide: true });
    stopped += killed.status === 0 ? 1 : 0;
  }
  return stopped;
}

/**
 * Windows: ends the Linux processes that carry the marker in each running WSL distribution; returns how many it
 * stopped. Distributions that are not running are not started (`wsl -l --running`), so a machine that never uses WSL
 * pays about 0.1 s and no virtual machine starts.
 */
function stopMarkedWsl(marker: string, log: (text: string) => void): number {
  const env = searcherEnvironment();
  const running = spawnSync("wsl.exe", ["-l", "-q", "--running"], { windowsHide: true, timeout: SweepTimeoutMs, env });
  if (running.error !== undefined || running.status !== 0) {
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
    const swept = spawnSync("wsl.exe", ["-d", name, "-e", "sh", "-c", LinuxScript, "sweep", markerEntry(marker)], {
      encoding: "utf8",
      windowsHide: true,
      timeout: SweepTimeoutMs,
      env,
    });
    if (swept.error !== undefined) {
      log(`could not look for Linux processes of the command in WSL ${name}: ${swept.error.message}`);
      continue;
    }
    stopped += pidLines(swept.stdout).length;
  }
  return stopped;
}

/** A process that carries a marker: its pid and its process group. */
export interface MarkedProcess {
  pid: number;
  pgid: number;
}

/**
 * Linux: the processes whose /proc/<pid>/environ holds the marker entry, this process left out. Where /proc does not
 * exist (macOS) or cannot be listed, none. A process that ends while it is read is skipped.
 */
export function findMarkedProcesses(marker: string, procRoot = "/proc"): MarkedProcess[] {
  let names: string[];
  try {
    names = fs.readdirSync(procRoot);
  } catch {
    return []; // no /proc here: nothing to look at
  }
  const wanted = markerEntry(marker);
  const found: MarkedProcess[] = [];
  for (const name of names) {
    const pid = Number(name);
    if (!/^\d+$/.test(name) || pid === process.pid) {
      continue;
    }
    try {
      const environment = fs.readFileSync(`${procRoot}/${name}/environ`, "latin1");
      if (!environment.split("\0").includes(wanted)) {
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

/** Ends every process that carries the marker (Windows: msys and WSL ones); returns how many it stopped. */
export function stopMarkedWindows(marker: string, log: (text: string) => void): number {
  if (process.platform !== "win32" || !MarkerPattern.test(marker)) {
    return 0;
  }
  return stopMarkedMsys(marker, log) + stopMarkedWsl(marker, log);
}
