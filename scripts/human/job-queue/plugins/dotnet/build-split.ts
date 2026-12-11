// The build step of run --gpu (planBuildStep): a command whose dotnet test builds first would hold the GPU turn for
// the whole build, while the GPU idles. The plan moves the builds out: the client runs them as a job of their own,
// without the GPU, and then the tests with --no-build under the GPU turn.
//
//   dotnet build A && dotnet test P -c Release --filter X
//   -> build: dotnet build A && dotnet build P -c Release
//   -> tests: dotnet test --no-build P -c Release --filter X
//
// Only a plain command is planned: segments joined by && only, each a dotnet build or dotnet test, every build before
// the first test, with no shell syntax outside quotes that could change where a segment or a word ends (substitutions,
// input redirections, pipes, other separators, escapes, a line break), and every option of a test known to be either
// an option the build needs too (passed on: configuration, framework, runtime, properties, the MSBuild switches) or one
// only the test run reads (left out of the build). A segment may start with environment assignments (bash: A=b) and
// end with output redirections to a file (> f, >> f, 2> f, 2>&1, &> f, PowerShell *> f); both stay with the segment,
// and the build of a test gets them too, the test then appending (>>) to the file the build wrote, as the one command
// did. A leading export A=b; (bash) or $env:A='b'; (PowerShell) goes in front of both steps. One leading
// `cd <dir> &&` (one word, quoted or not) is planned as if the rest were the command and goes in front of both steps,
// before the variable prefix. Anything else gives no plan, and the command runs as before: a test that names no
// project, a test of an assembly (.dll), an unknown option, a build after a test, a cd anywhere else.

import {
  bare,
  rawWords,
  readCommandLine,
  segmentParts,
  segmentsOf,
  variablePrefix,
  type ShellName,
} from "../../plugin-api.ts";

export interface BuildStep {
  /** The builds, joined by &&: the explicit builds before the first test, then one build per test that builds. */
  build: string;
  /** The command with --no-build added to each dotnet test that built before. */
  tests: string;
}

// Options of dotnet test that take the next word as their value
const BuildValueOptions = new Set([
  "-c",
  "--configuration",
  "-f",
  "--framework",
  "-r",
  "--runtime",
  "-a",
  "--arch",
  "--os",
  "-o",
  "--output",
  "-v",
  "--verbosity",
  "--artifacts-path",
  "-p",
  "--property",
]);
const TestValueOptions = new Set([
  "--filter",
  "-l",
  "--logger",
  "-s",
  "--settings",
  "--results-directory",
  "--collect",
  "-d",
  "--diag",
  "--blame-crash-dump-type",
  "--blame-hang-dump-type",
  "--blame-hang-timeout",
  "-e",
  "--environment",
  "--test-adapter-path",
]);
// Switches without a value
const BuildFlags = new Set([
  "--no-restore",
  "--nologo",
  "-nologo",
  "--disable-build-servers",
  "--interactive",
  "--tl",
  "-tl",
]);
const TestFlags = new Set(["--blame", "--blame-crash", "--blame-hang", "--list-tests", "-t", "--no-build"]);
// MSBuild switches written with their value (-p:X=1, /p:X=1, -m:4, -nodeReuse:false): the build needs them too
const BuildInlineSwitches = new Set([
  "p",
  "property",
  "m",
  "maxcpucount",
  "nodereuse",
  "c",
  "configuration",
  "f",
  "framework",
  "r",
  "runtime",
  "a",
  "arch",
  "os",
  "o",
  "output",
  "v",
  "verbosity",
  "artifacts-path",
  "tl",
  "clp",
  "consoleloggerparameters",
  "nr",
  "warnaserror",
  "nowarn",
]);

/** The redirection the test writes after its build wrote the same file first: > becomes >>, so nothing is lost. */
function appending(redirection: string): string {
  return redirection.replace(/^([12&*]?)>(?![>&])/, "$1>>");
}

/** Words joined by spaces, empty parts left out. */
function joined(parts: string[]): string {
  return parts.filter((part) => part !== "").join(" ");
}

