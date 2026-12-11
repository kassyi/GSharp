// The body of each method of Traps is the expression that ExpressionTrapsTests classifies; the bodies of Chains are the
// fused StackLinq chains whose range stages it counts
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace ExpressionTrapCases;

public struct Pair
{
    public int X;

    public int Sum => X + 1;
}

public struct Statics
{
    public static int Bad
    {
        get { throw null; }
    }
}

public struct ThrowingWrap
{
    public int V;

    public static implicit operator int(ThrowingWrap t) => 10 / t.V;
}

public static class Traps
{
    public static int RootUserConversion(ThrowingWrap t) => t;

    // The user-defined conversion to int, then the implicit wrap into int?, both with the syntax of t
    public static int? NullableRootUserConversion(ThrowingWrap t) => t;

    // The user-defined int[] -> Memory<int>, then the wrap into Memory<int>?
    public static System.Memory<int>? NullableWrapOfArray(int[] data) => data;

    private static int Twice(int x) => x * 2;

    [GpuDeviceFunction]
    private static int Quiet(int x) => x * 2;

    [GpuDeviceFunction]
    private static int Divide(int a, int b) => a / b;

    // --- Trap free ---

    public static int Arithmetic(int x) => (x + 1) * 3 - (x >> 2) ^ ~x;

    public static int ConstantDivisor(int x) => x / 2 + x % 7;

    public static long ConstantLongDivisor(long x) => x / 3L;

    public static float FloatDivision(float x, float y) => x / y;

    public static double FloatMath(double x) => System.Math.Sqrt(x) + System.Math.Max(x, 1.0);

    public static int Conversion(double x) => (int)x;

    public static int Choice(int x) => x > 0 ? x : -x;

    public static int Field(Pair p) => p.X;

    public static int SpanLength(System.Span<int> data) => data.Length;

    // A string literal is not null
    public static int LiteralLength() => "abc".Length;

    public static int Increment(int x) => x++;

    public static int Assignment(int x) => x = 3;

    public static int CompoundAddition(int x) => x += 3;

    // Creating a lambda raises nothing, whatever its body does
    public static System.Func<int, int> Lambda(int x) => y => 10 / y;

    // --- May trap ---

    // NullReferenceException for a null array
    public static int Length(int[] data) => data.Length;

    public static int NullableValue(int? x) => (int)x;

    public static int CompoundDivision(int x, int y) => x /= y;

    public static int VariableDivisor(int x) => 10 / x;

    public static int VariableRemainder(int x, int y) => x % y;

    public static int MinusOneDivisor(int x) => x / -1;

    public static int ComputedDivisor(int x) => x / (x - x);

    public static int Element(int[] table, int x) => table[x];

    public static int CheckedAdd(int x) => checked(x + 1);

    public static int CheckedConversion(long x) => checked((int)x);

    public static int Call(int x) => Twice(x);

    public static int CallOfFunctionThatCannotThrow(int x) => Quiet(x) + Quiet(x + 1);

    public static int CallOfFunctionThatMayThrow(int a, int b) => Divide(a, b);

    public static int IntegerMath(int x) => System.Math.Abs(x);

    public static int ComputedProperty(Pair p) => p.Sum;

    // NullReferenceException for a null string
    public static int StringLength(string text) => text.Length;

    // Clamp throws ArgumentException when min is greater than max
    public static double ClampedValue(double x) => System.Math.Clamp(x, 0.0, 1.0);

    // A static property with a body runs its getter
    public static int StaticComputedProperty() => Statics.Bad;

    public static int Throw(int x) => x > 0 ? x : throw new System.InvalidOperationException();
}

public static class Chains
{
    public static int PureSelectThenSkip(int[] data) => data.AsStackEnumerable().Select(x => x / 2).Skip(1).Sum();

    public static int DividingSelectThenSkip(int[] data) => data.AsStackEnumerable().Select(x => 10 / x).Skip(1).Sum();

    public static int IndexingSelectThenSkip(int[] data, int[] table) =>
        data.AsStackEnumerable().Select(x => table[x]).Skip(1).Sum();
}
