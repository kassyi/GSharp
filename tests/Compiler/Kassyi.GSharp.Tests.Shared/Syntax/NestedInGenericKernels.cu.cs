using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct nested in a generic class: its members read the type parameter of the class.</summary>
public static class NestedInGenericOuter<T> where T : unmanaged
{
    public struct InnerBox
    {
        public T Value;
        public int Tag;

        public InnerBox(T v)
        {
            Value = v;
            Tag = 1;
        }

        public InnerBox(T v, int tag)
        {
            Value = v;
            Tag = tag;
        }

        public int Doubled => Tag * 2;

        public T Current => Value;
    }
}

/// <summary>A generic struct nested in a generic struct: its members read both type parameters.</summary>
public struct NestedInGenericPair<T> where T : unmanaged
{
    public T Head;

    public struct Box<TInner> where TInner : unmanaged
    {
        public T First;
        public TInner Second;

        public Box(T first, TInner second)
        {
            First = first;
            Second = second;
        }
    }
}

[SkipSnapshotConsistency("Verified by NestedInGenericTests on the managed path, the native CPU build and CUDA")]
public static partial class NestedInGenericKernels
{
    // r = [42, 1], wide = [1 << 40]
    [GpuKernel]
    public static void InnerBoxConstructorKernel(int[] r, long[] wide)
    {
        var small = new NestedInGenericOuter<int>.InnerBox(42);
        var large = new NestedInGenericOuter<long>.InnerBox(1L << 40);
        r[0] = small.Value;
        r[1] = small.Tag;
        wide[0] = large.Value;
    }

    // r = [7, 3]
    [GpuKernel]
    public static void InnerBoxTwoArgumentConstructorKernel(int[] r)
    {
        var box = new NestedInGenericOuter<int>.InnerBox(7, 3);
        r[0] = box.Value;
        r[1] = box.Tag;
    }

    // r = [6], wide = [1 << 40]
    [GpuKernel]
    public static void InnerBoxGetterKernel(int[] r, long[] wide)
    {
        var box = new NestedInGenericOuter<long>.InnerBox(1L << 40, 3);
        r[0] = box.Doubled;
        wide[0] = box.Current;
    }

    // r = [7, 9], wide = [1 << 40, 1 << 41]
    [GpuKernel]
    public static void NestedGenericConstructorKernel(int[] r, long[] wide)
    {
        var first = new NestedInGenericPair<int>.Box<long>(7, 1L << 40);
        var second = new NestedInGenericPair<long>.Box<int>(1L << 41, 9);
        r[0] = first.First;
        r[1] = second.Second;
        wide[0] = first.Second;
        wide[1] = second.First;
    }
}
