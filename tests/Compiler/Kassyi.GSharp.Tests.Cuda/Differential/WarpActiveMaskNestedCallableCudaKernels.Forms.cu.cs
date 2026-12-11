using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

/// <summary>A struct local whose field is the bound of a loop in a lambda.</summary>
public struct ActiveMaskLoopBound
{
    public int N;
}

// More forms of a loop written in a callable (a local function, a lambda) or in the body of a macro, each run on CUDA by
// WarpActiveMaskNestedCallableCudaTests
public static partial class WarpActiveMaskNestedCallableCudaKernels
{
    // The statement of the outer Gpu.SyncGrid body that holds a return is emitted as a rewritten copy, and the Gpu.SyncGrid
    // body inside the copy, which holds a return of its own, is copied again. Slots: 0..3 the read in iteration j, by the
    // lanes with (t & 3) >= j
    [GpuKernel(Cooperative = true)]
    public static void ReturnInLoopInCopiedNestedSyncGridBodyKernel(uint[] result, int n)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (n > 0)
            {
                Gpu.SyncGrid(() =>
                {
                    for (int j = 0; j < 4; j++)
                    {
                        if ((t & 3) < j)
                        {
                            return;
                        }

                        result[t + 32 * j] = Warp.ActiveMask();
                    }
                });
                return;
            }
        });
    }

    // The goto loop of LoopInsideLocalFunctionKernel, written in a local function of a device function
    [GpuDeviceFunction]
    public static void RunGotoLoopInLocalFunction(uint[] result, int t)
    {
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

    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionOfDeviceFunctionKernel(uint[] result) =>
        RunGotoLoopInLocalFunction(result, ThreadIndex.X);

    // The loop with a thread-dependent break and a read after it, in a local function. Slots: 0..3 per iteration, 4 the
    // break block, 5 after
    [GpuKernel]
    public static void BreakBlockInConstantLoopInLocalFunctionKernel(uint[] result)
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

            result[t + 160] = Warp.ActiveMask();
        }

        Run();
    }

    // The same, in a lambda
    [GpuKernel]
    public static void BreakBlockInConstantLoopInLambdaKernel(uint[] result)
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

            result[t + 160] = Warp.ActiveMask();
        };
        run();
    }

    // The same, in a local function of a local function
    [GpuKernel]
    public static void BreakBlockInConstantLoopInNestedLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Outer()
        {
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

                result[t + 160] = Warp.ActiveMask();
            }

            Run();
        }

        Outer();
    }

    // The same, in two local functions that call each other: every lane reaches the loop through the same number of calls
    [GpuKernel]
    public static void BreakBlockInConstantLoopInMutuallyRecursiveLocalFunctionsKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run(int depth)
        {
            if (depth > 0)
            {
                Again(depth - 1);
                return;
            }

            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[t + 128] = Warp.ActiveMask();
                    break;
                }
            }

            result[t + 160] = Warp.ActiveMask();
        }

        void Again(int depth) => Run(depth);

        Run(2);
    }

    // The loop written out in each branch of a split by lane parity, in the kernel body: the two groups of lanes never run
    // it together, which is what the mutually recursive local functions do by their call depth. The oracle for them
    [GpuKernel]
    public static void BreakBlockInConstantLoopInParityBranchesKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        if ((t & 1) == 0)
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

            result[t + 160] = Warp.ActiveMask();
        }
        else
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

            result[t + 160] = Warp.ActiveMask();
        }
    }

    // The loop in a static local function
    [GpuKernel]
    public static void BreakBlockInConstantLoopInStaticLocalFunctionKernel(uint[] result)
    {
        Run(result, ThreadIndex.X);

        static void Run(uint[] r, int t)
        {
            for (int i = 0; i < 4; i++)
            {
                r[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    r[t + 128] = Warp.ActiveMask();
                    break;
                }
            }

            r[t + 160] = Warp.ActiveMask();
        }
    }

    // The same loop in the block-bodied lambda of a StackLinq query over one element per lane
    [GpuKernel]
    public static void BreakBlockInConstantLoopInStackLinqLambdaKernel(uint[] result, int[] input)
    {
        int t = ThreadIndex.X;
        var slice = input.AsSpan().Slice(t, 1);
        int sum = slice.AsStackEnumerable()
            .Select(x =>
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

                result[t + 160] = Warp.ActiveMask();
                return x;
            })
            .Sum();
        result[t + 192] = (uint)sum;
    }

    // A local function with a loop of its own, called inside the goto loop of the kernel. The loop of the local function
    // keys its own iterations
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsLoopInLocalFunctionCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        uint Last()
        {
            uint mask = 0;
            for (int i = 0; i < 1 + (t & 1); i++)
            {
                mask = Warp.ActiveMask();
            }

            return mask;
        }

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = Last();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = Last();
        }

        result[t + 192] = Last();
        result[t + 224] = (uint)p;
    }

    // The same, with a lambda
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsLoopInLambdaCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> last = () =>
        {
            uint mask = 0;
            for (int i = 0; i < 1 + (t & 1); i++)
            {
                mask = Warp.ActiveMask();
            }

            return mask;
        };

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = last();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = last();
        }

        result[t + 192] = last();
        result[t + 224] = (uint)p;
    }

    // A loop in a local function that no lane leaves early: every lane runs the same four iterations
    [GpuKernel]
    public static void UniformLoopInLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run()
        {
            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
            }
        }

        Run();
    }

    // A local function without a loop, called in a branch: it reads the lanes of the branch
    [GpuKernel]
    public static void MaskInLocalFunctionWithoutLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Read() => Warp.ActiveMask();

        if ((t & 3) == 1)
        {
            result[t] = Read();
        }
    }

    // The bound of the loop in the lambda is a captured variable that the kernel writes after it creates the lambda; the
    // value is 4 on every lane of a block of 32 threads
    [GpuKernel]
    public static void BreakBlockInConstantLoopBoundWrittenAfterLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int n = 4;
        Action run = () =>
        {
            for (int i = 0; i < n; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[t + 128] = Warp.ActiveMask();
                    break;
                }
            }

            result[t + 160] = Warp.ActiveMask();
        };

        n = 4 + (t >> 5);
        run();
    }

    // A lambda that writes its own captured bound: the first call runs the loop with the same bound on every lane, the
    // second with a bound per lane, so a lane leaves the loop after (t & 3) + 1 iterations
    [GpuKernel]
    public static void VariantBoundWrittenInLambdaCalledTwiceKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int n = 4;
        int offset = 0;
        Action run = () =>
        {
            for (int i = 0; i < n; i++)
            {
                result[t + offset + 32 * i] = Warp.ActiveMask();
            }

            n = (t & 3) + 1;
            offset = 128;
        };

        run();
        run();
    }

    // The bound is a field of a struct local that the kernel writes after it creates the lambda
    [GpuKernel]
    public static void VariantBoundFieldWrittenAfterLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        var bound = new ActiveMaskLoopBound { N = 4 };
        Action run = () =>
        {
            for (int i = 0; i < bound.N; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
            }
        };

        bound.N = (t & 3) + 1;
        run();
    }

    // The bound is written through a ref local of the captured variable
    [GpuKernel]
    public static void VariantBoundWrittenThroughRefLocalAfterLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int n = 4;
        ref int alias = ref n;
        Action run = () =>
        {
            for (int i = 0; i < n; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
            }
        };

        alias = (t & 3) + 1;
        run();
    }

    // The loop of BreakBlockInConstantLoopInLambdaKernel in a lambda of an expression-bodied kernel
    [GpuKernel]
    public static void BreakBlockInConstantLoopInLambdaOfExpressionBodyKernel(uint[] result) =>
        ((Action)(() =>
        {
            int t = ThreadIndex.X;
            for (int i = 0; i < 4; i++)
            {
                result[t + 32 * i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[t + 128] = Warp.ActiveMask();
                    break;
                }
            }

            result[t + 160] = Warp.ActiveMask();
        }))();

    [GpuDeviceFunction]
    public static void RunBreakBlockInLambdaOfExpressionBody(uint[] result, int t) =>
        ((Action)(() =>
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

            result[t + 160] = Warp.ActiveMask();
        }))();

    // The same, in an expression-bodied device function
    [GpuKernel]
    public static void BreakBlockInConstantLoopInLambdaOfExpressionBodyDeviceFunctionKernel(uint[] result) =>
        RunBreakBlockInLambdaOfExpressionBody(result, ThreadIndex.X);

    [GpuDeviceFunction]
    public static void RunBreakBlockInLambdaLocal(uint[] result, int t)
    {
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

            result[t + 160] = Warp.ActiveMask();
        };

        run();
    }

    // The same, in a block lambda held in a delegate local of a device function
    [GpuKernel]
    public static void BreakBlockInConstantLoopInLambdaOfDeviceFunctionKernel(uint[] result) =>
        RunBreakBlockInLambdaLocal(result, ThreadIndex.X);

    // The goto loop of LoopInsideLocalFunctionKernel, with the condition reading a variable that the kernel writes after it
    // makes the lambda that calls the local function: the lambda is spliced where the variable is 0
    [GpuKernel]
    public static void GotoLoopInLocalFunctionCalledFromLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int m = 0;

        void Run()
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && m == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        }

        Action call = () => Run();
        m = t & 3;
        call();
    }

    // The local function is declared inside such a lambda
    [GpuKernel]
    public static void GotoLoopInLocalFunctionOfLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int m = 0;
        Action outer = () =>
        {
            void Run()
            {
                int p = -1;
            L1:
                p++;
                result[t + 32 * p] = Warp.ActiveMask();
                for (int i = 0; i < 2; i++)
                {
                    if (p < 1 && m == i + 1)
                    {
                        goto L1;
                    }

                    result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
                }

                result[t + 192] = Warp.ActiveMask();
                result[t + 224] = (uint)p;
            }

            Run();
        };

        m = t & 3;
        outer();
    }

    // The loop is in a lambda that reads a local of a lambda that reads the variable the kernel writes
    [GpuKernel]
    public static void GotoLoopInLambdaOfLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int m = 0;
        Action outer = () =>
        {
            int k = m;
            Action inner = () =>
            {
                int p = -1;
            L1:
                p++;
                result[t + 32 * p] = Warp.ActiveMask();
                for (int i = 0; i < 2; i++)
                {
                    if (p < 1 && k == i + 1)
                    {
                        goto L1;
                    }

                    result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
                }

                result[t + 192] = Warp.ActiveMask();
                result[t + 224] = (uint)p;
            };

            inner();
        };

        m = t & 3;
        outer();
    }

    // A lambda writes the variable, then the local function that holds the loop reads it
    [GpuKernel]
    public static void GotoLoopInLocalFunctionAfterLambdaWriteKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int m = 0;

        void Run()
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && m == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        }

        Action set = () => { m = t & 3; };
        m = 0;
        set();
        Run();
    }

    // The loop of BreakBlockInConstantLoopInLambdaKernel in the body of Gpu.ForUnroll with one round. Slots: 0..3 per
    // iteration, 4 the break block, 5 after
    [GpuKernel]
    public static void BreakBlockInForUnrollBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 1, _ =>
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

            result[t + 160] = Warp.ActiveMask();
        });
    }

    // The same loop in the body of Gpu.GridStrideLoop; 32 lanes and the bound 32 give each lane one round
    [GpuKernel]
    public static void BreakBlockInGridStrideBodyKernel(uint[] result)
    {
        Gpu.GridStrideLoop(32, t =>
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

            result[t + 160] = Warp.ActiveMask();
        });
    }

    // A loop with a thread-dependent break in the body of Gpu.SingleThread: the one thread that runs the body has the
    // lanes of its own warp lane only. Slots: 0..3 per iteration, 4 the break block, 5 after
    [GpuKernel]
    public static void BreakBlockInSingleThreadBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SingleThread(() =>
        {
            for (int i = 0; i < 4; i++)
            {
                result[i] = Warp.ActiveMask();
                if (i == (t & 3))
                {
                    result[4] = Warp.ActiveMask();
                    break;
                }
            }

            result[5] = Warp.ActiveMask();
        });
    }

    // The same loop in the body of Gpu.SyncGrid, which a cooperative kernel writes into the kernel body statement by
    // statement
    [GpuKernel(Cooperative = true)]
    public static void BreakBlockInSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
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

            result[t + 160] = Warp.ActiveMask();
        });
    }

    // The goto loop of LoopInsideLocalFunctionKernel, with each read of the mask in the body of a Gpu.ForUnroll of one
    // round: the loop is outside the body of the macro, so the loop keys of the kernel body have to reach the read
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsInForUnrollBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ => result[t + 32 * p] = Warp.ActiveMask());
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            Gpu.ForUnroll(0, 1, _ => result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask());
        }

        Gpu.ForUnroll(0, 1, _ => result[t + 192] = Warp.ActiveMask());
        result[t + 224] = (uint)p;
    }

    // A goto loop of the kernel body around a Gpu.ForUnroll whose body holds a Gpu.SingleThread with a goto loop and a
    // for loop of its own: the keys of the three loops are told apart. Only lane 0 runs the inner body, so every lane
    // that writes reads 1u. Slots: 0..1 header per pass, 2..3 per iteration of the for loop, 4 after
    [GpuKernel]
    public static void ForUnrollInSingleThreadInGotoLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            Gpu.SingleThread(() =>
            {
                int q = -1;
            L2:
                q++;
                result[q] = Warp.ActiveMask();
                for (int i = 0; i < 2; i++)
                {
                    if (q < 1 && (t & 3) == i + 1)
                    {
                        goto L2;
                    }

                    result[2 + i] = Warp.ActiveMask();
                }

                result[4] = Warp.ActiveMask();
            });
        });
        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
    }

    // A goto loop of the kernel body around a Gpu.ForUnroll whose body holds a goto loop of its own: the key of the read is
    // the loop of the kernel and then the loop of the body. Slot 2 * p + q is read by the lanes in pass p and round q
    [GpuKernel]
    public static void ForUnrollBodyLoopInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            int q = -1;
        L2:
            q++;
            result[t + 32 * (2 * p + q)] = Warp.ActiveMask();
            if (q < 1 && (t & 3) == 2)
            {
                goto L2;
            }
        });
        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
    }

    // The same shape through a Gpu.SingleThread in the Gpu.ForUnroll: only lane 0 runs the body
    [GpuKernel]
    public static void SingleThreadInForUnrollInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            Gpu.SingleThread(() =>
            {
                int q = -1;
            L2:
                q++;
                result[q] = Warp.ActiveMask();
                if (q < 1 && (t & 3) == 2)
                {
                    goto L2;
                }
            });
        });
        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
    }

    // A lambda made in the body of a Gpu.ForUnroll inside a loop runs where it is called, with the lanes that call it
    [GpuKernel]
    public static void LambdaInForUnrollBodyInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            Action read = () =>
            {
                result[t + 32 * p] = Warp.ActiveMask();
            };
            read();
        });
        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
    }

    [GpuDeviceFunction]
    public static IEnumerable<int> YieldOnce()
    {
        yield return 0;
    }

    // The goto loop of GotoLoopInForUnrollBodyKernel in the body of a foreach over an iterator: the compiler inlines the
    // iterator, so the body is a copy whose label is told apart from the labels of the other copies
    [GpuKernel]
    public static void GotoLoopInForUnrollBodyInForEachBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
            Gpu.ForUnroll(0, 1, u =>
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
    }

    // The same with a lambda that the body of the foreach makes and calls
    [GpuKernel]
    public static void GotoLoopInLambdaInForEachBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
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
                result[t + 224] = (uint)(p + k);
            };
            run();
        }
    }

    // The goto loop in the Gpu.ForUnroll body of the iterator itself, which the foreach of the kernel inlines
    [GpuDeviceFunction]
    public static IEnumerable<int> YieldAfterGotoLoopInForUnrollBody(uint[] result, int t)
    {
        Gpu.ForUnroll(0, 1, u =>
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
        });
        yield return 0;
    }

    [GpuKernel]
    public static void GotoLoopInForUnrollBodyOfIteratorKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldAfterGotoLoopInForUnrollBody(result, t))
        {
            result[t + 224] += (uint)k;
        }
    }

    // The loop of ReturnInLoopInCopiedNestedSyncGridBodyKernel with a break block, and a counter-keyed while form of it: the
    // lanes leave the loop at different iterations, so a read in the break block that lost the key of the loop would hold
    // the lanes of several iterations. Slots: 0..3 per iteration, 4 the break block, 5 after
    [GpuKernel(Cooperative = true)]
    public static void BreakBlockWhileReturnInCopiedNestedSyncGridBodyKernel(uint[] result, int n)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (n > 0)
            {
                Gpu.SyncGrid(() =>
                {
                    int i = 0;
                    while (i < 4)
                    {
                        if (n > 1000)
                        {
                            return;
                        }

                        result[t + 32 * i] = Warp.ActiveMask();
                        if (i == (t & 3))
                        {
                            result[t + 128] = Warp.ActiveMask();
                            break;
                        }

                        i++;
                    }

                    result[t + 160] = Warp.ActiveMask();
                });
                return;
            }
        });
    }

    // The same with a for loop
    [GpuKernel(Cooperative = true)]
    public static void BreakBlockForReturnInCopiedNestedSyncGridBodyKernel(uint[] result, int n)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (n > 0)
            {
                Gpu.SyncGrid(() =>
                {
                    for (int i = 0; i < 4; i++)
                    {
                        if (n > 1000)
                        {
                            return;
                        }

                        result[t + 32 * i] = Warp.ActiveMask();
                        if (i == (t & 3))
                        {
                            result[t + 128] = Warp.ActiveMask();
                            break;
                        }
                    }

                    result[t + 160] = Warp.ActiveMask();
                });
                return;
            }
        });
    }

    // The break block of a lane-dependent while loop reads the mask in the expression body of Gpu.SyncGrid: the body is
    // written where the loop is, so its read holds the lanes of the same iteration as the read of the block body does.
    // Slots: 0..3 per iteration, 4 the break block, 5 after
    [GpuKernel(Cooperative = true)]
    public static void BreakBlockInWhileOfExpressionSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int i = 0;
        while (i < 4)
        {
            result[t + 32 * i] = Warp.ActiveMask();
            if (i == (t & 3))
            {
                Gpu.SyncGrid(() => result[t + 128] = Warp.ActiveMask());
                break;
            }

            i++;
        }

        result[t + 160] = Warp.ActiveMask();
    }

    // The same with a for loop
    [GpuKernel(Cooperative = true)]
    public static void BreakBlockInForOfExpressionSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            result[t + 32 * i] = Warp.ActiveMask();
            if (i == (t & 3))
            {
                Gpu.SyncGrid(() => result[t + 128] = Warp.ActiveMask());
                break;
            }
        }

        result[t + 160] = Warp.ActiveMask();
    }
}
