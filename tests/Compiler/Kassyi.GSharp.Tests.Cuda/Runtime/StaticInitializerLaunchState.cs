#nullable enable
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>What the by-address kernel saw through its <c>in</c> parameter and what it left in its <c>ref</c> one.</summary>
/// <param name="Observed">The value of the <c>in</c> parameter after the kernel wrote the <c>ref</c> one.</param>
/// <param name="Final">The variable passed as the <c>ref</c> argument after the launch.</param>
public readonly record struct StaticInitializerByAddressOutcome(int Observed, int Final);

// The user's part of the kernel class. Its static initializers run when the type is first used, before those of the
// part that the generator adds (the generated tree comes after the user's), so a launcher they call must not depend on
// a static field of the generated part
public static partial class StaticInitializerLaunchKernels
{
    public const int Count = 8;

    public static readonly int[] Values = LaunchCount();

    // The by-value form of the kernel: the two arguments are different variables
    public static readonly StaticInitializerByAddressOutcome SeparateOutcome = LaunchByAddress(aliased: false);

    // The by-address form of the kernel: the two arguments are the same variable
    public static readonly StaticInitializerByAddressOutcome AliasedOutcome = LaunchByAddress(aliased: true);

    private static int[] LaunchCount()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }

    private static StaticInitializerByAddressOutcome LaunchByAddress(bool aliased)
    {
        var observed = new int[1];
        var first = 5;
        var second = 5;
        if (aliased)
        {
            LaunchByAddressKernel(first, ref first, observed, blockDimX: 1);
            return new StaticInitializerByAddressOutcome(observed[0], first);
        }

        LaunchByAddressKernel(first, ref second, observed, blockDimX: 1);
        return new StaticInitializerByAddressOutcome(observed[0], second);
    }
}

/// <summary>
/// A <c>[CudaImport]</c> launcher called from a static initializer of its own class: the field that holds the bytes of
/// its module is declared by the generated part of the class, which initializes after the user's static initializers.
/// </summary>
public static partial class StaticInitializerModuleImport
{
    public const int Count = 32;

    [CudaImport(DynamicSharedMemoryModuleInvoker.FatbinName, EntryPoint = DynamicSharedMemoryModuleInvoker.EntryPoint)]
    public static partial void LaunchFillAndSum([Out] uint[] output, int n, uint blockDimX, uint sharedMemBytes);

    public static readonly uint[] Output = Launch();

    private static uint[] Launch()
    {
        var output = new uint[Count];
        LaunchFillAndSum(output, Count, Count, Count * sizeof(uint));
        return output;
    }
}
