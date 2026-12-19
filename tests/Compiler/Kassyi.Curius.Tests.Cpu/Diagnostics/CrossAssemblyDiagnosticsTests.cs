#nullable enable
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Transpiler;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Device code of another assembly that the native module cannot import is reported at its use (#433, #538): an
/// assembly that recorded nothing (CURI0088), a record of another Curius or one that the library's build could not
/// transpile (CURI0089), and two assemblies that give one C++ name (CURI0090). The libraries are built in memory.
/// </summary>
[Category(TestCategory.Compiler)]
public class CrossAssemblyDiagnosticsTests
{
    private const string Folder = "Diagnostics/CrossAssembly/";

    private static readonly string s_library = RoslynTestUtility.ReadTestCase(Folder + "Library.cs");
    private static readonly string s_consumer = RoslynTestUtility.ReadTestCase(Folder + "Consumer.cs");

    private static readonly string s_conversionLibrary =
        RoslynTestUtility.ReadTestCase(Folder + "ConversionLibrary.cs");
    private static readonly string s_conversionConsumer =
        RoslynTestUtility.ReadTestCase(Folder + "ConversionConsumer.cs");

    private static readonly string s_refStructLibrary =
        RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionLibrary.cs");

    private static readonly string s_truthLibrary =
        RoslynTestUtility.ReadTestCase(Folder + "TruthOperatorLibrary.cs");

    private static readonly Dictionary<string, string> s_noExport =
        new() { ["build_property.CuriusExportDeviceCode"] = "false" };

    // Line 11: LibMath.Twice(...), the name of the call; line 12: new Pair(...), the new keyword of the creation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_ForeignAssemblyReference_ReportsCuri0088AtEachUse(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library);

        var diagnostics = await RunAsync(dialect, s_consumer, library);

        Assert.Equal([(Analyzer, 11, 43, 11, 48), (Analyzer, 12, 24, 12, 27)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id && d.Message.Contains("'LibMath.Twice' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task LibraryWithRecords_ValidExportRecords_ReportsNothing(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null, s_library);

        var diagnostics = await RunAsync(dialect, s_consumer, library);

        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0088" or "CURI0089" or "CURI0090"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordOfAnotherPrelude_MismatchedPreludeHash_ReportsCuri0089(string dialect)
    {
        var library = BuildHandWritten(preludeHash: "0123456789abcdef", cudaFailed: false, cppFailed: false);

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        Assert.Equal([(Analyzer, 11, 43, 11, 48)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "written by another version of Curius"));
    }

    // The CUDA consumer meets the CUDA failure, the CPU consumer the C++ one; the other dialect's failure is not its own
    [Theory]
    [InlineData("Cpu", false, true, 1)]
    [InlineData("Cpu", true, false, 0)]
    [InlineData("Cuda", true, false, 1)]
    [InlineData("Cuda", false, true, 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordThatFailedInTheDialect_DialectCompilationFailure_ReportsCuri0089(
        string dialect,
        bool cudaFailed,
        bool cppFailed,
        int expected)
    {
        var library = BuildHandWritten(preludeHash: null, cudaFailed, cppFailed);

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "could not transpile it");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
    }

    // Two libraries declare XasmLib.LibMath.Twice: the consumer tells them apart with an extern alias, C++ cannot
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TwoLibrariesWithOnePath_ConflictingFilePaths_ReportsCuri0090(string dialect)
    {
        var first = DeviceLibraryBuilder.Build("LibA", null, s_library).WithAliases(["LibA"]);
        var second = DeviceLibraryBuilder.Build("LibB", null, s_library).WithAliases(["LibB"]);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "CollisionConsumer.cs"),
            first, second);

        Assert.Equal([(Analyzer, 11, 57, 11, 62)], diagnostics.Ranges(CuriusDiagnostics.DeviceExportNameCollision.Id));
        Assert.Contains(diagnostics, static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id &&
                                                 d.Message.Contains("'__curius_fn_XasmLib__LibMath__Twice'", StringComparison.Ordinal));
    }

    // Minor 3 (2nd review): a struct used as a type only (a local of the type, default) whose path two references
    // declare, each with a record
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeWithPathOfTwoLibraries_PathCollision_ReportsCuri0090(string dialect)
    {
        var first = DeviceLibraryBuilder.Build("LibA", null, s_library).WithAliases(["LibA"]);
        var second = DeviceLibraryBuilder.Build("LibB", null, s_library).WithAliases(["LibB"]);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "TypeUseConsumer.cs"), first,
            second);

        Assert.Equal([(Analyzer, 11, 13, 11, 31)], diagnostics.Ranges(CuriusDiagnostics.DeviceExportNameCollision.Id));
    }

    // AotContexts gives structs that share a name the name of their whole C# path, which is the same one here
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ParametersWithPathOfTwoLibraries_PathCollision_ReportsCuri0058(string dialect)
    {
        var first = DeviceLibraryBuilder.Build("LibA", null, s_library).WithAliases(["LibA"]);
        var second = DeviceLibraryBuilder.Build("LibB", null, s_library).WithAliases(["LibB"]);

        var diagnostics = await RunAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "ParameterPathConsumer.cs"), first, second);

        Assert.Equal([(Analyzer, 7, 33, 7, 53)], diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));
    }

    // Minor 4 (3rd review): a generic struct of two libraries, and a field of the consumer's own struct
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericTypeAndFieldWithPathOfTwoLibraries_PathCollision_ReportsCuri0090(string dialect)
    {
        var first = DeviceLibraryBuilder.Build("LibA", null, RoslynTestUtility.ReadTestCase(Folder + "BoxLibrary.cs"))
            .WithAliases(["LibA"]);
        var second = DeviceLibraryBuilder.Build("LibB", null, RoslynTestUtility.ReadTestCase(Folder + "BoxLibrary.cs"))
            .WithAliases(["LibB"]);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "TypeUseGenericConsumer.cs"),
            first, second);

        Assert.Equal([(Analyzer, 16, 13, 16, 35), (Analyzer, 17, 13, 17, 17)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceExportNameCollision.Id));
    }

    // Minor 7 (3rd review): the message names the exception of the library's generator, at the call
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordWithAnInternalError_ExportRecordFailure_ReportsCuri0089WithErrorMessage(
        string dialect,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenInternalError.cs"));

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id,
            "the generator failed with InvalidOperationException: boom");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
    }

    // Nit 5 (2nd review): a using of a struct whose record failed for the dialect is CURI0089, not CURI0003
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingOfStructThatFailedInTheDialect_FailedTypeUsage_ReportsCuri0089(string dialect, int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport,
            HandWrittenExportRecords.Read(Folder + "HandWrittenLease.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "LeaseConsumer.cs"), library);

        Assert.Equal(expected, diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id).Count);
        Assert.All(diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id),
            static range => Assert.Equal((Analyzer, 11, 13, 11, 18), range));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }

    // Nit 4 (3rd review): a device function of a consumer that exports its device code has a state machine on CUDA as
    // well, which calls the library's
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 1)]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingCallFromExportedDeviceFunction_CrossAssemblyInvocation_ReportsCuri0089(
        string dialect,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenSuspendingRecord.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "DeviceFunctionConsumer.cs"),
            library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "managed state machine");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 28, 11, 33), range));
    }

    // C3: a suspending function whose library holds no managed state machine cannot run on the managed fallback of the
    // CPU dialect; CUDA does not need one
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingFunctionWithoutManagedStateMachine_MissingStateMachine_ReportsCuri0089(
        string dialect,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenSuspendingRecord.cs"));

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "managed state machine");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
    }

    // M3: a target-typed new is a creation as well, reported at its new keyword
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TargetTypedNew_UnrecordedLibraryType_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "ImplicitNewConsumer.cs"), library);

        Assert.Equal([(Analyzer, 11, 25, 11, 28)], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    // M2: Twice is usable, the Helper it calls failed for C++: the C++ consumer meets it at the call of Twice
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task DependencyThatFailedInTheDialect_TransitiveUsage_ReportsCuri0089AtUse(string dialect, int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenChain.cs"));

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "could not transpile it");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
        Assert.Equal(expected, diagnostics.Count(static d =>
            d.Id == CuriusDiagnostics.DeviceExportUnusable.Id && d.Message.Contains("'LibMath.Helper'", StringComparison.Ordinal)));
    }

    // M2: IncTwice calls a function of a third assembly, which exports nothing (CURI0088 naming that function) or
    // exports it (nothing to report)
    [Theory]
    [InlineData("Cpu", false)]
    [InlineData("Cuda", false)]
    [InlineData("Cpu", true)]
    [InlineData("Cuda", true)]
    [Scenario(TestScenario.SadPath)]
    public async Task DependencyInThirdAssembly_UnexportedTypeReference_ReportsCuri0088(
        string dialect,
        bool innerExports)
    {
        var inner = DeviceLibraryBuilder.Build("XasmInner", innerExports ? null : s_noExport,
            RoslynTestUtility.ReadTestCase(Folder + "InnerLibrary.cs"));
        var middle = DeviceLibraryBuilder.BuildWithReferences("XasmMiddle", null, [inner],
            RoslynTestUtility.ReadTestCase(Folder + "MiddleLibrary.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "MiddleConsumer.cs"), middle,
            inner);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id);
        if (innerExports)
        {
            Assert.Empty(ranges);
        }
        else
        {
            Assert.Equal([(Analyzer, 10, 56, 10, 64)], ranges);
        }

        Assert.Equal(innerExports ? 0 : 1, diagnostics.Count(static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'LibInner.Inc' is declared in 'XasmInner'", StringComparison.Ordinal)));
        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0089" or "CURI0090"));
    }

    // M2: Quad's internal Helper has the path of a function of another library, which gives it the same C++ name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DependencyWithPathOfAnotherLibrary_TransitivePathCollision_ReportsCuri0090AtUse(string dialect)
    {
        var chain = DeviceLibraryBuilder.Build("LibA", null, RoslynTestUtility.ReadTestCase(Folder + "ChainLibrary.cs"))
            .WithAliases(["LibA"]);
        var helper = DeviceLibraryBuilder.Build("LibB", null, RoslynTestUtility.ReadTestCase(Folder + "HelperLibrary.cs"))
            .WithAliases(["LibB"]);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "ChainConsumer.cs"), chain,
            helper);

        Assert.Equal([(Analyzer, 11, 57, 11, 61)], diagnostics.Ranges(CuriusDiagnostics.DeviceExportNameCollision.Id));
        Assert.Contains(diagnostics, static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id &&
                                                 d.Message.Contains("'LibMath.Helper' of 'LibA' and the same path in 'LibB'", StringComparison.Ordinal));
    }

    // M2: the consumer declares the path of Quad's internal Helper itself, whose own device code takes the same name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DependencyWithPathOfTheConsumer_ConsumerPathCollision_ReportsCuri0090AtUse(string dialect)
    {
        var chain = DeviceLibraryBuilder.Build("LibA", null, RoslynTestUtility.ReadTestCase(Folder + "ChainLibrary.cs"))
            .WithAliases(["LibA"]);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "SamePathConsumer.cs"), chain);

        Assert.Equal([(Analyzer, 11, 57, 11, 61)], diagnostics.Ranges(CuriusDiagnostics.DeviceExportNameCollision.Id));
        Assert.Contains(diagnostics, static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id &&
                                                 d.Message.Contains("'LibMath.Helper' of 'LibA' and the same path in 'DeviceImportConsumer'", StringComparison.Ordinal));
    }

    // M4: the library records Box<int> only; Box<float>'s constructor has no record (CURI0088), Box<int>'s has.
    // m4: an iterator of the library is CURI0003, without CURI0088. m1: a device function of the consumer that calls the
    // library's grid-wide function is parallel-dependent (CURI0035)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericIteratorAndGridFunctions_CrossAssemblyUsage_ReportsDiagnosticsOnce(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null, RoslynTestUtility.ReadTestCase(Folder + "BoxLibrary.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "BoxConsumer.cs"), library);

        Assert.Equal([(Analyzer, 12, 25, 12, 28)], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id), static range => range.StartLine == 20);
        Assert.Equal([(Analyzer, 33, 17, 33, 37)],
            diagnostics.Ranges(CuriusDiagnostics.ParallelDependentCallFromSingleThreadContext.Id));
    }

    // The record of a function of another assembly carries one bit per parameter whose variance makes its barrier
    // diverge: the call with the thread index (line 11) is CURI0083, the one with a constant (line 12) is not
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ImportedDivergentParameter_CrossAssemblyDeviceFunction_ReportsCuri0083(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenDivergentRecord.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "DivergentCallConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 11, 23, 11, 51)],
            diagnostics.Ranges(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id));
    }

    // A record written before ReachesGeneratedMeaning existed has no such key; its ManagedVersion then meant that the
    // function reaches code whose C# meaning only the generated code gives, so it reads as that. A record that has the
    // key is read as written, also when the key says false beside ManagedVersion = true
    [Theory]
    [InlineData("", false)]
    [InlineData(", ManagedVersion = true", true)]
    [InlineData(", ManagedVersion = true, ReachesGeneratedMeaning = false", false)]
    [InlineData(", ReachesGeneratedMeaning = true", true)]
    [Scenario(TestScenario.Boundary)]
    public void ImportedRecord_WithoutReachesGeneratedMeaningKey_FallsBackToManagedVersion(string traits, bool expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenTraitRecord.cs")
                .Replace("TRAITS", traits, StringComparison.Ordinal));
        var compilation = DeviceLibraryBuilder.CreateConsumer(s_consumer, library);

        var assembly = Assert.IsAssignableFrom<IAssemblySymbol>(compilation.GetAssemblyOrModuleSymbol(library));

        var imported = Assert.Single(DeviceExportTable.ForAssembly(assembly).Records);
        Assert.Equal(expected, imported.Record.Traits.ReachesGeneratedMeaning);
    }

    // #1991: a suspending function of another assembly whose record sets ManagedStateMachine and PrivateManagedFrame is
    // run through its generated entries (Entry); without PrivateManagedFrame it is held by its frame type (Direct);
    // without ManagedStateMachine it has no managed frame (Unavailable)
    [Theory]
    [InlineData(", ManagedStateMachine = true, PrivateManagedFrame = true", "Entry")]
    [InlineData(", ManagedStateMachine = true", "Direct")]
    [InlineData(", PrivateManagedFrame = true", "Unavailable")]
    [InlineData("", "Unavailable")]
    [Scenario(TestScenario.Boundary)]
    public void ImportedSuspendingFunction_RecordedTraits_ChoosesTheCallForm(string traits, string expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenPrivateFrameRecord.cs")
                .Replace("TRAITS", traits, StringComparison.Ordinal));
        var compilation = DeviceLibraryBuilder.CreateConsumer(ConsumerOfTwiceOnly(), library);
        var callee = Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName("XasmLib.LibMath"))
            .GetMembers("Twice")
            .OfType<IMethodSymbol>()
            .Single();
        var within = Assert.IsAssignableFrom<INamedTypeSymbol>(
            compilation.GetTypeByMetadataName("CrossAssemblyConsumer.ConsumerKernels"));

        var form = ManagedStateMachineAvailability.GetCallForm(callee, within, compilation);

        Assert.Equal(expected, form.ToString());
    }

    // A record written by the #1884 format (formatVersion: 3, before PrivateManagedFrame) differs from the current
    // format version and reports CURI0089 ("written by another version of Curius"); a current record with
    // ManagedStateMachine = true, PrivateManagedFrame = true reports nothing on either dialect (#1991)
    [Theory]
    [InlineData("Cpu", 3, "", 1)]
    [InlineData("Cuda", 3, "", 1)]
    [InlineData("Cpu", 4, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cuda", 4, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cpu", 5, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cuda", 5, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cpu", 6, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cuda", 6, ", ManagedStateMachine = true, PrivateManagedFrame = true", 1)]
    [InlineData("Cpu", 7, ", ManagedStateMachine = true, PrivateManagedFrame = true", 0)]
    [InlineData("Cuda", 7, ", ManagedStateMachine = true, PrivateManagedFrame = true", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task ImportedSuspendingFunction_RecordOfThePreviousFormat_ReportsCuri0089(
        string dialect,
        int formatVersion,
        string traits,
        int expected)
    {
        // formatVersion: 3 is the record written by the #1884 version; keep it at 3 across future format bumps so that
        // it continues to check that the previous format is rejected as another version (CURI0089)
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenPrivateFrameRecord.cs", formatVersion: formatVersion)
                .Replace("TRAITS", traits, StringComparison.Ordinal));

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id,
            expected > 0 ? "written by another version of Curius" : null);
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
    }

    // A stack-only library function reports CURI0089 at a call that runs a state machine (the C++ dialect) unless both
    // CPU barrier models are Stack; a CUDA kernel calls its CUDA text
    [Theory]
    [InlineData("Cpu", null, null, 1)]
    [InlineData("Cuda", null, null, 0)]
    [InlineData("Cpu", "Stack", null, 1)]
    [InlineData("Cpu", null, "Stack", 1)]
    [InlineData("Cpu", "Stack", "Stack", 0)]
    [InlineData("Cuda", "Stack", "Stack", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task StackOnlyImportedFunction_ConsumerBarrierModels_ReportsCuri0089UnlessBothAreStack(
        string dialect,
        string? nativeModel,
        string? managedModel,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenStackOnlyRecord.cs"));
        var options = new Dictionary<string, string>();
        if (nativeModel is not null)
        {
            options["build_property.CuriusNativeBarrierModel"] = nativeModel;
        }

        if (managedModel is not null)
        {
            options["build_property.CuriusManagedBarrierModel"] = managedModel;
        }

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(),
            options.Count > 0 ? options : null, library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id,
            "'LibMath.Twice' of 'XasmLib' runs only on the stack models; build the consumer with " +
            "CuriusNativeBarrierModel=Stack and CuriusManagedBarrierModel=Stack");
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 11, 43, 11, 48), range));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "managed state machine"));
    }

    // The finder of the forms that only the state machine cannot keep finds the use of a stack-only library function
    // where the analyzer reports it, and also when both CPU barrier models are Stack, where nothing is reported: the
    // form exists whatever the models, only the report depends on them. A CUDA kernel calls its CUDA text, so it has
    // none
    [Theory]
    [InlineData("Cpu", null, 1)]
    [InlineData("Cpu", "Stack", 1)]
    [InlineData("Cuda", null, 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task FindInSource_StackOnlyImportedFunction_FindsTheUseWhereTheAnalyzerReportsIt(
        string dialect,
        string? models,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenStackOnlyRecord.cs"));
        var compilation = DeviceLibraryBuilder.CreateConsumer(ConsumerOfTwiceOnly(), library);
        var isCuda = dialect == "Cuda";
        var tree = compilation.SyntaxTrees.Single(static tree =>
            tree.FilePath.EndsWith("consumer.cs", StringComparison.Ordinal));
        var model = compilation.GetSemanticModel(tree);
        var context = new StateMachineOnlySourceContext(BuildsCpuPaths: !isCuda, IsCuda: isCuda,
            NeedsManagedStateMachines: !isCuda);

        var findings = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .SelectMany(method => StateMachineOnlyFormFinder.FindInSource(method, model, context))
            .Where(static finding => finding.Form == StateMachineOnlyForm.StackOnlyImport)
            .ToArray();

        Assert.Equal(expected, findings.Length);
        Assert.All(findings, static finding =>
        {
            var span = finding.Location.GetLineSpan().Span;
            Assert.Equal((11, 43, 11, 48),
                (span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1));
            Assert.Equal("LibMath.Twice", finding.Name);
            Assert.Equal("XasmLib", finding.Detail);
        });

        // With both models on the stacks the same consumer is reported by nothing
        var options = models is null
            ? null
            : new Dictionary<string, string>
            {
                ["build_property.CuriusNativeBarrierModel"] = models,
                ["build_property.CuriusManagedBarrierModel"] = models
            };
        var diagnostics = await RunAsync(dialect, compilation, options);
        Assert.Equal(models is null ? expected : 0,
            diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "runs only on the stack models").Count);
    }

    // The consumer without the struct use (the hand-written library records only Twice)
    private static string ConsumerOfTwiceOnly() =>
        s_consumer
            .Replace("var pair = new Pair(data[0]);", "var pair = data[0];          ", StringComparison.Ordinal)
            .Replace("data[1] = pair.A;", "data[1] = pair;  ", StringComparison.Ordinal);

    private static MetadataReference BuildHandWritten(string? preludeHash, bool cudaFailed, bool cppFailed) =>
        DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenRecord.cs", preludeHash: preludeHash)
                .Replace("CUDA_FAILED", cudaFailed ? "true" : "false", StringComparison.Ordinal)
                .Replace("CPP_FAILED", cppFailed ? "true" : "false", StringComparison.Ordinal));

    // #609: Counter() of a library has a body. Without a record the consumer cannot run it, so a written new Counter()
    // is CURI0088 at its new keyword and new T() with T = Counter, which the analyzer cannot see, is CURI0003 at the
    // creation (the written one is CURI0003 as well, as new Pair(1) is); with a record both call the imported constructor
    [Theory]
    [InlineData("Cpu", false)]
    [InlineData("Cuda", false)]
    [InlineData("Cpu", true)]
    [InlineData("Cuda", true)]
    [Scenario(TestScenario.SadPath)]
    public async Task ParameterlessConstructorOfLibrary_UnrecordedConstructor_ReportsCuri0088(
        string dialect,
        bool exports)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", exports ? null : s_noExport,
            RoslynTestUtility.ReadTestCase(Folder + "ParameterlessLibrary.cs"));

        var (direct, directSource) = await RunWithGeneratedSourceAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "ParameterlessDirectConsumer.cs"), library);
        var (generic, genericSource) = await RunWithGeneratedSourceAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "ParameterlessConsumer.cs"), library);

        if (exports)
        {
            Assert.Empty(direct.Concat(generic).Where(static d => d.Id.StartsWith("CURI", StringComparison.Ordinal)));

            // Both creations call the library's constructor, which sets Value = 1, instead of Counter{}
            Assert.Contains("__curius_id_1_counter = __curius_ctor_XasmLib__Counter();", directSource,
                StringComparison.Ordinal);
            Assert.Contains("__curius_self.__curius_mb_Value = __curius_ctor_XasmLib__Counter();", genericSource,
                StringComparison.Ordinal);
            return;
        }

        // Line 11: var counter = new Counter(); line 9: public T Value = new T();
        Assert.Equal([(Analyzer, 11, 27, 11, 30)], direct.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Equal([(Analyzer, 11, 27, 11, 40)],
            direct.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "constructor 'XasmLib.Counter()' without a device equivalent"));
        Assert.Equal([(Analyzer, 9, 26, 9, 33)],
            generic.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "constructor 'XasmLib.Counter()' without a device equivalent"));
    }

    // #1278: explicit and implicit conversion operators, generic struct casts, and nullable lifted casts
    // of an imported struct without exported device records report CURI0088 at the conversion expression.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_ConversionOperator_ReportsCuri0088AtEachConversion(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_conversionLibrary);

        var diagnostics = await RunAsync(dialect, s_conversionConsumer, library);

        Assert.Equal([
            (Analyzer, 11, 22, 11, 49),
            (Analyzer, 12, 35, 12, 45),
            (Analyzer, 14, 24, 14, 34),
            (Analyzer, 15, 29, 15, 39),
            (Analyzer, 16, 24, 16, 25),
            (Analyzer, 19, 23, 19, 43),
            (Analyzer, 23, 22, 23, 45)
        ], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Meters.op_Explicit' is declared in 'XasmLib'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Meters.op_Implicit' is declared in 'XasmLib'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Box.op_Explicit' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task LibraryWithRecords_ConversionOperator_ReportsNothing(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null, s_conversionLibrary);

        var diagnostics = await RunAsync(dialect, s_conversionConsumer, library);

        Assert.Empty(diagnostics.Where(static d =>
            d.Id is "CURI0088" or "CURI0089" or "CURI0090" &&
            d.Message.Contains("Meters", StringComparison.Ordinal)));
    }

    // #1984: C# converts each item of a spread element with the implicit operator Meters(int) before the Add of the
    // consumer's struct, which writes the call of the operator; line 13: the element (reported by the method's walk first), line 12: the spread element
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_SpreadItemConversion_ReportsCuri0088AtTheElement(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_conversionLibrary);

        var diagnostics = await RunAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "SpreadConversionConsumer.cs"), library);

        Assert.Equal([(Analyzer, 13, 34, 13, 44), (Analyzer, 12, 33, 12, 42)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task LibraryWithRecords_SpreadItemConversion_ReportsNothing(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null, s_conversionLibrary);

        var diagnostics = await RunAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "SpreadConversionConsumer.cs"), library);

        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0088" or "CURI0089" or "CURI0090"));
    }

    // #1278: a struct whose record failed for C++ (hand-written, CUDA text present): the CPU consumer reports CURI0089
    // at each conversion expression (line 11: intData[0], line 12: a), the CUDA consumer reports nothing
    [Theory]
    [InlineData("Cpu", 2)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithUnusableRecord_ConversionOperator_ReportsCuri0089AtEachConversion(
        string dialect,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport,
            HandWrittenExportRecords.Read(Folder + "HandWrittenConversionRecord.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "ConversionUnusableConsumer.cs"),
            library);

        var ranges = diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "could not transpile it");
        Assert.Equal(expected == 0 ? [] : [(Analyzer, 11, 24, 11, 34), (Analyzer, 12, 24, 12, 25)], ranges);
        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0088" or "CURI0090"));
    }

    // A conversion of a ref struct of another assembly is defined from the record of that assembly only; without one
    // the use fails instead of the first field being assigned (line 11: data[0], line 12: (int)s)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_RefStructConversionInAKernel_ReportsCuri0088AtEachConversion(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_refStructLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionKernelConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 11, 24, 11, 31), (Analyzer, 12, 23, 12, 29)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Scaled.op_Implicit' is declared in 'XasmLib'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Scaled.op_Explicit' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    // The getter of the consumer's own struct is no part of the kernel that the analyzer's rule walks: the transpiler
    // fails at the conversions (line 14: V; line 24: the cast)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_RefStructConversionInAGetter_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_refStructLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionMemberConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 14, 28, 14, 29), (Analyzer, 24, 24, 24, 30)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Scaled.op_Implicit' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    // An operator macro passes its ref struct operands to parameters of another type through the C++ conversion members
    // of the struct, which no C# conversion names (line 14: a and b of a + b; line 17: a and b of the inner a + b, then
    // the inner a + b itself, whose result converts the same way, and d)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_RefStructConversionThroughAMacroArgument_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_refStructLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionMacroConsumer.cs"),
            library);

        // mutant: AppendOperand checks no conversion of a nested operand (17, 17, 17, 22)
        Assert.Equal(
            [
                (Analyzer, 14, 17, 14, 18), (Analyzer, 14, 21, 14, 22), (Analyzer, 17, 17, 17, 18),
                (Analyzer, 17, 21, 17, 22), (Analyzer, 17, 17, 17, 22), (Analyzer, 17, 25, 17, 26),
            ],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Scaled.op_Implicit' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    // An operator macro among the operands passes its result, a ref struct, to a parameter of another type through the
    // same C++ conversion member (line 14: (a + b) of (a + b) + b, besides a and b of the inner a + b and the last b)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_RefStructConversionThroughANestedMacro_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_refStructLibrary);

        var diagnostics = await RunAsync(dialect,
            RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionNestedMacroConsumer.cs"), library);

        Assert.Equal(
            [(Analyzer, 14, 17, 14, 24), (Analyzer, 14, 18, 14, 19), (Analyzer, 14, 22, 14, 23), (Analyzer, 14, 27, 14, 28)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id).Order());
    }

    // The record of the ref struct failed for one dialect only: the consumer of the other dialect uses its conversions,
    // in a getter, through an operator macro's argument and in a standalone iterator as well as in a kernel, and the
    // consumer of that dialect reports each one
    [Theory]
    [InlineData("Cpu", "CppFailed", "RefStructConversionKernelConsumer.cs", 2)]
    [InlineData("Cpu", "CppFailed", "RefStructConversionMemberConsumer.cs", 2)]
    [InlineData("Cpu", "CppFailed", "RefStructConversionMacroConsumer.cs", 6)]
    [InlineData("Cpu", "CudaFailed", "RefStructConversionKernelConsumer.cs", 0)]
    [InlineData("Cpu", "CudaFailed", "RefStructConversionMemberConsumer.cs", 0)]
    [InlineData("Cpu", "CudaFailed", "RefStructConversionMacroConsumer.cs", 0)]
    [InlineData("Cuda", "CudaFailed", "RefStructConversionKernelConsumer.cs", 2)]
    [InlineData("Cuda", "CudaFailed", "RefStructConversionMemberConsumer.cs", 2)]
    [InlineData("Cuda", "CudaFailed", "RefStructConversionMacroConsumer.cs", 6)]
    [InlineData("Cuda", "CppFailed", "RefStructConversionKernelConsumer.cs", 0)]
    [InlineData("Cuda", "CppFailed", "RefStructConversionMemberConsumer.cs", 0)]
    [InlineData("Cuda", "CppFailed", "RefStructConversionMacroConsumer.cs", 0)]
    [InlineData("Cpu", "CppFailed", "RefStructConversionIteratorConsumer.cs", 2)]
    [InlineData("Cpu", "CudaFailed", "RefStructConversionIteratorConsumer.cs", 0)]
    [InlineData("Cuda", "CudaFailed", "RefStructConversionIteratorConsumer.cs", 2)]
    [InlineData("Cuda", "CppFailed", "RefStructConversionIteratorConsumer.cs", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordThatFailedInOneDialect_RefStructConversion_ReportsCuri0089InThatDialectOnly(
        string dialect,
        string failedProperty,
        string consumer,
        int expected)
    {
        var library = DeviceLibraryBuilder.BuildWithFailedRecord("XasmLib", "T:XasmLib.Scaled", failedProperty,
            s_refStructLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + consumer), library);

        Assert.Equal(expected,
            diagnostics.Ranges(CuriusDiagnostics.DeviceExportUnusable.Id, "could not transpile it").Count);
        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0088" or "CURI0090"));
    }

    // A library built without Curius references no Kassyi.Curius.Core; when nothing else that the consumer references
    // declares a conversion, the getter's conversion still fails (line 14: V) instead of assigning the int to the struct
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutCoreReference_RefStructConversionInAGetter_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("PlainLib", s_noExport,
            RoslynTestUtility.ReadTestCase(Folder + "PlainRefLibrary.cs"));
        var consumer = DeviceLibraryBuilder.CreateMinimalConsumer(
            RoslynTestUtility.ReadTestCase(Folder + "PlainRefMemberConsumer.cs"), library);

        var assembly = Assert.IsAssignableFrom<IAssemblySymbol>(consumer.GetAssemblyOrModuleSymbol(library));
        Assert.DoesNotContain(assembly.Modules.Single().ReferencedAssemblies,
            static identity => identity.Name == "Kassyi.Curius.Core");
        Assert.Null(consumer.GetTypeByMetadataName("Kassyi.Curius.Stdlib.GpuMath.GpuBigIntRef"));

        var diagnostics = await RunAsync(dialect, consumer);

        Assert.Equal([(Analyzer, 14, 30, 14, 31)], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'PlainRef.op_Implicit' is declared in 'PlainLib'", StringComparison.Ordinal));
    }

    // Two ref structs whose conversions create each other: the records carry the definitions of the whole cycle, so the
    // consumer reports nothing (the values are checked by the struct cycle case of CrossAssemblyDifferentialTests)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task RefStructsConvertingToEachOther_CycleOfBodies_ReportsNothing(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null,
            RoslynTestUtility.ReadTestCase(Folder + "RefStructCycleLibrary.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "RefStructCycleConsumer.cs"),
            library);

        Assert.Empty(diagnostics.Where(static d => d.Id.StartsWith("CURI", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("Cpu", "RefStructConversionKernelConsumer.cs")]
    [InlineData("Cuda", "RefStructConversionKernelConsumer.cs")]
    [InlineData("Cpu", "RefStructConversionMemberConsumer.cs")]
    [InlineData("Cuda", "RefStructConversionMemberConsumer.cs")]
    [InlineData("Cpu", "RefStructConversionMacroConsumer.cs")]
    [InlineData("Cuda", "RefStructConversionMacroConsumer.cs")]
    [InlineData("Cpu", "RefStructConversionNestedMacroConsumer.cs")]
    [InlineData("Cuda", "RefStructConversionNestedMacroConsumer.cs")]
    [InlineData("Cpu", "RefStructConversionIteratorConsumer.cs")]
    [InlineData("Cuda", "RefStructConversionIteratorConsumer.cs")]
    [Scenario(TestScenario.HappyPath)]
    public async Task LibraryWithRecords_RefStructConversion_ReportsNothing(string dialect, string consumer)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null, s_refStructLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + consumer), library);

        Assert.Empty(diagnostics.Where(static d => d.Id is "CURI0088" or "CURI0089" or "CURI0090"));
    }

    // The operator true that C# calls in a condition has no syntax of its own; a struct of another assembly without a
    // record for it fails at the condition (line 12: the if, line 17: the conditional operator)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_TruthOperatorInACondition_ReportsCuri0088AtEachCondition(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_truthLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "TruthOperatorKernelConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 12, 17, 12, 18), (Analyzer, 17, 23, 17, 24)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
        Assert.Contains(diagnostics, static d =>
            d.Id == CuriusDiagnostics.DeviceFunctionNotExported.Id &&
            d.Message.Contains("'Truthy.op_True' is declared in 'XasmLib'", StringComparison.Ordinal));
    }

    // The getter of the consumer's own struct is no part of the kernel that the analyzer's rule walks: the transpiler
    // fails at the condition (line 10: Inner)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_TruthOperatorInAGetter_ReportsCuri0088(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_truthLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "TruthOperatorMemberConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 10, 28, 10, 33)], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    // A library built without Curius references no Kassyi.Curius.Core, and its structs are user structs all the same:
    // the getters of the consumer's struct, which the analyzer's rule does not walk, fail at the condition (line 10) and
    // at the conversions (lines 14 and 24) as they do for a Curius library that exported nothing
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryBuiltWithoutCurius_TruthOperatorInAGetter_ReportsCuri0088(string dialect)
    {
        // mutant: the search for imported truth operators takes only assemblies that reference Core
        var library = BuildWithoutCurius(s_truthLibrary);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "TruthOperatorMemberConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 10, 28, 10, 33)], diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryBuiltWithoutCurius_RefStructConversionInAGetter_ReportsCuri0088(string dialect)
    {
        // mutant: the search for imported ref struct conversions takes only assemblies that reference Core
        var library = BuildWithoutCurius("""
            namespace XasmLib
            {
                public ref struct Scaled
                {
                    public int V;

                    public static implicit operator Scaled(int x) => new Scaled { V = x * 2 };

                    public static explicit operator int(Scaled s) => s.V + 1;
                }
            }
            """);

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "RefStructConversionMemberConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 14, 28, 14, 29), (Analyzer, 24, 24, 24, 30)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    // The library compiled as a plain C# library: no generator, and (as asserted) no reference to Kassyi.Curius.Core
    private static MetadataReference BuildWithoutCurius(string source)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt("XasmLib_0.cs", source).WithAssemblyName("XasmLib");
        using var image = new System.IO.MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join(System.Environment.NewLine, result.Diagnostics));
        var reference = MetadataReference.CreateFromImage(image.ToArray());
        var consumer = DeviceLibraryBuilder.CreateConsumer("", reference);
        var assembly = (IAssemblySymbol)(consumer.GetAssemblyOrModuleSymbol(reference) ??
                                         throw new InvalidOperationException("XasmLib"));
        Assert.DoesNotContain(assembly.Modules.SelectMany(static module => module.ReferencedAssemblies),
            static identity => identity.Name == "Kassyi.Curius.Core");
        return reference;
    }

    // An operator macro conversion of a ref struct of another assembly is the first-field member that the consumer writes
    // itself: the library records no function for it, with or without records, so its use needs none (line 11: data;
    // line 12: w)
    [Theory]
    [InlineData("Cpu", true)]
    [InlineData("Cuda", true)]
    [InlineData("Cpu", false)]
    [InlineData("Cuda", false)]
    [Scenario(TestScenario.HappyPath)]
    public async Task OperatorMacroConversionOfLibrary_RefStructConversion_ReportsNoCuri0088(string dialect,
        bool exports)
    {
        const string LibrarySource = """
            using Kassyi.Curius.Core;

            namespace XasmLib
            {
                public ref struct Wrapped
                {
                    public int[] Data;

                    [GpuOperatorMacro(typeof(WrappedKernels), nameof(WrappedKernels.Wrap))]
                    public static implicit operator Wrapped(int[] data) => throw new GpuOnlyException();

                    [GpuOperatorMacro(typeof(WrappedKernels), nameof(WrappedKernels.Unwrap))]
                    public static implicit operator int[](Wrapped wrapped) => throw new GpuOnlyException();
                }

                public static class WrappedKernels
                {
                    [GpuDeviceFunction]
                    public static void Wrap(ref Wrapped result, int[] data) => result.Data = data;

                    [GpuDeviceFunction]
                    public static int[] Unwrap(Wrapped wrapped) => wrapped.Data;
                }
            }
            """;

        const string ConsumerSource = """
            using Kassyi.Curius.Core;
            using XasmLib;

            namespace CrossAssemblyConsumer
            {
                public static partial class ConsumerKernels
                {
                    [GpuKernel]
                    public static void WrapKernel(int[] data)
                    {
                        Wrapped w = data;
                        int[] back = w;
                        back[0] = 1;
                    }
                }
            }
            """;

        var library = DeviceLibraryBuilder.Build("XasmLib", exports ? null : s_noExport, LibrarySource);

        var diagnostics = await RunAsync(dialect, ConsumerSource, library);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    // Only an implicit operator macro conversion of a ref struct is the first-field member that the consumer writes: an
    // explicit one, or one of an ordinary struct, has no C++ member in the consumer and no record in the library, so its
    // use is still reported (line 11)
    [Theory]
    [InlineData("Cpu", "ref struct", "explicit")]
    [InlineData("Cuda", "ref struct", "explicit")]
    [InlineData("Cpu", "struct", "implicit")]
    [InlineData("Cuda", "struct", "implicit")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroConversionOfLibrary_NotFirstFieldConversion_ReportsCuri0088(string dialect,
        string kind, string conversion)
    {
        var librarySource = $$"""
            using Kassyi.Curius.Core;

            namespace XasmLib
            {
                public {{kind}} Wrapped
                {
                    public int Value;

                    [GpuOperatorMacro(typeof(WrappedKernels), nameof(WrappedKernels.Wrap))]
                    public static {{conversion}} operator Wrapped(int value) => throw new GpuOnlyException();
                }

                public static class WrappedKernels
                {
                    [GpuDeviceFunction]
                    public static void Wrap(ref Wrapped result, int value) => result.Value = value;
                }
            }
            """;

        const string ConsumerSource = """
            using Kassyi.Curius.Core;
            using XasmLib;

            namespace CrossAssemblyConsumer
            {
                public static partial class ConsumerKernels
                {
                    [GpuKernel]
                    public static void WrapKernel(int[] data)
                    {
                        Wrapped w = (Wrapped)data[0];
                        data[0] = w.Value;
                    }
                }
            }
            """;

        var library = DeviceLibraryBuilder.Build("XasmLib", null, librarySource);

        var diagnostics = await RunAsync(dialect, ConsumerSource, library);

        Assert.Equal([(11, 25)],
            diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id).Select(static r => (r.StartLine, r.StartColumn)));
    }

    // Partial [GpuDeviceFunction] export divergence matches between PartialDefinitionPart and
    // PartialImplementationPart, and consumer assemblies diagnose variant arguments while accepting uniform ones
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PartialDeviceFunction_GetExportedDivergence_MatchesBetweenDefinitionAndImplementation()
    {
        const string Source = """
            using Kassyi.Curius.Core;

            namespace PartialLib;

            public static partial class PartialFunctions
            {
                [GpuDeviceFunction]
                public static partial int PartialCondSyncAttrOnDef(int x);

                public static partial int PartialCondSyncAttrOnDef(int x)
                {
                    if (x > 0)
                    {
                        Gpu.SyncThreads();
                    }

                    return x;
                }

                [GpuDeviceFunction]
                public static partial int PartialCondTwoBarriersAttrOnDef(int x);

                public static partial int PartialCondTwoBarriersAttrOnDef(int x)
                {
                    if (x > 0)
                    {
                        Gpu.SyncThreads();
                    }

                    Gpu.SyncThreads();
                    return x;
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var type = Assert.IsAssignableFrom<INamedTypeSymbol>(
            compilation.GetTypeByMetadataName("PartialLib.PartialFunctions"));

        var condSyncDef = type.GetMembers("PartialCondSyncAttrOnDef").OfType<IMethodSymbol>().Single();
        var condSyncImpl = Assert.IsAssignableFrom<IMethodSymbol>(condSyncDef.PartialImplementationPart);
        var expectedCondSync = new ExportedBarrierDivergence(0, 1, false);
        Assert.Equal(expectedCondSync, UniformityAnalysis.GetExportedDivergence(condSyncDef, compilation));
        Assert.Equal(expectedCondSync, UniformityAnalysis.GetExportedDivergence(condSyncImpl, compilation));

        var twoBarriersDef = type.GetMembers("PartialCondTwoBarriersAttrOnDef").OfType<IMethodSymbol>().Single();
        var twoBarriersImpl = Assert.IsAssignableFrom<IMethodSymbol>(twoBarriersDef.PartialImplementationPart);
        var expectedTwoBarriers = new ExportedBarrierDivergence(1, 0, false);
        Assert.Equal(expectedTwoBarriers, UniformityAnalysis.GetExportedDivergence(twoBarriersDef, compilation));
        Assert.Equal(expectedTwoBarriers, UniformityAnalysis.GetExportedDivergence(twoBarriersImpl, compilation));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ImportedPartialDeviceFunction_CrossAssemblyCall_DiagnosesVariantAndAcceptsUniform(
        string dialect)
    {
        const string LibrarySource = """
            using Kassyi.Curius.Core;

            namespace PartialLib;

            public static partial class PartialFunctions
            {
                [GpuDeviceFunction]
                public static partial int PartialCondSyncAttrOnDef(int x);

                public static partial int PartialCondSyncAttrOnDef(int x)
                {
                    if (x > 0)
                    {
                        Gpu.SyncThreads();
                    }

                    return x;
                }

                [GpuDeviceFunction]
                public static partial int PartialCondTwoBarriersAttrOnDef(int x);

                public static partial int PartialCondTwoBarriersAttrOnDef(int x)
                {
                    if (x > 0)
                    {
                        Gpu.SyncThreads();
                    }

                    Gpu.SyncThreads();
                    return x;
                }
            }
            """;

        const string ConsumerSource = """
            using Kassyi.Curius.Core;
            using PartialLib;

            namespace PartialConsumer;

            public static partial class ConsumerKernels
            {
                [GpuKernel]
                public static void ConsumeUniformPartialCond(int[] o)
                {
                    o[0] = PartialFunctions.PartialCondSyncAttrOnDef(1);
                    Gpu.SyncThreads();
                }

                [GpuKernel]
                public static void ConsumeVariantPartialTwoBarriersDef(int[] o)
                {
                    o[0] = PartialFunctions.PartialCondTwoBarriersAttrOnDef(ThreadIndex.X);
                }
            }
            """;

        var library = DeviceLibraryBuilder.Build("PartialLib", null, LibrarySource);

        var diagnostics = await RunAsync(dialect, ConsumerSource, library);

        Assert.Equal([(Analyzer, 18, 16, 18, 79)],
            diagnostics.Ranges(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.BarrierAfterDivergentExit.Id));
    }

    // The diagnostics of a run and the text of the sources the generator added
    private static async Task<(ImmutableArray<ReportedDiagnostic> Diagnostics, string Generated)>
        RunWithGeneratedSourceAsync(string dialect, string consumer, params MetadataReference[] libraries)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(DeviceLibraryBuilder.CreateConsumer(consumer, libraries),
            dialect);
        var generated = string.Concat(run.Output.SyntaxTrees
            .Where(tree => !run.Input.SyntaxTrees.Contains(tree))
            .Select(static tree => tree.ToString()));
        var diagnostics = run.Analyzer
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .Concat(run.Generator.Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d)))
            .ToImmutableArray();
        return (diagnostics, generated);
    }

    // #694: a device function of a library whose record says it reaches Gpu.SyncGrid, called from a kernel that is not
    // cooperative (line 11, GridLib.Sync()); the block barrier of the other library function and the cooperative kernel
    // are not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryFunctionReachingSyncGrid_NonCooperativeKernel_ReportsCuri0030AtTheCall(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null,
            RoslynTestUtility.ReadTestCase(Folder + "GridBarrierLibrary.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "GridBarrierConsumer.cs"),
            library);

        Assert.Equal([(Analyzer, 11, 13, 11, 27)],
            diagnostics.Ranges(CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id));
    }

    // #694: a library without records is reported at the call (CURI0088); it is not guessed to reach a grid barrier
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryWithoutRecords_NonCooperativeKernel_ReportsNoCuri0030(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport,
            RoslynTestUtility.ReadTestCase(Folder + "GridBarrierLibrary.cs"));

        var diagnostics = await RunAsync(dialect, RoslynTestUtility.ReadTestCase(Folder + "GridBarrierConsumer.cs"),
            library);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id));
        Assert.NotEmpty(diagnostics.Ranges(CuriusDiagnostics.DeviceFunctionNotExported.Id));
    }

    // #694: a record of the current format that says the function reaches a grid barrier is reported at the call; a
    // record of another format is not read for the answer (CURI0089 says so), so the call is not guessed to reach one
    [Theory]
    [InlineData("Cpu", 7, 1)]
    [InlineData("Cuda", 7, 1)]
    [InlineData("Cpu", 3, 0)]
    [InlineData("Cuda", 3, 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task LibraryRecordReachingSyncGrid_NonCooperativeKernel_ReportsCuri0030OnlyForACompatibleRecord(
        string dialect,
        int formatVersion,
        int expected)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", s_noExport, s_library,
            HandWrittenExportRecords.Read(Folder + "HandWrittenPrivateFrameRecord.cs", formatVersion: formatVersion)
                .Replace("TRAITS", ", ManagedStateMachine = true, PrivateManagedFrame = true, ReachesGridBarrier = true",
                    StringComparison.Ordinal));

        var diagnostics = await RunAsync(dialect, ConsumerOfTwiceOnly(), library);

        Assert.Equal(expected, diagnostics.Ranges(CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id).Count);
    }

    private static Task<ImmutableArray<ReportedDiagnostic>> RunAsync(string dialect, string consumer,
        Dictionary<string, string>? options, params MetadataReference[] libraries) =>
        RunAsync(dialect, DeviceLibraryBuilder.CreateConsumer(consumer, libraries), options);

    private static async Task<ImmutableArray<ReportedDiagnostic>> RunAsync(string dialect, Compilation consumer,
        Dictionary<string, string>? options = null)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(consumer, dialect, options);
        return run.Analyzer
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .Concat(run.Generator.Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d)))
            .ToImmutableArray();
    }

    private static Task<ImmutableArray<ReportedDiagnostic>> RunAsync(string dialect, string consumer,
        params MetadataReference[] libraries) =>
        RunAsync(dialect, consumer, options: null, libraries);
}
