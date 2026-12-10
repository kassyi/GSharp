using Kassyi.GSharp.Core;
using PlainLib;

namespace CrossAssemblyConsumer
{
    public struct Holder
    {
        public int V;

        public int Converted
        {
            get
            {
                PlainRef s = V;
                return s.V;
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
        }
    }
}
