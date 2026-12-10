// What the dotnet plugin tells the scheduler about the memory that C# compiler servers hold outside the job budgets: which
// processes they are and how a server is told from another. The scheduler loads this module alone (plugin-api.ts,
// ExternalMemoryHolder), never plugin.ts.

import type { ExternalMemoryHolder, ExternalMemoryIdentity } from "../../plugin-api.ts";

/**
 * The prefix of the pipe name of the servers that the repository's build starts, one per worktree. A server on any other
 * pipe (the one the SDK starts by default, shared by every build of the machine) cannot be blamed on one job.
 */
export const WorktreePipePrefix = "gsharp-";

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

const holder = {
  name: "compiler-server",
  processNames: ["VBCSCompiler"],
  identify: compilerServerIdentity,
} satisfies ExternalMemoryHolder;

export default holder;
