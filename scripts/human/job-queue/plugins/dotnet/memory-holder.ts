// What the dotnet plugin tells the scheduler about the memory that C# compiler servers hold outside the job budgets: which
// processes they are and how a server is told from another. The scheduler loads this module alone (plugin-api.ts,
// ExternalMemoryHolder), never plugin.ts.

import * as fs from "node:fs";
import * as path from "node:path";
import { readCommandLine } from "../../command-reader.ts";
import { absoluteOf, DirectoryChanges, DirectoryReturns, programOf, Pushes } from "../../estimate-key.ts";
import type { ExternalMemoryHolder, ExternalMemoryIdentity } from "../../plugin-api.ts";
import { worktreeKey } from "../../system.ts";
import { takesSeparateValue } from "./estimate-keys.ts";

/**
 * The prefix of the pipe name of the servers that the repository's build starts, one per worktree. A server on any other
 * pipe (the one the SDK starts by default, shared by every build of the machine) cannot be blamed on one job.
 */
export const WorktreePipePrefix = "curius-";

const PipeArgument = /-pipename:([^\s"]+)/i;

/**
 * The server a command line belongs to: its pipe name is the key (the same server restarted keeps it), attributable
 * only for the repository's per-worktree pipes. Undefined for a process that is not a compiler server.
 */
export function compilerServerIdentity(commandLine: string): ExternalMemoryIdentity | undefined {
  if (!/VBCSCompiler/i.test(commandLine)) {
    return undefined;
  }
  const pipe = PipeArgument.exec(commandLine)?.[1];
  if (pipe === undefined) {
    return { key: "default", attributable: false };
  }
  return { key: pipe, attributable: pipe.startsWith(WorktreePipePrefix) };
}

/**
 * The file whose folder the server's pipe name follows: the Directory.Build.targets that defines
 * `_CuriusCompilerServerKey` from its own folder (MSBuildThisFileDirectory). A nested one that only imports the root's
 * gives the root's pipe.
 */
const ServerRootFile = "Directory.Build.targets";
const ServerKeyProperty = "_CuriusCompilerServerKey";

/** The dotnet verbs that start a build, and so a compiler server. */
const BuildVerbs = new Set(["build", "test", "run", "msbuild", "pack", "publish"]);

/** What names a project or a source to build: a project or solution file, or a file-based app. */
const ProjectFile = /\.(?:csproj|fsproj|vbproj|slnx|sln|slnf|cs)$/i;

/** Options of the build verbs with a value in the next word, besides those the estimate keys know. */
const ValueOptions = new Set([
  "-o",
  "--output",
  "--artifacts-path",
  "-a",
  "--arch",
  "--os",
  "--runtime-id",
  "--source",
  "--packages",
  "--coverage-output",
  "--configfile",
  "--launch-profile",
  "-lp",
  "--version-suffix",
  "--device",
]);

/** The verbs that build nothing with `--no-build`: such a step starts no compiler server. */
const NoBuildVerbs = new Set(["test", "run", "pack", "publish"]);

/** True when the Directory.Build.targets at `file` defines the server key (read once per call, through `cache`). */
function definesServerKey(file: string, cache: Map<string, boolean>): boolean {
  let defines = cache.get(file);
  if (defines === undefined) {
    try {
      defines = fs.readFileSync(file, "utf8").includes(ServerKeyProperty);
    } catch {
      defines = false;
    }
    cache.set(file, defines);
  }
  return defines;
}

/** The folder at or above `start` whose Directory.Build.targets defines the server key, or undefined. */
function serverRootAbove(start: string, cache: Map<string, boolean>): string | undefined {
  for (let current = start; ; current = path.dirname(current)) {
    if (definesServerKey(path.join(current, ServerRootFile), cache)) {
      return current;
    }
    if (path.dirname(current) === current) {
      return undefined;
    }
  }
}

/** The folder with symbolic links and junctions resolved, as git reports a worktree; the folder itself when it cannot be. */
function resolvedFolder(folder: string): string {
  try {
    return fs.realpathSync.native(folder);
  } catch {
    return folder;
  }
}

/** The folder a built path starts the search in: a file's folder, or the folder itself. */
function startFolder(target: string): string {
  try {
    return fs.statSync(target).isDirectory() ? target : path.dirname(target);
  } catch {
    // Not there (yet): a name with a project extension is a file, anything else a folder
    return ProjectFile.test(target) ? path.dirname(target) : target;
  }
}

/** True when the path is a folder that exists. */
function isDirectory(target: string): boolean {
  try {
    return fs.statSync(target).isDirectory();
  } catch {
    return false;
  }
}

/**
 * The projects a dotnet step builds, as absolute paths from `directory`; the directory itself when it names none; none
 * for a step that builds nothing (`--no-build`). Build, test, pack, publish and msbuild take a project, solution or
 * folder as a positional word. After `dotnet run` every positional word is an argument of the app: the project is
 * `--project`, a file-based app is `--file` or the first word when it is a `.cs` file.
 */
function builtPaths(words: readonly string[], directory: string): string[] {
  const found: string[] = [];
  const verb = (words[1] ?? "").toLowerCase();
  let firstWord: string | undefined;
  for (let i = 2; i < words.length; i++) {
    const word = words[i] as string;
    const lower = word.toLowerCase();
    if (word === "--") {
      break;
    }
    if (lower === "--no-build" && NoBuildVerbs.has(verb)) {
      return [];
    }
    if (lower === "--project" || (verb === "run" && lower === "--file")) {
      const value = words[++i];
      if (value !== undefined) {
        found.push(absoluteOf(value, directory));
      }
    } else if (lower.startsWith("--project=") || (verb === "run" && lower.startsWith("--file="))) {
      found.push(absoluteOf(word.slice(word.indexOf("=") + 1), directory));
    } else if (word.startsWith("-")) {
      if (takesSeparateValue(lower) || ValueOptions.has(lower)) {
        i++;
      }
    } else if (verb === "run") {
      firstWord ??= word;
    } else if (ProjectFile.test(word) || isDirectory(absoluteOf(word, directory))) {
      found.push(absoluteOf(word, directory));
    }
  }
  if (found.length === 0 && firstWord !== undefined && /\.cs$/i.test(firstWord)) {
    found.push(absoluteOf(firstWord, directory));
  }
  return found.length > 0 ? found : [directory];
}

/**
 * The worktree the dotnet commands of a job build for: the folder of the Directory.Build.targets above each built project
 * that defines the server key (the one the server's pipe name follows), as the folder git reports for a job (symbolic
 * links and junctions resolved) in the form of a job's worktree. Reads the directory changes (`cd`) before the
 * steps, the project arguments of `dotnet build|test|run|msbuild|pack|publish` (a path, `--project`, `--file` and a
 * first `.cs` word after `run`; a step with `--no-build` builds nothing and is skipped) and nothing else. A project with
 * no such file above it builds on the SDK's default pipe, which is never attributed to a job, so it is left out.
 * Undefined when no project has one, the projects lie under different ones, or the command cannot be read (a variable, a
 * substitution, a `cd` that fails, has no target, goes to `-` or to `~`).
 */
export function dotnetBuildRoot(command: string, cwd: string): string | undefined {
  const read = readCommandLine(command);
  if (read === null || cwd === "") {
    return undefined;
  }
  let directory = cwd;
  const pushed: string[] = [];
  const roots = new Set<string>();
  const cache = new Map<string, boolean>();
  for (const [index, step] of read.steps.entries()) {
    const program = programOf(step.words[0] as string);
    if (DirectoryChanges.has(program)) {
      if (read.expands[index] === true) {
        return undefined;
      }
      if (Pushes.has(program)) {
        pushed.push(directory);
      }
      // The target is the first word that is no option (Set-Location -Path x, cd /d x)
      const target = step.words.slice(1).find((word) => !word.startsWith("-") && word.toLowerCase() !== "/d");
      if (target === undefined || target.startsWith("~")) {
        // No target (the shell's home), `cd -` (the previous folder) and `~` are not known from here
        return undefined;
      }
      const next = absoluteOf(target, directory);
      if (!isDirectory(next)) {
        // The shell's cd fails and the commands after it run where they were: not known from here
        return undefined;
      }
      directory = next;
    } else if (DirectoryReturns.has(program)) {
      directory = pushed.pop() ?? directory;
    } else if (program === "dotnet" && BuildVerbs.has((step.words[1] ?? "").toLowerCase())) {
      if (read.expands[index] === true) {
        return undefined;
      }
      for (const built of builtPaths(step.words, directory)) {
        const root = serverRootAbove(startFolder(built), cache);
        if (root !== undefined) {
          roots.add(worktreeKey(resolvedFolder(root)));
        }
      }
    }
  }
  return roots.size === 1 ? [...roots][0] : undefined;
}

const holder = {
  name: "compiler-server",
  processNames: ["VBCSCompiler"],
  budgetedProcessNames: ["testhost"],
  identify: compilerServerIdentity,
  buildRoot: dotnetBuildRoot,
} satisfies ExternalMemoryHolder;

export default holder;
