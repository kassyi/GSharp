#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    // A struct whose second property transforms the assigned value, so the setter call decides the result (C# 3)
    public struct SetterPair
    {
        private int _b;

        public int A { get; set; }

        public int B
        {
            get => _b;
            set => _b = value * 2;
        }
    }

    // A collection initializer target: the elements are added by an extension Add (C# 6)
    public struct InitializerBag : System.Collections.IEnumerable
    {
        public int Sum;

        public System.Collections.IEnumerator GetEnumerator() => throw new System.NotSupportedException();
    }

    public struct ExtensionPair
    {
        public int A;
        public int B;
    }

    public delegate int TripleOperation(int x);

    // Internal so that the second assembly of the generator snapshot tests, which compiles this file, sees one extension
    internal static partial class CSharp3To6Extensions
    {
        [GpuDeviceFunction]
        public static void Add(this InitializerBag bag, int value)
        {
            bag.Sum += value;
        }

        [GpuDeviceFunction]
        public static int Twice(this int x) => x * 2;

        [GpuDeviceFunction]
        public static int Total(this ExtensionPair p) => p.A * 10 + p.B;

        [GpuDeviceFunction]
        public static int Bump(this ExtensionPair p)
        {
            p.A++;
            return p.A;
        }
    }

    public static partial class CSharp3To6ValueKernels
    {
        // ---- C# 3: implicitly typed locals and arrays, object and collection initializers ----

        [GpuDeviceFunction]
        public static int ImplicitLocals(int t)
        {
            var a = t - 16;
            var b = (long)a * 3000000000L;
            var c = 2.5f * a;
            var e = a > 0 ? 1u : 2u;
            var m = (byte)(t * 9);
            return a + (int)(b / 1000000000L) + (int)c + (int)e + m;
        }

        [GpuKernel]
        public static void ImplicitLocalKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ImplicitLocals(t);
            var a = t - 16;
            var b = (long)a * 3000000000L;
            var c = 2.5f * a;
            var e = a > 0 ? 1u : 2u;
            var m = (byte)(t * 9);
            Gpu.SyncThreads();
            o[t + 32] = a + (int)(b / 1000000000L) + (int)c + (int)e + m;
        }

        // The arrays are not kept across a barrier: a local array that lives across one is a separate limit
        [GpuDeviceFunction]
        public static int ImplicitArrays(int t)
        {
            var arr = new[] { t, -t, int.MinValue, 0 };
            int r = (arr[0] * 3) + arr[1] + arr[2] + arr.Length;
            var mixed = new[] { 16777217, 2.5, (double)t };
            return r + (int)((mixed[0] - 16777216) + (mixed[1] * 10) + mixed[2]);
        }

        [GpuKernel]
        public static void ImplicitArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ImplicitArrays(t);
            Gpu.SyncThreads();
            var arr = new[] { t, -t, int.MinValue, 0 };
            var mixed = new[] { 16777217, 2.5, (double)t };
            o[t + 32] = (arr[0] * 3) + arr[1] + arr[2] + arr.Length + (int)((mixed[0] - 16777216) + (mixed[1] * 10) + mixed[2]);
        }

        [GpuDeviceFunction]
        public static int SetterInitializer(int t)
        {
            var p = new SetterPair { A = t, B = t + 1 };
            return p.A + p.B * 100;
        }

        [GpuKernel]
        public static void ObjectInitializerSetterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = SetterInitializer(t);
            var p = new SetterPair { A = t, B = t + 1 };
            Gpu.SyncThreads();
            o[t + 32] = p.A + p.B * 100;
        }

        // The extension takes the bag by value, so C# adds to a copy and the bag keeps its Sum
        [GpuDeviceFunction]
        public static int ByValueAdd(int t)
        {
            var bag = new InitializerBag { t, 2 };
            return bag.Sum + 7 + t;
        }

        [GpuKernel]
        public static void CollectionInitializerByValueKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ByValueAdd(t);
            var bag = new InitializerBag { t, 2 };
            Gpu.SyncThreads();
            o[t + 32] = bag.Sum + 7 + t;
        }

        // ---- C# 3: lambdas and delegates ----

        [GpuDeviceFunction]
        public static int ExpressionLambda(int t)
        {
            Func<int, int> f = x => x * 2 + 1;
            return f(t - 16);
        }

        [GpuDeviceFunction]
        public static int StatementLambda(int t)
        {
            Func<int, int, int> g = (a, b) =>
            {
                int s = a;
                s += b;
                return s * s;
            };
            return g(t, -3);
        }

        // The lambda reads the variable, not its value at the time of creation
        [GpuDeviceFunction]
        public static int CaptureChangedLocal(int t)
        {
            int k = t;
            Func<int, int> f = x => x + k;
            k += 100;
            return f(1);
        }

        [GpuDeviceFunction]
        public static int CaptureMutation(int t)
        {
            int c = 0;
            Action inc = () => c += t - 16;
            inc();
            inc();
            return c;
        }

        [GpuDeviceFunction]
        public static int CustomDelegate(int t)
        {
            TripleOperation op = x => x * 3;
            return op(t);
        }

        [GpuDeviceFunction]
        public static int DelegateCallSyntax(int t)
        {
            int acc = 0;
            Action<int> add = v => acc += v;
            Func<int, int> sq = v => v * v;
            add(t);
            add(2);
            return sq(acc) + sq(3);
        }

        [GpuKernel]
        public static void LambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ExpressionLambda(t);
            o[t + 32] = StatementLambda(t);
            o[t + 64] = CaptureChangedLocal(t);
            o[t + 96] = CaptureMutation(t);
            o[t + 128] = CustomDelegate(t);
            o[t + 160] = DelegateCallSyntax(t);
        }

        // The lambdas are created before the barrier and called after it
        [GpuKernel]
        public static void LambdaAcrossBarrierKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int k = t;
            Func<int, int> f = x => x + k;
            k += 100;
            int c = 0;
            Action inc = () => c += t - 16;
            Func<int, int, int> g = (a, b) => (a + b) * (a + b);
            Gpu.SyncThreads();
            inc();
            inc();
            o[t] = f(1);
            o[t + 32] = c;
            o[t + 64] = g(t, -3);
        }

        // ---- C# 3: extension methods ----

        [GpuDeviceFunction]
        public static int ExtensionOnInt(int t) => (t - 16).Twice() + 5.Twice() + t.Twice().Twice() + CSharp3To6Extensions.Twice(t);

        [GpuDeviceFunction]
        public static int ExtensionOnStruct(int t)
        {
            var p = new ExtensionPair { A = t, B = -1 };
            return p.Total();
        }

        // The extension changes its copy of the struct, so the caller's A is unchanged
        [GpuDeviceFunction]
        public static int ExtensionOnStructCopy(int t)
        {
            var p = new ExtensionPair { A = t };
            return p.Bump() * 1000 + p.A;
        }

        [GpuKernel]
        public static void ExtensionMethodKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ExtensionOnInt(t);
            o[t + 32] = ExtensionOnStruct(t);
            o[t + 64] = ExtensionOnStructCopy(t);
            var p = new ExtensionPair { A = t, B = -1 };
            Gpu.SyncThreads();
            o[t + 96] = p.Total() + p.Bump() * 1000 + p.A;
        }
    }
}
