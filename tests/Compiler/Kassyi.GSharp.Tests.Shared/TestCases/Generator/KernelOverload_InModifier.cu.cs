using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class InModifierKernels
    {
        // C# tells the overloads apart by in, and so do the managed launchers; Launch{Name}Ptr drops in, so both take
        // one int (the in value is a reference, as the kernel writes data of another type)
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(long[] data, int value) { data[ThreadIndex.X] = value; }

        [GpuKernel]
        public static void Run(long[] data, in int value) { data[ThreadIndex.X] = value + 1; }
    }
}
