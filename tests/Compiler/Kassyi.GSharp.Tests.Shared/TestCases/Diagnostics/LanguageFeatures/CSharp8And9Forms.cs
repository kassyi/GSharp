#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public struct PatternPoint
    {
        public int X;
        public int Y;

        public readonly void Deconstruct(out int x, out int y)
        {
            x = X;
            y = Y;
        }
    }

    public struct IndexedRing
    {
        public int A;

        public readonly int Length => 4;

        public readonly int this[int index] => index == 0 ? A : index;
    }

    public struct SlicedWindow
    {
        public int Start;
        public int Count;

        public readonly int Length => Count;

        public readonly SlicedWindow Slice(int start, int length) => new SlicedWindow { Start = Start + start, Count = length };
    }

    public interface IScaled
    {
        int Factor => 3;

        int Apply(int x) => x * Factor;
    }

    public struct TripleScaled : IScaled
    {
    }

    public struct SequenceOfThree
    {
        public int N;
    }

    public struct SequenceEnumerator
    {
        private int _i;
        private readonly int _n;

        public SequenceEnumerator(int n)
        {
            _i = -1;
            _n = n;
        }

        public int Current => _i * 3;

        public bool MoveNext() => ++_i < _n;
    }

    public static partial class SequenceExtensions
    {
        [GpuDeviceFunction]
        public static SequenceEnumerator GetEnumerator(this SequenceOfThree s) => new SequenceEnumerator(s.N);
    }

    public record RecordPoint(int A, int B);

    public struct AsyncResource : IAsyncDisposable
    {
        public int V;

        public ValueTask DisposeAsync() => default;
    }

    public static partial class CSharp8And9Forms
    {
        [GpuDeviceFunction]
        public static int IndexFromEnd(int v)
        {
            int[] a = new int[] { 1, 2, 3, 4 };
            int k = (v & 1) + 1;
            a[^k] = v;
            a[^3] += 10;
            a[^4]++;
            return a[^1] + a[^k];
        }

        [GpuDeviceFunction]
        public static int IndexFromEndOnSpan(int v)
        {
            Span<int> s = stackalloc int[4] { v, 2, 3, 4 };
            return s[^1] + s[^2];
        }

        [GpuDeviceFunction]
        public static int ImplicitIndexOnUserType(int v)
        {
            IndexedRing r = new IndexedRing { A = v };
            return r[^1];
        }

        [GpuDeviceFunction]
        public static int IndexValue(int v)
        {
            int[] a = new int[] { v, 2, 3, 4 };
            Index fromEnd = ^2;
            Index made = Index.FromEnd(1);
            return a[fromEnd] + a[made] + fromEnd.GetOffset(4);
        }

        [GpuDeviceFunction]
        public static int RangeOnSpan(int v)
        {
            Span<int> s = stackalloc int[5] { v, 2, 3, 4, 5 };
            Span<int> a = s[1..3];
            Span<int> b = s[..2];
            Span<int> c = s[^2..];
            return a.Length + b.Length + c.Length;
        }

        [GpuDeviceFunction]
        public static int RangeOnArray(int v)
        {
            int[] a = new int[] { v, 2, 3, 4 };
            int[] sub = a[1..3];
            return sub.Length;
        }

        [GpuDeviceFunction]
        public static int RangeValue(int v)
        {
            Span<int> s = stackalloc int[5] { v, 2, 3, 4, 5 };
            Range r = 1..^1;
            Span<int> m = s[r];
            (int off, int len) = r.GetOffsetAndLength(5);
            return m.Length + off + len;
        }

        [GpuDeviceFunction]
        public static int ImplicitRangeOnUserType(int v)
        {
            SlicedWindow w = new SlicedWindow { Start = v, Count = 5 };
            SlicedWindow a = w[1..3];
            return a.Start + a.Count;
        }

        [GpuDeviceFunction]
        public static int IsPatterns(int v)
        {
            PatternPoint p = new PatternPoint { X = v & 3, Y = v >> 2 };
            int r = 0;
            if (p is { X: 0, Y: var y })
            {
                r += y;
            }

            if (p is (1, _))
            {
                r += 1000;
            }

            if (v is > 0)
            {
                r += 1;
            }

            if (v is 0 or 1)
            {
                r += 10;
            }

            if (v is not 0)
            {
                r += 100;
            }

            if (v is 5)
            {
                r += 7;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int SwitchStatementPatterns(int v)
        {
            PatternPoint p = new PatternPoint { X = v & 3, Y = v >> 2 };
            int r = -1;
            switch (p)
            {
                case { X: 0, Y: var y }:
                    r = y;
                    break;
                case (1, _):
                    r = 1000;
                    break;
            }

            switch (v)
            {
                case < 0:
                    r += 1;
                    break;
                case 1 or 2:
                    r += 2;
                    break;
                case var k when k > 100:
                    r += 3;
                    break;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int SwitchExpressionPatterns(int v)
        {
            PatternPoint p = new PatternPoint { X = v & 3, Y = v >> 2 };
            int a = p switch
            {
                { X: 0, Y: var y } => y,
                (1, _) => 1000,
                _ => 3000
            };
            int b = v switch { < 0 => 1, > 0 and < 100 => 3, _ => 4 };
            int c = v switch { 1 when v > 0 => 5, _ => 6 };
            long l = v;
            int d = l switch { long => 1 };
            return a + b + c + d;
        }

        [GpuDeviceFunction]
        public static int TuplePatterns(int v)
        {
            int a = v & 1;
            int b = (v >> 1) & 1;
            return (a, b) switch
            {
                (0, 0) => 1,
                _ => 4
            };
        }

        [GpuDeviceFunction]
        public static unsafe int NullPointerPatterns(int v)
        {
            int local = v;
            int* p = (v & 1) == 0 ? null : &local;
            int r = 0;
            if (p is null)
            {
                r += 1;
            }

            if (p is not null)
            {
                r += 2 + *p;
            }

            switch (p)
            {
                case null:
                    r += 1000;
                    break;
                default:
                    r += 2000;
                    break;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int StringSwitchExpression(string s) => s switch { "a" => 1, _ => 2 };

        [GpuDeviceFunction]
        public static int VerbatimInterpolatedLocal(int v)
        {
            string s = @$"bad {v}";
            return s.Length;
        }

        [GpuDeviceFunction]
        public static unsafe int SizeofExpressions(int v)
        {
            return sizeof(int) + sizeof(long) + sizeof(nint) + sizeof(PatternPoint);
        }

        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;

        [GpuDeviceFunction]
        public static unsafe int FunctionPointer(int v)
        {
            delegate*<int, int> fp = null; // the address of a method (&Twice) breaks an IR invariant: #2557
            return fp(v) + 1;
        }

        [GpuDeviceFunction]
        public static int DefaultInterfaceMemberThroughInterface(int v)
        {
            IScaled s = new TripleScaled();
            return s.Apply(v);
        }

        [GpuDeviceFunction]
        public static int ExtensionGetEnumerator(int v)
        {
            int r = 0;
            foreach (int x in new SequenceOfThree { N = (v & 3) + 1 })
            {
                r = r * 7 + x;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int NativeIntLimits(int v)
        {
            nint mx = nint.MaxValue;
            nuint umx = nuint.MaxValue;
            nint z = nint.Zero;
            return (int)(mx >> 62) + (int)(umx >> 62) + (int)z + nint.Size + v;
        }

        [GpuDeviceFunction]
        public static T GenericNotNull<T>(T x) where T : notnull => x;

        [GpuDeviceFunction]
        public static T GenericCoalesce<T>(T a, T b) => a ?? b;

        [GpuKernel]
        public static void RecordKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            RecordPoint p = new RecordPoint(i[t], 2);
            RecordPoint q = p with { A = 5 };
            o[t] = q.A;
        }

        [GpuKernel]
        public static void RecordParameterKernel(RecordPoint[] ps, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ps[t].A;
        }

        [GpuKernel]
        public static async void AwaitUsingKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            await using var r = new AsyncResource { V = i[t] };
            o[t] = r.V;
        }

        [GpuKernel]
        public static void BarrierInUsingScopeKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            using var a = new BarrierResource { O = o, T = t };
            Gpu.SyncThreads();
            o[t] += 100;
        }

        [GpuKernel]
        public static void NestedStackallocAcrossBarrierKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            int v = i[t];
            Span<int> s = (v & 1) == 0 ? stackalloc int[2] { v, 1 } : stackalloc int[3] { 1, 2, v };
            Gpu.SyncThreads();
            o[t] = s[0] * 3 + s.Length;
        }

        [SkipLocalsInit]
        [GpuKernel]
        public static void SkipLocalsInitSpanAcrossBarrierKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            int v = i[t];
            Span<int> s = stackalloc int[4];
            for (int n = 0; n < s.Length; n++)
            {
                s[n] = v + n;
            }

            Gpu.SyncThreads();
            o[t] = s[0] + s[3] * 3;
        }

        [GpuDeviceFunction]
        public static unsafe int SizeofBuiltInType() => sizeof(int);

        [GpuDeviceFunction]
        public static T GenericIdentity<T>(T x) => x;

        [GpuDeviceFunction]
        public static int DefaultInterfaceMemberThroughConstraint<T>(T s) where T : IScaled => s.Apply(1);

        [GpuDeviceFunction]
        public static int StringSwitchStatement(string s)
        {
            switch (s)
            {
                case "a":
                    return 1;
                default:
                    return 2;
            }
        }

        [GpuDeviceFunction]
        public static async System.Collections.Generic.IAsyncEnumerable<int> AsyncStream(int v)
        {
            yield return v;
            await Task.Yield();
        }

        [GpuKernel]
        public static async void AwaitForeachKernel(int[] i, int[] o)
        {
            int t = ThreadIndex.X;
            int s = 0;
            await foreach (int x in AsyncStream(i[t]))
            {
                s += x;
            }

            o[t] = s;
        }
    }

    public struct BarrierResource : IDisposable
    {
        public int[] O;
        public int T;

        public void Dispose()
        {
            O[T] += 1;
        }
    }
}
