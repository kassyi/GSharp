set windows-shell := ["pwsh.exe", "-NoLogo", "-Command"]
export DiffEngine_Disabled := "true"

# Every dotnet test of these recipes: a test host that dies (OutOfMemoryException, the heap hard limit of
# tests/Directory.Build.props) leaves a mini dump in its TestResults directory
blame_crash := "--blame-crash --blame-crash-dump-type mini"

# The recipes that build, test, fuzz or benchmark run their command through the job queue
# (scripts/human/job-queue.js, .agents/rules/job-queue.md): it waits for free slots of the machine and adds the
# MSBuild node limit (-m:<n>) to each dotnet build / test of the command. With --gpu it builds as a CPU job first and
# then waits for the GPU turn. Run the recipes as they are: inside job-queue.js run --gpu the build would run inside the
# GPU turn.
queue := "node scripts/human/job-queue.js run"

# The filter of a normal run: no Stress, Benchmark or GpuTrap tests
normal_tests := "Category!=Stress&Category!=Benchmark&Category!=GpuTrap"

# Run normal tests excluding heavy stress and benchmark tests and the tests that raise a real GPU fault (GpuTrap)
test *args="":
    {{queue}} --gpu -- dotnet test --filter "{{normal_tests}}" \
        {{blame_crash}} {{args}}

# Run tests with code coverage collection
test-coverage *args="":
    {{queue}} --gpu-exclusive -- dotnet test -s coverage.runsettings \
        --filter "{{normal_tests}}" {{blame_crash}} {{args}}

# Run the tests with coverage and list the lines changed since base that no test executed
coverage-diff base="main":
    {{queue}} --gpu-exclusive -- node scripts/human/coverage-diff.js --run --base {{base}}

# Differential tests: C# oracle vs managed vs native CPU (no GPU)
test-differential-cpu *args="":
    {{queue}} -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cpu/Kassyi.Curius.Tests.Cpu.csproj \
        --filter "Category=Differential&Category!=Stress" {{blame_crash}} {{args}}

# Build Tests.Cpu with native sanitizers (ASan/UBSan on Linux, ASan on Windows) and run Differential + Execution tests
test-sanitized *args="":
    {{queue}} -- node scripts/human/test-sanitized.js {{args}}

# Build Tests.Cpu with one stack per GPU thread on the native path (CuriusNativeBarrierModel=Stack) into
# bin/<os>-stack and obj/<os>-stack, and run its Differential and Execution tests
test-native-stack *args="":
    {{queue}} -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cpu/Kassyi.Curius.Tests.Cpu.csproj \
        -p:CuriusNativeBarrierModel=Stack -p:CuriusOutputVariant=stack \
        --filter "(Category=Differential|Category=Execution|Category=GpuExecution|Category=CpuExecution)&Category!=Stress&Category!=Benchmark" \
        {{blame_crash}} {{args}}

# Build Tests.Cpu's native modules with clang-cl (CuriusNativeCompiler=ClangCl) into bin/<os>-clang-cl and
# obj/<os>-clang-cl, and run its Differential and Execution tests (Windows)
test-native-clang *args="":
    {{queue}} -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cpu/Kassyi.Curius.Tests.Cpu.csproj \
        -c Release -p:CuriusNativeCompiler=ClangCl -p:CuriusOutputVariant=clang-cl \
        --filter "(Category=Differential|Category=Execution|Category=GpuExecution|Category=CpuExecution)&Category!=Stress&Category!=Benchmark" \
        {{blame_crash}} {{args}}

# Build Tests.Cpu with one OS thread per GPU thread on the managed path (CuriusManagedBarrierModel=Stack) into
# bin/<os>-managed-stack and obj/<os>-managed-stack, and run its Differential and Execution tests (no GPU)
test-managed-stack *args="":
    {{queue}} -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cpu/Kassyi.Curius.Tests.Cpu.csproj \
        -p:CuriusOutputVariant=managed-stack -p:CuriusManagedBarrierModel=Stack \
        --filter "(Category=Differential|Category=Execution|Category=GpuExecution|Category=CpuExecution)&Category!=Stress&Category!=Benchmark" \
        {{blame_crash}} {{args}}

# Compare Differential tests between the default build and a stack barrier model (native | managed | both) in one queued job
diff-barrier-models models="native" *args="":
    {{queue}} -- node scripts/human/compare-barrier-models.js --run --models "{{models}}" \
        {{ if args == "" { "" } else { "-- " + args } }}

# Build and time Tests.Cpu across barrier-model variants (or pass `3 Release --kernels` for BarrierModelBenchmark) into tmp/time-barrier-models/<date>/summary.md
time-barrier-models runs="3" config="Release" *args="":
    {{queue}} -- node scripts/human/time-barrier-models.js --runs "{{runs}}" --config "{{config}}" {{args}}

