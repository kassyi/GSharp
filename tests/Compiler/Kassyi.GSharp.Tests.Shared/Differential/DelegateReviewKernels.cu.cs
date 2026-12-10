#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>Kernels of delegate forms whose value on a device path has to equal what C# computes.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    // The result of a delegate is the result type of its Invoke, not the type of the body of the lambda
    [GpuDeviceFunction]
    private static float HalfOf(Func<int, float> f, int v) => f(v) / 2;

    [GpuDeviceFunction]
    private static long TwiceOf(Func<int, long> f, int v) => f(v) * 2;

    [GpuKernel]
    public static void DelegateResultConversionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t];
        Func<int, long> wideLocal = x => x;
        Func<int, float> floatLocal = x => 3;
        Func<int, long> blockLocal = x =>
        {
            return x;
        };

        int col = t * 7;
        dst[col + 0] = (int)(HalfOf(x => 3, v) * 4);
        long twice = TwiceOf(x => x, v);
        dst[col + 1] = (int)twice;
        dst[col + 2] = (int)(twice >> 32);
        long local = wideLocal(v) * 2;
        dst[col + 3] = (int)local;
        dst[col + 4] = (int)(local >> 32);
        dst[col + 5] = (int)(floatLocal(v) / 2 * 4);
        dst[col + 6] = (int)(blockLocal(v) * 2 >> 32);
    }

    // The null of a delegate by default
    [GpuKernel]
    public static void NullDefaultLiteralKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = default;
        dst[t] = f(3);
    }

    [GpuKernel]
    public static void NullDefaultExpressionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = default(Func<int, int>);
        dst[t] = f(3);
    }

    [GpuKernel]
    public static void NullDefaultArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ApplyNullable(default, 3);
    }

    // The null delegate of a parameter that is passed by in
    [GpuDeviceFunction]
    private static int ApplyIn(in Func<int, int> f, int v) => f(v);

    [GpuKernel]
    public static void NullInArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ApplyIn(null, 3);
    }

    // f.Invoke(v), f.Invoke as a method group, an in parameter and a cast anonymous method
    [GpuKernel]
    public static void DelegateFormsKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> some = x => x + 1;
        Func<int, int> none = null;
        Func<int, int> group = some.Invoke;
        Func<int, int> cast = (Func<int, int>)delegate { return 7; };

        int col = t * 7;
        dst[col + 0] = some.Invoke(v);
        dst[col + 1] = none == null ? -1 : 0;
        dst[col + 2] = group(v);
        dst[col + 3] = group(v) + 1;
        dst[col + 4] = ApplyIn(x => x * 2, v);
        dst[col + 5] = ApplyIn(some, v);
        dst[col + 6] = cast(v) + v;
    }

    [GpuDeviceFunction]
    private static int AddPair(int x, int y) => x + y;

    [GpuDeviceFunction]
    private static int SubtractPair(int x, int y) => x - y;

    // The delegate is read where it is named, before its argument can assign it: the argument assigns the variable
    // directly, the arguments are moved into temporaries (two arguments), the call is written f.Invoke(...), and a local
    // function that the argument calls assigns it
    [GpuKernel]
    public static void DelegateOrderKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> p = Square;
        int first = p((p = Negate)(2));
        Func<int, int> q = Square;
        Func<int, int> r = Negate;
        r = Square;
        Func<int, int, int> pair = AddPair;
        int spilled = pair((pair = SubtractPair)(5, 1), pair(10, 1));
        Func<int, int, int> invoked = AddPair;
        int invokedSpilled = invoked.Invoke((invoked = SubtractPair)(5, 1), invoked(10, 1));
        Func<int, int> indirect = Square;
        int Change()
        {
            indirect = Negate;
            return 3;
        }

        int viaLocalFunction = indirect(Change());

        int col = t * 8;
        dst[col + 0] = first;
        dst[col + 1] = q(v);
        dst[col + 2] = r(v);
        dst[col + 3] = p(v);
        dst[col + 4] = spilled;
        dst[col + 5] = invokedSpilled;
        dst[col + 6] = viaLocalFunction;
        dst[col + 7] = indirect(v);
    }

    // The null delegate written with a cast, default and default(D), in a comparison and in a pattern (not only null)
    [GpuKernel]
    public static void NullFormsComparisonKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> none = null;
        Func<int, int> some = x => x + 1;

        int col = t * 9;
        dst[col + 0] = none == (Func<int, int>)null ? 1 : 0;
        dst[col + 1] = none == default ? 1 : 0;
        dst[col + 2] = default(Func<int, int>) != some ? 1 : 0;
        dst[col + 3] = some == default(Func<int, int>) ? 1 : 0;
        dst[col + 4] = none is (Func<int, int>)null ? 1 : 0;
        dst[col + 5] = some is not default(Func<int, int>) ? 1 : 0;
        dst[col + 6] = (Func<int, int>)null == none ? 1 : 0;
        dst[col + 7] = some != (Func<int, int>)null ? 1 : 0;
        dst[col + 8] = some(v);
    }

    [GpuDeviceFunction]
    private static int Twice(this int x) => x * 2;

    [GpuDeviceFunction]
    private static int Thrice(this int x) => x * 3;

    // A variable that holds only static methods takes another one, also when its first value is a choice of methods
    // (c ? Square : Negate) or the extension method of a class named through its type
    [GpuKernel]
    public static void StaticMethodValuesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> picked = v > 0 ? Square : Negate;
        int before = picked(v);
        picked = v % 2 == 0 ? Negate : Square;
        Func<int, int> extension = DelegateEmissionDifferentialKernels.Twice;
        int twice = extension(v);
        extension = DelegateEmissionDifferentialKernels.Thrice;

        int col = t * 4;
        dst[col + 0] = before;
        dst[col + 1] = picked(v);
        dst[col + 2] = twice;
        dst[col + 3] = extension(v);
    }

    [GpuDeviceFunction]
    private static float HalfOfThree(Func<float, float> f) => f(3);

    // The parameter of a lambda has the type of the Invoke of its delegate: x / 2 divides floats, and x << 40 shifts a long,
    // although the argument written at the call is an int
    [GpuKernel]
    public static void LambdaParameterTypeKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<float, float> half = x => x / 2;
        Func<long, long> shifted = x => x << 40;
        Func<int, int> sum = (x) => x + v;
        int col = t * 4;
        dst[col + 0] = (int)(half(3) * 4);
        dst[col + 1] = (int)(HalfOfThree(x => x / 2) * 4);
        dst[col + 2] = (int)(shifted(1) >> 40);
        dst[col + 3] = sum(1);
    }

    [GpuDeviceFunction]
    private static int ReadAfterChange(in Func<int, int> d, Action change)
    {
        change();
        return d(2);
    }

    // An in argument written as an assignment is a value: the callee reads the delegate that the assignment gave, not the
    // variable that the callee's own call then writes
    [GpuKernel]
    public static void InArgumentValueKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> f = Negate;
        Action change = () => f = Negate;
        int col = t * 2;
        dst[col + 0] = ReadAfterChange((f = Square), change);
        dst[col + 1] = f(v);
    }

    // s.Shifted(v) reads the property and calls the delegate it gives, not s itself; a property named Invoke is a
    // property too
    [GpuKernel]
    public static void DelegatePropertyCallKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        DelegatePropertyHolder holder = default;
        holder.Offset = v;
        int col = t * 3;
        dst[col + 0] = holder.Shifted(v);
        dst[col + 1] = holder.Invoke(v);
        dst[col + 2] = holder.Offset;
    }

    [GpuDeviceFunction]
    private static int MeasureInDeviceFunction(int v)
    {
        StringMeasure measure = s => s.Length + v;
        return measure("abcd");
    }

    // A lambda whose parameter is a string without a written type takes the string of a device function parameter
    [GpuKernel]
    public static void StringParameterDelegateKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        StringMeasure measure = s => s.Length * 2;
        Func<string, int> viaFunc = s => s.Length + v;
        int col = t * 3;
        dst[col + 0] = measure("abc");
        dst[col + 1] = viaFunc("hello");
        dst[col + 2] = MeasureInDeviceFunction(v);
    }

    // A lambda that returns a copy of a closure made outside it (directly, and through its Invoke method group): the copy
    // keeps only what outlives the call
    [GpuKernel]
    public static void OuterClosureCopyKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> existing = x => x + v;
        Func<int, Func<int, int>> make = k => { var copy = existing; return copy; };
        Func<int, Func<int, int>> viaInvoke = k => { Func<int, int> copy = existing.Invoke; return copy; };
        int col = t * 2;
        dst[col + 0] = make(1)(2);
        dst[col + 1] = viaInvoke(1)(3);
    }
}

/// <summary>A struct whose properties hold delegates.</summary>
public struct DelegatePropertyHolder
{
    public int Offset;

    public Func<int, int> Shifted => x => x + 1;

    public Func<int, int> Invoke => x => x * 3;
}

/// <summary>A delegate type of the user that takes a string.</summary>
public delegate int StringMeasure(string s);
