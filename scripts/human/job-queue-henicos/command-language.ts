// Small allow-listed command language for GPU turn sharing.
// Every token is drawn from a closed set of typed choices with no free-form ARG.

import type { ShellName } from "../job-queue/constants.ts";
import { CommandShell } from "../job-queue/shell.ts";

/** Maximum accepted command length in characters (well below Git Bash's ~8 KiB truncation). */
export const MaxCommandLength = 4000;

/** Environment variable names allowed as a leading prefix before `dotnet test`. */
export const AllowedPrefixEnvNames = ["DiffEngine_Disabled", "DOTNET_CLI_UI_LANGUAGE"] as const;
export type AllowedPrefixEnvName = (typeof AllowedPrefixEnvNames)[number];

/** Mutation testing phases allowed in `just mutate <phase>` and `node scripts/human/mutate.js --phase <phase> --`. */
export const MutatePhases = ["gpumath", "compiler", "compiler-cuda"] as const;
export type MutatePhase = (typeof MutatePhases)[number];

/** Closed set of values allowed in leading environment prefixes. */
export const AllowedPrefixEnvValues = ["true", "false", "1", "0", "en", "en-US"] as const;
export type AllowedPrefixEnvValue = (typeof AllowedPrefixEnvValues)[number];

/** Allowed filter keys in `--filter` terms. */
export const AllowedFilterKeys = [
  "Category",
  "FullyQualifiedName",
  "Name",
  "ClassName",
  "Priority",
  "Platform",
  "Scenario",
] as const;
export type AllowedFilterKey = (typeof AllowedFilterKeys)[number];

export interface EnvBinding {
  name: AllowedPrefixEnvName;
  value: AllowedPrefixEnvValue;
}

export type TestOption =
  | { kind: "no-build" }
  | { kind: "no-node-reuse" }
  | { kind: "disable-build-servers" }
  | { kind: "nologo" }
  | { kind: "configuration"; flag: "-c" | "--configuration"; value: "Debug" | "Release" }
  | {
      kind: "verbosity";
      flag: "-v" | "--verbosity";
      value: "q" | "quiet" | "m" | "minimal" | "n" | "normal" | "d" | "detailed";
    }
  | { kind: "blame-crash" }
  | { kind: "blame-crash-dump-type"; value: "mini" | "full" }
  | { kind: "blame-hang-timeout"; duration: string };

export interface CommandRedirect {
  stdout: string | null;
  append: boolean;
  mergeStderr: boolean;
}

export type SharedCommand =
  | {
      kind: "test";
      env: EnvBinding[];
      project: string | null;
      options: TestOption[];
      filter: string | null;
      logger: string | null;
      redirect: CommandRedirect;
      /** Exact argv tokens after `dotnet test`, in source order (for property testing). */
      argv: string[];
    }
  | {
      kind: "recipe";
      name: string;
    }
  | {
      kind: "mutate";
      phase: MutatePhase;
    };

export interface ParseFailure {
  position: number;
  token: string;
  expected: string;
}

// Printable ASCII only: rejects CR, LF, tabs, control chars, and non-ASCII (e.g. PowerShell smart quotes).
const PrintableAscii = /^[ -~]+$/;
const AllowedNameSet = new Set<string>(AllowedPrefixEnvNames);
const AllowedValueSet = new Set<string>(AllowedPrefixEnvValues);
const AllowedFilterKeySet = new Set<string>(AllowedFilterKeys);
const AllowedFilterKeyLowerSet = new Set<string>(AllowedFilterKeys.map((k) => k.toLowerCase()));
const MutatePhaseSet = new Set<string>(MutatePhases);
const RecipeName = /^[A-Za-z][A-Za-z0-9_-]*$/;
const ProjectSegment = /^[A-Za-z0-9_.]+$/;
const RedirectSegment = /^[A-Za-z0-9_.][A-Za-z0-9_.-]*$/;
const WindowsDeviceName = /^(?:NUL|CON|PRN|AUX|COM\d+|LPT\d+)$/i;
const DurationPattern = /^[0-9]+[sm]$/;
const FilterWord = /^[A-Za-z0-9_.]+$/;
const TrxLoggerPattern = /^trx;LogFileName=[A-Za-z0-9_.-]+\.trx$/;
const ConsoleLoggerPattern = /^console;verbosity=(?:quiet|minimal|normal|detailed)$/;
const Configurations = new Set(["Debug", "Release"]);
const VerbosityValues = new Set(["q", "quiet", "m", "minimal", "n", "normal", "d", "detailed"]);
const DumpTypes = new Set(["mini", "full"]);

function isPosixShell(shell: ShellName): boolean {
  return shell === "bash" || shell === "sh";
}

function skipSpaces(text: string, pos: number): number {
  while (pos < text.length && text.charCodeAt(pos) === 0x20) {
    pos++;
  }
  return pos;
}

function readBareToken(text: string, pos: number): { token: string; nextPos: number } {
  let end = pos;
  while (end < text.length && text.charCodeAt(end) !== 0x20) {
    end++;
  }
  return { token: text.slice(pos, end), nextPos: end };
}

function readQuotedToken(text: string, pos: number, allowSingle: boolean): { value: string; nextPos: number } | null {
  if (pos >= text.length) {
    return null;
  }
  const quote = text.charAt(pos);
  if (quote !== '"' && !(allowSingle && quote === "'")) {
    return null;
  }
  let end = pos + 1;
  while (end < text.length && text.charAt(end) !== quote) {
    end++;
  }
  if (end >= text.length) {
    return null;
  }
  const nextPos = end + 1;
  if (nextPos < text.length && text.charCodeAt(nextPos) !== 0x20) {
    return null;
  }
  return { value: text.slice(pos + 1, end), nextPos };
}

/** Validates a `PROJECT` path (`tests/SEG{/SEG}`, no `.` or `..` segments). */
export function isValidProject(token: string): boolean {
  if (!token.startsWith("tests/")) {
    return false;
  }
  const segments = token.slice("tests/".length).split("/");
  return segments.length > 0 && segments.every((seg) => ProjectSegment.test(seg) && seg !== "." && seg !== "..");
}

/** The name keys of a positive name term (`FullyQualifiedName~Foo`); lower case. */
export const NameFilterKeys: ReadonlySet<string> = new Set(["fullyqualifiedname", "name", "classname"]);

const FilterTermPattern = /^([A-Za-z]+)(!=|!~|=|~)([A-Za-z0-9_.]+)$/;

function isValidFilterTerm(term: string, caseInsensitiveKeys: boolean): boolean {
  const m = FilterTermPattern.exec(term);
  if (m === null || !FilterWord.test(m[3] as string)) {
    return false;
  }
  const key = m[1] as string;
  return caseInsensitiveKeys ? AllowedFilterKeyLowerSet.has(key.toLowerCase()) : AllowedFilterKeySet.has(key);
}

/** A positive name term (`FullyQualifiedName~Foo`, `Name=Foo`, `ClassName~Foo`): the only kind a group may hold. */
function isPositiveNameTerm(term: string, caseInsensitiveKeys: boolean): boolean {
  const m = FilterTermPattern.exec(term);
  return (
    m !== null &&
    isValidFilterTerm(term, caseInsensitiveKeys) &&
    NameFilterKeys.has((m[1] as string).toLowerCase()) &&
    (m[2] === "~" || m[2] === "=")
  );
}

