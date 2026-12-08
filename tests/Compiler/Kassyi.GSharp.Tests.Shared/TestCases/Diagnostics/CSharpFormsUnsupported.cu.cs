using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// C# forms the device cannot run are GSH0003 at the construct, not a C++ build error: an extern local function has
// no body and a store through the pointer of fixed over a string would change the interned string.
public static unsafe partial class CSharpFormsUnsupportedKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ExternLocalFunctionKernel(int[] data)
    {
        [DllImport("kernel32")]
        static extern int GetTickCount();
        data[0] = GetTickCount();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            *p = 'x';
            data[0] = p[0];
        }
    }
}