# Tests.Cuda with both CPU paths on stacks (CURIUS_BOTH_STACKS), in an output folder of its own: the CUDA runs of the
# forms only the stacks keep, compared with the C# oracle. The GPU alone: a -p: build is not a shared form
test-cuda-both-stacks *args="":
    {{queue}} --gpu-exclusive -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda/Kassyi.Curius.Tests.Cuda.csproj \
        -p:CuriusNativeBarrierModel=Stack -p:CuriusManagedBarrierModel=Stack -p:CuriusOutputVariant=both-stack \
        --filter "{{normal_tests}}" {{blame_crash}} {{args}}

# Differential tests: C# oracle vs CUDA
test-differential-cuda *args="":
    {{queue}} --gpu -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda/Kassyi.Curius.Tests.Cuda.csproj \
        --filter "Category=Differential&Category!=Stress&Category!=Benchmark&Category!=GpuTrap" {{blame_crash}} {{args}}

# Tests.Cuda built checked (C#'s checks in the device code), in an output folder of its own. A filter narrows the run
# (dotnet test takes one --filter, so it is joined to the fixed one): `just test-checked "FullyQualifiedName~X"`.
# Arguments without a filter go after an empty one: `just test-checked "" --no-build`
test-checked filter="" *args="":
    {{queue}} --gpu-exclusive -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda/Kassyi.Curius.Tests.Cuda.csproj \
        -p:CuriusCheckedBuild=true -p:CuriusOutputVariant=checked \
        --filter "{{normal_tests}}{{ if filter == "" { "" } else { "&(" + filter + ")" } }}" \
        {{blame_crash}} {{args}}

# Tests that raise a real GPU fault (a CUDA trap of a cooperative launch or an mbarrier wait), each in a child process,
# one at a time pause_ms apart, plus the CUDA fault seeds of the differential tests that CUDA does not check
test-gpu-trap pause_ms="3000" *args="":
    {{queue}} --gpu-exclusive -- dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda/Kassyi.Curius.Tests.Cuda.csproj \
        --filter "(Category=GpuTrap|Category=Differential)&Category!=Stress" \
        -e CURIUS_CUDA_TRAP_TESTS=1 -e CURIUS_CUDA_TRAP_PAUSE_MS={{pause_ms}} {{blame_crash}} {{args}}

# Run differential kernel fuzzer (profile: M|C|G or managed|cpu|all); it takes the GPU lock itself for its GPU steps
fuzz-diff profile="cpu" minutes="5" *args="":
    {{queue}} --weight 2 -- node scripts/human/fuzz-differential.js --profile {{profile}} --minutes {{minutes}} {{args}}

# Compare generated C++/CUDA of a base ref and the working tree on fuzzer kernels
fuzz-compare base="origin/main" batches="20" *args="":
    {{queue}} --weight 2 -- node scripts/human/fuzz-differential.js --compare-base {{base}} \
        --batches {{batches}} {{args}}

# count can take the time: `test-stability 5h15m` for 5 hours 15 minutes, `test-stability 10000` for 10000 times
# Run tests multiple times to detect flaky tests; see scripts/human/test-stability.js --help
test-stability count="10" continue_on_error="false" shuffle="true" seed="" *args="":
    {{queue}} --gpu-exclusive -- node scripts/human/test-stability.js --count "{{count}}" \
        {{ if continue_on_error == "true" { "--continue-on-error" } else { "" } }} \
        {{ if shuffle == "true" { "" } else { "--no-shuffle" } }} \
        {{ if seed == "" { "" } else { "--seed " + seed } }} \
        {{ if args == "" { "" } else { "-- " + args } }}

# Run the tests of one TestCategory (values: the TestCategory enum), e.g. `just test-category Stress`
test-category category *args="":
    {{queue}} --gpu-exclusive -- dotnet test --filter "Category={{category}}" {{blame_crash}} {{args}}

# e.g. `just test-memory Kassyi.Curius.Tests.Cpu -c Release --filter "Category!=GpuExecution"`; test-memory.js --help
# One run of a test project: its memory peak, the tests that raised it, dotnet-counters and a gcdump at the end; a
# Cuda project runs under the GPU lock
test-memory project *args="":
    {{queue}} {{ if project =~ "Cuda" { "--gpu-exclusive" } else { "" } }} -- \
        node scripts/human/test-memory.js {{project}} {{args}}

# Run compute benchmarks (sgemm, sha256, bs, reduce, all)
bench suite="all" *args="":
    {{queue}} --gpu-exclusive -- dotnet run --project src/Apps/Kassyi.Curius.Benchmarks -c Release -- compute-bench {{suite}} {{args}}

update-agents:
    npx --yes "git+ssh://git@github.com/kassyi/antigravity-global-agents.git" --copy

# Run GPU Pi Benchmark (e.g. `just bench-pi 100k`, `just bench-pi 1M`, `just bench-pi 1M --hex`)
bench-pi digits="100k" *args="":
    {{queue}} --gpu-exclusive -- dotnet run --project src/Apps/Kassyi.Curius.Benchmarks -c Release -- gpu-pi {{digits}} {{args}}

