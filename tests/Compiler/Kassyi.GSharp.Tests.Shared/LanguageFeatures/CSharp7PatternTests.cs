#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Patterns of C# 7 that device code runs as C# defines them, on the managed path and on the native path of the
/// project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp7PatternTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DeclarationPattern_IntLongNullableAndStructForms_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 9];
        var expected = new int[ThreadCount * 9];
        for (int t = 0; t < ThreadCount; t++)
        {
            int v = t - 16;
            long w = v;
            int? n = t % 2 == 0 ? t : null;
            var pt = new PatternPoint { X = t };
            long? maybeLong = t % 3 == 0 ? t : null;
            PatternPoint? maybePoint = null;
            if (t % 4 == 0)
            {
                maybePoint = new PatternPoint { X = t };
            }

            int k = t;
            int loop = 0;
            while (k is int s && s > 0)
            {
                loop += s;
                k -= 7;
            }

            expected[t] = v is int i && i > 0 ? i : -1;
            expected[t + 32] = (n is int m ? m : -99) + (n is null ? 1000 : 0);
            expected[t + 64] = !(v is int j) ? 0 : j + 1;
            expected[t + 96] = loop;
            expected[t + 128] = (v is int p && p > 0) || (v is int q && q < -8) ? 1 : 0;
            expected[t + 160] = w is long l && l < 0 ? (int)-l : 99;
            expected[t + 192] = pt is PatternPoint r ? r.X + 1 : 0;
            expected[t + 224] = maybeLong is long ml ? (int)ml : -7;
            expected[t + 256] = maybePoint is PatternPoint mp ? mp.X + 1 : -8;
        }

        // The forms that pick the branch really split the threads
        Assert.Contains(901, expected[32..64]);
        Assert.Contains(-1, expected[0..32]);
        Assert.Contains(-7, expected[224..256]);
        Assert.Contains(-8, expected[256..288]);
        Assert.Contains(9, expected[256..288]);

        Run(managed, () => CSharp7PatternKernels.LaunchDeclarationPatternKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
