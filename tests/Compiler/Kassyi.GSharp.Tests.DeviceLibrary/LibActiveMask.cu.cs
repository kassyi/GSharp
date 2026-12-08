using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.DeviceLibrary;

/// <summary>An exported device function that reads <see cref="Warp.ActiveMask()"/>, for a caller in another assembly.</summary>
public static class LibActiveMask
{
    /// <summary>The lanes that call it together.</summary>
    [GpuDeviceFunction]
    public static uint MaskOfCaller() => Warp.ActiveMask();

    /// <summary>The lanes that call it together, read in another function of the library.</summary>
    [GpuDeviceFunction]
    public static uint MaskThroughLibrary() => MaskOfCaller();
}
