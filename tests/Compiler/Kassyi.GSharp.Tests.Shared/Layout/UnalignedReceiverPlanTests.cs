#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Semantics;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using static Kassyi.GSharp.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// <see cref="UnalignedReceiver"/>: which calls on a struct at an unaligned offset of a packed struct are made on an
/// aligned copy, and whether the copy is stored back. A call that writes something is copied only when the callee can
/// reach the receiver's memory by no other way (<see cref="UnalignedReceiverIsolation"/>).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class UnalignedReceiverPlanTests
{
    // The statement of Calls that follows the comment "// <name>", at any depth (inside an unsafe block too). The comment
    // must equal it, and Single throws unless exactly one statement has it: a missing row, a doubled one or one whose
    // name only contains another (ElementBump in RefFieldToElementBump) fails instead of passing
    private static (SemanticModel Model, ExpressionStatementSyntax Statement) Find(string name)
    {
        var (_, tree, model) = RoslynTestUtility.GetTestCaseContext("Layout/UnalignedReceiverCases.cs");
        var statement = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(static method => method.Identifier.ValueText == "Calls")
            .DescendantNodes()
            .OfType<ExpressionStatementSyntax>()
            .Single(statement => statement.GetLeadingTrivia().ToString().AsSpan().Trim().SequenceEqual("// " + name));
        return (model, statement);
    }

    // Whether the receiver of the statement lies at an unaligned offset with a base to bind: a sad-path row whose receiver
    // is not would pass without reaching the check it names
    private static void AssertUnaligned(string name)
    {
        var (model, statement) = Find(name);
        var access = statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>().First();
        var found = UnalignedMemberPath.TryFind(access.Expression, model, s_cudaDialect, out var path);

        Assert.True(found && path.Base is not null, name);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Cases_TestCaseCompilation_HasNoErrors()
    {
        // mutant: an unsafe block around a member with pointers in its signature is removed (CS9363)
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext("Layout/UnalignedReceiverCases.cs");
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryFind_RefFieldAtAnOddOffset_IsNotAPath()
    {
        // mutant: a ref field counts as a member of the path (the struct it refers to would be copied)
        var (model, statement) = Find("RefFieldBump");
        var access = statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>().First();

        Assert.False(UnalignedMemberPath.TryFind(access.Expression, model, s_cudaDialect, out _));
        Assert.False(PlanCall("RefFieldBump").Planned);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryPlanCall_RefFieldToAnUnalignedElement_IsNotPlanned()
    {
        // The ref field refers to d[0].Inner, which lies at an odd offset: the call runs on that address as it is, a
        // fault left to #877 (an unaligned location reached through a ref), not a copy of the referent
        // mutant: a ref field counts as a member of the path
        Assert.False(PlanCall("RefFieldToElementBump").Planned);
    }

    // The plan of the call of a method, as the transpiler asks for it for a variable passed by address
    private static (bool Planned, UnalignedReceiver Plan) PlanCall(string name)
    {
        var (model, statement) = Find(name);
        var invocation = statement.DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var receiver = ((MemberAccessExpressionSyntax)invocation.Expression).Expression;
        var symbol = (IMethodSymbol)(model.GetSymbolInfo(invocation).Symbol ?? throw new System.InvalidOperationException(name));
        // A reduced extension call is planned with the static method, as the transpiler passes it
        var callee = symbol.ReducedFrom ?? symbol;
        var planned = UnalignedReceiver.TryPlanCall(receiver, callee, invocation.ArgumentList.Arguments,
            isDefensiveCopy: false, readOnlyCallee: callee.IsReadOnly, model, s_cudaDialect, hasSelf: false,
            out var plan);
        return (planned, plan);
    }

    private static (bool Planned, UnalignedReceiver Plan) PlanGetter(string name)
    {
        var (model, statement) = Find(name);
        var access = statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>().First();
        var property = (IPropertySymbol)(model.GetSymbolInfo(access).Symbol ?? throw new System.InvalidOperationException(name));
        var planned = UnalignedReceiver.TryPlanGetter(access.Expression, property, isDefensiveCopy: false, model,
            s_cudaDialect, hasSelf: false, out var plan);
        return (planned, plan);
    }

    // The plan of a setter call; a compound assignment and a step read the property first, as the transpiler passes it
    private static (bool Planned, UnalignedReceiver Plan) PlanSetter(string name)
    {
        var (model, statement) = Find(name);
        var (target, readsFirst) = statement.Expression switch
        {
            AssignmentExpressionSyntax assignment => (assignment.Left,
                !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)),
            PostfixUnaryExpressionSyntax step => (step.Operand, true),
            _ => throw new System.InvalidOperationException(name)
        };
        var access = (MemberAccessExpressionSyntax)target;
        var property = (IPropertySymbol)(model.GetSymbolInfo(access).Symbol ?? throw new System.InvalidOperationException(name));
        var planned = UnalignedReceiver.TryPlanSetter(access.Expression, property, readsFirst, model, s_cudaDialect,
            hasSelf: false, out var plan);
        return (planned, plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void TryPlanCall_MutatingMethodOnElement_CopiesAndWritesBack()
    {
        // mutant: TryPlanCall ignores TryFindPath (an aligned receiver is planned too)
        // mutant: WritesBack is false (the call's change is lost)
        var (planned, plan) = PlanCall("ElementBump");

        Assert.True(planned);
        Assert.True(plan.WritesBack);
        Assert.False(plan.CopiesFirst);
        Assert.IsType<ElementAccessExpressionSyntax>(plan.Path.Base);
        Assert.Equal(["Inner"], plan.Path.Members.Select(static member => member.Name));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryPlanCall_AlignedInPackFour_IsNotPlanned()
    {
        var (planned, _) = PlanCall("AlignedBump");

        Assert.False(planned);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ElementArray", false)] // an array may hold the element's memory (any type: Unsafe.As, MemoryMarshal.Cast)
    [InlineData("LocalArray", true)] // an array never points at a local
    [InlineData("LocalSpan", false)] // a span may be made over a local
    [InlineData("ElementInLocal", true)] // a local is not the array element
    [InlineData("ElementInElement", false)] // another element of an array may be the same memory
    [InlineData("LocalRefSameLocal", false)] // the same local
    [InlineData("LocalRefOtherLocal", true)] // another local
    [InlineData("ElementRefLocal", true)] // a local is not the array element
    [InlineData("ReferenceRefElement", false)] // a ref parameter may point into the array
    [InlineData("ElementHolderBump", false)] // the receiver's own array field may hold the element's memory
    [InlineData("LocalHolderBump", true)] // but never a local's
    public void TryPlanCall_ArgumentsThatMayReachTheReceiver_AreNotCopied(string name, bool expected)
    {
        // mutant: AreDisjoint answers true for (Local, Local) whatever the symbols (LocalRefSameLocal)
        // mutant: IsUnreachable answers true for Reach.Arrays whatever the storage (ElementArray, ElementHolderBump)
        // mutant: ReachOf returns Reach.Arrays for a span (LocalSpan)
        // mutant: the ref argument check is dropped (ElementInElement, ReferenceRefElement)
        AssertUnaligned(name);
        var (planned, _) = PlanCall(name);

        Assert.Equal(expected, planned);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryPlanCall_ReturnsAReferenceIntoTheReceiver_IsNotPlanned()
    {
        // The returned reference would point into the copy, which the lambda around the call outlives
        AssertUnaligned("ElementRefReturn");
        var (planned, _) = PlanCall("ElementRefReturn");

        Assert.False(planned);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ElementConstGetter", false)] // writes nothing: nothing to store back
    [InlineData("ElementHolderConstGetter", false)] // writes nothing: the array field cannot tell the copy apart
    [InlineData("ElementMutatingGetter", true)] // changes its receiver
    [InlineData("ValueMutatingGetter", false)] // a value receiver: the change is lost in C# as well
    public void TryPlanGetter_OnElement_WritesBackWhenTheGetterChangesItsReceiver(string name, bool writesBack)
    {
        // mutant: TryPlanGetter checks the isolation of a getter that writes nothing (ElementHolderConstGetter)
        // mutant: writesBack ignores whether the getter writes (ElementConstGetter)
        // mutant: writesBack ignores IsVariable (ValueMutatingGetter)
        var (planned, plan) = PlanGetter(name);

        Assert.True(planned);
        Assert.Equal(writesBack, plan.WritesBack);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ElementSetter", true)]
    [InlineData("ElementArraySetter", false)] // the array value may hold the element's memory
    [InlineData("LocalArraySetter", true)]
    public void TryPlanSetter_ValueThatMayReachTheReceiver_IsNotCopied(string name, bool expected)
    {
        // mutant: IsAccessorIsolated ignores the property type (ElementArraySetter)
        var (planned, plan) = PlanSetter(name);

        Assert.Equal(expected, planned);
        Assert.Equal(expected, plan.WritesBack);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryPlanGetter_ReadOnlyGetterWritingThroughAnArray_IsNotCopied()
    {
        // A readonly getter writes no field of this, but its write through the array may land in the receiver's own
        // memory, which the copy would hide from what it reads afterwards
        // mutant: writesNothing is PropertyAccessorCall.IsConstGetter (true for a readonly getter)
        AssertUnaligned("ElementReadOnlyGetterWritingArray");
        var (planned, _) = PlanGetter("ElementReadOnlyGetterWritingArray");

        Assert.False(planned);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ElementReadOnlyMethod")] // a readonly member of a mutable struct
    [InlineData("ElementReadOnlyStructMethod")] // a member of a readonly struct
    public void TryPlanCall_ReadOnlyMember_CopiesWithoutWritingBack(string name)
    {
        // mutant: writesBack is true whatever the callee (an unchanged copy is invisible in the values)
        var (planned, plan) = PlanCall(name);

        Assert.True(planned);
        Assert.False(plan.WritesBack);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ElementPointerReturn", false)] // the pointer would point into the copy
    [InlineData("ElementExtensionArray", false)] // the array binds d, not int a
    [InlineData("LocalExtensionArray", true)] // an array never points at a local
    [InlineData("ElementAtomic", false)] // the atomic would be on the copy, which the other threads do not see
    [InlineData("LocalAtomic", true)] // no other thread sees a local
    [InlineData("ElementVolatileRead", false)] // a volatile field may be waited on
    public void TryPlanCall_ResultOrExchangeTheCopyWouldBreak_IsNotCopied(string name, bool expected)
    {
        // mutant: EscapesTheCopy ignores pointers (ElementPointerReturn)
        // mutant: the arguments of a reduced extension call bind from the first parameter (ElementExtensionArray)
        // mutant: MayCommunicate is false (ElementAtomic)
        // mutant: TryFindPath ignores volatile fields (ElementVolatileRead)
        AssertUnaligned(name);
        var (planned, _) = PlanCall(name);

        Assert.Equal(expected, planned);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryPlanGetter_PointerProperty_IsNotCopied()
    {
        // mutant: EscapesTheCopy ignores pointers
        AssertUnaligned("ElementPointerGetter");
        var (planned, _) = PlanGetter("ElementPointerGetter");

        Assert.False(planned);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryPlanCall_ReadOnlyMethodWritingThroughAnArray_CopiesWithoutWritingBack()
    {
        // The call writes memory (the effect analysis says so), but no field of this: the copy is unchanged
        // mutant: writesBack ignores readOnlyCallee
        var (planned, plan) = PlanCall("LocalReadOnlyMethodWritingArray");

        Assert.True(planned);
        Assert.False(plan.WritesBack);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryPlanGetter_ReadOnlyGetterWritingThroughAnArray_CopiesALocalWithoutWritingBack()
    {
        // mutant: writesBack ignores getter.IsReadOnly
        var (planned, plan) = PlanGetter("LocalReadOnlyGetterWritingArray");

        Assert.True(planned);
        Assert.False(plan.WritesBack);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ElementBarrierRead")] // a readonly member with a barrier: the effect analysis says it writes memory
    [InlineData("ElementGpuFencedRead")] // Gpu.ThreadFence, matched only by its kind
    [InlineData("ElementVolatileReadCall")] // Volatile.Read
    [InlineData("ElementFencedRead")] // Thread.MemoryBarrier
    [InlineData("ElementGpuAtomic")] // Gpu.AtomicAdd, which SyncIntrinsicClassifier gives no kind
    [InlineData("ElementGpuReduction")] // Gpu.ReductionAdd, an atomic without the Atomic prefix
    [InlineData("ElementNestedVolatileRead")] // a volatile field of a struct field
    public void TryPlanCall_ExchangeWithOtherThreadsOnElement_IsNotCopied(string name)
    {
        // mutant: s_communicating does not match a synchronization intrinsic (ElementGpuFencedRead; Gpu.SyncThreads of
        // ElementBarrierRead is also matched by the Sync prefix of IsMemoryIntrinsic)
        // mutant: IsThreadingMember matches Interlocked only (ElementVolatileReadCall, ElementFencedRead)
        // mutant: s_communicating ignores IsMemoryIntrinsic (ElementGpuAtomic)
        // mutant: s_communicating ignores IsReductionIntrinsic (ElementGpuReduction)
        // mutant: HasVolatileField does not look into struct fields (ElementNestedVolatileRead)
        AssertUnaligned(name);
        var (planned, _) = PlanCall(name);

        Assert.False(planned);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryPlanCall_ReadOnlyMemberWithAReduction_IsNotCopied()
    {
        // A readonly member writes no field of this, but the effect analysis must still report the reduction through its
        // ref argument as a write, so that the isolation and the communication checks run
        // mutant: DeviceFunctionEffects counts no write through a ref argument of an unclassified Gpu intrinsic
        // mutant: s_communicating ignores IsReductionIntrinsic
        AssertUnaligned("ElementReadOnlyReduction");
        var (model, _) = Find("ElementReadOnlyReduction");
        var type = model.Compilation.GetTypeByMetadataName(
            "Kassyi.GSharp.Tests.Shared.TestCases.Layout.UnalignedCaseInner") ?? throw new System.InvalidOperationException();
        var member = type.GetMembers("ReductionRead").OfType<IMethodSymbol>().Single();

        // [WHY] Memory, not RefParameters or None: the reduction writes through the array; DeviceFunctionEffect has only write
        // effects, so a read of X alone gives None
        Assert.Equal(DeviceFunctionEffect.Memory, DeviceFunctionEffects.Classify(member, model.Compilation));
        Assert.True(SuspensionAnalysis.ReachesCommunication(member, model.Compilation));
        Assert.False(PlanCall("ElementReadOnlyReduction").Planned);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("MBarrierArriveExpectTx", true)] // not in the real Gpu type: matched by the MBarrier prefix
    [InlineData("MBarrierTryWait", true)]
    [InlineData("CopyAsyncBulk", true)] // not in the real Gpu type: matched by the CopyAsync prefix
    [InlineData("CopyAsyncRaw", true)] // pointer parameters, not references
    [InlineData("CopyAsyncSpan", true)] // spans passed by value: new Span<int>(ref x) keeps the address of x
    [InlineData("CopyAsyncGeneric", true)] // a type parameter that allows ref struct may be a span
    [InlineData("CopyAsyncNint", false)] // an address as a number is made with & / fixed / Unsafe, which count already
    [InlineData("CopyAsyncCommitGroup", false)] // a CopyAsync member without a reference or pointer parameter
    [InlineData("MBarrierPendingCount", false)] // an MBarrier member without one
    public void IsAddressIntrinsic_MemberOfAStandInGpuType_MatchesThePrefixesWithAnAddressParameter(string member,
        bool expected)
    {
        // mutant: the MBarrier prefix is replaced by the names MBarrierInit, MBarrierArrive and MBarrierWait
        // mutant: CopyAsync is matched by its whole name (CopyAsyncBulk)
        // mutant: the reference or pointer parameter is not required (CopyAsyncCommitGroup, MBarrierPendingCount)
        // mutant: a pointer parameter does not count (CopyAsyncRaw)
        // mutant: a ref struct parameter does not count (CopyAsyncSpan)
        // mutant: a type parameter that allows ref struct does not count (CopyAsyncGeneric)
        // mutant: the stand-in does not compile (the no-error assert, every row)
        var (compilation, tree, model) = RoslynTestUtility.GetTestCaseContext("Layout/UnalignedReceiverGpuStandIn.cs");
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var declaration = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == member);
        var method = model.GetDeclaredSymbol(declaration) ?? throw new System.InvalidOperationException(member);

        Assert.Equal(expected, DeviceIntrinsicEffects.IsAddressIntrinsic(method));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ElementAtomicGetter", false)] // the atomic would be on the copy
    [InlineData("LocalAtomicGetter", true)] // no other thread sees a local
    public void TryPlanGetter_AtomicGetter_IsCopiedOnlyForALocal(string name, bool expected)
    {
        // mutant: IsAccessorIsolated ignores MayCommunicate of the getter (ElementAtomicGetter)
        AssertUnaligned(name);
        var (planned, _) = PlanGetter(name);

        Assert.Equal(expected, planned);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("LocalImported", false)] // a device function of another assembly may take an address
    [InlineData("LocalDelegated", false)] // so may the target of a delegate
    [InlineData("ValuePointerOut", false)] // an out pointer may point into the copy
    [InlineData("LocalAddressOfCopy", false)] // &
    [InlineData("LocalAddressThroughUnsafe", false)] // Unsafe.AsPointer
    [InlineData("LocalFixedBuffer", false)] // fixed over a fixed-size buffer, without &
    [InlineData("LocalNestedGetter", false)] // a getter that the member reads takes it
    [InlineData("LocalNestedIndexer", false)] // an indexer that the member reads takes it
    [InlineData("LocalNestedConstructor", false)] // a constructor that the member calls takes it (Unsafe.AsPointer)
    [InlineData("LocalNestedOperator", false)] // an operator that the member calls takes it (in parameter, &)
    [InlineData("LocalCopyAsync", false)] // Gpu.CopyAsync writes the field after the call
    [InlineData("LocalConvertToShared", false)] // Gpu.ConvertToSharedMemory turns the address into a number
    [InlineData("LocalCachedRead", false)] // Gpu.LoadCachedGlobal needs an address in global memory
    [InlineData("LocalCachedWrite", false)] // so does Gpu.StoreCachedGlobal
    [InlineData("LocalMBarrierInit", false)] // the mbarrier object lives at its address
    [InlineData("LocalMBarrierArrive", false)]
    [InlineData("LocalMBarrierWait", false)]
    [InlineData("LocalExtensionParams", true)] // the arrays bind the params parameter; an array never points at a local
    public void TryPlanCall_AddressThatMayOutliveTheCopy_IsNotCopied(string name, bool expected)
    {
        // mutant: s_addressTaking answers false for a device function of another assembly (LocalImported)
        // mutant: CallsUnknownTarget is false (LocalDelegated)
        // mutant: HasEscapingParameter is false (ValuePointerOut)
        // mutant: s_addressTaking ignores & (LocalAddressOfCopy), fixed (LocalFixedBuffer), Unsafe (LocalAddressThroughUnsafe)
        // mutant: ParameterAt returns null past the last parameter (LocalExtensionParams)
        // mutant: s_addressTaking ignores IsAddressIntrinsic (LocalCopyAsync)
        // mutant: IsAddressIntrinsic drops one name or the MBarrier prefix (the row of that intrinsic)
        AssertUnaligned(name);
        var (planned, _) = PlanCall(name);

        Assert.Equal(expected, planned);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryPlanAccessor_AccessorTakingAnAddress_IsNotCopied()
    {
        // mutant: TryPlanGetter ignores MayKeepAnAddress (LocalAddressGetter)
        // mutant: TryPlanSetter ignores MayKeepAnAddress (LocalAddressSetter)
        // mutant: TryPlanSetter ignores MayKeepAnAddress of the getter (LocalAddressCompound, LocalAddressStep: += and ++
        // run it on the copy)
        foreach (var name in new[] { "LocalAddressGetter", "LocalAddressSetter", "LocalAddressCompound", "LocalAddressStep" })
        {
            AssertUnaligned(name);
        }

        Assert.False(PlanGetter("LocalAddressGetter").Planned);
        Assert.False(PlanSetter("LocalAddressSetter").Planned);
        Assert.False(PlanSetter("LocalAddressCompound").Planned);
        Assert.False(PlanSetter("LocalAddressStep").Planned);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LocalAddressPlain")]
    [InlineData("ElementAddressPlain")]
    public void TryPlanSetter_PlainAssignmentWithAGetterTakingAnAddress_IsCopied(string name)
    {
        // A plain assignment calls only the setter, which takes no address: the getter's address taking does not matter
        // mutant: TryPlanSetter checks MayKeepAnAddress of the getter whatever readsFirst says
        AssertUnaligned(name);
        var (planned, plan) = PlanSetter(name);

        Assert.True(planned);
        Assert.True(plan.WritesBack);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Mu", true, true)] // a device function of another assembly: its record does not say
    [InlineData("Delegated", true, true)] // a delegate: its target is not known
    [InlineData("Bump", false, false)]
    public void SuspensionAnalysis_UnseenCallees_AreTakenAsCommunicatingAndTakingAnAddress(string member,
        bool communicates, bool takesAnAddress)
    {
        // mutant: s_communicating answers false for a device function of another assembly (Mu)
        // mutant: s_communicating ignores CallsUnknownTarget (Delegated)
        var model = Find("ElementBump").Model;
        var type = model.Compilation.GetTypeByMetadataName(
            "Kassyi.GSharp.Tests.Shared.TestCases.Layout.UnalignedCaseInner") ?? throw new System.InvalidOperationException();
        var method = type.GetMembers(member).OfType<IMethodSymbol>().Single();

        Assert.Equal(communicates, SuspensionAnalysis.ReachesCommunication(method, model.Compilation));
        Assert.Equal(takesAnAddress, SuspensionAnalysis.ReachesAddressTaking(method, model.Compilation));
    }
}
