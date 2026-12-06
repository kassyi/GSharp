#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;
using static Kassyi.GSharp.Tests.Shared.LanguageFeatures.UsingStaticHelpers;
using static Kassyi.GSharp.Tests.Shared.LanguageFeatures.UsingStaticShade;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public enum UsingStaticShade
    {
        Light,
        Medium,
        Dark
    }

    public static partial class UsingStaticHelpers
    {
        public const int Ten = 10;

        [GpuDeviceFunction]
        public static int Triple(int x) => 3 * x;
    }

    // Auto-implemented properties (C# 3), getter-only auto-properties and initializers (C# 6)
    public struct AutoPropertyPair
    {
        public int A { get; set; }

        public int B { get; set; }
    }

    public struct GetterOnlyPair
    {
        public int A { get; }

        public long B { get; }

        public GetterOnlyPair(int a, long b)
        {
            A = a;
            B = b;
        }
    }

    public partial struct PrivateSetCounter
    {
        public int A { get; set; }

        public long B { get; private set; }

        [GpuDeviceFunction]
        public void SetB(long value)
        {
            B = value;
        }
    }

    public struct InitializedProperties
    {
        public int A { get; set; } = 5;

        public int B { get; } = 7;

        public InitializedProperties(int t)
        {
            A += t;
        }
    }

    // Expression-bodied members (C# 6)
    public partial struct ExpressionBodied
    {
        public int V;

        public ExpressionBodied(int v)
        {
            V = v;
        }

        [GpuDeviceFunction]
        public int Add(int x) => V + x;

        [GpuDeviceFunction]
        public void Increment() => V++;

        public int Double => V * 2;

        [GpuDeviceFunction]
        public static int Square(int x) => x * x;
    }

    // A variant generic interface on a struct (C# 4)
    public interface IProducer<out T>
    {
        T Get();
    }

    public partial struct IntProducer : IProducer<int>
    {
        public int V;

        [GpuDeviceFunction]
        public int Get() => V;
    }

    public static partial class CSharp4To6MemberKernels
    {
        // ---- C# 3 and C# 6: properties ----

        [GpuDeviceFunction]
        public static int PrivateSetProperty(int t)
        {
            var s = new PrivateSetCounter();
            s.A = t;
            s.SetB(t * 5L);
            return s.A + (int)s.B;
        }

        [GpuDeviceFunction]
        public static int GetterOnlyProperty(int t)
        {
            var s = new GetterOnlyPair(t, -t * 1000000000L);
            return (s.A * 3) + (int)(s.B / 1000000000L);
        }

        // default(T) runs no initializer of an auto-property
        [GpuDeviceFunction]
        public static int DefaultSkipsInitializers(int t)
        {
            InitializedProperties d = default;
            return d.A * 100 + d.B + t;
        }

        // The constructor runs the initializers of the auto-properties, then adds t
        [GpuDeviceFunction]
        public static int InitializersRun(int t)
        {
            var n = new InitializedProperties(t);
            return (n.A * 100) + n.B;
        }

        [GpuKernel]
        public static void AutoPropertyKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = PrivateSetProperty(t);
            o[t + 32] = GetterOnlyProperty(t);
            o[t + 64] = DefaultSkipsInitializers(t);
            o[t + 192] = InitializersRun(t);
            var s = new PrivateSetCounter();
            s.A = t;
            s.SetB(t * 5L);
            var g = new GetterOnlyPair(t, -t * 1000000000L);
            InitializedProperties d = default;
            var n = new InitializedProperties(t);
            Gpu.SyncThreads();
            o[t + 96] = s.A + (int)s.B;
            o[t + 128] = (g.A * 3) + (int)(g.B / 1000000000L);
            o[t + 160] = d.A * 100 + d.B + t;
            o[t + 224] = (n.A * 100) + n.B;
        }

        // The properties are the fields of the struct in the kernel parameter, read and written back
        [GpuKernel]
        public static void AutoPropertyArrayKernel(AutoPropertyPair[] pairs, GetterOnlyPair[] fixedPairs, int[] o)
        {
            int t = ThreadIndex.X;
            var s = pairs[t];
            s.B = s.A + 1;
            pairs[t] = s;
            var g = fixedPairs[t];
            o[t] = s.A * 100 + s.B;
            o[t + 32] = (g.A * 3) + (int)(g.B / 1000000000L);
        }

        // ---- C# 4: named and optional arguments ----

        [GpuDeviceFunction]
        public static int Compose(int a, int b, int c = 100) => a * 10000 + b * 100 + c;

        [GpuDeviceFunction]
        public static int Next(ref int i)
        {
            int v = i;
            i = v + 1;
            return v;
        }

        [GpuDeviceFunction]
        public static int NamedArguments(int t) => Compose(b: t, a: 3) + Compose(c: 1, b: 2, a: t - 16);

        // Named arguments are evaluated in the written order, not in the order of the parameters
        [GpuDeviceFunction]
        public static int NamedArgumentOrder(int t)
        {
            int i = t;
            return Compose(b: Next(ref i), a: Next(ref i)) + i;
        }

        [GpuDeviceFunction]
        public static int OptionalNegativeInt(int t, int b = -3) => t + b * 5;

        [GpuDeviceFunction]
        public static int OptionalNegativeZero(int t, double d = -0.0) => t + (1.0 / d < 0 ? 1000 : 0);

        [GpuDeviceFunction]
        public static int OptionalFloat(int t, float g = 1.5f) => t + (int)(g * 2);

        [GpuDeviceFunction]
        public static int OptionalBoolAndChar(int t, bool f = true, char ch = 'x') => t + (f ? 1000 : 0) + ch;

        [GpuDeviceFunction]
        public static int OptionalNullable(int t, int? n = null) => t + (n ?? 99);

        [GpuKernel]
        public static void NamedArgumentKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NamedArguments(t);
            int i = t;
            Gpu.SyncThreads();
            o[t + 32] = Compose(b: Next(ref i), a: Next(ref i)) + i;
            o[t + 64] = NamedArgumentOrder(t);
        }

        [GpuKernel]
        public static void OptionalArgumentKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = OptionalNegativeInt(t);
            o[t + 32] = OptionalNegativeInt(t, 2);
            o[t + 64] = OptionalNegativeZero(t);
            o[t + 96] = OptionalNegativeZero(t, 0.0);
            o[t + 128] = OptionalFloat(t);
            o[t + 160] = OptionalFloat(t, 2.5f);
            Gpu.SyncThreads();
            o[t + 192] = OptionalBoolAndChar(t);
            o[t + 224] = OptionalBoolAndChar(t, false, 'a');
            o[t + 256] = OptionalNullable(t);
            o[t + 288] = OptionalNullable(t, 4);
        }

        // Defaults of a kernel are filled in by the launcher
        [GpuKernel]
        public static void OptionalKernelParameterKernel(int[] o, int bias = 5, float scale = 1.5f)
        {
            int t = ThreadIndex.X;
            o[t] = t + bias + (int)(scale * 2);
        }

        [GpuDeviceFunction]
        public static int ProducerValue(int t)
        {
            var p = new IntProducer { V = t };
            return p.Get();
        }

        [GpuKernel]
        public static void VariantInterfaceKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var p = new IntProducer { V = t };
            Gpu.SyncThreads();
            o[t] = p.Get() + ProducerValue(t);
        }

        [GpuDeviceFunction]
        public static int StringDefaultValues(int t, string s = "abc", string? z = null) => t + (s.Length * 10) + (z is null ? 1000 : z.Length);

        [GpuKernel]
        public static void StringDefaultKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = StringDefaultValues(t) + StringDefaultValues(t, "hello", "xy");
        }

        // ---- C# 5: caller information ----

        [GpuDeviceFunction]
        public static int MemberNameCode([CallerMemberName] string name = "") => name.Length * 1000 + name[0];

        [GpuDeviceFunction]
        public static int MemberNameOfCaller(int t) => MemberNameCode() + t;

        [GpuDeviceFunction]
        public static int FilePathLength([CallerFilePath] string path = "") => path.Length;

        [GpuDeviceFunction]
        public static int FilePathOfCaller(int t) => FilePathLength() + t;

        [GpuKernel]
        public static void CallerInfoKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MemberNameOfCaller(t);
            Gpu.SyncThreads();
            o[t + 32] = FilePathOfCaller(t);
        }

        // ---- C# 6: nameof, interpolated strings, using static, expression-bodied members ----

        [GpuDeviceFunction]
        public static int NameLength(string name) => name.Length;

        [GpuKernel]
        public static void StringConstantKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NameLength(nameof(CSharp4To6MemberKernels)) + t;
            Gpu.SyncThreads();
            o[t + 32] = $"abc".Length + t;
        }

        [GpuDeviceFunction]
        public static int UsingStaticMembers(int t) => Triple(t) + Ten + (int)Medium + (t % 2 == 0 ? (int)Dark : (int)Light);

        [GpuKernel]
        public static void UsingStaticKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = UsingStaticMembers(t);
            Gpu.SyncThreads();
            o[t + 32] = Triple(t - 16) + Ten + (int)Dark;
        }

        [GpuKernel]
        public static void ExpressionBodiedKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var s = new ExpressionBodied(t);
            s.Increment();
            s.Increment();
            Gpu.SyncThreads();
            o[t] = s.Add(3);
            o[t + 32] = s.Double;
            o[t + 64] = ExpressionBodied.Square(t - 16);
        }

        // ?. and ?[] on a kernel parameter that is null or not
        [GpuKernel]
        public static void NullConditionalIndexKernel(int[]? data, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = data?[t] ?? -7;
        }

        [GpuKernel]
        public static void NullConditionalLengthKernel(int[]? data, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = (data?.Length ?? -3) + t;
        }
    }
}
