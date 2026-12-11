using Kassyi.GSharp.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var a = new Scaled { V = data[0] };
            var b = new Scaled { V = data[1] };
            Scaled c = default;
            c = (a + b) + b;
            data[2] = c.V;
        }
    }
}
