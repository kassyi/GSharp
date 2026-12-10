#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrSplitPolicyTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ of a kernel written for the native stack model from the IR (<see cref="MethodEmissionPlan.GetIrBodyFor"/>)
/// against the C++ the syntax route writes: the text and every side output are the same for each kernel that takes the
/// IR route, and a kernel that does not take it, or a dialect that has no IR route for kernels, is written as before.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrCppStackRouteTests(ITestOutputHelper output)
{
    private const string NewInputFile = "IrCppStackKernels.cs";

    private static readonly CppBodyProfile s_stack = CppBodyProfile.For(new StackCppDialect());
    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());
    private static readonly CppBodyProfile s_cuda = CppBodyProfile.For(new GSharpCudaDialect());

    private static readonly Lazy<StackCorpus> s_corpus = new(ScanCorpus);

    /// <summary>The kernels of the input that the stack route writes from the IR.</summary>
    public static TheoryData<string> TargetKernels { get; } =
        [.. BarrierOnlyKernels.Select(static kernel => kernel.Name), .. OperatorKernels];

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_StackKernels_BothFormsAreByteIdenticalToTheLegacyRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        // The native stack form
        var stack = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);
        Assert.True(stack.Ir.UsedIr, name + " did not take the IR route");
        Assert.False(stack.Legacy.UsedIr, name);
        Assert.True(PlanWithIr(compilation, method, isKernel: true).UsesIr(s_stack), name);
        Assert.True(stack.Legacy.Source == stack.Ir.Source,
            $"{name}\n--- syntax route\n{stack.Legacy.Source}\n--- IR route\n{stack.Ir.Source}");

        // The state machine form is the other one that a kernel is written in; it never takes the IR route
        var plain = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect(), isKernel: true);
        Assert.False(plain.Ir.UsedIr, name);
        Assert.False(PlanWithIr(compilation, method, isKernel: true).UsesIr(s_plain), name);
        Assert.True(plain.Legacy.Source == plain.Ir.Source,
            $"{name}\n--- syntax route\n{plain.Legacy.Source}\n--- IR route\n{plain.Ir.Source}");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusStackKernels_AreByteIdenticalToTheLegacyStackRoute()
    {
        var taken = s_corpus.Value.Kernels;
        Assert.NotEmpty(taken);
        var others = taken.Count(static kernel => !kernel.InNewInput);
        output.WriteLine($"Kernels of the corpus that the stack route writes from the IR: {taken.Count}, " +
                         $"outside the input of this test class: {others}, kernels in the corpus: {s_corpus.Value.Total}");

        var differing = new List<string>();
        var withSites = 0;
        foreach (var kernel in taken)
        {
            var comparison = IrCppRouteComparer.Compare(kernel.Compilation, kernel.Symbol, new StackCppDialect(),
                isKernel: true);
            if (!comparison.Ir.UsedIr || comparison.Legacy.Source != comparison.Ir.Source ||
                !SameSideOutputs(comparison))
            {
                differing.Add(kernel.Where + (comparison.Ir.UsedIr ? "" : " (the IR route did not run)"));
            }

            if (comparison.Ir.ErrorSites.Length > 0)
            {
                withSites++;
            }
        }

        output.WriteLine($"Kernels with entries in the error site table: {withSites}");
        Assert.Empty(differing);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_EligibleStackKernels_SplitOnlyAtBarrierStatements()
    {
        var taken = s_corpus.Value.Kernels;
        Assert.True(taken.Count >= BarrierOnlyKernels.Length, $"Only {taken.Count} kernels take the stack route.");

        foreach (var kernel in taken)
        {
            var front = IrBodyFronts.Create(kernel.Symbol, kernel.Compilation, CancellationToken.None);
            var result = IrBodyLowering.TryLower(front, s_stack, CancellationToken.None);
            var body = Assert.IsType<IrBody>(result.Body);

            var splits = 0;
            var statements = 0;
            foreach (var node in IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body))
            {
                if (node is IrCall { Classification.Split.IsSplit: true })
                {
                    splits++;
                }

                if (node is IrExpressionStatement { Expression: IrCall { Classification.Split.IsSplit: true } call } &&
                    IrInPlaceBarrier.IsBare(call))
                {
                    statements++;
                }
            }

            Assert.True(splits >= 1, kernel.Where + ": no split call");
            Assert.True(splits == statements, $"{kernel.Where}: {splits} split calls, {statements} barrier statements");
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackKernelsWithAnObstacle_StayOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackNoBarrier");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        Assert.Equal(NativeStackObstacle.NoBlockBarrier,
            NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Theory]
    [InlineData("StackBarrierInCallee", true)]
    [InlineData("StackBarrierThenSuspendingCall", true)]
    [InlineData("StackBarrierThenShuffle", false)]
    [InlineData("StackShuffleOnly", false)]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackKernelsWithOtherSplits_StayOnTheLegacyRoute(string name, bool classifiesAsStackKernel)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);
        var plan = PlanWithIr(compilation, method, isKernel: true);

        var obstacle = NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel);
        output.WriteLine($"{name}: Classify {obstacle}");
        if (classifiesAsStackKernel)
        {
            Assert.Equal(NativeStackObstacle.None, obstacle);
        }

        // The kernel may be in the population of the route, and the scan of its body still stops it
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var lowered = IrBodyLowering.TryLower(front, s_stack, CancellationToken.None);
        output.WriteLine($"{name}: lowering {lowered.Reason} {lowered.Detail}");
        Assert.Equal(IrBodyIneligibility.SplitCall, lowered.Reason);
        AssertStaysOnTheLegacyRoute(compilation, method, in plan, checksPopulation: false);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelThatReachesActiveMask_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierActiveMask");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        output.WriteLine("StackBarrierActiveMask: Classify " +
                         NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        Assert.False(plan.WritesDeclaredBody(s_stack));
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_ExpressionBodiedKernel_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierExpressionBody");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        output.WriteLine("StackBarrierExpressionBody: Classify " +
                         NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        Assert.Null(plan.Declaration.Body);
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelWithAByAddressParameter_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierByAddress");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        Assert.True(plan.TwoFormsPlan.HasTwoForms);
        Assert.Equal(NativeStackObstacle.None,
            NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_SuspendingDeviceFunctionStackForm_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackCallee");
        var legacyPlan = PlanWithoutIr(compilation, method, isKernel: false);
        var irPlan = PlanWithIr(compilation, method, isKernel: false);

        Assert.Equal(MethodEmissionKind.SuspendingDeviceFunction, irPlan.Kind);
        Assert.False(irPlan.UsesIr(s_stack));
        var legacySignature = MethodTranspiler.GenerateCudaSignature(in legacyPlan, static _ => { },
            new StackCppDialect());
        var irSignature = MethodTranspiler.GenerateCudaSignature(in irPlan, static _ => { }, new StackCppDialect());
        Assert.Equal(legacySignature, irSignature);
        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(),
            withErrorSiteTable: false);
        Assert.False(comparison.Ir.UsedIr);
        Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_PlanWhoseKindAndAttributeDisagree_IsNotInTheStackPopulation()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var kernel = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierOnly");
        var function = IrTestCases.FindMethod(compilation, StackKernelType, "StackCalleeNoArguments");

        var kernelAsFunction = PlanWithIr(compilation, kernel, isKernel: false);
        var functionAsKernel = PlanWithIr(compilation, function, isKernel: true);

        Assert.False(kernelAsFunction.IsInIrPopulation(s_stack));
        Assert.False(functionAsKernel.IsInIrPopulation(s_stack));
    }

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.SadPath)]
    public void Generate_OtherDialects_KeepKernelsOnTheLegacyRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        var plan = PlanWithIr(compilation, method, isKernel: true, IrRouteRequest.Native | IrRouteRequest.Cuda);

        Assert.False(plan.IsInIrPopulation(s_plain), name);
        Assert.False(plan.IsInIrPopulation(s_cuda), name);
        Assert.False(plan.UsesIr(s_plain), name);
        Assert.False(plan.UsesIr(s_cuda), name);
    }

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SideOutputs_MatchTheLegacyStackRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);

        Assert.True(comparison.Ir.UsedIr, name);
        AssertSameSideOutputs(comparison, name);
    }

    private static void AssertStaysOnTheLegacyRoute(Compilation compilation, IMethodSymbol method,
        in MethodEmissionPlan plan, bool checksPopulation = true)
    {
        if (checksPopulation)
        {
            Assert.False(plan.IsInIrPopulation(s_stack), method.Name);
        }

        Assert.False(plan.UsesIr(s_stack), method.Name);
        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);
        Assert.False(comparison.Ir.UsedIr, method.Name);
        Assert.True(comparison.Legacy.Source == comparison.Ir.Source,
            $"{method.Name}\n--- syntax route\n{comparison.Legacy.Source}\n--- IR route\n{comparison.Ir.Source}");
    }

    private static bool SameSideOutputs(IrRouteComparison comparison) =>
        comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes) &&
        comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites) &&
        comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites) &&
        comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions) &&
        comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures);

    private static void AssertSameSideOutputs(IrRouteComparison comparison, string method)
    {
        Assert.True(comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes), method + ": includes");
        Assert.True(comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites), method + ": error sites");
        Assert.True(comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites), method + ": throw sites");
        Assert.True(comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions),
            method + ": struct definitions");
        Assert.True(comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures), method + ": failures");
    }

    private static MethodEmissionPlan PlanWithIr(Compilation compilation, IMethodSymbol method, bool isKernel,
        IrRouteRequest request = IrRouteRequest.Native)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        using (IrCppRouteComparer.AskForIr(request))
        {
            return MethodEmissionPlan.Create(declaration, model, isKernel);
        }
    }

    private static MethodEmissionPlan PlanWithoutIr(Compilation compilation, IMethodSymbol method, bool isKernel)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        return MethodEmissionPlan.Create(declaration, model, isKernel);
    }

    // The kernels of every input of the corpus that the stack route writes from the IR
    private static StackCorpus ScanCorpus()
    {
        var taken = new ConcurrentBag<StackKernel>();
        var total = 0;
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not { } symbol ||
                        !symbol.HasAttribute(KnownAttributes.GpuKernel) || !declaration.HasBody() ||
                        GenericDefinitions.IsLeftOut(symbol, compilation))
                    {
                        continue;
                    }

                    Interlocked.Increment(ref total);
                    MethodEmissionPlan plan;
                    using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
                    {
                        plan = MethodEmissionPlan.Create(declaration, model, isKernel: true);
                    }

                    if (plan.UsesIr(s_stack))
                    {
                        taken.Add(new StackKernel(IrCoverageInputs.Where(tree, symbol), compilation, symbol,
                            tree.FilePath.EndsWith(NewInputFile, StringComparison.Ordinal)));
                    }
                }
            }
        }, everyKernelFile: true);
        return new StackCorpus([.. taken.OrderBy(static kernel => kernel.Where, StringComparer.Ordinal)], total);
    }

    private sealed record StackKernel(string Where, Compilation Compilation, IMethodSymbol Symbol, bool InNewInput);

    private sealed record StackCorpus(IReadOnlyList<StackKernel> Kernels, int Total);
}