/** A filter that starts with its one group: `(NAMETERM{|NAMETERM})` and at least one `&TERM` after it. */
const GroupedFilterPattern = /^\(([^()&|]+(?:\|[^()&|]+)*)\)((?:&[^()&|]+)+)$/;

/**
 * The top-level shape of a validated filter: the terms joined by `&` outside the group, and whether a `|` joins them at
 * the top level. A group is no top-level `|`: every `&` term applies to all of its alternatives. A filter that is not
 * grouped has all its terms at the top level, joined by `&` or `|`.
 */
export function filterTopLevel(filter: string): { terms: string[]; hasOr: boolean } {
  const grouped = GroupedFilterPattern.exec(filter);
  if (grouped !== null) {
    return { terms: (grouped[2] as string).slice(1).split("&"), hasOr: false };
  }
  return { terms: filter.split(/[&|]/), hasOr: filter.includes("|") };
}

/**
 * Validates a `FILTER` expression: `TERM { ("&" | "|") TERM }` with no parentheses or spaces, or one leading group,
 * `"(" NAMETERM { "|" NAMETERM } ")" "&" TERM { "&" TERM }`, where NAMETERM is a positive `FullyQualifiedName`, `Name`
 * or `ClassName` term. No second group, no nesting, no group after a term, nothing after the group but `&` terms.
 */
export function isValidFilter(value: string, caseInsensitiveKeys = false): boolean {
  if (value.length === 0) {
    return false;
  }
  const grouped = GroupedFilterPattern.exec(value);
  if (grouped !== null) {
    const names = (grouped[1] as string).split("|");
    const rest = (grouped[2] as string).slice(1).split("&");
    return (
      names.every((term) => isPositiveNameTerm(term, caseInsensitiveKeys)) &&
      rest.every((term) => isValidFilterTerm(term, caseInsensitiveKeys))
    );
  }
  return value.split(/[&|]/).every((term) => isValidFilterTerm(term, caseInsensitiveKeys));
}

/**
 * Validates an `RPATH` redirect target: relative, `[A-Za-z]:/`, or `/[a-z]/` under bash and sh only (cmd and
 * PowerShell read `/c/x` as `\c\x` on the current drive). A relative path starts with a letter or `_`, since
 * PowerShell reads a bare `1kb`, `0x10` or `1e2` as a number. No `..`, no segment ending in `.` (Win32 drops it), no
 * Windows device names.
 */
export function isValidRedirectPath(token: string, shell: ShellName): boolean {
  let rest = token;
  if (/^[A-Za-z]:\//.test(rest)) {
    rest = rest.slice(3);
  } else if (/^\/[a-z]\//.test(rest)) {
    if (shell !== "bash" && shell !== "sh") {
      return false;
    }
    rest = rest.slice(3);
  } else if (!/^[A-Za-z_]/.test(rest)) {
    return false;
  }
  if (rest.length === 0) {
    return false;
  }
  const segments = rest.split("/");
  return segments.every((seg) => {
    if (!RedirectSegment.test(seg) || seg.endsWith(".")) {
      return false;
    }
    const base = (seg.split(".")[0] ?? "").toUpperCase();
    return !WindowsDeviceName.test(base);
  });
}

function readPrefixes(
  text: string,
  startPos: number,
  shell: ShellName,
): { env: EnvBinding[]; nextPos: number } | { failure: ParseFailure } {
  const env: EnvBinding[] = [];
  let pos = startPos;

  if (CommandShell.isPowerShell(shell)) {
    while (text.startsWith("$env:", pos)) {
      const m = /^\$env:([A-Za-z0-9_]+)=(?:'([^']*)'|"([^"]*)"); +/.exec(text.slice(pos));
      if (m === null) {
        const tok = readBareToken(text, pos).token;
        return {
          failure: {
            position: pos,
            token: tok,
            expected: `$env:(${AllowedPrefixEnvNames.join("|")})='<value>'; `,
          },
        };
      }
      const name = m[1] as string;
      const value = (m[2] ?? m[3]) as string;
      if (!AllowedNameSet.has(name) || !AllowedValueSet.has(value)) {
        return {
          failure: {
            position: pos,
            token: m[0].trim(),
            expected: `$env:(${AllowedPrefixEnvNames.join("|")})=(${AllowedPrefixEnvValues.join("|")});`,
          },
        };
      }
      env.push({ name: name as AllowedPrefixEnvName, value: value as AllowedPrefixEnvValue });
      pos += m[0].length;
    }
  } else if (isPosixShell(shell)) {
    while (pos < text.length) {
      const m = /^([A-Za-z0-9_]+)=([^ ]+) +/.exec(text.slice(pos));
      if (m === null) {
        break;
      }
      const name = m[1] as string;
      const value = m[2] as string;
      if (!AllowedNameSet.has(name) || !AllowedValueSet.has(value)) {
        return {
          failure: {
            position: pos,
            token: `${name}=${value}`,
            expected: `(${AllowedPrefixEnvNames.join("|")})=(${AllowedPrefixEnvValues.join("|")})`,
          },
        };
      }
      env.push({ name: name as AllowedPrefixEnvName, value: value as AllowedPrefixEnvValue });
      pos += m[0].length;
    }
  }
  return { env, nextPos: pos };
}

type HeadResult =
  | { kind: "test"; nextPos: number }
  | { kind: "recipe"; name: string; nextPos: number }
  | { kind: "mutate"; phase: MutatePhase; nextPos: number }
  | { failure: ParseFailure };

