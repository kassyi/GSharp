using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Analyzers;

[SkipSnapshotConsistency("Analyzer test case: StructIndexerDiagnosticsTests")]
public static partial class StructIndexerUnsupported
{
    public struct Cell
    {
        public int A;

        public int this[int i]
        {
            get => A + i;
            set => A = value - i;
        }
    }

    public struct RefCell
    {
        public int[] Data;

        public ref int this[int i] => ref Data[i];
    }

    public struct Many
    {
        public int this[params int[] xs] => xs.Length;
    }

    [GpuKernel]
    public static void IndexerKernel(int[] output, Cell cell, RefCell refCell, Many many, int[] numbers)
    {
        cell[1] += 5;
        cell[0]++;
        int stored = (cell[1] = 3);
        output[0] = refCell[0] + stored;
        output[1] = many[numbers];
        int n = 0;
        cell[n++] = n;
    }

    public struct Keyed
    {
        public int this[string key] => key.Length;
    }

    public struct Boxed
    {
        public object this[int i] => null;
    }

    [GpuKernel]
    public static void ReferenceTypeIndexerKernel(int[] output, Keyed keyed, Boxed boxed)
    {
        output[0] = keyed["k"];
        output[1] = boxed[0] == null ? 0 : 1;
    }

    public struct DeviceLess
    {
        public int this[System.DateTime when] => 1;

        public decimal this[long i] => 2;
    }

    [GpuKernel]
    public static void DeviceLessIndexerKernel(int[] output, DeviceLess deviceLess)
    {
        output[0] = deviceLess[default(System.DateTime)];
        output[1] = (int)deviceLess[0L];
    }
}
