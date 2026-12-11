using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

/// <summary>
/// Kernels that read <see cref="Warp.ActiveMask()"/> in a loop written inside a local function or a lambda: the loop is
/// separated by iteration there as it is in the body of a kernel.
/// </summary>
[SkipSnapshotConsistency("CUDA-only: the CPU paths do not split a nested callable at Warp.ActiveMask(), see the test class")]
public static partial class WarpActiveMaskNestedCallableCudaKernels
{
    // The goto loop through a constant-trip-count for loop of GotoLoopThroughConstantForLoopDifferentIterationsKernel,
    // written in a local function. Slots: 0,1 header per pass p; 2..5 per-iteration body; 6 after; 7 p
    [GpuKernel]
    public static void LoopInsideLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run()
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        }

        Run();
    }

    // The same loop in a lambda
    [GpuKernel]
    public static void LoopInsideLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Action run = () =>
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        };
        run();
    }

    // A for loop with a thread-dependent break in a local function. Slots: 0..3 the read at the top of iteration i
    // (the lanes with (t & 3) >= i); 4 the read before the break (the lanes that break in the same iteration)
    [GpuKernel]
    public static void BreakLoopInLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run()
        {
            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[t + 128] = Warp.ActiveMask();
                    break;
                }
            }
        }

        Run();
    }

    // The same in a lambda
    [GpuKernel]
    public static void BreakLoopInLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Action run = () =>
        {
            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[t + 128] = Warp.ActiveMask();
                    break;
                }
            }
        };
        run();
    }

    // A local function with a loop of its own, called in a loop of the kernel that the lanes leave after different
    // numbers of iterations. Each call counts its own iterations. Slots: 4 * r + j for the call of round r
    // (r = 0 for every lane, r = 1 for the odd lanes) and the iteration j (the lanes with (t & 3) >= j)
    [GpuKernel]
    public static void LocalFunctionCalledInTwoRoundsKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run(int round)
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 32 * (4 * round + j)] = Warp.ActiveMask();
                j++;
            }
        }

        for (int r = 0; r < 1 + (t & 1); r++)
        {
            Run(r);
        }
    }

    // The loop variable is stepped by a lambda in the body, so it does not count the iterations of the loop: an even
    // lane runs 3 iterations (i = 0, 2, 4), an odd lane 6. Slots: the iteration n (every odd lane, and every even lane
    // while n < 3)
    [GpuKernel]
    public static void LoopVariableSteppedByLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int n = 0;
        for (int i = 0; i < 6; i++)
        {
            result[t + 32 * n] = Warp.ActiveMask();
            n++;
            if ((t & 1) == 0)
            {
                Action step = () => i++;
                step();
            }
        }
    }

    // The same loop in a local function, which steps the variable in a lambda of its own
    [GpuKernel]
    public static void LoopVariableSteppedByLambdaInLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run()
        {
            int n = 0;
            for (int i = 0; i < 6; i++)
            {
                result[t + 32 * n] = Warp.ActiveMask();
                n++;
                if ((t & 1) == 0)
                {
                    Action step = () => i++;
                    step();
                }
            }
        }

        Run();
    }

    // The loop of a lambda that an expression-bodied device function invokes. Slot 0: the lanes with
    // (u & 3) >= (t & 3), the lanes that run the last iteration of the lane
    [GpuDeviceFunction]
    public static uint LastMaskOfLoop(int t) => ((Func<uint>)(() =>
    {
        uint last = 0;
        for (int i = 0; i <= (t & 3); i++)
        {
            last = Warp.ActiveMask();
        }

        return last;
    }))();

    [GpuKernel]
    public static void LoopInLambdaOfExpressionBodiedFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        result[t] = LastMaskOfLoop(t);
    }

    // The unscoped overload in a loop whose trip count depends on the lane: slot s of lane t holds the read of iteration s,
    // for the lanes with (t & 3) >= s
    [GpuKernel]
    public static void AnyIterationInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i <= (t & 3); i++)
        {
            result[t + 32 * i] = Warp.ActiveMask(ActiveMaskScope.AnyIteration);
        }
    }

    // A device function that reads the mask in a loop of the body of Gpu.SyncGrid. Slots: 0..3 the read in iteration i
    // (the lanes with (t & 3) >= i), before the break
    [GpuDeviceFunction]
    public static void BreakLoopInSyncGridBody(uint[] result, int t)
    {
        Gpu.SyncGrid(() =>
        {
            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    break;
                }
            }
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void BreakLoopInSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        BreakLoopInSyncGridBody(result, t);
    }

    // The goto loop of LoopInsideLambdaKernel in the body of Gpu.GridStrideLoop: the 32 iterations run one per lane
    [GpuKernel]
    public static void GotoLoopInGridStrideBodyKernel(uint[] result)
    {
        Gpu.GridStrideLoop(32, g =>
        {
            int t = g;
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        });
    }

    // The same in the body of Gpu.ForUnroll, which the compiler emits once for its one value
    [GpuKernel]
    public static void GotoLoopInForUnrollBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 1, k =>
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)(p + k);
        });
    }

    // A device function with a Gpu.SyncGrid body nested in another: the lanes leave the loop of the inner body at
    // different iterations. Slots: 0..3 the read in iteration i (the lanes with (t & 3) >= i), 4 the read of the outer body
    [GpuDeviceFunction]
    public static void BreakLoopInNestedSyncGridBody(uint[] result, int t)
    {
        Gpu.SyncGrid(() =>
        {
            result[t + 128] = Warp.ActiveMask();
            Gpu.SyncGrid(() =>
            {
                for (int i = 0; i < 4; i++)
                {
                    result[t + 32 * i] = Warp.ActiveMask();
                    if (i == (t & 3))
                    {
                        break;
                    }
                }
            });
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void BreakLoopInNestedSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        BreakLoopInNestedSyncGridBody(result, t);
    }

    // The lanes return from the body of Gpu.SyncGrid in the loop at different iterations, so the body is emitted as a
    // rewritten copy. Slots: 0..3 the read in iteration i, by the lanes with (t & 3) >= i
    [GpuKernel(Cooperative = true)]
    public static void ReturnInLoopInSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            for (int i = 0; i < 4; i++)
            {
                if ((t & 3) < i)
                {
                    return;
                }

                result[t + 32 * i] = Warp.ActiveMask();
            }
        });
    }
}
