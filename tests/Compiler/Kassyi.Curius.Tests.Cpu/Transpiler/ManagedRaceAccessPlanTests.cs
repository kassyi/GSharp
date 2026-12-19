#nullable enable
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// Which expressions the managed path reports to the race entries and how (<see cref="ManagedRaceAccess"/>,
/// <see cref="ManagedRaceAtomics"/>): the plan of each access of <c>ManagedRaceAccessCases.cs</c> in source order, with
/// no snapshot. A plan is written <c>Read</c>, <c>Write</c>, <c>Update</c> (a read and a write), <c>Write!</c> (stored
/// with its value, after it), <c>Write:out</c> (an <c>out</c> parameter), or <c>Atomic:&lt;family&gt;/&lt;shape&gt;/
/// used|unused</c>.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedRaceAccessPlanTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Transpiler/ManagedRaceAccessCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ArrayRead", "Read")]
    [InlineData("SpanRead", "Read")]
    [InlineData("ReadOnlySpanRead", "Read")]
    [InlineData("SharedMemoryRead", "Read")]
    [InlineData("PointerRead", "Read")]
    [InlineData("PointerElementRead", "Read")]
    [InlineData("PointerFieldRead", "Read")]
    [InlineData("RefLocalRead", "Read")]
    [InlineData("RefParameterRead", "Read")]
    [InlineData("InParameterRead", "Read")]
    [InlineData("FieldOfElementRead", "Read")]
    [InlineData("NestedFieldRead", "Read")]
    [InlineData("IndexFromEndRead", "Read")]
    [InlineData("ByValueArgumentRead", "Read")]
    [InlineData("RefReturnRead", "Read")]
    [InlineData("ExtensionReceiverRead", "Read")]
    [InlineData("LibraryMethodReceiverRead", "Read")]
    [InlineData("RefConditionalRead", "Read")]
    public void Plan_ReadOfALocation_IsOneRead(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // The outer element first, as the sites are numbered in source order; the array held by a field is itself read
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("NestedIndexRead", "Read Read")]
    [InlineData("ArrayFieldElementRead", "Read Read")]
    public void Plan_NestedLocations_ReportsOuterBeforeInner(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ArrayWrite", "Write")]
    // The value reads an element, which may throw: the element is stored with its value
    [InlineData("ArrayWriteFromElement", "Write! Read")]
    [InlineData("FieldOfElementWrite", "Write")]
    [InlineData("RefParameterWrite", "Write")]
    [InlineData("PointerWrite", "Write")]
    [InlineData("PointerElementWrite", "Write")]
    [InlineData("PointerFieldWrite", "Write")]
    [InlineData("RefLocalWrite", "Write")]
    [InlineData("SpanWrite", "Write")]
    [InlineData("RefConditionalWrite", "Write")]
    public void Plan_SimpleAssignment_IsOneWrite(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A compound assignment, ++ and -- read and write the location once: one site, one plan
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CompoundWrite", "Update")]
    [InlineData("CompoundWriteFromElement", "Update Read")]
    [InlineData("PostIncrement", "Update")]
    [InlineData("PreDecrement", "Update")]
    [InlineData("NestedFieldCompound", "Update")]
    [InlineData("RefConditionalUpdate", "Update")]
    public void Plan_CompoundAssignmentAndStep_IsOneUpdate(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadOnlySpanMutate", "Read")]
    [InlineData("InParameterMutate", "Read")]
    [InlineData("PropertyRead", "Read")]
    [InlineData("RefLocalPropertyRead", "Read")]
    [InlineData("CastPropertyRead", "Read")]
    [InlineData("RefConditionalPropertyRead", "Read")]
    [InlineData("ConditionalAccessPropertyRead", "Read")]
    [InlineData("InterfaceCastPropertyRead", "Read")]
    [InlineData("ForgivingClassPropertyRead", "Read")]
    [InlineData("PropertyWrite", "Write")]
    [InlineData("PropertyCompound", "Update")]
    [InlineData("PropertyIncrement", "Update")]
    public void Plan_ReceiverThatTheCallReadsOrWritesItself_IsReportedAsAWhole(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // The body of a getter decides: one that changes the struct (through a field, a field of a field, a setter, this, a ref, a
    // method that is not readonly, or another getter that does) is a read and a write of the receiver, in a generic struct
    // too; one that reads a reference field, a ! or an in argument is a read
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("GenericGetter", "Update")]
    [InlineData("AutoSetterGetter", "Update")]
    [InlineData("ThisAssignGetter", "Update")]
    [InlineData("RefThisGetter", "Update")]
    [InlineData("ExtensionOnThisGetter", "Update")]
    [InlineData("FieldMethodGetter", "Update")]
    [InlineData("TransitiveGetter", "Update")]
    [InlineData("RefLocalGetter", "Update")]
    [InlineData("NullForgivingGetter", "Read")]
    [InlineData("ClassFieldGetter", "Read")]
    [InlineData("InArgumentGetter", "Read")]
    public void Plan_GetterBody_DecidesWhetherTheReceiverIsWritten(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A readonly member cannot pass this by ref: the getter that changes it works on a copy
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ChangingGetterOnThisOfAReadonlyMember_IsARead() =>
        Assert.Equal("Read", DescribeMember("ManagedRaceAccessCases.Pair", "TwiceMethod"));

    // A get accessor that may change its receiver gets the variable; the copy of a readonly one is a read of its value
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("MutatingGetterRead", "Update")]
    [InlineData("MutatingGetterOnReadOnly", "Read")]
    [InlineData("NonMutatingGetterRead", "Read")]
    [InlineData("ConditionalGetterOnElements", "Update")]
    [InlineData("ConditionalGetterOnIn", "Read")]
    public void Plan_MutatingGetter_ReadsAndWritesTheVariableUnlessItIsReadOnly(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A readonly set accessor cannot change its receiver, which C# lets it run on even where the variable is readonly: the
    // receiver is read by reference, whatever is assigned to the property and however
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ReadonlySetterWrite", "ReadReference")]
    [InlineData("ReadonlySetterWriteElement", "ReadReference")]
    [InlineData("ReadonlySetterCompound", "ReadReference")]
    [InlineData("ReadonlySetterIncrement", "ReadReference")]
    [InlineData("ReadonlySetterDeconstruction", "ReadReference Write")]
    [InlineData("ReadonlySetterCoalesce", "ReadReference")]
    public void Plan_ReadonlySetterOfAnUnchangedReceiver_IsAReadByReference(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // The getter of a compound assignment, ++, -- and ??= runs on the variable and may change it: that use stays a read and
    // a write, except on a readonly variable, where the getter works on a copy; a simple assignment never runs the getter
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadonlySetterMutatingGetterWrite", "ReadReference")]
    [InlineData("ReadonlySetterMutatingGetterCompound", "Update")]
    [InlineData("ReadonlySetterMutatingGetterIncrement", "Update")]
    [InlineData("ReadonlySetterMutatingGetterCoalesce", "Update")]
    [InlineData("ReadonlySetterMutatingGetterCompoundOnIn", "ReadReference")]
    [InlineData("ReadonlySetterMutatingGetterRead", "Update")]
    [InlineData("ReadonlySetterRead", "Read")]
    public void Plan_ReadonlySetterWithAGetterThatChangesTheReceiver_KeepsTheReadAndWriteWhereTheGetterRuns(
        string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A method that takes the receiver by reference reports itself: a readonly method of a readonly location, any
    // method of a writable one
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ReadOnlySpanReadOnlyMethod")]
    [InlineData("InParameterReadOnlyMethod")]
    [InlineData("WritableMutate")]
    public void Plan_ReceiverThatTheCalleeReports_ReportsNothingAtTheCall(string name) =>
        Assert.Equal("", Describe(name));

    // The setter of a property runs only when the getter gives null; an out struct is written field by field
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CoalesceProperty", "Coalesce")]
    [InlineData("CoalesceResult", "Coalesce")]
    [InlineData("FillOut", "Write:out Write:out")]
    public void Plan_PropertyCoalesceAndOutFields_AreReportedAsTheirUseNeeds(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // The value of the whole instance is read where this is used as a value, and not where it only names a field
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ThisAsAValue_IsARead() =>
        Assert.Equal("Read", DescribeMember("ManagedRaceAccessCases.Pair", "Snapshot"));

    // ??= always reads its target and writes it only when it assigns
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_CoalesceAssignmentOfAnElement_IsOneCoalesce() =>
        Assert.Equal("Coalesce", Describe("CoalesceElement"));

    // An out parameter may not be assigned yet, so it is not passed by ref
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_WriteToOutParameter_IsMarkedOutput() => Assert.Equal("Write:out", Describe("OutParameterWrite"));

    // C# checks the element of a simple assignment after its value: a value that writes memory is stored with it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ElementAssignedAValueThatWritesMemory_IsStoredWithTheValue() =>
        Assert.Equal("Write!", Describe("ElementWithWritingValue"));

    // A value that may throw (a division by zero comes before an index out of range) is stored with its element too
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ElementAssignedAValueThatMayThrow_IsStoredWithTheValue() =>
        Assert.Equal("Write!", Describe("ElementWithThrowingValue"));

    // The null-forgiving operator on a target is the location; on a read it leaves the read to its operand
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ForgivingTarget", "Write Write")]
    [InlineData("ForgivingRead", "Read")]
    [InlineData("ForgivingOutTarget", "Write:out Write")]
    [InlineData("ParenthesizedForgivingTarget", "Write Write")]
    [InlineData("ForgivingPropertyTarget", "Write Write")]
    public void Plan_NullForgivingOperator_IsTheLocationWhereItIsAssigned(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A deconstruction names every target before the values: no ordered store
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_DeconstructionOfElements_WritesEachTargetAndReadsEachSource() =>
        Assert.Equal("Write Write Read Read", Describe("SwapElements"));

    // A ref, in or out argument, a ref expression, & and a ref reassignment only name the location; so do the
    // variables of the thread
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("RefReassign")]
    [InlineData("RefArgument")]
    [InlineData("InArgumentWithoutKeyword")]
    [InlineData("AddressOf")]
    [InlineData("RefReturn")]
    [InlineData("LocalStructField")]
    [InlineData("ObjectInitializer")]
    [InlineData("LocalsOnly")]
    [InlineData("InstanceMethodReceiver")]
    [InlineData("RefExtensionReceiver")]
    public void Plan_UseThatNamesTheLocationOnly_ReportsNothing(string name) => Assert.Equal("", Describe(name));

    // The field of a struct that lives in memory is reported through this as well, by its name or with this.
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ReadField", "Read")]
    [InlineData("ReadThisField", "Read")]
    [InlineData("WriteField", "Write")]
    public void Plan_FieldOfThisOfAStruct_IsAccessOfItsLocation(string name, string expected) =>
        Assert.Equal(expected, DescribeMember("ManagedRaceAccessCases.Pair", name));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AddUnused", "Atomic:Add/Value/unused")]
    [InlineData("AddUsed", "Atomic:Add/Value/used")]
    [InlineData("FloatAdd", "Atomic:FloatAdd/Value/unused")]
    [InlineData("Subtract", "Atomic:Add/Value/unused/negated")]
    [InlineData("Reduce", "Atomic:Add/Value/unused")]
    [InlineData("Exchange", "Atomic:Exchange/Value/unused")]
    [InlineData("Minimum", "Atomic:Min/Value/unused")]
    [InlineData("Maximum", "Atomic:MaxUnsigned/Value/unused")]
    [InlineData("MinimumUnsigned", "Atomic:MinUnsigned/Value/unused")]
    [InlineData("MinimumUnsignedLong", "Atomic:MinUnsigned/Value/unused")]
    [InlineData("MaximumUnsignedLong", "Atomic:MaxUnsigned/Value/unused")]
    [InlineData("Increment", "Atomic:IncrementWrap/Value/unused")]
    [InlineData("Decrement", "Atomic:DecrementWrap/Value/unused")]
    [InlineData("And", "Atomic:And/Value/unused")]
    [InlineData("Or", "Atomic:Or/Value/unused")]
    [InlineData("Xor", "Atomic:Xor/Value/unused")]
    [InlineData("CompareSwap", "Atomic:CompareExchange/Compare/used")]
    [InlineData("InterlockedAddUnused", "Atomic:Add/Value/unused")]
    [InlineData("InterlockedIncrementUsed", "Atomic:Add/NoOperand/used")]
    [InlineData("InterlockedDecrementUnused", "Atomic:Add/NoOperand/unused/negated")]
    [InlineData("InterlockedExchangeUsed", "Atomic:Exchange/Value/used")]
    [InlineData("InterlockedOr", "Atomic:Or/Value/unused")]
    [InlineData("InterlockedRead", "Atomic:Load/NoOperand/used")]
    [InlineData("InterlockedReadIn", "Atomic:Load/NoOperand/used")]
    [InlineData("ReturnedDiscardAssignment", "Atomic:Add/NoOperand/used")]
    [InlineData("DiscardStatement", "Atomic:Add/NoOperand/unused")]
    [InlineData("ReorderedAdd", "Atomic:Add/Value/unused")]
    [InlineData("ReorderedCompareExchange", "Atomic:CompareExchange/Compare/unused")]
    [InlineData("ByteExchange", "Atomic:Exchange/Value/unused")]
    [InlineData("ShortCompareExchange", "Atomic:CompareExchange/Compare/unused")]
    [InlineData("NativeIntExchange", "Atomic:Exchange/Value/unused")]
    public void Plan_AtomicCall_HasItsFamilyShapeAndUseOfTheResult(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // Where nothing reads the result: the body of a void lambda or local function, a for incrementor, a parenthesized
    // discard; and where something does: the body of a lambda that returns it
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("VoidLambda", "Atomic:Add/Value/unused")]
    [InlineData("VoidLocalFunction", "Atomic:Add/Value/unused")]
    [InlineData("ForIncrementor", "Atomic:Add/NoOperand/unused")]
    [InlineData("ParenthesizedDiscard", "Atomic:Add/Value/unused")]
    [InlineData("LambdaWithResult", "Atomic:Add/Value/used")]
    public void Plan_AtomicWhereTheResultIsDropped_IsUnused(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // Volatile.Read and Volatile.Write of a location are a plain read and a plain write of it
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("VolatileRead", "Volatile:Read")]
    [InlineData("VolatileReadNamed", "Volatile:Read")]
    [InlineData("VolatileWriteNamed", "Volatile:Write")]
    [InlineData("VolatileWrite", "Volatile:Write")]
    public void Plan_VolatileAccess_IsAReadOrAWrite(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // Every overload of Interlocked, Volatile and the atomics of Gpu is reported, but the ones for objects and type
    // parameters (a kernel holds no object to exchange) and the barriers, which access no location
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_EveryAtomicOverload_IsPlannedExceptTheOnesWithoutALocation()
    {
        var unplanned = new List<string>();
        foreach (var typeName in new[] { "System.Threading.Interlocked", "Kassyi.Curius.Core.Gpu", "System.Threading.Volatile" })
        {
            var type = s_compilation.GetTypeByMetadataName(typeName) ??
                       throw new InvalidOperationException($"Type '{typeName}' not found.");
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                var isAtomic = typeName != "Kassyi.Curius.Core.Gpu" || method.Name.StartsWith("Atomic") ||
                               method.Name == "ReductionAdd";
                if (method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && isAtomic &&
                    ManagedRaceAtomics.Plan(method, usesResult: true) is null &&
                    ManagedRaceAtomics.PlanVolatile(method) is null)
                {
                    unplanned.Add(method.ToDisplayString());
                }
            }
        }

        Assert.Equal(
            new[]
            {
                "System.Threading.Interlocked.Exchange(ref object?, object?)",
                "System.Threading.Interlocked.CompareExchange(ref object?, object?, object?)",
                "System.Threading.Interlocked.MemoryBarrierProcessWide()",
                "System.Threading.Interlocked.Exchange<T>(ref T, T)",
                "System.Threading.Interlocked.CompareExchange<T>(ref T, T, T)",
                "System.Threading.Interlocked.MemoryBarrier()",
                "System.Threading.Volatile.ReadBarrier()",
                "System.Threading.Volatile.WriteBarrier()"
            }.Order(),
            unplanned.Order());
    }

    // The result of a compare-and-swap that is an expression statement, or assigned to a discard, is not used
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("InterlockedCompareExchangeUsed", "Atomic:CompareExchange/Compare/used")]
    [InlineData("InterlockedCompareExchangeUnused", "Atomic:CompareExchange/Compare/unused")]
    [InlineData("InterlockedCompareExchangeDiscarded", "Atomic:CompareExchange/Compare/unused")]
    public void Plan_CompareExchange_IsUnusedForAStatementAndADiscard(string name, string expected) =>
        Assert.Equal(expected, Describe(name));

    // A type of the user's that is named like the atomic type is not one
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Plan_AtomicOfAnotherType_ReportsNothing() => Assert.Equal("", Describe("OtherAtomic"));

    // The use the detector must not check: a property of a struct reads or writes its receiver as a whole, which it
    // cannot tell from a race on a field that the accessor does not touch
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("PropertyRead", "AccessorReceiver")]
    [InlineData("PropertyWrite", "AccessorReceiver")]
    [InlineData("PropertyCompound", "AccessorReceiver")]
    [InlineData("PropertyIncrement", "AccessorReceiver")]
    [InlineData("ForgivingPropertyRead", "AccessorReceiver")]
    [InlineData("ParenthesizedPropertyRead", "AccessorReceiver")]
    // The ref conditional itself is the location (a variable, so its property read is marked); the elements inside it only name it
    [InlineData("RefConditionalPropertyRead", "AccessorReceiver")]
    [InlineData("VolatileFieldRead", "Volatile")]
    [InlineData("VolatileFieldWrite", "Volatile")]
    public void Plan_UseThatIsNotChecked_HasItsMark(string name, string expected) =>
        Assert.Equal(expected, DescribeChecks(name));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ArrayRead")]
    [InlineData("ArrayWrite")]
    [InlineData("FieldOfElementRead")]
    [InlineData("PlainFieldOfVolatileHolder")]
    [InlineData("ForgivingClassPropertyRead")]
    // A cast and ?. make a value: the getter reads a copy of the element, which the whole read describes
    [InlineData("CastPropertyRead")]
    [InlineData("InterfaceCastPropertyRead")]
    [InlineData("ConditionalAccessPropertyRead")]
    public void Plan_PlainAccess_IsChecked(string name) => Assert.Equal("", DescribeChecks(name));

    // A type that holds an anonymous type cannot be written as the type argument of the assignment helper
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("var x = new { A = 1 };", true)]
    [InlineData("var x = new[] { new { A = 1 } };", true)]
    [InlineData("var x = (1, new { A = 1 });", true)]
    [InlineData("var x = new System.Collections.Generic.List<(int, int)[]>();", false)]
    [InlineData("var x = new int[2];", false)]
    public void ContainsAnonymousType_AtAnyDepth_IsFound(string declaration, bool expected)
    {
        var tree = CSharpSyntaxTree.ParseText("class C { void M() { " + declaration + " } }");
        var compilation = CSharpCompilation.Create("AnonymousProbe", [tree], RoslynTestUtility.BaseReferences);
        var model = compilation.GetSemanticModel(tree);
        var variable = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single();
        var local = Assert.IsAssignableFrom<ILocalSymbol>(model.GetDeclaredSymbol(variable));

        Assert.Equal(expected, ManagedRaceAccess.ContainsAnonymousType(local.Type));
    }

    // The indexer and the methods of a struct are device code that reports the fields they touch: the use of the element
    // names the location only, so nothing is reported for the receiver as a whole and nothing needs a mark
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("IndexerRead")]
    [InlineData("IndexerWrite")]
    [InlineData("StructMethodCall")]
    public void Plan_IndexerAndMethodOfAStruct_ReportsAndMarksNothingForTheReceiver(string name)
    {
        Assert.Equal("", Describe(name));
        Assert.Equal("", DescribeChecks(name));
    }

    // Nullable<T>: its fields are private, so safe C# writes only the whole element and a whole-element read cannot be a
    // false report; the read stays checked (the member is not marked as an accessor receiver). Changed on purpose: the
    // members used to be marked
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("NullableValue")]
    [InlineData("NullableHasValue")]
    [InlineData("NullableStructValue")]
    public void Plan_MemberOfANullableElement_IsReadAsAWholeAndChecked(string name)
    {
        Assert.Equal("Read", DescribePlans("ManagedRaceAccessCases.Accesses", name)[0]);
        Assert.Equal("", DescribeChecks(name));
    }

    // An extension property gets its receiver by value (a copy: the whole read is the exact access) or by reference
    // (the accessor reports the fields it reads, so the whole read is not checked)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ExtensionByValueRead", "")]
    [InlineData("ExtensionByReferenceRead", "AccessorReceiver")]
    public void Plan_ExtensionPropertyOfAnElement_IsMarkedOnlyForAReferenceReceiver(string name, string expected) =>
        Assert.Equal(expected, DescribeChecks(name));

    // The numbers of the families are those of the enum of Kassyi.Curius.Core, which the generated code passes
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Family_EveryMember_HasTheValueOfTheCoreEnum()
    {
        var core = Enum.GetValues<ManagedRaceAtomicFamily>().ToDictionary(static f => f.ToString(), static f => (int)f);
        var compiler = Enum.GetValues<RaceAtomicFamily>().ToDictionary(static f => f.ToString(), static f => (int)f);

        Assert.Equal(core.OrderBy(static p => p.Value), compiler.OrderBy(static p => p.Value));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SiteKind_EveryMember_HasTheValueOfTheCoreEnum()
    {
        var core = Enum.GetValues<ManagedRaceAccessKind>().ToDictionary(static f => f.ToString(), static f => (int)f);
        var compiler = Enum.GetValues<RaceSiteKind>().ToDictionary(static f => f.ToString(), static f => (int)f);

        Assert.Equal(core.OrderBy(static p => p.Value), compiler.OrderBy(static p => p.Value));
    }

    // A read through a reference is reported to the table of sites as a read, never as a write
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SiteKind_ReadReference_IsARead() =>
        Assert.Equal(
            RaceSiteKind.Read,
            new RaceLocationPlan(RaceUse.ReadReference, s_compilation.GetSpecialType(SpecialType.System_Int32), false)
                .SiteKind);

    private static string Describe(string name) => DescribeMember("ManagedRaceAccessCases.Accesses", name);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SiteCheck_EveryMember_HasTheValueOfTheCoreEnum()
    {
        var core = Enum.GetValues<ManagedRaceSiteCheck>().ToDictionary(static f => f.ToString(), static f => (int)f);
        var compiler = Enum.GetValues<RaceSiteCheck>().ToDictionary(static f => f.ToString(), static f => (int)f);

        Assert.Equal(core.OrderBy(static p => p.Value), compiler.OrderBy(static p => p.Value));
    }

    // The marks of the plans that the detector does not check, in source order
    private static string DescribeChecks(string name)
    {
        var type = s_compilation.GetTypeByMetadataName("ManagedRaceAccessCases.Accesses") ??
                   throw new InvalidOperationException("Type 'ManagedRaceAccessCases.Accesses' not found.");
        var method = type.GetMembers(name).OfType<IMethodSymbol>().First();
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        var model = s_compilation.GetSemanticModel(declaration.SyntaxTree);
        var marks = new List<string>();
        foreach (var node in (declaration.Body ?? (SyntaxNode?)declaration.ExpressionBody)?.DescendantNodesAndSelf() ?? [])
        {
            if (ManagedRaceAccess.PlanLocation(node, model) is { Check: not RaceSiteCheck.Checked } location)
            {
                marks.Add(location.Check.ToString());
            }
        }

        return string.Join(' ', marks);
    }

    private static string DescribeMember(string typeName, string name) =>
        string.Join(' ', DescribePlans(typeName, name));

    private static List<string> DescribePlans(string typeName, string name)
    {
        var type = s_compilation.GetTypeByMetadataName(typeName) ??
                   throw new InvalidOperationException($"Type '{typeName}' not found.");
        var method = type.GetMembers(name).OfType<IMethodSymbol>().First();
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        var model = s_compilation.GetSemanticModel(declaration.SyntaxTree);
        var plans = new List<string>();
        foreach (var node in (declaration.Body ?? (SyntaxNode?)declaration.ExpressionBody)?.DescendantNodesAndSelf() ?? [])
        {
            if (node is InvocationExpressionSyntax invocation &&
                ManagedRaceAtomics.Plan(invocation, model) is { } atomic)
            {
                plans.Add($"Atomic:{atomic.Family}/{atomic.Shape}/{(atomic.UsesResult ? "used" : "unused")}" +
                          (atomic.NegateOperand ? "/negated" : ""));
            }
            else if (node is InvocationExpressionSyntax volatileCall &&
                     ManagedRaceAtomics.PlanVolatile(volatileCall, model) is { } access)
            {
                plans.Add(access.IsWrite ? "Volatile:Write" : "Volatile:Read");
            }
            else if (ManagedRaceAccess.PlanLocation(node, model) is { } location)
            {
                plans.Add(location switch
                {
                    { IsOutput: true } => "Write:out",
                    { OrderedStore: true } => "Write!",
                    _ => location.Use.ToString()
                });
            }
        }

        return plans;
    }
}
