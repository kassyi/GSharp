#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

#pragma warning disable CS8602 // C#: NullReferenceException on a null string, which the tests check

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for a string parameter of a device function: the device holds a string as a view of UTF-16
/// code units, so a constant, null, a parameter and a <c>?:</c> or <c>??</c> of those read as C# reads them. One
/// <c>mode</c> selects the case, so every path runs the same C# kernel the oracle does.
/// </summary>
public static partial class StringParameterDifferentialKernels
{
    public const int Columns = 4;

    [GpuDeviceFunction]
    public static int Length(string text) => text.Length;

    [GpuDeviceFunction]
    public static int Ignore(string text) => 1;

    [GpuDeviceFunction]
    public static int First(string text, int index) => text[index];

    // A null string read by index fails as a null string, not as an index outside the string
    [GpuDeviceFunction]
    public static int FirstOfMaybeNull(string? text, int index) => text[index];

    // The length of the path of this file, as C# passes it for [CallerFilePath] at the call of PathOfThisFile
    public static int KernelFilePathLength => PathOfThisFile();

    private static int PathOfThisFile([CallerFilePath] string path = "") => path.Length;

    [GpuDeviceFunction]
    public static int Where([CallerMemberName] string member = "") => member.Length;

    [GpuDeviceFunction]
    public static int FileNameLength([CallerFilePath] string file = "") => file.Length;

    [GpuDeviceFunction]
    public static int ExpressionLength(int x, [CallerArgumentExpression(nameof(x))] string expression = "") =>
        expression.Length + x;

    [GpuDeviceFunction]
    public static int Inner(string? text) => text.Length;

    [GpuDeviceFunction]
    public static int Pass(string? text) => Inner(text);

    [GpuDeviceFunction]
    public static int Same(string? a, string? b) => a == b ? 1 : 0;

    [GpuDeviceFunction]
    public static int Differ(string? a, string? b) => a != b ? 1 : 0;

    [GpuDeviceFunction]
    public static int IsNull(string? text) => text is null ? 1 : 0;

    [GpuDeviceFunction]
    public static int IsNotNull(string? text) => text is not null ? 1 : 0;

    [GpuDeviceFunction]
    public static int Empty(string? text) => string.IsNullOrEmpty(text) ? 1 : 0;

    [GpuDeviceFunction]
    public static int Sum(string text)
    {
        var sum = 0;
        foreach (var c in text)
        {
            sum += c;
        }

        return sum;
    }

    [GpuDeviceFunction]
    public static int Coalesced(string? text) => (text ?? "xy").Length;

    [GpuDeviceFunction]
    public static int Defaulted(string text = "dflt") => text.Length;

    [GpuKernel]
    public static void StringKernel(int[] mode, int[] o)
    {
        switch (mode[0])
        {
            case 0:
                o[0] = Length("abc");
                o[1] = Ignore("x");
                break;
            case 1:
                // U+00E9 is one UTF-16 code unit, two UTF-8 bytes
                o[0] = First("hé", 1);
                break;
            case 2:
                o[0] = Where();
                o[1] = FileNameLength();
                o[2] = ExpressionLength(1 + 2);
                break;
            case 3:
            case 4:
                o[0] = Pass(mode[0] == 3 ? "ab" : "c");
                break;
            case 5:
                o[0] = Pass(null);
                break;
            case 6:
                o[0] = Length("a\0b");
                o[1] = First("\ud800", 0);
                o[2] = Length("");
                break;
            case 7:
                o[0] = Same("abc", "abc");
                o[1] = Same(null, null);
                o[2] = Same(null, "a") + (Same("ab", "abc") * 2);
                o[3] = Differ("a", "b");
                break;
            case 8:
                o[0] = First("ab", 2);
                break;
            case 9:
                o[0] = IsNull(null);
                o[1] = IsNull("");
                o[2] = IsNotNull("a");
                o[3] = Empty("") + (Empty(null) * 2) + (Empty("a") * 4);
                break;
            case 10:
                o[0] = Sum("ab");
                o[1] = Sum("");
                break;
            case 12:
                // Strings used by the kernel itself, with no device function that takes one
                o[0] = (mode[0] > 0 ? "a" : "bc").Length;
                var sum = 0;
                foreach (var c in mode[0] > 0 ? "a" : "b")
                {
                    sum += c;
                }

                o[1] = sum;
                o[2] = string.IsNullOrEmpty("abc") ? 1 : 0;
                break;
            case 13:
                o[0] = FirstOfMaybeNull(null, 0);
                break;
            case 11:
                o[0] = Coalesced(null);
                o[1] = Coalesced("abc");
                o[2] = Defaulted();
                o[3] = Defaulted("q");
                break;
        }
    }
}
