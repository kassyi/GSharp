using Kassyi.Curius.Core;

namespace StateMachineOnlyArrayShapeCases;

// The inputs of StateMachineOnlyFormFinderTests: a local array of one dimension and a multidimensional local array,
// each live across a barrier
public static partial class Kernels
{
    [GpuKernel]
    public static void FlatKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        int[] flat = new int[3];
        flat[0] = tid;
        Gpu.SyncThreads();
        output[tid] = flat[0];
    }

    [GpuKernel]
    public static void GridKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        int[,] grid = new int[2, 3];
        grid[0, 0] = tid;
        Gpu.SyncThreads();
        output[tid] = grid[0, 0];
    }
}
