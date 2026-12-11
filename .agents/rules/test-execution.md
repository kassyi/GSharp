---
trigger: model_decision
description: Read before running tests, fuzzing or mutation testing, or acting on a pull request (CI, review labels, merging) - just recipes, GPU fault tests, memory budgets, CI.
---

# Test Execution Rules (`just`)

> [!IMPORTANT]
> **Always run tests via `just` (or set `DiffEngine_Disabled=true` / `CI=true`).**
> `Verify` snapshot failures launch interactive diff viewers (DiffEngine) by default, which blocks headless/agent runs indefinitely. `just` disables this automatically.

| Command | Scope |
| ----- | ----- |
| `just test` | All normal tests (excluding Stress, Benchmark and GpuTrap) |
| `just test-category <Category> [args]` | One `TestCategory` enum value, e.g. `just test-category Stress` |
| `just test-differential-cpu` | Differential tests on Tests.Cpu: each kernel on the managed and native paths against the sequential C# oracle (`Category=Differential`, no GPU) |
| `just test-native-stack [args]` | Build `Tests.Cpu` with `GSharpNativeBarrierModel=Stack` into `bin/<os>-stack` and `obj/<os>-stack` and run its Differential and Execution tests |
| `just test-managed-stack [args]` | Build `Tests.Cpu` with `GSharpManagedBarrierModel=Stack` into `bin/<os>-managed-stack` and `obj/<os>-managed-stack` and run its Differential and Execution tests (no GPU) |
| `just diff-barrier-models [models] [args]` | Run Differential tests on `Tests.Cpu` in the default build and the `models` variant (`native` [default], `managed`, or `both`) with `GSHARP_DIFF_RECORD` and compare outputs and first failures via `compare-barrier-models.js` |
| `just time-barrier-models [runs] [config] [args]` | Build `Tests.Cpu` in `default`, `stack`, `managed-stack` and `both-stack`, run `Category!=Stress&Category!=Benchmark` interleaved `runs` times (default `3`, `Release`), and write `tmp/time-barrier-models/<date>/summary.md` (pass `3 Release --kernels` for `BarrierModelBenchmark`) |
| `just test-differential-cuda` | The same differential tests on Tests.Cuda against CUDA (uses the GPU; the recipe queues itself with `--gpu`). Long runs: `just test-stability` (`scripts/human/test-stability.js`), whose `TEST_SEED` adds one input seed per iteration |
| `just test-checked [filter] [args]` | Build `Tests.Cuda` with `GSharpCheckedBuild=true` (C#'s checks in the device code, `GSHARP_CHECKED`) into `bin/<os>-checked` and `obj/<os>-checked`, so the release build's outputs stay as they are, and run its normal tests (no Stress, Benchmark or GpuTrap; a `filter` such as `"FullyQualifiedName~WideArrayIndexTests"` is joined to that with `&`, since `dotnet test` takes only one `--filter`; arguments without a filter go after an empty one, `just test-checked "" --no-build`, or the first of them becomes the filter); the test assembly carries `AssemblyMetadata("GSharpCheckedBuild")`, so `DiffPaths.IsCudaCheckedBuild` runs the CUDA cells that only a checked build checks. Uses the GPU (queues itself with `--gpu`). Run it before pushing a change to the device checks (the `#ifdef GSHARP_CHECKED` code of the prelude, error sites, the check tests) |
| `just test-gpu-trap [pause_ms] [args]` | Tests.Cuda tests that raise a real GPU fault (`Category=GpuTrap`: a CUDA `trap;` in a child process) and the CUDA cells of the differential fault seeds that are a known exception divergence on CUDA (a check CUDA does not make, such as a bounds or null check of a release build, so the launch may touch an illegal address), which every other run skips (#1457). A failing CUDA thread records its error and exits without a fault (sm_70 and later): a waiter at an mbarrier exits through `__gsharp_wait_check`, and the threads of a block that waits at the grid barrier leave it and exit. A thread still traps only when the launch has no error record, when other launches hold both its own record and the shared record, or before sm_70. Sets `GSHARP_CUDA_TRAP_TESTS=1`; the children run one at a time, the recipe's pause argument (default 3000 ms) apart. The recipe queues itself with `--gpu-exclusive`. On Windows each fault logs nvlddmkm Event 153, resets the GPU engine and writes a live kernel dump, and a series of them has frozen the machine, so run it only when a change touches the device error channel or the trap path |
| `just fuzz-diff [profile] [minutes] *args` | Differential kernel fuzzer (`profile`: `M`/`managed`, `C`/`cpu` [default], or `G`/`all`; extra arguments such as `--allow-issue <n>` and `--swarm-focus <mode>` (for example `warp-shuffle`, `barrier`, `iterator`, `suspending-call`, `split-points`) are passed to `fuzz-differential.js`; wraps GPU execution in `gpu-lock.js`) |
| `just test-memory <project> [args]` | One run of a test project with the memory report, `dotnet-counters` and a gcdump at the end; prints the peak, the tests that raised it and the types left on the heap (see Memory budgets) |
| `just coverage-diff [base]` | `just test` with coverage, then the lines changed since `base` (default `main`) that no test executed |
| `just mutate [gpumath\|compiler\|compiler-cuda] [since]` | Stryker.NET mutation test of the host code (`gpumath`: `Kassyi.GSharp.Stdlib.GpuMath`, `compiler`: `Kassyi.GSharp.Compiler` with `Tests.Cpu` minus the Differential tests that only run kernels generated at build time and so execute no compiler code (the ones that run the generator in process, `SpillOrderMutatingGetterTests` and `MathDifferentialTests`, stay), `compiler-cuda`: the files of the same compiler that branch on the CUDA dialect, with the `Tests.Cuda` snapshots; Tests.Cpu already kills most mutants elsewhere), optionally only the files changed after `since`. Runs for hours and uses the GPU (`gpumath`); report in `tmp/tool-owned/stryker/<phase>`. Stryker does not write the AOT artifacts under `obj/` (generator-invariants §7), so the build is usable after the run as it is. The test host heap is capped at 8 GB (`GSharpTestHeapHardLimit`, in bytes; set it to override), so a mutant that allocates without bound fails its tests instead of exhausting memory |

The machine and its GPU are shared by every agent and worktree: run every build and test command through the job queue (`node scripts/human/job-queue.js run [--gpu] -- "<command>"`, [job-queue.md](job-queue.md)). The `just` recipes above queue themselves: run them as they are, never inside `run`.

A test that raises a real GPU fault carries `[Category(TestCategory.GpuTrap)]`, runs its launch in a child process (`CudaTrapRuns.RunIsolated`, or `CudaTrapGate.RunPaced` around the start of the child) and skips unless `GSHARP_CUDA_TRAP_TESTS=1`, so `just test`, CI and a plain `dotnet test` raise no fault. A differential case keeps its fault seeds in the default run; a CUDA cell that is a known exception divergence is skipped, and the report lists those seeds. A test that expects a CUDA device error that does not trap (the other differential fault seeds included) runs in the test host, in `[Collection(TestCollections.DeviceExclusive)]`: the process has one device error slot, so the error of a test running beside another one could be thrown by the other test's synchronization.

Kernel pools after GPU faults on Windows: a first measurement read only the pool counters and took their growth during repeated faults for a driver leak. A second measurement that also read the pool tag table found the growth in file system and filter caches from unrelated disk activity: 200 faults of a plain CUDA program whose kernel ends in `trap;` (driver 621.24) grew the tags of the GPU driver by 2 MB and the memory outside any tag not at all, and 50 faults right after a reboot grew nothing. Over nine days of test runs the pools of one machine still reached 8.3 GB nonpaged and 11.1 GB paged, with no tag data to say what held them. So the counters show how much the pools grew, not why: before blaming GPU faults, list the pool tags that grew (poolmon) on an otherwise idle machine. A plain CUDA trap logs one nvlddmkm Event 153 entry; a G# test process logs two per fault. `gpu-lock.js` reads the pools and the Event 153 entries while the command starts and before it releases the lock (`scripts/human/gpu-fault-watch.js`, about 0.1 s each), prints them with the entries of the run, appends them to `tmp/gpu-pool-log.tsv` of the main checkout, and warns when the nonpaged pool is above 6 GB before the run or the pools grew by more than 1 GB; `GSHARP_GPU_POOL_WATCH=0` turns it off. `just test-stability` and `just long-checks` write the same readings into their summaries. When the warning suggests a reboot, tell the user, and do not start another run that faults.

GPU holds: while it holds seat 0 (`tmp/gpu-test-lock`, alongside seat 1 `tmp/gpu-test-lock-seat1`), `gpu-lock.js` (via `scripts/human/job-queue/plugins/nvidia-gpu/holds.js`) samples the GPU with one `nvidia-smi -lms 1000` process and at release appends a row to `tmp/gpu-hold-log.tsv` of the main checkout: start, held seconds, exit code, period in ms, samples, mean utilization, busy share (samples at 20% or more; a GPU that drives the display reads 3 to 9% idle), the memory at the first sample and the peak in MiB, a note (why `nvidia-smi` gave nothing), the command and the lock mode (`exclusive` or `shared`; older 11-column rows default to `exclusive`). `node scripts/human/gpu-lock.js --holds [--since <date>]` sums them up (grouped by `mode` when `shared` rows exist): held time, busy share weighted by held time, memory peaks, the busiest and idlest holds. `GSHARP_GPU_HOLD_WATCH=0` turns it off.

Test assemblies discard console output (`TestConsole.Silence()`); set `GSHARP_TEST_VERBOSE=1` to see `Logger` / benchmark output.

Pick the command matching the domain you modified. Methodology (TDD, snapshot hierarchy) lives in [test-architecture.md](test-architecture.md).

## Job queue

Every build and test command goes through the job queue: [job-queue.md](job-queue.md).

## Memory budgets

Every test assembly has a memory budget for its whole test host in `tests/memory-budgets.yml`. The watchdog of
`Kassyi.GSharp.Tests.Infrastructure` (`MemoryBudget`) runs in every test host and samples the peak memory of the process
every 250 ms and at the start and end of every test: the peak private memory (commit charge) on Windows, the private
resident memory (`RssAnon` + `RssShmem`; `RssShmem` holds the JIT's code under W^X) on Linux, whose peak is the
largest sample. Native allocations count; mapped files (the runtime and the loaded assemblies) do not, on either
system.

- **Up to three budgets per assembly**: `<test project name>: <MB>[, stress <MB>][, large <MB>]`, one line per test project at column 0
  (`MemoryBudgetFileTests` fails when a test project has no line or a line names no test project). The first value
  holds for a run without Stress and Benchmark tests (`just test`); the `stress` value takes over when the first test
  with `[Category(TestCategory.Stress)]` or `[Category(TestCategory.Benchmark)]` starts (the CI filter
  `Category!=GpuExecution` runs them). The `large` value (after `stress`, or right after the first value) takes over when a test
  with `[Category(TestCategory.LargeMemory)]` starts: a test whose peak is set by the size it tests, not by leaks (the
  2 GiB buffer round trips of `GpuBufferTests`, which also carry `Stress`). The profile only widens within a process
  (default, stress, large); an assembly without a `large` value keeps its stress value for such a test (the first value when it has no stress value either). A value that would never apply (a `stress` value not above the first, a `large` value not above the ones before it) is left out; `MemoryBudgetFileTests` checks it. A value is at most 1048576 MB. CI runs
  `(Category=LargeMemory&Category!=GpuExecution)|FullyQualifiedName=<the final check>` (the final check is selected too, so
  that this host is checked as a whole and writes its report line; the GPU variant needs a GPU and stays out of the
  GPU-less jobs) in a test host of its own after the main step, which filters it out
  with `Category!=LargeMemory`, so the large budget does not hide a leak of the other tests. The build configuration does not change the peaks measurably, so it does not
  select a budget.
- **Breach**: every test that was running when the peak passed the budget fails with `MemoryBudgetExceededException`.
  The message gives the peak, the budget and its profile, the running tests (one of them caused the growth), the five
  tests that raised the peak most (growth of the peak, on Linux the largest sample, between their start and end;
  approximate while tests run in parallel) and the memory snapshot taken at the breach.
- **Snapshot at the breach**: `dotnet-gcdump collect` of the test host plus its `dotnet-gcdump report` (types by size),
  run one-shot through `dotnet dnx` at a pinned version, into `tmp/tool-owned/test-memory/<assembly>-<time>-<pid>/`.
  `GSHARP_TEST_MEMORY_DUMP=full` writes a full dump (`dotnet-dump collect --type Full`) instead; `none` writes nothing.
  A tool that fails or does not finish in time is named in the message; the failing test waits at most about three
  minutes for it.
- **Final check**: `MemoryBudgetFinalCheck.WholeRunPeak_StaysWithinBudget`, compiled into every test assembly, runs
  after every other test (a `DisableParallelization` collection, ordered last by `MemoryBudgetCollectionOrderer`) and
  fails when the peak of the run passed the budget, also between tests (fixtures, disposal). A run filtered to some
  categories skips it unless the filter keeps `Category=Unit`.
- **Backstop**: `tests/Directory.Build.props` caps the managed heap at twice the larger budget
  (`System.GC.HeapHardLimit`). `GSharpTestHeapHardLimit` set from outside (`just mutate`) takes precedence. Under the
  limit, `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` is the limit, not the machine: a test that checks the
  machine's free memory uses `ProcessMemory.ReadAvailablePhysicalBytes()`.
- **Dead hosts**: the `just` test recipes and CI pass `--blame-crash --blame-crash-dump-type mini`, so a host that dies
  (for example at the heap limit) leaves a mini dump under its `TestResults` directory. CI uploads `tmp/tool-owned/test-memory/`
  and those dumps as the `memory-diagnostics-<os>-<suite>` artifact when a job fails.
- A breach is a finding, not a number to raise: find the test that grew and fix the growth. Raise a budget only when the
  growth is intended, and say why in the PR.

To look into one suite: `just test-memory <project> [-c <configuration>] [--filter <expr>]`
(`scripts/human/test-memory.js`) runs it once with the report on and no budget, samples the host with `dotnet-counters`,
takes a gcdump at the end of the run and prints the peak, the tests that raised it, the counter maxima and the types
left on the heap. The recipe queues a Cuda project with `--gpu-exclusive` itself: run it as it is.

To measure and update the budgets: set `GSHARP_TEST_MEMORY_REPORT=<dir>` (under `tmp/`) and
`GSHARP_TEST_MEMORY_BUDGET_MB=1000000` (no breach); each test host appends
`<peak MB>\t<GC heap peak MB>\t<budget MB>\t<tests run>\t<profile>\t<metric>` to `<dir>/<assembly>.tsv`, and its top
growth to `<assembly>.top.tsv`, when its final check runs. Run the suite three times each on Windows as `just test` and
as CI runs it (`-c Release --filter "Category!=GpuExecution"` with `GSHARP_TEST_NO_CUDA=1`), and on Linux (WSL) as CI
runs it, with the filter of that CI step as a run of its own for the `large` value. Per assembly, the first
budget is 1.2 times the largest peak of the `default` profile lines, the `stress` budget 1.2 times the largest peak of
the `stress` lines and the `large` budget 1.2 times the largest peak of the `large` lines, each rounded up to a multiple
of 64 MB.
`GSHARP_TEST_MEMORY_BUDGET_MB` alone replaces all the budgets (first, stress and large) of every assembly of the run.

## CI (GitHub Actions)

`.github/workflows/gpu-tests.yml` ("Hybrid CI") runs the tests without CUDA on GitHub-hosted runners. The repository is public, so these runners have no minute limit.

- **Ubuntu** and **Windows** run side by side for every pull request (every base branch, so a stacked PR is tested too) and every push to `main`. A failure on one OS does not cancel the other.
- Each OS runs three jobs in parallel, each building only what it tests: `Tests.Cpu`, `Tests.Cuda` and `Other tests` (every other project of the solution, including the Integration tests). Every job uploads its `.trx` files as `test-results-<os>-<suite>` (kept 7 days); `node scripts/human/ci-test-durations.js <dir>` lists the slowest tests, classes and collections from them.
- `commit-messages.yml` (job `Commit messages`) fails a pull request with a commit whose message does not follow Conventional Commits (`<type>(<scope>)[!]: <description>` with required `[a-z0-9-]+` scope, types `feat`, `fix`, `docs`, `style`, `refactor`, `perf`, `test`, `build`, `ci`, `chore`, `revert`, plus `- Details of changes:` and `- Technical background:` in the body, and `- Symptom:`, `- Cause:`, `- Solution:` for `fix`; or `Revert "..."`; a commit that does not descend from the commit that brought this rule in keeps the earlier one, a subject with an optional scope), so no `wip` or `fixup!` commit either: the merge commit brings every commit into `main` as it is. Reword such commits before the merge. The same job checks the pull request title by the header rule and runs again when the title is renamed.
- A new run for the same pull request cancels the one still running. A change to `docs/**`, `.agents/**` or Markdown files alone runs nothing.

What an agent does:

- An agent reviews every pull request and posts the review as one comment (the pr-review-pairing skill). The review starts with `git merge-tree --write-tree origin/<base> origin/<head>` and `gh pr checks <n>`; a conflict or a failing check is a blocking item. The agent adds the `agent-reviewed` label just before posting it, so that the comment runs the review gate with the label in place.
- The user samples pull requests and adds the `human-reviewed` label to the ones they reviewed themselves. A pull request whose description marks a breaking change, or whose review raises a question of the semantics charter, waits for the user before it is merged.
- When a pull request carries either label, read every review comment (`gh pr view <n> --comments` and `gh api repos/<owner>/<repo>/pulls/<n>/comments`), reply on the pull request with a decision per item (fixed here, or filed as an issue with its milestone), make the fixes, and push them.
- A pull request is ready to merge when it carries `agent-reviewed` or `human-reviewed`, every review item is fixed or filed, and both its Ubuntu and Windows runs are green. The agent then merges it. The `review-gate` status (`.github/workflows/review-gate.yml`), which the main ruleset requires, blocks the merge until the pull request carries one of the two labels and at least one comment or review by a person. Only a comment (or a manual `gh workflow run review-gate.yml`, which checks every open pull request) runs the gate, since GitHub no longer runs the default branch's workflow on label events of public repositories: add the label first, then write the comment, and comment again after a push or after removing a label (a removed label leaves the passing status in place until the next run). A review written only as line comments in the Files tab does not run it either; follow it with a conversation comment.
- Several pull requests that are ready go into `main` through one batch pull request, not one by one. One by one, each merge sends every other pull request back to run again on the new `main`, so a backlog never clears; a batch runs once for all of them, and `main` still receives only a combination that passed.
  - A batch holds one area (the IR, structs, the launcher, ...), so its review and its conflicts stay in one place.
  - Each pull request in it is reviewed first, as for a merge of its own: `agent-reviewed` or `human-reviewed`, and a preflight stamp with `blocking: none`.
  - Make a branch `merge/batch-<area>-<date>` from `origin/main` and merge each pull request into it by number: `git fetch origin pull/<n>/head`, then `git merge --no-ff FETCH_HEAD`, a stacked one after its base (a branch name can be missing or name another branch). Note each head commit you merged. Resolve the conflicts and regenerate the snapshots in commits on the batch branch.
  - Open a pull request titled `chore(merge): <area> batch`. Its body lists each pull request with its title and carries the closing keywords of their issues.
  - Merge the batch with `--merge` once it is reviewed and green on both OS. Just before, compare each pull request's current head (`gh pr view <n> --json headRefOid`) with the commit you merged; if one moved, build the batch again, since the new commits would not reach `main` and the pull request would not show as merged. The pull requests in it show as merged, since their commits reach `main`.
  - When the batch fails, leave out the pull request that broke it and every pull request stacked on it (a stacked branch still carries its base's commits): make the batch again from `origin/main` with the other pull requests only, never by reverting a merge (a reverted pull request still reaches `main`, so it shows as merged). Force-pushing is not allowed, so the rebuilt batch goes on a new branch (`merge/batch-<area>-<date>-2`) and into a new batch pull request, and the old batch pull request is closed with a link to the new one. Drop them from the batch body's list and closing keywords (or their issues close with the batch), and run the batch again. Never merge part of a batch by hand.
- When you hand the user a merge order, list only pull requests whose runs are green on both OS, or say which ones still wait for them.
- Do not close and reopen a pull request to start CI again; it does not always pick up a newer `main`. To test against a newer `main`, push one merge of `main` into the branch. Re-running from the Actions page reuses the old merge.
- If the run on a push to `main` fails, fix `main` first.
