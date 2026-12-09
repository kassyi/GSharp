using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

[SkipSnapshotConsistency("The iteration counters and keys of nested callables are checked by EmissionShapeTests")]
public static partial class ActiveMaskNestedCallableKernels
{
    // A loop of a local function: its counter is declared in the local function, not in the kernel
    [GpuKernel]
    public static void LocalFunctionLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        void Run()
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 32 * j] = Warp.ActiveMask();
                j++;
            }
        }

        Run();
        result[t + 256] = Warp.ActiveMask();
    }

    // The same loop in a lambda
    [GpuKernel]
    public static void LambdaLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Action run = () =>
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 32 * j] = Warp.ActiveMask();
                j++;
            }
        };
        run();
    }

    // The loop of the kernel and the loop of its lambda are counted apart
    [GpuKernel]
    public static void LoopsOfKernelAndLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int k = 0;
        while (k <= (t & 1))
        {
            Action run = () =>
            {
                int j = 0;
                while (j <= (t & 3))
                {
                    result[t + 32 * j] = Warp.ActiveMask();
                    j++;
                }
            };
            run();
            result[t + 64 * k] = Warp.ActiveMask();
            k++;
        }
    }

    // A device function that takes the hidden mask and reads it in a counted loop of the body of Gpu.SyncGrid
    [GpuDeviceFunction]
    public static void SyncGridBodyLoop(uint[] result, int t)
    {
        Gpu.SyncGrid(() =>
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 32 * j] = Warp.ActiveMask();
                j++;
            }
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        SyncGridBodyLoop(result, t);
    }

    // The scoped read in the body of Gpu.SyncGrid of a device function that takes the hidden mask is narrowed to it
    [GpuDeviceFunction]
    public static uint SyncGridBodyRead(uint[] result, int t)
    {
        uint mask = 0;
        Gpu.SyncGrid(() =>
        {
            mask = Warp.ActiveMask();
        });
        return mask + result[t];
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReadKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 1 + (t & 1); i++)
        {
            result[t] = SyncGridBodyRead(result, t);
        }
    }

    // The loop of the body of Gpu.GridStrideLoop is counted by a counter declared in the emitted body
    [GpuKernel]
    public static void GridStrideBodyLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.GridStrideLoop(32, g =>
        {
            for (int j = 0; j <= (t & 3); j++)
            {
                result[g + 32 * j] = Warp.ActiveMask();
            }
        });
    }

    // The body of Gpu.ForUnroll is emitted once per value, each copy with a counter of its own
    [GpuKernel]
    public static void ForUnrollBodyLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k =>
        {
            for (int j = 0; j <= (t & 3); j++)
            {
                result[t + 32 * (j + 4 * k)] = Warp.ActiveMask();
            }
        });
    }

    // The loop of a Gpu.SyncGrid body nested in another is counted in the inner body
    [GpuKernel(Cooperative = true)]
    public static void NestedSyncGridLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            result[t + 128] = 1u;
            Gpu.SyncGrid(() =>
            {
                for (int j = 0; j <= (t & 3); j++)
                {
                    result[t + 32 * j] = Warp.ActiveMask();
                }
            });
        });
    }

    // A return in the loop of a Gpu.SyncGrid body makes the compiler emit the statement as a rewritten copy, which must be
    // counted as the statement it was copied from
    [GpuKernel(Cooperative = true)]
    public static void SyncGridReturnInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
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
    }

    // The unscoped read keeps the plain instruction in a loop, in a local function and in a lambda
    [GpuKernel]
    public static void AnyIterationKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 32 * i] = Warp.ActiveMask(ActiveMaskScope.AnyIteration);
        }

        void Run()
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 128 + 32 * j] = Warp.ActiveMask(ActiveMaskScope.AnyIteration);
                j++;
            }
        }

        Run();
    }
}
