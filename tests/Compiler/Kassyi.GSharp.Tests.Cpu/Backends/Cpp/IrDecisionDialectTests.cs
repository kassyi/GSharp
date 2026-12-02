#nullable enable
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Semantics;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// What the decision pass decides differently for CUDA and for the native C++ with one stack per thread, over the IR
/// corpus. The routes share the build, the classification and the scan, and decide on their own; the dialects differ
/// in three kinds of decision only: the target of a call to an intrinsic the native dialect does not implement, the
/// member or the accessor of a type the dialect maps (the vector types of CUDA), and a property that is an intrinsic
/// of the dialect. A decision that differs in any other way means the dialect tables changed under the design of the
/// routes.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrDecisionDialectTests(ITestOutputHelper output)
{
    private const string UnsupportedIntrinsicKind = "UnsupportedIntrinsic";
    private const string MappedTypeMemberKind = "MappedTypeMember";
    private const string IntrinsicPropertyKind = "IntrinsicProperty";

    private static readonly Lazy<DecisionScan> s_scan = new(ScanCorpus);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Decide_CudaAndStack_DifferInTheThreeKindsOfTheDialectRowsOnly()
    {
        var scan = s_scan.Value;
        output.WriteLine($"compared {scan.Compared} nodes of {scan.Methods} methods");
        foreach (var (kind, count) in scan.Differences.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{kind}: {count}");
        }

        Assert.Empty(scan.Unexpected);
        Assert.Subset(
            new HashSet<string>([UnsupportedIntrinsicKind, MappedTypeMemberKind, IntrinsicPropertyKind]),
            new HashSet<string>(scan.Differences.Keys));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_CudaAndStack_CompareEveryNodeOfTheCorpus()
    {
        var scan = s_scan.Value;

        Assert.True(scan.Methods > 1000, $"only {scan.Methods} methods were decided on both routes");
        Assert.True(scan.Compared > 10000, $"only {scan.Compared} decided nodes were compared");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_CudaAndStack_ReachTheUnsupportedIntrinsicKind()
    {
        // The corpus holds no member of a type that CUDA maps (the vector types of Core) that the writer or the
        // decisions meet, so the other two kinds are allowed but not reached by it
        var differences = s_scan.Value.Differences;

        Assert.True(differences.GetValueOrDefault(UnsupportedIntrinsicKind) >= 1, UnsupportedIntrinsicKind);
    }

    // CUDA implements every intrinsic that its call sites name, so no call of it targets an unimplemented one
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_CudaRoute_NeverTargetsAnUnsupportedIntrinsic()
    {
        Assert.Equal(0, s_scan.Value.CudaUnsupportedIntrinsics);
    }

    private static DecisionScan ScanCorpus()
    {
        var scan = new DecisionScan();
        var gate = new object();
        var cuda = new GSharpCudaDialect();
        var stack = new StackCppDialect();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            var local = new DecisionScan();
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is { } symbol && GpuExecutionSpace.IsGpuFunction(symbol) &&
                        !GenericDefinitions.IsLeftOut(symbol, compilation) && declaration.HasBody() &&
                        IrBodyFronts.Create(symbol, compilation, CancellationToken.None).Classified is { } classified)
                    {
                        var onCuda = IrDecisions.Decide(classified,
                            IrDecisionTestContext.Create(compilation, classified, cuda));
                        var onStack = IrDecisions.Decide(classified,
                            IrDecisionTestContext.Create(compilation, classified, stack));
                        local.Methods++;
                        var where = IrCoverageInputs.Locate(tree, symbol).ToString();
                        Compare(onCuda.Body, onStack.Body, cuda, local, where);
                    }
                }
            }

            lock (gate)
            {
                scan.Add(local);
            }
        }, everyKernelFile: true);
        return scan;
    }

    // The two bodies have the shape of the classified body, so their nodes pair up
    private static void Compare(IrNode onCuda, IrNode onStack, ITranspilerDialect cuda, DecisionScan scan, string where)
    {
        var cudaChildren = IrNodeChildren.Of(onCuda);
        var stackChildren = IrNodeChildren.Of(onStack);
        if (onCuda.GetType() != onStack.GetType() || cudaChildren.Length != stackChildren.Length)
        {
            scan.Unexpected.Add($"{where}: the decided trees differ in shape at {onCuda.GetType().Name}");
            return;
        }

        if (onCuda is IrExpression cudaExpression && onStack is IrExpression stackExpression)
        {
            scan.Compared++;
            CompareDecisions(cudaExpression, stackExpression, cuda, scan, where);
        }

        for (var i = 0; i < cudaChildren.Length; i++)
        {
            Compare(cudaChildren[i], stackChildren[i], cuda, scan, where);
        }
    }

    private static void CompareDecisions(IrExpression onCuda, IrExpression onStack, ITranspilerDialect cuda,
        DecisionScan scan, string where)
    {
        switch (onCuda)
        {
            case IrCall call when onStack is IrCall stackCall:
                CompareCalls(call, stackCall, scan, where);
                break;
            case IrPropertyReference property when onStack is IrPropertyReference stackProperty:
                CompareProperties(property, stackProperty, cuda, scan, where);
                break;
            case IrAssignment assignment when onStack is IrAssignment stackAssignment:
                CompareAssignments(assignment, stackAssignment, cuda, scan, where);
                break;
            default:
                if (!IrDecisionEquality.Same(onCuda.Decision, onStack.Decision))
                {
                    scan.Unexpected.Add($"{where}: {onCuda.GetType().Name} is decided differently");
                }

                break;
        }
    }

    private static void CompareCalls(IrCall onCuda, IrCall onStack, DecisionScan scan, string where)
    {
        var cudaTarget = onCuda.Decided.Target;
        var stackTarget = onStack.Decided.Target;
        if (cudaTarget == CallTargetKind.UnsupportedIntrinsic)
        {
            scan.CudaUnsupportedIntrinsics++;
        }

        if (cudaTarget != stackTarget)
        {
            // Allowed: the native dialect does not implement the intrinsic that CUDA does
            if (stackTarget == CallTargetKind.UnsupportedIntrinsic)
            {
                scan.Count(UnsupportedIntrinsicKind);
            }
            else
            {
                scan.Unexpected.Add(
                    $"{where}: a call has the target {cudaTarget} on CUDA and {stackTarget} on the stack");
            }

            return;
        }

        if (!IrDecisionEquality.Same(onCuda.Decision, onStack.Decision))
        {
            scan.Unexpected.Add($"{where}: a call to {onCuda.Method.Name} is decided differently");
        }
    }

    private static void CompareProperties(IrPropertyReference onCuda, IrPropertyReference onStack,
        ITranspilerDialect cuda, DecisionScan scan, string where)
    {
        if (IrDecisionEquality.Same(onCuda.Decision, onStack.Decision))
        {
            return;
        }

        var kind = KindOfMemberDifference(onCuda.Property, onCuda.Decided.Form, onStack.Decided.Form, cuda);
        if (kind is null)
        {
            scan.Unexpected.Add($"{where}: the property {onCuda.Property.Name} is decided differently");
            return;
        }

        scan.Count(kind);
    }

    private static void CompareAssignments(IrAssignment onCuda, IrAssignment onStack, ITranspilerDialect cuda,
        DecisionScan scan, string where)
    {
        if (IrDecisionEquality.Same(onCuda.Decision, onStack.Decision))
        {
            return;
        }

        if (onCuda.Target is IrPropertyReference property && IsMappedMember(property.Property, cuda))
        {
            scan.Count(MappedTypeMemberKind);
            return;
        }

        scan.Unexpected.Add($"{where}: an assignment is decided differently");
    }

    // The kind of a difference between the decisions of a property: one side takes the property as an intrinsic of
    // the dialect, or the receiver is of a type the dialect maps; null for any other difference
    private static string? KindOfMemberDifference(IPropertySymbol property, IrMemberForm onCuda, IrMemberForm onStack,
        ITranspilerDialect cuda)
    {
        if (onCuda == IrMemberForm.DialectIntrinsic || onStack == IrMemberForm.DialectIntrinsic)
        {
            return IntrinsicPropertyKind;
        }

        return IsMappedMember(property, cuda) ? MappedTypeMemberKind : null;
    }

    private static bool IsMappedMember(IPropertySymbol property, ITranspilerDialect cuda) =>
        cuda.IsMappedType(property.ContainingType);

    private sealed class DecisionScan
    {
        public int Methods { get; set; }

        public int Compared { get; set; }

        public int CudaUnsupportedIntrinsics { get; set; }

        public Dictionary<string, int> Differences { get; } = [];

        public ConcurrentBag<string> Unexpected { get; } = [];

        public void Count(string kind) => Differences[kind] = Differences.GetValueOrDefault(kind) + 1;

        public void Add(DecisionScan other)
        {
            Methods += other.Methods;
            Compared += other.Compared;
            CudaUnsupportedIntrinsics += other.CudaUnsupportedIntrinsics;
            foreach (var (kind, count) in other.Differences)
            {
                Differences[kind] = Differences.GetValueOrDefault(kind) + count;
            }

            foreach (var message in other.Unexpected)
            {
                Unexpected.Add(message);
            }
        }
    }
}
