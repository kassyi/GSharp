using System;
using System.Collections.Generic;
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

    // The statement of the outer Gpu.SyncGrid body that holds a return is emitted as a rewritten copy, and the Gpu.SyncGrid
    // body inside the copy, which holds a return of its own, is copied again: the loop of the second copy is counted too
    [GpuKernel(Cooperative = true)]
    public static void CopiedNestedSyncGridLoopKernel(uint[] result, int n)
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

    // A goto loop in the kernel body (counter 0) and a goto loop in each of two sibling local functions: each local
    // function declares its counter from 0 in its own scope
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

    // A local function with no loop reads the mask of its caller: it has no counter
    [GpuKernel]
    public static void LocalFunctionWithoutLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Read() => Warp.ActiveMask();

        result[t] = Read();
    }

    // A goto loop of the kernel body (counter 0) around a Gpu.ForUnroll whose body holds a goto loop of its own: the key of
    // the read is the loop of the kernel and then the loop of the body, named by different counters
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
    // and its read carries the keys of both loops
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

    // The same lambda with an expression body
    [GpuKernel]
    public static void ExpressionLambdaInForUnrollBodyInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        Gpu.ForUnroll(0, 1, _ =>
        {
            Action read = () => result[t + 32 * p] = Warp.ActiveMask();
            read();
        });
        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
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

    [GpuDeviceFunction]
    public static IEnumerable<int> YieldOnce()
    {
        yield return 0;
    }

    // The body of a foreach over an iterator is a copy that the compiler inlines, and its labels carry a region of their own;
    // the goto loop of the Gpu.ForUnroll body in it still gets its counter, its reset and its increment after the label
    [GpuKernel]
    public static void GotoLoopInForUnrollBodyInForEachBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
            Gpu.ForUnroll(0, 1, _ =>
            {
                int p = -1;
            L1:
                p++;
                result[t + 32 * p] = Warp.ActiveMask();
                if (p < 1 && (t & 3) == 1)
                {
                    goto L1;
                }
            });
        }
    }

    // The same through a lambda that the body of the foreach makes and calls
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
                if (p < 1 && (t & 3) == 1)
                {
                    goto L1;
                }
            };
            run();
        }
    }

    // A goto loop of the kernel (counter 0) around a foreach whose body holds a Gpu.ForUnroll with a goto loop (counter 1):
    // the read carries both keys, and the counters are told apart in the inlined copy as well
    [GpuKernel]
    public static void ForUnrollBodyLoopInLoopInForEachBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        int p = -1;
    L1:
        p++;
        foreach (var k in YieldOnce())
        {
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
        }

        if (p < 1 && (t & 3) == 1)
        {
            goto L1;
        }
    }
}