function readHead(text: string, startPos: number, envCount: number): HeadResult {
  const first = readBareToken(text, startPos);
  if (first.token === "dotnet") {
    const afterSpace = skipSpaces(text, first.nextPos);
    if (afterSpace === first.nextPos) {
      return { failure: { position: first.nextPos, token: "", expected: "dotnet test" } };
    }
    const sub = readBareToken(text, afterSpace);
    if (sub.token !== "test") {
      return { failure: { position: afterSpace, token: sub.token, expected: "test" } };
    }
    return { kind: "test", nextPos: sub.nextPos };
  }
  if (first.token === "node" && envCount === 0) {
    // Inner form queued by `just mutate <phase>`: `node scripts/human/mutate.js --phase <phase> --`
    const tokens = text.slice(startPos).split(/ +/);
    if (
      tokens.length === 5 &&
      tokens[1] === "scripts/human/mutate.js" &&
      tokens[2] === "--phase" &&
      MutatePhaseSet.has(tokens[3] ?? "") &&
      tokens[4] === "--"
    ) {
      return { kind: "mutate", phase: tokens[3] as MutatePhase, nextPos: text.length };
    }
    return {
      failure: {
        position: startPos,
        token: text.slice(startPos),
        expected: "node scripts/human/mutate.js --phase <gpumath|compiler|compiler-cuda> --",
      },
    };
  }
  if (first.token === "just" && envCount === 0) {
    const afterSpace = skipSpaces(text, first.nextPos);
    if (afterSpace === first.nextPos) {
      return {
        failure: { position: first.nextPos, token: "", expected: "just <sharedRecipe> or just mutate <phase>" },
      };
    }
    const rec = readBareToken(text, afterSpace);
    if (!RecipeName.test(rec.token)) {
      return { failure: { position: afterSpace, token: rec.token, expected: "<sharedRecipe>" } };
    }
    if (rec.token === "mutate") {
      const phasePos = skipSpaces(text, rec.nextPos);
      if (phasePos === rec.nextPos) {
        return { failure: { position: rec.nextPos, token: "", expected: "gpumath|compiler|compiler-cuda" } };
      }
      const phaseTok = readBareToken(text, phasePos);
      if (!MutatePhaseSet.has(phaseTok.token) || phaseTok.nextPos !== text.length) {
        return {
          failure: {
            position: phasePos,
            token: text.slice(phasePos),
            expected: "gpumath|compiler|compiler-cuda (no extra arguments)",
          },
        };
      }
      return { kind: "mutate", phase: phaseTok.token as MutatePhase, nextPos: phaseTok.nextPos };
    }
    if (rec.nextPos !== text.length) {
      const extra = readBareToken(text, skipSpaces(text, rec.nextPos));
      return {
        failure: {
          position: skipSpaces(text, rec.nextPos),
          token: extra.token,
          expected: "end of command (just recipes take no arguments)",
        },
      };
    }
    return { kind: "recipe", name: rec.token, nextPos: rec.nextPos };
  }
  return {
    failure: {
      position: startPos,
      token: first.token,
      expected: envCount === 0 ? "dotnet test, just <sharedRecipe>, or just mutate <phase>" : "dotnet test",
    },
  };
}

interface ItemsResult {
  project: string | null;
  options: TestOption[];
  filter: string | null;
  logger: string | null;
  argv: string[];
  nextPos: number;
}

function readItems(text: string, startPos: number, shell: ShellName): ItemsResult | { failure: ParseFailure } {
  let pos = startPos;
  let project: string | null = null;
  const options: TestOption[] = [];
  const seenOptions = new Set<TestOption["kind"]>();
  let filter: string | null = null;
  let logger: string | null = null;
  const argv: string[] = [];

  const addOption = (opt: TestOption, tokens: string[], optPos: number, rawTok: string): ParseFailure | null => {
    if (seenOptions.has(opt.kind)) {
      return { position: optPos, token: rawTok, expected: `at most one ${opt.kind} option` };
    }
    seenOptions.add(opt.kind);
    options.push(opt);
    argv.push(...tokens);
    return null;
  };

  while (pos < text.length) {
    const next = skipSpaces(text, pos);
    if (next === pos) {
      return { failure: { position: pos, token: text.slice(pos), expected: "space" } };
    }
    pos = next;
    if (pos >= text.length) {
      break;
    }

    // Stop at redirect start
    const peek = readBareToken(text, pos);
    if (peek.token === ">" || peek.token === ">>" || peek.token === "2>&1") {
      return { project, options, filter, logger, argv, nextPos: pos };
    }

    const tok = peek.token;
    if (tok === "--filter") {
      if (filter !== null) {
        return { failure: { position: pos, token: tok, expected: "at most one --filter" } };
      }
      const valPos = skipSpaces(text, peek.nextPos);
      if (valPos === peek.nextPos) {
        return { failure: { position: peek.nextPos, token: "", expected: 'quoted filter ("KEY=WORD")' } };
      }
      const quoted = readQuotedToken(text, valPos, shell !== "cmd");
      if (quoted === null || !isValidFilter(quoted.value)) {
        const bad = readBareToken(text, valPos).token;
        return {
          failure: {
            position: valPos,
            token: bad,
            expected: 'quoted FILTER (e.g. "Category!=Stress&Category!=Benchmark&Category!=GpuTrap")',
          },
        };
      }
      filter = quoted.value;
      argv.push("--filter", filter);
      pos = quoted.nextPos;
      continue;
    }

    if (tok === "--logger") {
      if (logger !== null) {
        return { failure: { position: pos, token: tok, expected: "at most one --logger" } };
      }
      const valPos = skipSpaces(text, peek.nextPos);
      if (valPos === peek.nextPos) {
        return { failure: { position: peek.nextPos, token: "", expected: "quoted logger" } };
      }
      const quoted = readQuotedToken(text, valPos, false);
      if (quoted === null || (!TrxLoggerPattern.test(quoted.value) && !ConsoleLoggerPattern.test(quoted.value))) {
        const bad = readBareToken(text, valPos).token;
        return {
          failure: {
            position: valPos,
            token: bad,
            expected: '"trx;LogFileName=<name>.trx" or "console;verbosity=normal|detailed|minimal|quiet"',
          },
        };
      }
      logger = quoted.value;
      argv.push("--logger", logger);
      pos = quoted.nextPos;
      continue;
    }

    if (tok === "--no-build") {
      const err = addOption({ kind: "no-build" }, [tok], pos, tok);
      if (err !== null) return { failure: err };
      pos = peek.nextPos;
      continue;
    }
    if (tok === "-nodeReuse:false") {
      const err = addOption({ kind: "no-node-reuse" }, [tok], pos, tok);
      if (err !== null) return { failure: err };
      pos = peek.nextPos;
      continue;
    }
    if (tok === "--disable-build-servers") {
      const err = addOption({ kind: "disable-build-servers" }, [tok], pos, tok);
      if (err !== null) return { failure: err };
      pos = peek.nextPos;
      continue;
    }
    if (tok === "--nologo") {
      const err = addOption({ kind: "nologo" }, [tok], pos, tok);
      if (err !== null) return { failure: err };
      pos = peek.nextPos;
      continue;
    }
    if (tok === "--blame-crash") {
      const err = addOption({ kind: "blame-crash" }, [tok], pos, tok);
      if (err !== null) return { failure: err };
      pos = peek.nextPos;
      continue;
    }

    if (tok === "-c" || tok === "--configuration") {
      const valPos = skipSpaces(text, peek.nextPos);
      const val = valPos === peek.nextPos ? { token: "", nextPos: valPos } : readBareToken(text, valPos);
      if (!Configurations.has(val.token)) {
        return { failure: { position: valPos, token: val.token, expected: "Debug or Release" } };
      }
      const err = addOption(
        { kind: "configuration", flag: tok, value: val.token as "Debug" | "Release" },
        [tok, val.token],
        pos,
        tok,
      );
      if (err !== null) return { failure: err };
      pos = val.nextPos;
      continue;
    }

    if (tok === "-v" || tok === "--verbosity") {
      const valPos = skipSpaces(text, peek.nextPos);
      const val = valPos === peek.nextPos ? { token: "", nextPos: valPos } : readBareToken(text, valPos);
      if (!VerbosityValues.has(val.token)) {
        return { failure: { position: valPos, token: val.token, expected: "q|quiet|m|minimal|n|normal|d|detailed" } };
      }
      const err = addOption(
        {
          kind: "verbosity",
          flag: tok,
          value: val.token as "q" | "quiet" | "m" | "minimal" | "n" | "normal" | "d" | "detailed",
        },
        [tok, val.token],
        pos,
        tok,
      );
      if (err !== null) return { failure: err };
      pos = val.nextPos;
      continue;
    }

    if (tok === "--blame-crash-dump-type") {
      const valPos = skipSpaces(text, peek.nextPos);
      const val = valPos === peek.nextPos ? { token: "", nextPos: valPos } : readBareToken(text, valPos);
      if (!DumpTypes.has(val.token)) {
        return { failure: { position: valPos, token: val.token, expected: "mini or full" } };
      }
      const err = addOption(
        { kind: "blame-crash-dump-type", value: val.token as "mini" | "full" },
        [tok, val.token],
        pos,
        tok,
      );
      if (err !== null) return { failure: err };
      pos = val.nextPos;
      continue;
    }

    if (tok === "--blame-hang-timeout") {
      const valPos = skipSpaces(text, peek.nextPos);
      const val = valPos === peek.nextPos ? { token: "", nextPos: valPos } : readBareToken(text, valPos);
      if (!DurationPattern.test(val.token)) {
        return { failure: { position: valPos, token: val.token, expected: "<digits>s or <digits>m" } };
      }
      const err = addOption({ kind: "blame-hang-timeout", duration: val.token }, [tok, val.token], pos, tok);
      if (err !== null) return { failure: err };
      pos = val.nextPos;
      continue;
    }

    if (isValidProject(tok)) {
      if (project !== null) {
        return { failure: { position: pos, token: tok, expected: "at most one project path" } };
      }
      project = tok;
      argv.push(tok);
      pos = peek.nextPos;
      continue;
    }

    return {
      failure: {
        position: pos,
        token: tok,
        expected: "tests/<project>, allowed option, --filter, --logger, or redirect",
      },
    };
  }

  return { project, options, filter, logger, argv, nextPos: pos };
}

