#nullable enable
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Threading;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public struct Box
    {
        public int A, B, C;
        public int Length => 3;
        public int this[int i]
        {
            get => i switch { 0 => A, 1 => B, _ => C };
            set { if (i == 0) A = value; else if (i == 1) B = value; else C = value; }
        }
    }

    public interface ILen
    {
        int Len();
    }

    public ref struct Window : ILen
    {
        public Span<int> S;

        public int Len() => S.Length;
    }

    public interface IStaticMembers
    {
        static int Twice(int x) => x * 2;

        static readonly int Bias = 5;
    }

    public partial struct Source
    {
        public int V;

        public partial event Action Changed;
    }

    public partial struct Source
    {
        public partial event Action Changed { add { } remove { } }
    }

    public static partial class CSharp13To15Forms
    {
        private static readonly Lock s_lock = new();

        [GpuDeviceFunction]
        public static int FoldSpan(params ReadOnlySpan<int> values)
        {
            int s = 0;
            for (int i = 0; i < values.Length; i++) { s += values[i]; }
            return s;
        }

        [GpuDeviceFunction]
        public static int CountList(params List<int> values) => values.Count;

        [GpuDeviceFunction]
        public static T Pass<T>(T x) where T : allows ref struct => x;

        [GpuDeviceFunction]
        public static int Measure<T>(T x) where T : ILen, allows ref struct => x.Len();

        [GpuDeviceFunction]
        public static int CountFirst<T>(params ReadOnlySpan<T> values) where T : unmanaged => values.Length;

        [GpuDeviceFunction]
        public static int SumAll<T>(this ReadOnlySpan<T> values) where T : unmanaged => values.Length;

        [GpuDeviceFunction]
        public static int CountSequence(params IEnumerable<int> values) => 0;

        public static int AddOptional(int a, int b = 3) => a + b;

        [GpuKernel]
        public static void ImplicitIndexKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var b = new Box { [^1] = t, [^3] = -t };
            o[t] = b.A + b.C;
        }

        [GpuKernel]
        public static void LockScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            using (s_lock.EnterScope()) { o[t] = t + 1; }
        }

        [GpuKernel]
        public static void LockStatementKernel(int[] o)
        {
            int t = ThreadIndex.X;
            lock (s_lock) { o[t] = t + 1; }
        }

        [GpuKernel]
        public static void EscapeInStringKernel(int[] o)
        {
            int t = ThreadIndex.X;
            string text = "\e";
            o[t] = text.Length;
        }

        [GpuKernel]
        public static void GenericSpanFormsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] arr = [t, 1];
            o[t] = CountFirst(arr) + arr.SumAll() + CountSequence(t, 1);
        }

        [GpuKernel]
        public static void ParamsCollectionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = FoldSpan(t, 1) + CountList(t, 2);
        }

        [GpuKernel]
        public static void AllowsRefStructKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Span<int> view = o;
            o[t] = Pass(view).Length;
        }

        [GpuKernel]
        public static void RefStructInterfaceKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var w = new Window { S = o };
            o[t] = Measure(w);
        }

        [GpuKernel]
        public static void PartialEventKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var s = new Source { V = t };
            o[t] = s.V;
        }

        [GpuKernel]
        public static void ExpressionTreeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Expression<Func<int, int>> e = x => AddOptional(x);
            o[t] = t;
        }

        [GpuKernel]
        public static void StaticInterfaceMemberKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = IStaticMembers.Twice(t) + IStaticMembers.Bias;
        }

        [GpuKernel]
        public static void PartialEventSubscribeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var s = new EventAccessors { V = t };
            Action handler = static () => { };
            s.Changed += handler;
            s.Changed -= handler;
            o[t] = s.V;
        }

        [GpuKernel]
        public static void PartialEventWithFieldKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var s = new SourceWithField { V = t };
            o[t] = s.V;
        }
    }

    public partial struct SourceWithField
    {
        public int V;

        public partial event Action Changed;
    }

    public partial struct SourceWithField
    {
        private Action _handler;

        public partial event Action Changed { add { _handler += value; } remove { _handler -= value; } }
    }

    public partial struct EventAccessors
    {
        public int V;

        public partial event Action Changed;
    }

    public partial struct EventAccessors
    {
        public partial event Action Changed { add { V += 10; } remove { V += 100; } }
    }
}
