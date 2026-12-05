#nullable enable
using System;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>The result of a launch that a static initializer made, and the exception it threw if it did.</summary>
/// <param name="Values">The array that the kernel wrote.</param>
/// <param name="Failure">The <see cref="NotSupportedException"/> of the launcher, or <see langword="null"/>.</param>
public readonly record struct StaticInitializerLaunchOutcome(int[] Values, NotSupportedException? Failure);

// The user's part of the kernel class. Its static initializers run when the type is first used, before those of the
// part that the generator adds (the generated tree comes after the user's), so a launcher they call must not depend on
// a static field of the generated part
public static partial class StaticInitializerLaunchKernels
{
    public const int Count = 8;

    public static readonly StaticInitializerLaunchOutcome ArrayLauncherOutcome = LaunchWithArrayLauncher();

    public static readonly StaticInitializerLaunchOutcome PointerLauncherOutcome = LaunchWithPointerLauncher();

    public static readonly ArgumentOutOfRangeException? ErrorSiteFailure = LaunchFailingKernel();

    private static ArgumentOutOfRangeException? LaunchFailingKernel()
    {
        try
        {
            LaunchOutOfRangeKernel([10, 20, 30], 999, new int[1], blockDimX: 1);
        }
        catch (ArgumentOutOfRangeException failure)
        {
            return failure;
        }

        return null;
    }

    private static StaticInitializerLaunchOutcome LaunchWithArrayLauncher()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return new StaticInitializerLaunchOutcome(values, null);
    }

    private static unsafe StaticInitializerLaunchOutcome LaunchWithPointerLauncher()
    {
        var values = new int[Count];
        try
        {
            fixed (int* data = values)
            {
                LaunchCountKernelPtr(
                    new GSharpArrayProxy { Data = (IntPtr)data, Length = values.Length }, blockDimX: Count);
            }
        }
        catch (NotSupportedException failure)
        {
            return new StaticInitializerLaunchOutcome(values, failure);
        }

        return new StaticInitializerLaunchOutcome(values, null);
    }
}
