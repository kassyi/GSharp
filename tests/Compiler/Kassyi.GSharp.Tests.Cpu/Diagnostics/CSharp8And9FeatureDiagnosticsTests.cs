using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# 8 and 9 forms that device code reports instead of building: each is reported at the construct by the analyzer in both
/// dialects. The expected ranges are (start line, start column, end line, end column) in <c>CSharp8And9Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp8And9FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp8And9Forms.cs";

    // The test case is valid C#, so the diagnostics are the compiler's own and not a copy of a C# error
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void CSharp8And9Forms_TestCaseSource_IsValidCSharp()
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);

        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // The index from end (^k), C# 8: GSH0003 at each ^ for an array read, an assignment target (=, +=, ++), a span, an implicit
    // index of a user struct and an Index value; Index.FromEnd and Index.GetOffset have no device implementation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IndexFromEnd_ArraySpanUserTypeAndIndexValue_ReportsGsh0003AtEachCaret(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 94, 15, 94, 17), (Analyzer, 95, 15, 95, 17), (Analyzer, 96, 15, 96, 17), (Analyzer, 97, 22, 97, 24), (Analyzer, 97, 30, 97, 32), (Analyzer, 104, 22, 104, 24), (Analyzer, 104, 30, 104, 32), (Analyzer, 111, 22, 111, 24), (Analyzer, 118, 29, 118, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'IndexExpression'"));
        Assert.Equal(
            [(Analyzer, 119, 26, 119, 42)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Index.FromEnd(int)'"));
        Assert.Equal(
            [(Analyzer, 120, 43, 120, 63)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Index.GetOffset(int)'"));
    }

    // The range (..), C# 8: GSH0003 at each range on a span, on an array (the C# form copies), as a Range value and as an implicit
    // range of a user struct; the members of a Range value have no device implementation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RangeExpression_SpanArrayRangeValueAndUserType_ReportsGsh0003AtEachRange(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 127, 29, 127, 33), (Analyzer, 128, 29, 128, 32), (Analyzer, 129, 29, 129, 33), (Analyzer, 137, 27, 137, 31), (Analyzer, 145, 23, 145, 28), (Analyzer, 155, 32, 155, 36)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'RangeExpression'"));
        Assert.Equal(
            [(Analyzer, 147, 34, 147, 57)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Range.GetOffsetAndLength(int)'"));
        Assert.Equal(
            [(Analyzer, 147, 34, 147, 57)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "deconstruction of a value that is not a tuple literal"));
    }

    // Patterns after is, C# 8 and 9: the property pattern, the positional pattern, a relational pattern, or / not patterns and a
    // constant written as a literal are GSH0003 at the whole is expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IsPatterns_PropertyPositionalRelationalAndLogical_ReportsGsh0003AtEachIs(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 164, 17, 164, 40), (Analyzer, 169, 17, 169, 28), (Analyzer, 174, 17, 174, 25), (Analyzer, 179, 17, 179, 28), (Analyzer, 184, 17, 184, 27), (Analyzer, 189, 17, 189, 23)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'IsPatternExpression'").Where(static r => r.StartLine < 200).ToList());
    }

    // A switch statement whose labels are patterns, C# 8 and 9 (property, positional, relational, or, var with when): GSH0003 at
    // each label
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchStatement_PatternLabels_ReportsGsh0003AtEachLabel(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 204, 17, 204, 41), (Analyzer, 207, 17, 207, 29), (Analyzer, 214, 17, 214, 26), (Analyzer, 217, 17, 217, 29), (Analyzer, 220, 17, 220, 41)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'CasePatternSwitchLabel'"));
    }

    // A switch expression arm that is not a constant or a discard, C# 8 and 9 (property, positional, relational, and, type), and an
    // arm with a when clause: GSH0003 at the pattern
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchExpression_PatternArmsAndWhenClause_ReportsGsh0003AtTheArm(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 234, 17, 234, 35), (Analyzer, 235, 17, 235, 23), (Analyzer, 238, 32, 238, 35), (Analyzer, 238, 42, 238, 55), (Analyzer, 241, 32, 241, 36)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard").Where(static r => r.StartLine < 250).ToList());
        Assert.Equal(
            [(Analyzer, 239, 34, 239, 44)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression arms with 'when' clauses"));
    }

    // A switch expression over a tuple, C# 8: GSH0003 at the tuple expression and at the tuple pattern of the arm
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TuplePatterns_TupleSwitchExpression_ReportsGsh0003AtTheTupleAndTheArm(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 250, 20, 250, 26)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'TupleExpression'"));
        Assert.Equal(
            [(Analyzer, 252, 17, 252, 23)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard").Where(static r => r.StartLine > 249).ToList());
    }

    // is null, is not null and case null on a pointer, C# 8 (a null arm of a switch expression on a pointer is not part of this
    // test: it is accepted by the analyzer)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullPointerPatterns_IsNullAndCaseNull_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 263, 17, 263, 26), (Analyzer, 268, 17, 268, 30)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'IsPatternExpression'").Where(static r => r.StartLine > 250).ToList());
        Assert.Equal(
            [(Analyzer, 275, 22, 275, 26)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "case value that is not an integer, char, bool or enum constant")
                .Where(static r => r.StartLine < 400)
                .ToList());
    }

    // A switch expression on a string: GSH0003 at the expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringSwitchExpression_StringInput_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 287, 63, 287, 92)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "switch expression on a string"));
    }

    // @$"..." assigned to a string local, C# 8: the string type (GSH0002) and the interpolated string (GSH0003)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task VerbatimInterpolatedString_AssignedToALocal_ReportsGsh0002AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 292, 13, 292, 19)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 292, 24, 292, 35)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'InterpolatedStringExpression'"));
    }

    // sizeof as an expression in device code: GSH0003 for nint and for a struct; sizeof of a built-in type is a C#
    // constant, alone or inside a larger expression, and is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SizeofExpression_NativeIntegerAndStruct_ReportsGsh0003AndBuiltInTypeIsAConstant(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 299, 49, 299, 61), (Analyzer, 299, 64, 299, 84)],
            diagnostics
                .Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'SizeOfExpression'")
                .Where(static r => r.StartLine == 299)
                .ToList());
        Assert.Empty(
            diagnostics
                .Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'SizeOfExpression'")
                .Where(static r => r.StartLine == 406));
    }

    // A function pointer (delegate*<int, int>), C# 9: the type and the call through it are GSH0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointer_AddressOfDeviceFunction_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 308, 13, 308, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'FunctionPointerType'"));
        Assert.Equal(
            [(Analyzer, 309, 20, 309, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'call through a function pointer'"));
    }

    // A default interface member of a struct called through an interface-typed local, C# 8: GSH0107 at the call (dynamic dispatch)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DefaultInterfaceMember_CallThroughTheInterface_ReportsGsh0107(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 316, 20, 316, 30)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "'IScaled.Apply'"));
    }

    // foreach over a type whose GetEnumerator is an extension method, C# 9: GSH0007 at the loop although the enumerator is a struct
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExtensionGetEnumerator_ForeachOverAStruct_ReportsGsh0007(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 323, 13, 326, 14)],
            diagnostics.Ranges(GSharpDiagnostics.ForeachNotSupported.Id));
    }

    // nint.MaxValue, nuint.MaxValue, nint.Zero and nint.Size, C# 9: they are static members of IntPtr and UIntPtr, which live in
    // host memory
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NativeIntegerStaticMembers_MaxValueZeroAndSize_ReportsGsh0065(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 334, 23, 334, 36)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'IntPtr.MaxValue'"));
        Assert.Equal(
            [(Analyzer, 335, 25, 335, 39)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'UIntPtr.MaxValue'"));
        Assert.Equal(
            [(Analyzer, 336, 22, 336, 31)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'IntPtr.Zero'"));
        Assert.Equal(
            [(Analyzer, 337, 66, 337, 75)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'IntPtr.Size'"));
    }

    // A generic device function with a notnull constraint, one that applies ?? to an unconstrained type parameter (C# 8) and a
    // plain generic identity function as the control: GSH0123 is the diagnostic of every generic device function, whatever the
    // constraint or the operator (the diagnostic is reported more than once at the name, so the ranges are distinct)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericDeviceFunction_NotNullCoalescingAndPlainControl_ReportsGsh0123ForEach(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 341, 25, 341, 39), (Analyzer, 344, 25, 344, 40), (Analyzer, 409, 25, 409, 40)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id)
                .Where(static r => r.StartLine < 412)
                .Distinct()
                .ToList());
    }

    // A default interface member called through a T : IScaled constraint: the generic device function is what is reported
    // (GSH0123), not the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DefaultInterfaceMember_CallThroughATypeParameterConstraint_ReportsGsh0123(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 412, 27, 412, 66)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id)
                .Where(static r => r.StartLine == 412)
                .Distinct()
                .ToList());
    }

    // A switch statement on a string: GSH0003 at the string label
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringSwitchStatement_StringLabel_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 419, 22, 419, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "case value that is not an integer, char, bool or enum constant")
                .Where(static r => r.StartLine > 400)
                .ToList());
    }

    // An async iterator (IAsyncEnumerable<int>) and await foreach, C# 8: the async method is GSH0046, the iterator shape
    // GSH0070 and Task.Yield has no device implementation (GSH0109)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncStream_AsyncIteratorAndAwaitForeach_ReportsGsh0046Gsh0070AndGsh0109(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 427, 78, 427, 89), (Analyzer, 430, 13, 430, 31), (Analyzer, 434, 34, 434, 52)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id).Where(static r => r.StartLine > 420).ToList());
        Assert.Equal(
            [(Analyzer, 427, 78, 427, 89)],
            diagnostics.Ranges(GSharpDiagnostics.IteratorShapeNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 430, 19, 430, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Task.Yield()'"));
    }

    // A record class, C# 9: new is GSH0001, with is GSH0003 and an array of records as a kernel parameter is GSH0112
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordClass_NewWithAndKernelParameter_ReportsGsh0001Gsh0003AndGsh0112(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 350, 29, 350, 53)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 351, 29, 351, 45)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'with expression on a reference type (heap allocation)'"));
        Assert.Equal(
            [(Analyzer, 356, 50, 356, 66)],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, "'RecordPoint[]'"));
    }

    // await using in an async kernel, C# 8: the async kernel is GSH0046 and the await using statement is GSH0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AwaitUsing_AsyncKernelWithAnAsyncDisposable_ReportsGsh0046AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 363, 34, 363, 50)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id).Where(static r => r.StartLine < 400).ToList());
        Assert.Equal(
            [(Analyzer, 366, 13, 366, 64)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'await using'"));
    }

    // A using declaration whose scope holds Gpu.SyncThreads(), C# 8: GSH0003 at the declaration
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingDeclaration_BarrierInTheScope_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 375, 13, 375, 30)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'barrier in the scope of a using'"));
    }

    // A span over a stackalloc in a conditional expression, kept across Gpu.SyncThreads(), C# 8: GSH0039 at the local
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NestedStackalloc_SpanHeldAcrossABarrier_ReportsGsh0039(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 384, 23, 384, 24)],
            diagnostics.Ranges(GSharpDiagnostics.CrossBarrierRefStructProhibited.Id).Where(static r => r.StartLine < 390).ToList());
    }

    // A span over a stackalloc in a [SkipLocalsInit] kernel, kept across Gpu.SyncThreads(), C# 9: GSH0039 at the local
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SkipLocalsInit_StackallocSpanHeldAcrossABarrier_ReportsGsh0039(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 395, 23, 395, 24)],
            diagnostics.Ranges(GSharpDiagnostics.CrossBarrierRefStructProhibited.Id).Where(static r => r.StartLine > 390).ToList());
    }
}
