#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Device functions with optional parameters, declared in a file of their own so that a call omits an argument whose
/// default clause belongs to another syntax tree.
/// </summary>
public static class FormsOptionalLibrary
{
    public const int Scale = 5;

    [GpuDeviceFunction]
    public static int Combine(int t, FormsColor e = FormsColor.Blue, long c = long.MinValue, int k = Scale * 3) =>
        t + (int)e + (int)(c >> 62) + k;
}
