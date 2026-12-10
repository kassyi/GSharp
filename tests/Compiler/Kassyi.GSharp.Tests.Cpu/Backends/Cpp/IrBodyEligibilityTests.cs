#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Managed;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// Which device functions of the IR corpus take the IR route of <see cref="IrBodyRoute.NativePlain"/>, and why the
/// others do not (<c>IrEligibility.NativePlain.expected.yml</c>). The population is what the emission plan writes as a
/// body without a state machine: the device functions of <see cref="MethodEmissionKind.DeviceFunction"/> with a symbol
/// and a body that are not kernel entries. A pull request that teaches the C++ writer a form lowers the count of
/// <see cref="IrBodyIneligibility.UnsupportedForm"/>.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrBodyEligibilityTests(ITestOutputHelper output)
{
    private static readonly string[] s_cudaPopulation =
    [
        "  population:   the device functions of DeviceFunction and SuspendingDeviceFunction with a body, which CUDA",
        "                writes alike, but not a function that reaches a dynamic SharedMemory<T>: its signature takes",
        "                the hidden table of regions"
    ];

    private static readonly string[] s_managedPopulation =
    [
        "  population:   the device functions of DeviceFunction with a managed version, the only managed bodies G#",
        "                rewrites; the others keep their declarations"
    ];

    private static readonly string[] s_nativePopulation =
    [
        "  population:   the device functions of DeviceFunction with a body"
    ];

    private static readonly string[] s_kindLines =
    [
        "  kind:         the emission kind (MethodEmissionKind) of every GPU method of the corpus, in the population or",
        "                not (kernels, iterators, ...). The kinds are the same for the three routes, so only this file",
        "                holds them"
    ];

    private static readonly string[] s_cudaOnlyLines =
    [
        "  nativeOnly:   a method that takes the IR route of NativePlain and not of Cuda: what Cuda does with it, the",
        "                reason and its detail, or NotInPopulation and the emission kind"
    ];

    private static string[] Header(IrBodyRoute route, string test) =>
    [
        "Which device functions of the IR corpus (the files of TestCases/ and every kernel file) take the IR route of",
        $"{route}, one line per method and category. IrBodyEligibilityTests.{test} builds the lines",
        "again on every run and fails on any difference; a received file goes to tmp/. A pull request that adds or",
        "changes a method changes the lines of that method only. The totals over the whole corpus (the emission kinds,",
        "the reasons, the opaque, split, firstHit and occurrences tables, eligible) are in the test output, not here.",
        "",
        .. route switch
        {
            IrBodyRoute.Cuda => s_cudaPopulation,
            IrBodyRoute.Managed => s_managedPopulation,
            _ => s_nativePopulation
        },
        "  Only methods of the population have reason, detail and unsupported lines.",
        "",
        "  file:         the source file, relative to tests/Compiler/Kassyi.GSharp.Tests.Shared",
        "  method:       the containing type and the method",
        .. route == IrBodyRoute.NativePlain ? s_kindLines : [],
        "  reason:       why the method of the population takes no IR route (IrBodyIneligibility); None is eligible",
        "  detail:       the opaque node that stops the method (reason/syntax kind), the kind of the split call, or the",
        $"                first node the {WriterName(route)} cannot spell (UnsupportedForm)",
        $"  unsupported:  a node the {WriterName(route)} cannot spell in the method",
        .. route == IrBodyRoute.Cuda ? s_cudaOnlyLines : [],
        "  count:        how many methods or nodes of that line the file holds (methods of a file may share a name)"
    ];

    private static string WriterName(IrBodyRoute route) => route == IrBodyRoute.Managed ? "managed writer" : "C++ writer";

    private static readonly Lazy<IReadOnlyList<Entry>> s_managedEntries = new(ScanManaged);

    private static readonly Lazy<IReadOnlyList<Entry>> s_entries =
        new(() => Scan(CppBodyProfile.For(new StandardCppDialect())));

    private static readonly Lazy<IReadOnlyList<Entry>> s_cudaEntries =
        new(() => Scan(CppBodyProfile.For(new GSharpCudaDialect())));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_Corpus_MatchesTheExpectedFile()
    {
        var entries = s_entries.Value;
        var rendered = Render(entries);
        output.WriteLine(Totals(entries, IrBodyRoute.NativePlain));

        IrExpectedFiles.AssertMatches(ExpectedFileFor(IrBodyRoute.NativePlain), rendered, output);
    }

    // The managed route takes the same population as the plain native route: the device functions written as declared
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_ManagedCorpus_MatchesTheExpectedFile()
    {
        var rendered = Render(s_managedEntries.Value, IrBodyRoute.Managed);
        output.WriteLine(Totals(s_managedEntries.Value, IrBodyRoute.Managed));

        IrExpectedFiles.AssertMatches(ExpectedFileFor(IrBodyRoute.Managed), rendered, output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_CudaCorpus_MatchesTheExpectedFile()
    {
        var rendered = Render(s_cudaEntries.Value, IrBodyRoute.Cuda);
        output.WriteLine(Totals(s_cudaEntries.Value, IrBodyRoute.Cuda));

        IrExpectedFiles.AssertMatches(ExpectedFileFor(IrBodyRoute.Cuda), rendered, output);
    }

    // CUDA writes a suspending device function as the plain function it is, so the plans of the two kinds are in its
    // population, and the scan stops no body at a split call
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Eligibility_CudaPopulation_TakesSuspendingFunctionsAndNoSplitReason()
    {
        var population = s_cudaEntries.Value.Where(static entry => entry.InPopulation).ToArray();
        var native = s_entries.Value.Where(static entry => entry.InPopulation).ToArray();

        Assert.Contains(population, static entry => entry.Kind == MethodEmissionKind.SuspendingDeviceFunction);
        Assert.DoesNotContain(native, static entry => entry.Kind == MethodEmissionKind.SuspendingDeviceFunction);
        Assert.DoesNotContain(population, static entry => entry.Reason == IrBodyIneligibility.SplitCall);
        Assert.DoesNotContain(population, static entry => entry.Kind == MethodEmissionKind.Kernel);
        Assert.All(population, static entry => Assert.True(entry.Kind is MethodEmissionKind.DeviceFunction or
            MethodEmissionKind.SuspendingDeviceFunction, entry.Method.ToString()));
    }

    // The forms the plain native route spells and CUDA does not are the ones of the rows that differ by dialect, no
    // other: a delegate type (CUDA writes it as auto) and a method in no CUDA population. The reasons are listed in the
    // expected file under nativeOnly; this test names what is allowed there
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Eligibility_EligibleOnNativeButNotOnCuda_AreDelegateTypesOnly()
    {
        var onlyNative = NativeOnly(s_entries.Value, s_cudaEntries.Value);

        Assert.NotEmpty(onlyNative);
        Assert.All(onlyNative, static entry => Assert.True(
            entry is { InPopulation: true, Reason: IrBodyIneligibility.UnsupportedForm } &&
            entry.Detail == "Cuda:IrLocalDeclaration/Type:Delegate",
            $"{entry.Method}: {entry.Reason} {entry.Detail}"));
    }

    // What CUDA does with the methods that take the IR route on the plain native route and not on CUDA: its entries
    // for them that take no IR route. Two methods of a file may share a name, so the entries are matched by that name
    // and counted
    internal static IEnumerable<Entry> NativeOnly(IReadOnlyList<Entry> native, IReadOnlyList<Entry> cuda)
    {
        var cudaByMethod = cuda.ToLookup(static entry => entry.Method.ToString(), StringComparer.Ordinal);
        foreach (var group in native
                     .Where(static entry => entry is { InPopulation: true, Reason: IrBodyIneligibility.None })
                     .GroupBy(static entry => entry.Method.ToString(), StringComparer.Ordinal)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            var onCuda = cudaByMethod[group.Key].ToArray();
            if (onCuda.Count(static entry => entry is { InPopulation: true, Reason: IrBodyIneligibility.None }) <
                group.Count())
            {
                foreach (var entry in onCuda.Where(static entry =>
                             !(entry is { InPopulation: true, Reason: IrBodyIneligibility.None })))
                {
                    yield return entry;
                }
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_EligibleMethods_HaveNoSplitCall()
    {
        var eligible = s_entries.Value
            .Where(static entry => entry is { InPopulation: true, Reason: IrBodyIneligibility.None })
            .ToArray();

        Assert.NotEmpty(eligible);
        Assert.All(eligible, static entry => Assert.False(entry.HoldsSplitCall, entry.Method.ToString()));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Eligibility_SplitCallMethods_AreTheRecursiveSuspendingFunctions()
    {
        var population = s_entries.Value.Where(static entry => entry.InPopulation).ToArray();
        var split = population
            .Where(static entry => entry.Reason == IrBodyIneligibility.SplitCall)
            .Select(static entry => entry.Method)
            .OrderBy(static method => method.ToString(), StringComparer.Ordinal)
            .ToArray();
        var recursive = population
            .Where(static entry => entry.IsRecursiveSuspending)
            .Select(static entry => entry.Method)
            .OrderBy(static method => method.ToString(), StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(recursive);
        Assert.Equal(recursive, split);

        var removedBarrier = Assert.Single(population,
            static entry => entry.Method.Method == "RemovedCallOps.CallsOnlyRemovedBarrier");
        var removedShuffle = Assert.Single(population,
            static entry => entry.Method.Method == "RemovedCallOps.ShufflesOnlyInRemovedCall");
        Assert.Equal(IrBodyIneligibility.RemovedCall, removedBarrier.Reason);
        Assert.Equal(IrBodyIneligibility.RemovedCall, removedShuffle.Reason);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_Corpus_ReachesTheWriterRows()
    {
        var reasons = s_entries.Value
            .Where(static entry => entry.InPopulation)
            .Select(static entry => entry.Reason)
            .ToArray();

        Assert.Contains(IrBodyIneligibility.None, reasons);
        Assert.Contains(IrBodyIneligibility.OpaqueNode, reasons);
        Assert.Contains(IrBodyIneligibility.SplitCall, reasons);
        Assert.Contains(IrBodyIneligibility.UnsupportedForm, reasons);
    }

    /// <summary>The scan of the corpus for the plain native route, made once for every test that reads it.</summary>
    internal static IReadOnlyList<Entry> Entries => s_entries.Value;

    internal static string ExpectedFileFor(IrBodyRoute route) => $"IrEligibility.{route}.expected.yml";

    /// <summary>The scan of the corpus for the CUDA route.</summary>
    internal static IReadOnlyList<Entry> CudaEntries => s_cudaEntries.Value;

    internal static IReadOnlyList<Entry> Scan(CppBodyProfile profile) =>
        Scan(profile, static (plan, route) => plan.IsInIrPopulation(route), LowerForCpp);

    // The device functions with a managed version, which the managed route would write, lowered for it
    internal static IReadOnlyList<Entry> ScanManaged() => Scan(CppBodyProfile.For(new StandardCppDialect()),
        static (plan, _) => plan.IsInManagedIrPopulation,
        static (front, _) =>
        {
            var result = IrManagedBodyLowering.TryLower(front,
                ManagedBodyProfile.Create(new StandardCppDialect()), CancellationToken.None);
            return (result.Reason, result.Detail, result.Unsupported);
        });

    private static (IrBodyIneligibility Reason, string Detail, ImmutableArray<IrSupportKey> Unsupported) LowerForCpp(
        IrBodyFront front, CppBodyProfile profile)
    {
        var result = IrBodyLowering.TryLower(front, profile, CancellationToken.None);
        return (result.Reason, result.Detail, result.Unsupported);
    }

    /// <summary>
    /// The scan of the corpus over the population of <paramref name="profile"/>, with the lowering that
    /// <paramref name="lower"/> makes of each front.
    /// </summary>
    internal static IReadOnlyList<Entry> Scan(CppBodyProfile profile,
        Func<MethodEmissionPlan, CppBodyProfile, bool> population,
        Func<IrBodyFront, CppBodyProfile, (IrBodyIneligibility Reason, string Detail,
            ImmutableArray<IrSupportKey> Unsupported)> lower)
    {
        var entries = new ConcurrentBag<Entry>();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is { } symbol && GpuExecutionSpace.IsGpuFunction(symbol))
                    {
                        entries.Add(Classify(declaration, model, symbol, compilation, tree, profile, population, lower));
                    }
                }
            }
        }, everyKernelFile: true);
        return [.. entries];
    }

    // The same population as the emission plan's choice of the writer (population): for C++ a device function body
    // without a state machine, with a symbol and a body, not a kernel entry; a generic definition that the generator
    // leaves out never reaches the plan
    private static Entry Classify(MethodDeclarationSyntax declaration, SemanticModel model, IMethodSymbol symbol,
        Compilation compilation, SyntaxTree tree, CppBodyProfile profile,
        Func<MethodEmissionPlan, CppBodyProfile, bool> population,
        Func<IrBodyFront, CppBodyProfile, (IrBodyIneligibility Reason, string Detail,
            ImmutableArray<IrSupportKey> Unsupported)> lower)
    {
        var method = IrCoverageInputs.Locate(tree, symbol);
        // The plan of a kernel is always of the kernel kind (MethodEmissionPlan.Create), and making it names the
        // kernel, which a sad-path file of the corpus cannot do
        if (symbol.HasAttribute(KnownAttributes.GpuKernel))
        {
            return new Entry(method, MethodEmissionKind.Kernel, false, IrBodyIneligibility.None, "", [], false, false);
        }

        var plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        if (!population(plan, profile) || GenericDefinitions.IsLeftOut(symbol, compilation))
        {
            return new Entry(method, plan.Kind, false, IrBodyIneligibility.None, "", [], false, false);
        }

        var front = IrBodyFronts.Create(symbol, compilation, CancellationToken.None);
        var result = lower(front, profile);
        var holdsSplitCall = result.Reason == IrBodyIneligibility.None && front.Classified is { } classified &&
            IrNodeChildren.Exists(classified.Body,
                static node => node is IrCall { Classification.Split.IsSplit: true });
        return new Entry(method, plan.Kind, true, result.Reason, result.Detail,
            [.. result.Unsupported.Select(static key => key.ToString())], holdsSplitCall,
            SuspensionAnalysis.IsRecursiveSuspendingFunction(symbol, compilation));
    }

    /// <summary>
    /// The expected file: one line per method of the population with its outcome, one per method and node the writer
    /// cannot spell and, for CUDA, one per method that only the plain native route takes.
    /// </summary>
    internal static string Render(IReadOnlyList<Entry> entries, IrBodyRoute route = IrBodyRoute.NativePlain) =>
        Count(entries, route).Render(Header(route, TestName(route)));

    private static string TestName(IrBodyRoute route) => route switch
    {
        IrBodyRoute.Cuda => nameof(Eligibility_CudaCorpus_MatchesTheExpectedFile),
        IrBodyRoute.Managed => nameof(Eligibility_ManagedCorpus_MatchesTheExpectedFile),
        _ => nameof(Eligibility_Corpus_MatchesTheExpectedFile)
    };

    private static IrCorpusCounts Count(IReadOnlyList<Entry> entries, IrBodyRoute route)
    {
        var counts = new IrCorpusCounts();
        if (route == IrBodyRoute.NativePlain)
        {
            // The emission kinds do not depend on the route, so the plain native file holds them for all three: the
            // kind of every GPU method, in the population or not
            foreach (var entry in entries)
            {
                counts.Add(entry.Method, ("kind", entry.Kind.ToString()));
            }
        }

        foreach (var entry in entries.Where(static entry => entry.InPopulation))
        {
            counts.Add(entry.Method, Outcome(entry));
            foreach (var node in entry.Unsupported)
            {
                counts.Add(entry.Method, ("unsupported", node));
            }
        }

        if (route == IrBodyRoute.Cuda)
        {
            foreach (var entry in NativeOnly(s_entries.Value, entries))
            {
                counts.Add(entry.Method, ("nativeOnly", NativeOnlyOutcome(entry)));
            }
        }

        return counts;
    }

    // The reason, with the detail that today's tables list: the opaque node, the split kind, the first node the writer
    // cannot spell
    private static (string Key, string Value)[] Outcome(Entry entry)
    {
        var detail = entry.Reason switch
        {
            IrBodyIneligibility.OpaqueNode or IrBodyIneligibility.SplitCall => entry.Detail,
            IrBodyIneligibility.UnsupportedForm => entry.Unsupported.Length > 0 ? entry.Unsupported[0] : "",
            _ => ""
        };
        return detail.Length == 0
            ? [("reason", entry.Reason.ToString())]
            : [("reason", entry.Reason.ToString()), ("detail", detail)];
    }

    private static string NativeOnlyOutcome(Entry entry) =>
        entry.InPopulation ? entry.Reason + " " + entry.Detail : "NotInPopulation " + entry.Kind;

    /// <summary>
    /// The totals over the whole corpus, for the test output: the tables the expected file held before it was split
    /// per method, and the totals of <see cref="IrCorpusCounts"/> for the lines of the file.
    /// </summary>
    internal static string Totals(IReadOnlyList<Entry> entries, IrBodyRoute route)
    {
        var population = entries.Where(static entry => entry.InPopulation).ToArray();
        var lines = new List<string> { "kinds:" };
        lines.AddRange(Enum.GetValues<MethodEmissionKind>()
            .Select(kind => $"  {kind}: {entries.Count(entry => entry.Kind == kind)}"));
        lines.Add("reasons:");
        lines.AddRange(Enum.GetValues<IrBodyIneligibility>()
            .Select(reason => $"  {reason}: {population.Count(result => result.Reason == reason)}"));
        AddTable(lines, "opaque", population
            .Where(static result => result.Reason == IrBodyIneligibility.OpaqueNode)
            .Select(static result => result.Detail));
        AddTable(lines, "split", population
            .Where(static result => result.Reason == IrBodyIneligibility.SplitCall)
            .Select(static result => result.Detail));
        AddTable(lines, "firstHit", population
            .Where(static result => result.Reason == IrBodyIneligibility.UnsupportedForm)
            .Select(static result => result.Unsupported[0]));
        AddTable(lines, "occurrences", population
            .SelectMany(static result => result.Unsupported));
        lines.Add($"eligible: {population.Count(static result => result.Reason == IrBodyIneligibility.None)}");
        if (route == IrBodyRoute.Cuda)
        {
            var nativeOnly = NativeOnly(s_entries.Value, entries).ToArray();
            lines.Add($"nativeOnly: {nativeOnly.Length}");
            AddTable(lines, "nativeOnlyReasons", nativeOnly.Select(NativeOnlyOutcome));
        }

        lines.Add("lines of the file, per category:");
        lines.AddRange(Count(entries, route).Totals());
        return string.Join("\n", lines) + "\n";
    }

    // The counts of each value, most first, then by ordinal
    private static void AddTable(List<string> lines, string name, IEnumerable<string> values)
    {
        lines.Add(name + ":");
        lines.AddRange(values
            .GroupBy(static value => value, StringComparer.Ordinal)
            .OrderByDescending(static group => group.Count())
            .ThenBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => $"  - {{key: \"{group.Key}\", count: {group.Count()}}}"));
    }

    // A GPU method of the corpus: its emission kind and, in the population, the result of the IR route (kept as
    // values, so that the trees and their compilations are not held for the other tests of the class)
    internal sealed record Entry(IrCorpusMethod Method, MethodEmissionKind Kind, bool InPopulation,
        IrBodyIneligibility Reason, string Detail, string[] Unsupported, bool HoldsSplitCall,
        bool IsRecursiveSuspending);
}
