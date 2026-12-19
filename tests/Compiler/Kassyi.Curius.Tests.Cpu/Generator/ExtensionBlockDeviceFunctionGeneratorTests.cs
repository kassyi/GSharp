using Kassyi.Curius.Compiler;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// A <c>[GpuDeviceFunction]</c> in a C# 14 <c>extension(...)</c> block: C# compiles a member of the block to a static
/// method of the class around it, and the generator names, declares and calls it as that method. Instance members have no
/// receiver parameter in the device forms and are reported (CURI0066). Neither shape stops the generator, so the other
/// kernels of the project keep their code.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ExtensionBlockDeviceFunctionGeneratorTests
{
    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    private static CSharpCompilation CreateCompilation(params string[] testCases) =>
        RoslynTestUtility.CreateCompilationAt(testCases
                .Select(static testCase => (testCase + ".cs", RoslynTestUtility.ReadTestCase("Generators/" + testCase + ".cs")))
                .ToArray())
            .WithAssemblyName("ExtensionBlockTest");

    private static (GeneratorRunResult Result, Compilation Output, ImmutableArray<Diagnostic> Diagnostics) Run(
        string testCase, string dialect) => RunFiles(dialect, testCase);

    private static (GeneratorRunResult Result, Compilation Output, ImmutableArray<Diagnostic> Diagnostics) RunFiles(
        string dialect, params string[] testCases) => RunCompilation(CreateCompilation(testCases), dialect);

    private static (GeneratorRunResult Result, Compilation Output, ImmutableArray<Diagnostic> Diagnostics) RunCompilation(
        Compilation compilation, string dialect)
    {
        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: s_parseOptions,
                optionsProvider: new TestAnalyzerConfigOptionsProvider(dialect))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return (driver.GetRunResult().Results.Single(), output, diagnostics);
    }

    private static string GetAllSources(GeneratorRunResult result) =>
        string.Join("\n", result.GeneratedSources.Select(static s => s.SourceText.ToString()));

    private static string GetSource(GeneratorRunResult result, string hintNameSuffix)
    {
        var matches = result.GeneratedSources
            .Where(s => s.HintName.EndsWith(hintNameSuffix, StringComparison.Ordinal))
            .ToList();
        Assert.True(matches.Count == 1,
            hintNameSuffix + " in " + string.Join(", ", result.GeneratedSources.Select(static s => s.HintName)));
        return matches[0].SourceText.ToString();
    }

    // The managed copy reports each array element that a kernel reads to the race entries: data[1] is written
    // __curius_race_load(in data[1], <site>). The tests of the call writer check the call as the writer wrote it, around
    // that wrapper, so it is taken off again here
    private static string WithoutRaceLoads(string source)
    {
        const string Prefix = "global::Kassyi.Curius.Core.ManagedGpuContext.__curius_race_load(in ";
        var text = source;
        int start;
        while ((start = text.IndexOf(Prefix, StringComparison.Ordinal)) >= 0)
        {
            var open = start + Prefix.Length;
            var depth = 1;
            var comma = -1;
            var end = open;
            for (; end < text.Length && depth > 0; end++)
            {
                switch (text[end])
                {
                    case '(' or '[':
                        depth++;
                        break;
                    case ')' or ']':
                        depth--;
                        break;
                    case ',' when depth == 1 && comma < 0:
                        comma = end;
                        break;
                }
            }

            Assert.True(depth == 0 && comma > 0, "A race load that ends: " + text);
            text = string.Concat(text.AsSpan(0, start), text.AsSpan(open, comma - open), text.AsSpan(end));
        }

        return text;
    }

    // Each call of a block member in the user's code as ExtensionBlockCalls writes it (the call as the generator gives the
    // arguments to it), one per line; the generated managed copy may route the call to a generated callee instead
    private static string BuildBlockCalls(string testCase)
    {
        var compilation = CreateCompilation(testCase);
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var written = new List<string>();
        foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (ExtensionBlockCalls.IsBlockCall(call, model, out var method))
            {
                var name = ((MemberAccessExpressionSyntax)call.Expression).Name;
                written.Add(ExtensionBlockCalls.BuildCall(call, method, call.ArgumentList.Arguments, name, model)
                    .NormalizeWhitespace().ToString());
            }
        }

        return string.Join("\n", written);
    }

    private static string GetErrors(Compilation output) => string.Join(Environment.NewLine,
        output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString()));

    private static IMethodSymbol GetBlockMember(string testCase, string name)
    {
        var compilation = CreateCompilation(testCase);
        var ext = compilation.GetTypeByMetadataName("ExtensionBlockCase.Ext") ??
                  throw new InvalidOperationException("The test case has no class Ext.");
        return ext.GetTypeMembers()
            .Where(static block => block.TypeKind == TypeKind.Extension)
            .SelectMany(block => block.GetMembers(name))
            .OfType<IMethodSymbol>()
            .First();
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_StaticMemberOfExtensionBlock_GeneratesTheKernelsWithoutAFailure(string dialect)
    {
        var (result, output, diagnostics) = Run("ExtensionBlockDeviceFunctions", dialect);

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CS8785");
        Assert.NotEmpty(GetSource(result, "ExtensionBlockCase__Kern.g.cs"));
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // The overloads of the two blocks and of the class are the overloads of one class: distinct device names, and the
    // call that C# bound is the call that runs
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "CuriusSharedCpuDeviceCode.g.cs")]
    [InlineData("Cuda", "CuriusSharedCudaDeviceCode.g.cs")]
    public void Generator_OverloadsOfBlocksAndClass_GetDistinctDeviceFunctions(string dialect, string deviceHint)
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", dialect);
        var device = GetSource(result, deviceHint);
        var kernel = GetSource(result, "ExtensionBlockCase__Kern.g.cs");

        string[] names =
        [
            "__curius_fn_ExtensionBlockCase__Ext__Twice_o0",
            "__curius_fn_ExtensionBlockCase__Ext__Twice_o1",
            "__curius_fn_ExtensionBlockCase__Ext__Twice_o2",
            "__curius_fn_ExtensionBlockCase__Ext__Twice_o3",
        ];
        foreach (var name in names)
        {
            Assert.Contains(name + "(", device, StringComparison.Ordinal);
            Assert.Contains(name + "(", kernel, StringComparison.Ordinal);
        }
    }

    // The managed copy of the kernel (the CPU dialect) is written into a file without the usings of the user's files, so
    // a call of a block member is the static call of the class that holds the block
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generator_CallOfExtensionBlockMember_IsTheStaticCallOfItsClassInTheManagedCopy()
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", "Cpu");

        var kernel = WithoutRaceLoads(GetSource(result, "ExtensionBlockCase__Kern.g.cs"));

        Assert.Contains("global::ExtensionBlockCase.Ext.Twice(data[1])", kernel, StringComparison.Ordinal);
        Assert.Contains("global::ExtensionBlockCase.Ext.Twice((short)data[1])", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("int.Twice(", kernel, StringComparison.Ordinal);
    }

    // The static call of the class also sees the class's own overload: the argument is cast to the parameter of the
    // member that C# bound, so the call keeps its target
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_CallOfBlockMemberWithAClassOverloadOfTheSameName_CastsTheArgumentToTheBoundParameter()
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", "Cpu");

        var kernel = WithoutRaceLoads(GetSource(result, "ExtensionBlockCase__Kern.g.cs"));

        Assert.Contains("global::ExtensionBlockCase.Ext.Rescale((long)(data[1]))", kernel, StringComparison.Ordinal);
    }

    // The managed state machine of a member that reaches a barrier is written into the class around the block
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_MemberOfExtensionBlockThatReachesABarrier_GetsAManagedStateMachineInTheClassAroundTheBlock(
        string dialect)
    {
        var (result, output, _) = Run("ExtensionBlockSuspending", dialect);

        Assert.Null(result.Exception);
        var machines = GetSource(result, "ExtensionBlockSuspendingCase__Ext.DeviceStateMachines.g.cs");
        Assert.Contains("__curius_statemachine_ExtensionBlockSuspendingCase__Ext__SyncAdd", machines,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is not generated",
            GetSource(result, "ExtensionBlockSuspendingCase__Kern.g.cs"), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // An instance member, an instance accessor and a member of a generic block: CURI0066 names the class around the block
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyzers_InstanceMembersOfExtensionBlocks_ReportCURI0066WithTheClassAroundTheBlock(string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockUnsupportedMembers"),
            dialect);

        var reported = run.Analyzer
            .Where(static d => d.Id == "CURI0066")
            .Select(static d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(5, reported.Count);
        foreach (var name in new[] { "Count", "Doubled", "Prop", "Sum", "SyncDoubled" })
        {
            Assert.Contains(reported, message => message.StartsWith($"The method 'Ext.{name}' is marked", StringComparison.Ordinal) &&
                                                 message.Contains("instance member of an extension block", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(run.Analyzer.Concat(run.Generator),
            static d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("'.", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Generator, static d => d.Id == "CS8785");
    }

    // Another assembly calls the members of the blocks: the names come from the records of the library, which keys them
    // by the implementation method, so each call reaches the function that the library defines
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "CuriusSharedCpuDeviceCode.g.cs")]
    [InlineData("Cuda", "CuriusSharedCudaDeviceCode.g.cs")]
    public void Generator_MembersOfExtensionBlocksOfAnotherAssembly_CallTheFunctionsOfTheLibrary(string dialect,
        string deviceHint)
    {
        var library = DeviceLibraryBuilder.Build("ExtensionBlockLibrary", null,
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockDeviceFunctions.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockImportConsumer.cs"), library);

        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: s_parseOptions,
                optionsProvider: new TestAnalyzerConfigOptionsProvider(dialect))
            .RunGeneratorsAndUpdateCompilation(consumer, out var output, out _);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        var kernel = GetSource(result, "ExtensionBlockImportCase__ImportKernels.g.cs");
        var device = GetSource(result, deviceHint);
        for (var ordinal = 0; ordinal < 4; ordinal++)
        {
            var name = "__curius_fn_ExtensionBlockCase__Ext__Twice_o" + ordinal;
            Assert.Contains(name + "(", kernel, StringComparison.Ordinal);
            Assert.Contains(name + "(", device, StringComparison.Ordinal);
        }

        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // C# finds a block member through the namespace of its class, which the generated file does not import
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_MemberOfExtensionBlockInAnotherNamespace_IsCalledThroughItsClassInTheManagedCopy()
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
                ("ext.cs", RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockDeviceFunctions.cs")),
                ("consumer.cs", RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockImportConsumer.cs")))
            .WithAssemblyName("ExtensionBlockTest");
        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: s_parseOptions,
                optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu"))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.Contains("global::ExtensionBlockCase.Ext.Twice(data[1])",
            WithoutRaceLoads(GetSource(result, "ExtensionBlockImportCase__ImportKernels.g.cs")), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // An operator of an extension block: CURI0060 names the class around the block, not the block (whose name is empty)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyzers_OperatorOfExtensionBlock_ReportsCURI0060WithTheClassAroundTheBlock(string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockOperators"), dialect);

        var reported = run.Analyzer
            .Where(static d => d.Id == "CURI0060")
            .Select(static d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

        Assert.Equal(5, reported.Count);
        foreach (var message in reported)
        {
            Assert.Contains("of 'VecExt'", message, StringComparison.Ordinal);
            Assert.DoesNotContain("of ''", message, StringComparison.Ordinal);
        }
    }

    // The analyzer is off in the test projects, so the text that the transpiler writes into the generated code is fixed here
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_OperatorOfExtensionBlock_StatesTheClassAroundTheBlockInTheGeneratedCode(string dialect)
    {
        var (result, _, _) = Run("ExtensionBlockOperators", dialect);

        Assert.Null(result.Exception);
        var sources = GetAllSources(result);
        Assert.Contains("The user-defined operator 'op_Addition' of 'VecExt'", sources, StringComparison.Ordinal);
        Assert.DoesNotContain("of ''", sources, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_StaticAccessorOfExtensionBlock_ReportsCURI0065WithTheClassAroundTheBlock()
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockUnsupportedMembers"), "Cpu");

        var message = Assert.Single(run.Analyzer, static d => d.Id == "CURI0065")
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("'Ext.StaticProp'", message, StringComparison.Ordinal);
    }


    // The call that C# bound is the call that runs: each call of the kernel names the overload of its own block
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_CallsOfOverloadsOfBlocksAndClass_NameTheOverloadThatCSharpBound(string dialect)
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", dialect);
        var kernel = GetSource(result, "ExtensionBlockCase__Kern.g.cs");

        (int Element, string Callee)[] expected =
        [
            (0, "Twice_o0"), // int.Twice(int)
            (2, "Twice_o1"), // int.Twice(long)
            (3, "Twice_o2"), // long.Twice(short)
            (4, "Twice_o3"), // Ext.Twice(byte), the class's own
            (5, "Chain"),
        ];
        foreach (var (element, callee) in expected)
        {
            var assignment = new System.Text.RegularExpressions.Regex(
                $@"__curius_array_at\(__curius_id_0_data, {element}, \d+u\)=__curius_fn_ExtensionBlockCase__Ext__{callee}\(");
            Assert.Matches(assignment, kernel);
        }
    }

    // A static member of a generic block has no type parameter on the method that C# compiles it to in the generated
    // code: whatever the generator does with it, the generated code must not break
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_StaticMemberOfGenericExtensionBlock_LeavesNoErrorInTheGeneratedCode(string dialect)
    {
        var (result, output, diagnostics) = Run("ExtensionBlockGenericMembers", dialect);

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CS8785");
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // using static of the user's file selects one class: the generated file must bind to the same member
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_UsingStaticOfOneOfTwoClassesWithTheSameBlockMember_BindsTheSameInTheManagedCopy()
    {
        var (result, output, _) = RunFiles("Cpu", "ExtensionBlockUsingStatic");

        Assert.Null(result.Exception);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // One generated file holds the managed copies of every part of a partial class, so the usings of one part must not
    // change what a call in another part binds to
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_PartialKernelClassInFilesWithDifferentUsings_BindsEachCallToItsOwnMember()
    {
        var (result, output, _) = RunFiles("Cpu", "ExtensionBlockSplitClassFirst", "ExtensionBlockSplitClassSecond");

        Assert.Null(result.Exception);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // A transpiler failure of a block member is reported (CURI0048) without stopping the generator: the other kernels of
    // the compilation keep their code
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_BlockMemberThatTheTranspilerFailsOn_ReportsCURI0048AndKeepsTheOtherKernels(string dialect)
    {
        var (result, _, diagnostics) = Run("ExtensionBlockInternalError", dialect);

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CS8785");
        Assert.Contains(diagnostics, static d => d.Id == "CURI0048");
        Assert.NotEmpty(GetSource(result, "ExtensionBlockInternalErrorCase__Kern.g.cs"));
    }

    // A kernel has no launcher in an extension block (CURI0111), and the other kernels keep theirs
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyzers_KernelInExtensionBlock_ReportsCURI0111AndGeneratesNoLauncher(string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockKernel"), dialect);

        Assert.Contains(run.Analyzer, static d => d.Id == "CURI0111");
        Assert.DoesNotContain(run.Generator, static d => d.Id == "CS8785");
        var generated = string.Join("\n", run.Output.SyntaxTrees
            .Where(tree => !run.Input.SyntaxTrees.Contains(tree))
            .Select(static tree => tree.ToString()));
        Assert.DoesNotContain("InBlock", generated, StringComparison.Ordinal);
        Assert.Contains("LaunchOther", generated, StringComparison.Ordinal);
        Assert.True(GetErrors(run.Output).Length == 0, GetErrors(run.Output));
    }

    // A library's block member that reaches a barrier: the consumer runs it on the managed path through the frame that
    // the library exports
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "CuriusSharedCpuDeviceCode.g.cs")]
    [InlineData("Cuda", "CuriusSharedCudaDeviceCode.g.cs")]
    public void Generator_SuspendingMemberOfExtensionBlockOfAnotherAssembly_RunsThroughTheLibrarysFrame(string dialect,
        string deviceHint)
    {
        var library = DeviceLibraryBuilder.Build("ExtensionBlockSuspendingLibrary", null,
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockSuspending.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockSuspendingImportConsumer.cs"), library);

        var (result, output, _) = RunCompilation(consumer, dialect);

        Assert.Null(result.Exception);
        var kernel = GetSource(result, "ExtensionBlockSuspendingImportCase__ImportKernels.g.cs");
        Assert.DoesNotContain("is not generated", kernel, StringComparison.Ordinal);
        Assert.Contains("__curius_fn_ExtensionBlockSuspendingCase__Ext__SyncAdd(", GetSource(result, deviceHint),
            StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // A device function that reaches a barrier in one namespace calls a block member of another: the file with its
    // managed state machine compiles
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_SuspendingFunctionCallingABlockMemberOfAnotherNamespace_LeavesNoErrorInTheGeneratedCode(
        string dialect)
    {
        var (result, output, _) = RunFiles(dialect, "ExtensionBlockSuspendingCrossNamespace");

        Assert.Null(result.Exception);
        GetSource(result, "ExtensionBlockCrossB__Dev.DeviceStateMachines.g.cs");
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // The managed state machine of a member of a class that is not partial is not generated; the kernel that calls it says so
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generator_SuspendingMemberOfBlockInClassThatIsNotPartial_NamesTheClassWhenTheManagedPathCannotRun()
    {
        var (result, _, _) = Run("ExtensionBlockNotPartial", "Cpu");

        Assert.Contains("managed state machine of 'Ext.SyncAdd' is not generated",
            GetSource(result, "ExtensionBlockNotPartialCase__Kern.g.cs"), StringComparison.Ordinal);
    }

    // The texts that the transpiler states in the generated code name the class around the block
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_UnsupportedMembersOfExtensionBlocks_StateTheClassAroundTheBlockInTheGeneratedCode(
        string dialect)
    {
        var (result, _, _) = Run("ExtensionBlockUnsupportedMembers", dialect);
        var kernel = GetSource(result, "ExtensionBlockUnsupportedCase__Kern.g.cs");
        var device = GetSource(result, dialect == "Cpu" ? "CuriusSharedCpuDeviceCode.g.cs" : "CuriusSharedCudaDeviceCode.g.cs");

        // A static property named through its type, an instance member, one that reaches a barrier, a parameter type
        Assert.Contains("The static member 'Ext.StaticProp'", kernel, StringComparison.Ordinal);
        Assert.Contains("The method 'Ext.Doubled' is marked", device, StringComparison.Ordinal);
        Assert.Contains("The method 'Ext.SyncDoubled' is marked", device, StringComparison.Ordinal);
        Assert.Contains("device function 'Ext.Sink'", device, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_DeviceFunctionParameterOfExtensionBlock_ReportsCURI0112WithTheClassAroundTheBlock()
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockUnsupportedMembers"), "Cpu");

        var message = Assert.Single(run.Analyzer, static d => d.Id == "CURI0112")
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("device function 'Ext.Sink'", message, StringComparison.Ordinal);
    }

    // The kernel of the C# execution names the function of another assembly that reaches a barrier
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_SuspendingBlockMemberOfAnotherAssembly_NamesTheClassAroundTheBlockOnTheCSharpExecutionPath()
    {
        var library = DeviceLibraryBuilder.Build("ExtensionBlockSuspendingNameLibrary", null,
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockSuspending.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockSuspendingImportConsumer.cs"), library);

        var (result, _, _) = RunCompilation(consumer, "Cpu");

        Assert.Contains("Ext.SyncAdd() of another assembly, which reaches a barrier",
            GetSource(result, "ExtensionBlockSuspendingImportCase__ImportKernels.g.cs"), StringComparison.Ordinal);
    }

    // The type parameter of the block is the one of a member of a generic type: its use is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_StaticMemberOfGenericExtensionBlockNamingItsTypeParameter_ReportsCURI0003()
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockGenericMembers"), "Cpu");

        Assert.Contains(run.Analyzer, static d => d.Id == "CURI0003" &&
            d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("type parameter", StringComparison.Ordinal));
    }

    // Without export records (the library was built without CuriusExportDeviceCode), the consumer is told which function
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_BlockMemberOfALibraryWithoutRecords_NamesTheClassAroundTheBlock()
    {
        var library = DeviceLibraryBuilder.Build("ExtensionBlockNoRecordLibrary",
            new Dictionary<string, string> { ["build_property.CuriusExportDeviceCode"] = "false" },
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockDeviceFunctions.cs"));
        var consumer = DeviceLibraryBuilder.CreateConsumer(
            RoslynTestUtility.ReadTestCase("Generators/ExtensionBlockImportConsumer.cs"), library);

        var run = await KernelDiagnostics.RunCompilationAsync(consumer, "Cpu");

        Assert.Contains(run.Analyzer, static d =>
            d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("Ext.Twice", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Analyzer, static d =>
            d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("'.Twice", StringComparison.Ordinal));
    }

    // A form that no written call can bind exactly (an argument for an in parameter that is not a variable, next to a
    // class overload that takes it by value) is reported, not written as a call of the other method
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyzers_InArgumentThatIsNotAVariableNextToAByValueOverload_ReportsCURI0003OnlyForThatCall(
        string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockInArgumentNet"), dialect);

        var reported = Assert.Single(run.Analyzer, static d => d.Id == "CURI0003");
        Assert.Contains("extension block member", reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
        Assert.Equal(26, reported.Location.GetLineSpan().StartLinePosition.Line + 1);
    }

    // Every argument of the call is written again, whatever their number
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_CallOfBlockMemberWithSeveralArguments_WritesEachOneCastToItsParameter()
    {
        var (result, output, diagnostics) = Run("ExtensionBlockCallArguments", "Cpu");

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CURI0048");
        Assert.Contains("global::ExtensionBlockArgumentsCase.Ext.Add3(data[1], (long)(data[2]))",
            WithoutRaceLoads(GetSource(result, "ExtensionBlockArgumentsCase__Kern.g.cs")), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // The omitted caller-info parameter gets its value by name later, so the default after it is named too
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_OmittedParameterBeforeAnOmittedDefault_GivesTheDefaultByName()
    {
        var (result, _, _) = Run("ExtensionBlockCallArguments", "Cpu");

        Assert.Contains("global::ExtensionBlockArgumentsCase.Ext.Skip(data[1], y: (int)(5), line: ",
            WithoutRaceLoads(GetSource(result, "ExtensionBlockArgumentsCase__Kern.g.cs")), StringComparison.Ordinal);
    }

    // Each default is the exact C# literal of its value: NaN and the infinities by name, the sign of a zero, a character
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_OmittedDefaultsOfSpecialValues_AreWrittenAsExactConstants()
    {
        var (result, _, _) = Run("ExtensionBlockCallArguments", "Cpu");

        Assert.Contains(
            "a: (double)(double.NaN), b: (double)(double.PositiveInfinity), c: (double)(-0D), " +
            "f: (float)(float.NegativeInfinity), ch: (char)('\\n')",
            GetSource(result, "ExtensionBlockArgumentsCase__Kern.g.cs"), StringComparison.Ordinal);
    }

    // decimal, DateTime and an [Optional] object are not device types (the analyzer reports them), and the managed copy of
    // the call that the generator still writes never throws: decimal with its suffix, the constant of [DateTimeConstant],
    // and Missing.Value for the object
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generator_OmittedDefaultsOfTypesThatHaveNoLiteral_AreWrittenWithoutAFailure()
    {
        var (result, output, diagnostics) = Run("ExtensionBlockCallArguments", "Cpu");
        var kernel = GetSource(result, "ExtensionBlockArgumentsCase__Kern.g.cs");

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CURI0048");
        Assert.Contains("Money(m: (decimal)(79228162514264337593543950335m))", kernel, StringComparison.Ordinal);
        Assert.Contains("Cents(m: (decimal)(1.50m))", kernel, StringComparison.Ordinal);
        Assert.Contains("Stamp(d: (global::System.DateTime)(new global::System.DateTime(5L)))", kernel,
            StringComparison.Ordinal);
        Assert.Contains("Missing(o: global::System.Reflection.Missing.Value)", kernel, StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // C# passes an argument of an in parameter by reference only where it is a variable; a field of a returned value is a
    // copy, and in on it is an error
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_InArgumentThatIsNotAVariable_IsPassedByValue()
    {
        var (result, output, _) = Run("ExtensionBlockInVariables", "Cpu");
        var kernel = GetSource(result, "ExtensionBlockInCase__Kern.g.cs");
        var written = BuildBlockCalls("ExtensionBlockInVariables");

        // The call as the writer gives it
        Assert.Contains("Ext.Pick(in data[i])", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Pick(in p.X)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Pick(in h.Inner.X)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Pick(GetPoint().X)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Pick(h.Prop.X)", written, StringComparison.Ordinal);
        // Pick reads its in parameter, which the managed path reports to the race entries: its managed version has a name
        // of its own, so the managed copy calls it with the arguments as they are, by reference where they are variables
        Assert.DoesNotContain("int.Pick(", kernel, StringComparison.Ordinal);
        const string Managed = "Ext.__curius_managed_ExtensionBlockInCase__Ext__Pick(";
        Assert.Contains(Managed + "data[i])", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "p.X)", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "global::ExtensionBlockInCase.Kern.GetPoint().X)", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "h.Prop.X)", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "h.Inner.X)", kernel, StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // out var x and out _ declare a type, and the class around the block may have an overload with another out type: the
    // written call declares the type of the block's parameter, or the call is ambiguous (CS0121) and the check, which
    // skipped every call that declares a variable, did not see it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Generator_OutVariablesNextToAClassOverloadOfAnotherType_AreDeclaredWithTheBlocksType()
    {
        var compilation = CreateCompilation("ExtensionBlockOutVariables");
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");
        var (result, output, _) = RunCompilation(compilation, "Cpu");
        var kernel = GetSource(result, "ExtensionBlockOutCase__Kern.g.cs");

        var written = BuildBlockCalls("ExtensionBlockOutVariables");

        Assert.Empty(run.Analyzer.Where(static d => d.Id == "CURI0003"));
        // The call as the writer gives it: the declared type of the block's parameter
        Assert.Contains("Ext.Split(out long x)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Split(out long _)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Split(out long y)", written, StringComparison.Ordinal);
        // A variable that another argument declares keeps its own form; the one of the block's call is typed
        Assert.Contains("Helper(out var h), out long z)", written, StringComparison.Ordinal);
        Assert.Contains("Helper(out var g), out long _)", written, StringComparison.Ordinal);
        Assert.Contains("Helper(out var k) + k, out long m)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.Chain(out long c, (long)(9))", written, StringComparison.Ordinal);
        // Every member writes its out parameter, which the managed path reports to the race entries: the managed copy calls
        // the managed version, whose name is its own (one per overload), so the declaration binds it as it is
        const string Managed = "Ext.__curius_managed_ExtensionBlockOutCase__Ext__";
        Assert.Contains(Managed + "Split_o0(out var x) + x", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "Split_o0(out _)", kernel, StringComparison.Ordinal);
        Assert.Contains(Managed + "Chain_o0(out var c, 9) + c", kernel, StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // The rewriter adds the value of a caller-info parameter that a call omits, by name, after the call is written; the
    // check binds the call with them, or it binds the class's overload that has no such parameter and reports a call
    // that C# binds to the block's member
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Generator_CallerInfoParameterNextToAClassOverload_IsBoundWithItsValue()
    {
        var compilation = CreateCompilation("ExtensionBlockCallerInfo");
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");
        var (result, output, _) = RunCompilation(compilation, "Cpu");
        var kernel = GetSource(result, "ExtensionBlockCallerInfoCase__Kern.g.cs");

        Assert.Empty(run.Analyzer.Where(static d => d.Id == "CURI0003"));
        Assert.Contains("Ext.Line(1, line: 29)", kernel, StringComparison.Ordinal);
        Assert.Contains("Ext.Line(2, 99)", kernel, StringComparison.Ordinal);
        Assert.Contains("Ext.Both(1, y: (int)(4), line: 31)", kernel, StringComparison.Ordinal);
        Assert.Contains("Ext.Both(1, 2, line: 32)", kernel, StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // An argument without a type of its own (new(), default, a conditional of them) is cast to the parameter, so the
    // written call binds the member that C# bound. Where the class has an overload that the bare argument also fits, no
    // written form can bind the block's member and the call is reported, and only that call
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyzers_ArgumentWithoutATypeNextToAClassOverload_ReportsCURI0003OnlyForTheCallsThatFitBoth()
    {
        var compilation = CreateCompilation("ExtensionBlockTypelessArguments");
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");
        var (_, output, _) = RunCompilation(compilation, "Cpu");

        var lines = run.Analyzer
            .Where(static d => d.Id == "CURI0003")
            .Select(static d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
            .Order()
            .ToArray();
        Assert.Equal([36, 37], lines);
        // Every error of the managed copy is one of the calls that the analyzer reported
        Assert.Equal(2, output.GetDiagnostics().Count(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // Nullable, enum (also a flags value with no member, a long base) and native integer defaults are exact constants too
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_OmittedNullableEnumAndNativeIntegerDefaults_AreWrittenAsExactConstants()
    {
        var (result, output, _) = Run("ExtensionBlockCallArguments", "Cpu");
        var kernel = GetSource(result, "ExtensionBlockArgumentsCase__Kern.g.cs");

        Assert.Contains("Defaults(n: (int? )(5), d: (double? )(double.NaN)", kernel, StringComparison.Ordinal);
        Assert.Contains("f: (global::ExtensionBlockArgumentsCase.Bits)((global::ExtensionBlockArgumentsCase.Bits)3)",
            kernel, StringComparison.Ordinal);
        Assert.Contains("b: (global::ExtensionBlockArgumentsCase.Big)((global::ExtensionBlockArgumentsCase.Big)1099511627776L)",
            kernel, StringComparison.Ordinal);
        Assert.Contains("ni: (global::System.IntPtr)((nint)5L)", kernel, StringComparison.Ordinal);
        Assert.Contains("lm: (long)(-9223372036854775808L))", kernel, StringComparison.Ordinal);
        foreach (var name in new[] { "n", "d", "s", "b", "f", "e", "ni", "nu", "g", "lm" })
        {
            Assert.DoesNotContain(" " + name + ": default(", kernel, StringComparison.Ordinal);
        }

        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // C# passes a wrapper object for these parameters: no constant of the written call is the same value, so the call is
    // reported instead of being written with another one
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_DefaultThatIsAWrapperObject_ReportsCURI0003OnTheCall()
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockCallArguments"), "Cpu");

        var lines = run.Analyzer
            .Where(static d => d.Id == "CURI0003" &&
                               d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
                                   .Contains("extension block member", StringComparison.Ordinal))
            .Select(static d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
            .ToArray();
        Assert.Equal([84, 84], lines);
    }

    // A variable is passed by reference to an in parameter wherever C# classifies it as one: this of a struct and a field of
    // it (the analyzer reports no call, and the value test runs them), an element of an inline array, a pointer
    // indirection and element, a fixed-size buffer element, and a local that the managed state machine keeps in its context
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Generator_VariablesPassedToAnInParameter_AreWrittenWithIn()
    {
        var compilation = CreateCompilation("ExtensionBlockInForms");
        var (result, output, _) = RunCompilation(compilation, "Cpu");
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");
        var sources = GetAllSources(result);

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == "CURI0003" &&
            d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
                .Contains("extension block member", StringComparison.Ordinal));
        // The call as the writer gives it
        var written = BuildBlockCalls("ExtensionBlockInForms");
        Assert.Contains("Ext.PickI(in f[1])", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickI(in *p)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickI(in p[0])", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickI(in fx.B[1])", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickI(in v)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickI(in p.X)", written, StringComparison.Ordinal);
        Assert.Contains("Ext.PickH(in this)", written, StringComparison.Ordinal);
        // PickI and PickH read their in parameter, which the managed path reports to the race entries: the managed copy
        // calls their managed versions, which have names of their own, with the arguments as they are (the local that the
        // state machine keeps is a field of its context)
        const string Managed = "Ext.__curius_managed_ExtensionBlockInFormsCase__Ext__";
        Assert.Contains(Managed + "PickI_o0(f[1])", sources, StringComparison.Ordinal);
        Assert.Contains(Managed + "PickI_o0(*p)", sources, StringComparison.Ordinal);
        Assert.Contains(Managed + "PickI_o0(p[0])", sources, StringComparison.Ordinal);
        Assert.Contains(Managed + "PickI_o0(fx.B[1])", sources, StringComparison.Ordinal);
        Assert.Contains(Managed + "PickI_o0(__curius_ctx.v)", sources, StringComparison.Ordinal);
        Assert.Contains(Managed + "PickH_o0(this)", sources, StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // A method group of a block member is written through its class, cast to the delegate type
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_MethodGroupOfExtensionBlockMember_IsWrittenThroughItsClassAndCastToTheDelegate()
    {
        var (result, output, _) = Run("ExtensionBlockMethodGroup", "Cpu");

        Assert.Null(result.Exception);
        Assert.Contains("(global::System.Func<int, int>)global::ExtensionBlockGroupCase.Ext.Twice",
            GetSource(result, "ExtensionBlockGroupCase__Kern.g.cs"), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // No caller changes the number of arguments, and a call written with another number would give them to other
    // parameters: it is an internal error (CURI0048), not a silently different call
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void BuildCall_ArgumentsOfAnotherNumberThanTheCalls_ThrowsAnInternalError()
    {
        var compilation = CreateCompilation("ExtensionBlockDeviceFunctions");
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var call = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .First(node => ExtensionBlockCalls.IsBlockCall(node, model, out _));
        if (!ExtensionBlockCalls.IsBlockCall(call, model, out var method))
        {
            throw new InvalidOperationException("The call was found as a block call.");
        }

        var name = ((MemberAccessExpressionSyntax)call.Expression).Name;

        var exception = Assert.Throws<InvalidOperationException>(() => ExtensionBlockCalls.BuildCall(
            call, method, default, name, model));

        Assert.Contains("to 0 arguments", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetTypePath_ExtensionBlock_IsThePathOfTheClassAroundIt()
    {
        var block = GetBlockMember("ExtensionBlockDeviceFunctions", "Twice").ContainingType;

        var path = GlobalCppNames.GetTypePath(block);

        Assert.Equal(GlobalCppNames.GetTypePath(block.ContainingType), path);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void InternalError_MemberOfExtensionBlock_KeepsTheExceptionAndNamesTheClassAroundTheBlock()
    {
        var method = GetBlockMember("ExtensionBlockDeviceFunctions", "Twice");
        var compilation = CreateCompilation("ExtensionBlockDeviceFunctions");
        var failure = new InvalidOperationException("the body failed");

        var result = DeviceMethodResults.InternalError(method, compilation, failure);

        Assert.Equal(failure.ToString(), result.InternalError);
        Assert.Equal("Ext", result.Class.Name);
        Assert.Equal("ExtensionBlockCase", result.Class.Namespace);
    }

    // The handler of a failed transpilation must not fail itself: an exception there ends the whole generator run
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void InternalError_MethodWithoutAContainingType_StillReportsTheFirstFailure()
    {
        var compilation = CreateCompilation("ExtensionBlockFunctionPointer");
        var pointers = compilation.GetTypeByMetadataName("ExtensionBlockPointerCase.FunctionPointers") ??
                       throw new InvalidOperationException("The test case has no class FunctionPointers.");
        var pointer = Assert.IsAssignableFrom<IFunctionPointerTypeSymbol>(
            pointers.GetMembers("Pointer").OfType<IFieldSymbol>().Single().Type);
        Assert.Null(pointer.Signature.ContainingType);
        var failure = new InvalidOperationException("the body failed");

        var result = DeviceMethodResults.InternalError(pointer.Signature, compilation, failure);

        Assert.StartsWith(failure.ToString(), result.InternalError, StringComparison.Ordinal);
        Assert.Contains("could not be named either", result.InternalError, StringComparison.Ordinal);
    }
}
