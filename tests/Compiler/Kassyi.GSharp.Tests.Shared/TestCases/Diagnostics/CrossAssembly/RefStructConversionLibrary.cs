using Kassyi.GSharp.Core;

namespace XasmLib
{
    public ref struct Scaled
    {
        public int V;

        public static implicit operator Scaled(int x) => new Scaled { V = x * 2 };

        public static explicit operator int(Scaled s) => s.V + 1;

        public static implicit operator long(Scaled s) => s.V + 2L;

        [GpuOperatorMacro(typeof(ScaledKernels), nameof(ScaledKernels.Add))]
        public static Scaled operator +(Scaled a, Scaled b) => throw new GpuOnlyException();
    }

    public static class ScaledKernels
    {
        [GpuDeviceFunction]
        public static void Add(ref Scaled result, long a, long b)
        {
            result.V = (int)(a + b);
        }
    }
}
