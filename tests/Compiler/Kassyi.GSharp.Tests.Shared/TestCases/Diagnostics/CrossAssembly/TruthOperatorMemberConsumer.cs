using Kassyi.GSharp.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public struct Holder
    {
        public Truthy Inner;

        public int Pick => Inner ? 7 : 9;
    }

    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var holder = new Holder { Inner = new Truthy { V = data[0] } };
            data[1] = holder.Pick;
        }
    }
}
