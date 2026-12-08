using Kassyi.GSharp.Compiler.Models;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The places of the <c>Gpu.SyncThreads</c> and <c>Gpu.SyncGrid</c> calls that a kernel reaches, as the CPU paths with a
/// state machine name them in the report of a block whose threads wait at both (#2421).
/// </summary>
/// <remarks>
/// A state machine does not record which barrier a thread waits at, so the report names the candidates that the kernel
/// reaches: a single candidate is the place itself, as the thread waits at one of the candidates, and several are named
/// by their number and the first one. A call of a device function of another assembly is a candidate of each kind that
/// its record says it reaches (the record does not say where). The managed stack model knows the place of each wait and
/// always names it.
/// </remarks>
internal static class BarrierSitePlaces
{
    /// <summary>
    /// The text that the report shows for <paramref name="places"/>: the place itself when there is one,
    /// <c>one of &lt;n&gt; places, the first &lt;place&gt;</c> when there are more, <see cref="SourcePlace.Unknown"/> when
    /// there is none (a kernel that reaches no such call).
    /// </summary>
    public static string Describe(ImmutableArray<string> places) =>
        places.IsDefaultOrEmpty
            ? SourcePlace.Unknown
            : places.Length == 1
                ? places[0]
                : $"one of {places.Length} places, the first {places[0]}";

    /// <summary>
    /// The places in the body of <paramref name="kernel"/> and in the bodies of the device functions of the compilation
    /// that it reaches, in the order found (the kernel first, then each callee depth first in call order, each body in
    /// source order), without repeats. A device function of another assembly has no body here: when its record says that
    /// it reaches such a barrier, the place of the call stands for it.
    /// </summary>
    /// <param name="kernel">The kernel.</param>
    /// <param name="compilation">The compilation of the kernel.</param>
    public static (ImmutableArray<string> BlockBarriers, ImmutableArray<string> GridSyncs) Collect(
        IMethodSymbol kernel, Compilation compilation)
    {
        var collector = new Collector(compilation);
        collector.Visit(SuspensionAnalysis.ToCanonicalDefinitionPart(kernel.GetConstructedReducedFrom() ?? kernel), null);
        foreach (var place in collector.PossibleBlockBarriers)
        {
            Collector.AddOnce(collector.BlockBarriers, place);
        }

        return (collector.BlockBarriers.ToImmutable(), collector.GridSyncs.ToImmutable());
    }

    /// <summary>
    /// How the report of a split block names the places in a kernel: <see cref="Describe"/> of the places that
    /// <see cref="Collect"/> finds, or <see cref="SourcePlace.Unknown"/> for both kinds when there is no compilation to
    /// look in. Both state machine paths take their texts from here, so that they word the places alike.
    /// </summary>
    /// <param name="kernel">The kernel.</param>
    /// <param name="compilation">The compilation of the kernel, or <see langword="null"/> when there is none.</param>
    public static (string BlockBarriers, string GridSyncs) DescribeKernel(IMethodSymbol kernel,
        Compilation? compilation)
    {
        if (compilation is null)
        {
            return (SourcePlace.Unknown, SourcePlace.Unknown);
        }

        var (blockBarriers, gridSyncs) = Collect(kernel, compilation);
        return (Describe(blockBarriers), Describe(gridSyncs));
    }

    private sealed class Collector(Compilation compilation)
    {
        private readonly HashSet<IMethodSymbol> _visited = new(SymbolEqualityComparer.Default);

        public ImmutableArray<string>.Builder BlockBarriers { get; } = ImmutableArray.CreateBuilder<string>();

        // Calls of an imported device function that reaches a grid sync and may reach a Gpu.SyncThreads too: they follow
        // the block barriers that are known to be one
        public ImmutableArray<string>.Builder PossibleBlockBarriers { get; } = ImmutableArray.CreateBuilder<string>();

        public ImmutableArray<string>.Builder GridSyncs { get; } = ImmutableArray.CreateBuilder<string>();

        public void Visit(IMethodSymbol method, CallPathStep? caller)
        {
            if (CallPathStep.StopsPolymorphicRecursion(method, caller, compilation) || !_visited.Add(method) ||
                !SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies))
            {
                return;
            }

            foreach (var body in bodies)
            {
                if (compilation.ContainsSyntaxTree(body.SyntaxTree))
                {
                    AddBarriersOf(body);
                }
            }

            var nextCaller = new CallPathStep(method, caller);
            foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.Of(method), compilation))
            {
                var callee = SuspensionAnalysis.ToCanonicalDefinitionPart(site.Callee.GetConstructedReducedFrom() ?? site.Callee);
                if (!SuspensionAnalysis.IsFollowedCallee(callee, compilation))
                {
                    continue;
                }

                if (SuspensionAnalysis.TryGetReachableBodies(callee, alsoKernels: true, compilation, out _))
                {
                    Visit(callee, nextCaller);
                }
                else if (DeviceExportTable.TryFindFunction(callee, compilation, out var imported))
                {
                    AddImportedCall(imported.Record.Traits, site.Site);
                }
            }
        }

        // The calls in the body that run, in source order
        private void AddBarriersOf(SyntaxNode body)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in RemovedCalls.DescendantNodesThatRun(body, model))
            {
                if (node is not InvocationExpressionSyntax invocation ||
                    model.GetSymbol(invocation) is not IMethodSymbol callee)
                {
                    continue;
                }

                switch (SyncIntrinsicClassifier.Classify(callee).Kind)
                {
                    case SyncIntrinsicKind.BlockBarrier:
                        AddOnce(BlockBarriers, SourcePlace.Format(model, invocation));
                        break;
                    case SyncIntrinsicKind.GridBarrier:
                        AddOnce(GridSyncs, SourcePlace.Format(model, invocation));
                        break;
                }
            }
        }

        // A device function of another assembly: its record says whether it reaches a block barrier (true also for one
        // that reaches only a grid sync) and whether it reaches a grid sync, not where, and not whether a function that
        // reaches a grid sync reaches a Gpu.SyncThreads too. The call of such a function stays a candidate of the block
        // barriers, as the thread may wait at a Gpu.SyncThreads inside it, but it comes after the calls that are known
        // to be one, so that the first place that the report names is not the call of a grid sync alone
        private void AddImportedCall(DeviceExportRecord.FunctionTraits traits, SyntaxNode site)
        {
            var place = SourcePlace.Format(compilation.GetCachedSemanticModel(site.SyntaxTree), site);
            if (traits.ReachesBlockBarrier)
            {
                AddOnce(traits.ReachesGridBarrier ? PossibleBlockBarriers : BlockBarriers, place);
            }

            if (traits.ReachesGridBarrier)
            {
                AddOnce(GridSyncs, place);
            }
        }

        public static void AddOnce(ImmutableArray<string>.Builder places, string place)
        {
            if (!places.Contains(place))
            {
                places.Add(place);
            }
        }
    }
}
