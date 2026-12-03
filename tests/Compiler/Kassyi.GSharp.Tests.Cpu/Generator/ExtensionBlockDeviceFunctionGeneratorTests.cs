using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// A <c>[GpuDeviceFunction]</c> in a C# 14 <c>extension(...)</c> block: C# compiles a member of the block to a static
/// method of the class around it, and the generator names, declares and calls it as that method. Instance members have no
/// receiver parameter in the device forms and are reported (GSH0066). Neither shape stops the generator, so the other
/// kernels of the project keep their code.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ExtensionBlockDeviceFunctionGeneratorTests
{
    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    private static CSharpCompilation CreateCompilation(string testCase) =>
        RoslynTestUtility.CreateCompilationAt(("ext.cs", RoslynTestUtility.ReadTestCase("Generators/" + testCase + ".cs")))
            .WithAssemblyName("ExtensionBlockTest");

    private static (GeneratorRunResult Result, Compilation Output, ImmutableArray<Diagnostic> Diagnostics) Run(
        string testCase, string dialect)
    {
        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: s_parseOptions,
                optionsProvider: new TestAnalyzerConfigOptionsProvider(dialect))
            .RunGeneratorsAndUpdateCompilation(CreateCompilation(testCase), out var output, out var diagnostics);
        return (driver.GetRunResult().Results.Single(), output, diagnostics);
    }

    private static string GetSource(GeneratorRunResult result, string hintNameSuffix)
    {
        var matches = result.GeneratedSources
            .Where(s => s.HintName.EndsWith(hintNameSuffix, StringComparison.Ordinal))
            .ToList();
        Assert.True(matches.Count == 1,
            hintNameSuffix + " in " + string.Join(", ", result.GeneratedSources.Select(static s => s.HintName)));
        return matches[0].SourceText.ToString();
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
    [InlineData("Cpu", "GSharpSharedCpuDeviceCode.g.cs")]
    [InlineData("Cuda", "GSharpSharedCudaDeviceCode.g.cs")]
    public void Generator_OverloadsOfBlocksAndClass_GetDistinctDeviceFunctions(string dialect, string deviceHint)
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", dialect);
        var device = GetSource(result, deviceHint);
        var kernel = GetSource(result, "ExtensionBlockCase__Kern.g.cs");

        string[] names =
        [
            "__gsharp_fn_ExtensionBlockCase__Ext__Twice_o0",
            "__gsharp_fn_ExtensionBlockCase__Ext__Twice_o1",
            "__gsharp_fn_ExtensionBlockCase__Ext__Twice_o2",
            "__gsharp_fn_ExtensionBlockCase__Ext__Twice_o3",
        ];
        foreach (var name in names)
        {
            Assert.Contains(name + "(", device, StringComparison.Ordinal);
            Assert.Contains(name + "(", kernel, StringComparison.Ordinal);
        }
    }

    // The managed copy of the kernel (the CPU dialect) keeps the call that the user wrote
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generator_CallOfExtensionBlockMember_StaysTheUsersCallInTheManagedCopy()
    {
        var (result, _, _) = Run("ExtensionBlockDeviceFunctions", "Cpu");

        var kernel = GetSource(result, "ExtensionBlockCase__Kern.g.cs");

        Assert.Contains("int.Twice(data[1])", kernel, StringComparison.Ordinal);
        Assert.Contains("long.Twice((short)data[1])", kernel, StringComparison.Ordinal);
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
        Assert.Contains("__gsharp_statemachine_ExtensionBlockSuspendingCase__Ext__SyncAdd", machines,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is not generated",
            GetSource(result, "ExtensionBlockSuspendingCase__Kern.g.cs"), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // An instance member, an instance accessor and a member of a generic block: GSH0066 names the class around the block
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyzers_InstanceMembersOfExtensionBlocks_ReportGSH0066WithTheClassAroundTheBlock(string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockUnsupportedMembers"),
            dialect);

        var reported = run.Analyzer
            .Where(static d => d.Id == "GSH0066")
            .Select(static d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(4, reported.Count);
        foreach (var name in new[] { "Count", "Doubled", "Prop", "Sum" })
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
    [InlineData("Cpu", "GSharpSharedCpuDeviceCode.g.cs")]
    [InlineData("Cuda", "GSharpSharedCudaDeviceCode.g.cs")]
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
            var name = "__gsharp_fn_ExtensionBlockCase__Ext__Twice_o" + ordinal;
            Assert.Contains(name + "(", kernel, StringComparison.Ordinal);
            Assert.Contains(name + "(", device, StringComparison.Ordinal);
        }

        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    // The managed copy of a kernel is written into a file without the user's using directives: C# finds a block member
    // through the namespace of its class, so the file imports it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_MemberOfExtensionBlockInAnotherNamespace_ImportsItsNamespaceInTheManagedCopy()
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
        Assert.Contains("using global::ExtensionBlockCase;",
            GetSource(result, "ExtensionBlockImportCase__ImportKernels.g.cs"), StringComparison.Ordinal);
        Assert.True(GetErrors(output).Length == 0, GetErrors(output));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzers_StaticAccessorOfExtensionBlock_ReportsGSH0065WithTheClassAroundTheBlock()
    {
        var run = await KernelDiagnostics.RunCompilationAsync(CreateCompilation("ExtensionBlockUnsupportedMembers"), "Cpu");

        var message = Assert.Single(run.Analyzer, static d => d.Id == "GSH0065")
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("'Ext.StaticProp'", message, StringComparison.Ordinal);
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
