#nullable enable
using System.IO;
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Naming;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ of a device function written from the IR (<see cref="MethodEmissionPlan.GetIrBodyFor"/>) against the C++ the
/// syntax route writes: the text and every side output are the same for each method that takes the IR route, and a
/// method that does not take it, or a dialect that has no IR route yet, is written as before.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrCppRouteTests(ITestOutputHelper output)
{
    private const string DifferencesFile = "IrCppRouteDifferences.NativePlain.expected.yml";
    private const int SampleSize = 5;
    private const string NullSpellingKind = "NullSpelling";
    private const string SessionFailure = "// GSharp Transpilation failed for ";

    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    private static readonly Lazy<CorpusScan> s_scan = new(ScanCorpus);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_ExactDeviceFunctions_AreByteIdenticalToTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

            Assert.True(comparison.Ir.UsedIr, name + " did not take the IR route");
            Assert.False(comparison.Legacy.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusEligibleMethods_AreIdenticalExceptTheListedDifferences()
    {
        var eligible = s_scan.Value.DeviceFunctions.Where(static result => result.Comparison is not null).ToArray();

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
    public void Generate_NullForms_DifferFromTheLegacyRouteInTheNullSpellingOnly()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "NullForms");

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

        Assert.True(comparison.Ir.UsedIr);
        Assert.NotEqual(comparison.Legacy.Source, comparison.Ir.Source);
        AssertSameSideOutputs(comparison, "NullForms");
        // Two of the seven locals are arrays, which get the empty view (the syntax route writes that for the cast of
        // null alike, so only one of the two lines differs); the other five get the zero value of their type
        var irLines = LinesOf(comparison.Ir.Source);
        Assert.Equal(2, irLines.Count(static line => line.Contains(" = GSharpArray<int>()", StringComparison.Ordinal)));
        var written = LinesOnlyIn(comparison.Ir.Source, comparison.Legacy.Source);
        Assert.Equal(6, written.Count);
        Assert.Equal(5, written.Count(static line =>
            line.Contains(GSharpInternalNames.Prelude.TypedValue + "<", StringComparison.Ordinal)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_IrRoute_ReachedTheWriterForEveryEligibleMethod()
    {
        var reached = s_scan.Value.DeviceFunctions
            .Where(static result => result.UsesIr)
            .Select(static result => result.Method.ToString())
            .OrderBy(static method => method, StringComparer.Ordinal)
            .ToArray();
        var eligible = IrBodyEligibilityTests.Entries
            .Where(static entry => entry is { InPopulation: true, Reason: IrBodyIneligibility.None })
            .Select(static entry => entry.Method.ToString())
            .OrderBy(static method => method, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(eligible);
        Assert.Equal(eligible, reached);

        // The writer ran (observed at its Write stage) for each of them, but for a method whose return type the
        // session refuses: the generation stops before the body, in the syntax route as well
        var stoppedBeforeTheBody = s_scan.Value.DeviceFunctions
            .Where(static result => result.UsesIr &&
                                    result.Comparison?.Legacy.Source.StartsWith(SessionFailure,
                                        StringComparison.Ordinal) == true)
            .Select(static result => result.Method.ToString())
            .ToArray();
        Assert.Equal(2, stoppedBeforeTheBody.Length);
        Assert.All(s_scan.Value.DeviceFunctions.Where(static result => result.UsesIr),
            result => Assert.True(
                result.Comparison?.Ir.UsedIr == true || stoppedBeforeTheBody.Contains(result.Method.ToString()),
                result.Method.ToString()));
        Assert.All(s_scan.Value.DeviceFunctions.Where(static result => result.UsesIr &&
                                                                    result.Comparison?.Ir.UsedIr != true),
            result => Assert.Equal(result.Comparison?.Legacy.Source, result.Comparison?.Ir.Source));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CudaOnlyRequest_DoesNotTakeThePlainNativeRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "ReturnsLocal");
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);

        MethodEmissionPlan cudaOnly;
        MethodEmissionPlan native;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Cuda))
        {
            cudaOnly = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
        {
            native = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        Assert.False(cudaOnly.UsesIr(s_plain));
        Assert.True(native.UsesIr(s_plain));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelsAndSuspendingFunctions_StayOnTheLegacyRoute()
    {
        var scan = s_scan.Value;

        Assert.NotEmpty(scan.Kernels);
        Assert.NotEmpty(scan.SuspendingFunctions);
        foreach (var result in scan.Kernels.Concat(scan.SuspendingFunctions))
        {
            var comparison = Assert.IsType<IrRouteComparison>(result.Comparison);
            Assert.False(comparison.Ir.UsedIr, result.Method.ToString());
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_CudaDialect_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new GSharpCudaDialect(),
                IrRouteRequest.Native | IrRouteRequest.Cuda);

            Assert.False(comparison.Ir.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackDialect_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect());

            Assert.False(comparison.Ir.UsedIr, name);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_OneRoute_DoesNotDecideAnother()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "ConstantForms");
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        var legacyPlan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        var cudaLegacy = IrCppRouteComparer.Generate(in legacyPlan, new GSharpCudaDialect());

        MethodEmissionPlan plan;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native | IrRouteRequest.Cuda))
        {
            plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        // The plain native route writes the method first; the CUDA route of the same plan is still the syntax route
        var plain = IrCppRouteComparer.Generate(in plan, new StandardCppDialect());
        var cuda = IrCppRouteComparer.Generate(in plan, new GSharpCudaDialect());

        Assert.True(plain.UsedIr);
        Assert.False(cuda.UsedIr);
        Assert.Equal(cudaLegacy.Source, cuda.Source);
    }

    // Generated as a device function (isKernel: false) the plan is of the device function kind, so the attribute of the
    // kernel entry is the only thing that keeps it off the IR route; generated as a kernel, the kind does it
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

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect(),
            isKernel: generatedAsKernel);

        Assert.False(comparison.Ir.UsedIr);
        Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_NullSpellingKernels_DeviceFunctionsTakeTheIrRoute()
    {
        var compilation = RoslynTestUtility.CreateCompilation(File.ReadAllText(RepositoryPaths.Combine("tests",
            "Compiler", "Kassyi.GSharp.Tests.Cpu", "Backends", "Cpp", "IrNullSpellingKernels.cu.cs")));
        const string Type = "Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrNullSpellingKernels";

        // The IR writer ran for each of them (observed at its Write stage), and the syntax route did not
        foreach (var name in new[] { "NullableInt", "NullableDouble", "NullDelegates", "NullArrays" })
        {
            var method = IrTestCases.FindMethod(compilation, Type, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

            Assert.True(comparison.Ir.UsedIr, name + " did not take the IR route");
            Assert.False(comparison.Legacy.UsedIr, name);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SideOutputs_MatchTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        foreach (var name in EligibleDeviceFunctions)
        {
            var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, name);
            var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

            Assert.True(comparison.Ir.UsedIr, name);
            AssertSameSideOutputs(comparison, name);
        }

        foreach (var result in s_scan.Value.DeviceFunctions.Where(static result => result.UsesIr))
        {
            AssertSameSideOutputs(Assert.IsType<IrRouteComparison>(result.Comparison), result.Method.ToString());
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_UsedStructs_AreRegisteredLikeTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "StructLocal");

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect());

        Assert.True(comparison.Ir.UsedIr);
        Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        // The struct is named by its parameter and by the locals; its definition is collected in front of the method
        Assert.NotEmpty(comparison.Legacy.StructDefinitions);
        Assert.Equal(string.Join("\n----\n", comparison.Legacy.StructDefinitions),
            string.Join("\n----\n", comparison.Ir.StructDefinitions));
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
        "# take the IR route of NativePlain, by kind of difference: the kind, the method and the number of lines\n" +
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
        var deviceFunctions = new ConcurrentBag<ScanResult>();
        var kernels = new ConcurrentBag<ScanResult>();
        var suspending = new ConcurrentBag<ScanResult>();
        var suspendingTaken = 0;
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            var sharedKernels = 0;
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
                                new StandardCppDialect(), isKernel: true)));
                        }

                        continue;
                    }

                    var scanned = ScanDeviceFunction(compilation, symbol, declaration, model, where);
                    if (scanned.Kind == MethodEmissionKind.SuspendingDeviceFunction &&
                        Interlocked.Increment(ref suspendingTaken) <= SampleSize)
                    {
                        suspending.Add(scanned.Result with
                        {
                            Comparison = IrCppRouteComparer.Compare(compilation, symbol, new StandardCppDialect())
                        });
                    }
                    else if (scanned.Kind == MethodEmissionKind.DeviceFunction)
                    {
                        deviceFunctions.Add(scanned.Result);
                    }
                }
            }
        }, everyKernelFile: true);
        return new CorpusScan([.. deviceFunctions], [.. kernels], [.. suspending]);
    }

    // The plan made with the plain native route asked for; the method is compared when the plan writes it from the IR
    private static (MethodEmissionKind Kind, ScanResult Result) ScanDeviceFunction(Compilation compilation,
        IMethodSymbol symbol, MethodDeclarationSyntax declaration, SemanticModel model, IrCorpusMethod where)
    {
        MethodEmissionPlan plan;
        using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
        {
            plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        var uses = plan.UsesIr(s_plain);
        return (plan.Kind, new ScanResult(where, uses,
            uses ? IrCppRouteComparer.Compare(compilation, symbol, new StandardCppDialect()) : null,
            uses && HoldsNullConstant(symbol, compilation)));
    }

    private sealed record ScanResult(IrCorpusMethod Method, bool UsesIr, IrRouteComparison? Comparison,
        bool HoldsNull = false);

    private sealed record CorpusScan(IReadOnlyList<ScanResult> DeviceFunctions, IReadOnlyList<ScanResult> Kernels,
        IReadOnlyList<ScanResult> SuspendingFunctions);
}
