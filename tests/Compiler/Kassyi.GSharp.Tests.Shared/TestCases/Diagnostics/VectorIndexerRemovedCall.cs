using System.Numerics;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Diagnostics;

public static partial class VectorIndexerRemovedCallCases
{
    // A call that C# removes does not run, so its arguments are not checked
    [GpuKernel]
    public static void RemovedCallKernel(Vector3[] v, float[] o)
    {
        int t = ThreadIndex.X;
        System.Diagnostics.Debug.Assert(v[t][0] > 0f);
        o[t] = v[t].X;
    }
}