function readRedirect(
  text: string,
  startPos: number,
  shell: ShellName,
): { redirect: CommandRedirect; nextPos: number } | { failure: ParseFailure } {
  if (startPos >= text.length) {
    return { redirect: { stdout: null, append: false, mergeStderr: false }, nextPos: startPos };
  }
  const first = readBareToken(text, startPos);
  if (first.token === "2>&1") {
    if (first.nextPos !== text.length) {
      const extraPos = skipSpaces(text, first.nextPos);
      return {
        failure: { position: extraPos, token: readBareToken(text, extraPos).token, expected: "end of command" },
      };
    }
    return { redirect: { stdout: null, append: false, mergeStderr: true }, nextPos: first.nextPos };
  }
  if (first.token !== ">" && first.token !== ">>") {
    return { failure: { position: startPos, token: first.token, expected: "> <path>, >> <path>, or 2>&1" } };
  }
  const append = first.token === ">>";
  const pathPos = skipSpaces(text, first.nextPos);
  if (pathPos === first.nextPos) {
    return { failure: { position: first.nextPos, token: "", expected: "space and redirect path" } };
  }
  const pathTok = readBareToken(text, pathPos);
  if (!isValidRedirectPath(pathTok.token, shell)) {
    return {
      failure: {
        position: pathPos,
        token: pathTok.token,
        expected: "safe redirect path (starts with a letter or _, no '..', backslashes, trailing dots or device names)",
      },
    };
  }
  let pos = pathTok.nextPos;
  let mergeStderr = false;
  if (pos < text.length) {
    const nextPos = skipSpaces(text, pos);
    const tail = readBareToken(text, nextPos);
    if (tail.token !== "2>&1" || tail.nextPos !== text.length) {
      return { failure: { position: nextPos, token: tail.token, expected: "optional 2>&1 at end of command" } };
    }
    mergeStderr = true;
    pos = tail.nextPos;
  }
  return { redirect: { stdout: pathTok.token, append, mergeStderr }, nextPos: pos };
}

/** Parses `command` and returns either the structured `SharedCommand` or the first `ParseFailure`. */
export function parseSharedCommandDetailed(
  command: string,
  shell: ShellName,
): { ok: true; value: SharedCommand } | { ok: false; failure: ParseFailure } {
  if (command.length > MaxCommandLength) {
    return {
      ok: false,
      failure: {
        position: MaxCommandLength,
        token: `(${command.length} chars)`,
        expected: `at most ${MaxCommandLength} characters`,
      },
    };
  }
  if (!PrintableAscii.test(command)) {
    return {
      ok: false,
      failure: { position: 0, token: "", expected: "printable ASCII characters and spaces only (no tabs/newlines)" },
    };
  }
  const text = command.replace(/^ +| +$/g, "");
  if (text.length === 0) {
    return { ok: false, failure: { position: 0, token: "", expected: "dotnet test or just <sharedRecipe>" } };
  }

  const pref = readPrefixes(text, 0, shell);
  if ("failure" in pref) {
    return { ok: false, failure: pref.failure };
  }
  const head = readHead(text, pref.nextPos, pref.env.length);
  if ("failure" in head) {
    return { ok: false, failure: head.failure };
  }
  if (head.kind === "recipe") {
    return { ok: true, value: { kind: "recipe", name: head.name } };
  }
  if (head.kind === "mutate") {
    return { ok: true, value: { kind: "mutate", phase: head.phase } };
  }

  const items = readItems(text, head.nextPos, shell);
  if ("failure" in items) {
    return { ok: false, failure: items.failure };
  }
  const redir = readRedirect(text, items.nextPos, shell);
  if ("failure" in redir) {
    return { ok: false, failure: redir.failure };
  }
  return {
    ok: true,
    value: {
      kind: "test",
      env: pref.env,
      project: items.project,
      options: items.options,
      filter: items.filter,
      logger: items.logger,
      redirect: redir.redirect,
      argv: items.argv,
    },
  };
}

/** Parses a command in the allow-listed GPU-share language for `shell`, or returns null if outside the grammar. */
export function parseSharedCommand(command: string, shell: ShellName): SharedCommand | null {
  const result = parseSharedCommandDetailed(command, shell);
  return result.ok ? result.value : null;
}

export const DefaultExample =
  'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda --no-build --filter "Category!=Stress&Category!=Benchmark&Category!=GpuTrap"';

export interface RefusalOptions {
  /** Present when `planBuildStep` split the original command into a CPU build job and a GPU test step. */
  splitBuild?: {
    build: string;
    originalCommand: string;
  };
  /** Configured `sharedRecipes` names, so non-shared recipes are reported accurately and not suggested as accepted. */
  sharedRecipes?: readonly string[];
}

interface ExtractedExample {
  /** The accepted form, or null when no form in the share language keeps the selection of the command. */
  example: string | null;
  dropped: string[];
  /** Filters written differently from the command but selecting the same tests, as `"old" as "new"`. */
  rewritten: string[];
  /** Why there is no form (set when `example` is null). */
  reason: string | null;
}

function noForm(reason: string): ExtractedExample {
  return { example: null, dropped: [], rewritten: [], reason };
}

function formOf(example: string, dropped: string[], rewritten: string[] = []): ExtractedExample {
  return { example, dropped, rewritten, reason: null };
}

