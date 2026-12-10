#nullable enable
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The split policy of the native stack route (<see cref="IrSplitPolicy.BlockBarrierInPlace"/>): a block barrier that
/// is a statement of its own passes the scan of the body, every other split still stops it, and the routes of the
/// other dialects keep their policies.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrSplitPolicyTests(ITestOutputHelper output)
{
    public const string StackKernelCases = "Ir/IrCppStackKernels.cs";
    public const string StackKernelType = "IrCppCases.IrCppStackKernels";

    private static readonly CppBodyProfile s_stack = CppBodyProfile.For(new StackCppDialect());

    /// <summary>The kernels whose only splits are block barriers in statement position, and how many they have.</summary>
    public static readonly (string Name, int Barriers)[] BarrierOnlyKernels =
    [
        ("StackBarrierOnly", 1), ("StackBarrierBetween", 1), ("StackBarrierInLoop", 1), ("StackBarrierInIf", 1),
        ("StackBarrierInElse", 1), ("StackBarrierTwice", 2), ("StackEarlyReturn", 1), ("StackResult", 1)
    ];

    /// <summary>The kernels with the same splits whose bodies hold operators.</summary>
    public static readonly string[] OperatorKernels =
    [
        "StackBarrierArithmetic", "StackBarrierRemainder", "StackBarrierCompare", "StackResultExpression",
        "StackResultInBranch"
    ];

    public static TheoryData<string> BarrierOnlyNames { get; } = [.. BarrierOnlyKernels.Select(static k => k.Name)];

    public static TheoryData<string, int> KeptBarrierNames { get; } = Kept();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Reason_StackProfile_PassesBareBarrierStatements()
    {
        foreach (var (name, barriers) in BarrierOnlyKernels)
        {
            var scan = ScanOf(name);
            var (reason, detail) = scan.Reason(s_stack.Splits);

            Assert.True(reason == IrBodyIneligibility.None, $"{name}: {reason} {detail}");
            Assert.Equal(barriers, scan.InPlaceBarriers);
            Assert.Null(scan.FirstOtherSplit);
        }

        foreach (var name in OperatorKernels)
        {
            var scan = ScanOf(name);
            var (reason, detail) = scan.Reason(s_stack.Splits);
            output.WriteLine($"{name}: scan {reason} {detail}, barriers {scan.InPlaceBarriers}, other {scan.FirstOtherSplit}");
        }
    }

    [Theory]
    [InlineData("StackBarrierThenShuffle", "WarpShuffle", 1)]
    [InlineData("StackShuffleOnly", "WarpShuffle", 0)]
    [InlineData("StackBarrierInCallee", "SuspendingCall", 0)]
    [InlineData("StackBarrierThenSuspendingCall", "SuspendingCall", 1)]
    [Scenario(TestScenario.SadPath)]
    public void Reason_StackProfile_StillRejectsTheOtherSplits(string name, string detail, int barriers)
    {
        var scan = ScanOf(name);

        var result = scan.Reason(s_stack.Splits);

        Assert.Equal(IrBodyIneligibility.SplitCall, result.Reason);
        Assert.Equal(detail, result.Detail);
        Assert.Equal(barriers, scan.InPlaceBarriers);
        Assert.Equal(detail, scan.FirstOtherSplit?.ToString());
    }

    [Theory]
    [MemberData(nameof(BarrierOnlyNames))]
    [Scenario(TestScenario.SadPath)]
    public void TryLower_StateMachineDialect_StillRejectsABlockBarrier(string name)
    {
        var result = Lower(StackKernelCases, StackKernelType, name, new StandardCppDialect());

        Assert.Equal(IrBodyIneligibility.SplitCall, result.Reason);
        Assert.Equal("BlockBarrier", result.Detail);
        Assert.Null(result.Body);
    }

    [Theory]
    [MemberData(nameof(KeptBarrierNames))]
    [Scenario(TestScenario.HappyPath)]
    public void TryLower_StackDialect_KeepsABlockBarrierStatement(string name, int barriers)
    {
        var result = Lower(StackKernelCases, StackKernelType, name, new StackCppDialect());

        Assert.Equal(IrBodyIneligibility.None, result.Reason);
        var body = Assert.IsType<IrBody>(result.Body);
        var scan = Assert.IsType<IrBodyScanResult>(body.Front.Scan);
        var nodes = IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body);
        var splitCalls = nodes.Count(static node => node is IrCall { Classification.Split.IsSplit: true });
        var barrierStatements = nodes.Count(static node =>
            node is IrExpressionStatement { Expression: IrCall call } && IrInPlaceBarrier.IsBare(call));
        Assert.Equal(barriers, splitCalls);
        Assert.Equal(barriers, barrierStatements);
        Assert.Equal(barriers, scan.InPlaceBarriers);
    }

    // The scan sees the barrier call in a position the route does not spell where it stands: the initializer of a
    // local, a call with an argument, a call on a receiver and a call in parentheses
    [Theory]
    [InlineData("Initializer")]
    [InlineData("Argument")]
    [InlineData("Receiver")]
    [InlineData("Parentheses")]
    [Scenario(TestScenario.Boundary)]
    public void Reason_BarrierThatIsNotBare_IsNotInPlace(string form)
    {
        var scan = ScanOfHandBuiltBarrier(form);

        var result = scan.Reason(IrSplitPolicy.BlockBarrierInPlace);

        Assert.Equal(0, scan.InPlaceBarriers);
        Assert.Equal(IrBodyIneligibility.SplitCall, result.Reason);
        Assert.Equal("BlockBarrier", result.Detail);
    }

    private static TheoryData<string, int> Kept()
    {
        var data = new TheoryData<string, int>();
        foreach (var (name, barriers) in BarrierOnlyKernels)
        {
            data.Add(name, barriers);
        }

        foreach (var name in OperatorKernels)
        {
            data.Add(name, 1);
        }

        return data;
    }

    private static IrBodyScanResult ScanOf(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);
        return IrBodyFronts.Create(method, compilation, CancellationToken.None).Scan ??
               throw new InvalidOperationException($"No scan for {name}.");
    }

    // The body of StackBarrierOnly (one barrier statement) with the barrier call put in the position of <form>
    private static IrBodyScanResult ScanOfHandBuiltBarrier(string form)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierOnly");
        var classified = IrBodyFronts.Create(method, compilation, CancellationToken.None).Classified ??
                         throw new InvalidOperationException("Expected classified IR.");
        var statement = Assert.IsType<IrExpressionStatement>(Assert.Single(classified.Body.Statements));
        var call = Assert.IsType<IrCall>(statement.Expression);
        var source = statement.Source;
        var seven = new IrConstant(7, null, compilation.GetSpecialType(SpecialType.System_Int32), source, "7");
        IrStatement built = form switch
        {
            "Initializer" => new IrLocalDeclaration(
                IrVariable.CreateTemporary(call.Type, RefKind.None, "barrier", source), call, source),
            "Argument" => new IrExpressionStatement(
                call.Update(null,
                    [new IrArgument(method.Parameters[0], seven, IrArgumentKind.Explicit, 0)],
                    call.Classification),
                source),
            "Receiver" => new IrExpressionStatement(call.Update(seven, call.Arguments, call.Classification), source),
            "Parentheses" => new IrExpressionStatement(call.WithParentheses(1), source),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "No such form.")
        };
        var body = new IrBlock([built], [], classified.Body.Source);
        var handBuilt = new IrMethod(classified.Symbol, classified.Parameters, classified.This, body,
            classified.Source);
        return IrBodyScan.Scan(handBuilt, compilation);
    }
}
