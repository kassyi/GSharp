#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Tests.Shared.Differential.ConditionalAccessNullableStructExtensions;

namespace Kassyi.GSharp.Tests.Shared.Differential
{
    /// <summary>A struct with methods that read and change it, called through <c>?.</c> on a <c>Nullable&lt;T&gt;</c>.</summary>
    public partial struct ConditionalCounter
    {
        public int A;

        [GpuDeviceFunction]
        public int Get() => A;

        [GpuDeviceFunction]
        public int Add(int k) => A + k;

        [GpuDeviceFunction]
        public void Bump() => A += 100;
    }

    /// <summary>A struct whose field is a struct, called through a field chain after <c>?.</c>.</summary>
    public partial struct ConditionalCounterBox
    {
        public ConditionalCounter Inner;
    }

    /// <summary>A struct whose field is a readonly struct field: a mutating call on it changes a copy.</summary>
    public struct ConditionalReadonlyBox
    {
        public readonly ConditionalCounter ReadonlyInner;

        public ConditionalReadonlyBox(int a)
        {
            ReadonlyInner = new ConditionalCounter { A = a };
        }
    }

    /// <summary>
    /// Differential kernels for a method call through <c>?.</c> on a <c>Nullable&lt;T&gt;</c> of a struct: the call is
    /// made on the copy of the value, whose change does not reach the variable.
    /// </summary>
    public static partial class ConditionalAccessDifferentialKernels
    {
        [GpuDeviceFunction]
        public static int NextValue(ref int counter)
        {
            counter++;
            return counter;
        }

        [GpuDeviceFunction]
        public static ConditionalCounter? MakeCounter(ref int calls, int t)
        {
            calls++;
            return (t & 1) == 0 ? null : new ConditionalCounter { A = t };
        }

        // n?.Get(), n?.Add(x) and n?.Bump() on a variable that is null on the rows whose input is even
        [GpuKernel]
        public static void NullableStructCallKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            ConditionalCounter? c = null;
            if ((a[t] & 1) != 0)
            {
                c = new ConditionalCounter { A = t };
            }

            int i = 0;
            int get = c?.Get() ?? -1;
            int add = c?.Add(NextValue(ref i)) ?? -1;
            c?.Bump();
            int after = c?.A ?? -1;

            int col = t * 4;
            dst[col + 0] = get;
            dst[col + 1] = add;
            dst[col + 2] = after;
            dst[col + 3] = i;
        }

        // The receiver is a call: it is evaluated once, and the mutating call changes the copy it returned
        [GpuKernel]
        public static void NullableStructCallResultKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int calls = 0;
            int get = MakeCounter(ref calls, a[t])?.Get() ?? -1;
            MakeCounter(ref calls, a[t])?.Bump();

            int col = t * 2;
            dst[col + 0] = get;
            dst[col + 1] = calls;
        }

        // A field chain after ?., a this-in extension, a by-value extension
        [GpuKernel]
        public static void NullableStructFieldAndExtensionKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            ConditionalCounterBox? w = null;
            ConditionalReadonlyBox? ro = null;
            ConditionalCounter? c = null;
            if ((a[t] & 1) != 0)
            {
                w = new ConditionalCounterBox { Inner = new ConditionalCounter { A = t } };
                ro = new ConditionalReadonlyBox(t);
                c = new ConditionalCounter { A = t };
            }

            int chain = w?.Inner.Get() ?? -1;
            int inExt = c?.InExt() ?? -1;
            int valueExt = c?.ValueExt() ?? -1;
            ro?.ReadonlyInner.Bump();
            int readonlyField = ro?.ReadonlyInner.Get() ?? -1;

            int col = t * 4;
            dst[col + 0] = chain;
            dst[col + 1] = inExt;
            dst[col + 2] = valueExt;
            dst[col + 3] = readonlyField;
        }
    }
}

namespace Kassyi.GSharp.Tests.Shared.Differential.ConditionalAccessNullableStructExtensions
{
    internal static partial class ConditionalCounterExtensions
    {
        [GpuDeviceFunction]
        public static int InExt(this in ConditionalCounter c) => c.A + 1;

        [GpuDeviceFunction]
        public static int ValueExt(this ConditionalCounter c) => c.A + 2;
    }
}
