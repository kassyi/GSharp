#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;
using FeatureTuplePair = (int A, int B);

namespace Kassyi.GSharp.Tests.TestCases
{
    public record struct FeatureRecordPoint(int X, int Y);

    public readonly record struct FeatureReadonlyRecordPoint(int X, int Y);

    public record FeatureRecordClass(int X);

    public class FeaturePrimaryClass(int x)
    {
        public int X = x;
    }

    public struct FeatureInner
    {
        public int A;
        public int B;
    }

    public struct FeatureOuter
    {
        public FeatureInner In;
        public int Tag;
    }

    public struct FeatureElement
    {
        public int X;
        public int Y;
    }

    public struct FeatureNumber
    {
        public int V;

        public static FeatureNumber operator +(FeatureNumber a, FeatureNumber b) => new FeatureNumber { V = a.V + b.V };

        public static FeatureNumber operator checked +(FeatureNumber a, FeatureNumber b) => new FeatureNumber { V = a.V + b.V + 1 };

        public static FeatureNumber operator >>>(FeatureNumber a, int n) => new FeatureNumber { V = a.V >>> n };

        public static FeatureNumber operator <<(FeatureNumber a, FeatureNumber b) => new FeatureNumber { V = a.V << b.V };
    }

    [System.Runtime.CompilerServices.InlineArray(3)]
    public struct FeatureBuffer
    {
        private int _element;
    }

    public ref struct FeatureRefHolder
    {
        public ref int Target;
    }

    public interface IFeatureFactory<T>
        where T : IFeatureFactory<T>
    {
        static abstract T Make(int v);

        static abstract int Id { get; }

        int Get();
    }

    public struct FeatureFactoryValue : IFeatureFactory<FeatureFactoryValue>
    {
        public int V;

        public static FeatureFactoryValue Make(int v) => new FeatureFactoryValue { V = v };

        public static int Id => 42;

        public int Get() => V;
    }

    [System.Runtime.CompilerServices.InterpolatedStringHandler]
    public ref struct FeatureHandler
    {
        public int Sum;

        public FeatureHandler(int literalLength, int formattedCount)
        {
            Sum = literalLength * 1000 + formattedCount * 100;
        }

        public void AppendLiteral(string s) { Sum += s.Length; }

        public void AppendFormatted(int v) { Sum += v; }
    }

    public static partial class CSharp10To12Forms
    {
        [GpuDeviceFunction]
        public static int Eat(FeatureHandler h) => h.Sum;

        [GpuDeviceFunction]
        public static int ClassifyList(int[] a) => a switch
        {
            [] => 0,
            [var x] => x,
            [var x, .., var y] => x * 100 + y,
        };

        [GpuDeviceFunction]
        public static T SumTo<T>(T n)
            where T : INumber<T>
        {
            T acc = T.Zero;
            return acc + n;
        }

        [GpuDeviceFunction]
        public static int UseFactory<T>(int v)
            where T : struct, IFeatureFactory<T>
        {
            T x = T.Make(v);
            return x.Get() + T.Id;
        }

        [GpuDeviceFunction]
        public static async Task<int> AwaitedValue(int t)
        {
            await Task.Yield();
            return t;
        }

        [GpuKernel]
        public static void RecordStructEqualityKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var a = new FeatureRecordPoint(t, 1);
            var b = new FeatureRecordPoint(t + 1, 1);
            o[t] = (a == b ? 1 : 0) + (a != b ? 10 : 0) + (a.Equals(b) ? 100 : 0);
        }

