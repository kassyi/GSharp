// ReSharper disable All
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A generic struct whose conversions and truth operators declare a <c>SharedMemory&lt;int&gt;</c> each. Every closed
/// type has its own buffer for each declaration, as the member function of a class template on CUDA. A member stores
/// <c>Write</c> in the lane of its buffer when <c>Write</c> is not 0, and returns the value that the lane holds.
/// </summary>
public struct SharedGenericOperand<T> where T : unmanaged
{
    public int Lane;
    public int Write;

    public static explicit operator int(SharedGenericOperand<T> operand)
    {
        var memory = new SharedMemory<int>(32);
        if (operand.Write != 0)
        {
            memory[operand.Lane] = operand.Write;
            return 0;
        }

        return memory[operand.Lane];
    }

    public static implicit operator long(SharedGenericOperand<T> operand)
    {
        var memory = new SharedMemory<int>(32);
        if (operand.Write != 0)
        {
            memory[operand.Lane] = operand.Write;
            return 0;
        }

        return memory[operand.Lane];
    }

    // True when the lane holds more than 500; a writing operand stores its value first
    public static bool operator true(SharedGenericOperand<T> operand)
    {
        var memory = new SharedMemory<int>(32);
        if (operand.Write != 0)
        {
            memory[operand.Lane] = operand.Write;
        }

        return memory[operand.Lane] > 500;
    }

    public static bool operator false(SharedGenericOperand<T> operand)
    {
        var memory = new SharedMemory<int>(32);
        if (operand.Write != 0)
        {
            memory[operand.Lane] = operand.Write;
        }

        return memory[operand.Lane] <= 500;
    }
}

/// <summary>
/// A generic struct with one conversion from a <c>long</c> that declares a <c>SharedMemory&lt;int&gt;</c>: the use is a
/// conversion to the struct, and the struct is the result. The low five bits of the payload are the lane, the rest is
/// the value to store; a payload without a value only reads.
/// </summary>
public struct SharedGenericBox<T> where T : unmanaged
{
    public int Lane;
    public int Value;

    public static implicit operator SharedGenericBox<T>(long payload)
    {
        var memory = new SharedMemory<int>(32);
        int lane = (int)(payload & 31);
        if ((payload >> 5) != 0)
        {
            memory[lane] = (int)(payload >> 5);
        }

        return new SharedGenericBox<T> { Lane = lane, Value = memory[lane] };
    }
}

/// <summary>
/// Kernels that write through one closed type of <see cref="SharedGenericOperand{T}"/>, write through another, and read
/// back through the first. Each thread uses its own lane and a barrier separates the phases, so a kernel gives
/// <c>100 + lane</c> when each closed type keeps its own buffer, and <c>200 + lane</c> or another value when the
/// closed types share one. The variables live across the barriers, so a state machine keeps them in its context.
/// </summary>
[SkipSnapshotConsistency]
public static partial class SharedMemoryGenericOperatorKernels
{
    [GpuKernel]
    public static void ExplicitConversionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        int bad = (int)first;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        bad += (int)second;
        Gpu.SyncThreads();

