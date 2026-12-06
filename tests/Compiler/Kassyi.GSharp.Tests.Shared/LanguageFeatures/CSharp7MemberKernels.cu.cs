#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public struct OutVarPoint
    {
        public int X;
        public int Y;
    }

    // Expression-bodied constructor, accessors and method (C# 7)
    public partial struct ExpressionBodiedCounter
    {
        private int _value;

        public ExpressionBodiedCounter(int value) => _value = value;

        public int Value
        {
            get => _value;
            set => _value = value;
        }

        [GpuDeviceFunction]
        public int Twice() => _value * 2;
    }

    // [field: ...] on an automatic property (C# 7.3)
    public struct BackingFieldBox
    {
        [field: System.Diagnostics.DebuggerBrowsable(System.Diagnostics.DebuggerBrowsableState.Never)]
        public int P { get; set; }
    }

    // A ref struct of the user (C# 7.2)
    public ref partial struct RefCounter
    {
        public int N;

        [GpuDeviceFunction]
        public void Increment() => N += 1;

        [GpuDeviceFunction]
        public int Get() => N;
    }

    public ref partial struct RefWindow
    {
        public Span<int> Data;

        [GpuDeviceFunction]
        public int Sum()
        {
            int s = 0;
            for (int i = 0; i < Data.Length; i++)
            {
                s += Data[i];
            }

            return s;
        }
    }

    // Generic structs with the constraints of C# 7.3
    public struct UnmanagedBox<T> where T : unmanaged
    {
        public T V;
        public int Id;
    }

    public enum Shade : int
    {
        Light,
        Medium,
        Dark
    }

    public struct EnumHolder<T> where T : struct, Enum
    {
        public T Value;
        public int Id;
    }

    public struct DelegateHolder<T> where T : Delegate
    {
        public int Id;
    }

    public struct OverloadPoint
    {
        public int X;
    }

    // A static and an instance method of one name: a call through the type name discards the instance method (C# 7.3)
    public partial struct OverloadChooser
    {
        public int Offset;

        [GpuDeviceFunction]
        public int Pick(int x) => x + Offset;

        [GpuDeviceFunction]
        public static int Pick(long x) => 2000 + (int)x;
    }

    public static partial class CSharp7MemberKernels
    {
        private const int BinaryMask = 0b_1111_0000;

        [GpuDeviceFunction]
        public static bool TryDouble(int v, out int d)
        {
            d = v * 2;
            return v > 0;
        }

        [GpuDeviceFunction]
        public static void MakePoint(int v, out OutVarPoint p)
        {
            p.X = v;
            p.Y = -v;
        }

        // out var, out int x, out _, in a loop condition, in a lambda, with a struct type; each local is used before
        // any barrier
        [GpuKernel]
        public static void OutVariableKernel(int[] o)
        {
            int t = ThreadIndex.X;
            TryDouble(t, out int typed);
            int viaCondition = TryDouble(t - 4, out var d1) ? d1 : -1;
            int n = t - 4;
            while (TryDouble(n, out var z) && n < 100)
            {
                n = z;
            }

            bool ok = TryDouble(t - 2, out _);
            var f = (int x) => TryDouble(x, out var d) ? d : -1;
            MakePoint(t, out var p);
            o[t] = typed + viaCondition * 100;
            o[t + 32] = n + (ok ? 1 : 2) * 1000;
            o[t + 64] = f(t - 3) * 100 + p.X * 10 + p.Y;
        }

        // Binary literals of every integer width, separators in them, and in a switch arm and a const
        [GpuKernel]
        public static void BinaryLiteralKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int a = 0b1010_1010;
            long b = 0b1_0000_0000_0000_0000_0000_0000_0000_0000L;
            uint c = 0b1000_0000_0000_0000_0000_0000_0000_0000u;
            byte d = 0b1111_0000;
            int arm = (t % 4) switch { 0b00 => 1, 0b01 => 2, 0b1_0 => 3, _ => 4 };
            o[t] = a + (int)(b >> 20) + (int)(c >> 28) + d + t;
            o[t + 32] = arm + (t & BinaryMask) + 1_0;
        }

        [GpuKernel]
        public static void ExpressionBodiedMembersKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var counter = new ExpressionBodiedCounter(t);
            counter.Value += 3;
            Gpu.SyncThreads();
            o[t] = counter.Value * 100 + counter.Twice();
        }

        [GpuKernel]
        public static void BackingFieldAttributeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var box = new BackingFieldBox { P = t };
            box.P += 1;
            Gpu.SyncThreads();
            o[t] = box.P;
        }

        [GpuDeviceFunction]
        public static void Bump(ref RefCounter counter) => counter.N += 2;

        [GpuDeviceFunction]
        public static RefCounter MakeCounter(int v) => new RefCounter { N = v };

        // A ref struct with a method, passed by ref, returned, and holding a Span (not kept across a barrier)
        [GpuKernel]
        public static void RefStructKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var counter = new RefCounter { N = t };
            counter.Increment();
            o[t] = counter.Get();
            Bump(ref counter);
            o[t + 32] = counter.N;
            var made = MakeCounter(t);
            o[t + 64] = made.N;
            int[] data = [t, 1, 2];
            var window = new RefWindow { Data = data };
            o[t + 96] = window.Sum();
        }

        [GpuKernel]
        public static void GenericConstraintKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var unmanagedInt = new UnmanagedBox<int> { V = t, Id = 2 };
            var unmanagedLong = new UnmanagedBox<long> { V = t, Id = 3 };
            var shade = new EnumHolder<Shade> { Value = (Shade)(t % 3), Id = t };
            var holder = new DelegateHolder<Func<int>> { Id = t };
            Gpu.SyncThreads();
            o[t] = unmanagedInt.V * 10 + unmanagedInt.Id + (int)unmanagedLong.V + unmanagedLong.Id;
            o[t + 32] = shade.Id + (shade.Value == Shade.Dark ? 100 : 0);
            o[t + 64] = holder.Id;
        }

        [GpuDeviceFunction]
        public static int Pick(int x) => 1;

        [GpuDeviceFunction]
        public static int Pick(long x) => 2;

        [GpuDeviceFunction]
        public static int Pick(OverloadPoint p) => 3;

        [GpuDeviceFunction]
        public static int Pick(float x) => 4;

        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;

        // The best overload by the argument type, a method group converted to a delegate, and a call through the type
        // name that C# 7.3 resolves to the static method of a static and instance pair
        [GpuKernel]
        public static void OverloadCandidatesKernel(int[] o)
        {
            int t = ThreadIndex.X;
            byte b = (byte)t;
            short sh = (short)t;
            Func<int, int> f = Twice;
            Gpu.SyncThreads();
            o[t] = Pick(t) + Pick(b) * 10 + Pick(sh) * 100 + Pick(1L) * 1000 + Pick(new OverloadPoint()) * 10000
                + Pick(1.5f) * 100000;
            o[t + 32] = f(t);
            o[t + 64] = OverloadChooser.Pick(t);
        }
    }

    // The member is reached from a derived class of the same assembly, which private would refuse
    public class PrivateProtectedBase
    {
        [GpuDeviceFunction]
        private protected static int Triple(int v) => v * 3;
    }

    public partial class CSharp7PrivateProtectedKernels : PrivateProtectedBase
    {
        [GpuKernel]
        public static void PrivateProtectedKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = Triple(t);
        }
    }
}
