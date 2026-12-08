#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// Verifies the places of <c>Gpu.SyncThreads</c> and <c>Gpu.SyncGrid</c> that a kernel reaches
/// (<see cref="BarrierSitePlaces"/>), which the state-machine CPU paths name in the report of a block whose threads wait
/// at both: the exact place when there is one of each kind, the number of candidates otherwise.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class BarrierSitePlacesTests
{
    private const string File = "BarrierSitePlacesCases.cs";

    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilationAt(
        File,
        RoslynTestUtility.ReadTestCase("Analysis/BarrierSitePlacesCases.cs")
    );

    private static string Place(string lineAndColumn) => File + lineAndColumn;

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("OnlyTheKernelKernel", "(38,33)", "(39,9)")]
    [InlineData("InDeviceFunctionKernel", "(12,9)", "(47,9)")]
    [InlineData("SameFunctionTwiceKernel", "(12,9)", "(56,9)")]
    [InlineData("InGridSyncBodyKernel", "(66,37)", "(63,9)")]
    [InlineData("RecursiveFunctionsKernel", "(25,9)", "(75,9)")]
    public void Collect_OneOfEachKind_ReturnsTheExactPlaces(string name, string barrier, string gridSync)
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetKernel(name), s_compilation);

        Assert.Equal([Place(barrier)], barriers.ToArray());
        Assert.Equal([Place(gridSync)], gridSyncs.ToArray());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_KernelWithThreeGridSyncs_ListsThemInSourceOrder()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetKernel("ThreeGridSyncsKernel"), s_compilation);

        Assert.Equal([Place("(90,33)")], barriers.ToArray());
        Assert.Equal([Place("(88,9)"), Place("(89,9)"), Place("(91,9)")], gridSyncs.ToArray());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_KernelWithoutBarriers_ReturnsNone()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetKernel("NoBarrierKernel"), s_compilation);

        Assert.Empty(barriers);
        Assert.Empty(gridSyncs);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Describe_OnePlace_IsThePlaceItself()
    {
        Assert.Equal(Place("(39,9)"), BarrierSitePlaces.Describe([Place("(39,9)")]));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Describe_ThreePlaces_NamesTheNumberAndTheFirst()
    {
        Assert.Equal(
            "one of 3 places, the first " + Place("(88,9)"),
            BarrierSitePlaces.Describe([Place("(88,9)"), Place("(89,9)"), Place("(91,9)")])
        );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Describe_NoPlace_IsTheUnknownPlace()
    {
        Assert.Equal(SourcePlace.Unknown, BarrierSitePlaces.Describe([]));
    }

    private static IMethodSymbol GetKernel(string name) =>
        (s_compilation.GetTypeByMetadataName("BarrierSitePlacesCases.Kernels") ??
         throw new InvalidOperationException("Type 'Kernels' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();
}
