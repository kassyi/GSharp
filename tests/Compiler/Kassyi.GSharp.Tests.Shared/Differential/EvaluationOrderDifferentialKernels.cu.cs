#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct with a field, as an element of an array.</summary>
public struct EvalOrderHolder
{
    public int X;
}

/// <summary>
/// Forms whose result depends on the order in which C# evaluates a target, a value and a check: a compound assignment
/// that reads its target before its value writes it, a target index that the value changes, a <c>ref</c> parameter
/// that names the same variable twice, and a check that may throw beside another. Each device function holds one form
/// and each kernel calls it once on one thread and writes the result to <c>o</c>, so the C# of the device function
/// alone defines the result.
/// </summary>
#pragma warning disable CS8602, CS8604 // C#: NullReferenceException on a null array, which the tests check
#pragma warning disable CS0675, CS1717, IDE0054, IDE0059 // The forms below write their target twice on purpose
public static partial class EvaluationOrderDifferentialKernels
{
    // A signed >>>= : the shift is logical, the count is masked to five bits
    [GpuDeviceFunction]
    private static int SignedUnsignedShiftAssign(int x)
    {
        x >>>= 1;
        return x;
    }

    [GpuKernel]
    public static void SignedUnsignedShiftAssignKernel(int[] o, int x) => o[0] = SignedUnsignedShiftAssign(x);

    [GpuDeviceFunction]
    private static int ElementUnsignedShiftAssign(int[] a, int n)
    {
        a[0] >>>= n;
        return a[0];
    }

    [GpuKernel]
    public static void ElementUnsignedShiftAssignKernel(int[] o, int[] a, int n) =>
        o[0] = ElementUnsignedShiftAssign(a, n);

    // The value writes the target: the target is read before the value runs
    [GpuDeviceFunction]
    private static int CompoundValueWritesTarget(double d)
    {
        d += (d = 2.0);
        return (int)d;
    }

    [GpuKernel]
    public static void CompoundValueWritesTargetKernel(int[] o, double d) => o[0] = CompoundValueWritesTarget(d);

    // a and b name the same array
    [GpuDeviceFunction]
    private static int AliasedArrays(int[] a, int[] b, int k)
    {
        a[k] += (b[k] = 5);
        return a[k];
    }

    [GpuKernel]
    public static void AliasedArraysKernel(int[] o, int[] a, int k) => o[0] = AliasedArrays(a, a, k);

    [GpuDeviceFunction]
    private static int SelfIncrementInValue(int x)
    {
        x += x++;
        return x;
    }

    [GpuKernel]
    public static void SelfIncrementInValueKernel(int[] o, int x) => o[0] = SelfIncrementInValue(x);

    // The target element is chosen by k before the value changes k
    [GpuDeviceFunction]
    private static int ElementThenIndexWrite(int[] a, int k)
    {
        a[k] = k++;
        return a[0] * 100 + a[1] * 10 + k;
    }

    [GpuKernel]
    public static void ElementThenIndexWriteKernel(int[] o, int[] a, int k) => o[0] = ElementThenIndexWrite(a, k);

    [GpuDeviceFunction]
    private static int FieldOfElementThenIndexWrite(EvalOrderHolder[] a, int k)
    {
        a[k].X = k++;
        return a[0].X * 100 + a[1].X * 10 + k;
    }

    [GpuKernel]
    public static void FieldOfElementThenIndexWriteKernel(int[] o, EvalOrderHolder[] a, int k) =>
        o[0] = FieldOfElementThenIndexWrite(a, k);

    [GpuDeviceFunction]
    private static int ShiftCountWritesTarget(int x)
    {
        x <<= (x = 1);
        return x;
    }

    [GpuKernel]
    public static void ShiftCountWritesTargetKernel(int[] o, int x) => o[0] = ShiftCountWritesTarget(x);

    [GpuDeviceFunction]
    private static bool LogicalAndAssignWritesTarget(bool flag)
    {
        flag &= (flag = true);
        return flag;
    }

    [GpuKernel]
    public static void LogicalAndAssignWritesTargetKernel(int[] o, int flag) =>
        o[0] = LogicalAndAssignWritesTarget(flag != 0) ? 1 : 0;

    // Two ref parameters that name the same variable
    [GpuDeviceFunction]
    private static int RefAlias(ref int r, ref int q) => r++ + q;