const DefaultForm: ExtractedExample = formOf(DefaultExample, []);

/** Options that choose which tests, projects or frameworks run: dropping one can widen the selection. */
const SelectionOption =
  /^(?:--|--filter|--testcasefilter|--tests|-t|--settings|-s|--test-modules|--solution|--project|-f|--framework|-p|\/p|-property|--property|\/property)(?:[=:]|$)/i;

/**
 * Options the form may drop because they cannot change which tests or binaries run, with their arity (the number of
 * separate value tokens). Anything else that the form would drop (an unknown option, an extra argument, `-c`, `-r`,
 * `-a`, `--os`, `-e`, `--test-adapter-path`, ...) gives no form: the list fails closed.
 */
const HarmlessOptions: ReadonlyMap<string, 0 | 1> = new Map<string, 0 | 1>([
  ["--no-restore", 0], // skips the restore step
  ["--no-build", 0], // a repeated flag
  ["--nologo", 0], // banner
  ["--disable-build-servers", 0], // a repeated flag
  ["-nodeReuse", 0], // node reuse, as -nodeReuse:false
  ["--results-directory", 1], // where result files go
  ["--diag", 1], // diagnostic log file
  ["-d", 1], // short for --diag
  ["-bl", 0], // binary log, as -bl or -bl:<file>
  ["/bl", 0], // binary log, as /bl or /bl:<file>
  ["--collect", 1], // data collector: adds output, no selection
  ["-v", 1], // verbosity
  ["--verbosity", 1], // verbosity
  ["--logger", 1], // result output
  ["-l", 1], // short for --logger
  ["--blame", 0], // the --blame* options only watch the test host
  ["--blame-crash", 0],
  ["--blame-hang", 0],
  ["--blame-crash-collect-always", 0],
  ["--blame-crash-dump-type", 1],
  ["--blame-hang-dump-type", 1],
  ["--blame-hang-timeout", 1],
]);

/** How a harmless option is written: its name and whether its value is attached (`name:value`, `name=value`). */
function harmlessOption(token: string): { arity: 0 | 1; attached: boolean } | null {
  const direct = HarmlessOptions.get(token);
  if (direct !== undefined) {
    return { arity: direct, attached: false };
  }
  const cut = token.search(/[=:]/);
  if (cut > 0 && HarmlessOptions.has(token.slice(0, cut))) {
    return { arity: 0, attached: true };
  }
  return null;
}

/**
 * Whether every argument of a shared `just` recipe may be dropped: the recipes forward them to `dotnet test`, so each
 * must be a harmless option (with its value), and anything else (a test name, `--filter`, `--dry-run`, an unknown
 * option) fails closed.
 */
function recipeArgumentsAreHarmless(args: readonly string[]): boolean {
  for (let i = 0; i < args.length; i++) {
    // The recipes build before they test, so --no-build is what keeps the binaries the command meant to run
    const option = args[i] === "--no-build" ? null : harmlessOption(args[i] as string);
    if (option === null) {
      return false;
    }
    if (option.arity === 1 && !option.attached) {
      // A missing value, or one that reads as another option, leaves it unclear which token the option takes
      const value = args[i + 1];
      if (value === undefined || value.startsWith("-")) {
        return false;
      }
      i++;
    }
  }
  return true;
}

/** Why the form cannot drop `token`, which is not on the harmless list. */
function dropReason(token: string): string {
  if (SelectionOption.test(token)) {
    return `dropping ${shortToken(token)} would change which tests run`;
  }
  if (!token.startsWith("-") && !token.startsWith("/")) {
    return `dropping ${shortToken(token)} (a project or argument the form cannot carry) would change which tests run`;
  }
  return `dropping ${shortToken(token)}, which is not known to leave the selection alone, could change which tests or binaries run`;
}

/** A filter spelled in the share language with the same selection, or the reason there is none. */
type FilterForm = { form: string } | { reason: string };

/**
 * The filter spelled in the share language with the same selection: a filter the language accepts as written, or a
 * lone group of positive name terms `(A|B)` as the flat `A|B`. Nothing else is rewritten: spaces are not removed
 * (a vstest value may be literal), and nested groups, negated terms in a group and unknown keys have no
 * same-selection form.
 */
function rewriteFilter(inner: string): FilterForm {
  if (isValidFilter(inner)) {
    return { form: inner };
  }
  if (/\s/.test(inner)) {
    return {
      reason: `the filter ${shortToken(`"${inner}"`)} contains spaces, which the share filter language does not take (the same filter without them may select other tests)`,
    };
  }
  const lone = /^\(([^()&|]+(?:\|[^()&|]+)*)\)$/.exec(inner);
  if (lone !== null) {
    const names = (lone[1] as string).split("|");
    if (names.every((term) => isPositiveNameTerm(term, false))) {
      const flat = names.join("|");
      if (isValidFilter(flat)) {
        return { form: flat };
      }
    }
  }
  return {
    reason: `the filter ${shortToken(`"${inner}"`)} has no spelling in the share filter language that selects the same tests`,
  };
}

/** Environment variables that cannot change which tests run, so dropping one keeps the selection. */
const HarmlessEnvNames: ReadonlySet<string> = new Set([
  "DiffEngine_Disabled", // only keeps the snapshot diff viewer from opening
  "DOTNET_CLI_UI_LANGUAGE", // language of the CLI messages
  "DOTNET_NOLOGO", // hides the first-run banner
  "DOTNET_CLI_TELEMETRY_OPTOUT", // telemetry only
  "DOTNET_SKIP_FIRST_TIME_EXPERIENCE", // first-run message only
]);

/** The first dropped environment assignment that could change which tests run, or null. */
function selectingPrefix(droppedPrefixes: readonly string[]): string | null {
  for (const raw of droppedPrefixes) {
    const m = /^(?:\$env:)?([A-Za-z_][A-Za-z0-9_]*)=/.exec(raw);
    if (m === null || !HarmlessEnvNames.has(m[1] as string)) {
      return raw;
    }
  }
  return null;
}

/** The arguments after a recipe-like head up to the first command separator, without output redirections. */
function headArguments(tailTokens: readonly string[]): string[] {
  const args: string[] = [];
  for (let i = 0; i < tailTokens.length; i++) {
    const t = tailTokens[i] as string;
    if (isCommandSeparator(t)) {
      break;
    }
    if (t === ">" || t === ">>") {
      i++;
    } else if (t !== "2>&1") {
      args.push(t);
    }
  }
  return args;
}

function unquoteSimple(token: string): string {
  if (token.length >= 2) {
    const first = token.charAt(0);
    const last = token.charAt(token.length - 1);
    if ((first === '"' && last === '"') || (first === "'" && last === "'")) {
      return token.slice(1, -1);
    }
  }
  return token;
}

/**
 * Splits `rest` into shell-like tokens while isolating unquoted command separators (`&&`, `||`, `;`, `|`, `\r`, `\n`)
 * so trailing chained commands are cleanly dropped without contaminating kept items.
 */
