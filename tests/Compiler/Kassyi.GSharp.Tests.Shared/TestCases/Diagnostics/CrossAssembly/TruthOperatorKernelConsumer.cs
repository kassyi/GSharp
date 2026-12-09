using Kassyi.GSharp.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var h = new Truthy { V = data[0] };
            if (h)
            {
                data[1] = 1;
            }

            data[2] = h ? 3 : 4;
        }
    }
}
