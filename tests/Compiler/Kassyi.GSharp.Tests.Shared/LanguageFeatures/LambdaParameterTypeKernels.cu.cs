#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public delegate int SpanReader(Span<int> values);

    public delegate int ReadOnlySpanReader(ReadOnlySpan<int> values);

    public delegate void IntAdder(ref int value);

    public delegate int ThunkCaller(Func<int> thunk);

    public delegate int WideReader(WideBox box);

    /// <summary>A struct of several fields, taken by an implicitly typed lambda parameter.</summary>
    public partial struct WideBox
    {
        public int A, B, C, D, E, F, G, H;
    }

    /// <summary>
    /// A lambda parameter whose type is inferred from the delegate takes that type: an argument is converted to it when
    /// the lambda is called, as C# converts it (a span from an array, a double from an int, a long from an int).
    /// </summary>
    public static partial class LambdaParameterTypeKernels
    {
        [GpuDeviceFunction]
        public static int ScopedSpan(int t)
        {
            SpanReader read = (scoped values) => values.Length + values[0];
            int[] data = [t, 2];
            return read(data);
        }

        [GpuKernel]
        public static void ScopedSpanKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ScopedSpan(t);
        }

        [GpuDeviceFunction]
        public static int SimpleSpan(int t)
        {
            SpanReader read = values => values.Length + values[0];
            int[] data = [t, 2];
            return read(data);
        }

        [GpuKernel]
        public static void SimpleSpanKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = SimpleSpan(t);
        }

        [GpuDeviceFunction]
        public static int SimpleReadOnlySpan(int t)
        {
            ReadOnlySpanReader read = values => values.Length + values[0];
            int[] data = [t, 2];
            return read(data);
        }

        [GpuKernel]
        public static void SimpleReadOnlySpanKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = SimpleReadOnlySpan(t);
        }

        [GpuDeviceFunction]
        public static int RefModifier(int t)
        {
            IntAdder add = (ref value) => value += 5;
            int number = t;
            add(ref number);
            return number;
        }

        [GpuKernel]
        public static void RefModifierKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = RefModifier(t);
        }

        [GpuDeviceFunction]
        public static int DoubleFromInt(int t)
        {
            Func<double, double> half = x => x / 2;
            return (int)(half(7 + t) * 10);
        }

        [GpuKernel]
        public static void DoubleFromIntKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = DoubleFromInt(t);
        }

        [GpuDeviceFunction]
        public static long LongFromInt(int t)
        {
            Func<long, long> square = x => x * x;
            return square(int.MaxValue - t);
        }

        [GpuKernel]
        public static void LongFromIntKernel(long[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LongFromInt(t);
        }

        // The type of the parameter is a delegate, which CUDA spells as auto
        [GpuDeviceFunction]
        public static int DelegateArgument(int t)
        {
            ThunkCaller call = g => g();
            return call(() => 4 + t);
        }

        [GpuKernel]
        public static void DelegateArgumentKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = DelegateArgument(t);
        }

        [GpuDeviceFunction]
        public static int WideStruct(int t)
        {
            WideReader sum = b => b.A + b.B + b.C + b.D + b.E + b.F + b.G + b.H;
            var box = new WideBox { A = t, B = 1, C = 2, D = 3, E = 4, F = 5, G = 6, H = 7 };
            return sum(box);
        }

        // A kernel parameter taken with in is the one kind of value parameter that the generated code passes by
        // address, of any size (the native entry point takes a const pointer, and the by-address form on CUDA); an
        // implicitly typed lambda parameter is never one (its containing symbol is not the kernel), so the struct is
        // passed to it by value
        [GpuKernel]
        public static void WideStructInKernel(in WideBox box, int[] o)
        {
            int t = ThreadIndex.X;
            WideReader sum = b => b.A + b.B + b.C + b.D + b.E + b.F + b.G + b.H;
            o[t] = sum(box) + t;
        }

        [GpuKernel]
        public static void WideStructKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = WideStruct(t);
        }
    }
}