function tokenizeForExample(rest: string): string[] {
  const tokens: string[] = [];
  let i = 0;
  while (i < rest.length) {
    const ch = rest.charAt(i);
    if (ch === " " || ch === "\t") {
      i++;
      continue;
    }
    if (ch === "\r" || ch === "\n") {
      tokens.push("\n");
      while (i < rest.length && (rest.charAt(i) === "\r" || rest.charAt(i) === "\n")) {
        i++;
      }
      continue;
    }
    if (ch === ";" || ch === "|") {
      if (ch === "|" && rest.charAt(i + 1) === "|") {
        tokens.push("||");
        i += 2;
      } else {
        tokens.push(ch);
        i++;
      }
      continue;
    }
    if (ch === "&" && rest.charAt(i + 1) === "&") {
      tokens.push("&&");
      i += 2;
      continue;
    }
    if (ch === '"' || ch === "'") {
      let end = i + 1;
      while (end < rest.length && rest.charAt(end) !== ch) {
        end++;
      }
      if (end < rest.length) {
        end++;
      }
      tokens.push(rest.slice(i, end));
      i = end;
      continue;
    }
    let end = i;
    while (end < rest.length) {
      const c = rest.charAt(end);
      if (c === " " || c === "\t" || c === "\r" || c === "\n" || c === ";" || c === "|") {
        break;
      }
      if (c === "&" && rest.charAt(end + 1) === "&") {
        break;
      }
      end++;
    }
    tokens.push(rest.slice(i, end));
    i = end;
  }
  return tokens;
}

function isCommandSeparator(token: string): boolean {
  return token === ";" || token === "|" || token === "||" || token === "&&" || token === "\n";
}

/**
 * Strips leading env-assignment prefixes (PowerShell `$env:NAME=...;` and POSIX `NAME=...`), separating those that
 * are valid in `shell` from those that must be dropped.
 */
function peelLeadingPrefixes(
  trimmed: string,
  shell: ShellName,
): { keptPrefixes: string[]; droppedPrefixes: string[]; rest: string } {
  const keptPrefixes: string[] = [];
  const droppedPrefixes: string[] = [];
  const pwsh = CommandShell.isPowerShell(shell);
  const posix = isPosixShell(shell);
  let pos = 0;

  while (pos < trimmed.length) {
    while (pos < trimmed.length && (trimmed.charAt(pos) === " " || trimmed.charAt(pos) === "\t")) {
      pos++;
    }
    const slice = trimmed.slice(pos);
    // PowerShell `$env:NAME='v';` or `$env:NAME="v";` or bare `$env:NAME=v;`
    const psQuoted = /^\$env:([A-Za-z0-9_]+)=(?:'([^']*)'|"([^"]*)");[ \t]*/.exec(slice);
    if (psQuoted !== null) {
      const name = psQuoted[1] as string;
      const value = (psQuoted[2] ?? psQuoted[3]) as string;
      const raw = psQuoted[0].trim();
      if (pwsh && AllowedNameSet.has(name) && AllowedValueSet.has(value)) {
        keptPrefixes.push(raw);
      } else {
        droppedPrefixes.push(raw);
      }
      pos += psQuoted[0].length;
      continue;
    }
    const psBare = /^\$env:([A-Za-z0-9_]+)=[^;\r\n]*;[ \t]*/.exec(slice);
    if (psBare !== null) {
      droppedPrefixes.push(psBare[0].trim());
      pos += psBare[0].length;
      continue;
    }
    // POSIX `NAME=VALUE `
    const shAssign = /^([A-Za-z_][A-Za-z0-9_]*)=([^ \t\r\n;]+)[ \t]+/.exec(slice);
    if (shAssign !== null) {
      const name = shAssign[1] as string;
      const value = shAssign[2] as string;
      const raw = `${name}=${value}`;
      if (posix && AllowedNameSet.has(name) && AllowedValueSet.has(value)) {
        keptPrefixes.push(raw);
      } else {
        droppedPrefixes.push(raw);
      }
      pos += shAssign[0].length;
      continue;
    }
    break;
  }

  return { keptPrefixes, droppedPrefixes, rest: trimmed.slice(pos) };
}

