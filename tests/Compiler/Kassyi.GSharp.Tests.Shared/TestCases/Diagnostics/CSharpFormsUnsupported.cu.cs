using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// C# forms the device cannot run are GSH0003 at the construct, not a C++ build error: an extern local function has
// no body, and a store through the pointer of fixed over a string (or through a pointer that is read from it, passed
// on or held by a reference) would change the interned string.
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

    [GpuDeviceFunction]
    public static int ReadFirst(char* source)
    {
        return source[0];
    }

    [GpuDeviceFunction]
    public static void FillFirst(char* destination)
    {
        destination[0] = 'x';
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringCopyStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            *q = 'x';
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringCallKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            FillFirst(p);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringRefKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ref char c = ref p[0];
            c = 'x';
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringCastStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            *(short*)p = 1;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringTupleKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            (p[0], p[1]) = ('x', 'y');
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringIncrementKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            p[1]++;
            data[0] = p[1];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringAddressStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = &p[1];
            *q = 'x';
            data[0] = p[1];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadOnlyKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p + 1;
            char* r = &p[2];
            int sum = *q + *r + *(short*)p;
            while (*q != 0)
            {
                q++;
            }

            data[0] = sum + (int)(q - p) + (p == null ? 0 : 1) + ReadFirst(q);
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ExternLocalFunctionCalledBeforeKernel(int[] data)
    {
        data[0] = First();
        [DllImport("kernel32")]
        static extern int First();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ExternLocalFunctionCalledByAnotherKernel(int[] data)
    {
        [DllImport("kernel32")]
        static extern int Inner();
        int Outer() => Inner() + 1;
        data[0] = Outer();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefLocalForBarrierKernel(int[] data)
    {
        int p = data[0];
        int q = 2;
        int i = 0;
        for (ref int x = ref p; i < 2; i++, x = ref q)
        {
            x += 10;
            Gpu.SyncThreads();
        }

        data[0] = p + q;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefLocalForStackArrayKernel(int[] data)
    {
        int[] local = new int[2];
        int i = 0;
        for (ref int x = ref local[0]; i < 2; i++)
        {
            x += 1;
        }

        data[0] = local[0];
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefLocalStatementStackArrayKernel(int[] data)
    {
        int[] local = new int[2];
        ref int x = ref local[0];
        x += 1;
        data[0] = local[0];
    }
}
