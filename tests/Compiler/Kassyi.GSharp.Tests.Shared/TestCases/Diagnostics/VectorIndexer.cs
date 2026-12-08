using System.Numerics;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Diagnostics;

public static partial class VectorIndexerCases
{
    [GpuKernel]
    public static void ReadKernel(Vector3[] v, float[] o)
    {
        int t = ThreadIndex.X;
        o[t] = v[t][1];
    }

    [GpuKernel]
    public static void WriteKernel(Vector3[] v)
    {
        int t = ThreadIndex.X;
        Vector3 w = v[t];
        w[2] = 5f;
        v[t] = w;
    }

    [GpuKernel]
    public static void TwoAndFourComponentsKernel(Vector2[] a, Vector4[] b, float[] o)
    {
        int t = ThreadIndex.X;
        o[t] = a[t][0] + b[t][3];
    }

    // The components are fields, not an indexer, and an array element is not a vector indexer
    [GpuKernel]
    public static void ComponentsKernel(Vector3[] v, float[] o)
    {
        int t = ThreadIndex.X;
        o[t] = v[t].Y + o[t];
    }

    // A call that C# removes does not run, so its arguments are not checked
    [GpuKernel]
    public static void RemovedCallKernel(Vector3[] v, float[] o)
    {
        int t = ThreadIndex.X;
        System.Diagnostics.Debug.Assert(v[t][0] > 0f);
        o[t] = v[t].X;
    }
}