/** The build a dotnet test needs: its project and the options the build reads too; "keep" or null (no plan). */
function testBuild(words: string[]): { build: string } | "keep" | null {
  const args = words.slice(2);
  const build: string[] = [];
  let project = "";
  let noBuild = false;
  for (let i = 0; i < args.length; i++) {
    const word = args[i] ?? "";
    const name = bare(word).toLowerCase();
    if (name === "--") {
      break; // RunSettings for the test run
    }
    if (!/^[-/]/.test(name) || (name.startsWith("/") && !/^\/\w+:/.test(name))) {
      if (project !== "") {
        return null; // two positional words: not a form this plan reads
      }
      project = word;
      continue;
    }
    const inline = /^(?:--?|\/)([\w-]+)[:=]/.exec(name);
    if (inline !== null) {
      const switchName = inline[1] ?? "";
      if (BuildInlineSwitches.has(switchName)) {
        build.push(word);
      } else if (!TestValueOptions.has(`--${switchName}`) && !TestValueOptions.has(`-${switchName}`)) {
        return null;
      }
      continue;
    }
    if (name === "--no-build") {
      noBuild = true;
    } else if (BuildFlags.has(name)) {
      build.push(word);
    } else if (BuildValueOptions.has(name) && i + 1 < args.length) {
      build.push(word, args[++i] ?? "");
    } else if (TestValueOptions.has(name) && i + 1 < args.length) {
      i++;
    } else if (!TestFlags.has(name)) {
      return null; // an option this plan does not know: it cannot tell whether a value follows
    }
  }
  if (noBuild) {
    return "keep";
  }
  if (project === "" || /\.(dll|exe)$/i.test(bare(project))) {
    return null; // no project to build (the one in the directory is left to the test), or a test of an assembly
  }
  return { build: [words[0], "build", project, ...build].join(" ") };
}

// The dotnet verbs that build before they do their own work, unless --no-build says the build was done
const BuildingVerbs = new Set(["build", "test", "run", "msbuild", "pack", "publish"]);

/** True when `--no-build` stands among the arguments before a `--` (what follows is the program's own). */
function hasNoBuild(args: string[]): boolean {
  for (const word of args) {
    const name = bare(word).toLowerCase();
    if (name === "--") {
      return false;
    }
    if (name === "--no-build") {
      return true;
    }
  }
  return false;
}

/**
 * True when a `dotnet test` names an assembly (a .dll or .exe) as its target: it runs what was built, and builds
 * nothing. The target is the first positional word before a `--`, read as testBuild reads the words: the value of an
 * option (`--logger "trx;LogFileName=r.exe"`) is not one, and an option it does not know leaves the question open,
 * which counts as a build.
 */
function testsAssembly(args: string[]): boolean {
  for (let i = 0; i < args.length; i++) {
    const name = bare(args[i] ?? "").toLowerCase();
    if (name === "--") {
      return false;
    }
    if (!/^[-/]/.test(name) || (name.startsWith("/") && !/^\/\w+:/.test(name))) {
      return /\.(dll|exe)$/i.test(name);
    }
    if (/^(?:--?|\/)([\w-]+)[:=]/.test(name) || name === "--no-build" || BuildFlags.has(name) || TestFlags.has(name)) {
      continue;
    }
    if ((BuildValueOptions.has(name) || TestValueOptions.has(name)) && i + 1 < args.length) {
      i++;
      continue;
    }
    return false; // an option that is not known: whether a value follows it is not known either
  }
  return false;
}

/**
 * Whether `command` compiles: true when a dotnet build, test, run, msbuild, pack or publish step lacks --no-build
 * (and does not test an assembly), false only when every step is such a step with --no-build or an assembly, and
 * undefined otherwise: any other step (a script, a restore, `just build`, a tool) may compile, or may not, and a
 * command that cannot be read is not known either, nor is a line with a pipe (the stage after it is not among the
 * steps, and may build). The steps are those of readCommand (the reader of the estimate keys), and --no-build is read
 * as testBuild reads it: by name, before a `--`.
 */
