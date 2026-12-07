#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Shared check of the C# 10 to 12 feature tests: a kernel writes the value of a feature twice, as a device function
/// call into the first half and as the same form written in the kernel body into the second half, and both halves
/// must equal what the same C# gives on the host.
/// </summary>
public abstract class CSharp10To12FeatureTestBase : SpanKernelPathTestBase
{
    protected const int ThreadCount = 32;

    protected void AssertMatchesHost(bool managed, Action<int[]> launch, Func<int, int> hostValue)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = hostValue(t);
            expected[t + ThreadCount] = hostValue(t);
        }

        Run(managed, () => launch(output));

        Assert.Equal(expected, output);
    }
}
