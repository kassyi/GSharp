using Kassyi.GSharp.Core;
namespace HeldArrayGateTest
{
    public struct Pair { public int[] Items; public float[] Other; }
    public struct Leaf { public int Tag; public int[] Values; }
    public struct Bag { public Leaf[] Leaves; }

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
}