export function compilesCommand(command: string): boolean | undefined {
  const line = readCommandLine(command);
  if (line === null) {
    return undefined;
  }
  const steps = line.steps;
  let onlyBuilt = steps.length > 0;
  for (const { words } of steps) {
    const program = (words[0] ?? "").split(/[\\/]/).pop()?.toLowerCase();
    const verb = words[1]?.toLowerCase() ?? "";
    if ((program !== "dotnet" && program !== "dotnet.exe") || !BuildingVerbs.has(verb)) {
      onlyBuilt = false;
      continue;
    }
    const args = words.slice(2);
    if (!hasNoBuild(args) && !(verb === "test" && testsAssembly(args))) {
      return true;
    }
  }
  // The stage after a pipe is not among the steps: it may be a build, so the line is not called a non-build
  return onlyBuilt && !line.piped ? false : undefined;
}

/**
 * The leading `cd <dir> && ` of the command as written, and the rest after it; null when the command does not start
 * with one. The directory is a single word that rawWords reads as plain (no substitution, redirection or separator
 * outside quotes) and that is no option (`cd -P x`, `cd -`); a cd in any other place, a `;` after it, `cd a b` and
 * `cd /d x` (cmd, two words) are not leading forms.
 */
function leadingCd(text: string, shell: ShellName): { cd: string; rest: string } | null {
  const first = segmentsOf(text, shell)[0] ?? "";
  const after = /^\s*&&\s*/.exec(text.slice(first.length));
  if (after === null) {
    return null; // no && after the first segment: nothing follows the cd, or the segment holds another separator
  }
  const words = rawWords(first, shell);
  const name = words?.[0] ?? "";
  const isCd = shell === "bash" || shell === "sh" ? name === "cd" : name.toLowerCase() === "cd";
  // A substitution in the directory would be evaluated again for the tests: it could name another directory then, and
  // a PowerShell wildcard (`cd 'work*'`, quoted or not) may match more folders after the build
  if (words === null || words.length !== 2 || !isCd || (words[1] ?? "").startsWith("-") || /[$`]/.test(words[1] ?? "") || (shell !== "cmd" && shell !== "bash" && shell !== "sh" && /[*?[]/.test(words[1] ?? ""))) {
    return null;
  }
  return { cd: `${first} && `, rest: text.slice(first.length + after[0].length) };
}

/**
 * The build step of a run --gpu command in `shell`: { build, tests } when it builds before its tests (an explicit
 * dotnet build, or a dotnet test without --no-build), else null (the command runs as it is).
 */
export function planBuildStep(command: string, shell: ShellName): BuildStep | null {
  if (/--%/.test(command)) {
    return null;
  }
  const trimmed = command.trim();
  const leading = leadingCd(trimmed, shell);
  const cd = leading?.cd ?? "";
  const text = leading?.rest ?? trimmed;
  const prefix = cd + variablePrefix(text, shell);
  const builds: string[] = [];
  const tests: string[] = [];
  for (const segment of segmentsOf(text.slice(prefix.length - cd.length), shell)) {
    const { env, core, redirections } = segmentParts(segment, shell);
    const words = rawWords(core, shell);
    if (words === null || words.length < 2 || !/^dotnet(\.exe)?$/i.test(words[0] ?? "")) {
      return null;
    }
    if (words[1] === "build" && tests.length === 0) {
      builds.push(segment);
      continue;
    }
    if (words[1] !== "test") {
      return null;
    }
    const needed = testBuild(words);
    if (needed === null) {
      return null;
    }
    if (needed === "keep") {
      tests.push(segment);
      continue;
    }
    const build = joined([env, needed.build, ...redirections]);
    if (!builds.includes(build)) {
      builds.push(build);
    }
    tests.push(joined([env, words[0] ?? "", "test", "--no-build", ...words.slice(2), ...redirections.map(appending)]));
  }
  if (tests.length === 0 || builds.length === 0) {
    return null; // no test, or nothing builds (every test runs with --no-build and no build comes before them)
  }
  return { build: prefix + builds.join(" && "), tests: prefix + tests.join(" && ") };
}