        first.Write = 0;
        output[lane] = (int)first + bad;
    }

    [GpuKernel]
    public static void ImplicitConversionDeclarationKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = first;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        long other = second;
        Gpu.SyncThreads();

        first.Write = 0;
        long read = first;
        output[lane] = (int)(read + bad + other);
    }

    [GpuDeviceFunction]
    public static long Widen(long value) => value;

    [GpuDeviceFunction]
    public static long ReturnOperand(SharedGenericOperand<byte> operand)
    {
        return operand;
    }

    [GpuDeviceFunction]
    public static int CastInDeviceFunction(int lane)
    {
        var operand = new SharedGenericOperand<byte> { Lane = lane };
        return (int)operand;
    }

    [GpuKernel]
    public static void ImplicitConversionArgumentKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = Widen(first);
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        bad += Widen(second);
        Gpu.SyncThreads();

        first.Write = 0;
        output[lane] = (int)(Widen(first) + bad);
    }

    [GpuKernel]
    public static void ImplicitConversionReturnKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = ReturnOperand(first);
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        long other = second;
        Gpu.SyncThreads();

        first.Write = 0;
        output[lane] = (int)(ReturnOperand(first) + bad + other);
    }

    [GpuKernel]
    public static void ImplicitConversionOperandKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = first + 0L;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        long other = 0L + second;
        Gpu.SyncThreads();

        first.Write = 0;
        long result;
        result = first;
        output[lane] = (int)(result + bad + other);
    }

    [GpuKernel]
    public static void ConversionInDeviceFunctionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        int bad = (int)first;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        bad += (int)second;
        Gpu.SyncThreads();

        output[lane] = CastInDeviceFunction(lane) + bad;
    }

    [GpuKernel]
    public static void TwoClosedTypesInOneExpressionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        int bad = (int)first + (int)second;
        Gpu.SyncThreads();

        first.Write = 0;
        second.Write = 0;
        output[lane] = (int)first + (int)second + bad;
    }

    [GpuKernel]
    public static void CastOfCreationKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int bad = (int)new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        Gpu.SyncThreads();

        bad += (int)new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        Gpu.SyncThreads();

        output[lane] = (int)new SharedGenericOperand<byte> { Lane = lane } + bad;
    }

    [GpuKernel]
    public static void CastThroughImplicitConversionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = (long)first;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        bad += (long)second;
        Gpu.SyncThreads();

        first.Write = 0;
        output[lane] = (int)((long)first + bad);
    }

    // The first closed type stores 100 + lane (not true), the second one 1000 + lane (true); the test of the first
    // reads its own buffer
    [GpuKernel]
    public static void TruthInConditionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        bool wrote = first ? true : false;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 1000 + lane };
        bool wroteOther = second ? true : false;
        Gpu.SyncThreads();

        first.Write = 0;
        int result = 0;
        if (first)
        {
            result += 1;
        }

        if (wrote)
        {
            result += 2;
        }

        if (wroteOther)
        {
            result += 4;
        }

        output[lane] = result;
    }

    [GpuKernel]
    public static void TruthInLoopsKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        bool wrote = first ? true : false;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 1000 + lane };
        bool wroteOther = second ? true : false;
        Gpu.SyncThreads();

        first.Write = 0;
        int count = 0;
        while (first)
        {
            count++;
            if (count > 2)
            {
                break;
            }
        }

        do
        {
            count += 10;
            if (count > 40)
            {
                break;
            }
        }
        while (first);

        for (int i = 0; first; i++)
        {
            count += 100;
            if (i > 2)
            {
                break;
            }
        }

        output[lane] = count + (wrote ? 1000 : 0) + (wroteOther ? 2000 : 0);
    }

    [GpuKernel]
    public static void TruthInConditionalExpressionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        bool wrote = first ? true : false;
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 1000 + lane };
        bool wroteOther = second ? true : false;
        Gpu.SyncThreads();

        first.Write = 0;
        output[lane] = (first ? 20 : 10) + (wrote ? 1000 : 0) + (wroteOther ? 3000 : 0);
    }

    [GpuKernel]
    public static void LiftedConversionKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        SharedGenericOperand<byte>? first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long? bad = first;
        Gpu.SyncThreads();

        SharedGenericOperand<short>? second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        long? other = second;
        Gpu.SyncThreads();

        first = new SharedGenericOperand<byte> { Lane = lane };
        long? read = first;
        output[lane] = (int)(read ?? -1) + (int)(bad ?? -1) + (int)(other ?? -1);
    }

    [GpuKernel]
    public static void ParenthesizedOperandKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = new SharedGenericOperand<byte> { Lane = lane, Write = 100 + lane };
        long bad = (first);
        Gpu.SyncThreads();

        var second = new SharedGenericOperand<short> { Lane = lane, Write = 200 + lane };
        long other = ((int)(second));
        Gpu.SyncThreads();

        first.Write = 0;
        long read = (first);
        output[lane] = (int)(read + bad + other);
    }

    [GpuKernel]
    public static void ParenthesizedTruthKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var big = new SharedGenericOperand<byte> { Lane = lane, Write = 600 };
        int first = (big) ? 1 : 0;
        Gpu.SyncThreads();

        var small = new SharedGenericOperand<short> { Lane = lane, Write = 1 };
        int second = (small) ? 10 : 0;
        Gpu.SyncThreads();

        var again = new SharedGenericOperand<byte> { Lane = lane };
        int third = (again) ? 100 : 0;
        output[lane] = first + second + third;
    }

    [GpuKernel]
    public static void ConversionToTheStructKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        SharedGenericBox<byte> first = (long)(lane | ((100 + lane) << 5));
        Gpu.SyncThreads();

        SharedGenericBox<short> second = (long)(lane | ((200 + lane) << 5));
        Gpu.SyncThreads();

        // The conversion without a value reads the buffer of the first closed type
        SharedGenericBox<byte> read = (long)lane;
        output[lane] = read.Value + (first.Value - first.Value) + (second.Value - second.Value);
    }
}
