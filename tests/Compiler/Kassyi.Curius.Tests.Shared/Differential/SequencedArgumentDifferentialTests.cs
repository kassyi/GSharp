#nullable enable
using System;
using K = Kassyi.Curius.Tests.Shared.Differential.SequencedArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The value that each form of argument has when the arguments of a call keep the C# order, on the managed, native and
/// CUDA paths. The oracle is the C# of the kernel, and every value is also checked against the number the C# definition
/// gives, written in the comment of its case.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class SequencedArgumentDifferentialTests
{
    // C#: i + 1 is 6, i++ yields 5; MaxOf returns the 6: 6 + 3
    internal static readonly DifferentialCase s_returnedTemporary = Create(
        nameof(K.ReturnedTemporaryKernel),
        values: [(5, 9), (-4, 0)],
        launch: static (b, s) => K.LaunchReturnedTemporaryKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: 6 of (6, 5) and 12 of (12, 5): 6 * 100 + 12
    internal static readonly DifferentialCase s_returnedTemporaries = Create(
        nameof(K.ReturnedTemporariesKernel),
        values: [(5, 612), (0, 107)],
        launch: static (b, s) => K.LaunchReturnedTemporariesKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the 100 is the largest of 6, 5 and 100: 100 + 3; 201 of 201, 200 and 100: 201 + 3
    internal static readonly DifferentialCase s_returnedConstant = Create(
        nameof(K.ReturnedConstantKernel),
        values: [(5, 103), (200, 204)],
        launch: static (b, s) => K.LaunchReturnedConstantKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the omitted argument is the default 100, the largest of 6, 5 and 100: 100 + 3; 201 + 3
    internal static readonly DifferentialCase s_returnedDefault = Create(
        nameof(K.ReturnedDefaultKernel),
        values: [(5, 103), (200, 204)],
        launch: static (b, s) => K.LaunchReturnedDefaultKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: both long temporaries hold 5: 5 + 3
    internal static readonly DifferentialCase s_returnedConversion = Create(
        nameof(K.ReturnedConversionKernel),
        values: [(5, 8), (-4, -1)],
        launch: static (b, s) => K.LaunchReturnedConversionKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i and i++ are equal, so a is selected: a = 1 + 5 and b = 2
    internal static readonly DifferentialCase s_returnedVariable = Create(
        nameof(K.ReturnedVariableKernel),
        values: [(5, 62), (-4, 62)],
        launch: static (b, s) => K.LaunchReturnedVariableKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: c = 1, a = 2, b = 2 in the written order
    internal static readonly DifferentialCase s_namedArguments = Create(
        nameof(K.NamedArgumentsKernel),
        values: [(1, 221), (3, 443)],
        launch: static (b, s) => K.LaunchNamedArgumentsKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the struct is copied with X = 5 before Bump makes it 15: 5 * 100 + 15
    internal static readonly DifferentialCase s_structCopy = Create(
        nameof(K.StructCopyKernel),
        values: [(5, 515), (0, 10)],
        launch: static (b, s) => K.LaunchStructCopyKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i is the variable itself, i++ yields 5 and leaves 6: 6 + 5
    internal static readonly DifferentialCase s_variable = Create(
        nameof(K.VariableKernel),
        values: [(5, 11), (0, 1)],
        launch: static (b, s) => K.LaunchVariableKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: values[0] = x and values[1] = x + 1
    internal static readonly DifferentialCase s_stackArray = Create(
        nameof(K.StackArrayKernel),
        values: [(5, 56), (0, 1)],
        launch: static (b, s) => K.LaunchStackArrayKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: p++ yields the address of values[0], p is then that of values[1]
    internal static readonly DifferentialCase s_pointer = Create(
        nameof(K.PointerKernel),
        values: [(5, 56), (0, 1)],
        launch: static (b, s) => K.LaunchPointerKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the receiver is read before i++: 5 * 10 + 5
    internal static readonly DifferentialCase s_valueReceiver = Create(
        nameof(K.ValueReceiverKernel),
        values: [(5, 55), (0, 0)],
        launch: static (b, s) => K.LaunchValueReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the receiver 6 is the larger one: 6 + 3
    internal static readonly DifferentialCase s_returnedReceiver = Create(
        nameof(K.ReturnedReceiverKernel),
        values: [(5, 9), (-4, 0)],
        launch: static (b, s) => K.LaunchReturnedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the sum of (x + j) * (j + 1) for j = 0 to 9 is 330 + 55 x
    internal static readonly DifferentialCase s_manyArguments = Create(
        nameof(K.ManyArgumentsKernel),
        values: [(0, 330), (1, 385)],
        launch: static (b, s) => K.LaunchManyArgumentsKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i is 5 and i++ yields 5
    internal static readonly DifferentialCase s_nullLiteral = Create(
        nameof(K.NullLiteralKernel),
        values: [(5, 55), (0, 0)],
        launch: static (b, s) => K.LaunchNullLiteralKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i is 5 and i++ yields 5
    internal static readonly DifferentialCase s_delegate = Create(
        nameof(K.DelegateKernel),
        values: [(5, 55), (0, 0)],
        launch: static (b, s) => K.LaunchDelegateKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the property is read as 5 before Assign makes it 9
    internal static readonly DifferentialCase s_property = Create(
        nameof(K.PropertyKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchPropertyKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of the property, 5, which the callee does not change: 5 * 10 + 9
    internal static readonly DifferentialCase s_propertyWrittenByCallee = Create(
        nameof(K.PropertyWrittenByCalleeKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchPropertyWrittenByCalleeKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of i, 5, which the callee does not change: 5 * 10 + 9
    internal static readonly DifferentialCase s_castWrittenByCallee = Create(
        nameof(K.CastWrittenByCalleeKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchCastWrittenByCalleeKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of i, 5, which the callee does not change: 1 + 5 * 10 + 9
    internal static readonly DifferentialCase s_castToUnalignedReceiver = Create(
        nameof(K.CastToUnalignedReceiverKernel),
        values: [(5, 60), (0, 10)],
        launch: static (b, s) => K.LaunchCastToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i! is the variable, 9 once the callee assigned it: 1 + 9 * 10 + 9
    internal static readonly DifferentialCase s_suppressedToUnalignedReceiver = Create(
        nameof(K.SuppressedToUnalignedReceiverKernel),
        values: [(5, 100), (0, 100)],
        launch: static (b, s) => K.LaunchSuppressedToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: in i! is the variable, 9 once the callee assigned it: 1 + 9 * 10 + 9
    internal static readonly DifferentialCase s_inSuppressedToUnalignedReceiver = Create(
        nameof(K.InSuppressedToUnalignedReceiverKernel),
        values: [(5, 100), (0, 100)],
        launch: static (b, s) => K.LaunchInSuppressedToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: pair!.X is the variable, 9 once the callee assigned it: 1 + 9 * 10 + 9
    internal static readonly DifferentialCase s_memberOfSuppressedToUnalignedReceiver = Create(
        nameof(K.MemberOfSuppressedToUnalignedReceiverKernel),
        values: [(5, 100), (0, 100)],
        launch: static (b, s) => K.LaunchMemberOfSuppressedToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i! is the variable, 9 once the callee assigned it: 1 + 9 * 10 + 9
    internal static readonly DifferentialCase s_nullableSuppressedToUnalignedReceiver = Create(
        nameof(K.NullableSuppressedToUnalignedReceiverKernel),
        values: [(5, 100), (0, 100)],
        launch: static (b, s) => K.LaunchNullableSuppressedToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: field is the variable, 9 once the callee assigned it: 1 + 9 * 10 + 9
    internal static readonly DifferentialCase s_fieldKeywordToUnalignedReceiver = Create(
        nameof(K.FieldKeywordToUnalignedReceiverKernel),
        values: [(5, 100), (0, 100)],
        launch: static (b, s) => K.LaunchFieldKeywordToUnalignedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: (int)i! is a copy of i, which the callee does not change: 5 * 10 + 9
    internal static readonly DifferentialCase s_castOfSuppressedWrittenByCallee = Create(
        nameof(K.CastOfSuppressedWrittenByCalleeKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchCastOfSuppressedWrittenByCalleeKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: ((int)i)! is a copy of i, which the callee does not change: 5 * 10 + 9
    internal static readonly DifferentialCase s_suppressedCastWrittenByCallee = Create(
        nameof(K.SuppressedCastWrittenByCalleeKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchSuppressedCastWrittenByCalleeKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a = 5, then ref i! makes i 6, so b = 6 and c = 6
    internal static readonly DifferentialCase s_suppressedWrittenByArgument = Create(
        nameof(K.SuppressedWrittenByArgumentKernel),
        values: [(5, 566), (0, 11)],
        launch: static (b, s) => K.LaunchSuppressedWrittenByArgumentKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: 1 + 9 * 10 + 9 = 100, returned and kept in the receiver
    internal static readonly DifferentialCase s_unalignedSuppressedReceiver = Create(
        nameof(K.UnalignedSuppressedReceiverKernel),
        values: [(5, 100100), (0, 100100)],
        launch: static (b, s) => K.LaunchUnalignedSuppressedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: as above
    internal static readonly DifferentialCase s_unalignedReceiverOfSuppressedHolder = Create(
        nameof(K.UnalignedReceiverOfSuppressedHolderKernel),
        values: [(5, 100100), (0, 100100)],
        launch: static (b, s) => K.LaunchUnalignedReceiverOfSuppressedHolderKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the getter makes Y 6, returned and kept in the receiver
    internal static readonly DifferentialCase s_getterOfUnalignedSuppressedReceiver = Create(
        nameof(K.GetterOfUnalignedSuppressedReceiverKernel),
        values: [(5, 606), (0, 101)],
        launch: static (b, s) => K.LaunchGetterOfUnalignedSuppressedReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a = 5, then the getter makes Count 6, so b = 6 and c = 6
    internal static readonly DifferentialCase s_suppressedGetterWritesArgument = Create(
        nameof(K.SuppressedGetterWritesArgumentKernel),
        values: [(5, 566), (0, 11)],
        launch: static (b, s) => K.LaunchSuppressedGetterWritesArgumentKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of n, 5, which the callee does not change: 5 * 10 + 9
    internal static readonly DifferentialCase s_convertedWrittenByCallee = Create(
        nameof(K.ConvertedWrittenByCalleeKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchConvertedWrittenByCalleeKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of x, which the callee's write to holder does not change: x * 100 + 1 * 10 + 2
    internal static readonly DifferentialCase s_inlineArrayPropertyElementSequenced = Create(
        nameof(K.InlineArrayPropertyElementSequencedKernel),
        values: [(5, 512), (0, 12)],
        launch: static (b, s) => K.LaunchInlineArrayPropertyElementSequencedKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: as above, in a call whose arguments need no order: x * 100 + 12
    internal static readonly DifferentialCase s_inlineArrayPropertyElement = Create(
        nameof(K.InlineArrayPropertyElementKernel),
        values: [(5, 512), (0, 12)],
        launch: static (b, s) => K.LaunchInlineArrayPropertyElementKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: ref names o[0] itself, so the callee's store stays: x * 10 + 1
    internal static readonly DifferentialCase s_refElementOfConditionalArray = Create(
        nameof(K.RefElementOfConditionalArrayKernel),
        values: [(5, 51), (0, 1)],
        launch: static (b, s) => K.LaunchRefElementOfConditionalArrayKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: in names o[0], which the callee sets to 9 before reading it: 9 * 100 + 2
    internal static readonly DifferentialCase s_inElementOfConditionalArray = Create(
        nameof(K.InElementOfConditionalArrayKernel),
        values: [(5, 902), (0, 902)],
        launch: static (b, s) => K.LaunchInElementOfConditionalArrayKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: as above; i++ yields 2 and ref o[i - 3] is o[0]: 9 * 100 + 2
    internal static readonly DifferentialCase s_inElementOfConditionalArraySequenced = Create(
        nameof(K.InElementOfConditionalArraySequencedKernel),
        values: [(5, 902), (0, 902)],
        launch: static (b, s) => K.LaunchInElementOfConditionalArraySequencedKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the in parameter is a copy of the property, 5: 5 * 10 + 9
    internal static readonly DifferentialCase s_packedProperty = Create(
        nameof(K.PackedPropertyKernel),
        values: [(5, 59), (0, 9)],
        launch: static (b, s) => K.LaunchPackedPropertyKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_delegateInParameter = Create(
        nameof(K.DelegateWithInParameterKernel),
        values: [(5, 6576), (2, 3243)],
        launch: static (b, s) => K.LaunchDelegateWithInParameterKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_delegateInValue = Create(
        nameof(K.DelegateWithInParameterTakesValueKernel),
        values: [(5, 6375), (0, 1370)],
        launch: static (b, s) => K.LaunchDelegateWithInParameterTakesValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_delegateRefReadonly = Create(
        nameof(K.DelegateWithRefReadonlyParameterKernel),
        values: [(5, 65), (0, 10)],
        launch: static (b, s) => K.LaunchDelegateWithRefReadonlyParameterKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: next(5) = 6, then i++ gives 5
    internal static readonly DifferentialCase s_delegateArgument = Create(
        nameof(K.DelegateArgumentKernel),
        values: [(5, 65), (0, 10)],
        launch: static (b, s) => K.LaunchDelegateArgumentKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: 5 is selected before i++ runs; x = 0 selects 3
    internal static readonly DifferentialCase s_conditional = Create(
        nameof(K.ConditionalKernel),
        values: [(5, 55), (0, 30)],
        launch: static (b, s) => K.LaunchConditionalKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: second = 5, first = 6
    internal static readonly DifferentialCase s_constructor = Create(
        nameof(K.ConstructorKernel),
        values: [(5, 65), (0, 10)],
        launch: static (b, s) => K.LaunchConstructorKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: Second = 5, First = 6
    internal static readonly DifferentialCase s_record = Create(
        nameof(K.RecordKernel),
        values: [(5, 65), (0, 10)],
        launch: static (b, s) => K.LaunchRecordKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: i++ yields 5 and i is then 6
    internal static readonly DifferentialCase s_outVariable = Create(
        nameof(K.OutVariableKernel),
        values: [(5, 56), (0, 1)],
        launch: static (b, s) => K.LaunchOutVariableKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: (byte)(5 + 256) is 5, the mode is 4 and i++ yields 5
    internal static readonly DifferentialCase s_narrow = Create(
        nameof(K.NarrowKernel),
        values: [(5, 545), (2, 212)],
        launch: static (b, s) => K.LaunchNarrowKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    public void Call_ReferenceToATemporaryReturned_ReadsTheTemporary() =>
        DifferentialRunner.Run(s_returnedTemporary);

    [SkippableFact]
    public void Call_TwoReferencesToTemporariesReturned_ReadsBothTemporaries() =>
        DifferentialRunner.Run(s_returnedTemporaries);

    [SkippableFact]
    public void Call_ReferenceToAConstantReturned_ReadsTheConstant() =>
        DifferentialRunner.Run(s_returnedConstant);

    [SkippableFact]
    public void Call_ReferenceToAnOmittedArgumentReturned_ReadsTheDefault() =>
        DifferentialRunner.Run(s_returnedDefault);

    [SkippableFact]
    public void Call_ReferenceToAConvertedTemporaryReturned_ReadsTheTemporary() =>
        DifferentialRunner.Run(s_returnedConversion);

    [SkippableFact]
    public void Call_ReferenceToAVariableReturned_WritesTheVariable() =>
        DifferentialRunner.Run(s_returnedVariable);

    [SkippableFact]
    public void Call_NamedArgumentsInAnotherOrder_EvaluatesAsWritten() =>
        DifferentialRunner.Run(s_namedArguments);

    [SkippableFact]
    public void Call_StructArgumentWrittenByALaterOne_PassesTheOldValue() =>
        DifferentialRunner.Run(s_structCopy);

    [SkippableFact]
    public void Call_VariableWrittenByALaterArgument_PassesTheVariable() =>
        DifferentialRunner.Run(s_variable);

    [SkippableFact]
    public void Call_StackArrayArgument_PassesTheArray() =>
        DifferentialRunner.Run(s_stackArray);

    [SkippableFact]
    public void Call_PointerAdvancedByAnArgument_PassesBothAddresses() =>
        DifferentialRunner.Run(s_pointer);

    [SkippableFact]
    public void ExtensionCall_ReceiverWrittenByAnArgument_PassesTheOldValue() =>
        DifferentialRunner.Run(s_valueReceiver);

    [SkippableFact]
    public void ExtensionCall_ReferenceToATemporaryReceiverReturned_ReadsTheTemporary() =>
        DifferentialRunner.Run(s_returnedReceiver);

    [SkippableFact]
    public void Call_TenArguments_EvaluatesFromLeftToRight() =>
        DifferentialRunner.Run(s_manyArguments);

    [SkippableFact]
    public void Call_NullLiteralArgument_PassesNull() =>
        DifferentialRunner.Run(s_nullLiteral);

    [SkippableFact]
    public void DelegateCall_VariableWrittenByAnArgument_PassesTheOldValue() =>
        DifferentialRunner.Run(s_delegate);

    [SkippableFact]
    public void Call_PropertyPassedByIn_PassesTheOldValue() =>
        DifferentialRunner.Run(s_property);

    [SkippableFact]
    public void Call_PropertyPassedByInAndWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_propertyWrittenByCallee);

    [SkippableFact]
    public void Call_SameTypeCastPassedByInAndWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_castWrittenByCallee);

    [SkippableFact]
    public void Call_SameTypeCastPassedByInToAnUnalignedReceiver_PassesACopy() =>
        DifferentialRunner.Run(s_castToUnalignedReceiver);

    [SkippableFact]
    public void Call_SuppressedVariablePassedByInToAnUnalignedReceiver_PassesTheVariable() =>
        DifferentialRunner.Run(s_suppressedToUnalignedReceiver);

    [SkippableFact]
    public void Call_SuppressedVariableWrittenWithInToAnUnalignedReceiver_PassesTheVariable() =>
        DifferentialRunner.Run(s_inSuppressedToUnalignedReceiver);

    [SkippableFact]
    public void Call_MemberOfASuppressedVariableToAnUnalignedReceiver_PassesTheVariable() =>
        DifferentialRunner.Run(s_memberOfSuppressedToUnalignedReceiver);

    [SkippableFact]
    public void Call_SuppressedNullablePassedByInToAnUnalignedReceiver_PassesTheVariable() =>
        DifferentialRunner.Run(s_nullableSuppressedToUnalignedReceiver);

    [SkippableFact]
    public void Call_FieldKeywordPassedByInToAnUnalignedReceiver_PassesTheVariable() =>
        DifferentialRunner.Run(s_fieldKeywordToUnalignedReceiver);

    [SkippableFact]
    public void Call_CastOfASuppressedVariableWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_castOfSuppressedWrittenByCallee);

    [SkippableFact]
    public void Call_SuppressedCastWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_suppressedCastWrittenByCallee);

    [SkippableFact]
    public void Call_SuppressedVariableWrittenByAnArgument_KeepsTheOrder() =>
        DifferentialRunner.Run(s_suppressedWrittenByArgument);

    [SkippableFact]
    public void Call_SuppressedUnalignedReceiver_StoresTheChange() =>
        DifferentialRunner.Run(s_unalignedSuppressedReceiver);

    [SkippableFact]
    public void Call_UnalignedReceiverInASuppressedVariable_StoresTheChange() =>
        DifferentialRunner.Run(s_unalignedReceiverOfSuppressedHolder);

    [SkippableFact]
    public void Getter_SuppressedUnalignedReceiver_StoresTheChange() =>
        DifferentialRunner.Run(s_getterOfUnalignedSuppressedReceiver);

    [SkippableFact]
    public void Call_SuppressedGetterThatWritesAnArgument_KeepsTheOrder() =>
        DifferentialRunner.Run(s_suppressedGetterWritesArgument);

    [SkippableFact]
    public void Call_ConvertedVariablePassedByInAndWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_convertedWrittenByCallee);

    [SkippableFact]
    public void Call_InlineArrayPropertyElementPassedByInBesideAnIncrement_PassesACopy() =>
        DifferentialRunner.Run(s_inlineArrayPropertyElementSequenced);

    [SkippableFact]
    public void Call_InlineArrayPropertyElementPassedByIn_PassesACopy() =>
        DifferentialRunner.Run(s_inlineArrayPropertyElement);

    [SkippableFact]
    public void Call_ElementOfConditionalArrayPassedByRef_KeepsTheStore() =>
        DifferentialRunner.Run(s_refElementOfConditionalArray);

    [SkippableFact]
    public void Call_ElementOfConditionalArrayPassedByIn_PassesTheVariable() =>
        DifferentialRunner.Run(s_inElementOfConditionalArray);

    [SkippableFact]
    public void Call_ElementOfConditionalArrayPassedByInBesideAnIncrement_PassesTheVariable() =>
        DifferentialRunner.Run(s_inElementOfConditionalArraySequenced);

    [SkippableFact]
    public void Call_PackedPropertyPassedByIn_PassesACopy() =>
        DifferentialRunner.Run(s_packedProperty);

    [SkippableFact]
    public void Call_DelegatePassedByValue_PassesTheDelegate() =>
        DifferentialRunner.Run(s_delegateArgument);

    [SkippableFact]
    public void Call_DelegateWithInParameterAndIncrement_EvaluatesAsWritten() =>
        DifferentialRunner.Run(s_delegateInParameter);

    [SkippableFact]
    public void Call_DelegateWithInParameterOfValue_PassesTheValue() =>
        DifferentialRunner.Run(s_delegateInValue);

    [SkippableFact]
    public void Call_DelegateWithRefReadonlyParameter_PassesTheVariable() =>
        DifferentialRunner.Run(s_delegateRefReadonly);

    [SkippableFact]
    public void Call_ConditionalPassedByIn_PassesTheOldValue() =>
        DifferentialRunner.Run(s_conditional);

    [SkippableFact]
    public void Creation_NamedArgumentsInAnotherOrder_EvaluatesAsWritten() =>
        DifferentialRunner.Run(s_constructor);

    [SkippableFact]
    public void RecordCreation_NamedArgumentsInAnotherOrder_EvaluatesAsWritten() =>
        DifferentialRunner.Run(s_record);

    [SkippableFact]
    public void Call_OutVariableBetweenArguments_StoresTheResult() =>
        DifferentialRunner.Run(s_outVariable);

    [SkippableFact]
    public void Call_NarrowedAndEnumArguments_PassesTheOldValues() =>
        DifferentialRunner.Run(s_narrow);

    // One thread; seed n passes values[n].X, and o[0] must be values[n].Expected
    private static DifferentialCase Create(
        string kernel,
        (int X, int Expected)[] values,
        Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0, 1],
            Inputs = (rng, _) => new DiffBuffers()
                .Out<int>("o", 1, OutputPolicy.Exact)
                .In("expected", new[] { values[rng.Seed].Expected }, OutputPolicy.Exact, readOnly: true)
                .InScalar("x", values[rng.Seed].X),
            Launch = launch,
            OracleIsLaunch = true,
            Verify = static (b, _) => b.Get<int>("o")[0] == b.Get<int>("expected")[0]
                ? PropertyResult.Passed
                : PropertyResult.Failed($"o[0] is {b.Get<int>("o")[0]}, C# gives {b.Get<int>("expected")[0]}"),
        };
}
