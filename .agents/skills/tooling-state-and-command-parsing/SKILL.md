---
name: tooling-state-and-command-parsing
description: Read before changing the job queue (scripts/human/job-queue.js and its scheduler), a Claude Code / Antigravity hook, or any Node script that parses shell command text, tracks processes, holds locks or seats, samples memory, or retries. Covers fail-closed command grammars, hook failure modes, process identity and lifecycle, and simulating interleavings instead of sleeping.
---

# Tooling: State and Command Parsing

Why this skill exists: about 180 `fix:` commits were in the job queue, hooks, CI and scripts. The two big
families were lifecycle/race state never modelled (about 50 commits counting follow-ups) and shell-text
parsing that let unlisted spellings through (about 65). Several chains ran 7-10 commits:
#2661 (count the compiler server's memory in the memory budget), #2258 (share a GPU turn), #1717 (build
queue hook), the accepted-form refusal (7 commits over three review rounds), the process-marker stop (7).

## 1. Parsing commands: allow-list grammar, never a deny list

- A deny list of risky spellings is patched one spelling at a time forever. #1896 (hold the GPU only while it
  is used) closed bypasses one by one; #2361-era fix d6767117a / dbf46a6d2 switched to an allow-list grammar
  because `$env:` bare values and smart quotes kept getting through; #2373-era fixes then had to close
  free-form argument tokens (MSYS path conversion rewrote them).
- Tokenize with a real shell reader that knows quoting, option clusters, `--`, git global options and
  `-C <dir>`. Never match whole command text with regular expressions (a hook regex had overlapping
  alternation that backtracked).
- Stop reading wrapper options at `--` (mutate.js forwards the rest to Stryker).
- Replay a corpus of real session commands from the logs as a test; each replay of #1717 found new forms.

## 2. Hooks decide their failure mode explicitly

- Write down, per hook, whether an internal error allows or denies. Then make it so: a throwing error handler,
  an unparsable stdin, a plugin that fails and a timeout each take the decided path (47f043fcb, 6f92e13b8,
  54aa81f22, e69da18b2; the first fix still allowed a command when a plugin failed).
- `process.exit` belongs in `finally`, not after the call that may throw.
- Not only hooks: for every new error or cleanup path, make the first step fail in a test and assert that
  the first error reaches the user unchanged (a cleanup error may stand beside it, as in an `AggregateException`
  of both, but never replaces it) and that cleanup ran; the handler must not use the data that
  failed. #2140 (a failed process-table read left a stop pending forever under `Promise.all`), #2212
  (`process.exit` skipped `finally`; `rmSync` in an exit listener threw EBUSY), #2346 (cleanup replaced the
  original `CudaException` with an `AggregateException`), #2538 (an error handler threw again).

## 3. Process identity and lifecycle

- A record's identity is (id, pid, process start time), not the id alone or the pid alone; pids are reused
  and `adopt` must not take every job with a matching pid.
- Children inherit environment variables, markers and pipe handles. Decide for each one whether the child
  should see it (9c127ba21, c4f158845, 894aef8c1). A scheduler started through WMI gets no environment.
