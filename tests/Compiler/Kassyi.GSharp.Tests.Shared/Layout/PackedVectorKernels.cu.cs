using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedVector
{
    public byte A;
    public Float2 V;
    public int B;
}

public struct VectorHolder
{
    public Float2 V;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedNestedVector
{
    public byte A;
    public VectorHolder N;
    public int B;
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct PackedNullableVector
{
    public byte A;
    public Float4? V;
}

public static partial class PackedVectorKernels
{
    [GpuKernel]
    public static void PackedVectorKernel(PackedVector[] data)
    {
        int tid = ThreadIndex.X;
        data[tid].A = (byte)(data[tid].A + 1);
        data[tid].V = new Float2(data[tid].V.X + 1f, data[tid].V.Y * 2f);
        data[tid].B = data[tid].B + 3;
    }

    [GpuKernel]
    public static void PackedNestedVectorKernel(PackedNestedVector[] data)
    {
        int tid = ThreadIndex.X;
        data[tid].A = (byte)(data[tid].A + 1);
        data[tid].N = new VectorHolder { V = new Float2(data[tid].N.V.X + 1f, data[tid].N.V.Y * 2f) };
        data[tid].B = data[tid].B + 3;
    }

    [GpuKernel]
    public static void PackedNullableVectorKernel(PackedNullableVector[] data)
    {
        int tid = ThreadIndex.X;
        data[tid].A = (byte)(data[tid].A + 1);
        Float4 current = data[tid].V ?? new Float4(0f, 0f, 0f, 0f);
        data[tid].V = new Float4(current.X + 1f, current.Y * 2f, current.Z, current.W - 1f);
    }
}
