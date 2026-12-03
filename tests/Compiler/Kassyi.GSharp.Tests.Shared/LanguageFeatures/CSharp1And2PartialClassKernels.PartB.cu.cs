#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public static partial class PartialClassKernels
    {
        [GpuDeviceFunction]
        public static int HelperB(int t) => HelperA(t) + 1;

        [GpuKernel]
        public static void PartialClassKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HelperB(t) + Offset;
        }
    }
}
