#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>Two <see cref="ElementBoundsBuffer4"/> in a row, an <c>[InlineArray]</c> of an <c>[InlineArray]</c>.</summary>
[InlineArray(2)]
public struct ElementBoundsMatrix
{
    private ElementBoundsBuffer4 _element0;
}

/// <summary>An enum that indexes a stack array through a cast.</summary>
public enum ElementBoundsSlot
{
    First = 0,
    Third = 2,
    Far = 7
}

/// <summary>
/// Kernels of the element forms and the index types of <see cref="ElementBoundsKernels"/>, and the kernels that read
/// an element after a barrier, where the body runs in the state machine and its locals live in the context.
/// </summary>
public static partial class ElementBoundsKernels
{
    // --- After a barrier: the locals live in the context of the state machine ---

    // A stack array that lives across a barrier is GSH0001 (the transpiler reports it); one declared after the barrier
    // is a local of the state machine body like any other
    [GpuKernel]
    public static void ReadStackArrayAfterBarrierKernel(int index, int[] o)
    {
        Gpu.SyncThreads();
        var s = new int[3];
        s[0] = 10;
        s[1] = 20;
        s[2] = 30;
        if (ThreadIndex.X == 0)
        {
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void WriteStackArrayAfterBarrierKernel(int index, int value, int[] o)
    {
        Gpu.SyncThreads();
        var s = new int[3];
        if (ThreadIndex.X == 0)
        {
            s[index] = value;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    [GpuKernel]
    public static void ReadInlineArrayAfterBarrierKernel(int index, int[] o)
    {
        ElementBoundsBuffer4 buffer = default;
        for (int i = 0; i < 4; i++)
        {
            buffer[i] = (i + 1) * 10;
        }

        Gpu.SyncThreads();
        if (ThreadIndex.X == 0)
        {
            o[0] = buffer[index];
        }
    }

    [GpuKernel]
    public static void ReadSegmentAfterBarrierKernel(ArraySegment<int> g, int index, int[] o)
    {
        Gpu.SyncThreads();
        if (ThreadIndex.X == 0)
        {
            o[0] = g[index];
        }
    }

    [GpuKernel]
    public static void CountUpStackArrayAfterBarrierKernel(int[] o)
    {
        int sum = 0;
        for (int i = 0; i < 4; i++)
        {
            Gpu.SyncThreads();
            var s = new int[4];
            s[i] = i + 1;
            sum += s[i];
        }

        if (ThreadIndex.X == 0)
        {
            o[0] = sum;
        }
    }

    // --- An ArraySegment<T> with a right side that has an effect ---

    // The kernel file compiles on its own for its snapshot, so it carries its own helper
    [GpuDeviceFunction]
    private static int CountCall(int[] side)
    {
        side[0] += 1;
        return 77;
    }

    // C# stores through set_Item, which checks the segment after the right side has run
    [GpuKernel]
    public static void WriteSegmentAfterSideEffectKernel(ArraySegment<int> g, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            g[0] = CountCall(side);
        }
    }

    // C# reads the element through get_Item first, which checks the segment before the right side runs
    [GpuKernel]
    public static void CompoundSegmentAfterSideEffectKernel(ArraySegment<int> g, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            g[0] += CountCall(side);
        }
    }

    // --- The forms of an element ---

    [GpuDeviceFunction]
    private static void SetFive(out int target)
    {
        target = 5;
    }

    [GpuDeviceFunction]
    private static int Peek(in int source) => source;

    [GpuDeviceFunction]
    private static int Pick(int[] side, int index)
    {
        side[0] += 1;
        return index;
    }

    [GpuDeviceFunction]
    private static int ReadInlineArrayAt(ElementBoundsBuffer4 buffer, int index) => buffer[index];

    [GpuKernel]
    public static void OutStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            SetFive(out s[index]);
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    [GpuKernel]
    public static void InStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = Peek(in s[index]);
        }
    }

    [GpuKernel]
    public static void InWithoutKeywordStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = Peek(s[index]);
        }
    }

    [GpuKernel]
    public static void IncrementInlineArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            buffer[index]++;
            o[0] = buffer[0] + (buffer[1] * 10) + (buffer[2] * 100) + (buffer[3] * 1000);
        }
    }

    // The index of a compound assignment is evaluated once: k moves by one, and the element changes by one
    [GpuKernel]
    public static void CompoundWithIndexEffectKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            int k = index;
            s[k++] += 1;
            o[0] = s[0] + (s[1] * 100) + (s[2] * 10000) + (k * 1000000);
        }
    }

    // The index of an increment is evaluated once: the function runs once
    [GpuKernel]
    public static void IncrementWithIndexEffectKernel(int index, int[] side, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 1, 2, 3 };
            s[Pick(side, index)]++;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    // An element whose index is an element of another stack array
    [GpuKernel]
    public static void NestedStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            var t = new int[] { 2, 1, 5 };
            o[0] = s[t[index]];
        }
    }

    [GpuKernel]
    public static void NestedInlineArrayKernel(int row, int column, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsMatrix matrix = default;
            for (int r = 0; r < 2; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    matrix[r][c] = (r * 10) + c;
                }
            }

            o[0] = matrix[row][column];
        }
    }

    [GpuKernel]
    public static void ReadInlineArrayInDeviceFunctionKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            for (int i = 0; i < 4; i++)
            {
                buffer[i] = (i + 1) * 10;
            }

            o[0] = ReadInlineArrayAt(buffer, index);
        }
    }

    [GpuKernel]
    public static void ReadCollectionExpressionStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            int[] s = [10, 20, 30];
            o[0] = s[index];
        }
    }

    // --- The index types ---

    [GpuKernel]
    public static void ReadStackArrayByUIntKernel(uint index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayByULongKernel(ulong index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayBySByteKernel(sbyte index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayByCharKernel(char index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayByNIntKernel(long index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[(nint)index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayBySlotKernel(ElementBoundsSlot slot, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[(int)slot];
        }
    }

    // --- The mask of an index ---

    // An index and 7 lies in [0, 7] for any int, so an array of eight elements needs no check
    [GpuKernel]
    public static void ReadMaskedStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[8];
            for (int i = 0; i < 8; i++)
            {
                s[i] = i * 3;
            }

            o[0] = s[index & 7];
        }
    }

    // An index and 8 lies in {0, 8}, so 8 is outside the array of eight elements
    [GpuKernel]
    public static void ReadWronglyMaskedStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[8];
            for (int i = 0; i < 8; i++)
            {
                s[i] = i * 3;
            }

            o[0] = s[index & 8];
        }
    }
}