- On Windows: kill the tree (`taskkill /T`; netstandard2.0 has no `Kill(true)`, #317-era fix), msys breaks
  the parent-pid chain, a hard link shares node's inode so `chmod` hits node itself (9c2295f32), NTFS does not
  move a directory's mtime when a file inside it is rewritten (3019fdd9f).
- Check-then-use on files is a race (TOCTOU, 7f2bf340c). Take the lock or use an atomic rename.
- A TCP client can connect to itself on a local port (#1974, self-connect).
- A sample read before a grant must not count after it (memory sampler ordering, #2661 family).
  Tag every sample with where it came from (measured, cached, failed, partial) and the grant it belongs to;
  breach messages and "measured" records of a grant take only measured samples of that grant, and learned
  estimates take measured samples of earlier runs, never failed or cached ones (#2661:
  failed runs lowered the learned memory, cached-only records counted as measured; #2550: a failed read was
  reported with the old value as if measured).
- An up-to-date check or object cache keys on the tool itself (generator DLL, compiler binary and version),
  its arguments, its included files and the environment variables it reads (`CL`, `_CL_`, `INCLUDE`, `CPATH`,
  `GCC_EXEC_PREFIX`, `CCC_OVERRIDE_OPTIONS`), as the child process sees them. Deleting an output must make its
  producer run again. #1894 (generator DLL missing from `Inputs`), #2008 (compiler variables missing twice, and
  the MSVC record read only the vcvars environment), #524 (freshness by timestamps only), #598 (deleted `obj`
  artifacts were never regenerated).
- Windows launchers are not the process: killing `git.exe`, msys bash or `wsl.exe` can leave the real child
  running, and environment variable names are case-insensitive (`PATH` and `Path`), so normalise them before
  hashing (#2140, #2212: 4f5749020, 5f50b06d6).
- Read redirected stdout and stderr asynchronously; synchronous reads deadlock (e1689348a, 8a39e7115).

## 4. Test with simulated interleavings, not sleeps

- Model the scheduler's state machine as a pure function of events and drive it with scripted interleavings:
  reconnect during a grant, restart mid-job, a grant delivered twice (8d0e817d0), a client that dies holding
  the GPU (#1889, gpu cancel holder).
- A new per-record field gets a transition table. Grep every reader and writer of its sibling fields and
  write events (grant, early grant branches such as paused or start-now, reconnect or rebind, downgrade,
  reset, cancel, client lost) by action (set, clear, keep); drive each row in the interleaving test, and let a
  new grant branch reuse the main grant's bookkeeping. #2743 (the started-turn mark was honoured in the grant
  only, not in order, reset or downgrade; the paused branch never cleared its wait mark), #2258 (a downgrade
  flag cleared only by a queued answer), #2212 (the wait reason looked only at the first waiting job).
- Fixed sleeps in self-tests were replaced three times (#2209, self-test waits). Wait on a condition with a
  deadline instead.
- Thresholds (memory budgets, watchdogs) are tuned against recorded samples, not by editing a number and
  rerunning (the test memory watchdog chain re-tuned seven times).

## 5. Checklist

- [ ] New command forms are accepted by an allow-list grammar; unknown tokens are refused
- [ ] The hook's behavior on its own error is decided and tested (throw, bad stdin, plugin failure, timeout)
- [ ] Process records use (id, pid, start time); inherited env and handles are listed
- [ ] File checks and uses are atomic or locked
- [ ] The change has a scripted interleaving test (reconnect, restart, duplicate grant) and no fixed sleep
- [ ] A replay of recent real commands still passes
- [ ] A new record field has a transition table; samples carry their source; cache keys list the tool, its arguments and its environment
- [ ] A failure injected into the first step surfaces its own error unchanged, with any cleanup error beside it

Related: [agent-scripts.md](../../rules/agent-scripts.md), [job-queue-reference.md](../../rules/job-queue-reference.md).

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #317: [Feature]: Implement asynchronous execution (ExecuteAsync) for CUDA Graph runtime
- #524: [Bug]: The fatbin embeds only sm_86 SASS and no PTX, so kernels cannot launch on other GPUs
- #598: [Feature]: Spike mutation testing with Stryker.NET
- #1717: [Feature]: Local build/test queue to stop oversubscribing the machine
- #1889: [Bug]: Job queue: cancelling a running --gpu job can leave its GPU holder running and block the GPU
- #1894: [Bug]: GenerateYamlDialects does not rerun when the generator changes, so stale dialect sources break the build after a branch switch
- #1896: [Feature]: Job queue: hold the GPU only while it is used (build outside the turn, measure the hold, then concurrency)
- #1974: [Bug]: Job queue client on Linux can connect to itself while no scheduler listens
- #2008: [Perf]: Split the native module into several translation units and compile them in parallel
- #2140: [Bug]: job-queue cancel leaves grandchildren running: msys children on Windows (taskkill /T loses them) and SIGHUP-immune processes under WSL
- #2209: [Bug]: The job queue self-test fails at random on a busy machine: fixed waits of 1.5 s, 15 s and a 5 s git limit
- #2212: [Feature]: Job queue: show why and how long a job waits, warn when the worktree changed before it started, and log cwd and environment per job
- #2258: [Feature]: Job queue: share a GPU turn whose test filter only names tests outside Stress, Benchmark and GpuTrap
- #2346: [Perf]: ModPow above 1024 bits is bound by kernel launches: about 118 CUDA API calls per ladder step
- #2361: fix(jobqueue): allow env prefixes in name-filter share
- #2373: fix(jobqueue): replace shell parsing with allow-listed GPU share command language
- #2538: [Bug]: A device function in an extension block makes the generator throw and drop every kernel
- #2550: [Bug]: Tests.Cpu breaks its memory budget in some runs: the budget counts uncollected garbage and the breach message reports the peak after the gcdump
- #2661: [Perf]: Job queue: count the compiler server's memory in the memory budget, learned per project
- #2743: [Bug]: Job queue: start cannot run a waiting GPU turn while the queue is paused
