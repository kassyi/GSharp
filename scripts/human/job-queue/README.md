# Job queue

The local queue for long-running commands (builds, test runs, fuzzing, benchmarks) on a machine that several agents,
worktrees and people share. One scheduler process grants slots of a CPU pool and turns at the GPU; every caller runs
its command through `run` and waits until it is granted.

How to use it (commands, options, the `just` recipes, what an agent should do) is in
[job-queue.md](../../../.agents/rules/job-queue.md) (the short form) and
[job-queue-reference.md](../../../.agents/rules/job-queue-reference.md). This file is for changing the queue itself.

```sh
node scripts/human/job-queue.js run -- "dotnet build X && dotnet test X --no-build"
node scripts/human/job-queue.js run --gpu -- "dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda --filter \"(Name~A)&Category!=Stress&Category!=Benchmark&Category!=GpuTrap\""
just test                                  # the recipe queues itself
node scripts/human/job-queue.js status
node scripts/human/job-queue.js wait <id>
node scripts/human/job-queue.js --screenshots scripts/human/job-queue/images
```

## Live view

`status --watch` (`just queue-watch`) shows the queue in the terminal, one line per job with its timeline. The images
below are drawn by `--screenshots` from a fixed sample status at a fixed time (`screenshot.ts`), not from a real
terminal, so they are the same on every run. A change to what the view shows regenerates them with
`node scripts/human/job-queue.js --screenshots scripts/human/job-queue/images` in the same change.

A terminal of 120 columns: running jobs first (green run so far, red past the usual run time, a `G` for the GPU job and
its holder under the GPU lock as one line, `g` for a shared GPU turn), then the waiting jobs with what each waits for, left of now:

![The live view, 120 columns](images/wide.svg)

A split pane of 70 columns and 13 rows: a shorter timeline, and the jobs that do not fit counted on the rule:

![The live view, 70 columns](images/small.svg)

A job selected with the arrows: the line in reverse video and its details at the bottom (weight, memory, the holder it
runs as, the full command):

![A selected job](images/selected.svg)

A remote CPU worker running an offloaded test job (`UBUNTU j0818` in the header, `j0818@ubuntuR` in the job list, and
`remote:ubuntu` in the details at the bottom):

![A remote offloaded job](images/remote.svg)

The help (`?`): the keys and what the marks of the timeline, the wait reasons and the chat marks mean, drawn in their
screen colors. While it is open only `?` (next page), Esc (close), `q` and Ctrl+C act; any other key would act on jobs
the help covers, so it only says how to leave:

![The help page](images/help.svg)

Space pauses and resumes the queue, like the space bar of a video player, with no question (both ways are harmless and
undone by pressing it again). The key flashes a big mark for a second over the middle of the job rows, in plain ASCII
so that every terminal draws it the same: two bars for a pause, a triangle pointing right for a play (not on the help,
and not on a screen too small for it). While the queue is paused (also by `pause`), the header keeps `|| paused` and
every waiting job waits for `paused`; `s` still starts a selected job, since `start <id>` is the one grant a pause does
not hold back. On a GPU turn it makes the turn the next one of its resource: the turn is granted when the resource has
room, also during a pause, and nothing else starts. `move <id> --reset` undoes a start, and a turn moved ahead of a
started one by hand still goes after it. The screen below is the second after Space:

![The paused queue, with the pause mark](images/paused.svg)

The second after Space again: the queue runs, the play mark is on the screen and the header no longer says paused:

![The resumed queue, with the play mark](images/resumed.svg)

Below the jobs, the agent chats that wait for an answer of the person (the files of
`scripts/human/chat-status.js`, read every 2 s): one row per chat, first those that ask through a tool (`?`, a choice
question or a permission prompt, in yellow), then those whose reply leaves a question open (`…?`); the most recent wait
first in each. Claude Haiku decides through the Claude Code CLI which questions a reply leaves open (also one asked in
an earlier turn and not answered yet), else a question mark in the reply's last paragraph does
(`scripts/human/chat-status/README.md`); a chat that only reported is idle and gets no row. A row shows the agent, the
chat's title (Antigravity's, else Haiku's, else the start of its first prompt; after the worktree unless that is the
main checkout, the worktree alone without a title), how long it has waited, the kind, the ids of the jobs it queued
(the client sends `CLAUDE_CODE_SESSION_ID` or `ANTIGRAVITY_CONVERSATION_ID`; a job without one counts for the chats of
its worktree, paths compared as the queue keys them, but never in the main checkout, where every chat is), and the
text: the start of a tool's question, Haiku's newest open question marked `≈` with `(+n)` for the others, or the end
of the asking paragraph. The rule above counts the chats by state (`idle`: a report). The help says who decides and
how to turn Haiku on. The job list keeps at least four rows; a terminal of fewer than 16 rows (the 70 x 13 pane above)
shows the waiting chats in one line instead. `a` hides the panel; the rule then still says how many chats wait:

![The chat panel hidden](images/chats-hidden.svg)

When `chat-status.js` cannot be loaded or its directory read, the view has no panel.

## Layout

