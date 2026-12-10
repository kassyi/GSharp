#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A four-element <see cref="InlineArrayAttribute"/> buffer for the bounds tests of <see cref="ElementBoundsKernels"/>.</summary>
[InlineArray(4)]
public struct ElementBoundsBuffer4
{
    private int _element0;
}

/// <summary>A struct that holds an <see cref="ElementBoundsBuffer4"/> between two others, as a field.</summary>
public struct ElementBoundsHolder
{
    public ElementBoundsBuffer4 Before;
    public ElementBoundsBuffer4 Buffer;
    public ElementBoundsBuffer4 After;
}

/// <summary>
/// Kernels that index a stack array, an <c>[InlineArray]</c> and an <c>ArraySegment&lt;T&gt;</c> at a given index; the
/// bounds-check elimination kernels count with a loop variable the compiler may or may not prove to be in range.
/// </summary>
public static partial class ElementBoundsKernels
{
    [GpuDeviceFunction]
    private static int Bump(int[] side)
    {
        side[0] += 1;
        return 77;
    }

    [GpuDeviceFunction]
    private static int ReadStackArrayAt(int index)
    {
        var s = new int[] { 10, 20, 30 };
        return s[index];
    }

    // --- A stack array ---

    [GpuKernel]
    public static void ReadStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            s[0] = 10;
            s[1] = 20;
            s[2] = 30;
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayWideIndexKernel(long index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 10, 20, 30 };
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackSpanKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            Span<int> s = stackalloc int[3];
            s[0] = 10;
            s[1] = 20;
            s[2] = 30;
            o[0] = s[index];
        }
    }

    [GpuKernel]
    public static void ReadStackArrayInDeviceFunctionKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = ReadStackArrayAt(index);
        }
    }

    [GpuKernel]
    public static void WriteStackArrayKernel(int index, int value, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            s[index] = value;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    [GpuKernel]
    public static void CompoundStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 1, 2, 3 };
            s[index] += 10;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    [GpuKernel]
    public static void IncrementStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 1, 2, 3 };
            s[index]++;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    [GpuKernel]
    public static void RefStackArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 1, 2, 3 };
            ref int element = ref s[index];
            element = 9;
            o[0] = s[0] + (s[1] * 10) + (s[2] * 100);
        }
    }

    // C# evaluates the array, the index and the right side, and checks the element only when it stores the value
    [GpuKernel]
    public static void WriteStackArrayAfterSideEffectKernel(int index, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            s[index] = Bump(side);
        }
    }

    // --- The loop variable of a counted loop is proven to be in range, or it is checked ---

    [GpuKernel]
    public static void CountUpStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 0; i < 3; i++)
            {
                s[i] = i + 1;
            }

            for (int i = 0; i < s.Length; i++)
            {
                s[i] += 10;
            }

            o[0] = s[0] + (s[1] * 100) + (s[2] * 10000);
        }
    }

    [GpuKernel]
    public static void CountDownStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 2; i >= 0; i--)
            {
                s[i] = i + 1;
            }

            for (int i = 0; i < 3; i += 2)
            {
                s[i] += 10;
            }

            o[0] = s[0] + (s[1] * 100) + (s[2] * 10000);
        }
    }

    // The bound is the last index: the loop reaches the length
    [GpuKernel]
    public static void CountUpToLengthStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 0; i <= 3; i++)
            {
                s[i] = i + 1;
            }

            o[0] = s[0];
        }
    }

    [GpuKernel]
    public static void CountDownFromLengthStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 3; i >= 0; i--)
            {
                s[i] = i + 1;
            }

            o[0] = s[0];
        }
    }

    // The body moves the loop variable, so the check of its elements stays
    [GpuKernel]
    public static void LoopVariableWrittenStackArrayKernel(int jump, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 0; i < 3; i++)
            {
                if (jump > 0)
                {
                    i = jump;
                }

                s[i] = 1;
            }

            o[0] = s[0] + s[1] + s[2];
        }
    }

    [GpuKernel]
    public static void LoopVariableByRefStackArrayKernel(int jump, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            for (int i = 0; i < 3; i++)
            {
                Move(ref i, jump);
                s[i] = 1;
            }

            o[0] = s[0] + s[1] + s[2];
        }
    }

    // The element is read in the condition, before the variable is compared with the bound
    [GpuKernel]
    public static void LoopConditionStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[] { 1, 1, 1 };
            int sum = 0;
            for (int i = 0; s[i] > 0 && i < 4; i++)
            {
                sum += s[i];
            }

            o[0] = sum;
        }
    }

    // The loop is over a longer array than the one it indexes
    [GpuKernel]
    public static void LoopOverLongerArrayStackArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var longer = new int[4];
            var shorter = new int[3];
            for (int i = 0; i < longer.Length; i++)
            {
                shorter[i] = i;
            }

            o[0] = shorter[0];
        }
    }

    [GpuDeviceFunction]
    private static void Move(ref int variable, int to)
    {
        if (to > 0)
        {
            variable = to;
        }
    }

    // --- An [InlineArray] ---

    [GpuKernel]
    public static void ReadInlineArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            for (int i = 0; i < 4; i++)
            {
                buffer[i] = (i + 1) * 10;
            }

            o[0] = buffer[index];
        }
    }

    [GpuKernel]
    public static void WriteInlineArrayKernel(int index, int value, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            buffer[index] = value;
            o[0] = buffer[0] + (buffer[1] * 10) + (buffer[2] * 100) + (buffer[3] * 1000);
        }
    }

    [GpuKernel]
    public static void CompoundInlineArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            buffer[index] += 5;
            o[0] = buffer[0] + (buffer[1] * 10) + (buffer[2] * 100) + (buffer[3] * 1000);
        }
    }

    [GpuKernel]
    public static void RefInlineArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            ref int element = ref buffer[index];
            element = 7;
            o[0] = buffer[0] + (buffer[1] * 10) + (buffer[2] * 100) + (buffer[3] * 1000);
        }
    }

    // An inline array that is a field of a struct, between two others
    [GpuKernel]
    public static void FieldInlineArrayKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsHolder holder = default;
            for (int i = 0; i < 4; i++)
            {
                holder.Before[i] = -1;
                holder.Buffer[i] = i + 1;
                holder.After[i] = -2;
            }

            o[0] = holder.Buffer[index];
        }
    }

    // C# takes the reference of an element of a Span<T> before it evaluates the right side, so the check comes first
    [GpuKernel]
    public static void WriteStackallocSpanAfterSideEffectKernel(int index, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            Span<int> s = stackalloc int[3];
            s[index] = Bump(side);
        }
    }

    // C# takes the reference of an element of an inline array before it evaluates the right side, so the check comes first
    [GpuKernel]
    public static void WriteInlineArrayAfterSideEffectKernel(int index, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            buffer[index] = Bump(side);
        }
    }

    [GpuKernel]
    public static void CountUpInlineArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            for (int i = 0; i < 4; i++)
            {
                buffer[i] = i + 1;
            }

            o[0] = buffer[0] + (buffer[1] * 10) + (buffer[2] * 100) + (buffer[3] * 1000);
        }
    }

    [GpuKernel]
    public static void CountUpToLengthInlineArrayKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ElementBoundsBuffer4 buffer = default;
            for (int i = 0; i <= 4; i++)
            {
                buffer[i] = i + 1;
            }

            o[0] = buffer[0];
        }
    }

    // --- An ArraySegment<T> ---

    [GpuKernel]
    public static void ReadSegmentKernel(ArraySegment<int> g, int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = g[index];
        }
    }

    [GpuKernel]
    public static void WriteSegmentKernel(ArraySegment<int> g, int index, int value)
    {
        if (ThreadIndex.X == 0)
        {
            g[index] = value;
        }
    }

    [GpuKernel]
    public static void CompoundSegmentKernel(ArraySegment<int> g, int index, int value)
    {
        if (ThreadIndex.X == 0)
        {
            g[index] += value;
        }
    }

    // The index is evaluated before the segment is checked, as the arguments of the indexer are
    [GpuKernel]
    public static void ReadSegmentAfterSideEffectKernel(ArraySegment<int> g, int[] side, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = g[Bump(side) - 77];
        }
    }

    [GpuDeviceFunction]
    private static void AddTo(ref int target, int value)
    {
        target += value;
    }

    [GpuDeviceFunction]
    private static int Clear(ref ArraySegment<int> segment)
    {
        segment = default;
        return 0;
    }

    [GpuDeviceFunction]
    private static int ReadSegmentAt(ArraySegment<int> segment, int index) => segment[index];

    // C# takes the address of the element for a compound assignment before it evaluates the right side
    [GpuKernel]
    public static void CompoundStackArrayAfterSideEffectKernel(int index, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            s[index] += Bump(side);
        }
    }

    // C# takes the address of the element of a ref argument before it evaluates the next argument
    [GpuKernel]
    public static void RefStackArrayAfterSideEffectKernel(int index, int[] side)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            AddTo(ref s[index], Bump(side));
        }
    }

    [GpuKernel]
    public static void IncrementSegmentKernel(ArraySegment<int> g, int index)
    {
        if (ThreadIndex.X == 0)
        {
            g[index]++;
        }
    }

    // The indexer is called on the segment as the index expression left it
    [GpuKernel]
    public static void ReadSegmentAfterTheIndexChangedItKernel(ArraySegment<int> g, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            ArraySegment<int> segment = g;
            o[0] = segment[Clear(ref segment)];
        }
    }

    [GpuKernel]
    public static void ReadSegmentInDeviceFunctionKernel(ArraySegment<int> g, int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = ReadSegmentAt(g, index);
        }
    }

    [GpuDeviceFunction]
    private static int Reset(ref int value)
    {
        value = 0;
        return 5;
    }

    // C# evaluates the array and the index, then the right side, and checks the element when it stores the value:
    // the right side changes the variable that was the index, and the store still goes to the element of the old index
    [GpuKernel]
    public static void StoreAfterTheIndexChangedKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            int i = index;
            s[i] = Reset(ref i);
            o[0] = (s[1] * 10) + i;
        }
    }

    [GpuDeviceFunction]
    private static void SkipAhead(this ref int value) => value += 100;

    // The bound s.Length - int.MaxValue - int.MaxValue wraps around to 6 in int, as C# computes it
    [GpuKernel]
    public static void ReadUpToAWrappedBoundKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[4];
            int sum = 0;
            for (int i = 0; i < s.Length - int.MaxValue - int.MaxValue; i++)
            {
                sum += s[i];
            }

            o[0] = sum;
        }
    }

    // The start s.Length - int.MaxValue - int.MaxValue wraps around to 6
    [GpuKernel]
    public static void ReadDownFromAWrappedStartKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[4];
            int sum = 0;
            for (int i = s.Length - int.MaxValue - int.MaxValue; i >= 0; i--)
            {
                sum += s[i];
            }

            o[0] = sum;
        }
    }

    // A this ref extension method changes the variable through its receiver, which is not marked with ref at the call
    [GpuKernel]
    public static void ReadAfterAThisRefExtensionKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[4];
            int sum = 0;
            for (int i = 0; i < 4; i++)
            {
                i.SkipAhead();
                sum += s[i];
            }

            o[0] = sum;
        }
    }

    // A conditional access of a stack array, which is never null, reads the element as s[index] does
    [GpuKernel]
    public static void ReadStackArrayConditionallyKernel(int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[3];
            s[0] = 10;
            s[1] = 20;
            s[2] = 30;
            o[0] = s?[index] ?? -7;
        }
    }

    // The right side changes the variable that was the index of the segment; the store goes to the old index
    [GpuKernel]
    public static void StoreIntoSegmentAfterTheIndexChangedKernel(ArraySegment<int> g, int index, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            int i = index;
            g[i] = Reset(ref i);
            o[0] = i;
        }
    }

    // The other declarator of the loop changes the variable before the first test of the condition
    [GpuKernel]
    public static void CountUpAfterTheHeaderChangedItKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[4];
            int count = 0;
            for (int i = 0, j = (i -= 5); i < 4; i++)
            {
                s[i] = 1;
                count += j;
            }

            o[0] = count;
        }
    }

    [GpuKernel]
    public static void CountDownAfterTheHeaderChangedItKernel(int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            var s = new int[4];
            int count = 0;
            for (int i = 3, j = (i += 5); i >= 0; i--)
            {
                s[i] = 1;
                count += j;
            }

            o[0] = count;
        }
    }
}
