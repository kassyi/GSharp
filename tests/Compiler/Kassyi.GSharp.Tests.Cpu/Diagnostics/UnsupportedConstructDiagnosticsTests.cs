using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The analyzer reports the constructs that the transpiler cannot emit (GSH0001, GSH0002, GSH0003, GSH0013) once, at
/// the construct; the generator reports none of them (S-46).
/// </summary>
[Category(TestCategory.Compiler)]
public class UnsupportedConstructDiagnosticsTests
{
    [Theory]
    [InlineData("Analyzers/InvalidMappingSadPath.cs", "Cpu", 28, 19, 28, 31)]
    [InlineData("Analyzers/InvalidMappingSadPath.cs", "Cuda", 28, 19, 28, 31)]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "Cpu", 12, 26, 12, 38)]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "Cuda", 12, 26, 12, 38)]
    [Scenario(TestScenario.SadPath)]
    public async Task ClassCreation_ObjectCreationExpression_ReportsGsh0001Once(
        string testCase,
        string dialect,
        int startLine,
        int startColumn, int endLine, int endColumn)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCase, dialect);

        Assert.Equal(
            [(Analyzer, startLine, startColumn, endLine, endColumn)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
        // The transpiler used to add GSH0003 'ObjectCreationExpression' at the same place
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    [Theory]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "Cpu", 11, 13, 11, 19)]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "Cuda", 11, 13, 11, 19)]
    [InlineData("Analyzers/GpuKernel/StringTernary_InGpuKernel.cu.cs", "Cpu", 12, 9, 12, 15)]
    [InlineData("Analyzers/GpuKernel/StringTernary_InGpuKernel.cu.cs", "Cuda", 12, 9, 12, 15)]
    [Scenario(TestScenario.SadPath)]
    public async Task StringVariable_ExplicitTypeDeclaration_ReportsGsh0002AtType(
        string testCase,
        string dialect,
        int startLine,
        int startColumn, int endLine, int endColumn)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCase, dialect);

        Assert.Equal(
            [(Analyzer, startLine, startColumn, endLine, endColumn)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
    }

    // Line 38 is 'var text = "abc";'
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ImplicitlyTypedStringVariable_VarDeclaration_ReportsGsh0002AtVar(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/UnsupportedSyntaxNodes.cu.cs", dialect);

        Assert.Equal([(Analyzer, 38, 9, 38, 12)], diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
    }

    // default(string) on line 13, the type argument on line 14 and the call result passed to the delegate on line 16
    // (the device cannot make that value); the lambda parameter and the local function's return type are a signature
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task StringTypesInABody_MultipleOccurrences_ReportsGsh0002OutsideSignatures(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/StringTypeUsages.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 13, 27, 13, 33),
                (Analyzer, 14, 14, 14, 20),
                (Analyzer, 16, 26, 16, 32)
            ],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task StackArrayWithInitializer_ValidStackalloc_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/SupportedMacroAndArrayForms.cu.cs", dialect);

        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DynamicStackAllocSize_NonConstantLength_ReportsGsh0003AtSize(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Analyzers/DynamicStackAllocSadPath.cs", dialect);

        Assert.Equal(
            [(Analyzer, 13, 43, 13, 54)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'dynamic array size'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchExpressionArms_UnsupportedPatternClause_ReportsGsh0003AtClauseOrPattern(string dialect)
    {
        var whenAndRelational =
            await KernelDiagnostics.RunTestCaseAsync("Analyzers/GpuKernel/UnsupportedSwitch_InGpuKernel.cu.cs", dialect);
        var propertyAndList = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/UnsupportedSwitchPatterns.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 16, 15, 16, 28),
                (Analyzer, 23, 13, 23, 16)
            ],
            whenAndRelational.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
        Assert.Equal(
            [
                (Analyzer, 21, 13, 21, 27),
                (Analyzer, 32, 13, 32, 23)
            ],
            propertyAndList.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    // A kernel runs only through its launcher: the calls on lines 19 (a kernel), 25 (a device function) and 32 (a
    // lambda in a kernel) are reported once each, at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task KernelCalledFromDeviceCode_DeviceMethodCall_ReportsGsh0003AtCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/KernelCallFromDeviceCode.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 19, 9, 19, 27),
                (Analyzer, 25, 9, 25, 59),
                (Analyzer, 32, 34, 32, 52)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.DirectGpuKernelInvocation.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroWithoutTarget_MissingTarget_ReportsGsh0003AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroMissingTarget.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 36, 9, 36, 18)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'OperatorMacroTargets.Missing'"));
    }

    // NoContextKernel has no variable of the context type; TwoContextsKernel has two before the call (innermost first)
    // and one after it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroWithoutSingleContext_AmbiguousContext_ReportsGsh0003AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroContext.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 43, 9, 43, 18)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "no parameter or local of that type"));
        Assert.Equal(
            [(Analyzer, 55, 9, 55, 18)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "2 parameters or locals of that type are in scope ('second', 'first')"));
        Assert.Equal(2, diagnostics.Length);
    }

    // #478: no overload applies (each candidate with its reason), two apply equally well (with and without a context, or
    // by conversions that are not better than each other),
    // a ref result parameter needs the operator's own type, and the assignment target does not convert to the result
    // parameter of the chosen overload
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroOverload_MultipleOverloads_ReportsGsh0003AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroOverload.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 109, 9, 109, 19)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'NoOverloadOps.Shift' has no overload that takes (OverloadValue result, OverloadValue value, int shift): " +
                "Shift(OverloadCtx, int, int): 'OverloadValue' does not convert to 'OverloadCtx' for 'ctx'; " +
                "Shift(ref OverloadCtx, uint[], uint[], int): 'OverloadValue' does not convert to 'uint[]' for 'result'"));
        Assert.Equal(
            [(Analyzer, 121, 9, 121, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'AmbiguousOps.Add' is ambiguous between Add(uint[], uint[], uint[]) and Add(ref OverloadCtx, uint[], uint[], uint[])"));
        Assert.Equal(
            [(Analyzer, 132, 9, 132, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Add(ref uint[], uint[], uint[]): 'ref' parameter 'result' takes only 'uint[]', not 'OverloadRef'"));
        Assert.Equal(
            [(Analyzer, 143, 9, 143, 20)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "The target 'raw' of operator macro 'TargetOps.Add' does not convert to 'OneWayRef' of parameter 'result'"));
        // Better conversions (C# spec §12.6.4.5): a built-in conversion is not better than a user-defined one, and two
        // types that convert to each other are not better conversion targets than each other
        Assert.Equal(
            [(Analyzer, 245, 9, 245, 19)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'ShlOps.Shl' is ambiguous between Shl(uint[], uint[], long) and Shl(uint[], uint[], ShiftCount)"));
        Assert.Equal(
            [(Analyzer, 256, 9, 256, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'MutualOps.Add' is ambiguous between Add(uint[], uint[], uint[]) and Add(MutualRef, MutualRef, MutualRef)"));
        Assert.Equal(
            [(Analyzer, 267, 9, 267, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Add(uint[], in uint[], uint[]): 'in' parameter 'left' takes only 'uint[]', not 'ConversionValue'"));
        Assert.Equal(
            [(Analyzer, 268, 9, 268, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Add(uint[], ref readonly uint[], uint[]): 'ref readonly' parameter 'left' takes only 'uint[]', not 'ConversionValue'"));
        Assert.Equal(8, diagnostics.Length);
    }

    // c += a + b would call the target of + with c as the result and compute c = a + b; c += a has no call to expand into
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroInCompoundAssignment_CompoundOperator_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 67, 9, 67, 19), (Analyzer, 68, 9, 68, 15)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "The compound assignment '+=' does not expand operator macros: give each operator macro a simple assignment of its own, as in 't = a + b; c = c + t;'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IncrementOperatorMacro_UnaryIncrement_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 78, 9, 78, 16)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Operator macro '++' is an increment or decrement operator"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LiftedOperatorMacro_NullableLifted_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 89, 9, 89, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Operator macro '+' is applied to nullable operands"));
    }

    // The target receives the result in the storage it holds: an unassigned local or out parameter has none (#711)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroIntoUnassignedTarget_UnassignedVariable_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 112, 9, 112, 18)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "The target 'c' of operator macro 'FormOps.Add' is not assigned before the assignment"));
        Assert.Equal(
            [(Analyzer, 119, 9, 119, 30)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "The target 'result' of operator macro 'FormOps.AddValues' is not assigned before the assignment"));
        Assert.Equal(
            [(Analyzer, 210, 9, 210, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "The target 'h.Inner' of operator macro 'FormOps.AddValues' is not assigned before the assignment"));
    }

    // The context is passed to the target as the variable itself: an unassigned local has no value to pass (#711), in a
    // kernel and in a device function (where an inner operator macro takes it too, reported once); one assigned before is
    // not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroWithUnassignedContext_UnassignedContext_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 259, 9, 259, 18), (Analyzer, 269, 9, 269, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "The context 'log' of operator macro 'FormCtxOps.AddCount' is not assigned before the assignment"));
    }

    // A property with accessors of its own is not storage: the target would write into a copy and the setter would not
    // run (#711)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroIntoComputedProperty_ComputedPropertyTarget_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 292, 9, 292, 27)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "The target 'h.Computed' of operator macro 'FormOps.AddValues' is a property without storage"));
    }

    // The managed fallback cannot call a target of an inaccessible struct ([UnsafeAccessorType] takes no value types), also
    // as an inner operator macro; a target of an inaccessible class it reaches through [UnsafeAccessor]. A kernel on CUDA
    // has no managed form
    [Theory]
    [InlineData("Cpu", true)]
    [InlineData("Cuda", false)]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroTargetOfInaccessibleStruct_ManagedPath_ReportsGsh0003(string dialect,
        bool reported)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnreachableTarget.cu.cs", dialect);

        Assert.Equal(
            reported ? [(Analyzer, 50, 9, 50, 18), (Analyzer, 53, 9, 53, 24)] : [],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'Hidden.Add' is not accessible here and is declared in struct 'Hidden', which is not accessible either"));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "HiddenOps"));
    }

    // Targets that do receive the result: an out result of the target method (a local and an out parameter), a local
    // that a local function assigns after the method assigned it, and a local that both branches assign
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task OperatorMacroIntoAssignedTarget_ValidTarget_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 112, 9, 112, 18), (Analyzer, 119, 9, 119, 30), (Analyzer, 210, 9, 210, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id,
                "is not assigned before the assignment: the target receives the result"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericOperatorMacroTarget_GenericTarget_IsNotCandidate(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroUnsupportedForms.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 101, 9, 101, 18)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro target 'FormOps.Mul' has no overload that takes (FormRef result, FormRef left, FormRef right): Mul(T, T, T): generic methods are not candidates"));
        // The five forms above, the three unassigned targets, the two unassigned contexts, the computed property target,
        // and the type parameter T in the signature of Mul<T> (a generic device function, reported on its own)
        Assert.Equal(12, diagnostics.Length);
    }

    // An operator macro nested in another one is computed into a temporary only when its target takes the result as a ref or
    // out value; BufferRef's target writes into the buffer of the assignment target
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NestedOperatorMacroThatCannotBeExpanded_UnexpandableMacro_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroPositions.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 47, 9, 47, 24)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro '+' is an operand of another operator macro, but its target 'PositionOps.Add' takes the result as 'uint[] result', not as a ref or out parameter of an unmanaged type, so it has no temporary to compute into; assign it to a variable first, as in 't = a + b; c = c + t;'"));

        // The temporary is passed as it is, so its type must be the type of the outer operand
        Assert.Equal(
            [(Analyzer, 105, 9, 105, 24)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro '-' returns 'NarrowValue', but the operand of '-' takes 'WideValue'; assign it to a variable first, as in 't = a + b; c = c + t;'"));
    }

    // ++a; and a++; are statements of their own, and a + b initializes a declaration: no assignment expands them
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroOutsideAssignment_StandaloneExpression_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroPositions.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 57, 9, 57, 12), (Analyzer, 58, 9, 58, 12)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro '++' is expanded only as the right side of an assignment statement, or as an operand of an operator macro there; assign it to a variable first, as in 't = a + b;'"));
        Assert.Equal(
            [(Analyzer, 59, 23, 59, 28)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Operator macro '+' is expanded only as the right side of an assignment statement"));
        Assert.Equal(7, diagnostics.Length);
    }

    // A GPU function is transpiled from its body: an extern method and a partial kernel without an implementing
    // declaration have none. A partial device function without one is not reported: C# removes its calls.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GpuFunctionWithoutBody_AbstractOrInterfaceMethod_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GpuFunctionWithoutBody.cu.cs",
            dialect
        );

        const string Message =
            "without a body (an extern method, or a partial kernel without an implementing declaration)";
        Assert.Equal(
            [(Analyzer, 10, 30, 10, 38)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, $"GPU function 'External' {Message}"));
        Assert.Equal(
            [(Analyzer, 19, 25, 19, 45)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                $"GPU function 'NotImplementedKernel' {Message}"
            )
        );
        // NotImplemented has no implementing declaration and Implemented has one: neither is reported
        Assert.Equal(2, diagnostics.Length);
    }

    // #759 item 6: the expansion passes the operator's own result on, so a user-defined conversion around it would be dropped;
    // an identity cast is transparent (OperatorMacroNestingTests)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroUnderUserDefinedConversion_UserConversion_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/OperatorMacroPositions.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 146, 40, 146, 45), (Analyzer, 147, 36, 147, 41)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "Operator macro '-' is under a user-defined conversion, which its expansion would drop; assign it to a variable first, as in 't = a + b;', and convert the variable"));
    }

    // StructSizeDiagnostics: DoubleSharedKernel, SharedMemory<double>(5000), is 40000 bytes; HugeSharedKernel and
    // WrapToZeroSharedKernel are 2,400,000,000 and 2^32 bytes, which wrap in int to a negative number and to 0 (#1280);
    // DoubleAtLimitKernel (exactly 32768 bytes) and ByteSharedKernel (10000 bytes) are not reported.
    // ComprehensiveSpecKernel: SharedMemory<int>(10000); the dynamic size is not checked.
    public static TheoryData<string, string, (int, int, int, int)[]> LargeStaticSharedMemoryCases()
    {
        (int, int, int, int)[] structSize = [(158, 63, 158, 67), (183, 63, 183, 74), (192, 63, 192, 74)];
        (int, int, int, int)[] comprehensive = [(107, 63, 107, 68)];
        return new TheoryData<string, string, (int, int, int, int)[]>
        {
            { "Analyzers/StructSizeDiagnostics.cs", "Cpu", structSize },
            { "Analyzers/StructSizeDiagnostics.cs", "Cuda", structSize },
            { "ComprehensiveSpecKernel.cu.cs", "Cpu", comprehensive },
            { "ComprehensiveSpecKernel.cu.cs", "Cuda", comprehensive }
        };
    }

    [Theory]
    [MemberData(nameof(LargeStaticSharedMemoryCases))]
    [Scenario(TestScenario.Boundary)]
    public async Task LargeStaticSharedMemory_ExceedingLimit_ReportsGsh0013AtSize(
        string testCase,
        string dialect,
        (int StartLine, int StartColumn, int EndLine, int EndColumn)[] expected)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCase, dialect);

        Assert.Equal(
            expected.Select(static r => (Analyzer, r.StartLine, r.StartColumn, r.EndLine, r.EndColumn)),
            diagnostics.Ranges(GSharpDiagnostics.ExcessiveSharedMemoryWarning.Id));
    }

    // #439: the getter of a computed property (line 12) is a member of the emitted struct and the method group (line 37)
    // becomes a delegate; neither can pass the table of dynamic shared memory regions that Scratch takes on CUDA. The
    // direct call of DirectCallKernel passes it. The analyzer runs the CUDA transpilation on both dialects.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DynamicSharedMemoryReachedWithoutTable_MissingTable_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/DynamicSharedMemoryWithoutTable.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 12, 27, 12, 80)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, DynamicSharedMemoryAnalysis.ReachedWithoutTable));
        // The method group is in a kernel, so the message names the delegate rather than the code around it
        Assert.Equal(
            [(Analyzer, 37, 34, 37, 41)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "passed as a delegate"));
    }

    // A C# 15 union lowers to a struct whose single field 'object? Value' boxes the case: GSH0078 reports the boxed
    // field at the local's type, and GSH0003 reports the synthesized case constructors and the type patterns in switch
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeUnion_BoxedValueFieldAndSwitchCases_ReportsGsh0078AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/CSharp14And15UnsupportedForms.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 56, 13, 56, 16)],
            diagnostics.Ranges(
                GSharpDiagnostics.StructLayoutNotRepresentable.Id,
                "field 'Value' has the reference type 'object?'"));
        Assert.Equal(
            [
                (Analyzer, 56, 34, 56, 53),
                (Analyzer, 56, 56, 56, 79),
                (Analyzer, 57, 31, 57, 36),
                (Analyzer, 57, 49, 57, 54)
            ],
            diagnostics
                .Where(static d => d.StartLine is 56 or 57)
                .ToImmutableArray()
                .Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    // A C# 15 closed class hierarchy is still a class hierarchy: allocating a case in a kernel reports GSH0001 at new
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ClosedClassHierarchy_CaseObjectCreation_ReportsGsh0001AtNew(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/CSharp14And15UnsupportedForms.cs",
            dialect);

        Assert.Equal(
            [
                (Analyzer, 64, 36, 64, 48),
                (Analyzer, 64, 51, 64, 63)
            ],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
    }
}
