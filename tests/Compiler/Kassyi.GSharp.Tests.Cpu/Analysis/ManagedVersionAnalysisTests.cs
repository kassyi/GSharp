#nullable enable
using Kassyi.GSharp.Compiler.Extensions;
namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// Verifies which device functions get a managed version (<see cref="ManagedVersionAnalysis"/>, #711, #730) and that
/// the managed versions call the managed versions of the functions they name.
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedVersionAnalysisTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/ManagedVersionCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Functions", "Direct")]
    [InlineData("Functions", "Transitive")]
    [InlineData("Functions", "TwoLevels")]
    [InlineData("Functions", "AddAt")]
    [InlineData("Functions", "PassesMethodGroup")]
    [InlineData("Functions", "PassesExtensionMethodGroup")]
    [InlineData("Functions", "PassesGenericExtensionMethodGroup")]
    [InlineData("Functions", "CallsExtension")]
    [InlineData("Functions", "FloatSumDirect")]
    [InlineData("Functions", "DoubleSumSelector")]
    [InlineData("Functions", "CallsFloatSum")]
    [InlineData("Functions", "InlinePtxDirect")]
    [InlineData("Functions", "InlinePtxUnqualified")]
    [InlineData("Functions", "CallsInlinePtx")]
    [InlineData("Extensions", "Doubled")]
    [InlineData("Extensions", "AddToIndex")]
    [InlineData("Extensions", "AddGeneric")]
    public void Needs_ReachesAnOperatorMacro_IsTrue(string type, string name)
    {
        Assert.True(ManagedVersionAnalysis.Needs(GetMethod(type, name), s_compilation));
        Assert.True(ManagedVersionAnalysis.HasManagedVersion(GetMethod(type, name), s_compilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Plain")]
    [InlineData("CallsPlain")]
    [InlineData("IntSumPlain")]
    [InlineData("UserInlinePtx")]
    public void Needs_ReachesNoOperatorMacro_IsFalse(string name)
    {
        Assert.False(ManagedVersionAnalysis.Needs(GetMethod("Functions", name), s_compilation));
        Assert.False(ManagedVersionAnalysis.HasManagedVersion(GetMethod("Functions", name), s_compilation));
    }

    // The operator macro target writes through its ref parameter: the user's method gives the same result, so the function
    // needs no rewrite (Needs), but its copy reports the access to the race entries, which is why it has a managed version
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HasManagedVersion_FunctionThatOnlyAccessesMemory_ReportsOnly()
    {
        var add = GetMethod("Functions", "Add");

        Assert.False(ManagedVersionAnalysis.Needs(add, s_compilation));
        Assert.True(ManagedVersionAnalysis.NeedsRaceReports(add, s_compilation));
        Assert.True(ManagedVersionAnalysis.HasManagedVersion(add, s_compilation));
    }

    // Only the queried function is cached: a member of a cycle that a walk visits second must not be recorded as false
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Tick", true)]
    [InlineData("Tock", true)]
    [InlineData("Ping", false)]
    [InlineData("Pong", false)]
    public void Needs_Cycle_FollowsWhetherTheCycleReachesAMacro(string name, bool expected)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analysis/ManagedVersionCases.cs"));
        var other = name switch
        {
            "Tick" => "Tock",
            "Tock" => "Tick",
            "Ping" => "Pong",
            _ => "Ping"
        };

        // The other member first, then this one, in a fresh compilation
        Assert.Equal(expected, ManagedVersionAnalysis.Needs(GetMethod(compilation, "Functions", other), compilation));
        Assert.Equal(expected, ManagedVersionAnalysis.Needs(GetMethod(compilation, "Functions", name), compilation));
    }

    // A function that suspends is rewritten in its state machine
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Needs_SuspendingFunction_IsFalse()
    {
        var method = GetMethod("Functions", "Suspends");

        Assert.True(SuspensionAnalysis.IsSuspendingFunction(method, s_compilation));
        Assert.False(ManagedVersionAnalysis.Needs(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void HasDirectRewrite_OnlyForTheBodyItself()
    {
        Assert.True(HasDirectRewrite("Direct"));
        Assert.True(HasDirectRewrite("Suspends"));
        Assert.True(HasDirectRewrite("FloatSumDirect"));
        Assert.True(HasDirectRewrite("DoubleSumSelector"));
        Assert.True(HasDirectRewrite("InlinePtxDirect"));
        Assert.True(HasDirectRewrite("InlinePtxUnqualified"));
        Assert.False(HasDirectRewrite("Transitive"));
        Assert.False(HasDirectRewrite("CallsFloatSum"));
        Assert.False(HasDirectRewrite("CallsInlinePtx"));
        Assert.False(HasDirectRewrite("Plain"));
        Assert.False(HasDirectRewrite("IntSumPlain"));
        Assert.False(HasDirectRewrite("UserInlinePtx"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_CallsTheVersionOfACallee()
    {
        var source = GenerateManagedVersion("Functions", "Transitive");

        Assert.Contains(
            $"public static int {ManagedName("Functions", "Transitive")}(ref global::ManagedVersionCases.Ctx ctx, int a) => global::ManagedVersionCases.Functions.{ManagedName("Functions", "Direct")}(ref ctx, a) + 1;",
            source);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_ExpandsTheOperatorMacro()
    {
        var source = GenerateManagedVersion("Functions", "Direct");

        Assert.Contains($"global::ManagedVersionCases.Functions.{ManagedName("Functions", "Add")}(ref ctx, ref z, x, x);", source);
        Assert.DoesNotContain("z = x + x;", source);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_RewritesFloatAndDoubleSumToSumSequential()
    {
        var floatSource = GenerateManagedVersion("Functions", "FloatSumDirect");
        var doubleSource = GenerateManagedVersion("Functions", "DoubleSumSelector");
        var callerSource = GenerateManagedVersion("Functions", "CallsFloatSum");

        Assert.Contains(
            "global::Kassyi.ZeroAlloc.Linq.StackLinqExtensions.SumSequential(global::Kassyi.ZeroAlloc.Linq.StackLinqExtensions.AsStackEnumerable(data))",
            floatSource);
        Assert.DoesNotContain(".Sum(", floatSource);

        Assert.Contains(
            "global::Kassyi.ZeroAlloc.Linq.StackLinqExtensions.SumSequential(global::Kassyi.ZeroAlloc.Linq.StackLinqExtensions.AsStackEnumerable(data), x => x * 2.0)",
            doubleSource);
        Assert.DoesNotContain(".Sum(", doubleSource);

        Assert.Contains(
            $"global::ManagedVersionCases.Functions.{ManagedName("Functions", "FloatSumDirect")}(data) + 1f",
            callerSource);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_PassesTheVersionOfAMethodGroup()
    {
        var source = GenerateManagedVersion("Functions", "PassesMethodGroup");

        Assert.Contains(
            $"global::Kassyi.GSharp.Core.Gpu.ForUnroll(0, 2, global::ManagedVersionCases.Functions.{ManagedName("Functions", "AddAt")});",
            source);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_BindsTheVersionOfAReducedExtensionMethodGroup()
    {
        var source = GenerateManagedVersion("Functions", "PassesExtensionMethodGroup");

        Assert.Contains(
            $"global::Kassyi.GSharp.Core.Gpu.ForUnroll(0, 2, global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_bind<int[], int>(x, global::ManagedVersionCases.Extensions.{ManagedName("Extensions", "AddToIndex")}));",
            source);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_BindsTheVersionOfAGenericReducedExtensionMethodGroupWithSubstitutedReceiverType()
    {
        var source = GenerateManagedVersion("Functions", "PassesGenericExtensionMethodGroup");

        Assert.Contains(
            $"global::Kassyi.GSharp.Core.Gpu.ForUnroll(0, 2, global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_bind<int[], int>(x, global::ManagedVersionCases.Extensions.{ManagedName("Extensions", "AddGeneric")}));",
            source);
    }

    // The reduced call ctx.Doubled(a) becomes the static call of the version, which has no 'this'
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_CallsTheVersionOfAReducedExtensionCall()
    {
        var caller = GenerateManagedVersion("Functions", "CallsExtension");
        var extension = GenerateManagedVersion("Extensions", "Doubled");

        Assert.Contains(
            $"global::ManagedVersionCases.Extensions.{ManagedName("Extensions", "Doubled")}(ref ctx, a)", caller);
        Assert.Contains(
            $"public static int {ManagedName("Extensions", "Doubled")}(ref global::ManagedVersionCases.Ctx ctx, int a)",
            extension);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_OfACycle_CallsTheOtherVersion()
    {
        var source = GenerateManagedVersion("Functions", "Tick");

        Assert.Contains($"global::ManagedVersionCases.Functions.{ManagedName("Functions", "Tock")}(ref ctx, a - 1)", source);
        Assert.Contains("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]",
            source);
    }

    // A containing class that is not partial gets no managed version, so a managed body calls the user's method (which
    // runs as written) instead of a version that does not exist (CS0117)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HasManagedVersion_OuterClassNotPartial_IsFalseAndNotCalled()
    {
        var nested = GetMethod("Outer+Inner", "Nested");

        Assert.True(ManagedVersionAnalysis.Needs(nested, s_compilation));
        Assert.False(ManagedVersionAnalysis.HasManagedVersion(nested, s_compilation));
        var caller = GenerateManagedVersion("Callers", "CallsNested");
        Assert.Contains("global::ManagedVersionCases.Outer.Inner.Nested(ref ctx, a)", caller);
        Assert.Contains($"global::ManagedVersionCases.Functions.{ManagedName("Functions", "Direct")}(ref ctx, a)", caller);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedRewrite_UserDefinedInlinePtx_IsNotReplacedWithThrow()
    {
        var method = GetMethod("Functions", "UserInlinePtx");
        Assert.True(method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration));
        var body = declaration.GetBodyNode();
        Assert.NotNull(body);

        var model = s_compilation.GetSemanticModel(declaration.SyntaxTree);
        var rewritten = new ManagedExecutionRewriter(model, ManagedBodyKind.ManagedVersion,
                new ManagedAccessorSet(method, s_compilation))
            .Visit(body);

        Assert.NotNull(rewritten);
        Assert.Empty(rewritten.DescendantNodes().OfType<ThrowStatementSyntax>());
        // The qualifier is a name (global::ManagedVersionCases.Lookalike), which an expression never parses to
        var expected = SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.ParseName("global::ManagedVersionCases.Lookalike"),
                SyntaxFactory.IdentifierName("InlinePtx")
            ),
            SyntaxFactory.ParseArgumentList("(\"nop;\")")
        );
        var call = Assert.Single(rewritten.DescendantNodes().OfType<InvocationExpressionSyntax>());
        SyntaxAssert.Equivalent(expected, call);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedRewrite_UnqualifiedInlinePtx_IsReplacedWithThrow()
    {
        var method = GetMethod("Functions", "InlinePtxUnqualified");
        Assert.True(method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration));
        var body = declaration.GetBodyNode();
        Assert.NotNull(body);

        var model = s_compilation.GetSemanticModel(declaration.SyntaxTree);
        var rewritten = new ManagedExecutionRewriter(model, ManagedBodyKind.ManagedVersion,
                new ManagedAccessorSet(method, s_compilation))
            .Visit(body);

        Assert.NotNull(rewritten);
        Assert.Empty(rewritten.DescendantNodes().OfType<InvocationExpressionSyntax>());
        SyntaxAssert.Equivalent(
            "throw new global::System.NotSupportedException(\"Gpu.InlinePtx is not supported by the StandardCppDialect dialect\");",
            Assert.Single(rewritten.DescendantNodes().OfType<ThrowStatementSyntax>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_RewritesQualifiedAndUnqualifiedInlinePtxToThrow()
    {
        var directSource = GenerateManagedVersion("Functions", "InlinePtxDirect");
        var unqualifiedSource = GenerateManagedVersion("Functions", "InlinePtxUnqualified");
        var callerSource = GenerateManagedVersion("Functions", "CallsInlinePtx");

        const string ExpectedThrow =
            "throw new global::System.NotSupportedException(\"Gpu.InlinePtx is not supported by the StandardCppDialect dialect\");";

        Assert.Contains(ExpectedThrow, directSource);
        Assert.DoesNotContain("InlinePtx(\"nop;\")", directSource);

        Assert.Contains(ExpectedThrow, unqualifiedSource);
        Assert.DoesNotContain("InlinePtx(\"nop;\")", unqualifiedSource);

        Assert.Contains(
            $"global::ManagedVersionCases.Functions.{ManagedName("Functions", "InlinePtxDirect")}()",
            callerSource);
    }

    private static bool HasDirectRewrite(string name)
    {
        var method = GetMethod("Functions", name);
        Assert.True(method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration));
        return ManagedVersionAnalysis.HasDirectRewrite(method, declaration, s_compilation);
    }

    private static string GenerateManagedVersion(string type, string name)
    {
        var method = GetMethod(type, name);
        Assert.True(method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration));
        var plan = MethodEmissionPlan.Create(declaration, s_compilation.GetSemanticModel(declaration.SyntaxTree),
            isKernel: false);
        Assert.True(plan.HasManagedVersion);
        return ManagedCSharpTranspiler.GenerateManagedVersion(in plan);
    }

    private static string ManagedName(string type, string name) =>
        GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.ManagedVersion.MethodPrefix, GetMethod(type, name));

    private static IMethodSymbol GetMethod(string type, string name) => GetMethod(s_compilation, type, name);

    private static IMethodSymbol GetMethod(Compilation compilation, string type, string name) =>
        (compilation.GetTypeByMetadataName($"ManagedVersionCases.{type}") ??
         throw new InvalidOperationException($"Type '{type}' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();
}
