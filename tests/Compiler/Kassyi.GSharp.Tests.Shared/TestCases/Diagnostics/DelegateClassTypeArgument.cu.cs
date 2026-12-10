using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public class DelegateClassBase
{
}

public class DelegateClassDerived : DelegateClassBase
{
}

// GSH0003: a class in the type arguments of a delegate type (a class has no device representation)
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateClassTypeArgumentKernels
{
    [GpuDeviceFunction]
    private static int TakeClass(Func<DelegateClassDerived, int> f) => 1;

    [GpuKernel]
    public static void ClassTypeArgumentKernel(int[] dst)
    {
        Func<DelegateClassDerived, int> parameterClass = d => 1;
        Func<int, DelegateClassBase> resultClass = x => null;
        Func<int[], string, int> fine = (a, s) => 1;
        dst[0] = parameterClass == null || resultClass == null || fine == null ? 1 : 0;
    }
}
