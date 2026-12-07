#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Base of the C# 8 and C# 9 feature tests: every kernel reads one input per thread, and the expected value of a
/// thread is the result of the same C# running on the host.
/// </summary>
public abstract class LanguageFeatureTestBase : SpanKernelPathTestBase
{
    protected const int Count = 32;

    // Negative numbers, 0, the int limits, bit patterns and values around the thresholds the kernels use
    private static readonly int[] s_inputs =
    [
        int.MinValue, -1000, -17, -2, -1, 0, 1, 2, 3, 7, 15, 16, 17, 31, 100, 1000,
        int.MaxValue, int.MinValue + 1, int.MaxValue - 1, 5, -5, 10, -10, 64, -64, 255, 256, -255, 65535, 12345, -12345, 42
    ];

    protected void Check(bool managed, Func<int, int> host, Action<int[], int[]> launch)
    {
        var input = (int[])s_inputs.Clone();
        var output = new int[Count];
        Array.Fill(output, 0x5A5A5A5A);
        var expected = new int[Count];
        for (int t = 0; t < Count; t++)
        {
            expected[t] = host(input[t]);
        }

        Run(managed, () => launch(input, output));

        Assert.Equal(expected, output);
    }
}
