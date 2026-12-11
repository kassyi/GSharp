using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

/// <summary>A resource whose <c>Dispose</c> writes its id.</summary>
public struct UnwindMemberResource : IDisposable
{
    public int[] Log;
    public int Id;

    public void Dispose()
    {
        Log[0] = Id;
    }
}

/// <summary>A struct whose property fails when no arm of its switch expression matches.</summary>
public struct UnwindMemberValue
{
    public int Key;

#pragma warning disable CS8509
    public int Picked => Key switch { 0 => 5, 1 => 6 };
#pragma warning restore CS8509
}

// A member of a struct is a function of its own: its failed check names no guard of the using that is open in the kernel
// that reads it (checked by EmissionShapeTests)
[SkipSnapshotConsistency("Guards of failed checks checked by EmissionShapeTests")]
public static partial class UsingUnwindStructMemberKernels
{
    [GpuKernel]
    public static void PropertyInUsingKernel(int[] log, int[] outs, int key)
    {
        using (var r = new UnwindMemberResource { Log = log, Id = 1 })
        {
            var value = new UnwindMemberValue { Key = key };
            outs[0] = value.Picked;
        }
    }
}
