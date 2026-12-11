#nullable enable
using Kassyi.GSharp.Core;
using static Kassyi.GSharp.Tests.Shared.Differential.FormsColor;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>An enum whose members are the constants of a constant pattern and the default of an optional parameter.</summary>
public enum FormsColor
{
    Red,
    Green,
    Blue
}

/// <summary>A narrow flags enum, whose default value is a constant expression.</summary>
[Flags]
public enum FormsFlags : byte
{
    None = 0,
    First = 1,
    Second = 2,
    Third = 4
}

/// <summary>A struct that an optional parameter takes the default of.</summary>
public struct FormsPair
{
    public int A;
    public int B;
}

/// <summary>A struct whose field has an initializer, whose <see langword="default"/> is still all zeros.</summary>
public struct FormsInitialized
{
    public int A = 5;

    public FormsInitialized(int a)
    {
        A = a;
    }
}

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

    // Blue is bound by the using static of this file only: a call from another file has to take the bound constant
    [GpuDeviceFunction]
    public static int CombineStatic(int t, FormsColor e = Blue) => t + (int)e;
}
