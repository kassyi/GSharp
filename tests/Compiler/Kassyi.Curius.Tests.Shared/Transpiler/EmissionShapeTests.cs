namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// The C++ that the generator writes for shapes the snapshot kernels do not cover: explicit struct layouts with gaps,
/// constructor chains, read-only members, value-returning kernels, inlining keywords, suspending device function
/// signatures, loop and return forms, and labels in copied iterator bodies. Each test checks the lines of one shape in
/// the generated source of <c>TestCases/Transpiler/Emission</c>.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public partial class EmissionShapeTests
{
    private const string Ns = "Kassyi__Curius__Tests__TestCases__Emission__";
    private const string StructType = "__curius_ty_" + Ns;
    private const string Signatures = "__curius_fn_" + Ns + "SignatureShapeKernels__";
    private const string Statements = "__curius_fn_" + Ns + "StatementShapeKernels__";

    // Explicit layout: fields in offset order, the 4-byte gap and the 16 bytes up to Size = 32 as padding, and a union
    // for the fields that share an offset with the larger one first
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void ExplicitLayout_PadsGapsAndTailAndGroupsSharedOffsets(string dialect)
    {
        var source = Generate("StructShapeKernels", dialect);

        AssertContainsLines(source,
            $"struct {StructType}GappedExplicit",
            "{",
            "int __curius_mb_A;",
            "unsigned char __curius_pad_0[4];",
            "long long __curius_mb_B;",
            "unsigned char __curius_pad_1[16];",
            "}");
        AssertContainsLines(source,
            $"struct {StructType}OverlapExplicit",
            "{",
            "union{",
            "long long __curius_mb_L;",
            "int __curius_mb_I;",
            "}",
            ";",
            "int __curius_mb_After;",
            "}");
    }

    // : this() to the implicit parameterless constructor starts from zero; : this(v) in a generic struct calls the
    // constructor of the same constructed type
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void ChainedConstructors_StartFromTheChainedValue(string dialect)
    {
        var source = Generate("StructShapeKernels", dialect);
        const string Generic = StructType + "ChainedGeneric_g1_bSystem__Int32_e";

        AssertContainsLines(source,
            $"__device__ inline {StructType}ChainToDefault __curius_ctor_{Ns}ChainToDefault(int __curius_id_0_a) {{",
            $"{StructType}ChainToDefault __curius_self{{}};",
            "__curius_self.__curius_mb_A=__curius_id_0_a;",
            "return __curius_self;",
            "}");
        AssertContainsLines(source,
            $"__device__ inline {Generic} __curius_ctor_{Ns}ChainedGeneric_g1_bSystem__Int32_e_o1(int __curius_id_0_v, int __curius_id_1_k) {{",
            $"{Generic} __curius_self = __curius_ctor_{Ns}ChainedGeneric_g1_bSystem__Int32_e_o0(__curius_id_0_v);",
            "__curius_self.__curius_mb_K=__curius_id_1_k;",
            "return __curius_self;",
            "}");
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void GpuReadOnlyMembers_AreConst(string dialect)
    {
        var source = Generate("StructShapeKernels", dialect);

        AssertContainsLines(source,
            "const int __curius_mb_Limit;",
            "CuriusArray<const int> __curius_mb_Table;",
            "int __curius_mb_Plain;");
    }

    // The result buffer follows the parameters with a comma only when something precedes it; an expression body
    // stores into the buffer instead of returning
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ValueReturningKernels_TakeTheResultBufferLast()
    {
        var cuda = Generate("SignatureShapeKernels", "Cuda");
        var cpu = Generate("SignatureShapeKernels", "Cpu");
        const string Kernel = "__curius_k_" + Ns + "SignatureShapeKernels__";
        const string Context = "__curius_context_" + Ns + "SignatureShapeKernels__";

        // A CUDA kernel takes the epoch of its launch after everything else and stores it first
        AssertContainsLines(cuda,
            $"{Kernel}ExpressionResultKernel(int* __restrict__ __curius_auto_result, unsigned int __curius_epoch){{",
            "__curius_launch_epoch = __curius_epoch;",
            "unsigned int __curius_global_tid = (blockIdx.z * gridDim.y * gridDim.x + blockIdx.y * gridDim.x + blockIdx.x) * (blockDim.x * blockDim.y * blockDim.z) + threadIdx.z * blockDim.y * blockDim.x + threadIdx.y * blockDim.x + threadIdx.x;",
            "__curius_auto_result[__curius_global_tid] = 7;",
            "return;",
            "}");
        Assert.Contains(
            $"{Kernel}BlockResultKernel(CuriusArray<int> __curius_id_0_input, " +
            "int* __restrict__ __curius_auto_result, unsigned int __curius_epoch){",
            cuda,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{Kernel}GridSyncResultKernel(int* __restrict__ __curius_auto_result, unsigned int __curius_epoch){{",
            cuda,
            StringComparison.Ordinal);
        // The CPU dialects take no epoch
        Assert.DoesNotContain("__curius_epoch", cpu, StringComparison.Ordinal);
        Assert.Contains(
            $"{Kernel}ExpressionResultKernel({Context}ExpressionResultKernel* __curius_ctx, int* __restrict__ __curius_auto_result){{",
            cpu,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{Kernel}GridSyncResultKernel({Context}GridSyncResultKernel* __curius_ctx, int* __restrict__ __curius_auto_result){{",
            cpu,
            StringComparison.Ordinal);

        // The managed state machine returns the local hoisted into its context
        Assert.Contains("\n__curius_auto_result = __curius_ctx.value;\n", cpu, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "", "inline __noinline__")]
    [InlineData("Cuda", " __device__", "__noinline__")]
    public void MethodImplOptions_SelectTheInliningKeyword(
        string dialect, string deviceKeyword, string noInlineKeyword)
    {
        var source = Generate("SignatureShapeKernels", dialect);

        Assert.Contains($"\ninline{deviceKeyword} int {Signatures}DefaultImpl(int __curius_id_0_x){{", source, StringComparison.Ordinal);
        Assert.Contains(
            $"\n{noInlineKeyword}{deviceKeyword} int {Signatures}ShortNoInlining(int __curius_id_0_x){{",
            source,
            StringComparison.Ordinal);
        Assert.Contains($"\n__forceinline__{deviceKeyword} int {Signatures}EnumAggressiveInlining(int __curius_id_0_x){{", source, StringComparison.Ordinal);
    }

    // in and ref readonly stay read-only references in both the C++ and the managed state machine; without parameters
    // the frame is the first parameter
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SuspendingDeviceFunctions_KeepReadOnlyParametersAndStartWithTheFrame()
    {
        var cpu = Generate("SignatureShapeKernels", "Cpu");
        const string Frame = "__curius_frame_" + Ns + "SignatureShapeKernels__";
        const string StateMachine = "__curius_statemachine_" + Ns + "SignatureShapeKernels__";

        Assert.Contains(
            $"template <typename TRoot> inline bool {Signatures}SuspendingReadOnlyParameters(const int* __curius_id_0_a, const int* __curius_id_1_b, {Frame}SuspendingReadOnlyParameters* __curius_ctx, TRoot* __curius_root, int* __curius_result){{",
            cpu,
            StringComparison.Ordinal);
        Assert.Contains(
            $"template <typename TRoot> inline bool {Signatures}SuspendingWithoutParameters({Frame}SuspendingWithoutParameters* __curius_ctx, TRoot* __curius_root, int* __curius_result){{",
            cpu,
            StringComparison.Ordinal);
        Assert.Contains(
            $"public static bool {StateMachine}SuspendingReadOnlyParameters(in int a, ref readonly int b, {Frame}SuspendingReadOnlyParameters __curius_ctx, ref int __curius_result) {{",
            cpu,
            StringComparison.Ordinal);
        Assert.Contains(
            $"public static bool {StateMachine}SuspendingWithoutParameters({Frame}SuspendingWithoutParameters __curius_ctx, ref int __curius_result) {{",
            cpu,
            StringComparison.Ordinal);
    }

    // A typed foreach keeps its type, a for loop keeps every initializer and incrementor, and an out var in a foreach
    // source or a return value is declared before the statement
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void LoopAndReturnForms_KeepTypesSeparatorsAndHoistedDeclarations()
    {
        var cuda = Generate("StatementShapeKernels", "Cuda");
        var cpu = Generate("StatementShapeKernels", "Cpu");

        // A foreach over a kernel parameter checks its source, which may be null
        Assert.Matches(@"for\(int __curius_id_5_typed : __curius_array_ref\(__curius_id_0_data, \d+u\)\)\r?\n\{\r?\n" +
            @"__curius_id_4_sum=__curius_add_i32\(__curius_id_4_sum,__curius_id_5_typed\);\r?\n\}", cuda);
        AssertContainsLines(cuda,
            "int __curius_id_6_i;",
            "int __curius_id_7_j;",
            "for(__curius_id_6_i=0,__curius_id_7_j=__curius_id_2_n;__curius_id_6_i<__curius_id_7_j;__curius_id_6_i++,__curius_id_7_j--)",
            "{",
            "__curius_id_4_sum=__curius_add_i32(__curius_id_4_sum,__curius_mul_i32(__curius_id_6_i,__curius_id_7_j));",
            "}",
            "int __curius_id_9_first;");
        Assert.Contains(
            $"for(auto __curius_id_8_picked : __curius_array_ref(({Statements}TryGet(__curius_id_0_data," +
            "&__curius_id_9_first)?__curius_id_0_data:__curius_id_1_output), ",
            cuda,
            StringComparison.Ordinal);
        AssertContainsLines(cuda,
            $"inline __device__ int {Statements}ReturnWithOutVar(CuriusArray<int> __curius_id_0_data){{",
            "int __curius_id_1_v;",
            $"return ({Statements}TryGet(__curius_id_0_data,&__curius_id_1_v)?__curius_id_1_v:0);",
            "}");
        AssertContainsLines(cuda,
            "__curius_id_4_sum=__curius_add_i32(__curius_id_4_sum," + "__curius_ctor_" + Ns +
            "EarlyReturnConstructor(__curius_id_3_tid).__curius_mb_A);",
            "auto __curius_id_10_addFound = [&](int __curius_id_11_x) {",
            "int __curius_id_13_found;",
            $"int __curius_id_12_r = ({Statements}TryGet(__curius_id_0_data,&__curius_id_13_found)?__curius_add_i32(__curius_id_13_found,__curius_id_11_x):__curius_id_11_x);");
#pragma warning disable RS0030 // Generated C++ has no syntax tree; counts the declarations of one local in a scope
        Assert.Single(Regex.Matches(cuda, @"int __curius_id_13_found;"));
#pragma warning restore RS0030
        AssertContainsLines(cpu,
            "int __curius_id_1_w;",
            $"*__curius_result = ({Statements}TryGet(__curius_ctx->__curius_id_0_data,&__curius_id_1_w)?__curius_id_1_w:0);");
    }

    // An early return in a struct constructor returns the value under construction
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void EarlyReturnInStructConstructor_ReturnsTheValue(string dialect)
    {
        AssertContainsLines(Generate("StatementShapeKernels", dialect),
            $"{StructType}EarlyReturnConstructor __curius_self{{}};",
            "__curius_self.__curius_mb_A=__curius_id_0_a;",
            "if(__curius_id_0_a>0)",
            "{",
            "return __curius_self;",
            "}",
            "__curius_self.__curius_mb_A=__curius_neg_i32(__curius_id_0_a);",
            "return __curius_self;",
            "}");
    }

    // Every copy of the loop body gets its own label, every goto names a label of the same kernel, and the labels of
    // the expansion are not renamed by Gpu.ForUnroll
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "LabelInIteratorBodyKernel", 2)]
    [InlineData("Cuda", "LabelInIteratorBodyKernel", 2)]
    [InlineData("Cpu", "LabelInUnrolledIteratorBodyKernel", 4)]
    [InlineData("Cuda", "LabelInUnrolledIteratorBodyKernel", 4)]
    public void LabelsInCopiedIteratorBodies_AreUniqueAndMatchTheirGotos(string dialect, string kernel, int copies)
    {
        var body = KernelSource(Generate("StatementShapeKernels", dialect), kernel);

#pragma warning disable RS0030 // Generated C++ has no syntax tree; labels must be unique, a rule no snapshot states
        var labels = LabelRegex().Matches(body).Select(static m => m.Groups[1].Value).ToList();
#pragma warning restore RS0030
#pragma warning disable RS0030 // Generated C++ has no syntax tree; every goto must name a label of the same kernel
        var gotos = GotoRegex().Matches(body).Select(static m => m.Groups[1].Value).ToList();
#pragma warning restore RS0030

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
        Assert.All(gotos, target => Assert.Contains(target, labels));
        var userLabels = labels.Where(static l => l.Contains("_Skip", StringComparison.Ordinal)).ToList();
        Assert.Equal(copies, userLabels.Count);
        Assert.Equal(copies, gotos.Count(static g => g.Contains("_Skip", StringComparison.Ordinal)));
        Assert.All(
            labels.Where(static l => l.StartsWith("__curius_iter_", StringComparison.Ordinal)),
            static label => Assert.DoesNotContain("_Unroll_", label, StringComparison.Ordinal));
        if (kernel == "LabelInUnrolledIteratorBodyKernel")
        {
            Assert.Equal(2, userLabels.Count(static l => l.EndsWith("_Skip_Unroll_0", StringComparison.Ordinal)));
            Assert.Equal(2, userLabels.Count(static l => l.EndsWith("_Skip_Unroll_1", StringComparison.Ordinal)));
        }
    }

    // Gpu.ForUnroll inside Gpu.ForUnroll: the suffix of an iteration is added after the one of the outer iteration, so the
    // copies of the inner body do not share a label (C++ labels are scoped to the function)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "LabelInNestedUnrollKernel", 4)]
    [InlineData("Cuda", "LabelInNestedUnrollKernel", 4)]
    [InlineData("Cpu", "LabelInTripleUnrollKernel", 8)]
    [InlineData("Cuda", "LabelInTripleUnrollKernel", 8)]
    public void NestedForUnroll_LabelInInnerBody_GivesEachCopyItsOwnLabel(string dialect, string kernel, int copies)
    {
        var body = KernelSource(Generate("NestedUnrollLabelKernels", dialect), kernel);

#pragma warning disable RS0030 // Generated C++ has no syntax tree; labels must be unique, a rule no snapshot states
        var labels = LabelRegex().Matches(body).Select(static m => m.Groups[1].Value).ToList();
#pragma warning restore RS0030
#pragma warning disable RS0030 // Generated C++ has no syntax tree; every goto must name a label of the same kernel
        var gotos = GotoRegex().Matches(body).Select(static m => m.Groups[1].Value).ToList();
#pragma warning restore RS0030

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
        Assert.All(gotos, target => Assert.Contains(target, labels));
        Assert.Equal(gotos.Count, gotos.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(copies, labels.Count(static l => l.Contains("_L_", StringComparison.Ordinal)));
        Assert.Equal(copies, gotos.Count(static g => g.Contains("_L_", StringComparison.Ordinal)));
        if (kernel == "LabelInTripleUnrollKernel")
        {
            Assert.Contains(labels, static l => l.EndsWith("_L_Unroll_m1_Unroll_0_Unroll_1", StringComparison.Ordinal));
            Assert.Equal(2, labels.Count(static l => l.Contains("_M_Unroll_", StringComparison.Ordinal)));
        }
    }

    // What the transpiler cannot emit is stated as #error in the generated source, once per failure, at the place the
    // analyzer reports it: an instance device function, a function pointer parameter (of a suspending device function
    // on the CPU), a device function returning a managed type, and a host static field read by a kernel
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task UnsupportedDeclarations_AreStatedInTheGeneratedSource(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/Emission/StatedFailureKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            [
                ("(12,16): CURI0066", true),
                ("(16,60): CURI0003", true),
                ("(24,26): CURI0004", true),
                ("(30,23): CURI0065", true),
                ("(31,9): CURI0002", true)
            ],
            KernelDiagnostics.FindStatedFailures(run).OrderBy(static f => f.Failure, StringComparer.Ordinal));
        var generated = string.Join("\n", run.Output.SyntaxTrees.Where(t => !run.Input.SyntaxTrees.Contains(t)).Select(static t => t.ToString()));
        Assert.Contains(
            "(30,23): CURI0065: The static member 'StatedFailureKernels.s_hostCounter' cannot be accessed in GPU code",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "(12,16): CURI0066: The method 'StatedFailureKernels.InstanceHelper' is marked with [GpuDeviceFunction] but is declared on a reference type",
            generated,
            StringComparison.Ordinal);
        Assert.Contains("(16,60): CURI0003: The syntax 'FunctionPointerType' is not supported", generated, StringComparison.Ordinal);
    }

    // A call qualified with the type name and a call in an expanded iterator pass the dynamic shared memory table
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DynamicSharedMemoryHelper_QualifiedOrInsideAnIterator_GetsTheTable()
    {
        var cuda = Generate("DynamicSharedMemoryCallKernels", "Cuda");
        const string Helper = "__curius_fn_" + Ns + "DynamicSharedMemoryCallKernels__PlainHelper";

        Assert.Contains($"={Helper}(__curius_id_1_n,__curius_id_2_tid,__curius_dsmem);", cuda, StringComparison.Ordinal);
        Assert.Contains($"int __curius_il_2_4_v = {Helper}(__curius_il_1_0_n,1,__curius_dsmem);", cuda, StringComparison.Ordinal);
        Assert.Contains($"int __curius_il_3_4_v = {Helper}(__curius_il_1_0_n,2,__curius_dsmem);", cuda, StringComparison.Ordinal);
    }

    // A call in a loop of a device function that has a mask of its own passes the lanes of its iteration, narrowed to
    // that mask and matched against it by the callee; a kernel passes 0, which means no iteration to tell apart
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IterationMask_CallInLoopOfDeviceFunction_PassesKeysNarrowedToOwnMask()
    {
        var cuda = Generate("IterationMaskCallKernels", "Cuda");
        const string Kernels = "__curius_fn_" + Ns + "IterationMaskCallKernels__";

        Assert.Contains(
            $"__curius_id_1_mask={Kernels}MaskOf(__curius_iteration_set(__curius_same_iteration(__match_any_sync(__activemask(),(unsigned int)__curius_id_2_i),__curius_iteration_mask)));",
            cuda,
            StringComparison.Ordinal);
        Assert.Contains($"{Kernels}InLoop(__curius_id_1_t,0u)", cuda, StringComparison.Ordinal);
        Assert.Contains(
            $"unsigned int {Kernels}InLoop(int __curius_id_0_t, unsigned int __curius_iteration_mask){{",
            cuda,
            StringComparison.Ordinal);
    }

    // Local functions that call each other: the implementation lambdas take the hidden parameter after their own, and
    // each forwarder passes on the one it was called with
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IterationMask_RecursiveLocalFunctions_ForwardTheMask()
    {
        var cuda = Generate("IterationMaskCallKernels", "Cuda");

        Assert.Contains(
            "auto __curius_lf_impl___curius_id_1_Down = [&](auto& __curius_lf_self___curius_id_1_Down, auto& __curius_lf_self___curius_id_2_Up, unsigned int __curius_iteration_mask) -> unsigned int",
            cuda,
            StringComparison.Ordinal);
        Assert.Contains(
            "return __curius_lf_impl___curius_id_1_Down(__curius_lf_impl___curius_id_1_Down, __curius_lf_impl___curius_id_2_Up, __curius_iteration_mask);",
            cuda,
            StringComparison.Ordinal);
    }

    // A method group of a helper that takes the table cannot become a delegate (CURI0003 on the method name)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DynamicSharedMemoryHelper_AsMethodGroup_FailsWithCURI0003()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/Emission/DynamicSharedMemoryDelegateKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cuda");

        Assert.Equal([("(22,38): CURI0003", true)], KernelDiagnostics.FindStatedFailures(run));
        var diagnostic = Assert.Single(run.Analyzer);
        var span = diagnostic.Location.GetLineSpan().Span;
        Assert.Equal((22, 38, 22, 49), (span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1));
    }

    // An explicit `= default` is an initialization C# performs whatever [SkipLocalsInit] says (Roslyn emits initobj), so
    // the local keeps it with the attribute on the method, its type or its module (#622)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("SkipLocalsInitKernels", "ZeroInitializedKernel")]
    [InlineData("SkipLocalsInitKernels", "MethodSkipsKernel")]
    [InlineData("SkipLocalsInitKernels", "TypeSkipsKernel")]
    [InlineData("SkipLocalsInitModuleKernels", "ModuleSkipsKernel")]
    public void SkipLocalsInit_OnMethodTypeOrModule_KeepsTheExplicitInitializer(string testCase, string kernel)
    {
        var body = KernelSource(Generate(testCase, "Cuda"), kernel);

        Assert.Contains("\nint __curius_id_2_value = {};\n", body, StringComparison.Ordinal);
    }

    // A stack array declaration is zeroed ({}) unless it is a stackalloc without an initializer under [SkipLocalsInit].
    // The attribute is found where Roslyn looks for it: the method, the property of an accessor, a lambda or the method
    // around a local function, the containing types outward, the module. new T[N] (also as a Span) and a ReadOnlySpan
    // are always zeroed; each instantiation of a generic struct follows the same rule
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("SkipLocalsInitKernels", "int", "zeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "methodBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "methodArray", "{}")]
    [InlineData("SkipLocalsInitKernels", "const int", "methodReadOnly", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "methodSpanArray", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "lambdaSkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "lambdaZeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "genericZeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "float", "genericZeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "genericSkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "float", "genericSkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "outerSkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "outerZeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "ownSkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "propertyZeroedBuf", "{}")]
    [InlineData("SkipLocalsInitKernels", "int", "propertySkipsBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "typeBuf", "")]
    [InlineData("SkipLocalsInitKernels", "int", "nestedBuf", "")]
    [InlineData("SkipLocalsInitModuleKernels", "int", "moduleBuf", "")]
    [InlineData("SkipLocalsInitModuleKernels", "int", "moduleArray", "{}")]
    public void SkipLocalsInit_LeavesOutOnlyTheZeroFillOfAStackAlloc(
        string testCase, string elementType, string local, string initializer)
    {
        foreach (var dialect in (string[])["Cpu", "Cuda"])
        {
            var source = Generate(testCase, dialect);
#pragma warning disable RS0030 // Generated C++ has no syntax tree; the zero fill is the {} of a stack array declaration
            var match = Regex.Match(source, $@"\n{elementType} \S*_{local}\[4\](.*);\n");
#pragma warning restore RS0030
            Assert.True(match.Success, $"{local} is not declared as a stack array ({dialect}).");
            Assert.Equal(initializer, match.Groups[1].Value);
        }
    }

    // A stackalloc in an argument lives in a storage declared before the statement; it is zeroed where it is evaluated
    // unless [SkipLocalsInit] applies, as a declaration is
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ZeroInitializedKernel", "__curius_stackalloc_zero")]
    [InlineData("MethodSkipsKernel", "__curius_stackalloc_span")]
    public void StackAllocInAnArgument_IsZeroedUnlessSkipLocalsInitApplies(string kernel, string view)
    {
        var body = KernelSource(Generate("SkipLocalsInitKernels", "Cuda"), kernel);

#pragma warning disable RS0030 // Generated C++ has no syntax tree; reads the stackalloc storage name to find its use
        var storage = Regex.Match(body, @"\nint (__curius_stackalloc_\d+)\[4\];\n");
#pragma warning restore RS0030
        Assert.True(storage.Success, "The storage of the stackalloc is not declared.");
        Assert.Contains($"ReadFirst({view}({storage.Groups[1].Value}))", body, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task RecursiveIterators_ReportCURI0070AndNoInternalCompilerError(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/Emission/RecursiveIteratorKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        // Verify no CURI0048 (internal compiler error)
        Assert.DoesNotContain(run.Generator, static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id);

        // Verify no CURI0102 (method too complex)
        Assert.DoesNotContain(run.Analyzer, static d => d.Id == CuriusDiagnostics.MethodTooComplexToCompile.Id);

        // Verify CURI0070 is reported for Rec, MutualA, and MutualB with exact spans and no duplicates
        var curi0070Diagnostics = run.Analyzer
            .Where(static d => d.Id == CuriusDiagnostics.IteratorShapeNotSupported.Id)
            .OrderBy(static d => d.Location.GetLineSpan().StartLinePosition.Line)
            .Select(static d =>
            {
                var span = d.Location.GetLineSpan().Span;
                return (
                    d.Id,
                    span.Start.Line + 1,
                    span.Start.Character + 1,
                    span.End.Line + 1,
                    span.End.Character + 1,
                    d.GetMessage());
            })
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.IteratorShapeNotSupported.Id, 10, 36, 10, 39, "Iterator method 'Rec' is not supported on the GPU: recursive iterators are not supported."),
                (CuriusDiagnostics.IteratorShapeNotSupported.Id, 33, 36, 33, 43, "Iterator method 'MutualA' is not supported on the GPU: recursive iterators are not supported."),
                (CuriusDiagnostics.IteratorShapeNotSupported.Id, 46, 36, 46, 43, "Iterator method 'MutualB' is not supported on the GPU: recursive iterators are not supported.")
            ],
            curi0070Diagnostics);
    }

    [GeneratedRegex(@"(?m)^(\w+):;?$")]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"goto (\w+);")]
    private static partial Regex GotoRegex();

    private static string KernelSource(string generated, string kernel)
    {
        var start = generated.IndexOf($"{kernel}_Source = @\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{kernel}_Source is not generated.");
        var end = generated.IndexOf("\n\";", start, StringComparison.Ordinal);
        // Most callers match the C++ with regular expressions, which take a string
#pragma warning disable RS0030 // Category 5: cuts the CUDA C++ source of the kernel out of its string literal
        return generated.Substring(start, end - start);
#pragma warning restore RS0030
    }

    // A launcher of the generated C#, from the text at start (its signature) to the end of its CS8500 suppression
    private static ReadOnlySpan<char> LauncherFrom(string generated, int start)
    {
        var end = generated.IndexOf("#pragma warning restore CS8500", start, StringComparison.Ordinal);
        return generated.AsSpan(start, end - start);
    }

    private static void AssertContainsLines(string source, params string[] lines)
    {
        var expected = string.Join("\n", lines);
        Assert.True(source.Contains(expected, StringComparison.Ordinal), "Missing lines:\n" + expected);
    }

    // Not cached across tests: a mutation test run activates one compiler mutant after another in the same process
    // withPath: the tree carries the test case's file name, so that places in the output name it
    private static string Generate(string testCase, string dialect, bool withPath = false, bool isCheckedBuild = false)
    {
        var preludeHint = $"CuriusShared{dialect}Prelude.g.cs";
        var texts = GenerateTrees(testCase, dialect, withPath, isCheckedBuild)
            .Select(static t => (t.FilePath, Text: t.GetText().ToString()))
            .ToList();
        foreach (var (filePath, text) in texts)
        {
            // Only the guard at the start of the CUDA prelude may carry #error: one per branch, before any include
            var isCudaPrelude = dialect == "Cuda" && filePath.EndsWith(preludeHint, StringComparison.Ordinal);
            Assert.Equal(isCudaPrelude ? PreludeGuardErrorCount : 0, CountOccurrences(text, "#error"));
            if (isCudaPrelude)
            {
                var lastError = text.LastIndexOf("#error", StringComparison.Ordinal);
                Assert.True(
                    lastError < text.IndexOf("#include", StringComparison.Ordinal),
                    "The #error lines must be the guard before the first #include of the prelude.");
            }
        }

        return string.Join("\n", texts.Select(static t => t.Text)).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    // The branches of the guard that the CUDA prelude starts with: the macro is missing, the release is too old
    private const int PreludeGuardErrorCount = 2;

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
            index >= 0;
            index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    // The trees the generator adds for the test case, after checking that the output compiles
    private static ImmutableArray<SyntaxTree> GenerateTrees(string testCase, string dialect, bool withPath = false,
        bool isCheckedBuild = false)
    {
        var text = RoslynTestUtility.ReadTestCase($"Transpiler/Emission/{testCase}.cu.cs");
        var compilation = withPath
            ? RoslynTestUtility.CreateCompilationAt($"{testCase}.cu.cs", text)
            : RoslynTestUtility.CreateCompilation(text);
        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(compilation, dialect,
            isCheckedBuild ? new Dictionary<string, string> { ["build_property.CuriusCheckedBuild"] = "true" } : null);
        var errors = diagnostics
            .Concat(output.GetDiagnostics())
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        return driver.GetRunResult().GeneratedTrees;
    }
}
