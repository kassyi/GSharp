using System.Diagnostics.CodeAnalysis;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Generators;

public struct UnscopedRefPair
{
    public int V;
    public int W;

    [UnscopedRef]
    public ref int P => ref V;

    [UnscopedRef]
    public ref int Q => ref W;
}

public static partial class UnscopedRefInReceiverCases
{
    // C# calls each getter on its own copy of the in parameter, which lives to the end of the method
    [GpuDeviceFunction]
    public static int ViaIn(in UnscopedRefPair pair)
    {
        int v = (pair.P += 5);
        ref int r1 = ref pair.P;
        ref int r2 = ref pair.Q;
        r1 += 7;
        r2 += 100;
        return v * 1000000 + r1 * 1000 + r2;
    }

    [GpuKernel]
    public static void ViaInKernel(int[] o)
    {
        UnscopedRefPair pair = default;
        o[0] = ViaIn(in pair);
    }
}