    [GpuKernel]
    public static void RefAliasKernel(int[] o, int x)
    {
        int v = x;
        o[0] = RefAlias(ref v, ref v);
        o[1] = v;
    }

    // A ref parameter that names an element of the array the value writes
    [GpuDeviceFunction]
    private static int RefCompound(ref int r, int[] a)
    {
        r += (a[0] = 5);
        return r;
    }

    [GpuKernel]
    public static void RefCompoundKernel(int[] o, int[] a) => o[0] = RefCompound(ref a[0], a);

    // --- Where C# checks: the left operand first ---

    [GpuDeviceFunction]
    private static int NestedDivision(int x, int y) => (x / y) / (y / x);

    [GpuKernel]
    public static void NestedDivisionKernel(int[] o, int x, int y) => o[0] = NestedDivision(x, y);

    // A compound assignment reads its element, with the null check of the array, before it runs its value
    [GpuDeviceFunction]
    private static int ElementThenDivision(int[]? a, int i, int x, int y)
    {
        a[i] += x / y;
        return a[i];
    }

    [GpuKernel]
    public static void ElementThenDivisionKernel(int[] o, int[]? a, int i, int x, int y) =>
        o[0] = ElementThenDivision(a, i, x, y);

    // A simple assignment to a field of an element checks the element, with the null check of the array, before it runs
    // its value
    [GpuDeviceFunction]
    private static int FieldOfElementThenDivision(EvalOrderHolder[]? a, int i, int x, int y)
    {
        a[i].X = x / y;
        return a[i].X;
    }

    [GpuKernel]
    public static void FieldOfElementThenDivisionKernel(int[] o, EvalOrderHolder[]? a, int i, int x, int y) =>
        o[0] = FieldOfElementThenDivision(a, i, x, y);

    // --- Where C# checks: a null array and a division by zero in one expression ---

    [GpuDeviceFunction]
    private static int NullThenDivide(int[]? a, int x, int y) => a[0] / (x / y);

    [GpuKernel]
    public static void NullThenDivideKernel(int[] o, int[]? a, int x, int y) => o[0] = NullThenDivide(a, x, y);

    [GpuDeviceFunction]
    private static int DivideThenNull(int[]? a, int x, int y) => (x / y) + a[0];

    [GpuKernel]
    public static void DivideThenNullKernel(int[] o, int[]? a, int x, int y) => o[0] = DivideThenNull(a, x, y);

    // An element read checks what its array expression reads before its index runs
    [GpuDeviceFunction]
    private static int CheckedArrayThenDivision(int[]? c, int[]? a, int x, int y) => (c[0] > 0 ? a : c)[x / y];

    [GpuKernel]
    public static void CheckedArrayThenDivisionKernel(int[] o, int[]? c, int[]? a, int x, int y) =>
        o[0] = CheckedArrayThenDivision(c, a, x, y);

    // A simple assignment to an element stores after its value: the division throws before the null check of the array
    [GpuDeviceFunction]
    private static int NullElementDivide(int[]? a, int i, int x, int y)
    {
        a[i] = x / y;
        return 0;
    }

    [GpuKernel]
    public static void NullElementDivideKernel(int[] o, int[]? a, int i, int x, int y) =>
        o[0] = NullElementDivide(a, i, x, y);

    // --- The index of a compound assignment moves on once, and the value sees the move ---

    // a and b name the same array
    [GpuDeviceFunction]
    private static int AliasedSequence(int[] a, int[] b, int k)
    {
        a[k++] += (b[0] = 5);
        return a[0];
    }

    [GpuKernel]
    public static void AliasedSequenceKernel(int[] o, int[] a, int k) => o[0] = AliasedSequence(a, a, k);

    [GpuDeviceFunction]
    private static int PostIncrementAssign(int t)
    {
        int u;
        u = t++;
        return u * 10 + t;
    }

    [GpuKernel]
    public static void PostIncrementAssignKernel(int[] o, int t) => o[0] = PostIncrementAssign(t);

    [GpuDeviceFunction]
    private static int WideIndexWrite(int[] a, ulong j)
    {
        a[j++] = (int)j;
        return a[0];
    }

    [GpuKernel]
    public static void WideIndexWriteKernel(int[] o, int[] a, ulong j) => o[0] = WideIndexWrite(a, j);

