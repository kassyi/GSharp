using Kassyi.GSharp.Core;
namespace HeldArrayGateTest
{
    public struct Pair { public int[] Items; public float[] Other; }
    public struct Leaf { public int Tag; public int[] Values; }
    public struct Bag { public Leaf[] Leaves; }

    // An element the host lays out itself (auto layout), so it is converted, and that holds no array
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    public struct ConvertedLeaf { public byte Small; public int Tag; }
    public struct ConvertedBag { public ConvertedLeaf[] Items; }

    // X is reached through A at depth 16 and through B at depth 1; the array is one field below X
    public struct Deep { public D1 A; public X B; }
    public struct D1 { public D2 Next; }
    public struct D2 { public D3 Next; }
    public struct D3 { public D4 Next; }
    public struct D4 { public D5 Next; }
    public struct D5 { public D6 Next; }
    public struct D6 { public D7 Next; }
    public struct D7 { public D8 Next; }
    public struct D8 { public D9 Next; }
    public struct D9 { public D10 Next; }
    public struct D10 { public D11 Next; }
    public struct D11 { public D12 Next; }
    public struct D12 { public D13 Next; }
    public struct D13 { public D14 Next; }
    public struct D14 { public D15 Next; }
    public struct D15 { public X Next; }
    public struct X { public Y Inner; }
    public struct Y { public int[] Values; }

    // No parameter lets the caller see an array the kernel assigns: the launchers resolve nothing
    public static partial class ByValue
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Pair p, int[] o) { p.Items = o; o[0] = p.Items.Length; }
    }

    public static partial class InStruct
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(in Pair p, int[] o) { o[0] = p.Items.Length; }
    }

    // A ref array of another element type than the struct's arrays
    public static partial class RefArrayOfOtherType
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Pair p, ref double[] r, int[] o) { o[0] = p.Items.Length + r.Length; }
    }

    // The elements of a read-only container cannot be written
    public static partial class ReadOnlyHolders
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(System.ReadOnlySpan<Pair> ps, int[] o) { o[0] = ps[0].Items.Length; }
    }

    // A struct passed by in cannot be assigned
    public static partial class InConverted
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(in ConvertedBag b, int[] o) { o[0] = b.Items.Length; }
    }

    // A struct by value is the kernel's own copy (the native launch passes it by const pointer and each thread copies
    // it), so the launcher's native struct still holds the shadow of the field's former array after the launch
    public static partial class ByValueConverted
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(ConvertedBag b, ConvertedLeaf[] other) { b.Items = other; }
    }

    public static partial class NullableConverted
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(ConvertedBag? b, ConvertedLeaf[] other) { other[0].Tag = b.HasValue ? 1 : 0; }
    }

    // Each of these lets the caller see one
    public static partial class RefStruct
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(ref Pair p, int[] o) { p.Items = o; }
    }

    public static partial class ArrayOfHolders
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Pair[] ps, int[] o) { ps[0].Items = o; }
    }

    public static partial class ByValueBag
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Bag b, int[] o) { b.Leaves[0].Values = o; }
    }

    public static partial class DeepRef
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(ref Deep d, int[] r) { d.B.Inner.Values = r; }
    }

    public static partial class RefArrayHeld
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Pair p, ref int[] r) { r = p.Items; }
    }

    // One kernel of each kind in one class: the struct gets both overloads, and the by-value launcher calls the one
    // that resolves nothing
    public static partial class Mixed
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void RunByValue(Pair p, int[] o) { o[0] = p.Items.Length; }

        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void RunByRef(ref Pair p, int[] o) { p.Items = o; }
    }

    // A Bag can hold the Leaf[] argument: the CPU launcher pins and records its shadow before the bags are marshaled
    public static partial class LeavesBesideBags
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Bag[] bags, Leaf[] leaves) { leaves[0].Tag = 7; }
    }

    // A Leaf holds an int[], never a Leaf[]: neither argument can hold the other, so neither is recorded early
    public static partial class TwoLeafArrays
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(Leaf[] a, Leaf[] b) { a[0].Tag = b[0].Tag; }
    }
}