# Run a C# code snippet as a DocTest with explicitly defined dependencies
doctest file_path assemblies="":
    {{queue}} -- node scripts/human/test-doc-snippet.js --file-path "{{file_path}}" --assemblies "{{assemblies}}"

# e.g. `just mutate gpumath`, `just mutate compiler main`, `just mutate compiler "" -m "**/Layout/**/*.cs"`
# Mutation testing with Stryker.NET. phase: gpumath | compiler | compiler-cuda (the CUDA dialect snapshots only).
# since: a git ref to mutate only files changed after it (empty = all files). Reports go to tmp/tool-owned/stryker/<phase>.
# The test host heap is capped at 8 GB (CuriusTestHeapHardLimit in bytes; set it to override), so a mutant that
# allocates without bound fails instead of exhausting memory.
mutate phase="gpumath" since="" *args="":
    {{queue}} {{ if phase != "gpumath" { "" } else if since + args == "" { "--gpu" } else { "--gpu-exclusive" } }} -- node scripts/human/mutate.js --phase "{{phase}}" \
        {{ if since != "" { '--since "' + since + '"' } else { "" } }} -- {{args}}

# Demangle C++ / Curius identifiers in a build/runtime log (pass file path, "-" for stdin, or "help" / "-- --help" for usage)
curius-demangle log_path="-" symbols_path="":
    dotnet run --project src/Compiler/Kassyi.Curius.Compiler.Generators -- demangle "{{log_path}}" "{{symbols_path}}"

# The job queue live, one line per job with its timeline (arrows select, c cancel, s start, m move, w slots, ? keys)
queue-watch:
    node scripts/human/job-queue.js status --watch

# The same view in a new Windows Terminal window
[windows]
queue-window:
    wt -w new --title "job queue" -d "{{justfile_directory()}}" node scripts/human/job-queue.js status --watch

[unix]
queue-window:
    @echo "Run just queue-watch in a terminal window of its own."

# Print the environment of a bug report (OS, GPU, CUDA, host C++, .NET) as Markdown; e.g. `just env-info --json`. Same source on Windows and Unix; needs the .NET SDK 10.0.300 or later (`#:include`)
env-info *args="":
    dotnet run tools/collect-env/collect-env.cs -- {{args}}

# Print a trusted_keys.txt line (`<key>,fnv1a64:<fingerprint>`) for a 64-char hex or 44-char Base64 Ed25519 public key
[windows]
trusted-key-line key:
    $k = '{{key}}'; if ($k.Length -eq 64) { $hex = $k.ToLowerInvariant() } elseif ($k.Length -eq 44) { $hex = [System.BitConverter]::ToString([Convert]::FromBase64String($k)).Replace('-', '').ToLowerInvariant() } else { throw 'key must be 64 hex or 44 Base64 characters' }; [bigint]$h = [bigint]::Parse('14695981039346656037'); [bigint]$prime = [bigint]::Parse('1099511628211'); [bigint]$mod = [bigint]::Pow(2, 64); foreach ($c in $hex.ToCharArray()) { $h = (($h -bxor [bigint][int]$c) * $prime) % $mod }; $s = $h.ToString('x').TrimStart('0').PadLeft(16, '0'); "$k,fnv1a64:" + $s.Substring(0, 10)

[unix]
trusted-key-line key:
    #!/usr/bin/env bash
    set -eu
    k='{{key}}'
    case ${#k} in
        64) hex=$(printf '%s' "$k" | tr 'A-F' 'a-f') ;;
        44) hex=$(printf '%s' "$k" | base64 -d | od -An -v -tx1 | tr -d '[:space:]') ;;
        *) echo 'key must be 64 hex or 44 Base64 characters' >&2; exit 1 ;;
    esac
    # bash integer arithmetic wraps modulo 2^64, which is exactly what 64-bit FNV-1a needs
    h=-3750763034362895579
    for ((i = 0; i < ${#hex}; i++)); do
        printf -v c '%d' "'${hex:i:1}"
        h=$(( (h ^ c) * 1099511628211 ))
    done
    printf '%s,fnv1a64:%s\n' "$k" "$(printf '%016x' "$h" | cut -c1-10)"


# Run every long check in one go (benchmarks serially, then GPU / remote sanitizer / CPU-mutation lanes in parallel
# via job-queue.js); see scripts/human/long-checks.js --help
long-checks *args="":
    node scripts/human/long-checks.js {{args}}

# Compare the BenchmarkDotNet *-report-full.json reports of a base and a head run with a Mann-Whitney U test;
# exits 1 on a significant slowdown (options: --threshold <percent>, --pvalue <p>, --json-out <file>)
bench-compare base head *args="":
    {{queue}} -- dotnet run --project src/Apps/Kassyi.Curius.Benchmarks -c Release -- bench-compare {{base}} {{head}} {{args}}
