#nullable enable
using System.IO;
using System.Linq;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Compiler.Models;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Cpu.Transpiler.Managed;

[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedStackEligibilityTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/ManagedStackEligibilityCases.cs")
    );

    private static readonly Compilation s_cooperativeCompilation = RoslynTestUtility.CreateCompilation(
        File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.GSharp.Tests.Cpu", "Analysis", "Cases",
            "ManagedStackCooperativeEligibilityCases.cs"))
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("EligibilityKernels", "BlockBarrierOnly", true)]
    [InlineData("EligibilityKernels", "SpanParameterWithBarrier", true)]
    [InlineData("EligibilityKernels", "CallsStackEligibleDeviceFunction", true)]
    [InlineData("EligibilityKernels", "WithWarpShuffle", true)]
    [InlineData("EligibilityKernels", "WithActiveMask", true)]
    [InlineData("EligibilityKernels", "CallsActiveMaskReachingDeviceFunction", true)]
    [InlineData("EligibilityKernels", "ActiveMaskWithUsing", true)]
    [InlineData("EligibilityKernels", "CallsActiveMaskWithUsing", true)]
    [InlineData("EligibilityKernels", "ShuffleWithUsing", true)]
    [InlineData("EligibilityKernels", "CooperativeKernel", true)]
    [InlineData("EligibilityKernels", "WithoutBarrier", false)]
    [InlineData("InstanceEligibilityTarget", "InstanceKernelWithBarrier", false)]
    [InlineData("EligibilityKernels", "NonSpanRefStructParameter", false)]
    [InlineData("EligibilityKernels", "NonSpanRefStructByReferenceParameter", false)]
    [InlineData("EligibilityKernels", "RefAndOutSpanParametersWithBarrier", true)]
    [InlineData("EligibilityKernels", "CallsShuffleReachingDeviceFunction", true)]
    [InlineData("InstanceEligibilityTarget", "CallsInstanceDeviceFunction", false)]
    [InlineData("WarpEligibilityKernels", "WarpOnly", true)]
    [InlineData("WarpEligibilityKernels", "CallsRecursiveShuffle", false)]
    [InlineData("EligibilityKernels", "PassesIneligibleGroupKernel", false)]
    [InlineData("EligibilityKernels", "PassesIneligibleExtensionGroupKernel", false)]
    [InlineData("EligibilityKernels", "NameofIneligibleGroupKernel", true)]
    [InlineData("EligibilityKernels", "PassesSelfGroupKernel", false)]
    [InlineData("EligibilityKernels", "PassesCycleKernel", false)]
    [InlineData("EligibilityKernels", "PassesEligibleGenericGroupKernel", true)]
    [InlineData("EligibilityKernels", "PassesIneligibleGenericGroupKernel", false)]
    [InlineData("EligibilityKernels", "PassesEligiblePartialGroupKernel", true)]
    [InlineData("EligibilityKernels", "PassesIneligiblePartialGroupKernel", false)]
    [InlineData("UserDefinedNameofKernels", "CallsUserNameofWithIneligibleGroupKernel", false)]
    [InlineData("EligibilityKernels", "StructCtorBarrierKernel", false)]
    [InlineData("EligibilityKernels", "StructCtorAndDirectBarrierKernel", false)]
    [InlineData("EligibilityKernels", "GenericStructBarrierKernel", false)]
    [InlineData("EligibilityKernels", "GenericStructPlainKernel", false)]
    [InlineData("EligibilityKernels", "GridSyncStructCtorKernel", false)]
    [InlineData("EligibilityKernels", "CallsGridSyncStructCtorDeviceKernel", false)]
    [InlineData("EligibilityKernels", "ConstrainedGenMethodKernel", false)]
    [InlineData("EligibilityKernels", "ConstrainedGenMethodPlainKernel", false)]
    [InlineData("EligibilityKernels", "PartialGenericKernel", false)]
    [InlineData("EligibilityKernels", "PartialGenericPlainKernel", false)]
    [InlineData("EligibilityKernels", "PartialStructGenericDeviceFunctionKernel", true)]
    [InlineData("EligibilityKernels", "PartialGenericStructDeviceFunctionKernel", true)]
    public void IsStackKernel_VariousShapes_MatchesExpectedEligibility(string typeName, string methodName,
        bool expected)
    {
        var method = GetMethod(typeName, methodName);
        Assert.Equal(expected, ManagedStackEligibility.IsStackKernel(method, s_compilation));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("EligibilityKernels", "StackDeviceWait", true)]
    [InlineData("EligibilityKernels", "ShuffleDeviceWait", true)]
    [InlineData("EligibilityKernels", "ActiveMaskDeviceWait", true)]
    [InlineData("EligibilityKernels", "ActiveMaskWithUsingHelper", true)]
    [InlineData("WarpEligibilityKernels", "Chain10", true)]
    [InlineData("WarpEligibilityKernels", "RecursiveShuffle", false)]
    [InlineData("InstanceEligibilityTarget", "InstanceDeviceWait", false)]
    [InlineData("EligibilityKernels", "IneligibleGroupStep", false)]
    [InlineData("EligibilityKernels", "CallsIneligibleGroupHelper", false)]
    [InlineData("EligibilityKernels", "IneligibleExtensionStep", false)]
    [InlineData("EligibilityKernels", "PassesInstanceGroupHelper", false)]
    [InlineData("EligibilityKernels", "EligibleGenericStep", true)]
    [InlineData("EligibilityKernels", "IneligibleGenericStep", false)]
    [InlineData("EligibilityKernels", "EligiblePartialStep", true)]
    [InlineData("EligibilityKernels", "IneligiblePartialStep", false)]
    [InlineData("EligibilityKernels", "StructCtorDeviceWait", false)]
    [InlineData("EligibilityKernels", "GridSyncStructCtorDeviceFunc", false)]
    public void IsStackFunction_VariousShapes_MatchesExpectedEligibility(string typeName, string methodName,
        bool expected)
    {
        var method = GetMethod(typeName, methodName);
        Assert.Equal(expected, ManagedStackEligibility.IsStackFunction(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IsStackFunction_SelfMethodGroupCycle_ReturnsFalseWithoutOverflow()
    {
        var method = GetMethod("EligibilityKernels", "SelfGroup");
        Assert.False(ManagedStackEligibility.IsStackFunction(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IsStackFunction_MutualMethodGroupCycle_ReturnsFalseWithoutOverflow()
    {
        Assert.False(ManagedStackEligibility.IsStackFunction(GetMethod("EligibilityKernels", "CycleA"), s_compilation));
        Assert.False(ManagedStackEligibility.IsStackFunction(GetMethod("EligibilityKernels", "CycleB"), s_compilation));
        Assert.False(ManagedStackEligibility.IsStackKernel(GetMethod("EligibilityKernels", "PassesCycleKernel"),
            s_compilation));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("AtTheVisitLimit", 4096, true)]
    [InlineData("OverTheVisitLimit", 4097, false)]
    public void IsStackKernel_VisitCountsAtTheLimit_RunsOnTheStackUpTo4096(string methodName, int size,
        bool expected)
    {
        var method = GetMethod("WarpEligibilityKernels", methodName);

        Assert.True(WarpFrameLayout.TryGet(method, s_compilation, out var layout));
        Assert.Equal(size, layout.Size);
        Assert.Equal(expected, ManagedStackEligibility.IsStackKernel(method, s_compilation));
        Assert.Equal(expected, ManagedStackEligibility.GetWarpFailure(method, s_compilation) is null);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("WarpEligibilityKernels", "CallsRecursiveShuffle", "cannot be placed")]
    [InlineData("WarpEligibilityKernels", "OverTheVisitLimit", "4097 visit counts")]
    public void GetWarpFailure_KernelWhoseCollectivesCannotRunOnItsStack_StatesTheReason(string typeName,
        string methodName, string reason)
    {
        var method = GetMethod(typeName, methodName);

        Assert.Contains(reason, ManagedStackEligibility.GetWarpFailure(method, s_compilation), StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("EligibilityKernels", "WithActiveMask")]
    [InlineData("EligibilityKernels", "BlockBarrierOnly")]
    [InlineData("EligibilityKernels", "ActiveMaskWithUsing")]
    [InlineData("WarpEligibilityKernels", "WarpOnly")]
    public void GetWarpFailure_NoWarpCollectiveOrPlacedCounts_HasNoReason(string typeName,
        string methodName)
    {
        Assert.Null(ManagedStackEligibility.GetWarpFailure(GetMethod(typeName, methodName), s_compilation));
    }

    // [WHY] Eligibility keeps such a kernel on its state machine; a stack form made for it anyway must fail, never give
    // its collectives site or frame 0, which would make different instances of a collective meet as one
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CallsRecursiveShuffle")]
    [InlineData("OverTheVisitLimit")]
    public void GenerateStackForm_KernelWhoseCountsDoNotFit_ThrowsAnInternalError(string methodName)
    {
        var method = GetMethod("WarpEligibilityKernels", methodName);
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        var plan = MethodEmissionPlan.Create(declaration, s_compilation.GetSemanticModel(declaration.SyntaxTree),
            isKernel: true);

        var ex = Assert.Throws<InvalidOperationException>(() => ManagedCSharpTranspiler.GenerateStackForm(in plan));

        Assert.Contains("internal error", ex.Message, StringComparison.Ordinal);
    }

    // A delegate cannot pass the frame offset that the stack form of a function reaching a warp collective takes: the
    // form of the kernel fails, and the collector keeps the kernel on its state machine with the reason. The same holds
    // for a kernel that reaches Warp.ActiveMask() and passes a function that reaches it, whose form writes the body
    // lowered for the stacks
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("PassesShuffleGroup")]
    [InlineData("PassesActiveMaskGroup")]
    public void GenerateStackForm_PassesAWarpFunctionAsAMethodGroup_Throws(string methodName)
    {
        var method = GetMethod("WarpEligibilityKernels", methodName);
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        var plan = MethodEmissionPlan.Create(declaration, s_compilation.GetSemanticModel(declaration.SyntaxTree),
            isKernel: true);

        Assert.True(ManagedStackEligibility.IsStackKernel(method, s_compilation));
        var ex = Assert.Throws<InvalidOperationException>(() => ManagedCSharpTranspiler.GenerateStackForm(in plan));
        Assert.Contains("as a method group", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CooperativeSyncGridModeKernel", true)]
    [InlineData("CooperativeSyncGridBodyKernel", true)]
    [InlineData("CallsGridBarrierDeviceFunction", true)]
    public void IsStackKernel_CooperativeAndGridSyncShapes_MatchesExpectedEligibility(string methodName, bool expected)
    {
        var method = GetCooperativeMethod(methodName);
        Assert.Equal(expected, ManagedStackEligibility.IsStackKernel(method, s_cooperativeCompilation));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("StackConsumerKernels", "CallsBlockBarrierKernel", true)]
    [InlineData("StackConsumerKernels", "CallsThroughLocalDeviceKernel", true)]
    [InlineData("DerivedStackConsumer", "CallsProtectedBarrierKernel", true)]
    [InlineData("StackConsumerKernels", "CallsGridBarrierKernel", false)]
    [InlineData("StackConsumerKernels", "CallsWarpShuffleKernel", false)]
    [InlineData("StackConsumerKernels", "CallsActiveMaskKernel", false)]
    [InlineData("StackConsumerKernels", "CallsNonPartialKernel", false)]
    public void IsStackKernel_ConsumerCallingDefaultConfigLibrary_MatchesImportedStackEligibility(
        string typeName,
        string methodName,
        bool expected)
    {
        var library = DeviceLibraryBuilder.Build(
            "StackTraitsLib",
            null,
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportStackTraitsLibrary.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Analysis/CrossAssemblyStackConsumer.cs"),
            library);

        var type = consumer.GetTypeByMetadataName($"CrossAssemblyStackConsumerCase.{typeName}")
            ?? throw new InvalidOperationException($"Type '{typeName}' not found.");
        var method = type.GetMembers(methodName).OfType<IMethodSymbol>().Single();

        Assert.Equal(expected, ManagedStackEligibility.IsStackKernel(method, consumer));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStackFailures_ConsumerCallingNonPartialLibraryFunction_ListsMissingFormWithAssembly()
    {
        var library = DeviceLibraryBuilder.Build(
            "StackTraitsLib",
            null,
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportStackTraitsLibrary.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Analysis/CrossAssemblyStackConsumer.cs"),
            library);

        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu",
                    new Dictionary<string, string> { ["build_property.GSharpManagedBarrierModel"] = "Stack" }))
            .RunGenerators(consumer);

        var result = driver.GetRunResult().Results.Single();
        var failures = Assert.Single(result.GeneratedSources,
            static s => s.HintName == StateMachineFallbackPipeline.HintName).SourceText.ToString();
        Assert.Contains(
            "// managed\tStackConsumerKernels.CallsNonPartialKernel\tImportedCallWithoutStackForm: calls ClosedStackLib.WaitClosed of StackTraitsLib, which has no stack form",
            failures, StringComparison.Ordinal);

        var kernelWrapper = Assert.Single(result.GeneratedSources,
            static s => s.HintName.EndsWith("__StackConsumerKernels.g.cs", StringComparison.Ordinal))
            .SourceText.ToString();
        Assert.Contains("ManagedStackRunner.Run(", kernelWrapper, StringComparison.Ordinal);
        Assert.Contains("\"StackConsumerKernels.CallsBlockBarrierKernel\"", kernelWrapper, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsStackKernel_StackOnlyLibraryFunction_RunsOnManagedStackWhenBothModelsStack()
    {
        var library = DeviceLibraryBuilder.Build(
            "XasmLib",
            new Dictionary<string, string> { ["build_property.GSharpExportDeviceCode"] = "false" },
            RoslynTestUtility.ReadTestCase("Diagnostics/CrossAssembly/Library.cs"),
            HandWrittenExportRecords.Read("Diagnostics/CrossAssembly/HandWrittenStackOnlyRecord.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Diagnostics/CrossAssembly/Consumer.cs"),
            library);

        var type = consumer.GetTypeByMetadataName("CrossAssemblyConsumer.ConsumerKernels")
            ?? throw new InvalidOperationException("ConsumerKernels not found.");
        var method = type.GetMembers("CallKernel").OfType<IMethodSymbol>().Single();

        Assert.True(ManagedStackEligibility.IsStackKernel(method, consumer));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IsStackFunction_CppFailedLibraryFunctionWithManagedStackForm_ReturnsFalse()
    {
        var library = DeviceLibraryBuilder.Build(
            "XasmLib",
            new Dictionary<string, string> { ["build_property.GSharpExportDeviceCode"] = "false" },
            RoslynTestUtility.ReadTestCase("Diagnostics/CrossAssembly/Library.cs"),
            HandWrittenExportRecords.Read("Diagnostics/CrossAssembly/HandWrittenCppFailedStackFormRecord.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Diagnostics/CrossAssembly/Consumer.cs"),
            library);

        var libType = consumer.GetTypeByMetadataName("XasmLib.LibMath")
            ?? throw new InvalidOperationException("LibMath not found.");
        var twice = libType.GetMembers("Twice").OfType<IMethodSymbol>().Single();
        var consumerType = consumer.GetTypeByMetadataName("CrossAssemblyConsumer.ConsumerKernels")
            ?? throw new InvalidOperationException("ConsumerKernels not found.");
        var kernel = consumerType.GetMembers("CallKernel").OfType<IMethodSymbol>().Single();

        Assert.False(ImportedStackForms.HasManagedForm(twice, consumer));
        Assert.False(ManagedStackEligibility.IsStackFunction(twice, consumer));
        Assert.False(ManagedStackEligibility.IsStackKernel(kernel, consumer));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsStackFunction_ReachesGridBarrier_ReturnsTrue()
    {
        var method = GetCooperativeMethod("GridDeviceWait");
        Assert.True(ManagedStackEligibility.IsStackFunction(method, s_cooperativeCompilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("StructCtorBarrierKernel", "StructMemberSplit")]
    [InlineData("StructCtorAndDirectBarrierKernel", "StructMemberSplit")]
    [InlineData("GenericStructBarrierKernel", "StructMemberSplit")]
    [InlineData("GenericStructPlainKernel", "NoBlockBarrier")]
    [InlineData("GridSyncStructCtorKernel", "StructMemberSplit")]
    [InlineData("CallsGridSyncStructCtorDeviceKernel", "StructMemberSplit")]
    [InlineData("ConstrainedGenMethodKernel", "StructMemberSplit")]
    [InlineData("ConstrainedGenMethodPlainKernel", "NoBlockBarrier")]
    [InlineData("PartialGenericKernel", "StructMemberSplit")]
    [InlineData("PartialGenericPlainKernel", "NoBlockBarrier")]
    public void FindKernelReason_StructMemberSplit_ReturnsStructMemberSplit(string methodName, string expectedReason)
    {
        var method = GetMethod("EligibilityKernels", methodName);
        var reason = ManagedStackEligibility.FindKernelReason(method, s_compilation);
        Assert.NotNull(reason);
        Assert.Equal(expectedReason, reason.Value.Name);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("StructCtorDeviceWait", "StructMemberSplit")]
    [InlineData("GridSyncStructCtorDeviceFunc", "StructMemberSplit")]
    public void FindFunctionReason_StructMemberSplit_ReturnsStructMemberSplit(string methodName, string expectedReason)
    {
        var method = GetMethod("EligibilityKernels", methodName);
        var reason = ManagedStackEligibility.FindFunctionReason(method, s_compilation);
        Assert.NotNull(reason);
        Assert.Equal(expectedReason, reason.Value.Name);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PartialPolyNonExtAttrDefKernel")]
    [InlineData("PartialPolyNonExtAttrImplKernel")]
    [InlineData("PartialPolyExtAttrDefKernel")]
    [InlineData("PartialPolyExtAttrImplKernel")]
    [InlineData("PartialPolyIndirectAttrDefKernel")]
    [InlineData("PartialPolyIndirectAttrImplKernel")]
    public void IsStackKernel_PartialGenericPolymorphicRecursion_TerminatesAsEligible(string methodName)
    {
        const string Source = """
            using Kassyi.GSharp.Core;

            namespace ManagedPartialPolyCases;

            public struct PolyWrap<T>
            {
                public T Value;
            }

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static partial void PartialPolyNonExtAttrDef<T>(int depth);

                public static partial void PartialPolyNonExtAttrDef<T>(int depth)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyNonExtAttrDef<PolyWrap<T>>(depth - 1);
                }

                [GpuKernel]
                public static void PartialPolyNonExtAttrDefKernel(int[] data)
                {
                    PartialPolyNonExtAttrDef<int>(2);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                public static partial void PartialPolyNonExtAttrImpl<T>(int depth);

                [GpuDeviceFunction]
                public static partial void PartialPolyNonExtAttrImpl<T>(int depth)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyNonExtAttrImpl<PolyWrap<T>>(depth - 1);
                }

                [GpuKernel]
                public static void PartialPolyNonExtAttrImplKernel(int[] data)
                {
                    PartialPolyNonExtAttrImpl<int>(2);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                [GpuDeviceFunction]
                public static partial int PartialPolyExtAttrDef<T>(this int depth, T value);

                public static partial int PartialPolyExtAttrDef<T>(this int depth, T value) =>
                    depth <= 0 ? 0 : (depth - 1).PartialPolyExtAttrDef(new PolyWrap<T> { Value = value });

                [GpuKernel]
                public static void PartialPolyExtAttrDefKernel(int[] data)
                {
                    data[0] = 2.PartialPolyExtAttrDef(0);
                    Gpu.SyncThreads();
                }

                public static partial int PartialPolyExtAttrImpl<T>(this int depth, T value);

                [GpuDeviceFunction]
                public static partial int PartialPolyExtAttrImpl<T>(this int depth, T value) =>
                    depth <= 0 ? 0 : (depth - 1).PartialPolyExtAttrImpl(new PolyWrap<T> { Value = value });

                [GpuKernel]
                public static void PartialPolyExtAttrImplKernel(int[] data)
                {
                    data[0] = 2.PartialPolyExtAttrImpl(0);
                    Gpu.SyncThreads();
                }

                [GpuDeviceFunction]
                public static partial void PartialPolyIndirectAttrDef<T>(int depth);

                public static partial void PartialPolyIndirectAttrDef<T>(int depth)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyIndirectHelperDef<T>(depth);
                }

                [GpuDeviceFunction]
                public static void PartialPolyIndirectHelperDef<U>(int depth) =>
                    PartialPolyIndirectAttrDef<PolyWrap<U>>(depth - 1);

                [GpuKernel]
                public static void PartialPolyIndirectAttrDefKernel(int[] data)
                {
                    PartialPolyIndirectAttrDef<int>(2);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                public static partial void PartialPolyIndirectAttrImpl<T>(int depth);

                [GpuDeviceFunction]
                public static partial void PartialPolyIndirectAttrImpl<T>(int depth)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyIndirectHelperImpl<T>(depth);
                }

                [GpuDeviceFunction]
                public static void PartialPolyIndirectHelperImpl<U>(int depth) =>
                    PartialPolyIndirectAttrImpl<PolyWrap<U>>(depth - 1);

                [GpuKernel]
                public static void PartialPolyIndirectAttrImplKernel(int[] data)
                {
                    PartialPolyIndirectAttrImpl<int>(2);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var type = compilation.GetTypeByMetadataName("ManagedPartialPolyCases.Kernels")
            ?? throw new InvalidOperationException("Type 'Kernels' not found.");
        var method = type.GetMembers(methodName).OfType<IMethodSymbol>().Single();

        Assert.True(ManagedStackEligibility.IsStackKernel(method, compilation));
        Assert.Null(ManagedStackEligibility.FindKernelReason(method, compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsStackFunction_LeftOutGenericDeviceFunction_ReturnsFalse()
    {
        var library = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportStackTraitsLibrary.cs"));
        var libType = library.GetTypeByMetadataName("StackTraitsCase.StackTraitsLib")
            ?? throw new InvalidOperationException("StackTraitsLib not found.");
        var waitGeneric = libType.GetMembers("WaitGeneric").OfType<IMethodSymbol>().Single();

        Assert.False(ManagedStackEligibility.IsStackFunction(waitGeneric, library));
    }

    // The operator macro target is skipped until the stack models run suspending operator macros (#2273)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsStackKernel_SuspendingOperatorMacroInNonPartialType_SkipsMacroTarget()
    {
        const string Source = """
            using Kassyi.GSharp.Core;

            namespace ManagedOperatorMacroSkipCases;

            public struct NonPartialMacroSum
            {
                public int V;

                [GpuOperatorMacro(typeof(NonPartialMacroOps), nameof(NonPartialMacroOps.Add))]
                public static NonPartialMacroSum operator +(NonPartialMacroSum left, NonPartialMacroSum right) =>
                    throw new GpuOnlyException();
            }

            public static class NonPartialMacroOps
            {
                [GpuDeviceFunction]
                public static void Add(ref NonPartialMacroSum result, NonPartialMacroSum left, NonPartialMacroSum right)
                {
                    Gpu.SyncThreads();
                    result.V = left.V + right.V;
                }
            }

            public static partial class Kernels
            {
                [GpuKernel]
                public static void OperatorMacroWithBarrierKernel(int[] data)
                {
                    var x = new NonPartialMacroSum { V = data[ThreadIndex.X] };
                    Gpu.SyncThreads();
                    NonPartialMacroSum z;
                    z = x + x;
                    data[ThreadIndex.X] = z.V;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var type = compilation.GetTypeByMetadataName("ManagedOperatorMacroSkipCases.Kernels")
            ?? throw new InvalidOperationException("Type 'Kernels' not found.");
        var kernel = type.GetMembers("OperatorMacroWithBarrierKernel").OfType<IMethodSymbol>().Single();

        Assert.True(ManagedStackEligibility.IsStackKernel(kernel, compilation));
        Assert.Null(ManagedStackEligibility.FindKernelReason(kernel, compilation));

        var forms = ManagedStackFormCollector.Collect(
            compilation, ManagedBarrierModel.Stack, exportDeviceCode: false, CancellationToken.None);
        var fallback = Assert.Single(
            forms.Fallbacks,
            static f => f.MethodName == "Kernels.OperatorMacroWithBarrierKernel");
        Assert.Equal("StackFormGenerationFailed", fallback.Reason.Name);
    }

    private const string GenericStructMethodSource = """
        using System;
        using Kassyi.GSharp.Core;

        namespace ManagedGenericStructMethodCases;

        public interface IAct
        {
            static abstract void Act();
        }

        public partial struct BarrierDevAct : IAct
        {
            [GpuDeviceFunction]
            public static void Act() => Gpu.SyncThreads();
        }

        public partial struct PlainDevAct : IAct
        {
            [GpuDeviceFunction]
            public static void Act()
            {
            }
        }

        public partial struct GenBox<T> where T : struct, IAct
        {
            [GpuDeviceFunction]
            public static void Step() => T.Act();
        }

        public partial struct PartialGenStruct<T> where T : struct, IAct
        {
            [GpuDeviceFunction]
            public static partial void PartialHelper();

            public static partial void PartialHelper() => T.Act();
        }

        public static partial class Kernels
        {
            [GpuKernel]
            public static void CallsGenBoxBarrierOnly(int[] data)
            {
                GenBox<BarrierDevAct>.Step();
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel]
            public static void CallsGenBoxBarrierPlusSync(int[] data)
            {
                Gpu.SyncThreads();
                GenBox<BarrierDevAct>.Step();
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel]
            public static void PassesGenBoxBarrierMethodGroup(int[] data)
            {
                Gpu.SyncThreads();
                Action step = GenBox<BarrierDevAct>.Step;
                step();
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel]
            public static void CallsPartialGenStructBarrierPlusSync(int[] data)
            {
                Gpu.SyncThreads();
                PartialGenStruct<BarrierDevAct>.PartialHelper();
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel]
            public static void CallsGenBoxPlainPlusSync(int[] data)
            {
                Gpu.SyncThreads();
                GenBox<PlainDevAct>.Step();
                data[ThreadIndex.X] = 1;
            }
        }
        """;

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CallsGenBoxBarrierOnly", false)]
    [InlineData("CallsGenBoxBarrierPlusSync", false)]
    [InlineData("PassesGenBoxBarrierMethodGroup", false)]
    [InlineData("CallsPartialGenStructBarrierPlusSync", false)]
    [InlineData("CallsGenBoxPlainPlusSync", true)]
    public void FindKernelReason_NonGenericMethodOnGenericStruct_ReportsGenericDeviceFunctionInsteadOfNoBlockBarrier(
        string methodName,
        bool expectedEligible)
    {
        var compilation = RoslynTestUtility.CreateCompilation(GenericStructMethodSource);
        var type = compilation.GetTypeByMetadataName("ManagedGenericStructMethodCases.Kernels")
            ?? throw new InvalidOperationException("Type 'Kernels' not found.");
        var kernel = type.GetMembers(methodName).OfType<IMethodSymbol>().Single();
        var declaration = (MethodDeclarationSyntax)kernel.DeclaringSyntaxReferences[0].GetSyntax();
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);

        Assert.Equal(NativeStackObstacle.None, NativeStackEligibility.Classify(kernel, declaration, model));

        var reason = ManagedStackEligibility.FindKernelReason(kernel, compilation);
        var forms = ManagedStackFormCollector.Collect(
            compilation, ManagedBarrierModel.Stack, exportDeviceCode: false, CancellationToken.None);
        if (expectedEligible)
        {
            Assert.Null(reason);
            Assert.Contains(forms.Kernels,
                k => k.KernelName == GlobalCppNames.GetKernelName(kernel));
        }
        else
        {
            Assert.NotNull(reason);
            Assert.Equal("GenericDeviceFunction", reason.Value.Name);
            var fallback = Assert.Single(forms.Fallbacks,
                f => f.MethodName == KernelHostNames.GetMessageName(kernel));
            Assert.Equal("GenericDeviceFunction", fallback.Reason.Name);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsStackFunction_ConstructedGenericStructMethods_AvoidsCacheCollision()
    {
        var compilation = RoslynTestUtility.CreateCompilation(GenericStructMethodSource);
        var genBox = compilation.GetTypeByMetadataName("ManagedGenericStructMethodCases.GenBox`1")
            ?? throw new InvalidOperationException("Type 'GenBox' not found.");
        var plainAct = compilation.GetTypeByMetadataName("ManagedGenericStructMethodCases.PlainDevAct")
            ?? throw new InvalidOperationException("Type 'PlainDevAct' not found.");
        var barrierAct = compilation.GetTypeByMetadataName("ManagedGenericStructMethodCases.BarrierDevAct")
            ?? throw new InvalidOperationException("Type 'BarrierDevAct' not found.");

        var plainStep = genBox.Construct(plainAct).GetMembers("Step").OfType<IMethodSymbol>().Single();
        var barrierStep = genBox.Construct(barrierAct).GetMembers("Step").OfType<IMethodSymbol>().Single();

        Assert.False(ManagedStackEligibility.IsStackFunction(plainStep, compilation));
        Assert.Equal(
            nameof(NativeStackObstacle.NoBlockBarrier),
            ManagedStackEligibility.FindFunctionReason(plainStep, compilation)?.Name);

        Assert.False(ManagedStackEligibility.IsStackFunction(barrierStep, compilation));
        Assert.Equal(
            "GenericDeviceFunction",
            ManagedStackEligibility.FindFunctionReason(barrierStep, compilation)?.Name);
    }

    private static IMethodSymbol GetMethod(string typeName, string methodName)
    {
        var type = s_compilation.GetTypeByMetadataName($"ManagedStackEligibilityCases.{typeName}") ??
            throw new InvalidOperationException($"Type '{typeName}' not found.");
        return type.GetMembers(methodName).OfType<IMethodSymbol>().Single();
    }

    private static IMethodSymbol GetCooperativeMethod(string methodName)
    {
        var type = s_cooperativeCompilation.GetTypeByMetadataName(
                "ManagedStackCooperativeEligibilityCases.CooperativeEligibilityKernels") ??
            throw new InvalidOperationException("Type 'CooperativeEligibilityKernels' not found.");
        return type.GetMembers(methodName).OfType<IMethodSymbol>().Single();
    }
}
