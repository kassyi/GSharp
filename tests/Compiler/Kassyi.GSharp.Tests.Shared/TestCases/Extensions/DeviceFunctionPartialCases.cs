using Kassyi.GSharp.Core;

namespace DeviceFunctionPartials
{
    public static partial class Functions
    {
        // The attribute is on the defining declaration only
        [GpuDeviceFunction] public static partial int OnDefinition(int x);
        public static partial int OnDefinition(int x) { return x + 1; }

        // The attribute is on the implementing declaration only
        public static partial int OnImplementation(int x);
        [GpuDeviceFunction] public static partial int OnImplementation(int x) { return x + 2; }

        // No attribute on either part
        public static partial int OnNeither(int x);
        public static partial int OnNeither(int x) { return x + 3; }
    }
}
