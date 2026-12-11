using Kassyi.GSharp.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public struct Holder
    {
        public int V;

        public int Converted
        {
            get
            {
                Scaled s = V;
                return s.V;
            }
        }

        public int Back
        {
            get
            {
                Scaled s = default;
                return (int)s;
            }
        }
    }

    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var holder = new Holder { V = data[0] };
            data[1] = holder.Converted;
            data[2] = holder.Back;
        }
    }
}
