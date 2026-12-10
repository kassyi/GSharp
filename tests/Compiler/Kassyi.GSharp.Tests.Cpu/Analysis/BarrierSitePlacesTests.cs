#nullable enable
using Kassyi.GSharp.Tests.Shared.Helpers;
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

    // The forms of a device function that the walk of the kernel follows: a local function, a generic method and a method
    // of a struct; the places are those of the Gpu.SyncThreads inside them
    private const string MoreFile = "BarrierSitePlacesMoreCases.cs";

    private static readonly Compilation s_moreCompilation = RoslynTestUtility.CreateCompilationAt(
        MoreFile,
        RoslynTestUtility.ReadTestCase("Analysis/BarrierSitePlacesMoreCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LocalFunctionKernel", "(31,13)", "(35,9)")]
    [InlineData("GenericDeviceFunctionKernel", "(22,9)", "(43,9)")]
    [InlineData("StructMethodKernel", "(13,9)", "(52,9)")]
    [InlineData("BarrierBeforeAndGridSyncAfterGridAggregateKernel", "(66,33)", "(68,9)")]
    public void Collect_DeviceFunctionForms_ReturnsThePlaceInsideThem(string name, string barrier, string gridSync)
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetMoreKernel(name), s_moreCompilation);

        Assert.Equal([MoreFile + barrier], barriers.ToArray());
        Assert.Equal([MoreFile + gridSync], gridSyncs.ToArray());
    }

    // The grid aggregate (AsParallel) of a kernel is a computation of each thread: it makes the kernel cooperative and
    // waits at no barrier, so no thread can wait there while another waits at a Gpu.SyncThreads
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_KernelWithOnlyAGridAggregate_ReturnsNone()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetMoreKernel("GridAggregateKernel"), s_moreCompilation);

        Assert.Empty(barriers);
        Assert.Empty(gridSyncs);
    }

    // A device function of another assembly: its record says whether it reaches a block barrier (it does for a function
    // that reaches only a grid sync as well) and whether it reaches a grid sync, not where
    private static readonly Compilation s_importedCompilation = DeviceLibraryBuilder.CreateConsumer(
        RoslynTestUtility.ReadTestCase("Analysis/BarrierSitePlacesImportedCases.cs"),
        DeviceLibraryBuilder.Build(
            "StackTraitsLib",
            null,
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportStackTraitsLibrary.cs")));

    private const string ImportedFile = "consumer.cs";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Collect_ImportedBlockBarrierFunction_NamesTheCall()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetImportedKernel("ImportedBlockBarrierKernel"),
            s_importedCompilation);

        Assert.Equal([ImportedFile + "(14,33)"], barriers.ToArray());
        Assert.Equal([ImportedFile + "(15,9)"], gridSyncs.ToArray());
    }

    // The call of an imported function that reaches a grid sync is a candidate of the block barriers too (the record does
    // not say whether it reaches a Gpu.SyncThreads), but after the Gpu.SyncThreads that is known to be one, so that the
    // first place that the report names is not the call of a grid sync alone
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_ImportedGridSyncFunction_IsACandidateOfTheBlockBarriersAfterTheKnownOnes()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(GetImportedKernel("ImportedGridSyncFirstKernel"),
            s_importedCompilation);

        Assert.Equal([ImportedFile + "(24,33)", ImportedFile + "(23,9)"], barriers.ToArray());
        // The calls of the kernel itself come before those of the functions it calls, which are in call order
        Assert.Equal([ImportedFile + "(25,9)", ImportedFile + "(23,9)"], gridSyncs.ToArray());
        Assert.Equal(
            "one of 2 places, the first " + ImportedFile + "(24,33)",
            BarrierSitePlaces.Describe(barriers)
        );
    }

    // The call of the grid sync is reached first, in a device function that the kernel calls before the one with the
    // Gpu.SyncThreads: the order of the calls would put it first, the candidates of the block barriers put it last
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_ImportedGridSyncInEarlierFunction_StillFollowsTheKnownBlockBarrier()
    {
        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(
            GetImportedKernel("ImportedGridSyncInEarlierFunctionKernel"), s_importedCompilation);

        Assert.Equal([ImportedFile + "(47,9)", ImportedFile + "(41,9)"], barriers.ToArray());
        Assert.Equal([ImportedFile + "(35,9)", ImportedFile + "(41,9)"], gridSyncs.ToArray());
        Assert.Equal(
            "one of 2 places, the first " + ImportedFile + "(47,9)",
            BarrierSitePlaces.Describe(barriers)
        );
    }

    // The text of a place names the file without its folder, so two files of one name with a barrier at the same line and
    // column read alike; they are two calls, which the count of the candidates must show
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Collect_TwoFilesOfOneNameWithABarrierAtTheSamePosition_ListsBoth()
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
            ("First/Waiter.cs", RoslynTestUtility.ReadTestCase("Analysis/BarrierSitePlacesSameNameFirst.cs")),
            ("Second/Waiter.cs", RoslynTestUtility.ReadTestCase("Analysis/BarrierSitePlacesSameNameSecond.cs"))
        );
        var kernel = (compilation.GetTypeByMetadataName("BarrierSitePlacesSameNameCases.Kernels") ??
                      throw new InvalidOperationException("Type 'Kernels' not found."))
            .GetMembers("TwoFilesOfOneNameKernel")
            .OfType<IMethodSymbol>()
            .First();

        var (barriers, gridSyncs) = BarrierSitePlaces.Collect(kernel, compilation);

        Assert.Equal(["Waiter.cs(10,9)", "Waiter.cs(10,9)"], barriers.ToArray());
        Assert.Single(gridSyncs);
        Assert.Equal("one of 2 places, the first Waiter.cs(10,9)", BarrierSitePlaces.Describe(barriers));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DescribeKernel_WithoutCompilation_NamesTheUnknownPlaceOfBothKinds()
    {
        var kernel = GetKernel("OnlyTheKernelKernel");

        Assert.Equal((SourcePlace.Unknown, SourcePlace.Unknown), BarrierSitePlaces.DescribeKernel(kernel, null));
        Assert.Equal((Place("(38,33)"), Place("(39,9)")), BarrierSitePlaces.DescribeKernel(kernel, s_compilation));
    }

    private static IMethodSymbol GetKernel(string name) =>
        (s_compilation.GetTypeByMetadataName("BarrierSitePlacesCases.Kernels") ??
         throw new InvalidOperationException("Type 'Kernels' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();

    private static IMethodSymbol GetMoreKernel(string name) =>
        (s_moreCompilation.GetTypeByMetadataName("BarrierSitePlacesMoreCases.Kernels") ??
         throw new InvalidOperationException("Type 'Kernels' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();

    private static IMethodSymbol GetImportedKernel(string name) =>
        (s_importedCompilation.GetTypeByMetadataName("BarrierSitePlacesImportedCase.ImportedKernels") ??
         throw new InvalidOperationException("Type 'ImportedKernels' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();
}