    [GpuDeviceFunction]
    private static int WideIndexCompound(int[] a, ulong j)
    {
        a[j++] += 3;
        return a[0] * 10 + (int)j;
    }

    [GpuKernel]
    public static void WideIndexCompoundKernel(int[] o, int[] a, ulong j) => o[0] = WideIndexCompound(a, j);

    [GpuDeviceFunction]
    private static double TargetWritesValueReads(double[] d, int k)
    {
        d[k++] += k;
        return d[0] * 10 + k;
    }

    [GpuKernel]
    public static void TargetWritesValueReadsKernel(int[] o, double[] d, int k) =>
        o[0] = (int)TargetWritesValueReads(d, k);

    [GpuDeviceFunction]
    private static int ValueWritesIndex(int[] a, int k)
    {
        a[k] += k++;
        return a[0] * 1000 + a[1] * 100 + a[2] * 10 + k;
    }

    [GpuKernel]
    public static void ValueWritesIndexKernel(int[] o, int[] a, int k) => o[0] = ValueWritesIndex(a, k);

    // Writes the element the target names and returns 1
    [GpuDeviceFunction]
    private static int Bump(int[] a)
    {
        a[0] = 5;
        return 1;
    }

    [GpuDeviceFunction]
    private static int CallWritesTarget(int[] a)
    {
        a[0] += Bump(a);
        return a[0];
    }

    [GpuKernel]
    public static void CallWritesTargetKernel(int[] o, int[] a) => o[0] = CallWritesTarget(a);

    [GpuDeviceFunction]
    private static int ElementShiftCountWritesIndex(int[] a, int k)
    {
        a[k] >>>= (k = 1);
        return a[0];
    }

    [GpuKernel]
    public static void ElementShiftCountWritesIndexKernel(int[] o, int[] a, int k) =>
        o[0] = ElementShiftCountWritesIndex(a, k);

    // The index expression of the target runs once
    [GpuDeviceFunction]
    private static int IndexOfIndexOnce(int[] a, int[] b, int k, int x)
    {
        a[b[k++]] += x;
        return k;
    }

    [GpuKernel]
    public static void IndexOfIndexOnceKernel(int[] o, int[] a, int[] b, int k, int x) =>
        o[0] = IndexOfIndexOnce(a, b, k, x);

    // An in parameter and a ref parameter that name the same variable
    [GpuDeviceFunction]
    private static int InThenRef(in int q, ref int r)
    {
        r++;
        return q;
    }

    [GpuKernel]
    public static void InThenRefKernel(int[] o, int x)
    {
        int v = x;
        o[0] = InThenRef(in v, ref v);
        o[1] = v;
    }

    // short s++ wraps at 32767
    [GpuDeviceFunction]
    private static int NarrowIncrement()
    {
        short s = 32767;
        int u = s++;
        return u - s;
    }

    [GpuKernel]
    public static void NarrowIncrementKernel(int[] o) => o[0] = NarrowIncrement();

    // 130 post-increments added in a chain: each + sequences its operands, and the chain must not nest one C++ lambda
    // per operator
    [GpuDeviceFunction]
    private static int LongIncrementChain(int x)
    {
        return
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ +
        x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++ + x++;
    }

    [GpuKernel]
    public static void LongIncrementChainKernel(int[] o, int x) => o[0] = LongIncrementChain(x);

    // Both operands of the outer + are sequenced additions
    [GpuDeviceFunction]
    private static int IncrementOnTheRight(int x) => x++ + (x++ + x++);

    [GpuKernel]
    public static void IncrementOnTheRightKernel(int[] o, int x) => o[0] = IncrementOnTheRight(x);

    // A chain of double remainders (fmod) whose operands change d; the last operand is read after the other two
    [GpuDeviceFunction]
    private static int RemainderChain(double d) => (int)((d += 100.0) % (d -= 90.0) % (d -= 14.0));

    [GpuKernel]
    public static void RemainderChainKernel(int[] o, double d) => o[0] = RemainderChain(d);

    // A chain of int divisions (helper calls) whose operands change x; the last operand is read after the other two
    [GpuDeviceFunction]
    private static int DivisionChain(int x) => (x += 1000) / (x -= 990) / (x -= 2);

    [GpuKernel]
    public static void DivisionChainKernel(int[] o, int x) => o[0] = DivisionChain(x);

