using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public class DelegateFormsClass
{
}

public delegate int DelegateOnDerived(DelegateFormsClass value);

public interface IDelegateFoo
{
}

public struct DelegateHolder
{
    public Func<int, int> Callback;
}

// GSH0003: the delegate forms that the device cannot represent and that the other case files do not hold
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationFormsKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuDeviceFunction]
    private static int Negate(int x) => -x;

    [GpuDeviceFunction]
    private static int Sum(Func<int, int>[] functions) => functions.Length;

    [GpuDeviceFunction]
    private static Func<int, int> Make(int k) => Square;

    [GpuDeviceFunction]
    private static void Fill(out Func<int, int> target) => target = Square;

    [GpuKernel]
    public static void CoalesceAssignKernel(int[] dst)
    {
        Func<int, int> p = Square;
        p ??= Negate;
        dst[0] = p(1);
    }

    [GpuKernel]
    public static void SwitchKernel(int[] dst, int k)
    {
        Func<int, int> mixed = k switch { 0 => Square, _ => x => x };
        Func<int, int> groups = k switch { 0 => Square, _ => Negate };
        dst[0] = mixed(1) + groups(2);
    }

    [GpuKernel]
    public static void ArraysKernel(int[] dst)
    {
        dst[0] = Sum(new Func<int, int>[] { Square });
        dst[1] = Sum(new[] { Square, Negate });
        dst[2] = Sum([Square, Negate]);
    }

    [GpuKernel]
    public static void ClassKernel(int[] dst)
    {
        DelegateOnDerived own = d => 1;
        Func<DelegateFormsClass[], int> arrayOfClass = a => 1;
        Func<IDelegateFoo, int> interfaceArgument = f => 1;
        var natural = (DelegateFormsClass d) => 1;
        dst[0] = own == null || arrayOfClass == null || interfaceArgument == null || natural == null ? 1 : 0;
    }

    [GpuKernel]
    public static void InvokeGroupKernel(int[] dst)
    {
        Func<int, int> some = x => x + 1;
        Func<int, int> maybe = x => x + 2;
        maybe = Square;
        Func<int, int> fine = some.Invoke;
        Func<int, int> notFine = maybe.Invoke;
        dst[0] = fine(1) + notFine(2);
    }

    [GpuKernel]
    public static void LambdaReturningLambdaKernel(int[] dst)
    {
        Func<int, Func<int, int>> adder = k => x => x + k;
        Func<int, Func<int, int>> groups = k => Square;
        dst[0] = adder(1)(2) + groups(3)(4);
    }

    [GpuKernel]
    public static void NullOfDelegateResultKernel(int[] dst)
    {
        Func<int, Func<int, int>> none = null;
        dst[0] = none == null ? 1 : 0;
    }

    [GpuKernel]
    public static void ReassignedFormsKernel(int[] dst, int k)
    {
        int Local(int x) => x + 1;
        int OtherLocal(int x) => x + 2;
        Func<int, int> local = Local;
        local = OtherLocal;
        DelegateHolder holder = default;
        Func<int, int> mixed = k > 0 ? Square : (x => x);
        dst[0] = local(1) + mixed(2) + holder.Callback(3) + Make(1)(2);
        Fill(out var filled);
        dst[1] = filled(1);
    }

    [GpuKernel]
    public static void MulticastKernel(int[] dst)
    {
        Action<int> a = x => dst[0] += x;
        a += x => dst[1] += x;
        a(1);
    }

    // A variable that holds a static method takes an instance method of a struct: the closure of an instance method group
    // has a type of its own
    [GpuKernel]
    public static void InstanceGroupKernel(int[] dst)
    {
        DelegateInstanceHolder instance = default;
        Func<int, int> f = Square;
        f = instance.Add;
        dst[0] = f(1);
    }

    // A record class is a class: the one diagnostic at its type argument is the delegate rule's, not another rule's too
    [GpuKernel]
    public static void RecordClassKernel(int[] dst)
    {
        Func<DelegateFormsRecord, int> f = r => 1;
        dst[0] = 0;
    }
}

public record class DelegateFormsRecord(int Value);

public struct DelegateInstanceHolder
{
    public int Add(int x) => x + 1;
}

public delegate int DelegateOnClassGeneric<T>(DelegateFormsClass value, T x);

// GSH0003 forms that a first version of the rules missed: a closure returned through a local or a cast, a class in the
// signature of a generic delegate type of the user, a span of delegates
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationMissedFormsKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuKernel]
    public static void ClosureReturnedKernel(int[] dst)
    {
        Func<int, Func<int, int>> viaLocal = k => { Func<int, int> inner = x => x + k; return inner; };
        Func<int, Func<int, int>> viaCast = k => (Func<int, int>)(x => x + k);
        Func<int, Func<int, int>> viaGroupLocal = k => { Func<int, int> group = Square; return group; };
        dst[0] = viaLocal(1)(2) + viaCast(1)(2) + viaGroupLocal(1)(2);
    }

    [GpuKernel]
    public static void GenericDelegateClassKernel(int[] dst)
    {
        DelegateOnClassGeneric<int> own = (r, x) => x;
        dst[0] = own == null ? 1 : 0;
    }

    [GpuKernel]
    public static void SpanOfDelegatesKernel(int[] dst)
    {
        Span<Func<int, int>> functions = [Square, Square];
        ReadOnlySpan<Func<int, int>> readOnly = [Square];
        dst[0] = functions.Length + readOnly.Length;
    }
}
