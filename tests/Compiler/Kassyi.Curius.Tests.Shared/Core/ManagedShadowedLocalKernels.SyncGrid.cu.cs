using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Locals of a <c>Gpu.SyncGrid</c> lambda, or of a <c>Gpu.ForUnroll</c> or <c>Gpu.GridStrideLoop</c> lambda that holds
/// a barrier, that shadow a local or parameter of the method. Every kernel runs on one thread and fills the four
/// elements of its result; element 0 holds the method's local after the call, which the lambda's local must not
/// change.
/// </summary>
public static partial class ManagedShadowedLocalKernels
{
    [GpuDeviceFunction]
    private static bool TryGrid(out int value)
    {
        value = 1000;
        return true;
    }

    // A local of the top level of the lambda
    [GpuKernel(Cooperative = true)]
    public static void SyncGridTopLevelKernel(int[] result)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            int acc = 7;
            result[1] = acc;
        });
        result[0] = acc;
    }

    // Two locals of the top level, one of which is used after the shadowing one
    [GpuKernel(Cooperative = true)]
    public static void SyncGridTwoLocalsKernel(int[] result)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            int acc = 7;
            int other = acc + 1;
            result[1] = acc;
            result[2] = other;
        });
        result[0] = acc;
    }

    // A local of a nested block
    [GpuKernel(Cooperative = true)]
    public static void SyncGridNestedBlockKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                int acc = 7;
                result[1] = acc;
            }
        });
        result[0] = acc;
    }

    // The variable of a for
    [GpuKernel(Cooperative = true)]
    public static void SyncGridForVariableKernel(int[] result)
    {
        int i = 5;
        Gpu.SyncGrid(() =>
        {
            for (int i = 0; i < 2; i++)
            {
                result[i + 1] = i;
            }
        });
        result[0] = i;
    }

    // The variable of a foreach
    [GpuKernel(Cooperative = true)]
    public static void SyncGridForeachVariableKernel(int[] result, int[] source)
    {
        int v = 5;
        Gpu.SyncGrid(() =>
        {
            foreach (int v in source)
            {
                result[1] = v;
            }
        });
        result[0] = v;
    }

    // A pattern variable
    [GpuKernel(Cooperative = true)]
    public static void SyncGridPatternVariableKernel(int[] result, int k)
    {
        int p = 5;
        Gpu.SyncGrid(() =>
        {
            if (k is int p)
            {
                result[1] = p;
            }
        });
        result[0] = p;
    }

    // An out variable
    [GpuKernel(Cooperative = true)]
    public static void SyncGridOutVariableKernel(int[] result, int k)
    {
        int z = 5;
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                TryGrid(out var z);
                result[1] = z;
            }
        });
        result[0] = z;
    }

    // The variables of a deconstruction, in a block of their own: a deconstruction variable that is read after a grid
    // sync is not carried across the states of the state machine, with a shadowing name or without
    [GpuKernel(Cooperative = true)]
    public static void SyncGridDeconstructionKernel(int[] result, int k)
    {
        int x = 5;
        int y = 6;
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                var (x, y) = (k, k + 1);
                result[1] = x;
                result[2] = y;
            }
        });
        result[0] = x + y;
    }

    // A local named like a parameter of the method
    [GpuKernel(Cooperative = true)]
    public static void SyncGridParameterKernel(int[] result, int k)
    {
        Gpu.SyncGrid(() =>
        {
            if (result[0] >= 0)
            {
                int k = 7;
                result[1] = k;
            }
        });
        result[2] = k;
    }

    // A local named like one that the method declares after the call
    [GpuKernel(Cooperative = true)]
    public static void SyncGridLaterLocalKernel(int[] result, int k)
    {
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                int later = 7;
                result[1] = later;
            }
        });
        int later = 3;
        result[0] = later;
    }

    // A local of a local function of the lambda is a local of that function, which is not renamed; the local function
    // itself is named like a local of the method
    [GpuKernel(Cooperative = true)]
    public static void SyncGridLocalFunctionKernel(int[] result, int k)
    {
        int acc = 5;
        int Twice = 2;
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                int F(int x)
                {
                    int acc = x + 1;
                    return acc;
                }

                int Twice(int x) => x * 2;
                result[1] = F(k);
                result[2] = Twice(k);
            }
        });
        result[0] = acc + Twice;
    }

    // The lambda of a Gpu.SyncGrid in the lambda of another one: each shadows the local of the method
    [GpuKernel(Cooperative = true)]
    public static void SyncGridNestedKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            result[3] = 1;
            Gpu.SyncGrid(() =>
            {
                if (k > 0)
                {
                    int acc = 7;
                    result[1] = acc;
                }

                result[2] = k;
            });
            if (k > 1)
            {
                int acc = 9;
                result[3] = acc;
            }
        });
        result[0] = acc;
    }

    // A body that returns from the lambda
    [GpuKernel(Cooperative = true)]
    public static void SyncGridReturnKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            int acc = k + 7;
            if (k > 100)
            {
                return;
            }

            result[1] = acc;
        });
        result[0] = acc;
    }

    // A local named differently from the method's: nothing to rename
    [GpuKernel(Cooperative = true)]
    public static void SyncGridOtherNameKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.SyncGrid(() =>
        {
            if (k > 0)
            {
                int inner = 7;
                result[1] = inner;
            }
        });
        result[0] = acc;
    }

    // A ForUnroll that holds a barrier, whose lambda has a local of a nested block
    [GpuKernel(Cooperative = true)]
    public static void ForUnrollBarrierKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.ForUnroll(0, 2, i =>
        {
            if (k > 0)
            {
                int acc = 7;
                result[1 + i] = acc;
            }

            Gpu.SyncThreads();
        });
        result[0] = acc;
    }

    // A ForUnroll that holds a barrier, whose lambda has a local of the top level
    [GpuKernel(Cooperative = true)]
    public static void ForUnrollBarrierTopLevelKernel(int[] result)
    {
        int acc = 5;
        Gpu.ForUnroll(0, 2, i =>
        {
            int acc = i;
            result[1 + i] = acc;
            Gpu.SyncThreads();
        });
        result[0] = acc;
    }

    // A GridStrideLoop that holds a barrier
    [GpuKernel(Cooperative = true)]
    public static void GridStrideLoopBarrierKernel(int[] result)
    {
        int acc = 5;
        Gpu.GridStrideLoop(2, i =>
        {
            int acc = 10 + i;
            Gpu.SyncThreads();
            result[1 + i] = acc;
        });
        result[0] = acc;
    }

    // A Gpu.SyncGrid in the lambda of a ForUnroll, each with a local named like the method's
    [GpuKernel(Cooperative = true)]
    public static void SyncGridInForUnrollKernel(int[] result, int k)
    {
        int acc = 5;
        Gpu.ForUnroll(0, 2, i =>
        {
            int acc = i;
            Gpu.SyncGrid(() =>
            {
                if (k > 0)
                {
                    int acc = 7 + i;
                    result[1 + i] = acc;
                }
            });
            result[3] = acc;
        });
        result[0] = acc;
    }
}
