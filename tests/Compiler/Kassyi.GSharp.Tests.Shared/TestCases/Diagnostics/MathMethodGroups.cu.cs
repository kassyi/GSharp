using System;
using Kassyi.GSharp.Core;
using static System.Math;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public static partial class MathMethodGroupDiagnosticKernels
{
    public delegate int DivRemDelegate(int a, int b, out int remainder);

    // The members that the transpiler writes as a lambda (Math.DivRem with the out argument, Sign of a float or
    // double), qualified or through using static: no GSH0003
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WritableGroupsKernel(int[] result)
    {
        int i = ThreadIndex.X;
        Func<double, int> doubleSign = Math.Sign;
        Func<float, int> floatSign = MathF.Sign;
        Func<float, int> floatSignOfMath = Math.Sign;
        Func<double, int> simpleSign = Sign;
        DivRemDelegate divRem = Math.DivRem;
        DivRemDelegate simpleDivRem = DivRem;
        result[i] = doubleSign(1.0) + floatSign(1f) + floatSignOfMath(1f) + simpleSign(1.0) + divRem(7, 2, out _) +
                    simpleDivRem(7, 2, out _);
    }

    // The other mapped members have no lambda: GSH0003, qualified or through using static
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OtherGroupsKernel(double[] result)
    {
        int i = ThreadIndex.X;
        Func<double, double> abs = Math.Abs;
        Func<double, double> simpleAbs = Abs;
        Func<double, double, double> copySign = Math.CopySign;
        result[i] = abs(1.0) + simpleAbs(1.0) + copySign(1.0, 1.0);
    }
}
