#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Sequencing;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Compiler.ErrorSites;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ writer on its own (<see cref="IrCppBodyWriter"/>, <see cref="IrCppStatementWriter"/>,
/// <see cref="IrCppExpressionWriter"/>, <see cref="IrCppLeafWriter"/>): the shape it gives each statement, what it asks
/// of its environment and the errors it raises instead of a stand-in text.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppWriterTests
{
    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_NestedBlock_HasNoBraces()
    {
        var written = WriteDeviceFunction("NestedBlock");

        // int y = 1;\nint z = 2;\n: the block inside the body adds no scope of its own
        Assert.Equal($"Int32 {written.NameOf("y")} = 1;\nInt32 {written.NameOf("z")} = 2;\n", written.Text);
        Assert.DoesNotContain("{", written.Text, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_IfWithoutBraces_WrapsTheBranchInBraces()
    {
        var written = WriteDeviceFunction("IfWithoutBraces");

        // The branch of C# is the one statement `return;`; C++ gets it in braces of its own
        Assert.Equal($"if({written.NameOf("flag")})\n{{\nreturn;\n}}\nInt32 {written.NameOf("y")} = 1;\n",
            written.Text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_VarDeclaration_IsAutoAndRegistersTheType()
    {
        var written = WriteDeviceFunction("VarDeclaration");

        Assert.Equal($"auto {written.NameOf("x")} = 3;\nauto {written.NameOf("b")} = {written.NameOf("flag")};\n",
            written.Text);
        Assert.Equal(["Int32", "Boolean"], written.Registered);
        Assert.Empty(written.Appended);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_UnsupportedExpression_Throws()
    {
        // The IR of an assignment, which the writer has no row for: it stops instead of writing a stand-in
        var body = SequencedBody(ReasonCases, ReasonType, "UnsupportedAssignment");
        using var environment = new RecordingCppEnvironment(s_plain);
        var context = ContextOf(environment, body);

        Assert.Throws<InvalidOperationException>(() => IrCppBodyWriter.Write(in context));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_Parentheses_AreSpelledFromTheField()
    {
        var body = Assert.IsType<IrBody>(Lower(DeviceFunctionCases, DeviceFunctionType, "ReturnsConstant").Body);
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var seven = new IrConstant(7, null, compilation.GetSpecialType(SpecialType.System_Int32),
            body.Sequenced.Body.Source, "7");
        using var environment = new RecordingCppEnvironment(s_plain);
        var context = ContextOf(environment, body);

        IrCppExpressionWriter.Write(seven.WithParentheses(2), in context);

        Assert.Equal("((7))", environment.Text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_Outputs_RegisterIntoTheLiveCollections()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.Build(DeviceFunctionCases, DeviceFunctionType, "Declarations");
        // A tree without a file path has no place to tell sites apart by, so the kind of the trap does
        var first = method.Body.Statements[0].Source;
        var second = method.Body.Statements[0].Source;
        var table = new ErrorSiteTable();
        HashSet<string> includes = [];
        var disposed = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        var comparisons = ImmutableArray.CreateBuilder<IMethodSymbol>();
        var outputs = new IrEmissionOutputs(compilation, "Declarations", table, includes, disposed, comparisons);

        var firstId = outputs.RegisterErrorSite(first, "Div", "division by zero");
        var secondId = outputs.RegisterErrorSite(second, "Index", "index out of range");
        var firstAgain = outputs.RegisterErrorSite(first, "Div", "division by zero");
        outputs.RequireInclude("<cmath>");
        outputs.RequireInclude("<cstdint>");
        outputs.RequireInclude("<cmath>");

        Assert.True(outputs.HasErrorSiteTable);
        Assert.Equal(firstId, firstAgain);
        Assert.NotEqual(firstId, secondId);
        Assert.Equal([firstId, secondId], table.Entries.Select(static entry => entry.SiteId));
        Assert.Equal(["<cmath>", "<cstdint>"], includes.OrderBy(static include => include, StringComparer.Ordinal));
        var withoutTable = new IrEmissionOutputs(compilation, "Declarations", null, [], disposed, comparisons);
        Assert.False(withoutTable.HasErrorSiteTable);
        Assert.Throws<InvalidOperationException>(() => withoutTable.RegisterErrorSite(first, "Div", "message"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_BodyOfAnotherRoute_Throws()
    {
        var body = Assert.IsType<IrBody>(Lower(DeviceFunctionCases, DeviceFunctionType, "Declarations").Body);
        using var environment = new RecordingCppEnvironment(CppBodyProfile.For(new GSharpCudaDialect()));
        var context = ContextOf(environment, body);

        Assert.Throws<InvalidOperationException>(() => IrCppBodyWriter.Write(in context));
    }

    // The text the writer gives the body of a method of the device function input, and the types it asked for
    private static Written WriteDeviceFunction(string name)
    {
        var body = Assert.IsType<IrBody>(Lower(DeviceFunctionCases, DeviceFunctionType, name).Body);
        using var environment = new RecordingCppEnvironment(s_plain);
        var context = ContextOf(environment, body);

        IrCppBodyWriter.Write(in context);

        return new Written(environment.Text, context.Names, body,
            [.. environment.RegisteredTypes.Select(static type => type?.Name ?? "")],
            [.. environment.AppendedTypes.Select(static type => type?.Name ?? "")]);
    }

    private static IrCppContext ContextOf(RecordingCppEnvironment environment, IrBody body)
    {
        var outputs = new IrEmissionOutputs(IrTestCases.Compile(DeviceFunctionCases), "Method", null, [],
            ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        return new IrCppContext(environment, IrCppNames.Create(body, new TranspilerCppNameSource()), outputs, body,
            IrCppReturnForm.DeviceFunction);
    }

    // The body of a method with its decisions and sequences, as TryLower builds it before the support check
    private static IrBody SequencedBody(string testCase, string type, string name)
    {
        var compilation = IrTestCases.Compile(testCase);
        var method = IrTestCases.FindMethod(compilation, type, name);
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var classified = front.Classified ?? throw new InvalidOperationException("Expected classified IR.");
        var context = IrDecisionTestContext.Create(compilation, classified, s_plain.Dialect);
        var decided = IrDecisions.Decide(classified, context);
        var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(context));
        return new IrBody(front, s_plain, decided, sequenced, context);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_Barrier_UsesTheNameOfTheStackDialect()
    {
        var written = WriteStackKernel("StackBarrierOnly", IrCppReturnForm.KernelVoid);

        var barrier = IrNodeChildren.DescendantsAndSelf(written.Body.Sequenced.Body).OfType<IrCall>().Single();
        Assert.True(new StackCppDialect().TryMapIntrinsic(barrier.Method, out var mapped));
        Assert.Equal(mapped + "();\n", written.Text);
        Assert.Equal(GSharpInternalNames.NativeStack.Barrier + "();\n", written.Text);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_BarrierWithoutTheInPlacePolicy_Throws()
    {
        var body = StackBody("StackBarrierOnly");
        var barrier = IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body).OfType<IrCall>().Single();
        using var environment = new RecordingCppEnvironment(s_plain);
        var context = StackContextOf(environment, body, IrCppReturnForm.KernelVoid);

        Assert.Throws<InvalidOperationException>(() => IrCppBarrierWriter.Write(barrier, in context));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_BarrierInLoop_StaysInsideTheLoop()
    {
        var written = WriteStackKernel("StackBarrierInLoop", IrCppReturnForm.KernelVoid);

        var flag = written.NameOf("flag");
        var a = written.NameOf("a");
        var b = written.NameOf("b");
        Assert.Equal(
            $"while({flag})\n{{\nInt32 {a} = 1;\n{GSharpInternalNames.NativeStack.Barrier}();\nInt32 {b} = {a};\n}}\n",
            written.Text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_BarrierInIf_StaysInsideTheBranch()
    {
        var written = WriteStackKernel("StackBarrierInIf", IrCppReturnForm.KernelVoid);

        var flag = written.NameOf("flag");
        var v = written.NameOf("v");
        var a = written.NameOf("a");
        var b = written.NameOf("b");
        var w = written.NameOf("w");
        Assert.Equal(
            $"Int32 {v} = 1;\nif({flag})\n{{\nInt32 {a} = {v};\n{GSharpInternalNames.NativeStack.Barrier}();\n" +
            $"Int32 {b} = {a};\n}}\nInt32 {w} = {v};\n",
            written.Text);
    }

    // A kernel that returns nothing spells return;, one that returns a value stores it in the result buffer of its
    // thread first; a form that does not fit the return stops the writer
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_KernelReturnForms_FollowTheForm()
    {
        const string Barrier = GSharpInternalNames.NativeStack.Barrier;
        const string Store = GSharpInternalNames.ReturnValue.Buffer + "[" +
                             GSharpInternalNames.ReturnValue.GlobalThreadIndex + "] = ";

        var early = WriteStackKernel("StackEarlyReturn", IrCppReturnForm.KernelVoid);
        Assert.Equal(
            $"if({early.NameOf("flag")})\n{{\nreturn;\n}}\n{Barrier}();\nInt32 {early.NameOf("y")} = {early.NameOf("n")};\n",
            early.Text);

        var result = WriteStackKernel("StackResult", IrCppReturnForm.KernelResultBuffer);
        Assert.Equal($"{Barrier}();\n{Store}7;\nreturn;\n", result.Text);

        var branch = WriteStackKernel("StackResultInBranch", IrCppReturnForm.KernelResultBuffer);
        Assert.Equal(
            $"{Barrier}();\nif({branch.NameOf("flag")})\n{{\n{Store}1;\nreturn;\n}}\n{Store}2;\nreturn;\n",
            branch.Text);

        Assert.Throws<InvalidOperationException>(() => WriteStackKernel("StackResult", IrCppReturnForm.KernelVoid));
        Assert.Throws<InvalidOperationException>(
            () => WriteStackKernel("StackEarlyReturn", IrCppReturnForm.KernelResultBuffer));
    }

    // The body of a kernel of the stack input lowered for the stack route
    private static IrBody StackBody(string name) =>
        Assert.IsType<IrBody>(Lower(IrSplitPolicyTests.StackKernelCases, IrSplitPolicyTests.StackKernelType, name,
            new StackCppDialect()).Body);

    private static Written WriteStackKernel(string name, IrCppReturnForm form)
    {
        var body = StackBody(name);
        using var environment = new RecordingCppEnvironment(CppBodyProfile.For(new StackCppDialect()));
        var context = StackContextOf(environment, body, form);

        IrCppBodyWriter.Write(in context);

        return new Written(environment.Text, context.Names, body,
            [.. environment.RegisteredTypes.Select(static type => type?.Name ?? "")],
            [.. environment.AppendedTypes.Select(static type => type?.Name ?? "")]);
    }

    private static IrCppContext StackContextOf(RecordingCppEnvironment environment, IrBody body, IrCppReturnForm form)
    {
        var outputs = new IrEmissionOutputs(IrTestCases.Compile(IrSplitPolicyTests.StackKernelCases), "Method", null,
            [], ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        return new IrCppContext(environment, IrCppNames.Create(body, new TranspilerCppNameSource()), outputs, body,
            form);
    }

    // What the writer wrote, the plan of names it wrote from, and the types it asked the environment for
    private sealed record Written(string Text, IrCppNames Names, IrBody Body, string[] Registered,
        string[] Appended)
    {
        /// <summary>The C++ name of the local or parameter with the C# name <paramref name="name"/>.</summary>
        public string NameOf(string name) =>
            Names[IrNodeChildren.DescendantsAndSelf(Body.Sequenced.Body)
                .OfType<IrLocalDeclaration>()
                .Select(static declaration => declaration.Variable)
                .Concat(Body.Sequenced.Parameters)
                .First(variable => variable.Name == name)];
    }
}
