using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

public struct ActiveMaskLoopBound
{
    public int N;
}

[SkipSnapshotConsistency("Differential execution kernels; the iteration counters of a nested body are checked by EmissionShapeTests")]
public static partial class WarpActiveMaskDifferentialKernels
{
    // The goto loop of GotoLoopThroughConstantForLoopDifferentIterationsKernel, written in a local function. A loop in a
    // local function keeps the lanes of its own iterations apart as a loop of the kernel body does
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionKernel(uint[] result)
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

    // The same, in a lambda
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsInLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        System.Action run = () =>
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

    // The same, in a local function of a device function
    [GpuKernel]
    public static void GotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionOfDeviceFunctionKernel(uint[] result) =>
        RunGotoLoopInLocalFunction(result, ThreadIndex.X);

    // The loop of BreakBlockInConstantLoopKernel in a local function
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
        System.Action run = () =>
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
    // (the counter of a call starts at 0, so lanes at different depths would share keys; the parity kernel below checks
    // that split without a nested body)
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

    // A local function with a loop of its own, called inside the goto loop of the kernel. The call passes the iteration of the
    // caller and the loop of the local function keys its own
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
        System.Func<uint> last = () =>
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
        System.Action run = () =>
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

    // The loop of BreakBlockInConstantLoopKernel written out in each branch of a split by lane parity, in the kernel body:
    // the two groups of lanes never run it together, which is what the mutually recursive local functions do by their
    // call depth. The oracle for the expected values of that kernel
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

    // A lambda that writes its own captured bound: the first call runs the loop with the same bound on every lane, the
    // second with a bound per lane, so a lane leaves the loop after (t & 3) + 1 iterations
    [GpuKernel]
    public static void VariantBoundWrittenInLambdaCalledTwiceKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int n = 4;
        int offset = 0;
        System.Action run = () =>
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
        System.Action run = () =>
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
        System.Action run = () =>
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
        ((System.Action)(() =>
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
        ((System.Action)(() =>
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

    // The goto loop of the local function kernel, with the condition reading a variable that the kernel writes after it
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

        System.Action call = () => Run();
        m = t & 3;
        call();
    }

    // The local function is declared inside such a lambda
    [GpuKernel]
    public static void GotoLoopInLocalFunctionOfLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int m = 0;
        System.Action outer = () =>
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
        System.Action outer = () =>
        {
            int k = m;
            System.Action inner = () =>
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

        System.Action set = () => { m = t & 3; };
        m = 0;
        set();
        Run();
    }

    [GpuDeviceFunction]
    public static void RunBreakBlockInLambdaLocal(uint[] result, int t)
    {
        System.Action run = () =>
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
}
