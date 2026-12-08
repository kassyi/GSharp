#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary><c>sizeof</c> of a built-in type is a C# constant wherever it stands: alone, as an argument, an index or a return value.</summary>
public static partial class SizeOfConstantKernels
{
    [GpuDeviceFunction]
    public static int SizeOfDouble() => sizeof(double);

    [GpuDeviceFunction]
    public static int Twice(int value) => value * 2;

    [GpuKernel]
    public static void SizeOfKernel(int[] o, int[] table)
    {
        o[0] = sizeof(int);
        o[1] = SizeOfDouble();
        long wide = sizeof(long);
        o[2] = (int)wide;
        o[3] = Twice(sizeof(short));
        o[4] = table[sizeof(byte)];
        o[5] = -sizeof(int);
        o[6] = sizeof(char);
        o[7] = sizeof(bool);
    }
}
