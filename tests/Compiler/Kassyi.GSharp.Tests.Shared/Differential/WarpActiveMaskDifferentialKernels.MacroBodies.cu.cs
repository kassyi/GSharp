using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

public static partial class WarpActiveMaskDifferentialKernels
{
    // The loop of BreakBlockInConstantLoopKernel in the body of Gpu.ForUnroll with one round. A loop in the body of a
    // macro keeps the lanes of its own iterations apart as a loop of the kernel body does. Slots: 0..3 per iteration,
    // 4 the break block, 5 after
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

    // The goto loop of GotoLoopThroughConstantForLoopDifferentIterationsKernel, with each read of the mask in the body of
    // a Gpu.ForUnroll of one round: the loop is outside the body of the macro, so the loop keys of the kernel body have
    // to reach the read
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
}
