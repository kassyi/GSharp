using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

/// <summary>A resource whose <c>Dispose</c> writes its id, so that the kernels below have a guard to dispose.</summary>
public struct UnwindShapeResource : IDisposable
{
    public int[] Log;
    public int Id;

    public void Dispose()
    {
        Log[0] = Id;
    }
}

// Which failed checks dispose which guards (UnwindScope): the switch expression with no matching arm in a using body, in
// a lambda that is called in the scope it is defined in, in a lambda called in a deeper using, in a lambda that a
// device function calls, and after the using
#pragma warning disable CS8509
[SkipSnapshotConsistency("Guards of failed checks checked by EmissionShapeTests")]
public static partial class UsingUnwindShapeKernels
{
    [GpuDeviceFunction]
    public static int Apply(Func<int, int> function, int value) => function(value);

    // The switch in the body disposes the resource; the one after the using does not
    [GpuKernel]
    public static void BodyKernel(int[] log, int[] outs, int divisor)
    {
        using (var r = new UnwindShapeResource { Log = log, Id = 1 })
        {
            outs[0] = divisor switch { 0 => 5, 1 => 6 };
        }

        outs[1] = divisor switch { 0 => 7, 1 => 8 };
    }

    // A lambda that is only called, in the using that holds it: its guards are the definition's
    [GpuKernel]
    public static void SameScopeKernel(int[] log, int[] outs, int divisor)
    {
        using (var r = new UnwindShapeResource { Log = log, Id = 1 })
        {
            Func<int, int> divide = v => v switch { 0 => 5, 1 => 6 };
            outs[0] = divide(1);
        }
    }

    // A lambda that is only called, in a deeper using than the one that holds it: it keeps the guard around its
    // definition, which C# disposes too; the guard of the deeper using is not known to it
    [GpuKernel]
    public static void DeeperCallKernel(int[] log, int[] outs, int divisor)
    {
        using var a = new UnwindShapeResource { Log = log, Id = 1 };
        Func<int, int> divide = v => v switch { 0 => 5, 1 => 6 };
        using (var b = new UnwindShapeResource { Log = log, Id = 2 })
        {
            outs[0] = divide(1);
        }
    }

    // A lambda with a using of its own, called in a deeper using: its own guard first, then the one around its definition
    [GpuKernel]
    public static void OwnUsingDeeperKernel(int[] log, int[] outs, int divisor)
    {
        using var a = new UnwindShapeResource { Log = log, Id = 1 };
        Func<int, int> pick = v =>
        {
            using var c = new UnwindShapeResource { Log = log, Id = 3 };
            return v switch { 0 => 5, 1 => 6 };
        };
        using (var b = new UnwindShapeResource { Log = log, Id = 2 })
        {
            outs[0] = pick(divisor);
        }
    }

    // A lambda that a device function calls, which the compiler does not see
    [GpuKernel]
    public static void PassedKernel(int[] log, int[] outs, int divisor)
    {
        using (var r = new UnwindShapeResource { Log = log, Id = 1 })
        {
            outs[0] = Apply(v => v switch { 0 => 5, 1 => 6 }, 1);
        }
    }

    // A lambda that is called and also passed on: the compiler does not see every call
    [GpuKernel]
    public static void CalledAndPassedKernel(int[] log, int[] outs, int divisor)
    {
        using var a = new UnwindShapeResource { Log = log, Id = 1 };
        Func<int, int> divide = v => v switch { 0 => 5, 1 => 6 };
        using (var b = new UnwindShapeResource { Log = log, Id = 2 })
        {
            outs[0] = divide(1) + Apply(divide, 2);
        }
    }
}
#pragma warning restore CS8509