function buildDotnetTestExample(
  restAfterHead: string,
  shell: ShellName,
  keptPrefixes: string[],
  droppedPrefixes: string[],
  omitSplitNoBuild: boolean,
): ExtractedExample {
  const tokens = tokenizeForExample(restAfterHead);
  const kept: string[] = [];
  const dropped: string[] = [...droppedPrefixes];
  const seenOptions = new Set<TestOption["kind"]>();
  let hasProject = false;
  let hasFilter = false;
  let hasLogger = false;
  let redirectStdout: { op: ">" | ">>"; path: string } | null = null;
  let mergeStderr = false;
  const rewritten: string[] = [];
  let unsafeReason: string | null = null;
  const refuseForm = (reason: string): void => {
    unsafeReason ??= reason;
  };
  // Drops the option at tokens[i] (and its value token) and returns the index of its last token. Only an option on the
  // harmless list may be dropped; anything else gives no form.
  const dropOption = (i: number): number => {
    const t = tokens[i] as string;
    const harmless = harmlessOption(t);
    if (harmless === null) {
      dropped.push(t);
      refuseForm(dropReason(t));
      return i;
    }
    const next = tokens[i + 1];
    if (harmless.arity === 1 && next !== undefined && !isCommandSeparator(next) && !next.startsWith("-")) {
      dropped.push(`${t} ${next}`);
      return i + 1;
    }
    dropped.push(t);
    return i;
  };

  for (let i = 0; i < tokens.length; i++) {
    const t = tokens[i] as string;
    if (isCommandSeparator(t)) {
      for (let j = i; j < tokens.length; j++) {
        const tail = tokens[j] as string;
        if (tail !== "\n") {
          dropped.push(tail);
        }
      }
      break;
    }

    if (t === "--no-build") {
      if (omitSplitNoBuild && !seenOptions.has("no-build")) {
        seenOptions.add("no-build");
        continue;
      }
      if (!seenOptions.has("no-build")) {
        seenOptions.add("no-build");
        kept.push(t);
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "-nodeReuse:false") {
      if (!seenOptions.has("no-node-reuse")) {
        seenOptions.add("no-node-reuse");
        kept.push(t);
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--disable-build-servers") {
      if (!seenOptions.has("disable-build-servers")) {
        seenOptions.add("disable-build-servers");
        kept.push(t);
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--nologo") {
      if (!seenOptions.has("nologo")) {
        seenOptions.add("nologo");
        kept.push(t);
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--blame-crash") {
      if (!seenOptions.has("blame-crash")) {
        seenOptions.add("blame-crash");
        kept.push(t);
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "-c" || t === "--configuration") {
      const next = tokens[i + 1];
      if (next !== undefined && Configurations.has(next)) {
        i++;
        if (!seenOptions.has("configuration")) {
          seenOptions.add("configuration");
          kept.push(t, next);
        } else {
          dropped.push(`${t} ${next}`);
          refuseForm(`dropping the repeated ${t} ${next} could change which binaries run`);
        }
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "-v" || t === "--verbosity") {
      const next = tokens[i + 1];
      if (next !== undefined && VerbosityValues.has(next)) {
        i++;
        if (!seenOptions.has("verbosity")) {
          seenOptions.add("verbosity");
          kept.push(t, next);
        } else {
          dropped.push(`${t} ${next}`);
        }
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--blame-crash-dump-type") {
      const next = tokens[i + 1];
      if (next !== undefined && DumpTypes.has(next)) {
        i++;
        if (!seenOptions.has("blame-crash-dump-type")) {
          seenOptions.add("blame-crash-dump-type");
          kept.push(t, next);
        } else {
          dropped.push(`${t} ${next}`);
        }
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--blame-hang-timeout") {
      const next = tokens[i + 1];
      if (next !== undefined && DurationPattern.test(next)) {
        i++;
        if (!seenOptions.has("blame-hang-timeout")) {
          seenOptions.add("blame-hang-timeout");
          kept.push(t, next);
        } else {
          dropped.push(`${t} ${next}`);
        }
      } else {
        i = dropOption(i);
      }
      continue;
    }
    if (t === "--filter") {
      const next = tokens[i + 1];
      if (next !== undefined && !isCommandSeparator(next) && !next.startsWith("-")) {
        i++;
        const inner = unquoteSimple(next);
        const form: FilterForm = hasFilter
          ? { reason: "a second --filter would be dropped, and the last one may be the one that selects" }
          : rewriteFilter(inner);
        if ("form" in form) {
          hasFilter = true;
          kept.push("--filter", `"${form.form}"`);
          if (form.form !== inner) {
            rewritten.push(`${shortToken(`"${inner}"`)} as "${shortToken(form.form)}"`);
          }
        } else {
          // Dropping the filter would run every test of the project, so no form is printed.
          dropped.push(`--filter ${next}`);
          refuseForm(form.reason);
        }
      } else {
        dropped.push(t);
        refuseForm("--filter has no value, so the command's selection is unclear");
      }
      continue;
    }
    if (t === "--logger") {
      const next = tokens[i + 1];
      if (next !== undefined && !isCommandSeparator(next) && !next.startsWith("-")) {
        i++;
        const inner = unquoteSimple(next);
        if (!hasLogger && (TrxLoggerPattern.test(inner) || ConsoleLoggerPattern.test(inner))) {
          hasLogger = true;
          kept.push("--logger", `"${inner}"`);
        } else {
          dropped.push(`--logger ${next}`);
        }
      } else {
        dropped.push(t);
      }
      continue;
    }
    if (t === ">" || t === ">>") {
      const next = tokens[i + 1];
      if (next !== undefined && !isCommandSeparator(next)) {
        const unquoted = unquoteSimple(next);
        if (redirectStdout === null && isValidRedirectPath(unquoted, shell)) {
          i++;
          redirectStdout = { op: t, path: unquoted };
        } else if (!next.startsWith("-")) {
          i++;
          dropped.push(`${t} ${next}`);
        } else {
          dropped.push(t);
        }
      } else {
        dropped.push(t);
      }
      continue;
    }
    if (/^(?:\d|&|\*)?>>?/.test(t) && t !== "2>&1") {
      // Another output redirection of the shell (`2> f`, `&> f`, `>f`): it cannot change which tests run.
      const target = /^(?:\d|&|\*)?>>?$/.test(t) ? tokens[i + 1] : undefined;
      if (target !== undefined && !isCommandSeparator(target)) {
        dropped.push(`${t} ${target}`);
        i++;
      } else {
        dropped.push(t);
      }
      continue;
    }
    if (t === "2>&1") {
      if (!mergeStderr) {
        mergeStderr = true;
      } else {
        dropped.push(t);
      }
      continue;
    }
    if (!hasProject && isValidProject(t)) {
      hasProject = true;
      kept.push(t);
      continue;
    }
    i = dropOption(i);
  }

  if (unsafeReason !== null) {
    return noForm(unsafeReason);
  }

  const hasAnyKept = keptPrefixes.length > 0 || kept.length > 0 || redirectStdout !== null || mergeStderr;
  if (!hasAnyKept) {
    return DefaultForm;
  }

  const parts: string[] = [];
  if (keptPrefixes.length > 0) {
    parts.push(...keptPrefixes);
  }
  parts.push("dotnet", "test");
  parts.push(...kept);
  if (redirectStdout !== null) {
    parts.push(redirectStdout.op, redirectStdout.path);
  }
  if (mergeStderr) {
    parts.push("2>&1");
  }
  return formOf(parts.join(" "), dropped, rewritten);
}

function buildAcceptedExampleCore(command: string, shell: ShellName, options?: RefusalOptions): ExtractedExample {
  const trimmed = command.trim();
  const { keptPrefixes, droppedPrefixes, rest } = peelLeadingPrefixes(trimmed, shell);

  const droppedEnv = selectingPrefix(droppedPrefixes);
  const envReason = (): ExtractedExample =>
    noForm(`dropping the environment setting ${shortToken(droppedEnv ?? "")} could change which tests run`);

  const dotnetHead = /^dotnet[ \t]+test(?=$|[ \t\r\n;|&])/.exec(rest);
  if (dotnetHead !== null) {
    if (droppedEnv !== null) {
      return envReason();
    }
    const omitSplitNoBuild =
      options?.splitBuild !== undefined && !/(?:^|\s)--no-build(?:\s|$)/i.test(options.splitBuild.originalCommand);
    const built = buildDotnetTestExample(
      rest.slice(dotnetHead[0].length),
      shell,
      keptPrefixes,
      droppedPrefixes,
      omitSplitNoBuild,
    );
    if (built.example === null || parseSharedCommand(built.example, shell) !== null) {
      return built;
    }
    return DefaultForm;
  }

  const allPrefixesDropped = [...keptPrefixes, ...droppedPrefixes];

  const justMutateHead = /^just[ \t]+mutate(?=$|[ \t\r\n;|&])/.exec(rest);
  if (justMutateHead !== null) {
    if (droppedEnv !== null) {
      return envReason();
    }
    const tailTokens = tokenizeForExample(rest.slice(justMutateHead[0].length)).filter((t) => t !== "\n");
    const args = headArguments(tailTokens);
    const firstArg = args[0];
    let phase: MutatePhase = "gpumath";
    if (firstArg !== undefined) {
      if (!MutatePhaseSet.has(firstArg)) {
        return noForm(
          `the phase ${shortToken(firstArg)} is not one the form can name, and another phase mutates other code`,
        );
      }
      phase = firstArg as MutatePhase;
    }
    if (args.length > 1) {
      return noForm(`dropping ${shortToken(args.slice(1).join(" "))} would change which mutants run`);
    }
    const example = `just mutate ${phase}`;
    return parseSharedCommand(example, shell) !== null
      ? formOf(example, [...allPrefixesDropped, ...(firstArg !== undefined ? tailTokens.slice(1) : tailTokens)])
      : DefaultForm;
  }

  const nodeMutateHead = /^node[ \t]+scripts\/human\/mutate\.js(?=$|[ \t\r\n;|&])/.exec(rest);
  if (nodeMutateHead !== null) {
    if (droppedEnv !== null) {
      return envReason();
    }
    const tailTokens = tokenizeForExample(rest.slice(nodeMutateHead[0].length)).filter((t) => t !== "\n");
    const args = headArguments(tailTokens);
    let phase: MutatePhase = "gpumath";
    const leftovers: string[] = [];
    const consumed: string[] = [];
    for (let i = 0; i < args.length; i++) {
      const tok = args[i] as string;
      const value =
        tok === "--phase" ? args[i + 1] : tok.startsWith("--phase=") ? tok.slice("--phase=".length) : undefined;
      if (value !== undefined && MutatePhaseSet.has(value)) {
        phase = value as MutatePhase;
        consumed.push(tok);
        if (tok === "--phase") {
          consumed.push(value);
          i++;
        }
      } else if (tok === "--") {
        // mutate.js forwards everything after "--" to Stryker; a forwarded argument is never a wrapper option
        consumed.push(tok);
        leftovers.push(...args.slice(i + 1));
        break;
      } else {
        leftovers.push(tok);
      }
    }
    if (leftovers.length > 0) {
      return noForm(`dropping ${shortToken(leftovers.join(" "))} would change which mutants run`);
    }
    const example = `just mutate ${phase}`;
    const notInForm = tailTokens.filter((t) => !consumed.includes(t));
    return parseSharedCommand(example, shell) !== null
      ? formOf(example, [...allPrefixesDropped, ...notInForm])
      : DefaultForm;
  }

  const justRecipeHead = /^just[ \t]+([A-Za-z][A-Za-z0-9_-]*)(?=$|[ \t\r\n;|&])/.exec(rest);
  if (justRecipeHead !== null) {
    const recipeName = justRecipeHead[1] as string;
    const allowedByConfig = options?.sharedRecipes === undefined || options.sharedRecipes.includes(recipeName);
    if (allowedByConfig) {
      if (droppedEnv !== null) {
        return envReason();
      }
      const tailTokens = tokenizeForExample(rest.slice(justRecipeHead[0].length)).filter((t) => t !== "\n");
      const dropped = [...allPrefixesDropped, ...tailTokens];
      const recipeArgs = headArguments(tailTokens);
      if (!recipeArgumentsAreHarmless(recipeArgs)) {
        // A filter, a test name or another selecting argument of the recipe would be dropped, which widens the run.
        return noForm(
          `dropping the arguments of just ${recipeName} (${shortToken(recipeArgs.join(" "))}) would change which tests run`,
        );
      }
      const example = `just ${recipeName}`;
      if (parseSharedCommand(example, shell) !== null) {
        return formOf(example, dropped);
      }
    }
    return DefaultForm;
  }

  return DefaultForm;
}

/**
 * A command that may run tests in some form, failing closed: any dotnet command but `dotnet build`, `dotnet-stryker`, any
 * just recipe, any node script (test-memory.js, mutate.js, ...), any executable.
 */
const RunsTests =
  /(?:^|[\s;&|])(?:dotnet(?:\.exe)?[ \t]+(?!build(?=$|[ \t\r\n;|&]))\S+|dotnet-stryker|just[ \t]+\S+|node[ \t]+\S+|\S+\.exe["']?)(?=$|[ \t\r\n;|&])/i;

/**
 * The accepted form of a refused command, or a form with no example and its reason. The form never selects a test the
 * command would not: a dropped or unrewritable `--filter` (or another option that picks tests) gives no form, and so does
 * a fallback to the generic example when the command names a filter, since that example runs other tests.
 */
function buildAcceptedExample(command: string, shell: ShellName, options?: RefusalOptions): ExtractedExample {
  const built = buildAcceptedExampleCore(command, shell, options);
  // Only the generic fallback object is checked here: a command whose own extraction yields the same text as the
  // generic example (the example plus a harmless option) keeps its form
  if (built === DefaultForm && RunsTests.test(command)) {
    // The generic example is another project's tests: it may only stand for a command that runs none.
    return noForm("the command runs tests, and the generic example would run other tests than it");
  }
  if (built === DefaultForm && /--filter/i.test(command)) {
    return noForm("no spelling of this command in the share language selects the same tests");
  }
  return built;
}

/** A token cut to 80 characters for the refusal message. */
function shortToken(token: string): string {
  // A quoted token may hold a line break; shown raw it would split the three-line refusal
  const oneLine = token.replace(/\r/g, "\\r").replace(/\n/g, "\\n");
  return oneLine.length > 80 ? `${oneLine.slice(0, 77)}...` : oneLine;
}

/**
 * Formats the refusal message for a `--gpu` command outside the allow-listed language (each quoted token cut to 80
 * characters):
 * - optional line 0 (when build-split occurred): notes that `<build>` would run first as a CPU job, that the test part's
 *   redirects (when it has any) append after the split, that nothing was queued, and that the refusal applies to the test part;
 * - line 1: where parsing stopped (within the test part when split) and what was expected;
 * - line 2: an accepted example verified by `parseSharedCommand(example, shell)` (falling back to `DefaultExample`), naming dropped tokens;
 * - line 3: hint to re-queue with `--gpu-exclusive` if exclusive GPU access is intended.
 */
export function formatOutsideLanguageRefusal(command: string, shell: ShellName, options?: RefusalOptions): string {
  const parsed = parseSharedCommandDetailed(command, shell);
  const inTestPart = options?.splitBuild !== undefined ? " in test part" : "";
  let where: string;
  if (parsed.ok) {
    if (parsed.value.kind === "recipe" && options?.sharedRecipes !== undefined) {
      where = `recipe '${parsed.value.name}' is not in sharedRecipes (${options.sharedRecipes.join(", ")}).`;
    } else {
      where = "command is not accepted for shared --gpu.";
    }
  } else {
    const rawTok = parsed.failure.token;
    const shownTok = shortToken(rawTok);
    // The length failure's token is already "(5020 chars)"
    const tokenNote = shownTok === "" ? "" : /^\(\d+ chars\)$/.test(shownTok) ? ` ${shownTok}` : ` (${shownTok})`;
    where =
      `outside --gpu command language${inTestPart} at pos ${parsed.failure.position}` +
      `${tokenNote}: expected ${parsed.failure.expected}.`;
  }

  const { example, dropped, rewritten, reason } = buildAcceptedExample(command, shell, options);
  const rewrittenNote = rewritten.length > 0 ? ` (filter rewritten, same tests: ${rewritten.join(", ")})` : "";
  const droppedNote =
    dropped.length > 0
      ? ` (dropped: ${dropped.slice(0, 4).map(shortToken).join(", ")}${dropped.length > 4 ? ", ..." : ""})`
      : "";

  const lines: string[] = [];
  if (options?.splitBuild !== undefined) {
    lines.push(
      `[gpu-share] \`${shortToken(options.splitBuild.build)}\` would run first as a CPU job` +
        (command.includes(">>") ? " and the test part's redirects append (>>) after the split" : "") +
        "; nothing was queued, and the refusal below applies to the test part.",
    );
  }
  lines.push(
    `[gpu-share] ${where}`,
    example === null ? `No accepted form: ${reason}.` : `Accepted form: ${example}${rewrittenNote}${droppedNote}`,
    "Re-queue with --gpu-exclusive to run this command with exclusive GPU access.",
  );
  return lines.join("\n");
}
