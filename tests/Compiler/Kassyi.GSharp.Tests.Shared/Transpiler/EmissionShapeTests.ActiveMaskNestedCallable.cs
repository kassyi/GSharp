namespace Kassyi.GSharp.Tests.Shared.Transpiler;

public partial class EmissionShapeTests
{
    private const string NestedCallableCases = "ActiveMaskNestedCallableKernels";

    // The iteration counter of a loop in a local function is declared at the start of the local function, and the read is
    // keyed by it and narrowed to the hidden mask of the local function; the kernel declares no counter for it
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInLocalFunction_CountsInTheLocalFunction()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LocalFunctionLoopKernel");
        var run = kernel.IndexOf("auto __gsharp_id_2_Run = ", StringComparison.Ordinal);

        Assert.True(run > 0, kernel);
        Assert.True(kernel.IndexOf("__gsharp_iteration_0", StringComparison.Ordinal) > run, "A counter is declared before the local function");
        Assert.Contains(
            "auto __gsharp_id_2_Run = [&](unsigned int __gsharp_iteration_mask) {\nunsigned long long __gsharp_iteration_0 = 0ull;\n",
            kernel,
            StringComparison.Ordinal);
        Assert.Contains(
            "(__match_any_sync(__activemask(),__gsharp_iteration_0)&__gsharp_iteration_mask)",
            kernel,
            StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(kernel, "__match_any_sync"));
        Assert.Contains("__gsharp_id_2_Run(0xFFFFFFFFu);", kernel, StringComparison.Ordinal);
    }

    // The same for a lambda; the kernel has no mask of its own, so the read is not narrowed
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInLambda_CountsInTheLambda()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LambdaLoopKernel");
        var run = kernel.IndexOf("auto __gsharp_id_2_run = ", StringComparison.Ordinal);

        Assert.True(run > 0, kernel);
        Assert.True(kernel.IndexOf("__gsharp_iteration_0", StringComparison.Ordinal) > run, "A counter is declared before the lambda");
        Assert.Contains(
            "auto __gsharp_id_2_run = [&]() {\nunsigned long long __gsharp_iteration_0 = 0ull;\n",
            kernel,
            StringComparison.Ordinal);
        Assert.Contains(
            "__match_any_sync(__activemask(),__gsharp_iteration_0);",
            kernel,
            StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_iteration_mask", kernel, StringComparison.Ordinal);
    }

    // The loop of the kernel and the loop of its lambda have a counter each, each declared in the scope that runs it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopsOfKernelAndLambda_DeclareOneCounterEach()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LoopsOfKernelAndLambdaKernel");
        var run = kernel.IndexOf("auto __gsharp_id_3_run = ", StringComparison.Ordinal);
        const string Declaration = "unsigned long long __gsharp_iteration_0 = 0ull;";

        var first = kernel.IndexOf(Declaration, StringComparison.Ordinal);
        var second = kernel.IndexOf(Declaration, first + 1, StringComparison.Ordinal);

        Assert.True(run > 0, kernel);
        Assert.True(first >= 0 && first < run && second > run, "One counter before the lambda and one in it");
        Assert.Equal(2, CountOccurrences(kernel, Declaration));
        Assert.Contains(
            "auto __gsharp_id_3_run = [&]() {\n" + Declaration + "\n",
            kernel,
            StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(kernel, "__match_any_sync(__activemask(),__gsharp_iteration_0)"));
    }

    // A scoped read in the body of Gpu.SyncGrid of a device function that takes the hidden mask is narrowed to it
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_ReadInSyncGridBody_IsNarrowedToTheOwnMask()
    {
        var cuda = Generate(NestedCallableCases, "Cuda");
        var function = DeviceFunctionSource(cuda, "SyncGridBodyRead");

        Assert.Contains("__gsharp_id_2_mask=(__activemask()&__gsharp_iteration_mask);", function, StringComparison.Ordinal);
        Assert.DoesNotContain("__match_any_sync", function, StringComparison.Ordinal);
    }

    // The loop of the body of Gpu.SyncGrid in a device function is counted by a counter that belongs to the body: it is
    // declared in the first scope of the emitted body, not at the start of the device function
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInSyncGridBody_CountsInTheBody()
    {
        var function = DeviceFunctionSource(Generate(NestedCallableCases, "Cuda"), "SyncGridBodyLoop");

        Assert.Contains(
            "__gsharp_iteration_mask){\n{\nunsigned long long __gsharp_iteration_0 = 0ull;\n",
            function,
            StringComparison.Ordinal);
        Assert.Contains(
            "(__match_any_sync(__activemask(),__gsharp_iteration_0)&__gsharp_iteration_mask)",
            function,
            StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(function, "unsigned long long __gsharp_iteration_0"));
    }

    // The loop of the body of Gpu.GridStrideLoop has a counter of its own: declared, incremented and used by the read
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInGridStrideLoopBody_CountsInTheBody()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "GridStrideBodyLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // The body of Gpu.ForUnroll is emitted for each value: each copy declares, increments and uses its own counter
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopInForUnrollBody_CountsInEachCopy()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "ForUnrollBodyLoopKernel");

        Assert.Equal(2, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(2, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Equal(2, CountOccurrences(kernel, "__match_any_sync(__activemask(),__gsharp_iteration_0)"));
    }

    // The loop of the inner body of two nested Gpu.SyncGrid bodies is counted: its counter is declared once, and the loop
    // increments it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopInNestedSyncGridBody_CountsInTheInnerBody()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "NestedSyncGridLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // The statement with the return is emitted as a rewritten copy (the done flag shows it): the copy increments the counter
    // of its loop, and the read is keyed by it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_ReturnInLoopOfSyncGridBody_IncrementsTheCounterOfTheCopy()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "SyncGridReturnInLoopKernel");

        Assert.Contains("__gsharp_sg_done_0=true;", kernel, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // The outer statement is a rewritten copy and so is the loop of the Gpu.SyncGrid body inside it: the counter of the
    // loop is declared once, incremented by the copy that is emitted, and the read is keyed by it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_ReturnInLoopOfCopiedNestedSyncGridBody_KeysTheLoopOfTheSecondCopy()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "CopiedNestedSyncGridLoopKernel");

        Assert.Contains("__gsharp_sg_done_0=true;", kernel, StringComparison.Ordinal);
        Assert.Contains("__gsharp_sg_done_1=true;", kernel, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // The goto loops of two sibling local functions and of the kernel: each local function declares its own counter from 0
    // in its own scope, narrows its read to its hidden mask, and the loop of the kernel after them reads no hidden mask
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopsInLocalFunctions_CountFromZeroInEachScope()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LocalFunctionLoopsKernel");

        Assert.Equal(3, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.DoesNotContain("__gsharp_iteration_1", kernel, StringComparison.Ordinal);
        Assert.Equal(3, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Equal(2, CountOccurrences(
            kernel, "(__match_any_sync(__activemask(),__gsharp_iteration_0)&__gsharp_iteration_mask)"));
        var afterSecond = kernel[(kernel.IndexOf("_Second(0xFFFFFFFFu);", StringComparison.Ordinal) + 1)..];
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", afterSecond, StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_iteration_mask", afterSecond, StringComparison.Ordinal);
    }

    // A local function without a loop declares no counter and reads the mask of its caller
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LocalFunctionWithoutLoop_DeclaresNoCounter()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LocalFunctionWithoutLoopKernel");

        Assert.DoesNotContain("__gsharp_iteration_0", kernel, StringComparison.Ordinal);
        Assert.Contains("return (__activemask()&__gsharp_iteration_mask);", kernel, StringComparison.Ordinal);
    }

    // A loop in the body of a Gpu.ForUnroll inside a keyed loop: the read carries the keys of the loop of the kernel and then
    // of the loop of the body, whose counter is numbered on from the counter of the kernel
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInForUnrollBodyInLoop_NestsTheKeysOfBothLoops()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "ForUnrollBodyLoopInLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_1 = 0ull;"));
        Assert.Contains(
            "__match_any_sync(__match_any_sync(__activemask(),__gsharp_iteration_0),__gsharp_iteration_1)",
            kernel,
            StringComparison.Ordinal);
    }

    // The body of a Gpu.SingleThread in the body of a Gpu.ForUnroll in a keyed loop: three nested bodies, the counters 0 and 1,
    // and the keys of the outer loop in front of the inner one
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LoopInSingleThreadInForUnrollInLoop_KeysWithEveryLoopAround()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "SingleThreadInForUnrollInLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_1 = 0ull;"));
        Assert.Contains(
            "__match_any_sync(__match_any_sync(__activemask(),__gsharp_iteration_0),__gsharp_iteration_1)",
            kernel,
            StringComparison.Ordinal);
    }

    // The key of a loop around a macro body does not follow a lambda made in the body: the lambda runs where it is called
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_LambdaInForUnrollBodyInLoop_KeepsNoKeyOfTheLoopAround()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "LambdaInForUnrollBodyInLoopKernel");

        Assert.Contains("__activemask()", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("__match_any_sync", kernel, StringComparison.Ordinal);
    }

    // The same with an expression-bodied lambda, which is written without a block of its own
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_ExpressionLambdaInForUnrollBodyInLoop_KeepsNoKeyOfTheLoopAround()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "ExpressionLambdaInForUnrollBodyInLoopKernel");

        Assert.Contains("__activemask()", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("__match_any_sync", kernel, StringComparison.Ordinal);
    }

    // The unscoped overload is the plain instruction, in a loop of the kernel and in one of a local function
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_AnyIteration_StaysThePlainInstruction()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "AnyIterationKernel");

        Assert.DoesNotContain("__match_any_sync", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_iteration_0", kernel, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(kernel, " = __activemask();"));
    }

    // The definition of one device function of the cases, up to the next function or the end of the C++ string. The
    // first occurrence of its header is the forward declaration, which ends in ");" and not in "){"
    private static string DeviceFunctionSource(string generated, string name)
    {
        var header = "__gsharp_fn_" + Ns + NestedCallableCases + "__" + name + "(";
        var start = generated.IndexOf(header, StringComparison.Ordinal);
        while (start >= 0)
        {
            var close = generated.IndexOf(')', start);
            if (string.CompareOrdinal(generated, close, "){\n", 0, 3) == 0)
            {
                var next = generated.IndexOf("\ninline __device__", close, StringComparison.Ordinal);
                var stringEnd = generated.IndexOf("\n\";", close, StringComparison.Ordinal);
                var end = next >= 0 && next < stringEnd ? next : stringEnd;
#pragma warning disable RS0030 // Category 5: cuts the CUDA C++ of one device function out of its string literal
                return generated.Substring(start, end - start);
#pragma warning restore RS0030
            }

            start = generated.IndexOf(header, start + header.Length, StringComparison.Ordinal);
        }

        Assert.Fail("No definition of " + name);
        return string.Empty;
    }

    // The goto loop in the Gpu.ForUnroll body of a foreach over an iterator: the label of the inlined copy carries a region, and
    // the counter is still reset before the label and incremented after it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_GotoLoopInForUnrollBodyInForEachBody_CountsAfterTheLabel()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "GotoLoopInForUnrollBodyInForEachBodyKernel");

        AssertGotoLoopCounted(kernel);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_GotoLoopInLambdaInForEachBody_CountsAfterTheLabel()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "GotoLoopInLambdaInForEachBodyKernel");

        AssertGotoLoopCounted(kernel);
    }

    private static void AssertGotoLoopCounted(string kernel)
    {
        Assert.True(CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;") == 1, kernel);
        Assert.True(CountOccurrences(kernel, "++__gsharp_iteration_0;") == 1, kernel);
        Assert.Contains(":\n++__gsharp_iteration_0;", kernel, StringComparison.Ordinal);
        Assert.Contains("__gsharp_iteration_0=0ull;\n", kernel, StringComparison.Ordinal);
        Assert.Contains("__match_any_sync(__activemask(),__gsharp_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // Two goto loops, one in the kernel and one in the body of a Gpu.ForUnroll inside a foreach body: the counters 0 and 1
    // are declared once each, both labels are counted, and the read carries the keys of both
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopInForUnrollBodyInForEachBodyInLoop_NestsTheKeysOfBothLoops()
    {
        var kernel = KernelSource(Generate(NestedCallableCases, "Cuda"), "ForUnrollBodyLoopInLoopInForEachBodyKernel");

        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_0 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __gsharp_iteration_1 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_0;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__gsharp_iteration_1;"));
        Assert.Contains(
            "__match_any_sync(__match_any_sync(__activemask(),__gsharp_iteration_0),__gsharp_iteration_1)",
            kernel,
            StringComparison.Ordinal);
    }
}