`scripts/human/job-queue.js` is a plain JavaScript entry: it checks the Node version (22.18 / 23.6 or later, which
run TypeScript by stripping the types) and imports `cli.ts`. Configuration lives in `job-queue.config.json` at the
repository root (discovered via `JOB_QUEUE_CONFIG` or upward from the entry script). The modules use erasable syntax
only (no `enum`, `namespace` or parameter properties) and Node built-in modules only
([agent-scripts.md §1](../../../.agents/rules/agent-scripts.md#1-language)).

| Module                                                                                                                 | Responsibility                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| :--------------------------------------------------------------------------------------------------------------------- | :----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `cli.ts`                                                                                                               | Parses the arguments and runs the mode (`run`, `status`, `wait`, `cancel`, `move`, `serve`, ...)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `client.ts`                                                                                                            | `run`: checks the options, runs a command inside a queued job at once, and otherwise hands it to a `QueuedRun`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `client-build-step.ts`                                                                                                 | `runBuildStep`: the builds of a `run --gpu` run as a queued job without the GPU before the turn (a `QueuedRun` whose `RunHost` resolves its exit code instead of ending the process)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `client-queued-run.ts`                                                                                                 | `QueuedRun`: registers a job, waits for the grant, runs the command, reports its end, re-registers after a scheduler restart                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `client-run-host.ts`                                                                                                   | `RunHost`, the effects of a `QueuedRun` (connection, command, exit), and `ProcessRunHost`, the real one; `commandEnd`, how a command's end is reported after a cancel; the GPU turn's run under `gpu-lock.js` (`gpuLockArguments`: `--mode shared` for a shared lock alone)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `client-share-checks.ts`                                                                                               | Self-test checks of the share of a `--gpu` run against a fake scheduler and `RunHost`: what the turn asks for (`share` and `shareReason` on `request` and `adopt`, not the holder), the lock mode for each `granted` echo, an older scheduler, `--gpu-exclusive`, `--after`, `no-opinion`, `checkShare` `timeout`/`error`/`invalid`, `stillValid` `stale` downgrade/requeue, no plugins                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `client-connect.ts`                                                                                                    | One-shot requests to the scheduler, and `SchedulerLauncher`: connects, starts the scheduler on demand, reports a job's end to the next scheduler                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `client-commands.ts`                                                                                                   | The other modes: `status`, `cancel`, `move` / `set-weight`, `start`, `pause` / `resume`, `wait`, `stop`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `watch.ts`                                                                                                             | `status --watch` (`just queue-watch`): the live view on the alternate screen, its refresh, the lower panel read through the plugins' `panel` hook every 2 s, and `reduceKey`, the keys as a pure function                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `view.ts`                                                                                                              | The screen of the live view as lines, with no I/O: header, one line per job with its timeline, the plugin's lower panel (a `ViewPanel`), the bottom line; narrow and short layouts                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `view-flash.ts`                                                                                                        | The big pause or play mark that Space flashes over the job rows for a second; pure                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `view-state.ts`                                                                                                        | The state of the live view that the keys change and the screen reads (selection, scroll, prompt, message, help page, hidden panel, flash)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `screen-line.ts`                                                                                                       | Styled text for the live view: the styles, the width of a string in terminal cells, `ScreenLine`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `screenshot.ts`                                                                                                        | `--screenshots`: the ANSI lines of the live view as an SVG of a terminal, and the sample screens of this README                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| `view-sample.ts`                                                                                                       | The fixed sample status and chats the view's self-test and the screenshots draw from                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `server.ts`                                                                                                            | `JobServer`, the scheduler process: the TCP server, the job records, outcomes, the settle step and the timers                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `memory-tracker.ts`, `memory-sampler.ts`, `memory-watch.ts` | The watch on the memory of build servers and test hosts, read by the memory headroom: `MemoryTracker` (pure) ties a holder to the worktree of the running job whose process tree started it (`ownerJob`) and keeps each job's growth, `MemorySampler` keeps one PowerShell child that writes a JSON line every 2 s (Windows), `MemoryWatch` loads the plugins' `memory-holder.ts` and wires them; `memory-checks.ts` checks them |
| `server-observe.ts`                                                                                                    | `DetachedObserver`: every 2 s, what the processes show of the records whose client is away, applied per epoch (`planObservation`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| `server-connection.ts`                                                                                                 | `Connection`: one client connection, the dispatch of its messages to one handler per message type, and what its close means for the job                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `server-job-messages.ts`                                                                                               | The handlers of the messages about the client's own job: `request`, `adopt`, `started`, `done`, `report`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| `server-job-state.ts`                                                                                                  | The decisions about one job record as pure functions: identity (`isSameClient`), `planRegistration`, `planClose`, `planObservation`, `planReport`, `outcomeOfEnd`, `cancelTargets`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `server-control-messages.ts`                                                                                           | The handlers of the messages that act on the queue: `status`, `cancel`, `move`, `set-weight`, `start`, `pause`, `resume`, `await`, `stop`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `server-job.ts`                                                                                                        | The job record the server keeps (`ServerJob`), how `status` shows it, and the invariant of the records (`checkRecords`, for the self-test)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `server-store.ts`                                                                                                      | `JobStore`: the state file `jobs-<port>.json`, written after every event and read when the scheduler starts, restoring every record as held                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `scheduler.ts`                                                                                                         | The scheduling decisions, with no I/O: order, grants, backfilling, GPU turns, the memory pool, the forecast                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `resources.ts`                                                                                                         | The turn resources, with no I/O: `ResourceSpec`, `resourceOf`, `usageOf` (the use of a resource counted from the running jobs) and `turnVerdict` (the grant rule)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| `remote/spec.ts`, `remote/transport.ts`, `remote/config.ts`, `remote/rules.ts`                                         | Layer 4/3 remote offload foundation: `RemoteSpec` / `MandatorySshOptions` / `buildSshArgs` / scheduling helpers (`spec.ts`), `RemoteTransport` Port + `SshTransport` Adapter (`transport.ts`), `remotes.local.json` validation & SSH option guard (`config.ts`), and plugin `remoteOffload()` contribution merger (`rules.ts`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `remote/syncer.ts`, `remote/artifact-collector.ts`, `remote/command-translator.ts`                                     | Layer 3 cohesive remote components: stat-cached SHA-256 manifest + `WorkspaceSyncer` (`syncer.ts`), `RemoteStreamSanitizer` + 1-pass frame parser + 6-gate Chain of Responsibility `ArtifactCollector` (`artifact-collector.ts`), and `ShellDialect` Strategy Map command translator (`command-translator.ts`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `remote/runner.ts`, `remote/control.ts`, `remote/executor.ts`, `remote/checks.ts`                                      | Layer 2 orchestration: `RemoteRunner` Facade (`runner.ts`), plugin-driven `remote-reset` controller (`control.ts`), `JobExecutor` Strategy with local fallback (`executor.ts`), and unit + `FakeRemoteTransport` offline E2E checks (`checks.ts`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| `resource-checks.ts`                                                                                                   | Self-test checks of the turn resources (run through the unit checks)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `server-probe.ts`                                                                                                      | The probe of a turn resource: `runProbe` runs the program of `resources.<name>.probe` without a shell (ok on exit 0 and a first number of at least `min`; a timeout, a failure to start or no number is not ok), `ProbeRunner` keeps one per resource, five seconds apart, and kills them when the scheduler stops                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `server-shared-checks.ts`, `server-probe-checks.ts`                                                                    | Self-test checks of shared turns against a scheduler in the test's own process (the `share` of a grant, the probe before a second shared turn, restore, `status` resources, the log of a failed shared turn) and of `runProbe` and the `serve --gpu-slots` range                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `protocol.ts`                                                                                                          | The messages between clients and the scheduler (one JSON object per line) and the protocol versions                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `job-id.ts`                                                                                                            | `formatJobId` (`j` and the last four digits, for every printed id), `parseJobRef` (what a person typed: a full id or the last digits), `pickSuffixMatch` (the scheduler's `resolve`: a live match, else the newest ended one); lib/resource-lock.js keeps a copy of the one-line formatter                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `environment-hash.ts`                                                                                                  | The environment of a queued job as the scheduler logs it: a short hash of each variable's value by name and one of them all (`environmentHash`), without `VolatileEnv` and the names of the plugins' `volatileEnv`; `differingNames` for the log line                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| `history.ts`                                                                                                           | The recorded run times per command text (`history.json`), for ordering and forecasts; `estimateWithFallback` guesses a command with no record from similar ones                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| `command-reader.ts`                                                                                                    | The shared reader of a command line: the plain form `planBuildStep` accepts (`rawWords`, `segmentsOf`, `segmentParts`, `variablePrefix`) and `readCommand`, which reads steps, words, assignments and redirections for the estimate keys, or says the line cannot be read (`readCommandLine` also says whether a `\|` stands outside quotes); pure                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `estimate-key.ts`, `estimate-fallback.ts`                                                                              | The keys under which commands are compared (`commandKeys`: normalized, shape, kind, built from the words of `readCommand` and delegated `stepKeys`), the fallback over them, and the accuracy log (`accuracy.json`) behind `status --accuracy`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `estimate-checks.ts`                                                                                                   | Self-test checks of the core keys, the fallback order and the accuracy log (run through `SchedulerChecks`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `machine.ts`                                                                                                           | `MachineProfile`, hardware defaults for CPU slots and the memory pool parameterized by `config.pools`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| `shell.ts`                                                                                                             | `CommandShell`, the shell a command runs in and quoting of pre-split words                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `system.ts`                                                                                                            | The state directory, and `ProcessTable`, the processes of the machine (liveness, process trees, stopping them)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `command-marker.ts`                                                                                                    | The marker of a command (`CURIUS_JOB_QUEUE_MARK=<port>:<job id>:<random>`, also in `WSLENV` on Windows) and the search for the processes that carry it: Git Bash (`/proc/<pid>/environ`, `exename`, `winpid`), each running WSL distribution (`grep` over `/proc/*/environ`, then `kill -9`) and Linux `/proc`; what a cancel uses to stop the processes that left the process tree                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `git-bash.ts`                                                                                                          | `gitBashPath()`, where Git for Windows keeps `bash.exe` (re-exported by `shell.ts`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `config.ts`                                                                                                            | Typed schema and validation for `job-queue.config.json`, unknown-key warnings, defaults when missing, and mode-specific invalid-config handling                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| `plugin-api.ts`                                                                                                        | The plugin API contract (`PluginApiVersion = 1`, `QueuePlugin`, `AssertModule`, context/result/panel types, including optional `ShareAnswer.reason` and `Classification.shareReason`) and re-exported pure helpers                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `short-name.ts`                                                                                                        | `dropShortWords`, the word walk the `shortName` hooks of plugins share (re-exported by `plugin-api.ts`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `plugin-host.ts`                                                                                                       | Client- and view-side `PluginHost` (synchronous hooks, and the asynchronous `contentDigest` and `checkShare`, which has a 180 s limit and takes the GPU exclusively with reason `timeout`/`error`/`invalid` on a time out, throw, or invalid value; `classify` sets `forced-exclusive` on `--gpu-exclusive`; `stillValid` of its answer has 30 s): `JOB_QUEUE_PLUGINS=0` opt-out, dynamic `plugin.ts` loading with 5 s timeout, hook composition, per-plugin exception isolation, slowness warnings, return validation, and dynamic `checks.ts` discovery for the self-test                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `plugins/dotnet/`                                                                                                      | Built-in `dotnet` plugin (`plugin.ts`, `memory-holder.ts` (the compiler servers the scheduler samples), `estimate-keys.ts`, `build-split.ts`, `msbuild-nodes.ts`, `remote.ts`, `checks.ts`, `hook-rules.js`, `hook-checks.js`): `dotnet` estimate keys, `planBuildStep` pre-turn build split, MSBuild `-m:<n>` node limits, `CURIUS_JOB_QUEUE_MSBUILD_ARGS` and the `RequestCores` bound (`MSBUILDCORELIMIT`, `MSBUILDNODECOREALLOCATIONWEIGHT`), `classify`, `shortName`, `api` (`isDotnetTest`, `selectsCategory`), `remoteOffload` (`remote.ts`: warm build servers, `--blame`, `*.received.*` failure artifacts, `Sequence_*.xml` crash attribution, and reset cleanup), and hook command rules / `splitForRewrite` / CPU-build rewrite                                                                                                                                                                                                                                                                                                                                                           |
| `plugins/just/`                                                                                                        | Built-in `just` plugin (`plugin.ts`, `checks.ts`, `hook-rules.js`, `justfile.js`, `hook-checks.js`): `just` recipe estimate keys (`stepKeys`), short command labels (`shortName`), and recipe hook rules (`options.hookRecipes` / `options.hookDryRunRecipes`) + `justfile` queue option lookup (`--gpu`, `--gpu-exclusive`, `--weight`, with a 5 s `just --dry-run` fallback for undecided `{{ if ... }}` recipes) |
| `plugins/nvidia-gpu/`                                                                                                  | Built-in CJS-only `nvidia-gpu` `holderWatch` plugin (`holder-watch.js`, `holds.js`, `pools.js`, `fault-watch.js`, `checks.ts`, `hook-rules.js`, `hook-checks.js`, `README.md`): GPU hold sampling (`gpu-hold-log.tsv` with `mode` column) and Windows kernel pool / Event 153 watches (`gpu-pool-log.tsv`); the sanitizer and profiler runners of the PreToolUse hook (`hook-rules.js`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `plugins/git/`                                                                                                         | Built-in `git` plugin (`plugin.ts`, `checks.ts`): `contentDigest`, the tree `git write-tree` gives for what `git add -A` would stage, through a copy of the index and a temporary object directory with the worktree's objects as alternates, with the settings that write into .git turned off (split index, every configured clean filter such as Git LFS, file system monitor, automatic gc) and Verify's `*.received.*` files left out, so that the worktree's .git gains nothing (git only refreshes the time of an object it would write again); a process that exits during a digest removes its scratch folder and stops its git at exit; its checks run on throwaway repositories                                                                                                                                                                                                                                                                                                                                           |
| `plugins/agents/`                                                                                                      | Built-in `agents` plugin: the chat `session` of a job (`plugin.ts`, from the `sessionEnv` variables of its options, which `volatileEnv` also names, so that the environment hash leaves them out), the chat panel of the live view (`panel.ts` loads the `chatStatus` module, `view-chats.ts` draws the chats that ask the person in order, one row each or one summary line, and the chat part of the help; pure), its checks (`checks.ts`, `self-test-chats.ts`), and PreToolUse payload parsing and denial/rewrite formatting for Claude Code and Antigravity (`hook-io.js`, `hook-checks.js`)                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| `../job-queue-curius/`                                                                                                | Repository plugin (`plugin.ts`, `budgets.ts`, `command-language.ts`, `command-language-checks.ts`, `share-refusal.ts`, `share-rules.ts`, `name-filter.ts`, `name-filter-checks.ts`, `offload-probe.ts`, `target-dialect.js`, `checks.ts`, `offload-checks.ts`, `hook-rules.js`, `hook-checks.js`): test classification, allow-listed GPU share command language and refusal formatting (`command-language.ts`), the GPU share of a `--gpu` run (`share-rules.ts`; `name-filter.ts` for a filter of test names alone; options `exclusiveCategories`, `exclusiveEnv`, `sharedRecipes`), remote offload routing (`<CuriusRemoteOffload>local</CuriusRemoteOffload>` native-C++ project marking, whole-solution local routing, `checkOffload` async `Platform=Windows` `--list-tests` probe, and `just test-sanitized` local-by-default / `--remote` Linux ASan+UBSan opt-in), `tests/memory-budgets.yml` budgets (with single-project recipe resolution), `--gpu` `fuzz-diff` refusal, `long-checks` double-queue refusal, CPU-only project hints (`CuriusTargetDialect` Cpu), `Kassyi.Curius.` short-name trimming, hook `nodeScripts` / `legacyQueueScripts` / test-project GPU lookup / hook messages |
| `lib/main-checkout.js`                                                                                                 | Resolves the main checkout root directory (parent of git common-dir) for CJS and TS callers                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `lib/process-liveness.js`                                                                                              | Windows process table query, parsing, `isGone`, and command process tree resolution                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `lib/config-file.js`                                                                                                   | Discovers `job-queue.config.json` via `JOB_QUEUE_CONFIG` (or explicit override) or upward from the entry script directory, and parses it                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| `lib/seat-lock.js`                                                                                                     | Generic 1-or-2-seat directory lock (`exclusive` and `shared` acquisition, per-seat stale takeover including `acquiring`, `stage` transitions, cleanup; an exclusive waiter's intent directory `<seat 0>.exclusive-wait` stops new shared seats so that overlapping shared holders cannot starve it)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `lib/resource-lock.js`                                                                                                 | Generic resource lock CLI/runner (`--resource`, `--mode`, 10 s jitter wait backoff, `holderWatch` lifecycle, shared failure overlap report, signal handling)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `lib/types.ts`                                                                                                         | Pure TypeScript interfaces for the shared `lib/` modules                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| `lib-checks.ts`                                                                                                        | Checks of the shared `lib/` modules (`main-checkout.js` and `process-liveness.js`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `plugin-checks.ts`                                                                                                     | Checks of config discovery/validation, `PluginHost` loading, dynamic `checks.ts` loader verification, and the hardening of plugin names, command environments and `--config` forwarding                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `plugin-host-checks.ts`                                                                                                | Checks of `PluginHost` itself: per-field `classify` composition with `forced-exclusive`, `checkOffload` answers and fail-closed failures, a throwing plugin skipped with one warning, `prepareCommand` / `shortName` / `check` in sequence, and the validation of returned values (`memoryMb`, `share`, `shareReason`, step keys, split plans)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `scheduler-intake-checks.ts`                                                                                           | Checks of the scheduler side of the optional `memoryMb`/`keys` fields: the job record, history key lookup/preservation, state-file `keys` persistence, and version skew                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `constants.ts`                                                                                                         | Shared constants and the `CURIUS_JOB_QUEUE_*` variable names                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `self-test*.ts`, `scheduler-checks.ts`, `scheduler-fairness-checks.ts`, `scheduler-headroom-checks.ts`, `server-job-checks.ts`, `queue-hint-checks.ts` | The self-test (`job-queue.js --self-test`); runs core unit checks, loads plugin `checks.ts` suites dynamically via `plugin-host.ts`, and runs end-to-end checks; `self-test-support.ts` holds its fixture, `QueueFixture`; `server-job-checks.ts` checks the plans and a scheduler in the self-test's own process; `self-test-client.ts` drives a client (`QueuedRun` with a fake `RunHost`) in process; `self-test-cancel.ts` cancels real commands and looks for survivors (msys, WSL, Linux, a lost client's job, also across a scheduler restart); `self-test-view.ts` draws the live view from a fixed status and drives its keys; `queue-hint-checks.ts` checks what a waiting job is told (`waitFor`, the latest end), `status --here`, the worktree notice and the environment log; a plugin's `checks.ts` loads its own checks (the agents plugin's `self-test-chats.ts` draws its chat panel)                                                                                                                                                                                                                                                                                               |

## How a job runs

```mermaid
sequenceDiagram
    participant C as run (client)
    participant S as scheduler
    C->>S: request (command, weight, --after, --gpu)
    S-->>C: queued (id, jobs ahead, expected start and end)
    S-->>C: granted (MSBuild nodes)
    C->>C: run the command in the caller's directory and shell
    C->>S: started (command pid)
    C->>S: done (exit code)
    S-->>C: done-ok (receipt)
```

-   **Scheduler state** lives in `JobServer` (`server.ts`: job records, outcomes) and `scheduler.ts` (waiting and running lists,
    slots and memory in use). The server feeds every event to the scheduler; the scheduler never does I/O, so the unit
    checks drive it directly.
-   **One settle step per event**: a message, a closed connection or a timer only changes the jobs. At the end of the
    event, `settle()` cancels the jobs whose predecessor did not succeed (along chains), records predecessors that were
    lost, grants once and saves the state. Nothing is granted while an event is still changing the jobs.
-   **Pause**: `Scheduler.paused` is read in one place, `grant()`, right after the order is set: a paused scheduler grants
    only what is granted at once (GPU holders and `start <id>`: a turn started by hand is granted when its resource has
    room, `turnVerdict`, and `order()` puts it before every other turn of that resource, so its place, the result of a
    `move` and the grant agree (several started turns follow their waiting order, not the order of the starts); it keeps the mark while it runs, so that a downgrade queues it as started again, and
    `move --reset` takes the mark off), so no slot and no other GPU turn goes to a waiting job and backfilling does
    nothing; the places are still ordered and told. `pause` and `resume` set the flag and the settle that
    follows saves it (`paused` and `pausedAt` in `jobs-<port>.json`, restored by `JobStore.restore`), and a paused
    scheduler does not exit when idle. The forecast replays the grants as if the queue were resumed now, and `status`
    says that it is paused. Each waiting client is sent `paused` once (not the client of a started turn, which the
    pause does not hold), and a client that queues later has `paused` in its `queued`; both print one line. For the same
    reason `pause --until-idle` may return while a started turn still waits for its resource, which then starts later.
-   **Dependencies grant on evidence**: a job `--after` another is granted only when that job has a recorded outcome
    that lets it run (`succeeded`, or any outcome with `--keep-if-failed`), never because the other job is gone.
-   **Order**: response ratio (`hrrn`, the default), then two fairness rules (`fairOrder`): a job that has waited longer
    than max(`OverdueMs`, its typical run time) goes ahead, oldest first, and the others are taken round-robin across
    worktrees (one job per worktree per round, the worktree served longest ago first; the slots and the GPU turns keep
    separate rotations, in memory only). EASY backfilling reserves the start of the first job of that order; `move`
    and `--before` place jobs ahead of all of it. `backfill` and `fifo` keep arrival order without the fairness rules.
    The forecast replays the same grants on copies of the jobs and of the rotation.
-   **Resources**: CPU slots (one per 3 cores by default), a memory pool that test runs take their budget of
    `tests/memory-budgets.yml` from, and the turn resources (`gpu`): at most `slots` shared turns at a time, one with
    `slots` 1. A GPU holder (the command under `gpu-lock.js`) is granted at once, over the pools, so it never deadlocks
    with a job that holds a slot and waits for the GPU.
    The default slots were measured on a 24-core machine with 64 GB (a mix of 4 forced rebuilds and 4 test runs of
    Tests.Cpu, two rounds each): 8 slots with test runs of 1 slot finished in 518 s on average, 6 slots with 1 slot in
    555 s, 8 slots with test runs of 2 slots in 587 s and 6 slots with 2 slots, the earlier default, in 676 s at 76%
    CPU; each test run took about its budget in memory.
-   **Turn grants** (`turnVerdict`): only the first waiting turn of a resource is looked at, so an exclusive turn is
    never passed by a shared one behind it. Use is counted from the running jobs on every grant, never stored. Only a
    turn with `share` "shared" shares; a turn without it, and a holder that no running turn started, are exclusive. A
    second shared turn also needs a probe result that is ok, at most `ProbeFreshMs` old and of the current generation
    (the generation grows with every grant, so one result serves one grant); the first needs none, and neither does a
    resource without a probe. A resource the configuration does not name gets one slot and no probe. The forecast
    assumes every probe passes. `probeWanted` names the resources that wait for a measurement once the command of each
    running shared turn has held the lock for `settleMs` (from the latest start of its holders, not from the grant; a
    turn whose command holds nothing yet has not settled). A holder counts on the resource of the turn that started it.
-   **What a waiting job waits for**: `Scheduler.waitFor` answers by the rules of `grant()`, in its order: the
    predecessor (`after`), the client (`away`), the startup grace (`restart`), the pause, a turn (`gpu`, or `gpu-memory`
    when the first waiting turn of its resource waits for the probe, and `headroom` for a turn that compiles and does not fit
    the machine's free memory), the slots, the memory pool, the machine's free memory (`headroom`, below), else the jobs ordered first (`in-line`). It goes out in every outlook (`queued`, `waiting`, `status`) with `latestEndAt`, the end at the
    longest recorded run time. The scheduler tells every change of it; the client prints a new one at most every 30 s
    (`ReasonNoticeMs`), later if it still holds then. A job the next grant takes has none. The live view uses it and guesses from the totals only
    for an older scheduler.
-   **The worktree as queued**: the client takes the plugins' `contentDigest` of its worktree when it queues and again
    when it is granted, both beside the work (the request and the command never wait for them), and prints one line when
    they differ. A GPU holder takes none: its turn did. A job granted before its first digest came takes no second one,
    and `CURIUS_JOB_QUEUE_DIGEST=0` turns digests off (the self-test's clients set it).
-   **The log of a queued job**: the queue line of `server.log` has the job's cwd, worktree and environment hash
    (`environment-hash.ts`); the scheduler keeps the last environment per command and worktree in memory (at most 500)
    and logs the names that differ from it. Values never leave the client. The grant line has the machine's available
    memory at that moment (`available <n> MB`, from `process.availableMemory()`, which counts the limit of the
    scheduler's own cgroup). The samples show how low memory gets while builds overlap (the shared compiler server
    holds memory that no budget counts), but only at grants: memory that builds take between two grants is not seen.
-   **The memory of the build servers** (measured here; the memory headroom below counts it in the grants): the compiler server outlives the builds
    that use it and holds gigabytes that no budget counts. A plugin names such a holder in `plugins/<name>/memory-holder.ts`
    (`ExternalMemoryHolder` in `plugin-api.ts`: process names, and `identify` from a command line to a key and whether a job
    can be blamed; the dotnet plugin's key is the `-pipename:` and only `curius-` pipes, one per worktree, are attributable).
    The scheduler loads that file alone, never `plugin.ts`. On Windows `MemorySampler` starts one PowerShell child
    (`CURIUS_JOB_QUEUE_MEMORY_WATCH=0` or `serve --no-memory-watch` skips it; a client with the variable set passes
    the option on when it starts a scheduler, which a start through WMI would otherwise leave without the variable): every 2 s it writes the private and working-set memory of the sampled
    processes, and for a process it has not reported, its command line and the whole process table from one `Win32_Process`
    query. `ownerJob` walks up the parents of a new server (a parent made after its child is a reused pid and ends the walk,
    as does a client or command pid made after the grant) and ties the key to the worktree of the first running job's client
    or command it reaches; a server that restarts under a known key stays with its worktree, one whose walk fails is
    unattributed. While a job runs, the tracker keeps per server of its worktree the private MB in the first sample taken
    during the job (never one cached from before its grant, or one read before the grant that reaches the tracker after it:
    each line carries the epoch ms at which the sampler read the processes, and a job ignores a line older than its
    grant) and the peak; the growth
    is the sum of peak minus start. A holder seen in fewer than two samples of the run (the start and one more) has no
    growth, so a job that ended before that has none (null), not zero, and learns nothing, as does a worktree with two
    running jobs at once (shared). At the end of a run that ended by itself the growth goes into `history.json` as
    `compileMb` of the command (`learnCompileMb`: up at once, down by a fifth; a failed run stops early, so it may raise the value but never
    lowers it), found again by the same fallback keys as the run times; a
    command with none takes the median of its fallback group, else the largest learned value, else
    `compilerMemory.unknownMb` (3800). An older history without the field loads as it is. `status --json` shows `compileMb`
    and `compileFrom` for a local job whose value was learned (its own, or the median of a fallback group) and, when it was
    not (the `largest` or `default` guess), only for a job with a positive test `memoryMb`; a remote job and a GPU turn
    never show them. A local job also shows the running `compileGrowthMb` once a sample has measured it. The `grant` line
    names the worktree's server in MB. The state file keeps the worktree of each live server and the growth per running
    job (`memory`, `MemoryTracker.snapshot`), written once more when the scheduler is told to stop: the next scheduler
    cannot walk from a server to its job again once the process that started it is gone, and would count the whole
    learned memory as still to come. After a crash the file is as old as the last event or the last grant pass (5 s at
    most), so growth or an ambiguity seen since then may be missing. A stop in the startup grace writes nothing.
    The pipe is decided by the `Directory.Build.targets` that defines `_CuriusCompilerServerKey` above the built project,
    not by the directory of the job that started the server, so the tracker asks the holder first: `buildRoot(command,
cwd)` (optional on `ExternalMemoryHolder`) of the dotnet plugin reads the queued command (`cd` before a step, the
    project paths of `dotnet build|test|run|msbuild|pack|publish`: a positional path, `--project`, a `.cs` file; after
    `run` every positional word is the app's argument: only `--project`, `--file` or a first `.cs` word names what is
    built; a step with `--no-build` builds nothing) and returns the folder of that targets file with links and junctions
    resolved, in the form of a job's worktree (`worktreeKey`). A project with no such file above it builds on the SDK's
    default server, which is never attributed, so it is left out. No dotnet step, no project with such a file, projects of
    several roots, a `cd` that fails, has no target, or goes to `-` or to `~`, or a variable give no answer, and the job's own worktree is taken (a script that builds another worktree's project is not seen). A job's
    answer is read once, at its grant, and is the worktree its growth, its `shared` flag (two jobs building the same
    worktree are shared) and the `grant` line's server size are counted for. A key is tied to the build root read from a
    command when there is one, else to the job's worktree, and the first outranks the second whatever the order. When one
    key is claimed for two different worktrees by claims of the same kind, it is marked ambiguous, also for the next
    scheduler while a server of the key lives: no job's growth and no worktree's held MB counts it, and one line says
    so (`was started from <A> and <B>;
not attributed`; later claims say `is ambiguous`). A build root read from a command settles an ambiguity made of
    job claims. A server that was alive when the scheduler started and is not in the state file
    stays unmapped until it exits (the scheduler never saw its parents' jobs), so a busy worktree may go long without
    learning.
-   **Memory headroom** (`MemoryHeadroom` in `scheduler.ts`, built by the server): a job that takes CPU slots is also
    granted only while the machine has the memory it will take. Per grant the scheduler reads `availableMb()` once
    (`process.availableMemory()`) and takes `budget = available - sum(outstanding of the running local jobs) - reserve`;
    a job fits when its `charge <= budget`, when its charge is 0, or when no local job runs (a running GPU turn counts
    as a local job). So a run larger than the machine, or a machine that is full of something else, still starts when
    nothing of the queue runs. No starving: a job that is first in its queue and has waited for the free memory for
    `HeadroomDrainMs` (10 minutes) stops the backfilling and every other grant of a job of slots or a turn (a GPU
    holder, `start <id>` and a job put in its place by hand, `move --first` or `--before`, keep their grant), and the
    policy order puts it first among the jobs of its kind that nobody placed by hand (the jobs a person placed right
    before it with `move --before` go with it, in their order), so that the grant looks at it whatever the response
    ratio of the jobs that queue later. A job a person placed (`move --first` or `--before`) never drains itself: it
    has no wait, and loses the one it had when it is placed. The running jobs then end, nobody is left to run, and
    it is granted alone; that can last until the longest running local job ends, a long GPU test that needs no
    memory included. The wait begins at the first grant that looks at the job as first of its queue and finds the memory the
    only thing it waits for (the slots and the pool would take it); a job that waits for slots alone never drains, and
    its wait ends in any pass in which it fits the memory. A pass in which it is short of both keeps the wait it has
    but does not begin one, and a pass that did not look at it (another job is ahead) keeps it too. The wait also
    ends when the job leaves the queue (granted or cancelled) or cannot be granted (it waits for its predecessor or
    its client). The time of a pause does not count (`setPaused` moves each wait on by it). The waits are not kept
    across a restart of the scheduler. The `status` forecast does not see the drain either, so the expected start of
    the jobs behind a job that drains is too early. Each job granted in the grant takes its charge from the budget at once (what it will hold is not in `available`
    yet). Backfilling needs the same, and also that the candidate leaves the first waiting job's charge in the budget
    (unless it ends before the first job's reserved start), as `leavesMemory` does for the test pool. A job held for
    it waits for `headroom` (`mem low` in the live view). The grant after it is the 5 s regrant of `settle`, so free
    memory that appears with no event is taken within 5 s; a held job is logged once (`held <id> for memory headroom`),
    not at every regrant. The `status` forecast does not look at the headroom (the free memory of the future is not
    known), so a job held for it may start later than the forecast says.
    The charge of a local job is its test budget (`memoryMb`) plus, when it compiles, its learned compile memory
    (`RunHistory.compileMemory`: its own value, a similar command's, else the largest learned, else
    `compilerMemory.unknownMb`); what a running job still owes (`outstanding`) is the test budget less what the test
    hosts of the job hold now (`MemoryTracker.budgetTakenMb`), plus the compile memory less how far the compiler servers
    of its worktree have grown (`MemoryTracker.creditedGrowthMb`; null, as for too few samples, counts as 0, so the
    whole learned value stays). Builds of one worktree share one compiler server, so its growth is credited once: to the
    earliest granted of the jobs of the worktree that have a growth to tell, and the others get 0. The test hosts are
    the processes a holder names in `budgetedProcessNames` (the dotnet plugin: `testhost`), sampled with the servers and
    tied once to the job whose client or command is their nearest ancestor. Each counts with the smaller of its private
    memory and its working set, as it is now and not at its peak (a host that gave memory back may take it again). A
    host that ended since the last sample counts as 0 at once (its memory is free again, and the next host of the job
    may take it); one that only shrank counts with its old size until the next sample. A host that a test of another
    host started (the budget is the peak of one host), one tied to no job or made before its job's grant, a test process
    of another name, a platform without the sampler, and a last sample older than `BudgetedSampleMaxAgeMs` (15 s) take
    nothing off: the whole budget stays outstanding. A remote job charges nothing (its worker's memory is not this
    machine's). A GPU turn is charged its compile memory when its command compiles (`just test --gpu` is not split into
    a build and its tests, as the dotnet commands are, so the compile starts inside the turn), and
    nothing otherwise; it is granted at the head of its resource only when it fits, and waits for `headroom` otherwise.
    Once the command of a running turn has registered as a GPU holder, the holder owes the compile memory and the turn
    owes none.
    Whether a command compiles is the `compiles(command, shell)` hook of the plugins (the first boolean answer wins;
    sent to the scheduler as `compiles` in the request, kept in the state file): the dotnet plugin answers true for a
    `dotnet build|test|run|msbuild|pack|publish` step without `--no-build` (read with `readCommand`, the reader of the
    estimate keys), and false only when every step is such a step with `--no-build` or a test of an assembly
    (`dotnet test A.dll`); any other step (`just build`, a tool, a script) leaves the answer open. A line with a pipe leaves the answer open (the stage
    after the pipe is not read). The Curius plugin answers true for the `just` test recipes and the scripts behind
    them (a script says true even with `--no-build`: its options are not read, so such a job may wait for headroom), and false only when every step is a bare recipe that passes its arguments on to `dotnet test` (`just test`,
    `just test-differential-cpu`, `just test-checked`, ... with `VAR=value` in front at most) with `--no-build` among them:
    no option of `just` (a `-f` or `-d` reads another justfile, and `-f justfile` is not read), no `cd`, assignment,
    `echo`, `$` step or other program, no pipe. Any other line gives no answer, unless it has a test
    recipe or script that does not say `--no-build` (or cannot be read): that says true. When no plugin answers (or the client sends none), the compile memory is
    charged only when it was learned for that command or a similar one (`exact`, `normalized`, `shape`, `kind`), never
    for the `largest` or `default` guess. `compilerMemory.reserveMb` (2048) is the free memory kept back, and
    `compilerMemory.grant` false switches the headroom off (the decision as before it, without a code change). The
    headroom exists only where the options of the scheduler give it the machine's free memory (`availableMb`): `serve`
    does, unless `--no-memory-headroom` or `CURIUS_JOB_QUEUE_MEMORY_HEADROOM=0` (a client passes the switch on to the
    scheduler it starts, as for `--no-memory-watch`); the self-test's schedulers, in process and started, have none,
    as the memory of the machine is no business of their checks, and the headroom checks give their own. The
    grant line of a job with a charge says what it saw: `headroom <budget> MB (available, outstanding, reserve), charge`.
-   **A slot follows the command**: when a client dies while its command runs on, the scheduler keeps the slot and polls
    the processes until the command has exited.

## The build step of `--gpu`

A `--gpu` job holds the GPU turn for its whole command, so a build inside it holds the GPU idle for minutes. Before it
asks for the turn, `run --gpu` (`client.ts`) asks `splitBeforeTurn` (`plugins/dotnet/build-split.ts`) for the builds
of its command: the `dotnet build` segments before the first test, and a `dotnet build` of each project that a
`dotnet test` without `--no-build` names, with the options the build reads too. `runBuildStep` (`client-build-step.ts`) runs them as a job of
their own, an ordinary `QueuedRun` on CPU slots with its own id, MSBuild node limit and run time in `history.json`,
and the run then queues the tests, with `--no-build` added, for the turn. Two jobs instead of one job with two phases:
no change to the protocol or the scheduler, a scheduler of an older checkout serves both, and each part is recorded
and forecast by its own run time. The plan only reads plain commands (segments joined by `&&`, bare `dotnet build` /
`dotnet test`, known options, bash assignments before a segment, output redirections after it, a leading `export` /
`$env:` prefix or one `cd <dir> &&` (a single word) copied to both steps, no other shell syntax outside quotes) and keeps each word as written; the test
appends (`>>`) to the log its build wrote, so the log holds what the one command wrote. Anything else runs
as before. Inside a queued job the builds run at once on that job's slots. The Claude Code hook splits
`dotnet build X && dotnet test X --no-build` the same way into two queued runs (`queue-rewrite.js`).

## The share of a `--gpu` run

The turn of a `--gpu` run (`QueuedRun` with `gpuTurn`) classifies its command once, at its first registration, after
the build step, with the resource `{ name: "gpu", forcedExclusive }` (`--gpu-exclusive`), and sends `resource: "gpu"`,
`share` (`"shared"` only for exactly that answer, else `"exclusive"`), and optional `shareReason` (from
`Classification.shareReason`, `ShareAnswer.reason`, `"forced-exclusive"`, `"after"`, `"no-opinion"` when no plugin
decides, `"timeout"`, `"error"`, `"invalid"`, or `"stale"` after `stillValid` fails; sanitized to
`/^[a-z0-9:_-]{1,64}$/`, with `"shared"` banned on exclusive reasons) with `request` and `adopt`. The scheduler sets
two reasons of its own: `"downgrade"` for a `downgrade` that carries none, and `"rebind"` for a shared turn that
registers again as exclusive without a reason. `--gpu-exclusive` makes the share `"exclusive"` with reason `forced-exclusive`, or
`forced-exclusive:<word>` with `--exclusive-reason <word>` (`^[a-z0-9_-]{1,40}$`, a usage error without `--gpu-exclusive`).
Before it queues anything, `run --gpu-exclusive` without a reason asks the plugins' classify as a plain `--gpu` run would
(`PluginHost.forcedExclusiveRefusal`, after the build split): when the answer is `"shared"`, or there is none while a
plugin has a `checkShare`, the run is refused with exit 2 (queue it with `--gpu`, or add `--exclusive-reason` for a
measurement that needs the GPU alone); a command that is exclusive anyway (outside the share language, an exclusive
category) is accepted, which keeps the hook's rewrite to `--gpu-exclusive` working. The repository's plugin gives, among others, `not-language` (used on `--gpu-exclusive` turns outside the allow-listed
command language in `../job-queue-curius/command-language.ts`; plain `--gpu` refuses outside-language commands before
queueing with a `parseSharedCommand`-validated example preserving in-language items in order, listing dropped tokens,
and noting any split CPU build step before the test position), `categories`, `shared-recipe`, `mutate-config`, `mutate-config-unreadable`, `mutate-filter-categories`,
`exclusive-recipe`, `binary-test`, `no-filter`, `filter-categories`,
`exclusive-category`, `exclusive-env`, `list:<n>` (the exclusive tests the name-filter list found), `list-timeout`
(the list run was stopped on its time limit), `list-spawn-error` (it could not be started), `list-failed` (it exited
non-zero) and `list-no-marker` (its output did not say that no test matches). Without plugins it sends no `share` or
`shareReason`; the GPU
holder and a job without a turn send neither. The scheduler logs `share=shared(<reason>)` or `share=exclusive(<reason>)`
(or `share=shared` / `share=exclusive` when no reason was sent) on the `grant` line of `server.log`, and includes
`shareReason` in `status --json` and `jobs-<port>.json`. The repository's rules are in
`../job-queue-curius/share-rules.ts` (job-queue-reference.md lists them). Once granted, the turn runs `gpu-lock.js
--mode shared` only when it asked for `"shared"` and `granted.share` is exactly `"shared"`: the scheduler and the lock
then agree on every shared turn, and every other case (no echo from an older scheduler, an echo it did not ask for,
the direct lock under a scheduler without turns) takes the lock exclusively.

When no plugin's classify gives a share (an explicit `"exclusive"` is a veto, as is `--gpu-exclusive`) and `--after` is
not set, `QueuedRun` awaits the plugins' `checkShare` (async, `PluginHost.checkShare`) once, before it connects, so that
a slow answer does not hold an idle connection; the answer is kept for the re-registrations. The check runs after the
build job that `run --gpu` splits off has ended (`runGpuTurn` in `client.ts` awaits `runBuildStep` before the turn's
`QueuedRun.run()`; the self-test drives it with a fake host), and the client is not in the GPU line meanwhile (180 s at
most). An answer may be a `ShareAnswer`: `"shared"` with optional `reason` and `stillValid` that the client calls once
the shared turn is granted and before it takes the lock (`requeueIfStale`). When it says no, throws or takes more than
30 s, the client sends `downgrade` (carrying `shareReason: "stale"`): the scheduler takes the granted shared turn out of
the running turns and queues the same job, under the same id and queue time, as an exclusive turn (`wait <id>` and
`--after <id>` still see the one run), updating `shareReason` (to `"stale"`, or `"downgrade"` when omitted). The client
asks only when the grant says `downgrade: true` (an older scheduler closes the connection at a message it does not
know); for an older one, and when the scheduler refuses (a non-ending `not-downgradable` error), the client
gives the grant back (a `done` that records no run, under which the old id ends as cancelled) and queues the turn again
as a new exclusive job with `shareReason: "stale"`. Grants that arrive between the message and the answer are the old
shared one and are not started; messages of a replaced connection are not read. The check sits before the lock, so the
short wait for the lock and a command already running at an `adopt` after a scheduler restart are not covered; a turn
that queues again after a lost connection is checked at its next grant.

The curius plugin answers for a `dotnet test` in the allow-listed command language (`command-language.ts`) whose
`--filter` is positive name terms alone (`nameFilterCheck`). Leading `DiffEngine_Disabled` and `DOTNET_CLI_UI_LANGUAGE`
prefixes (bash `NAME=value ` or PowerShell `$env:NAME='value';` / `"value";`, never bare values or smart quotes) are
accepted by the grammar and stripped when building the list command; the command must pass `--no-build`, name one
`.csproj` or a directory with exactly one `.csproj` and no solution, and use only known safe options. It runs
`dotnet test <project> --no-build --list-tests --filter "(<names>)&(Category=<each exclusive category>)"` run by the
client itself in the caller's shell (no job of the queue and no slot: a few seconds of CPU, with the job markers removed
from its environment; output read from its standard output) and answers `"shared"` only for
exit code 0, the runner's `No test matches the given testcase filter` line and no test name in the output. Anything else
(a failure, a missing build, a time out) is exclusive. The assemblies are the `Test run for <path> (<framework>)` lines
of the output, one per target
framework: none named, one missing, one written after the list run started, or one that is not among the
`<project name>.dll` files under the project's `bin` that were hashed before the list run started (or whose hash changed
since: MSBuild copies a build from `obj` to `bin` and keeps the compile time, so the time alone does not show a copy
that lands during the list; a custom assembly name is not in that snapshot either) is exclusive;
otherwise the SHA-256 of each is the fingerprint, and the `stillValid` of the answer hashes them again, so a rebuild
while the turn waited sends it back as exclusive. The list runner and the files are parameters of `nameFilterShare`, so
the self-test never starts a real `dotnet test` and stays offline. The client runs the list command itself, without a
slot of the queue, and gives it 170 s. It answers 500 ms after the command has exited, so a build server or node that
inherited its output does not hold the answer back; its environment sets `MSBUILDDISABLENODEREUSE=1` and
`DOTNET_CLI_USE_MSBUILD_SERVER=0`. Its process tree is killed (`ProcessTable.killTree`) on a time out and when the
client process exits (normally, or by a signal the client handles). A command whose every test step is a
`--list-tests` takes the normal memory budget, not the stress one. For a command `nameFilterCheck` reads, the curius `classify` has no opinion on the share, so only
`checkShare` judges it.

## Job records

The server keeps one `ServerJob` per id, from the first `request` (or its restore) until a final outcome is recorded:
`JobServer.records` is the one index, and an id is either a record or an outcome, never both (`checkRecords`). A
record has a phase (`waiting`, `running`, or `ended` with a provisional outcome) and at most one bound connection.

-   **Identity**: a client is the same when its pid, the `queuedAt` it sends in every `request` and `adopt`, and (when
    both sides know it) its command's process match (`isSameClient`). The id alone or the pid alone never proves it.
-   **Registration** (`planRegistration`): the same client's `request` or `adopt` re-binds its record; the old connection
    is unbound and ended, so that its late close changes nothing. Another client's record is never touched. A final
    outcome is never overwritten: the client gets a new id, or `cancelled` when its job was cancelled while it was away.
-   **Close** (`planClose`): a closed connection only detaches the record: a waiting one keeps its place (it is not
    granted while detached, and `start` refuses it), a running one its slots. Nothing ends on a close alone, except a waiting job whose client
    process is gone, or a job whose client said `done`.
-   **Observation** (`planObservation`, every 2 s): for each detached record the client's liveness and, for a running one,
    whether a process of its command is left. A command that is gone frees the slots; the outcome is a final `lost` when
    the client process is gone too, else a provisional `lost` that the client's `report` replaces (`planReport`), final
    after `ClientGraceMs` (60 s). A step applies only to the epoch of the record it read. Dependents, the cascade in
    `settle` and `wait` act on final outcomes only; `status` lists no provisional record.
-   **Cancel**: a cancel of a GPU holder also cancels the `--gpu` run whose turn started it (`cancelTargets`; the holder
    names it in the field `turn` of its request).
-   **Stopping a command**: `ProcessTable.killTree` ends the command's tree (Windows `taskkill /T`, Unix SIGTERM to its
    process group, SIGKILL after `KillGraceMs` for what ignored it) and, given the command's marker, the processes that
    left the tree. The rule: a command's background processes survive its normal end and a slot being freed; a cancel
    or a lost client stops them (shared build servers excepted).
    -   **Marker.** Every run of a command gets a new `CURIUS_JOB_QUEUE_MARK=<port>:<job id>:<random>`. A command inside
        the lock of a `--gpu` turn carries the turn's marker, handed to its holder as `CURIUS_JOB_QUEUE_TURN_MARK`, so
        that a stop of either finds it; `gpu-lock.js` itself carries no marker of any kind (not even the one of a job
        its run started in), so a search never kills it and it still releases its lock. A job queued inside another
        job's command (a `run --gpu` in it) carries its own marker and the outer ones in
        `CURIUS_JOB_QUEUE_OUTER_MARKS` (comma separated, nearest first): a stop by the outer marker reaches the inner
        job's processes too, a stop by the inner one never reaches the outer job's. A nested `run` that queues no job
        of its own just inherits both variables. A `run --gpu` in a job hands the enclosing markers to gpu-lock.js in
        `CURIUS_JOB_QUEUE_TURN_OUTER` (a name no search matches), and the holder gives them to the command inside the
        lock as its outer marks. The inner job can still end as lost, not cancelled, when an outer cancel kills its
        client. The search matches a whole marker, as the process's own or as an
        element of the outer ones, so it never reaches another run, job or scheduler.
    -   **Who knows it.** The client reports the string in `started` and `adopt` (`mark`); the scheduler keeps it on the
        record and in `jobs-<port>.json` and stops with that string, never one it computes, so a job that registered
        again under another id is still found. An older client sends no `mark`, and an older scheduler ignores it: no
        search, the stop behaves as before.
    -   **Where it searches.** Windows (one search for all the markers of a stop, never on the scheduler's event loop;
        a client waits for it before it exits, `ProcessTable.settled`): Git Bash children that `taskkill /T` loses,
        read from msys `/proc/<pid>/environ` (`exename` skips native programs and names it cannot read, `winpid` gives
        the pid, and each process is killed with `taskkill /T` as soon as it is found: the tree reaches a native
        program it started, which shows no environment to msys; the process is alive when killed, so its pid is not
        reused), and Linux processes in each running WSL distribution, searched as root (the names are in
        `WSLENV`; a stopped distribution is not started). Linux: `/proc/<pid>/environ`, for processes that called
        `setsid`; several roots are all sent their SIGTERM before one search that spares their groups' grace. Not
        covered: a native Windows program that msys started (dotnet.exe) has no msys environment; `taskkill /T` reaches
        it while its parent chain holds.
    -   **The observer.** `DetachedObserver.apply` searches for the recorded marker only when it ends a job as lost
        because its client is gone (the process table can miss msys forks, and nothing else would stop them). When it
        only frees the slots while the client lives (right after a scheduler restart, before the adopt) it does not
        search.
    -   **A cancel claims the job** (`ServerJob.cancelling`, a count) before it stops anything, so the observer cannot
        end it as lost meanwhile.
    -   **Left alone on purpose:** build servers that other jobs share and that inherit the marker of the job that
        started them (`SharedServerPattern`: `VBCSCompiler`, the Razor server `rzc.dll`, MSBuild nodes started with
        `/nodeReuse:true`); the process group of the command still gets its SIGTERM and SIGKILL.

## State on disk

The scheduler runs in `tmp/job-queue` of the main checkout (never a worktree, so that it holds none open), and a client
starts it from the main checkout's `scripts/human/job-queue.js` and `job-queue.config.json`, whichever worktree the
client runs in: otherwise a client of an old branch would bring an old scheduler back each time the shared one exits
idle. A client with a state directory of its own (`CURIUS_JOB_QUEUE_STATE_DIR`, as the self-test sets), a config path
other than its checkout's default or the main checkout's, or a main checkout without the script starts its own files
instead. The client passes `--slots` and `--memory-mb` only when it was given them (option or environment); the
scheduler works out the rest from its own code and config. Updating the scheduler is then: pull the main checkout, and
stop the running scheduler.

| File                         | Content                                                                                                                                                                                                                                                                                                                                                                                         |
| :--------------------------- | :---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `server.log`                 | The scheduler log, rotated at 5 MB                                                                                                                                                                                                                                                                                                                                                              |
| `history.json`               | Run times per command text (last 9 runs, last 500 commands)                                                                                                                                                                                                                                                                                                                                     |
| `accuracy.json`              | The last 1000 estimates with the run times that followed: time, source of the estimate, expected ms, actual ms                                                                                                                                                                                                                                                                                  |
| `jobs-<port>.json`           | `format` 2, the next id, every record (`jobs`: running, `waiting`, `provisional`), the ids of all records (`pending`, for an older scheduler), the last 500 final outcomes (`ended`), what is known of the compiler servers' memory (`memory`), ended remote quarantine summaries (`quarantines`, last 500), and `paused` / `pausedAt` while the queue is paused; written to a temporary file and renamed, and not written once the scheduler is stopping |
| `remote-quarantine/<jobId>/` | Read-only quarantine root for validated remote offload artifacts (test results, logs, `*.received.*` snapshots); pruned oldest-first after each pull                                                                                                                                                                                                                                            |

Estimates: a command with no record of its own is estimated from the others of `history.json`, narrow to wide: `normalized` (the steps as the reader reads them, with the projects and scripts resolved against the step's directory (the job's, after a `cd`, `Set-Location` or `Push-Location`, back after `Pop-Location`) and written relative to the root of the worktree that holds them, so that a project of another worktree shares its runs, the options that change the work (`-c`, `-f`, `-r`, `-p:`, `--no-build`, `--filter` and its value) and nothing else: no redirections, logger or MSBuild node options, assignments, comment, quotes or pipe into a filter), `shape` (each step's kind, the projects it names, `--no-build`, a filter present), `kind` (the kinds of step alone; a step whose project or script no worktree holds (`:outside`, a scratch project in a temporary folder) or the worktree that holds it ignores (`:ignored`, a probe in an ignored folder), and inline `node -e` code each have a kind of their own, so they never take the repository's times), else `none` (`UnknownTypicalMs`). The estimate is the median of the matched commands' typical times (longest: of their longest times). Each run that ends by itself adds [time, source, expected, actual] to `accuracy.json`; `status --accuracy` prints per source the median error, the share within 50% and how many times off the estimate was (the median of the larger of expected / actual and actual / expected; the error in percent has no bound for a short run estimated long). A command the reader cannot read (a substitution, a heredoc, a group, an unbalanced quote) has no `normalized` key and no shape, only the kind of its first program. The client looks up where each project and script lies when it queues the job (`path-places.ts`: the nearest folder above it that holds `.git`, and one `git check-ignore` per worktree) and sends it with the job (`places`), so the keys need no file system and follow the repository's own `.gitignore`; a job from an older client is judged against its worktree alone. The keys are made when a run is recorded, in the job's directory and worktree, and kept with the entry in `history.json` (`keys`); an entry without them (an older history) has its keys made from its text with its paths as written. The levels and the median were chosen by a leave-one-out check over a real `history.json`.

A restarted scheduler restores every record as held and detached: running jobs count their slots whether their client
lives or not, waiting jobs keep their place, provisional ones wait for a report; a client's `adopt`, `request` or
`report` re-binds or ends its record, and the observation ends the records nobody claims. With a current file nothing
waits for a grace. Without one (a first start, a deleted file) nothing is known about the running jobs, so nothing is
granted for the first 1.5 s while their clients re-register. A file of an older scheduler (no `format`) restores its
running jobs as held and each other pending id as a stub that `--after`, `wait` and the cascade know until the job
comes back under its id or 60 s pass; the 1.5 s grace is kept for it too. A crash (not a stop) between a grant and its
save restores the granted job as waiting until its client adopts it.

## Remote offload artifact quarantine

Files pulled back from a remote Linux CPU worker (`ArtifactCollector` in `remote/artifact-collector.ts`) are treated as
untrusted external downloads and **never** written into the local worktree (so `*.received.cs` snapshots or scripts
can never be compiled or executed by a subsequent local build):

-   **Write target**: `<mainCheckout>/tmp/job-queue/remote-quarantine/<jobId>/<relPosix>` (uses the full numeric
    `jobId`). No MSBuild project picks these files up because the main checkout's root holds no project file and no
    project's glob reaches `tmp/`. The directory is created lazily only when at least one pulled artifact passes all
    validation gates; a folder that already exists under that `jobId` (an id reused after the state was reset) is
    emptied first, removing links inside it without following them. There is intentionally no automatic restore
    command; inspect diffs manually and copy verified changes by hand if desired.
-   **`--results-directory` redirection**: Commands specifying `--results-directory <dir>` write to `<dir>` on the
    remote worker and pull results into the quarantine directory, not local `<dir>`. The 1-line end-of-job stderr summary
    and `status <id>` (`--json` too, for ended remote jobs with quarantine metadata) report the quarantine path, file
    count, size, and redirect notice.
-   **File protections**: Every quarantined file is written with `0o644` (never `+x`), tagged on Windows with the Mark of
    the Web alternate data stream `${targetPath}:Zone.Identifier` (`[ZoneTransfer]\r\nZoneId=3\r\n`, warning-only on
    failure while keeping the file; skipped on non-Windows), and then locked read-only with `chmodSync(0o444)`.
-   **Strict text-only allowlist**: Gate 3 enforces a positive text-only extension allowlist:
    -   `collectPaths` (`--results-directory`, redirections): `.trx`, `.cobertura.xml`, `.coverage.xml`, `.xml`, `.log`,
        `.txt`, `.json`, `.md`, `.csv`, `.tsv` (all requiring a non-empty stem before the extension).
    -   `failureArtifacts` (only on non-zero exit, matched against `knownLocalDirs` when `requireKnownLocalDir` is set):
        the text set above plus `*.received.(txt|cs|cu|cpp|c|h|hpp|json|xml|md)`.
    -   Binaries, executables, scripts, debug symbols, dumps, extensionless files, dotfiles, bare source files (`.cs`,
        `.cu`, `.cpp`, `.c`, `.h`, `.hpp`), and `*.verified.*` snapshots are rejected. Gate 5 verifies that no path segment
        from `stateDir` itself down to the target file (`remote-quarantine`, `<jobId>`, every folder below it) is a
        symlink or junction; the folders above `stateDir` are not checked.
-   **Retention cleanup**: `pruneQuarantineDirs` runs after each remote pull (excluding the current `jobId`) and keeps a
    directory while it is among the newest 200 (`MaxQuarantineDirs`, by `mtimeMs` with the numeric ID as tie-breaker)
    or not older than 7 days (`MaxQuarantineAgeMs`); a directory that meets neither is removed, clearing read-only
    attributes on Windows first and never following symlinks or junctions. `status <id>` marks the quarantine path
    `(pruned)` (`"pruned": true` with `--json`) once its directory is gone.

## Remote offload routing and Windows-only tests

-   **Local-marked projects (`<CuriusRemoteOffload>local</CuriusRemoteOffload>`)**: Test `.csproj` files that compile
    native C++ (`Kassyi.Curius.Tests.Cpu`, `Kassyi.Curius.Stdlib.GpuMath.Tests`, `Kassyi.Curius.Tests.Integration`) are
    marked `<CuriusRemoteOffload>local</CuriusRemoteOffload>` and read without building (`target-dialect.js`). Any command
    targeting them or targeting a whole solution (omitted project, `.sln`/`.slnx`/`.slnf`) stays local with a 1-line
    `running locally: ...` notice (and fails `--remote` with exit code `2`).
-   **`just test-sanitized` (`--remote` opt-in)**: Because `test-sanitized` targets `Kassyi.Curius.Tests.Cpu`, default
    `auto` runs (`job-queue.js run -- just test-sanitized`) execute locally on Windows (MSVC ASan) with a 1-line reason.
    Passing `--remote` explicitly (as `long-checks.js` `sanitized-linux` does, without custom `--filter` or `--no-build`)
    is permitted by `checkOffload` to run Linux ASan+UBSan on the remote Ubuntu worker.
-   **Async `checkOffload` (`Platform=Windows` probe)**: For each remaining offload-eligible `dotnet test` step,
    `offload-sources.ts` first scans the project's `*.cs` (its folder without `bin/` and `obj/`, plus the files a
    `Directory.Build.*` between the folder and the repository root compiles in) for `TestPlatform.Windows`. With no
    match the step needs no list. A project file that compiles sources itself (`<Compile Include=`) or imports a
    shared project (`.projitems`), a link in the folder, an unreadable file, an unresolvable compile item, or more
    than 5000 files / 64 MB keeps the job local. With a match, the built `<project>.dll` (the configuration's folder
    under `bin/`, or `-o` / `--artifacts-path`) must be no older than the newest of those sources, the project's
    `*.csproj` and the `Directory.Build.props` / `Directory.Build.targets` / `Directory.Packages.props` up to the
    root (`build output older than sources` otherwise, also when no assembly is built); then the step runs
    `dotnet test <csproj> --no-build --list-tests --filter "(<expr>)&Platform=Windows"` (or `Platform=Windows` when
    unfiltered; `-c`, `-f`, `-r`, `-a` / `--arch`, `--os`, `-o`, `--artifacts-path` and `-p:` are passed on) as a
    `--local` CPU job before connecting. Any matching `Platform=Windows` test, unreadable filter (`--filter:...`,
    multiple `--filter`, empty `--filter`, `TestCaseFilter`), timeout, or error fails closed to local execution. The
    lists of all steps share the host's `checkOffload` limit (`timeoutMs` in the request, 180 s, less 5 s): each list
    gets the time left, none starts with less than 1 s left, and the list job is killed at its limit or when the
    host aborts the request's `signal` (a lost race).

## Compatibility

Clients and schedulers of different checkouts work together. `ProtocolVersion` (3) adds placement, dependencies and
the exit code in `done`; the scheduler still accepts version 2 clients (`BaseProtocolVersion`), and a version 3 client
falls back where an older scheduler refuses (for example `run --gpu` takes the GPU lock directly). Add a field as
optional, and send a higher version only on the messages that need it (`wireVersion` in `protocol.ts`). `pause` and
`resume` are version 3 messages like `start`, with no new version: a scheduler of version 3 from an older checkout
answers `unknown message type` (the client prints the hint to stop it), and ignores `paused` in the state file.

A shared GPU turn is the same kind of addition: `share`, `shareReason` and `resource` in `request` and `adopt`, `share` in `granted`,
`resource`, `share`, `shareReason` and `turn` in a job of `status` and of the state file, and `resources` in `status`. All are
optional (including `ShareAnswer.reason` and `Classification.shareReason` on plugins, and `downgrade.shareReason`) and need no new version, and each falls back to the stricter reading when it is ignored: an older client sends
no `share` or `shareReason`, so its turn is exclusive (and `grant` logs `share=exclusive` without a reason); an older scheduler never sends `share` in `granted`, so a client takes the lock
exclusively; an older scheduler that reads a state file with two running shared turns restores both as running turns
and grants no other turn until both end; a view that gets no `resources` draws the header and the marks as before. `downgrade` (a granted shared turn waits again as an exclusive one under its id) is a version 3 message like `pause`; the grant of a shared turn says `downgrade: true`, and a client asks only then, so an older scheduler is never sent it.

The optional fields `turn` (in `request` and `adopt`) and `pid` / `queuedAt` (in `report`) need no new version: an
older scheduler ignores them, and an older client that sends none is matched by its pid and command, and its report is
accepted as before. An older scheduler that reads a file of format 2 finds `nextId`, `ended`, `pending` and `jobs` with
their old meaning.

## Changing it

1. Type-check: `node scripts/human/check-types.js` (installs `tsc` and `@types/node` into `tmp/tool-owned/typecheck/` on first
   use; until then an editor reports `Cannot find name 'process'`).
2. Self-test: `node scripts/human/job-queue.js --self-test` (plus `--language-fuzz <n>` / `CURIUS_JOB_QUEUE_LANGUAGE_FUZZ`
   to cap generated command-language property cases per shell while always keeping the 4,000-char boundary case(s), with
   a 60 s per-case process-tree timeout in `command-language-checks.ts`; and `node scripts/human/gpu-lock.js --self-test`
   and `node scripts/human/gpu-fault-watch.js --self-test` when the lock or the NVIDIA watch modules change). `selfTest`
   strips `CURIUS_JOB_QUEUE_*` (except `CURIUS_JOB_QUEUE_LANGUAGE_FUZZ` and `CURIUS_JOB_QUEUE_SELFTEST_WAIT_MS`), `CURIUS_GPU_LOCK_HELD`, `MSBUILDCORELIMIT`,
   and `MSBUILDNODECOREALLOCATIONWEIGHT` from `process.env` and restores them in `finally`, so it passes when run inside
   a queued job. Every wait for a state that must come (a positive wait: `waitFor`, `until`, `usedWithin`,
   `whenExists`, `exitsOf`, `startScheduler`, a raw client's `until`) has one limit, 60 s, which
   `CURIUS_JOB_QUEUE_SELFTEST_WAIT_MS` (a positive integer of at most 2147483647 milliseconds, checked before any check runs) changes; it
   returns as soon as its state holds and, past the limit, fails with what it waited for and the last state it saw.
   The whole self-test fails after 45 minutes and the process exits, naming the check or part and the wait in progress. The unit
   checks print `job-queue self-test: <n> assertions in the unit checks` before the end-to-end `QueueFixture` parts, and
   dynamically run every bundled `plugins/*/checks.ts` and every `config.plugins[]` entry's `checks.ts` (even when
   `JOB_QUEUE_PLUGINS=0` is set; an enabled plugin lacking `checks.ts` fails the self-test). It starts schedulers on
   private ports with a private state directory and never touches the machine's queue. Run it on Windows (Git Bash and
   PowerShell) and Linux; CI runs it on both (`.github/workflows/script-types.yml`). A failure prints the check or the
   part that failed before the error. The ports are below 32768 (`firstTestPort`): Linux gives the ports from there up
   to outgoing connections, and a scheduler cannot listen on a port one of them uses.
3. For a change to a scheduling decision, add a case to `scheduler-checks.ts` and show that a one-line mutant of the
   changed condition fails it.
4. Wait on state, not on time, in the self-test (`waitFor`, `runningWith`, `jobsWith`, `until`, `stopAndWait` after a
   stop): fixed delays failed on busy CI runners. A check that something does not happen keeps a short window of its
   own, after a positive wait for the state it reads.
5. After the merge, the running scheduler keeps the old code until it exits (30 idle minutes) or is stopped:
   `node scripts/human/job-queue.js stop` from an updated checkout, then any `run` from that checkout starts the new
   one. Running jobs keep running and re-register.
6. After a change to the live view, regenerate the images: `node scripts/human/job-queue.js --screenshots
scripts/human/job-queue/images`.
7. Update the usage text in `cli.ts`, the header of `job-queue.js`, the catalog row in
   [agent-scripts.md](../../../.agents/rules/agent-scripts.md) and
   [job-queue-reference.md](../../../.agents/rules/job-queue-reference.md) with a change of behavior.

The PreToolUse hook that sends build and test commands through the queue is a separate script,
`scripts/agent/check-queued-command.js` (generic engine modules `hook.js`, `queue-rewrite.js`, `command-rules.js`,
`plugin-loader.js`, `rules/`, `shell-reader.js`, plus `hook-rules.js` and `hook-io.js` from the plugins configured in
`job-queue.config.json`); the GPU lock facade is `scripts/human/gpu-lock.js` (backed by `lib/seat-lock.js`,
`lib/resource-lock.js`, and `plugins/nvidia-gpu/`).
The hook asks the plugins in the order of `plugins` in `job-queue.config.json`, and the first answer wins: the rules of
`hook-rules.js` (the first rule that matches a program decides), `rewrite` (the first plugin that returns an answer
decides the queue options), `confirmSharedGpu(command, shell, options)` (a plugin that answers false, or throws,
turns a `--gpu` rewrite into `--gpu-exclusive`: `job-queue-curius` answers with `share-refusal.ts`, the check its
client plugin applies before a shared turn, so the hook never queues a `--gpu` run that `run --gpu` refuses) and `messages` (the first plugin that has them). A repository plugin therefore comes before
the built-in plugins it refines: `job-queue-curius` answers the `--gpu` question of `dotnet test` before `dotnet`,
which alone can only call it undecided (`checkRepoBaselineConfig` fixes that order).

The `just` rule does not report a recipe that queues itself in every command line (`queuesEveryLine` in `justfile.js`):
each logical line of the recipe and of the recipes it depends on starts with `{{queue}}` (after an optional `@` or `-`),
holds an unquoted ` -- ` and has no unquoted `&&`, `||`, `;`, `|`, `&`, no backtick, `$(` outside single quotes, and no
`\` after it (a redirection such as `2>&1` is fine; PowerShell has no `\` escape, so the line would read differently
there). A justfile feature that rewrites lines makes no recipe of the justfile count: a backtick anywhere (top-level
assignment, parameter default, expression), `shell(`, `set shell`, `set positional-arguments`, `import`, `mod`
(`set windows-shell` is fine). A recipe of the closure that is a `[script]` or shebang recipe, or that passes a
parameter to a function (`replace(args, ...)`), does not count either. The hook then allows `just <recipe>` as written, so that `run --gpu` splits the build of its own
`dotnet test` before the GPU turn; wrapped in `run --gpu -- 'just <recipe>'`, the inner `run` would find the outer turn
(`CURIUS_JOB_QUEUE_IN_GPU_LOCK`) and build inside it. For that reason a command that joins such a recipe with a
command the hook would queue (`dotnet build X && just test`) is denied, with a sentence that says to run the recipe
alone, instead of being wrapped. The rule reads the justfile that `just` itself would use from the directory of the
hook payload (`engine.cwd()`: the nearest `justfile` or `.justfile` upwards, any case; `recipeQueue`, which the rewrite
uses, reads the same file), and asks the engine for the earlier segments of the command (`engine.earlierSegments()`,
`engine.directoryChanged()`). The recipe is not allowed as written when:
- the justfile cannot be found or read, defines no `queue` variable or is ambiguous (two candidates in one folder);
- an option or a variable stands before the recipe name (`-f`, `-d`, `--set`, `queue=x`), a directory change comes
  before it (`cd`, `builtin cd`, `Set-Location`, `env -C dir`, `env --chdir=dir`; the one exception is a single leading
  `cd <plain word> &&` to an existing folder, the form a build split accepts: `engine.leadingCdDirectory()`, and `just`
  then finds its justfile from that folder), or a `JUST_*` setting is in its
  launch prefix or an earlier segment (`JUST_JUSTFILE=x just test`, `$env:JUST_JUSTFILE=...`); a `JUST_JUSTFILE` that
  the session's environment already holds is invisible to the hook;
- an argument fails the allowlist, which reads each word as written in the command (not unquoted), since just writes
  the argument into the line as it is and bash, PowerShell and cmd read `\`, a backtick, `$`, `;` and quotes
  differently: a word passes when it is a plain token `[A-Za-z0-9_.,:=~/+-]+` or one whole pair of straight double
  or single quotes around plain characters; `!` and `*` are plain inside quotes in every placement (`--filter
  "Category!=X"`, `-m "**/Layout/**/*.cs"`). Spaces and `|&()` are allowed inside the quotes only when every line of
  the recipe puts the parameter directly inside straight double quotes (`"{{filter}}"`, or an expression that only
  joins it into such a word, like `"{{normal}}{{ if f == "" { "" } else { "&(" + f + ")" } }}"`): `just test-checked
  "Name~A|Name~B"` passes, `just test "A|B"` does not (its `{{args}}` stands bare). A backslash, backtick, `$`, `;`,
  `<`, `>`, `@` (PowerShell splatting), `%` (cmd variables, PowerShell `--%`), a quote inside the content, a typographic
  quote (U+2018 to U+201E), a line break or a word that is not one whole quoted string (`a"b"`) fails; so does a call with more arguments than the recipe has parameters (a variadic
  `*args` takes any number), since just would run the extra words as recipes. A parameter of a dependency that its
  lines use is never read.
- the line that the recipe would run with the arguments is one that its own `run --gpu` refuses. A plugin that exports
  `sharedGpuRefusal(command, shell, options)` supplies the check (`engine.sharedGpuRefusal`; `confirmSharedGpu` is its
  yes/no form for the rewrite). Only when an argument is given and such a plugin is enabled, the rule runs
  `just --dry-run <recipe> <args>` (5 s timeout, memoized per justfile, recipe and arguments for the life of the hook
  process: the hook judges a command up to three times; skipped when no queue line of the recipe can be a bare `--gpu`,
  that is when every queue line's options are literal and none has `--gpu`) and gives the
  check the words of each printed `run --gpu -- <command>` line (not `--gpu-exclusive`) as the shell splits them, which
  is what `run` receives; the curius plugin joins them with `CommandShell.join` as the queue does. `just test --filter X` gives a second
  `--filter`, `--logger trx` and `-p:X=Y` leave the share language; a dry run that fails or times out denies with its own
  message (`just --dry-run ... failed (<first stderr line or 'timed out'>)`);
- a variable of the justfile that a line uses is not a plain string literal (a bare `{{variable}}` is replaced by its
  literal before the line is judged, so `opts := "--no-build; dotnet build X"` ends the queue call; one inside an
  expression must have a plain literal), or the justfile has `env(`, `env_var(`, `env_var_or_default(` or
  `set allow-duplicate-variables`.

A recipe that queues itself but whose call fails one of these is denied with a message of its own: the `just` rule
returns `{ tool, verb, text, message }` and `hook.js` prints the messages in place of the generic text, which asks for
`run` (the generic text is added only for other reasons of the same command, such as a `dotnet build` joined to it). The
rewrite never wraps such a call (`rewrite()` returns null for a reason with a `message`), since inside `run` the build
of the recipe would run in the GPU turn. `run -- "just <recipe>"` for such a recipe is denied too
(`queuedSelfQueueingReason` in `command-rules.js`): the words after `--` become the text that job-queue.js receives
(`reader.argumentText`: `\"` of an outer double quote undone), that text is judged with `engine.argumentsIgnored()` true,
so the recipe counts as self-queueing whatever its arguments, and the reason carries its own message.
`run -- "cd <dir> && just <recipe>"` (the same single leading cd) is denied the same way; `run -- "just -f justfile
<recipe>"` and a cd to a folder that does not exist stay allowed, since the rule does not apply to them. The hook reads the Antigravity directory from the payload's `cwd`, then `args.Cwd`, then the first workspace
folder (`hook-io.js`), as `check-issue-refs.js` does.

Not followed by the hook, when it looks for a directory change or a `JUST_*` setting before `just`: `eval`, `case`
arms, `env -S` and brace expansion.
