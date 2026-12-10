#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Kassyi.GSharp.Compiler.Tasks;
using Kassyi.GSharp.Compiler.Tasks.Helpers;
using Kassyi.GSharp.Compiler.Tasks.Toolchains;
using Kassyi.GSharp.Tests.Shared.Tasks;
using Microsoft.Build.Utilities;

namespace Kassyi.GSharp.Tests.Cpu.Core;

// Process-wide: the probes go through NativeLibrary.Load, share the OpenMP runtime, and one counts /proc/self/maps
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public sealed class NativeStackToolchainTests(ITestOutputHelper output)
{
    static NativeStackToolchainTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackThreadLimit_SmallVmaBudgetOverride_ReducesParallelismAndPreservesResults()
    {
        using var library = NativeStackProbeLibrary.BuildOnLinuxX64(
            "Tasks/NativeStack/StackVmaBudget.cpp", "stack_vma", "Linux VMA budget throttling applies on Linux only.");

        var probeAvailableVmas = (delegate* unmanaged[Cdecl]<nuint>)library.GetExport("ProbeAvailableVmas");
        var probeThreadLimit =
            (delegate* unmanaged[Cdecl]<ulong, long, nuint, int>)library.GetExport("ProbeThreadLimit");
        var probeMaxOmpThreads = (delegate* unmanaged[Cdecl]<int>)library.GetExport("ProbeMaxOmpThreads");
        var runMultiBlockWithBudget =
            (delegate* unmanaged[Cdecl]<long, uint, nuint, int*, int*, void>)
            library.GetExport("RunMultiBlockWithBudget");

        nuint availableVmas = probeAvailableVmas();
        Assert.True(availableVmas > 0);
        Assert.Equal(1, probeThreadLimit(2_000_000UL, 16L, 0));

        const int TotalBlocks = 16;
        const int ThreadsPerBlock = 4;
        var outputDefault = new int[TotalBlocks * ThreadsPerBlock];
        var outputLimited = new int[TotalBlocks * ThreadsPerBlock];
        int observedThreadsDefault = 0;
        int observedThreadsLimited = 0;

        fixed (int* pDefault = outputDefault)
        fixed (int* pLimited = outputLimited)
        {
            runMultiBlockWithBudget(TotalBlocks, ThreadsPerBlock, 0, pDefault, &observedThreadsDefault);
            runMultiBlockWithBudget(TotalBlocks, ThreadsPerBlock, 8, pLimited, &observedThreadsLimited);
        }

        int maxOmpThreads = probeMaxOmpThreads();
        output.WriteLine(
            $"availableVmas={availableVmas}, maxOmpThreads={maxOmpThreads}, " +
            $"observedThreadsDefault={observedThreadsDefault}, observedThreadsLimited={observedThreadsLimited}");

        Assert.Equal(outputDefault, outputLimited);
        Assert.Equal(1, observedThreadsLimited);
        if (maxOmpThreads >= 2)
        {
            Assert.True(observedThreadsLimited < observedThreadsDefault);
        }

        for (int b = 0; b < TotalBlocks; b++)
        {
            for (int t = 0; t < ThreadsPerBlock; t++)
            {
                int expected = (b + 1) * 1000 + ((t + 1) % ThreadsPerBlock) + 1;
                Assert.Equal(expected, outputLimited[b * ThreadsPerBlock + t]);
            }
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackBlock_LauncherNonDefaultFloatingPointControl_PropagatesToGpuThreadsAcrossBarrier()
    {
        using var library = NativeStackProbeLibrary.BuildOnLinuxX64(
            "Tasks/NativeStack/StackFpPropagation.cpp", "stack_fp",
            "x86-64 initial frame FP propagation test runs on Linux only.");

        var probeFpInheritance = (delegate* unmanaged[Cdecl]<uint*, ushort*, uint*, uint*, ushort*, ushort*, void>)
            library.GetExport("ProbeFpInheritance");

        uint expectedMxcsr = 0;
        ushort expectedFcw = 0;
        var beforeMxcsr = new uint[4];
        var afterMxcsr = new uint[4];
        var beforeFcw = new ushort[4];
        var afterFcw = new ushort[4];

        fixed (uint* pBeforeMxcsr = beforeMxcsr)
        fixed (uint* pAfterMxcsr = afterMxcsr)
        fixed (ushort* pBeforeFcw = beforeFcw)
        fixed (ushort* pAfterFcw = afterFcw)
        {
            probeFpInheritance(&expectedMxcsr, &expectedFcw, pBeforeMxcsr, pAfterMxcsr, pBeforeFcw, pAfterFcw);
        }

        output.WriteLine($"expectedMxcsr=0x{expectedMxcsr:X}, expectedFcw=0x{expectedFcw:X}");
        Assert.NotEqual(0x1F80u, expectedMxcsr);
        Assert.NotEqual((ushort)0x037F, expectedFcw);

        for (int t = 0; t < 4; t++)
        {
            Assert.Equal(expectedMxcsr, beforeMxcsr[t]);
            Assert.Equal(expectedMxcsr, afterMxcsr[t]);
            Assert.Equal(expectedFcw, beforeFcw[t]);
            Assert.Equal(expectedFcw, afterFcw[t]);
        }
    }

    // The caller's floating-point control at each launch: the default, round toward zero with flush to zero,
    // the default
    private static readonly (string Label, uint Mxcsr, ushort Fcw, uint SumBits, uint ProdBits)[] s_fpLaunches =
    [
        ("Launch1_Default", 0x1F80u, 0x037F, 0x3F800001u, 0x00022D84u),
        ("Launch2_RTZ", 0xFFC0u, 0x0F7F, 0x3F800000u, 0x00000000u),
        ("Launch3_Default", 0x1F80u, 0x037F, 0x3F800001u, 0x00022D84u)
    ];

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackBlock_ConsecutiveMultiThreadLaunchesWithChangedFp_InheritsCallerFpOnAllWorkers()
    {
        using var library = NativeStackProbeLibrary.BuildOnLinuxX64(
            "Tasks/NativeStack/StackFpMultiLaunch.cpp", "stack_fp_multi",
            "x86-64 multi-launch OpenMP FP inheritance test runs on Linux only.");

        var probeMaxOmpThreads = (delegate* unmanaged[Cdecl]<int>)library.GetExport("ProbeMaxOmpThreadsForFp");
        var runConsecutiveFpLaunches =
            (delegate* unmanaged[Cdecl]<
                long, uint, uint, ushort, uint*, uint*, ushort*, ushort*, uint*, uint*, int*, int*, void>)
            library.GetExport("RunConsecutiveFpLaunches");

        const int TotalBlocks = 64;
        const int ThreadsPerBlock = 4;
        const int TotalGpuThreads = TotalBlocks * ThreadsPerBlock;

        var beforeMxcsr = new uint[TotalGpuThreads];
        var afterMxcsr = new uint[TotalGpuThreads];
        var beforeFcw = new ushort[TotalGpuThreads];
        var afterFcw = new ushort[TotalGpuThreads];
        var sumBits = new uint[TotalGpuThreads];
        var prodBits = new uint[TotalGpuThreads];
        var ompTids = new int[TotalGpuThreads];
        int maxOmpThreads = probeMaxOmpThreads();

        fixed (uint* pBeforeMxcsr = beforeMxcsr)
        fixed (uint* pAfterMxcsr = afterMxcsr)
        fixed (ushort* pBeforeFcw = beforeFcw)
        fixed (ushort* pAfterFcw = afterFcw)
        fixed (uint* pSumBits = sumBits)
        fixed (uint* pProdBits = prodBits)
        fixed (int* pOmpTids = ompTids)
        {
            foreach (var (label, mxcsr, fcw, expectedSumBits, expectedProdBits) in s_fpLaunches)
            {
                int observed = 0;
                runConsecutiveFpLaunches(TotalBlocks, ThreadsPerBlock, mxcsr, fcw, pBeforeMxcsr, pAfterMxcsr,
                    pBeforeFcw, pAfterFcw, pSumBits, pProdBits, pOmpTids, &observed);
                AssertLaunchFpState(label, mxcsr, fcw, expectedSumBits, expectedProdBits, beforeMxcsr, afterMxcsr,
                    beforeFcw, afterFcw, sumBits, prodBits, ompTids, observed, maxOmpThreads);
            }
        }
    }

    private void AssertLaunchFpState(
        string label,
        uint expectedMxcsr,
        ushort expectedFcw,
        uint expectedSumBits,
        uint expectedProdBits,
        uint[] beforeMxcsr,
        uint[] afterMxcsr,
        ushort[] beforeFcw,
        ushort[] afterFcw,
        uint[] sumBits,
        uint[] prodBits,
        int[] ompTids,
        int observedOmpThreads,
        int maxOmpThreads)
    {
        const uint StickyFlagsMask = 0x3Fu;
        int nonZeroWorkerThreads = 0;
        for (int i = 0; i < beforeMxcsr.Length; i++)
        {
            if (ompTids[i] != 0)
            {
                nonZeroWorkerThreads++;
            }

            Assert.Equal(expectedMxcsr, beforeMxcsr[i]);
            Assert.Equal(expectedMxcsr, afterMxcsr[i] & ~StickyFlagsMask);
            Assert.Equal(expectedFcw, beforeFcw[i]);
            Assert.Equal(expectedFcw, afterFcw[i]);
            Assert.Equal(expectedSumBits, sumBits[i]);
            Assert.Equal(expectedProdBits, prodBits[i]);
        }

        output.WriteLine(
            $"{label}: maxOmpThreads={maxOmpThreads}, observedOmpThreads={observedOmpThreads}, " +
            $"nonZeroWorkerGpuThreads={nonZeroWorkerThreads}/{beforeMxcsr.Length}");
        if (maxOmpThreads >= 2)
        {
            Assert.True(
                observedOmpThreads >= 2,
                $"{label}: expected multi-threaded OpenMP launch, got {observedOmpThreads}.");
        }
    }

    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.SadPath)]
    public void StackThreads_WindowsAddressSanitizer_FailsWithPreprocessorError()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "MSVC ASan check runs on Windows only.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "Checked on x64.");

        var engine = new MockBuildEngine();
        var log = new TaskLoggingHelper(engine, nameof(NativeStackToolchainTests));
        var toolchain = new MsvcToolchain(ProcessRunner.Default);
        Skip.If(
            toolchain.PrepareEnvironment(["x64"], log) != ToolchainPreparationResult.Ready,
            "MSVC (vcvarsall.bat) is not available.");

        AssertAddressSanitizerRejected(toolchain, "x64", engine, log, "stack_asan_win.dll");
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void StackThreads_LinuxAddressSanitizer_FailsWithPreprocessorError()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "GCC/Clang ASan check runs on Linux only.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "Checked on x64.");

        var engine = new MockBuildEngine();
        var log = new TaskLoggingHelper(engine, nameof(NativeStackToolchainTests));
        var toolchain = new GccClangToolchain(ProcessRunner.Default);
        Skip.If(
            toolchain.PrepareEnvironment(["x64"], log) != ToolchainPreparationResult.Ready,
            "GCC/Clang toolchain is not available.");

        AssertAddressSanitizerRejected(toolchain, "x64", engine, log, "libstack_asan_linux.so");
    }

    private static void AssertAddressSanitizerRejected(
        INativeToolchain toolchain,
        string architecture,
        MockBuildEngine engine,
        TaskLoggingHelper log,
        string outputFileName)
    {
        var directory = NativeStackProbeLibrary.CreateTempDirectory("gsharp-stack-asan-");
        try
        {
            var sourcePath = Path.Combine(directory, "stack_asan.cpp");
            File.WriteAllText(sourcePath, GSharpPreludeResources.Cpp + GSharpPreludeResources.CppStackThreads);
            var libraryPath = Path.Combine(directory, outputFileName);

            var compiled = toolchain.TryCompileCppToSharedLibrary(
                sourcePath,
                libraryPath,
                architecture,
                log,
                sanitizers: NativeSanitizers.Address);

            Assert.False(compiled);
            Assert.Contains(
                engine.LoggedErrors,
                static message => message.Contains(
                    "GSharpNativeBarrierModel=Stack does not support AddressSanitizer yet",
                    StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // A thread that has a signal stack (each thread CoreCLR runs) keeps it, so that CoreCLR frees its own at the end of
    // the thread; a thread without one (an OpenMP worker) gets the 64 KiB one of the prelude
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_SignalStackOfTheThread_KeptWhenPresentAndAddedWhenMissing()
    {
        int[] outputs = [0, 0, 0];

        using (var library = NativeStackProbeLibrary.BuildForHostX64(
                   "Tasks/NativeStack/StackOverflowReuse.cpp", "stack_signal_stack", runsOnNativeStacks: true))
        {
            var probeSignalStack = (delegate* unmanaged[Cdecl]<int*, void>)library.GetExport("ProbeSignalStack");
            fixed (int* pOutputs = outputs)
            {
                probeSignalStack(pOutputs);
            }
        }

        // mutant: acquire installs its own signal stack on every thread: outputs[1] becomes 0
        int[] expected = OperatingSystem.IsLinux() ? [1, 1, 1] : [-1, -1, -1];
        Assert.Equal(expected, outputs);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_BlockAfterOverflow_ReusesStackOnLinuxAndReplacesFiberOnWindows()
    {
        int[] block1Outputs = [-1, -1];
        int[] block2Outputs = [-1, -1];
        int block1ErrorCode = 0;
        ulong block1CreatedDelta = 0;
        ulong block2CreatedDelta = 0;

        using (var library = NativeStackProbeLibrary.BuildForHostX64(
                   "Tasks/NativeStack/StackOverflowReuse.cpp", "stack_overflow_reuse", runsOnNativeStacks: true))
        {
            var probeOverflowReuse =
                (delegate* unmanaged[Cdecl]<int*, int*, int*, ulong*, ulong*, void>)
                library.GetExport("ProbeOverflowReuse");

            fixed (int* pBlock1 = block1Outputs)
            fixed (int* pBlock2 = block2Outputs)
            {
                probeOverflowReuse(pBlock1, pBlock2, &block1ErrorCode, &block1CreatedDelta, &block2CreatedDelta);
            }
        }

        Assert.Equal((int)Kassyi.GSharp.Runtime.Aot.GSharpErrorCode.InsufficientExecutionStack, block1ErrorCode);
        Assert.Equal([-1, 101], block1Outputs);
        Assert.Equal([200, 201], block2Outputs);
        Assert.Equal(2UL, block1CreatedDelta);
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(0UL, block2CreatedDelta);
        }
        else
        {
            Assert.Equal(1UL, block2CreatedDelta);
        }

        // NativeLibrary.Free has already run on the probe .so; a managed SIGSEGV on a fresh thread must still reach CoreCLR.
        Exception? otherThreadFailure = null;
        var otherThread = new Thread(() =>
        {
            try
            {
                Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));
            }
            catch (Exception ex)
            {
                otherThreadFailure = ex;
            }
        });
        otherThread.Start();
        otherThread.Join();
        Assert.Null(otherThreadFailure);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_MultipleLibrariesWithoutGnuUnique_HandlesOverflowAndForwardsAcrossLibraries()
    {
        using (var firstNoUnique = NativeStackProbeLibrary.BuildOnLinuxX64WithoutGnuUnique(
                   "Tasks/NativeStack/StackOverflowReuse.cpp", "stack_overflow_nq1",
                   "Linux multi-DSO without STB_GNU_UNIQUE check runs on Linux only."))
        using (var secondNoUnique = NativeStackProbeLibrary.BuildOnLinuxX64WithoutGnuUnique(
                   "Tasks/NativeStack/StackOverflowReuse.cpp", "stack_overflow_nq2",
                   "Linux multi-DSO without STB_GNU_UNIQUE check runs on Linux only."))
        using (var defaultUnique = NativeStackProbeLibrary.BuildOnLinuxX64(
                   "Tasks/NativeStack/StackOverflowReuse.cpp", "stack_overflow_def",
                   "Linux multi-DSO without STB_GNU_UNIQUE check runs on Linux only."))
        {
            AssertProbeOverflowReuse(firstNoUnique);
            AssertProbeOverflowReuse(secondNoUnique);
            AssertProbeOverflowReuse(firstNoUnique);
            AssertProbeOverflowReuse(secondNoUnique);
            AssertProbeOverflowReuse(defaultUnique);
            AssertProbeOverflowReuse(firstNoUnique);
            AssertProbeOverflowReuse(defaultUnique);

            Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));

            Exception? workerFailure = null;
            var worker = new Thread(() =>
            {
                try
                {
                    AssertProbeOverflowReuse(secondNoUnique);
                    AssertProbeOverflowReuse(firstNoUnique);
                    AssertProbeOverflowReuse(secondNoUnique);
                    Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));
                }
                catch (Exception ex)
                {
                    workerFailure = ex;
                }
            });
            worker.Start();
            worker.Join();
            Assert.Null(workerFailure);
        }

        Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));

        Exception? postUnloadFailure = null;
        var postUnloadThread = new Thread(() =>
        {
            try
            {
                Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));
            }
            catch (Exception ex)
            {
                postUnloadFailure = ex;
            }
        });
        postUnloadThread.Start();
        postUnloadThread.Join();
        Assert.Null(postUnloadFailure);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackPool_PostThreadLocalDestructorOverflow_ReportsInsufficientExecutionStack()
    {
        using var library = NativeStackProbeLibrary.BuildOnLinuxX64WithoutGnuUnique(
            "Tasks/NativeStack/StackOverflowReuse.cpp",
            "stack_overflow_post_dtor",
            "Linux post-TLS-destructor stack overflow check runs on Linux only.");

        var engine = new MockBuildEngine();
        var log = new TaskLoggingHelper(engine, nameof(NativeStackToolchainTests));
        var toolchain = new GccClangToolchain(ProcessRunner.Default);
        Skip.If(
            toolchain.PrepareEnvironment(["x64"], log) != ToolchainPreparationResult.Ready,
            "GCC/Clang toolchain is not available.");

        var directory = NativeStackProbeLibrary.CreateTempDirectory("gsharp-stack-post-dtor-host-");
        try
        {
            var hostSourcePath = Path.Combine(directory, "host.cpp");
            var hostBinaryPath = Path.Combine(directory, "host");
            File.WriteAllText(
                hostSourcePath,
                """
                #include <cstdio>
                #include <dlfcn.h>
                #include <thread>

                using ProbeOverflowReuseFn = void (*)(int*, int*, int*, unsigned long*, unsigned long*);
                static ProbeOverflowReuseFn g_probe = nullptr;
                static int g_dtor_ok = 0;

                struct HostEarlyTls {
                    bool touched = false;
                    void touch() { touched = true; }
                    ~HostEarlyTls() {
                        if (!touched || g_probe == nullptr) {
                            return;
                        }
                        int b1[2] = {-1, -1};
                        int b2[2] = {-1, -1};
                        int err = 0;
                        unsigned long createdDelta1 = 0;
                        unsigned long createdDelta2 = 0;
                        g_probe(b1, b2, &err, &createdDelta1, &createdDelta2);
                        if (err == 13 && b1[0] == -1 && b1[1] == 101 &&
                            b2[0] == 200 && b2[1] == 201 && createdDelta1 == 2 && createdDelta2 == 0) {
                            g_dtor_ok = 1;
                            std::printf("PASS:err=%d\n", err);
                        } else {
                            std::printf("FAIL:err=%d\n", err);
                        }
                    }
                };

                static thread_local HostEarlyTls g_early;

                int main(int argc, char** argv) {
                    if (argc < 2) {
                        return 2;
                    }
                    void* handle = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
                    if (handle == nullptr) {
                        return 3;
                    }
                    g_probe = reinterpret_cast<ProbeOverflowReuseFn>(dlsym(handle, "ProbeOverflowReuse"));
                    if (g_probe == nullptr) {
                        return 4;
                    }
                    int firstOk = 0;
                    std::thread worker([&]() {
                        g_early.touch();
                        int b1[2] = {-1, -1};
                        int b2[2] = {-1, -1};
                        int err = 0;
                        unsigned long createdDelta1 = 0;
                        unsigned long createdDelta2 = 0;
                        g_probe(b1, b2, &err, &createdDelta1, &createdDelta2);
                        firstOk = (err == 13 && b1[0] == -1 && b1[1] == 101 &&
                                   b2[0] == 200 && b2[1] == 201 && createdDelta1 == 2 && createdDelta2 == 0) ? 1 : 0;
                    });
                    worker.join();
                    return (firstOk == 1 && g_dtor_ok == 1) ? 0 : 1;
                }
                """);

            var identity = toolchain.GetCompilerIdentity("x64");
            var compiler = string.IsNullOrWhiteSpace(identity.Path) ? "g++" : identity.Path;
            var compileResult = ProcessRunner.Default.Run(
                new System.Diagnostics.ProcessStartInfo
                {
                    FileName = compiler,
                    Arguments = $"-O2 -std=c++17 -pthread \"{hostSourcePath}\" -ldl -o \"{hostBinaryPath}\""
                });
            Assert.True(
                compileResult.ExitCode == 0,
                $"Failed to compile C++ host probe: {compileResult.StandardError}");

            var runResult = ProcessRunner.Default.Run(
                new System.Diagnostics.ProcessStartInfo
                {
                    FileName = hostBinaryPath,
                    Arguments = $"\"{library.LibraryPath}\""
                });
            Assert.True(
                runResult.ExitCode == 0,
                $"Host probe failed (exit {runResult.ExitCode}): {runResult.StandardOutput} {runResult.StandardError}");
            Assert.Contains("PASS:err=13", runResult.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void StackPool_RepeatedLaunchesOnOneThread_ReuseTheKeptStacks()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackKeep.cpp", "stack_keep_reuse");
        var reset = (delegate* unmanaged[Cdecl]<void>)library.GetExport("ProbeKeepReset");
        var launch = (delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)library.GetExport("ProbeKeepLaunch");

        ulong created1 = 0, kept1 = 0, created2 = 0, kept2 = 0;
        reset();
        launch(8, &created1, &kept1);
        launch(8, &created2, &kept2);
        reset();

        // mutant: __gsharp_stack_trim_kept sets want to 0: created2 becomes 8
        Assert.Equal([8UL, 8UL, 0UL, 8UL], [created1, kept1, created2, kept2]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_BlockLargerThanTheCap_KeepsOnly256Stacks()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackKeep.cpp", "stack_keep_cap");
        var reset = (delegate* unmanaged[Cdecl]<void>)library.GetExport("ProbeKeepReset");
        var launch = (delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)library.GetExport("ProbeKeepLaunch");

        ulong created1 = 0, kept1 = 0, created2 = 0, kept2 = 0;
        reset();
        launch(300, &created1, &kept1);
        launch(300, &created2, &kept2);
        reset();

        // mutant: perThread is not applied (want = usable): kept 300 and created2 0
        Assert.Equal([300UL, 256UL, 44UL, 256UL], [created1, kept1, created2, kept2]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_StackOfAnotherSize_IsNeitherReusedNorKept()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackKeep.cpp", "stack_keep_size");
        var otherSize = (delegate* unmanaged[Cdecl]<ulong*, ulong*, ulong*, void>)library.GetExport("ProbeKeepOtherSize");

        ulong createdInPool = 0, keptAfter = 0, createdNext = 0;
        otherSize(&createdInPool, &keptAfter, &createdNext);

        // mutants: acquire takes any size: createdInPool 1; trim keeps any size: keptAfter 2
        Assert.Equal([2UL, 1UL, 1UL], [createdInPool, keptAfter, createdNext]);
    }

    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_FiberThatCommittedMoreThan64KiB_IsNotKept()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The commit of a fiber stack is read on Windows x64 only.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "The commit of a fiber stack is read on Windows x64 only.");
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackKeep.cpp", "stack_keep_deep");
        var deep = (delegate* unmanaged[Cdecl]<ulong*, void>)library.GetExport("ProbeKeepDeepFiber");

        ulong kept = 0;
        deep(&kept);

        // mutants: trim does not compare committed, or fiber_main does not record it: kept 4
        Assert.Equal(3UL, kept);
    }

    // A thread that ran before the library was loaded frees its stacks when it ends: MSVC registers the destructor of a
    // thread_local that is a constant initializer only for threads that start after the load
    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_ThreadThatRanBeforeTheLibraryLoaded_FreesItsStacksWhenItEnds()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "MSVC registers the destructors of thread_local objects at the load of the library on Windows only.");
        using var early = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        var results = new ulong[3];
        Exception? failure = null;
        nint launchAddress = 0;
        nint totalAddress = 0;
        var thread = new Thread(() =>
        {
            early.Set();
            proceed.Wait();
            if (launchAddress == 0 || totalAddress == 0)
            {
                // the library was not built (skipped or failed): nothing to run
                return;
            }

            try
            {
                ulong created = 0, kept = 0;
                ((delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)launchAddress)(8, &created, &kept);
                results[0] = kept;
                results[1] = ((delegate* unmanaged[Cdecl]<ulong>)totalAddress)();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.Start();
        early.Wait();

        try
        {
            using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackKeep.cpp", "stack_keep_early");
            var launch = library.GetExport("ProbeKeepLaunch");
            var total = library.GetExport("__gsharp_stack_get_kept_total");
            ulong before = ((delegate* unmanaged[Cdecl]<ulong>)total)();
            launchAddress = launch;
            totalAddress = total;
            proceed.Set();
            thread.Join();
            ulong after = ((delegate* unmanaged[Cdecl]<ulong>)total)();
            Assert.Null(failure);

            // mutant: the constructor of __gsharp_stack_kept_release is = default: the total does not return
            Assert.Equal([8UL, before + 8UL, before], [results[0], results[1], after]);
        }
        finally
        {
            // a skipped or failed build must not leave the thread waiting: it would keep the test host alive
            proceed.Set();
            thread.Join();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void BlockFrames_ResetToFewerAndMoreFrames_ValueInitializesEachFrame()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/BlockFrames.cpp", "block_frames");
        var reset = (delegate* unmanaged[Cdecl]<int>)library.GetExport("ProbeBlockFramesReset");

        // mutant: reset constructs with ::new (...) TContext; (default initialization): 3 or 4
        Assert.Equal(0, reset());
    }

    // The fibers of the threads that were started and not finished when a block aborted must be destroyed, not kept:
    // a kept one would resume the old kernel body in a later launch
    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_LaunchAfterABlockAbortedAfterBarriers_DoesNotResumeUnfinishedFibers()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Unfinished fibers are told apart from finished ones on Windows only.");
        using var library = NativeStackProbeLibrary.BuildForHostX64("Tasks/NativeStack/StackAbort.cpp", "stack_abort");
        var launch = (delegate* unmanaged[Cdecl]<int, int, uint, uint, int, int, int*, ulong*, int*, int>)
            library.GetExport("ProbeAbortLaunch");

        const uint Blocks = 64;
        const uint ThreadsPerBlock = 64;
        const int AbortBlock = 5;
        var out0 = new int[Blocks * ThreadsPerBlock];
        var wrongRounds = new List<string>();
        for (int round = 0; round < 6; round++)
        {
            int mode = round is 1 or 3 ? 1 : 0;
            int salt = 1000 * (round + 1);
            Array.Fill(out0, -1);
            ulong created = 0;
            int ends = 0;
            int aborted;
            fixed (int* pOut = out0)
            {
                aborted = launch(mode, 8, Blocks, ThreadsPerBlock, salt, AbortBlock, pOut, &created, &ends);
            }

            int wrong = 0;
            for (uint gid = 0; gid < Blocks * ThreadsPerBlock; gid++)
            {
                if (mode == 1 && gid / ThreadsPerBlock == AbortBlock)
                {
                    continue;
                }

                if (out0[gid] != 64 * ((int)gid * 7 + salt) + 2016 + salt)
                {
                    wrong++;
                }
            }

            int expectedEnds = (int)(Blocks * ThreadsPerBlock) - (mode == 1 ? (int)ThreadsPerBlock : 0);
            if (ends != expectedEnds || aborted != mode)
            {
                wrong++;
            }

            output.WriteLine($"round={round} mode={mode} aborted={aborted} created={created} wrong={wrong} ends={ends}/{expectedEnds}");
            if (wrong != 0)
            {
                wrongRounds.Add($"round {round}: wrong={wrong} ends={ends}/{expectedEnds} aborted={aborted}");
            }
        }

        // mutant: ~__gsharp_stack_block_of keeps every fiber that did not overflow (if (!thread.overflowed) {): the launch
        // after the abort ends more bodies than it has threads
        Assert.Empty(wrongRounds);
    }

    private static unsafe void AssertProbeOverflowReuse(NativeStackProbeLibrary library)
    {
        int[] block1Outputs = [-1, -1];
        int[] block2Outputs = [-1, -1];
        int block1ErrorCode = 0;
        ulong block1CreatedDelta = 0;
        ulong block2CreatedDelta = 0;

        var probeOverflowReuse =
            (delegate* unmanaged[Cdecl]<int*, int*, int*, ulong*, ulong*, void>)
            library.GetExport("ProbeOverflowReuse");

        fixed (int* pBlock1 = block1Outputs)
        fixed (int* pBlock2 = block2Outputs)
        {
            probeOverflowReuse(pBlock1, pBlock2, &block1ErrorCode, &block1CreatedDelta, &block2CreatedDelta);
        }

        Assert.Equal((int)Kassyi.GSharp.Runtime.Aot.GSharpErrorCode.InsufficientExecutionStack, block1ErrorCode);
        Assert.Equal([-1, 101], block1Outputs);
        Assert.Equal([200, 201], block2Outputs);
        Assert.Equal(2UL, block1CreatedDelta);
        Assert.Equal(0UL, block2CreatedDelta);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DereferenceNullValues(int[] values) => values.Length;

    private struct NullArrayHolder
    {
        public int[] Values;
    }
}
