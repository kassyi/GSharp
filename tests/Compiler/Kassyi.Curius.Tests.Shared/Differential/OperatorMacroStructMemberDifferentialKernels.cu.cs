#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A value whose <c>+</c> is an operator macro: the managed path expands it, the operator body throws.</summary>
public partial struct DiffDisposeValue
{
    public int V;

    [GpuOperatorMacro(typeof(DiffDisposeValue), nameof(Add))]
    public static DiffDisposeValue operator +(DiffDisposeValue left, DiffDisposeValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref DiffDisposeValue result, DiffDisposeValue left, DiffDisposeValue right)
    {
        result.V = left.V + right.V;
    }

    /// <summary>A device function that holds an operator macro, which <c>DiffDisposeCalleeGuard.Dispose</c> calls.</summary>
    [GpuDeviceFunction]
    public static int Twice(int v)
    {
        var a = new DiffDisposeValue { V = v };
        var c = new DiffDisposeValue();
        c = a + a;
        return c.V;
    }
}

/// <summary>
/// A struct whose <c>Dispose</c> holds an operator macro and logs <c>2 * X + Calls</c>, which a mutating call in
/// the <c>using</c> body changes (a using variable is not copied).
/// </summary>
public partial struct DiffDisposeGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Calls;
    }
}

/// <summary>A <c>Dispose</c> that reads private members, which the holder class beside the struct reaches by stubs.</summary>
public struct DiffDisposePrivateGuard : IDisposable
{
    private int _x;
    private int _scale;
    private int Offset { get; set; }

    public int[] Log;
    public int Index;

    public DiffDisposePrivateGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        _x = x;
        _scale = 3;
        Offset = 4;
    }

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = _x * _scale };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Offset;
    }
}

/// <summary>A <c>Dispose</c> that calls a device function that holds an operator macro.</summary>
public struct DiffDisposeCalleeGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        Log[Index] = DiffDisposeValue.Twice(X);
    }
}

/// <summary>A <c>Dispose</c> that needs no copy: the managed path runs it as the user wrote it.</summary>
public struct DiffDisposePlainGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        Log[Index] = X + 1;
    }
}

/// <summary>A <c>Dispose</c> that is also a device function, which a <c>using</c> runs through the same copy.</summary>
public partial struct DiffDisposeAttributedGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    [GpuDeviceFunction]
    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V;
    }
}

/// <summary>An explicit interface implementation of <c>Dispose</c>, which the copy takes the same way.</summary>
public struct DiffDisposeExplicitGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    void IDisposable.Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V;
    }
}

#pragma warning disable CS8656 // The call of Bump on a copy of this is what the cases check
/// <summary>
/// A <c>readonly</c> <c>Dispose</c> that calls a member that changes the struct: C# runs that call on a copy of
/// <c>this</c>, so the log shows the value of <c>Calls</c> before the call.
/// </summary>
public partial struct DiffDisposeReadonlyGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public readonly void Dispose()
    {
        Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Calls;
    }
}
#pragma warning restore CS8656

/// <summary>
/// A <c>Dispose</c> that holds an operator macro and folds <c>2 * X + Calls</c> into the log (<c>Log * 7 + ...</c>), so
/// that the value shows how many times and in which order the resources were disposed.
/// </summary>
public partial struct DiffDisposeTraceGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = Log[Index] * 7 + c.V + Calls;
    }
}

/// <summary>
/// A <c>Dispose</c> that holds an operator macro, called by <c>using</c> in every form: the managed path calls a copy
/// of it that Curius writes beside the struct, on the variable that C# disposes.
/// </summary>
[SkipSnapshotConsistency("Verified by OperatorMacroStructMemberDifferentialTests, which compares every path with a reference")]
public static partial class OperatorMacroStructMemberDifferentialKernels
{
    public static readonly string[] LoggedColumns = ["logged_by_dispose"];

    private struct DiffDisposeNestedGuard : IDisposable
    {
        public int[] Log;
        public int Index;
        public int X;

        public void Dispose()
        {
            var a = new DiffDisposeValue { V = X };
            var c = new DiffDisposeValue();
            c = a + a;
            Log[Index] = c.V;
        }
    }

    [GpuKernel]
    public static void DisposeUsingDeclaration(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        r[tid] = -1;
        {
            using var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
            g.Bump();
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeUsingStatement(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using (var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 })
        {
            r[tid] = -7;
            g.Bump();
        }
    }

    // C# disposes a copy of the variable that using (g) names, made before the body: the call in the body is not seen
    [GpuKernel]
    public static void DisposeUsingExpression(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
        using (g)
        {
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingDeclaration(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        {
            using var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingStatement(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using (var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 })
        {
            g.Bump();
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingExpression(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
        using (g)
        {
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeDeviceFunctionMember(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeAttributedGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposePrivateMembers(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePrivateGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposeThroughDeviceFunction(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        Release(r, tid, inputs[tid] % 1000);
    }

    [GpuDeviceFunction]
    private static void Release(int[] log, int index, int x)
    {
        using var g = new DiffDisposeGuard { Log = log, Index = index, X = x };
        g.Bump();
    }

    [GpuKernel]
    public static void DisposeCallsMacroFunction(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeCalleeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeExplicitImplementation(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeExplicitGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeNestedPrivateStruct(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeNestedGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeWithoutMacro(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePlainGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    // Two resources of one declaration are disposed in the reverse order: the second logs 10000, the first logs 2 * x
    // last
    [GpuKernel]
    public static void DisposeTwoResources(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using DiffDisposeGuard first = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 },
            second = new DiffDisposeGuard { Log = r, Index = tid, X = 5000 };
    }

    // The using body returns on the even inputs: the finally still runs, and the statement after the using does not
    [GpuKernel]
    public static void DisposeReturnsFromBody(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        using (var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x })
        {
            g.Bump();
            if (x % 2 == 0)
            {
                return;
            }

            g.Bump();
        }

        r[tid] += 100000;
    }

    // Each iteration disposes its own resource; the body breaks out of the loop in the third one
    [GpuKernel]
    public static void DisposeBreaksOutOfLoop(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        for (int i = 0; i < 5; i++)
        {
            using (var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + i })
            {
                g.Bump();
                if (i == 2)
                {
                    break;
                }
            }
        }
    }

    // The odd iterations continue before they bump: the finally runs on every path of the body
    [GpuKernel]
    public static void DisposeContinuesTheLoop(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        for (int i = 0; i < 4; i++)
        {
            using var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + i };
            if (i % 2 == 1)
            {
                continue;
            }

            g.Bump();
        }
    }

    // The inner resource is disposed before the outer one
    [GpuKernel]
    public static void DisposeNestedUsings(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        using (var outer = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x })
        {
            outer.Bump();
            using (var inner = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + 1 })
            {
                inner.Bump();
                inner.Bump();
            }
        }
    }
}
