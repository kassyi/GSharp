// The reading of the external memory holders (build servers): one PowerShell child that lives as long as the scheduler
// and writes one JSON line every MemorySampleMs with the memory of the processes of the sampled names. A process per
// reading would cost seconds on this machine (powershell.exe about 2 s, tasklist 0.7 s); inside the child the read is a
// fraction of a millisecond. Windows only; a failure of the child or of a line never reaches scheduling.

import { spawn, type ChildProcess } from "node:child_process";
import { MemorySampleMs } from "./constants.ts";
import { errorMessage } from "./history.ts";
import { bytesToMb, type MemorySample, type ProcessRow, type SampledProcess } from "./memory-tracker.ts";

/** The first and the longest wait before the child is started again after it ended. */
const FirstRestartMs = 1000;
const LongestRestartMs = 60 * 1000;
/** A child that ran this long and gave a line has recovered: its next failure starts the backoff over. */
const HealthyMs = 30 * 1000;
/** A child that writes no line for this long is stopped (it is started again). */
const SilentMs = 30 * 1000;
/** Process names the script may be given: a name that PowerShell takes literally (no wildcard, quote or space). */
const SafeName = /^[A-Za-z0-9_.-]{1,64}$/;

export function isSafeProcessName(name: string): boolean {
  return SafeName.test(name);
}

/**
 * The PowerShell program of the sampler. It reads the processes named `names` every `periodMs` and writes one line
 * `{"t":ms,"p":[[pid,startMs,privateBytes,workingSetBytes,"name"],...]}` (`t`: epoch ms taken just before the processes were
 * read, not when the line is written, which comes after the table query; a reading counts for a job only if it is not
 * older than the job's grant); when a process appears that it has not
 * reported, the line also has `"new":{"<pid>":"<command line>"}` and `"table":[[pid,ppid,createdMs],...]`, read from
 * one Win32_Process query (about a second), so that the walk up to a job needs nothing else. A failure inside a turn is
 * written as `{"error":"..."}`; the program ends when the process `parentPid` is gone. The console is set to UTF-8
 * first (the default code page of a Japanese Windows is Shift_JIS, whose second bytes include the backslash, which
 * breaks the JSON a command line sits in), and a process counts as announced only after its line has been written.
 */
export function samplerScript(names: readonly string[], parentPid: number, periodMs: number): string {
  const list = names.map((name) => `'${name}'`).join(",");
  return String.raw`
$ProgressPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) } catch { }
$parentPid = ${parentPid}
$names = @(${list})
function ToMs($d) { [long]([DateTimeOffset]$d).ToUnixTimeMilliseconds() }
$known = @{}
while ($true) {
  if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
  try {
    $rows = New-Object System.Collections.Generic.List[string]
    $fresh = New-Object System.Collections.Generic.List[int]
    $live = @{}
    $readAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    foreach ($p in @(Get-Process -Name $names -ErrorAction SilentlyContinue)) {
      $start = -1
      try { $start = ToMs $p.StartTime } catch { }
      $key = '' + $p.Id + ':' + $start
      $live[$key] = $true
      if (-not $known.ContainsKey($key)) { $fresh.Add($p.Id) }
      $rows.Add('[' + $p.Id + ',' + $start + ',' + $p.PrivateMemorySize64 + ',' + $p.WorkingSet64 + ',"' + $p.ProcessName + '"]')
    }
    $extra = ''
    $cimOk = $false
    if ($fresh.Count -gt 0) {
      try {
        $all = @(Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,CreationDate,CommandLine -ErrorAction Stop)
        $table = New-Object System.Collections.Generic.List[string]
        $cmds = New-Object System.Collections.Generic.List[string]
        foreach ($c in $all) {
          $created = -1
          if ($c.CreationDate) { $created = ToMs $c.CreationDate }
          $table.Add('[' + $c.ProcessId + ',' + $c.ParentProcessId + ',' + $created + ']')
          if ($fresh.Contains([int]$c.ProcessId)) { $cmds.Add('"' + $c.ProcessId + '":' + (ConvertTo-Json -Compress -InputObject ([string]$c.CommandLine))) }
        }
        $extra = ',"new":{' + ($cmds -join ',') + '},"table":[' + ($table -join ',') + ']'
        $cimOk = $all.Count -gt 0
      } catch {
        [Console]::Out.WriteLine('{"error":' + (ConvertTo-Json -Compress -InputObject ([string]$_.Exception.Message)) + '}')
      }
    }
    $next = @{}
    foreach ($k in $live.Keys) { if ($known.ContainsKey($k) -or $cimOk) { $next[$k] = $true } }
    [Console]::Out.WriteLine('{"t":' + $readAt + ',"p":[' + ($rows -join ',') + ']' + $extra + '}')
    $known = $next
  } catch {
    [Console]::Out.WriteLine('{"error":' + (ConvertTo-Json -Compress -InputObject ([string]$_.Exception.Message)) + '}')
  }
  [Console]::Out.Flush()
  Start-Sleep -Milliseconds ${periodMs}
}
`;
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value);
}

