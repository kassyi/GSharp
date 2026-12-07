#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public interface IWindowLength
    {
        int Length();
    }

    // A ref struct that implements an interface (C# 13); the method is called directly, not through a constraint
    public ref partial struct WindowView : IWindowLength
    {
        public Span<int> Data;

        [GpuDeviceFunction]
        public int Length() => Data.Length * 100 + (Data.Length > 0 ? Data[0] : -1);
    }

    // A partial property whose accessors have bodies, and one implemented through the field keyword (C# 13, C# 14)
    public partial struct PartialPropertyVector
    {
        public int Raw;

        public partial int Scaled { get; set; }

        public partial int Automatic { get; set; }
    }

    public partial struct PartialPropertyVector
    {
        public partial int Scaled
        {
            get => Raw * 3;
            set => Raw = value / 3;
        }

        public partial int Automatic
        {
            get => field;
            set => field = value;
        }
    }

    // A partial constructor (C# 14)
    public partial struct PartialPoint
    {
        public int X, Y;

        public partial PartialPoint(int x, int y);
    }

    public partial struct PartialPoint
    {
        public partial PartialPoint(int x, int y)
        {
            X = x * 2;
            Y = y - 1;
        }
    }

    // A partial event whose accessors keep no delegate field (C# 14): each accessor changes an int field
    public partial struct EventSource
    {
        public int V;

        public partial event Action Changed;
    }

    public partial struct EventSource
    {
        public partial event Action Changed
        {
            add { V += 10; }
            remove { V += 100; }
        }
    }

    public struct NameofBox<T>
    {
        public T Value;
    }

    public delegate void IncrementByRef(ref int x);

    public delegate int ReadByIn(in int x);

    public delegate bool TryStep(int x, out int result);

    public delegate int ReadByRefReadonly(ref readonly int x);

    // Declared types of C# 15 that the kernel of this file does not use
    public record struct Cat(int Lives);

    public record struct Dog(int Barks);

    public union Pet(Cat, Dog);

    public closed class Shape { }

    public sealed class Square : Shape { }

    // Internal so that the second assembly of the generator snapshot tests, which compiles this file, sees one extension
    internal static partial class SpanReceiverExtensions
    {
        [GpuDeviceFunction]
        public static int Bump(this Span<int> s)
        {
            s[0] += 100;
            return s.Length;
        }

        [GpuDeviceFunction]
        public static int LastOf(this ReadOnlySpan<int> s) => s[s.Length - 1];
    }

    public static partial class CSharp13To15FeatureKernels
    {
        [GpuDeviceFunction]
        public static int EscapeCode(int t)
        {
            const char Escape = '\e';
            return Escape * 100 + t;
        }

        [GpuKernel]
        public static void EscapeCharacterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            char c = '\e';
            o[t] = c + t;
            o[t + 32] = EscapeCode(t - 20);
            Gpu.SyncThreads();
            o[t + 64] = c * 2 + (int)'\e';
        }

        [GpuKernel]
        public static void RefStructInterfaceKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] arr = [t, 5];
            var w = new WindowView { Data = arr };
            o[t] = w.Length();
            o[t + 32] = w.Length() + 1;
        }

        [GpuKernel]
        public static void PartialPropertyKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var v = new PartialPropertyVector { Raw = t };
            v.Scaled += 3;
            v.Automatic = t - 4;
            Gpu.SyncThreads();
            o[t] = v.Scaled * 100 + v.Automatic + v.Raw;
        }

        [GpuDeviceFunction]
        [OverloadResolutionPriority(1)]
        public static int Choose(long x) => 2000 + (int)x;

        [GpuDeviceFunction]
        public static int Choose(int x) => 1000 + x;

        [GpuKernel]
        public static void OverloadPriorityKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = Choose(t);
            Gpu.SyncThreads();
            o[t + 32] = Choose(-t);
        }

        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;

        // A generic method of the same name: before C# 13 it made the method group ambiguous, so `var f = Twice` had no
        // natural type; C# 13 drops a generic candidate that no type arguments were given for
        public static T Twice<T>(T x, string label) => x;

        [GpuKernel]
        public static void MethodGroupNaturalTypeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var f = Twice;
            o[t] = f(t);
            Gpu.SyncThreads();
            o[t + 32] = f(-t);
        }

        [GpuDeviceFunction]
        public static IEnumerable<int> PointerSequence(int n)
        {
            int a;
            unsafe
            {
                int* p = stackalloc int[2];
                p[0] = n;
                p[1] = n + 1;
                a = p[0] + *(p + 1);
            }

            yield return a;
            yield return a + 1;
        }

        [GpuKernel]
        public static void UnsafeIteratorKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int i = 0;
            foreach (var v in PointerSequence(t))
            {
                o[t * 2 + i] = v;
                i++;
            }

            Gpu.SyncThreads();
        }

        [GpuKernel]
        public static void SpanReceiverKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] arr = [t, 7, -t];
            int n = arr.Bump();
            o[t] = arr[0] * 10 + n;
            o[t + 32] = arr.LastOf();
        }

        [GpuKernel]
        public static void NameofUnboundKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = nameof(NameofBox<>).Length + nameof(Dictionary<,>).Length;
            o[t + 32] = nameof(NameofBox<int>).Length;
        }

        [GpuKernel]
        public static void LambdaRefParameterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            IncrementByRef increment = (ref x) => x += 5;
            int v = t;
            increment(ref v);
            o[t] = v;
        }

        [GpuKernel]
        public static void LambdaInAndOutParameterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            ReadByIn triple = (in x) => x * 3;
            TryStep step = (x, out r) =>
            {
                r = x + 1;
                return x > 0;
            };
            int v = t - 2;
            bool ok = step(v, out int result);
            o[t] = triple(in v) + result + (ok ? 1000 : 0);
        }

        [GpuKernel]
        public static void LambdaRefReadonlyParameterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            ReadByRefReadonly read = (ref readonly x) => x + 1;
            int v = t;
            o[t] = read(ref v);
        }

        [GpuKernel]
        public static void PartialConstructorKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var p = new PartialPoint(t, -t);
            Gpu.SyncThreads();
            o[t] = p.X * 100 + p.Y;
        }

        [GpuKernel]
        public static void PartialEventKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var source = new EventSource { V = t };
            Gpu.SyncThreads();
            o[t] = source.V * 2 + 1;
        }

        [GpuKernel]
        public static void UnionAndClosedDeclaredKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = t;
        }
    }
}

namespace System.Runtime.CompilerServices
{
    // The test projects see the attribute of the BCL and of the compiler assembly, so a type of this compilation is used
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Property, Inherited = false)]
    internal sealed class OverloadResolutionPriorityAttribute(int priority) : Attribute
    {
        public int Priority { get; } = priority;
    }

    // The attribute types that the compiler needs for a union and a closed class (C# 15), declared as the compiler expects
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    internal sealed class UnionAttribute : Attribute { }

    internal interface IUnion
    {
        object? Value { get; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class IsClosedTypeAttribute : Attribute { }
}