    // Subtraction does not commute, so an operand declared out of order changes the value
    [GpuDeviceFunction]
    private static int DecrementChain(int x) => x++ - x++ - x++;

    [GpuKernel]
    public static void DecrementChainKernel(int[] o, int x) => o[0] = DecrementChain(x);

    [GpuDeviceFunction]
    private static int DecrementOnTheRight(int x) => x++ - (x++ - x++);

    [GpuKernel]
    public static void DecrementOnTheRightKernel(int[] o, int x) => o[0] = DecrementOnTheRight(x);

    // 130 post-increments joined by alternating - and +: a left chain whose value depends on the order
    [GpuDeviceFunction]
    private static int LongAlternatingChain(int x)
    {
        return
        x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++
        + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++ + x++ - x++;
    }

    [GpuKernel]
    public static void LongAlternatingChainKernel(int[] o, int x) => o[0] = LongAlternatingChain(x);

    // Parentheses around the element change nothing: the division still throws before the null check of the array
    [GpuDeviceFunction]
    private static int ParenthesizedNullElementDivide(int[]? a, int i, int x, int y)
    {
        (a[i]) = x / y;
        return 0;
    }

    [GpuKernel]
    public static void ParenthesizedNullElementDivideKernel(int[] o, int[]? a, int i, int x, int y) =>
        o[0] = ParenthesizedNullElementDivide(a, i, x, y);

    [GpuDeviceFunction]
    private static int ElementPlusThrowingConversion(int[]? a, int i, int y)
    {
        var w = new ThrowingConversionWrap { V = y };
        return a[i] + w;
    }

    [GpuKernel]
    public static void ElementPlusThrowingConversionKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = ElementPlusThrowingConversion(a, i, y);

    [GpuDeviceFunction]
    private static int ThrowingConversionPlusElement(int[]? a, int i, int y)
    {
        var w = new ThrowingConversionWrap { V = y };
        return w + a[i];
    }

    [GpuKernel]
    public static void ThrowingConversionPlusElementKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = ThrowingConversionPlusElement(a, i, y);

    [GpuDeviceFunction]
    private static int AddArguments(int x, int y) => x + y;

    // C# evaluates the arguments of a call from left to right, so the earlier argument's check fails first
    [GpuDeviceFunction]
    private static int CallWithElementThenDivision(int[]? a, int i, int y) => AddArguments(a[i], 100 / y);

    [GpuKernel]
    public static void CallWithElementThenDivisionKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = CallWithElementThenDivision(a, i, y);

    [GpuDeviceFunction]
    private static int CallWithDivisionThenElement(int[]? a, int i, int y) => AddArguments(100 / y, a[i]);

    [GpuKernel]
    public static void CallWithDivisionThenElementKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = CallWithDivisionThenElement(a, i, y);

    [GpuDeviceFunction]
    private static int CallWithElementThenThrowingConversion(int[]? a, int i, int y)
    {
        var w = new ThrowingConversionWrap { V = y };
        return AddArguments(a[i], w);
    }

    [GpuKernel]
    public static void CallWithElementThenThrowingConversionKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = CallWithElementThenThrowingConversion(a, i, y);

    // The inner operator macro is computed before the outer call, but the outer left operand comes first in C#, so its
    // check fails before the division of the inner one
    [GpuDeviceFunction]
    private static int MacroWithElementThenNestedDivision(int[]? a, int i, int y)
    {
        var b = new InValue(3);
        var s = new InValue(0);
        s = new InValue(a[i]) + (b + new InValue(100 / y));
        return s.V;
    }

    [GpuKernel]
    public static void MacroWithElementThenNestedDivisionKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = MacroWithElementThenNestedDivision(a, i, y);

    // An operand without a type of its own (a conditional of two default literals) that runs a check before an inner
    // operator macro that runs one as well
    [GpuKernel]
    public static void MacroDefaultConditionalThenNestedDivisionKernel(int[] o, int[]? a, int y)
    {
        var b = new InValue(3);
        var s = new InValue(0);
        s = (a[0] > 0 ? default : default) + (b + new InValue(100 / y));
        o[0] = s.V;
    }
}

public struct ThrowingConversionWrap
{
    public int V;

    public static implicit operator int(ThrowingConversionWrap w) => 100 / w.V;
}