        [GpuKernel]
        public static void ReadonlyRecordStructEqualityKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var a = new FeatureReadonlyRecordPoint(t, 1);
            var b = new FeatureReadonlyRecordPoint(t + 1, 1);
            o[t] = a == b ? 1 : 0;
        }

        [GpuKernel]
        public static void RecordStructHashKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var a = new FeatureRecordPoint(t, 1);
            o[t] = a.GetHashCode();
        }

        [GpuKernel]
        public static void RecordStructDeconstructKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var p = new FeatureRecordPoint(t, -t);
            var (a, b) = p;
            o[t] = a + b;
        }

        [GpuKernel]
        public static void ExtendedPropertyPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var v = new FeatureOuter { In = new FeatureInner { A = t - 16, B = 2 }, Tag = t };
            int r = 0;
            if (v is { In.A: > 3 }) r += 1;
            switch (v)
            {
                case { In.A: 0 }: r += 100; break;
                default: r += 500; break;
            }

            r += v switch
            {
                { In.A: < 0 } => 300,
                _ => 400,
            };
            o[t] = r;
        }

        [GpuKernel]
        public static void ListPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] a = [t - 16, 7, 3];
            int r = 0;
            if (a is [var f, 7, ..]) r += f;
            if (a is [.., var last]) r += last;
            if (a is [var head, .. var rest]) r += head + rest.Length;
            r += ClassifyList(a);
            o[t] = r;
        }

        [GpuKernel]
        public static void ListPatternSwitchKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Span<int> a = stackalloc int[3] { t - 16, 7, t % 2 };
            int r;
            switch (a)
            {
                case [0, ..]: r = 1; break;
                default: r = 6; break;
            }

            o[t] = r;
        }

        [GpuKernel]
        public static void StringListPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ReadList("abc") + t;
        }

        [GpuDeviceFunction]
        public static int ReadList(string s) => s is ['a', ..] ? 1 : 0;

        [GpuKernel]
        public static void SpanConstantPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            ReadOnlySpan<char> s = t % 2 == 0 ? "abc" : "abd";
            int r = 0;
            if (s is "abc") r += 1;
            switch (s)
            {
                case "abd": r += 10; break;
            }

            o[t] = r;
        }

        [GpuKernel]
        public static void InterpolatedHandlerKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = Eat($"ab{t - 16}cde{t}");
        }

        [GpuKernel]
        public static void StaticAbstractGenericKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = UseFactory<FeatureFactoryValue>(t);
        }

        [GpuKernel]
        public static void GenericMathConstraintKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = SumTo(t);
        }

        [GpuKernel]
        public static void GenericMathStaticsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int x = t - 16;
            uint u = (uint)t;
            o[t] = int.Abs(x) + int.Clamp(x, -3, 9) + (int)uint.PopCount(u) + (int)uint.RotateLeft(u, 3);
        }

        [GpuKernel]
        public static void UserOperatorsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var a = new FeatureNumber { V = t - 16 };
            var n = new FeatureNumber { V = 2 };
            var sum = a + n;
            var shifted = a >>> 3;
            var left = a << n;
            var total = checked(a + n);
            o[t] = sum.V + shifted.V + left.V + total.V;
        }

        [GpuKernel]
        public static void RefStructAcrossBarrierKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int x = t;
            var holder = new FeatureRefHolder { Target = ref x };
            Gpu.SyncThreads();
            o[t] = holder.Target;
        }

        [GpuKernel]
        public static void InlineArrayFormsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var b = new FeatureBuffer();
            b[0] = t;
            o[t] = b[^1];
            ReadOnlySpan<int> r = b;
            Gpu.SyncThreads();
            o[t + 32] = r[0];
        }

        [GpuKernel]
        public static void TupleAliasKernel(int[] o)
        {
            int t = ThreadIndex.X;
            FeatureTuplePair p = (t, 1);
            o[t] = p.A;
        }

        [GpuKernel]
        public static void WithAnonymousKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var a = new { X = t - 16, Y = 2 };
            var b = a with { Y = 5 };
            o[t] = b.X + b.Y;
        }

        [GpuKernel]
        public static void RecordClassKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var r = new FeatureRecordClass(t);
            var s = new FeaturePrimaryClass(t);
            o[t] = r.X + s.X;
        }

        [GpuKernel]
        public static void AsyncTaskKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = t;
        }

        [GpuKernel]
        public static void EmptyCollectionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] e = [];
            o[t] = e.Length;
        }

        [GpuKernel]
        public static void EnumerableCollectionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            IEnumerable<int> e = [t, 2];
            int s = 0;
            foreach (int x in e) { s += x; }
            o[t] = s;
        }

        [GpuKernel]
        public static void ParamsLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var f = (params int[] xs) => xs.Length;
            o[t] = f(t, 1);
        }

        [GpuKernel]
        public static void ListPatternParameterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Span<int> view = stackalloc int[3] { t, 7, 3 };
            int r = 0;
            if (o is [var first, ..]) r += first;
            if (view is [_, 7, _]) r += 10;
            o[t] = r;
        }
    }
}
