using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

[SkipSnapshotConsistency("The iteration counters of a local function or a lambda are checked by EmissionShapeTests")]
public static partial class NestedIterationKernels
{
    // A goto loop in the kernel body (counter 0) and a goto loop in each of two sibling local functions: the counters of the
    // local functions continue the numbering of the kernel and start again at the same number in each
    [GpuKernel]
    public static void LocalFunctionLoopsKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void First()
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            if (p < 1 && (t & 3) == 1)
            {
                goto L1;
            }
        }

        void Second()
        {
            int p = -1;
        L2:
            p++;
            result[t + 64 + 32 * p] = Warp.ActiveMask();
            if (p < 1 && (t & 3) == 2)
            {
                goto L2;
            }
        }

        First();
        Second();

        int q = -1;
    L0:
        q++;
        result[t + 128 + 32 * q] = Warp.ActiveMask();
        if (q < 1 && (t & 3) == 3)
        {
            goto L0;
        }
    }

    // A goto loop in a lambda of a kernel that has no loop: the lanes of the lambda are all the lanes of the kernel
    [GpuKernel]
    public static void LambdaLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        System.Action run = () =>
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            if (p < 1 && (t & 3) == 1)
            {
                goto L1;
            }
        };

        run();
    }

    // A local function with no loop reads the mask of its caller as before: it has no counter
    [GpuKernel]
    public static void LocalFunctionWithoutLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Read() => Warp.ActiveMask();

        result[t] = Read();
    }

    // A goto loop of the kernel body (counter 0) around a Gpu.ForUnroll whose body holds a goto loop of its own: the
    // key of the call is the loop of the kernel and then the loop of the body, named by different counters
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

    // The same shape through a Gpu.SingleThread in the Gpu.ForUnroll: the goto loop of the SingleThread body is counter 1,
    // and its call carries the keys of both loops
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

    // A lambda made in the body of a Gpu.ForUnroll inside a keyed loop runs where it is called, not where it is made: its
    // read of the mask keeps no key of the loop around the body
    [GpuKernel]
    public static void LambdaInForUnrollBodyInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            System.Action read = () =>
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
}
