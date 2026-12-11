using Kassyi.GSharp.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var a = new CycleA { V = data[0] };
            CycleB b = a;
            CycleA back = b;
            data[1] = back.V;
        }
    }
}
