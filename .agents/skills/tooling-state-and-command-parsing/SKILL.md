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
- Read redirected stdout and stderr asynchronously; synchronous reads deadlock (e1689348a, 8a39e7115).

## 4. Test with simulated interleavings, not sleeps

- Model the scheduler's state machine as a pure function of events and drive it with scripted interleavings:
  reconnect during a grant, restart mid-job, a grant delivered twice (8d0e817d0), a client that dies holding
  the GPU (#1889, gpu cancel holder).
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

Related: [agent-scripts.md](../../rules/agent-scripts.md), [job-queue-reference.md](../../rules/job-queue-reference.md).

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #317: [Feature]: Implement asynchronous execution (ExecuteAsync) for CUDA Graph runtime
- #1717: [Feature]: Local build/test queue to stop oversubscribing the machine
- #1889: [Bug]: Job queue: cancelling a running --gpu job can leave its GPU holder running and block the GPU
- #1896: [Feature]: Job queue: hold the GPU only while it is used (build outside the turn, measure the hold, then concurrency)
- #1974: [Bug]: Job queue client on Linux can connect to itself while no scheduler listens
- #2209: [Bug]: The job queue self-test fails at random on a busy machine: fixed waits of 1.5 s, 15 s and a 5 s git limit
- #2258: [Feature]: Job queue: share a GPU turn whose test filter only names tests outside Stress, Benchmark and GpuTrap
- #2361: fix(jobqueue): allow env prefixes in name-filter share
- #2373: fix(jobqueue): replace shell parsing with allow-listed GPU share command language
- #2661: [Perf]: Job queue: count the compiler server's memory in the memory budget, learned per project
