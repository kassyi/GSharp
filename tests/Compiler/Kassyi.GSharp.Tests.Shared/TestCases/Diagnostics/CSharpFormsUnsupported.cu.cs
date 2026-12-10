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

    // Stores that go through the value of a step or an assignment, a member of the element, a generic callee and a
    // reference: every one is reported, none is a build error or a changed literal
    public struct StringPair
    {
        public short A;
        public short B;
    }

    public partial struct StringCounter
    {
        public short Count;

        [GpuDeviceFunction]
        public void Increment()
        {
            Count++;
        }

        [GpuDeviceFunction]
        public readonly short Peek()
        {
            return Count;
        }
    }

    [GpuDeviceFunction]
    public static void Bump(this ref char c)
    {
        c++;
    }

    [GpuDeviceFunction]
    public static void FillGeneric<T>(char* destination, T unused)
    {
        destination[0] = 'x';
    }

    [GpuDeviceFunction]
    public static partial void FillPartial(char* destination);

    [GpuDeviceFunction]
    public static partial void FillPartial(char* destination)
    {
        destination[0] = 'x';
    }

    [GpuDeviceFunction]
    public static partial int ReadPartial(char* source);

    [GpuDeviceFunction]
    public static partial int ReadPartial(char* source)
    {
        return source[0];
    }

    [GpuDeviceFunction]
    public static void FillWalking(char* destination)
    {
        *destination++ = 'x';
    }

    [GpuDeviceFunction]
    public static void SetRef(ref char c)
    {
        c = 'x';
    }

    [GpuDeviceFunction]
    public static void SetOut(out char c)
    {
        c = 'x';
    }

    [GpuDeviceFunction]
    public static int ReadGeneric<T>(char* source, T unused)
    {
        return source[0];
    }

    [GpuDeviceFunction]
    public static int ReadIn(in char c)
    {
        return c;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringPostIncrementStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            *q++ = 'x';
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringCompoundStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            *(q += 1) = 'x';
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringChainedAssignmentKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* r = null;
            char* s = r = p;
            *s = 'x';
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringAssignedArgumentKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = null;
            FillFirst(q = p);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringWalkingCalleeKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            FillWalking(p);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringMemberStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ((StringPair*)p)[0].A = 1;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringMemberStoreThroughIndirectionKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            (*(StringPair*)p).B = 2;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringMemberIncrementKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ((StringPair*)p)[0].A++;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringMemberMutatingCallKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ((StringCounter*)p)[0].Increment();
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringRefThisExtensionKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            p[0].Bump();
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringGenericCalleeKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            FillGeneric(p, 0);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringPrefixStepKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ++p[0];
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringRefArgumentKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            SetRef(ref p[0]);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringOutArgumentKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            SetOut(out p[1]);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringNestedTupleKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char y = 'y', z = 'v';
            (((p[0], p[1]), y), z) = ((('x', 'z'), 'w'), 'u');
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringCopyThroughCastKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            short* s = (short*)p;
            *s = 1;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringSpanKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            var span = new Span<char>(p, 3);
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringIntegerCastKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            nint address = (nint)p;
            data[0] = p[0];
        }
    }

    // Two fixed statements that give their pointers to the same local report the store once
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringTwoSourcesKernel(int[] data)
    {
        char* q = null;
        fixed (char* p = "abc")
        {
            q = p;
        }

        fixed (char* r = "xyz")
        {
            q = r;
            *q = 'x';
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringPartialCalleeKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            FillPartial(p);
            data[0] = p[0];
        }
    }

    // Reads: every form below is one kernel, so that a wrongly reported use cannot hide behind another
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadAssignedKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = null;
            q = p;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadCompoundKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            q += 1;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadPrefixStepKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            ++q;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadPostDecrementKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = p;
            q--;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadConditionalKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            char* q = data[0] > 0 ? p : p + 1;
            data[0] = *q;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadParenthesizedKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            data[0] = *(p + 1) + *(1 + p);
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadForLoopKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            int sum = 0;
            for (char* q = p; *q != 0; q++) { sum += *q; }
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadRefReadonlyKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            ref readonly char r = ref p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadInArgumentKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            data[0] = ReadIn(in p[1]);
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadMemberKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            StringPair* pair = (StringPair*)p;
            data[0] = pair[0].A + (*pair).B;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadReadonlyMethodKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            StringCounter* counter = (StringCounter*)p;
            data[0] = counter[0].Peek();
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadPartialCalleeKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            data[0] = ReadPartial(p);
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FixedStringReadGenericCalleeKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            data[0] = ReadGeneric(p, 0L);
        }
    }
}