/**
 * One line of the child: a sample, `{ error }` for a line the child wrote about its own failure, or null for a line that
 * is not a sample (blank, damaged JSON, a shape that is not ours). Rows that are damaged are left out.
 */
export function parseSampleLine(line: string): MemorySample | { error: string } | null {
  let value: unknown;
  try {
    value = JSON.parse(line.replace(/^﻿/, ""));
  } catch {
    return null;
  }
  if (typeof value !== "object" || value === null || Array.isArray(value)) {
    return null;
  }
  const record = value as Record<string, unknown>;
  if (typeof record.error === "string") {
    return { error: record.error };
  }
  if (!Array.isArray(record.p)) {
    return null;
  }
  const processes: SampledProcess[] = [];
  for (const row of record.p as unknown[]) {
    if (
      Array.isArray(row) &&
      Number.isInteger(row[0]) &&
      isFiniteNumber(row[1]) &&
      isFiniteNumber(row[2]) &&
      isFiniteNumber(row[3]) &&
      typeof row[4] === "string"
    ) {
      processes.push({
        pid: row[0] as number,
        startMs: row[1],
        privateMb: bytesToMb(row[2]),
        workingSetMb: bytesToMb(row[3]),
        name: row[4],
      });
    }
  }
  const sample: MemorySample = { processes };
  if (isFiniteNumber(record.t)) {
    sample.readAtMs = record.t;
  }
  if (typeof record.new === "object" && record.new !== null && !Array.isArray(record.new)) {
    const commands = new Map<number, string>();
    for (const [pid, command] of Object.entries(record.new as Record<string, unknown>)) {
      if (typeof command === "string" && Number.isInteger(Number(pid))) {
        commands.set(Number(pid), command);
      }
    }
    sample.commands = commands;
  }
  if (Array.isArray(record.table)) {
    const table = new Map<number, ProcessRow>();
    for (const row of record.table as unknown[]) {
      if (Array.isArray(row) && Number.isInteger(row[0]) && Number.isInteger(row[1]) && isFiniteNumber(row[2])) {
        table.set(row[0] as number, { ppid: row[1] as number, created: row[2] });
      }
    }
    sample.table = table;
  }
  return sample;
}

/** Starts the child with the script; a self-test starts another program that writes lines of the same shape. */
export type SpawnSampler = (script: string) => ChildProcess;

/** The real child: Windows PowerShell with the script as an encoded command (no quoting to get wrong). */
export const spawnPowerShell: SpawnSampler = (script) =>
  spawn(
    "powershell.exe",
    [
      "-NoProfile",
      "-NonInteractive",
      "-OutputFormat",
      "Text",
      "-ExecutionPolicy",
      "Bypass",
      "-EncodedCommand",
      Buffer.from(script, "utf16le").toString("base64"),
    ],
    { windowsHide: true, stdio: ["ignore", "pipe", "pipe"] },
  );

export interface SamplerOptions {
  names: readonly string[];
  log: (text: string) => void;
  onSample: (sample: MemorySample) => void;
  spawnChild?: SpawnSampler;
  periodMs?: number;
  /** The least and the most wait before a restart; a self-test shortens them. */
  restartMs?: { first: number; longest: number };
  /** How long a silent child is left; a self-test shortens it. */
  silentMs?: number;
  /** Called with each wait before a restart, in ms (a self-test reads the doubling from it instead of the clock). */
  onRestartWait?: (ms: number) => void;
}

/**
 * Keeps the sampler child alive: starts it, hands every sample to `onSample` (a throw there is logged, never fatal),
 * starts it again with a growing wait when it ends or goes silent, and stops it with the scheduler.
 */
export class MemorySampler {
  private readonly options: SamplerOptions;
  private child: ChildProcess | null = null;
  private stopped = true;
  private failures = 0;
  private restartTimer: ReturnType<typeof setTimeout> | null = null;
  private watchdog: ReturnType<typeof setInterval> | null = null;
  private lastLineAt = 0;
  private startedAt = 0;
  private gotSample = false;
  private lastError = "";
  private readonly onExit = (): void => this.kill();

