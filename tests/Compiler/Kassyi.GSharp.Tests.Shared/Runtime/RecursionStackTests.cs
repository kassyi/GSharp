using Kassyi.GSharp.Tests.Shared.Differential;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// A device function that calls itself fails with <see cref="InsufficientExecutionStackException"/> where C# would
/// overflow the stack: the thread that runs out of stack stops, the other threads of the launch finish, and the
/// process lives. CUDA is not tested at depth: its thread stack is a few hundred bytes by default, and running it out
/// raises a real GPU fault (CudaErrorIllegalAddress) that stays until the process ends. CUDA runs the shallow cases only.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
public partial class RecursionStackTests
{
    private const int Untouched = -7;
    private const int Warp = 32;

    // Far past any thread stack of the CPU paths (each level takes at least a few bytes)
    private const int Endless = 100_000_000;

    // Shallow enough for the default thread stack of CUDA
    private const int Shallow = 8;

    // Deep, but it fits the stack of a CPU path
    private const int Deep = 1_000;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Recursion_ShallowDepth_ReturnsValueOnEveryPath()
    {
        RequireDevice();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                depths[3] = 0;
                int[] result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchDeepKernel(depths, result, blockDimX: Warp);
                Assert.Equal(depths, result);

                result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchLocalFunctionKernel(depths, result, blockDimX: Warp);
                Assert.Equal(depths.Select(static d => d * 2), result);

                result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchStructMemberKernel(depths, result, blockDimX: Warp);
                Assert.Equal(depths.Select(static d => d * 3), result);

                // Even(n) is 1 for an even n and 0 for an odd one
                result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchMutualKernel(depths, result, blockDimX: Warp);
                Assert.Equal(depths.Select(static d => 1 - (d % 2)), result);
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Recursion_ShallowDepthWithUsing_DisposesEveryLevel()
    {
        RequireDevice();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                int[] counts = Fill(Warp, 0);
                int[] result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchGuardedKernel(depths, counts, result, blockDimX: Warp);
                Assert.Equal(depths, result);
                Assert.Equal(Fill(Warp, Shallow + 1), counts);
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Recursion_DeepButFitsStack_ReturnsValueOnCpuPaths()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Deep);
                int[] result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchDeepKernel(depths, result, blockDimX: Warp);
                Assert.Equal(depths, result);
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Recursion_EndlessDepth_ThrowsInsufficientExecutionStackAndOtherThreadsFinish()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                depths[0] = Endless;
                int[] result = Fill(Warp, Untouched);

                Assert.Throws<InsufficientExecutionStackException>(() =>
                    RecursionStackKernels.LaunchDeepKernel(depths, result, blockDimX: Warp));

                Assert.Equal(Untouched, result[0]);
                for (int i = 1; i < Warp; i++)
                {
                    Assert.Equal(Shallow, result[i]);
                }

                // The process and the next launch are fine
                result = Fill(Warp, Untouched);
                RecursionStackKernels.LaunchDeepKernel(Fill(Warp, Shallow), result, blockDimX: Warp);
                Assert.Equal(Fill(Warp, Shallow), result);
            });
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Deep")]
    [InlineData("Mutual")]
    [InlineData("LocalFunction")]
    [InlineData("StructMember")]
    [InlineData("PrimaryConstructor")]
    public void Recursion_EveryFormOfCycle_ThrowsInsufficientExecutionStack(string form)
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            // A cycle of struct members alone has no check on the managed path: it runs the struct as the user wrote it,
            // and .NET ends the process with StackOverflowException
            if (form is "StructMember" or "PrimaryConstructor" && path.Path == DiffPath.Managed)
            {
                continue;
            }

            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, 4);
                depths[5] = Endless;
                int[] result = Fill(Warp, Untouched);
                Assert.Throws<InsufficientExecutionStackException>(() => Launch(form, depths, result));
                Assert.Equal(Untouched, result[5]);
                Assert.NotEqual(Untouched, result[4]);
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Recursion_AnyDepth_ReturnsValueOrThrowsInsufficientExecutionStack()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                // Somewhere between these depths the stack of the thread ends: a depth gives the exact value or the
                // exception, never a wrong value and never a crash
                for (int depth = 1_000; depth <= 4_000_000; depth *= 2)
                {
                    int[] depths = [depth];
                    int[] result = Fill(1, Untouched);
                    try
                    {
                        RecursionStackKernels.LaunchDeepKernel(depths, result, blockDimX: 1);
                        Assert.Equal(depth, result[0]);
                    }
                    catch (InsufficientExecutionStackException)
                    {
                        Assert.Equal(Untouched, result[0]);
                    }
                }
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Recursion_AfterBlockBarrier_ThrowsInsufficientExecutionStackAndOtherThreadsFinish()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                depths[2] = Endless;
                int[] result = Fill(Warp, Untouched);
                Assert.Throws<InsufficientExecutionStackException>(() =>
                    RecursionStackKernels.LaunchAfterBarrierKernel(depths, result, blockDimX: Warp));
                for (int i = 0; i < Warp; i++)
                {
                    Assert.Equal(i == 2 ? Untouched : Shallow + 1, result[i]);
                }
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Recursion_EndlessDepthWithUsing_DisposesEveryEnteredLevel()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                depths[0] = Endless;
                int[] counts = Fill(Warp, 0);
                int[] result = Fill(Warp, Untouched);

                Assert.Throws<InsufficientExecutionStackException>(() =>
                    RecursionStackKernels.LaunchGuardedKernel(depths, counts, result, blockDimX: Warp));

                // Every level that entered its using disposed it while the exception unwound: many levels, and the
                // unwinding itself did not run out of stack
                Assert.InRange(counts[0], 100, Endless - 1);
                Assert.Equal(Untouched, result[0]);
                for (int i = 1; i < Warp; i++)
                {
                    Assert.Equal(Shallow + 1, counts[i]);
                    Assert.Equal(Shallow, result[i]);
                }
            });
        }
    }

    // A local function with a using, in a kernel that has no barrier and in one that has: the copy that the stack build
    // runs keeps the exception and disposes at the depth of its own level
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Recursion_EndlessDepthWithUsingInLocalFunction_DisposesEveryEnteredLevel(bool afterBarrier)
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            path.Run(() =>
            {
                int[] depths = Fill(Warp, Shallow);
                depths[0] = Endless;
                int[] counts = Fill(Warp, 0);
                int[] result = Fill(Warp, Untouched);

                Assert.Throws<InsufficientExecutionStackException>(() =>
                {
                    if (afterBarrier)
                    {
                        RecursionStackKernels.LaunchLocalFunctionUsingAfterBarrierKernel(depths, counts, result,
                            blockDimX: Warp);
                    }
                    else
                    {
                        RecursionStackKernels.LaunchLocalFunctionUsingKernel(depths, counts, result, blockDimX: Warp);
                    }
                });

                Assert.InRange(counts[0], 100, Endless - 1);
                Assert.Equal(Untouched, result[0]);
                for (int i = 1; i < Warp; i++)
                {
                    Assert.Equal(Shallow + 1, counts[i]);
                    Assert.Equal(afterBarrier ? Shallow + 1 : Shallow, result[i]);
                }
            });
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Recursion_LargeFrameFromEveryStartOffset_ThrowsInsufficientExecutionStackWithoutCrash()
    {
        SkipOnCuda();
        foreach (var path in DiffPaths.Available)
        {
            // The managed path keeps the array on the heap, and its frames are small
            if (path.Path == DiffPath.Managed)
            {
                continue;
            }

            path.Preflight?.Invoke();
            path.Run(() =>
            {
                // Each level of Wide takes about 32 KiB, half the 64 KiB margin above the low end of the stack. The
                // check must compare the low end of that frame, not its top, with the floor: from the top, a frame
                // whose top lies just above the floor passes, the next call fails with almost no stack left below its
                // frame, and raising the failure runs past the end of the stack. The pad moves the first frame by 1 KiB
                // steps over one frame size, so one of them lands there
                for (int pad = 0; pad <= 32; pad++)
                {
                    int[] result = Fill(1, Untouched);
                    Assert.Throws<InsufficientExecutionStackException>(() =>
                        RecursionStackKernels.LaunchWideKernel([pad], [Endless], result, blockDimX: 1));
                    Assert.Equal(Untouched, result[0]);
                }

                int[] shallow = Fill(1, Untouched);
                RecursionStackKernels.LaunchWideKernel([3], [Shallow], shallow, blockDimX: 1);
                Assert.Equal(Shallow + 1, shallow[0]);
            });
        }
    }

    private static void Launch(string form, int[] depths, int[] result)
    {
        switch (form)
        {
            case "Deep":
                RecursionStackKernels.LaunchDeepKernel(depths, result, blockDimX: Warp);
                break;
            case "Mutual":
                RecursionStackKernels.LaunchMutualKernel(depths, result, blockDimX: Warp);
                break;
            case "LocalFunction":
                RecursionStackKernels.LaunchLocalFunctionKernel(depths, result, blockDimX: Warp);
                break;
            case "PrimaryConstructor":
                RecursionStackKernels.LaunchPrimaryConstructorKernel(depths, result, blockDimX: Warp);
                break;
            default:
                RecursionStackKernels.LaunchStructMemberKernel(depths, result, blockDimX: Warp);
                break;
        }
    }

    // On CUDA the tests need the driver; the CPU paths need nothing
    private static void RequireDevice()
    {
        if (AssemblyDialect.Current.IsCuda)
        {
            CudaCapability.EnsureGpuAvailable();
        }
    }

    private static void SkipOnCuda() =>
        Skip.If(AssemblyDialect.Current.IsCuda, "Running a CUDA thread out of stack raises a real GPU fault.");

    private static int[] Fill(int length, int value)
    {
        var values = new int[length];
        Array.Fill(values, value);
        return values;
    }
}
