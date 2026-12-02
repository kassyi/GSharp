#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.ErrorSites;
using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Generates the C++ of one method twice, with the syntax route and with the IR route asked for, and gives both texts
/// and the side outputs of each (the includes, the error sites, the struct definitions and the failures), to compare.
/// </summary>
internal static class IrCppRouteComparer
{
    /// <summary>
    /// Generates <paramref name="method"/> for <paramref name="dialect"/> without and with the IR route asked for.
    /// The plan of the IR generation is made inside the request and used after it, as the generator does.
    /// </summary>
    /// <param name="compilation">The compilation of the method.</param>
    /// <param name="method">The method, a device function with a body.</param>
    /// <param name="dialect">The dialect to generate.</param>
    /// <param name="request">The routes to ask for; the route of the dialect when <see langword="null"/>.</param>
    /// <param name="isKernel">Whether the method is generated as a kernel entry.</param>
    public static IrRouteComparison Compare(Compilation compilation, IMethodSymbol method, ITranspilerDialect dialect,
        IrRouteRequest? request = null, bool isKernel = false)
    {
        var (declaration, model) = Declaration(compilation, method);
        var legacyPlan = MethodEmissionPlan.Create(declaration, model, isKernel);
        var legacy = Generate(in legacyPlan, dialect);

        MethodEmissionPlan irPlan;
        using (AskForIr(request ?? RequestOf(CppBodyProfile.For(dialect))))
        {
            irPlan = MethodEmissionPlan.Create(declaration, model, isKernel);
        }

        return new IrRouteComparison(legacy, Generate(in irPlan, dialect));
    }

    /// <summary>The declaration of <paramref name="method"/> and the semantic model of its tree.</summary>
    public static (MethodDeclarationSyntax Declaration, SemanticModel Model) Declaration(Compilation compilation,
        IMethodSymbol method)
    {
        var declaration = method.DeclaringSyntaxReferences
            .Select(static reference => reference.GetSyntax())
            .OfType<MethodDeclarationSyntax>()
            .First();
        return (declaration, compilation.GetSemanticModel(declaration.SyntaxTree));
    }

    /// <summary>
    /// The one place that asks for the IR route, so that a change of the default swaps what is called the syntax
    /// route and what is called the IR route in one line.
    /// </summary>
    public static IDisposable AskForIr(IrRouteRequest request) => IrRouteSwitch.Request(request);

    private static IrRouteRequest RequestOf(CppBodyProfile profile) =>
        profile.Route == IrBodyRoute.Cuda ? IrRouteRequest.Cuda : IrRouteRequest.Native;

    /// <summary>Generates the method of <paramref name="plan"/> for <paramref name="dialect"/>.</summary>
    public static IrRouteGeneration Generate(in MethodEmissionPlan plan, ITranspilerDialect dialect)
    {
        var failures = new List<string>();
        var structs = new StructSourceCollector();
        var errorSites = new ErrorSiteTable();
        var throwSites = new ErrorSiteTable();
        var writes = new WriteCounter();
        string source;
        HashSet<string> includes;
        // The Write stage is measured around the IR writer only: a count above 0 is the writer that ran
        using (IrBodyProbe.Observe(writes))
        {
            source = MethodTranspiler.GenerateCudaSource(in plan, failure => failures.Add(failure.Format()), dialect,
                out includes, structs, errorSites, throwSites);
        }

        return new IrRouteGeneration(
            source,
            writes.Count > 0,
            [.. includes.OrderBy(static include => include, StringComparer.Ordinal)],
            [.. errorSites.Entries],
            [.. throwSites.Entries],
            [.. structs.Definitions.Select(static part => part.Type.Name + ":" + part.Text)],
            [.. failures]);
    }
}

// Counts the bodies that the IR writer wrote while it is observing
file sealed class WriteCounter : IrBodyObserver
{
    public int Count { get; private set; }

    public override void OnStage(IrBodyStage stage, long ticks)
    {
        if (stage == IrBodyStage.Write)
        {
            Count++;
        }
    }
}

/// <summary>The C++ of one method and what its generation produced besides the text.</summary>
/// <param name="Source">The generated text: the structs, the signature and the body.</param>
/// <param name="UsedIr">Whether the IR writer ran: observed at its Write stage, not predicted from the plan.</param>
/// <param name="Includes">The includes the text needs, in order.</param>
/// <param name="ErrorSites">The sites registered in the error table, in order.</param>
/// <param name="ThrowSites">The sites registered in the table of throw statements, in order.</param>
/// <param name="StructDefinitions">The struct definitions collected in front of the method, in order.</param>
/// <param name="Failures">The failures reported while generating.</param>
internal sealed record IrRouteGeneration(string Source, bool UsedIr, ImmutableArray<string> Includes,
    ImmutableArray<ErrorSiteEntry> ErrorSites, ImmutableArray<ErrorSiteEntry> ThrowSites,
    ImmutableArray<string> StructDefinitions, ImmutableArray<string> Failures);

/// <summary>The syntax route and the IR route generation of one method.</summary>
/// <param name="Legacy">The generation made without asking for the IR route.</param>
/// <param name="Ir">The generation made with the IR route asked for.</param>
internal sealed record IrRouteComparison(IrRouteGeneration Legacy, IrRouteGeneration Ir);