  constructor(options: SamplerOptions) {
    this.options = options;
  }

  /** True while a child runs. */
  get running(): boolean {
    return this.child !== null;
  }

  start(): void {
    if (!this.stopped) {
      return;
    }
    this.stopped = false;
    // Whatever way the scheduler leaves (process.exit in stop, idle exit), its child must not outlive it
    process.once("exit", this.onExit);
    this.launch();
  }

  stop(): void {
    this.stopped = true;
    process.removeListener("exit", this.onExit);
    if (this.restartTimer !== null) {
      clearTimeout(this.restartTimer);
      this.restartTimer = null;
    }
    if (this.watchdog !== null) {
      clearInterval(this.watchdog);
      this.watchdog = null;
    }
    this.kill();
  }

  private kill(): void {
    const child = this.child;
    this.child = null;
    if (child !== null && child.exitCode === null) {
      child.kill();
    }
  }

  private launch(): void {
    const { names, log } = this.options;
    const spawnChild = this.options.spawnChild ?? spawnPowerShell;
    const periodMs = this.options.periodMs ?? MemorySampleMs;
    let child: ChildProcess;
    try {
      child = spawnChild(samplerScript(names, process.pid, periodMs));
    } catch (error) {
      log(`memory sampler could not start: ${errorMessage(error)}`);
      this.schedule();
      return;
    }
    this.child = child;
    this.startedAt = this.lastLineAt = Date.now();
    this.gotSample = false;
    let buffered = "";
    child.stdout?.setEncoding("utf8");
    child.stdout?.on("data", (chunk: string) => {
      buffered += chunk;
      let end = buffered.indexOf("\n");
      while (end >= 0) {
        this.line(buffered.slice(0, end).trim());
        buffered = buffered.slice(end + 1);
        end = buffered.indexOf("\n");
      }
    });
    // PowerShell writes its own errors here; one line of it is enough to find out why a child fails
    let said = false;
    child.stderr?.setEncoding("utf8");
    child.stderr?.on("data", (chunk: string) => {
      if (!said) {
        said = true;
        log(`memory sampler says: ${chunk.trim().slice(0, 300)}`);
      }
    });
    child.on("error", (error) => {
      log(`memory sampler failed: ${errorMessage(error)}`);
    });
    child.on("exit", (code) => {
      if (this.child !== child) {
        return; // stopped or replaced on purpose
      }
      this.child = null;
      log(`memory sampler ended (exit ${code ?? "by signal"})`);
      this.schedule();
    });
    this.watchdog ??= setInterval(
      () => this.checkSilence(),
      Math.max(20, Math.min(5000, (this.options.silentMs ?? SilentMs) / 2)),
    );
    this.watchdog.unref();
  }

  private line(text: string): void {
    this.lastLineAt = Date.now();
    if (text === "") {
      return;
    }
    const parsed = parseSampleLine(text);
    if (parsed === null) {
      return;
    }
    if ("error" in parsed) {
      if (parsed.error !== this.lastError) {
        this.lastError = parsed.error;
        this.options.log(`memory sampler reports: ${parsed.error.slice(0, 300)}`);
      }
      return;
    }
    this.gotSample = true;
    try {
      this.options.onSample(parsed);
    } catch (error) {
      this.options.log(`memory sample could not be used: ${errorMessage(error)}`);
    }
  }

  private checkSilence(): void {
    const limit = this.options.silentMs ?? SilentMs;
    if (this.child !== null && Date.now() - this.lastLineAt > limit) {
      this.options.log(`memory sampler wrote nothing for ${Math.round(limit / 1000)} s; stopping it`);
      const child = this.child;
      this.child = null;
      child.kill();
      this.schedule();
    }
  }

  /** Starts the child again after a wait that doubles with each failure in a row (and starts over after a healthy run). */
  private schedule(): void {
    if (this.stopped || this.restartTimer !== null) {
      return;
    }
    const { first, longest } = this.options.restartMs ?? { first: FirstRestartMs, longest: LongestRestartMs };
    if (this.gotSample && Date.now() - this.startedAt >= HealthyMs) {
      this.failures = 0;
    }
    const wait = Math.min(longest, first * 2 ** this.failures);
    this.failures++;
    this.options.onRestartWait?.(wait);
    this.restartTimer = setTimeout(() => {
      this.restartTimer = null;
      if (!this.stopped) {
        this.launch();
      }
    }, wait);
    this.restartTimer.unref();
  }
}
