#nullable enable
using System.IO;
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The CUDA C++ of a device function written from the IR against the CUDA C++ the syntax route writes: the text and
/// every side output are the same for each method that takes the IR route, and a method that does not take it, or a
/// kernel, is written as before.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrCudaRouteTests(ITestOutputHelper output)
{
    private const string DifferencesFile = "IrCppRouteDifferences.Cuda.expected.yml";
    private const int SampleSize = 5;
    private const string NullSpellingKind = "NullSpelling";
    private const string SessionFailure = "// GSharp Transpilation failed for ";

    private static readonly CppBodyProfile s_cuda = CppBodyProfile.For(new GSharpCudaDialect());
    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());
    private static readonly CppBodyProfile s_stack = CppBodyProfile.For(new StackCppDialect());

    private static readonly Lazy<CorpusScan> s_scan = new(ScanCorpus);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_ExactDeviceFunctions_AreByteIdenticalToTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect());

            Assert.True(comparison.Ir.UsedIr, name + " did not take the IR route");
            Assert.False(comparison.Legacy.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
            AssertSameSideOutputs(comparison, name);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusEligibleMethods_AreIdenticalExceptTheListedDifferences()
    {
        var eligible = s_scan.Value.Methods.Where(static result => result.Comparison is not null).ToArray();

        Assert.NotEmpty(eligible);
        var differing = eligible
            .Where(static result => result.Comparison?.Legacy.Source != result.Comparison?.Ir.Source)
            .ToArray();

        // A difference fits a kind only when its method holds a null constant: the IR spells null, default and
        // default(T) by the type, the syntax route by the shape of the syntax. Any other difference fits no kind
        var unlisted = differing
            .Where(static result => !result.HoldsNull)
            .Select(static result => result.Method.ToString())
            .ToArray();
        Assert.Empty(unlisted);

        IrExpectedFiles.AssertMatches(DifferencesFile, RenderDifferences([.. differing.Select(static result =>
            (NullSpellingKind, result.Method.File + " " + result.Method.Method,
                LinesDiffering(result.Comparison?.Legacy.Source ?? "", result.Comparison?.Ir.Source ?? "")))
            .OrderBy(static difference => difference.Item2, StringComparer.Ordinal)]), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CudaIrRoute_ReachedTheWriterForEveryEligibleMethod()
    {
        var reached = s_scan.Value.Methods
            .Where(static result => result.UsesIr)
            .Select(static result => result.Method.ToString())
            .OrderBy(static method => method, StringComparer.Ordinal)
            .ToArray();
        var eligible = IrBodyEligibilityTests.CudaEntries
            .Where(static entry => entry is { InPopulation: true, Reason: IrBodyIneligibility.None })
            .Select(static entry => entry.Method.ToString())
            .OrderBy(static method => method, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(eligible);
        Assert.Equal(eligible, reached);

        // The writer ran (observed at its Write stage) for each of them, but for a method whose return type the
        // session refuses: the generation stops before the body, in the syntax route as well. Ext.Missing (object) and
        // Ext.Stamp (DateTime) are extension block members of a case whose types are not device types on purpose, and
        // ArrayAsEnumerable and NoYield (IEnumerable<int>) belong to diagnostic cases that return a sequence on purpose
        var stoppedBeforeTheBody = s_scan.Value.Methods
            .Where(static result => result.UsesIr &&
                                    result.Comparison?.Legacy.Source.StartsWith(SessionFailure,
                                        StringComparison.Ordinal) == true)
            .Select(static result => result.Method.Method)
            .OrderBy(static method => method, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["CSharp1And2Forms.ArrayAsEnumerable", "Ext.Missing", "Ext.Stamp",
                "IteratorConsumptionSadPathKernels.NoYield", "SiteOracleKernels.Pick", "SiteOracleKernels.PickH"],
            stoppedBeforeTheBody);
        Assert.All(s_scan.Value.Methods.Where(static result => result.UsesIr),
            result => Assert.True(
                result.Comparison?.Ir.UsedIr == true || stoppedBeforeTheBody.Contains(result.Method.Method),
                result.Method.ToString()));
        Assert.All(s_scan.Value.Methods.Where(static result => result.UsesIr &&
                                                              result.Comparison?.Ir.UsedIr != true),
            result => Assert.Equal(result.Comparison?.Legacy.Source, result.Comparison?.Ir.Source));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelsAndSuspendingFunctions_StayOnTheLegacyRoute()
    {
        var scan = s_scan.Value;

        // The suspending functions are in the population of the CUDA route, and the barrier or the warp operation
        // they hold is a call that the writer has no row for yet
        Assert.NotEmpty(scan.Kernels);
        Assert.NotEmpty(scan.SuspendingFunctions);
        foreach (var result in scan.Kernels.Concat(scan.SuspendingFunctions))
        {
            var comparison = Assert.IsType<IrRouteComparison>(result.Comparison);
            Assert.False(comparison.Ir.UsedIr, result.Method.ToString());
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    // A device function with a delegate local is spelled with auto on CUDA: it stays on the syntax route, and the
    // same method takes the IR route on the plain native route
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_DelegateLocals_StayOnTheLegacyRouteOnCudaOnly()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "NullForms");

        var cuda = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect());
        var plain = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

        Assert.False(cuda.Ir.UsedIr);
        Assert.Equal(cuda.Legacy.Source, cuda.Ir.Source);
        Assert.True(plain.Ir.UsedIr);
    }

    // The nullable and array null forms hold no delegate, so they are written from the IR on CUDA too, by the type
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_NullSpellingKernels_NullableAndArrayFunctionsTakeTheIrRoute()
    {
        var compilation = RoslynTestUtility.CreateCompilation(File.ReadAllText(RepositoryPaths.Combine("tests",
            "Compiler", "Kassyi.GSharp.Tests.Cpu", "Backends", "Cpp", "IrNullSpellingKernels.cu.cs")));
        const string Type = "Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrNullSpellingKernels";

        foreach (var name in new[] { "NullableInt", "NullableDouble", "NullArrays" })
        {
            var method = IrTestCases.FindMethod(compilation, Type, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect());

            Assert.True(comparison.Ir.UsedIr, name + " did not take the IR route");
            Assert.False(comparison.Legacy.UsedIr, name);
        }

        var delegates = IrCppRouteComparer.Compare(compilation,
            IrTestCases.FindMethod(compilation, Type, "NullDelegates"), new GSharpCudaDialect());
        Assert.False(delegates.Ir.UsedIr);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackDialect_StillStaysOnTheLegacyRouteWhenCudaIsAsked()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(),
                IrRouteRequest.Native | IrRouteRequest.Cuda);

            Assert.False(comparison.Ir.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_NativeOnlyRequest_DoesNotTakeTheCudaRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "ReturnsLocal");
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);

        MethodEmissionPlan nativeOnly;
        MethodEmissionPlan cudaOnly;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
        {
            nativeOnly = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Cuda))
        {
            cudaOnly = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        Assert.False(nativeOnly.UsesIr(s_cuda));
        Assert.True(nativeOnly.UsesIr(s_plain));
        Assert.True(cudaOnly.UsesIr(s_cuda));
        Assert.False(cudaOnly.UsesIr(s_plain));
    }

    // One plan is written for the two dialects, as the generator does (it writes CUDA and the native C++ of every
    // method): each route writes its own body from its own decisions
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_OneRoute_DoesNotDecideAnother()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "ConstantForms");
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        var legacyPlan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        var cudaLegacy = IrCppRouteComparer.Generate(in legacyPlan, new GSharpCudaDialect());
        var plainLegacy = IrCppRouteComparer.Generate(in legacyPlan, new StandardCppDialect());

        MethodEmissionPlan plan;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native | IrRouteRequest.Cuda))
        {
            plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        var cuda = IrCppRouteComparer.Generate(in plan, new GSharpCudaDialect());
        var plain = IrCppRouteComparer.Generate(in plan, new StandardCppDialect());
        var cudaAgain = IrCppRouteComparer.Generate(in plan, new GSharpCudaDialect());

        Assert.True(cuda.UsedIr);
        Assert.True(plain.UsedIr);
        Assert.Equal(cudaLegacy.Source, cuda.Source);
        Assert.Equal(plainLegacy.Source, plain.Source);
        Assert.Equal(cudaLegacy.Source, cudaAgain.Source);
    }

    // A [GpuKernel] that also carries [GpuDeviceFunction] is no device function of the CUDA route
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelEntryWithADeviceAttribute_StaysOnTheLegacyRoute(bool generatedAsKernel)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "using Kassyi.GSharp.Core;\n" +
            "public static class IrBothAttributes\n" +
            "{\n" +
            "    [GpuKernel, GpuDeviceFunction]\n" +
            "    public static void Entry(int[] data) { int x = 1; }\n" +
            "}\n");
        var method = IrTestCases.FindMethod(compilation, "IrBothAttributes", "Entry");

        var comparison = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect(),
            isKernel: generatedAsKernel);

        Assert.False(comparison.Ir.UsedIr);
        Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
    }

    // The population of each route: the plain native route takes the device functions that do not suspend; CUDA takes
    // the suspending ones as well (they are ordinary functions there) but not a function that reaches a dynamic
    // SharedMemory<T> through itself or through a callee, whose signature takes the hidden table of regions; the
    // stack route and the kernels take none yet
    [Theory]
    [InlineData("Plain", true, true, false)]
    [InlineData("Suspends", true, false, false)]
    [InlineData("ReachesDynamic", false, true, false)]
    [InlineData("CallsReachingDynamic", false, true, false)]
    [InlineData("StaticShared", true, true, false)]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_DeviceFunctions_FollowTheRoute(string name, bool cuda, bool plain, bool stack)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "using Kassyi.GSharp.Core;\n" +
            "public static class IrPopulation\n" +
            "{\n" +
            "    [GpuDeviceFunction] public static void Plain(int n) { int x = n; }\n" +
            "    [GpuDeviceFunction] public static void Suspends(int n) { Gpu.SyncThreads(); }\n" +
            "    [GpuDeviceFunction]\n" +
            "    public static int ReachesDynamic(int n) { var m = new SharedMemory<int>(n); return 0; }\n" +
            "    [GpuDeviceFunction] public static void CallsReachingDynamic(int n) { ReachesDynamic(n); }\n" +
            "    [GpuDeviceFunction]\n" +
            "    public static int StaticShared(int n) { var m = new SharedMemory<int>(8); return 0; }\n" +
            "}\n");
        var method = IrTestCases.FindMethod(compilation, "IrPopulation", name);
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);

        var plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);

        Assert.Equal(cuda, plan.IsInIrPopulation(s_cuda));
        Assert.Equal(plain, plan.IsInIrPopulation(s_plain));
        Assert.Equal(stack, plan.IsInIrPopulation(s_stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_Kernel_IsInNoRoute()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "using Kassyi.GSharp.Core;\n" +
            "public static class IrPopulationKernels\n" +
            "{\n" +
            "    [GpuKernel] public static void Entry(int[] data) { int x = 1; }\n" +
            "}\n");
        var method = IrTestCases.FindMethod(compilation, "IrPopulationKernels", "Entry");
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);

        var plan = MethodEmissionPlan.Create(declaration, model, isKernel: true);

        Assert.False(plan.IsInIrPopulation(s_cuda));
        Assert.False(plan.IsInIrPopulation(s_plain));
        Assert.False(plan.IsInIrPopulation(s_stack));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SuspendingAndDynamicFunctions_AreWrittenAsBefore()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "using Kassyi.GSharp.Core;\n" +
            "public static class IrPopulationOutput\n" +
            "{\n" +
            "    [GpuDeviceFunction] public static void Suspends(int n) { Gpu.SyncThreads(); }\n" +
            "    [GpuDeviceFunction]\n" +
            "    public static int ReachesDynamic(int n) { var m = new SharedMemory<int>(n); return 0; }\n" +
            "    [GpuDeviceFunction] public static void CallsReachingDynamic(int n) { ReachesDynamic(n); }\n" +
            "}\n");
        foreach (var name in new[] { "Suspends", "ReachesDynamic", "CallsReachingDynamic" })
        {
            var method = IrTestCases.FindMethod(compilation, "IrPopulationOutput", name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect());

            Assert.False(comparison.Ir.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    private static void AssertSameSideOutputs(IrRouteComparison comparison, string method)
    {
        Assert.True(comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes), method + ": includes");
        Assert.True(comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites), method + ": error sites");
        Assert.True(comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites), method + ": throw sites");
        Assert.True(comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions),
            method + ": struct definitions");
        Assert.True(comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures), method + ": failures");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusSideOutputs_MatchTheLegacyRoute()
    {
        var reached = s_scan.Value.Methods.Where(static result => result.UsesIr).ToArray();

        Assert.NotEmpty(reached);
        foreach (var result in reached)
        {
            AssertSameSideOutputs(Assert.IsType<IrRouteComparison>(result.Comparison), result.Method.ToString());
        }
    }

    private static List<string> LinesOf(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private static List<string> LinesOnlyIn(string text, string other)
    {
        var otherLines = LinesOf(other);
        return LinesOf(text).Where(line => !otherLines.Contains(line)).ToList();
    }

    // The larger of the numbers of lines that each text has and the other has not
    private static int LinesDiffering(string legacy, string ir) =>
        Math.Max(LinesOnlyIn(legacy, ir).Count, LinesOnlyIn(ir, legacy).Count);

    private static bool HoldsNullConstant(IMethodSymbol symbol, Compilation compilation) =>
        IrBodyFronts.Create(symbol, compilation, CancellationToken.None).Classified is { } classified &&
        IrNodeChildren.Exists(classified.Body, static node => node is IrConstant { Value: null });

    // The differences, by kind: the kind, the method, the lines they differ in
    private static string RenderDifferences(IReadOnlyList<(string Kind, string Method, int Lines)> differences) =>
        "# The differences between the IR route and the syntax route of the device functions of the corpus that\n" +
        "# take the IR route of Cuda, by kind of difference: the kind, the method and the number of lines\n" +
        "# that differ. Generate_CorpusEligibleMethods_AreIdenticalExceptTheListedDifferences fails on a\n" +
        "# difference that fits no kind.\n" +
        "#\n" +
        "#   NullSpelling: the IR holds null, default and default(T) as one constant and spells it by its type (the\n" +
        "#                 empty view for an array, the zero value for any other type); the syntax route spells\n" +
        "#                 each by the shape of the syntax. The value is the same.\n" +
        "differences:" + (differences.Count == 0
            ? " []\n"
            : "\n" + string.Concat(differences.Select(static difference =>
                $"  - {{kind: \"{difference.Kind}\", method: \"{difference.Method}\", lines: {difference.Lines}}}\n")));

    private static CorpusScan ScanCorpus()
    {
        var methods = new ConcurrentBag<ScanResult>();
        var kernels = new ConcurrentBag<ScanResult>();
        var suspending = new ConcurrentBag<ScanResult>();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            var sharedKernels = 0;
            var sharedSuspending = 0;
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not { } symbol ||
                        !GpuExecutionSpace.IsGpuFunction(symbol) || !declaration.HasBody() ||
                        GenericDefinitions.IsLeftOut(symbol, compilation))
                    {
                        continue;
                    }

                    var where = IrCoverageInputs.Locate(tree, symbol);
                    if (symbol.HasAttribute(KnownAttributes.GpuKernel))
                    {
                        // The kernels of the shared compilation are the ones that compile as a whole
                        if (ReferenceEquals(compilation, RoslynTestUtility.SharedCompilation) &&
                            sharedKernels++ < SampleSize)
                        {
                            kernels.Add(new ScanResult(where, false, IrCppRouteComparer.Compare(compilation, symbol,
                                new GSharpCudaDialect(), isKernel: true)));
                        }

                        continue;
                    }

                    var scanned = ScanDeviceFunction(compilation, symbol, declaration, model, where);
                    if (scanned.Kind == MethodEmissionKind.SuspendingDeviceFunction)
                    {
                        // The first ones of the shared compilation, in the order of its trees, so a failure repeats
                        if (ReferenceEquals(compilation, RoslynTestUtility.SharedCompilation) &&
                            sharedSuspending++ < SampleSize)
                        {
                            suspending.Add(scanned.Result with
                            {
                                Comparison = IrCppRouteComparer.Compare(compilation, symbol, new GSharpCudaDialect())
                            });
                        }

                        // A suspending function that takes the IR route is compared like any other
                        if (scanned.Result.UsesIr)
                        {
                            methods.Add(scanned.Result);
                        }
                    }
                    else if (scanned.Kind == MethodEmissionKind.DeviceFunction)
                    {
                        methods.Add(scanned.Result);
                    }
                }
            }
        }, everyKernelFile: true);
        return new CorpusScan([.. methods], [.. kernels], [.. suspending]);
    }

    // The plan made with the CUDA route asked for; the method is compared when the plan writes it from the IR
    private static (MethodEmissionKind Kind, ScanResult Result) ScanDeviceFunction(Compilation compilation,
        IMethodSymbol symbol, MethodDeclarationSyntax declaration, SemanticModel model, IrCorpusMethod where)
    {
        MethodEmissionPlan plan;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Cuda))
        {
            plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        var uses = plan.UsesIr(s_cuda);
        return (plan.Kind, new ScanResult(where, uses,
            uses ? IrCppRouteComparer.Compare(compilation, symbol, new GSharpCudaDialect()) : null,
            uses && HoldsNullConstant(symbol, compilation)));
    }

    private sealed record ScanResult(IrCorpusMethod Method, bool UsesIr, IrRouteComparison? Comparison,
        bool HoldsNull = false);

    private sealed record CorpusScan(IReadOnlyList<ScanResult> Methods, IReadOnlyList<ScanResult> Kernels,
        IReadOnlyList<ScanResult> SuspendingFunctions);
}
