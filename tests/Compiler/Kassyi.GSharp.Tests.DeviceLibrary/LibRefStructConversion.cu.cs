using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.DeviceLibrary;

/// <summary>
/// A ref struct whose conversions compute their result, so a consumer that ignored their bodies (the operand stored in
/// the first field) shows. No device code of the library uses it: its record comes from its conversions alone.
/// </summary>
public ref struct LibRefScaled
{
    public int V;

    public static implicit operator LibRefScaled(int x) => new LibRefScaled { V = x * 2 };

    public static explicit operator int(LibRefScaled s) => s.V + 1;
}
