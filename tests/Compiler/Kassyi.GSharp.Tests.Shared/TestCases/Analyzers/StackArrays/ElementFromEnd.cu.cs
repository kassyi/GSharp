using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Analyzers.StackArrays;

[InlineArray(4)]
public struct ElementFromEndBuffer
{
    private int _element0;
}

// An index from the end (^k) is GSH0003 on a stack array, an [InlineArray] and an ArraySegment<T>, so no element
// access with an Index reaches the native code without the bounds check of the element index helper
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class ElementFromEndKernels
{
    [GpuKernel]
    public static void StackArrayKernel(int k, int[] output)
    {
        var s = new int[3];
        output[0] = s[^k];
    }

    [GpuKernel]
    public static void InlineArrayKernel(int k, int[] output)
    {
        ElementFromEndBuffer b = default;
        output[0] = b[^k];
    }

    [GpuKernel]
    public static void SegmentKernel(ArraySegment<int> g, int k, int[] output)
    {
        output[0] = g[^k];
    }
}
