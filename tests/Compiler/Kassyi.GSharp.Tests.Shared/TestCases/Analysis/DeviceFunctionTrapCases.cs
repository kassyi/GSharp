#nullable enable
using Kassyi.GSharp.Core;

namespace TrapCases;

public struct Counter
{
    public int Value;

    public Counter(int start)
    {
        Value = start;
    }

    public int Peek() => Value;
}

public struct Divided
{
    public int Value;

    public Divided(int total, int parts)
    {
        Value = total / parts;
    }
}

public struct Chained
{
    public int Value;

    public Chained(int total, int parts)
    {
        Value = total / parts;
    }

    // Throws only through the constructor it chains to
    public Chained(int total) : this(total, total)
    {
    }
}

public struct Seeded(int seed, int parts)
{
    public int X = seed / parts;
}

public struct StaticValues
{
    // A static property with a body runs its getter
    public static int Bad
    {
        get { throw null; }
    }

    public static int Constant => 5;
}

// A user-defined conversion runs its operator, which may throw
public struct Celsius
{
    public int V;

    public static implicit operator int(Celsius c) => checked(c.V * 1000);

    // The conversion at the root of the initializer runs when the struct is made
    public int Converted = default(Celsius);

    public Celsius()
    {
    }
}

public static class Traps
{
    // --- Cannot throw ---

    [GpuDeviceFunction]
    public static int Square(int x) => x * x;

    [GpuDeviceFunction]
    public static int LocalsOnly(int x)
    {
        int sum = 0;
        for (int i = 0; i < x; i++)
        {
            sum += i;
        }

        return sum;
    }

    [GpuDeviceFunction]
    public static int CallsQuiet(int x) => Square(x) + Square(x + 1);

    [GpuDeviceFunction]
    public static int CallsQuietTwice(int x) => CallsQuiet(x) + Square(x);

    [GpuDeviceFunction]
    public static int DivideByConstant(int x) => x / 4;

    [GpuDeviceFunction]
    public static int Branches(int x)
    {
        switch (x)
        {
            case 0:
                return 1;
            default:
                return x > 0 ? x : -x;
        }
    }

    [GpuDeviceFunction]
    public static int SwitchWithDiscard(int x) => x switch { 0 => 1, 1 => 2, _ => 3 };

    [GpuDeviceFunction]
    public static float Root(float x) => System.MathF.Sqrt(x);

    [GpuDeviceFunction]
    public static int Barrier(int x)
    {
        Gpu.SyncThreads();
        return x;
    }

    [GpuDeviceFunction]
    public static int Atomic(ref int total) => Gpu.AtomicAdd(ref total, 1);

    [GpuDeviceFunction]
    public static int LambdaNotCalled(int x)
    {
        System.Func<int, int> add = v => v + x;
        return x;
    }

    [GpuDeviceFunction]
    public static int LocalFunction(int x)
    {
        int Twice(int v) => v * 2;
        return Twice(x);
    }

    // --- May throw ---

    [GpuDeviceFunction]
    public static int DivideByVariable(int x, int y) => x / y;

    [GpuDeviceFunction]
    public static int ReadsElement(int[] data, int index) => data[index];

    // A throw alone: the null converts to the exception without any check of its own
    [GpuDeviceFunction]
    public static int Throws(int x)
    {
        if (x < 0)
        {
            throw null;
        }

        return x;
    }

    [GpuDeviceFunction]
    public static int ThrowExpression(int? x) => x ?? throw null;

    [GpuDeviceFunction]
    public static int ReadsNullableValue(int? value) => value.Value;

    [GpuDeviceFunction]
    public static int UnwrapsNullable(int? value) => (int)value;

    [GpuDeviceFunction]
    public static int CallsThrower(int x, int y) => DivideByVariable(x, y) + 1;

    [GpuDeviceFunction]
    public static int CallsCallsThrower(int x, int y) => CallsThrower(x, y) + Square(x);

    [GpuDeviceFunction]
    public static int Ping(int x) => x <= 0 ? 0 : Pong(x - 1);

    [GpuDeviceFunction]
    public static int Pong(int x) => x <= 0 ? 0 : Ping(x - 1);

    [GpuDeviceFunction]
    public static int LambdaThrows(int d)
    {
        System.Func<int, int> divide = v => v / d;
        return d;
    }

    [GpuDeviceFunction]
    public static int LocalFunctionThrows(int x, int d)
    {
        int Divide(int v) => v / d;
        return Divide(x);
    }

    [GpuDeviceFunction]
    public static int SwitchWithoutDiscard(int x) => x switch { 0 => 1, 1 => 2 };

    // The implicit conversion is the root of the expression body, not a child of it
    [GpuDeviceFunction]
    public static int ConvertsAtTheRoot(Celsius c) => c;

    [GpuDeviceFunction]
    public static int ConvertsInAReturn(Celsius c)
    {
        return c;
    }

    // ?? converts the value of a Celsius? with the operator
    [GpuDeviceFunction]
    public static int CoalescesThroughTheOperator(Celsius? c) => c ?? 5;

    // Each element is narrowed to int in a checked context, which throws for a value out of range
    [GpuDeviceFunction]
    public static int NarrowsEachElement(long[] data)
    {
        int total = 0;
        checked
        {
            // ^ cannot overflow: the conversion of the element is the only check
            foreach (int value in data)
            {
                total ^= value;
            }
        }

        return total;
    }

    // Each element is widened to long, which raises nothing
    [GpuDeviceFunction]
    public static long WidensEachElement(int[] data)
    {
        long total = 0;
        foreach (long value in data)
        {
            total += value;
        }

        return total;
    }

    // The array is non-nullable: the call checks it, so reading it raises nothing here
    [GpuDeviceFunction]
    public static int Sum(int[] data)
    {
        int total = 0;
        foreach (var value in data)
        {
            total += value;
        }

        return total;
    }

    [GpuDeviceFunction]
    public static int SumOfNullable(int[]? data)
    {
        int total = 0;
        foreach (var value in data!)
        {
            total += value;
        }

        return total;
    }

    [GpuDeviceFunction]
    public static int AbsOfInteger(int x) => System.Math.Abs(x);

    // A member read through a reference that may be null raises NullReferenceException in C#
    [GpuDeviceFunction]
    public static int ReadsStringLength(string text) => text.Length;

    [GpuDeviceFunction]
    public static int ReadsOptionalStringLength(string? text) => text.Length;

    // A string literal is not null
    [GpuDeviceFunction]
    public static int ReadsLiteralLength() => "abc".Length;

    // Clamp throws ArgumentException when min is greater than max
    [GpuDeviceFunction]
    public static double Clamped(double x, double min, double max) => System.Math.Clamp(x, min, max);

    [GpuDeviceFunction]
    public static float ClampedFloat(float x) => float.Clamp(x, 0f, 1f);

    [GpuDeviceFunction]
    public static int ReadsBadStatic() => StaticValues.Bad;

    [GpuDeviceFunction]
    public static int ReadsConstantStatic() => StaticValues.Constant;

    // The function cannot throw: a call checks the array it is given (G# checks it earlier than C#)
    [GpuDeviceFunction]
    public static int IgnoresArray(int[] data) => 0;
}
