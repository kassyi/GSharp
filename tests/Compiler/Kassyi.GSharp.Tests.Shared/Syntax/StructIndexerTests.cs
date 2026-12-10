namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An indexer of a struct is a call of its accessor function (<see cref="StructIndexerKernels"/>): C++ has no
/// <c>operator[]</c> on the emitted struct.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public partial class StructIndexerTests
{
    private const int Count = 4;

    static partial void RunManagedPathIfSupported(Action check);

    static partial void RunCSharpPathIfSupported(Action check);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexGridKernel_SingleArgumentGetter_ReadsTheComputedElement()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexGridKernel(output, blockDimX: Count);

        Assert.Equal([10, 11, 12, 13], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexPairKernel_GetAndSet_StoresThroughTheSetter()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexPairKernel(output, blockDimX: Count);

        // pair[0] stays t, pair[1] becomes 7
        Assert.Equal([7, 107, 207, 307], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexTwoArgumentsKernel_PositionalAndNamedArguments_PassesBothToTheirParameters()
    {
        var output = new int[2 * Count];

        StructIndexerKernels.LaunchIndexTwoArgumentsKernel(output, blockDimX: Count);

        // y * Width + x with Width = 10 + t: (x 1, y 2) and (x 3, y 2) given out of order
        Assert.Equal([21, 23, 23, 25, 25, 27, 27, 29], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexOverloadsKernel_UShortIntAndTwoArguments_CallsTheIndexerThatCSharpBinds()
    {
        var output = new int[4 * Count];

        StructIndexerKernels.LaunchIndexOverloadsKernel(output, blockDimX: Count);

        // char and ushort bind this[ushort] (1), int binds this[int] (2), two ints bind this[int, int]
        Assert.Equal([1, 1, 2, 1, 1, 1, 2, 11, 1, 1, 2, 21, 1, 1, 2, 31], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexReadonlyReceiverKernel_GetterThatChangesTheStruct_WorksOnACopy()
    {
        var output = new int[3 * Count];

        StructIndexerKernels.LaunchIndexReadonlyReceiverKernel(output, blockDimX: Count);

        // The getter of an in parameter runs on a copy: both reads see Count = t (the result is (t + 1) * 100 + 1), and the struct keeps it
        Assert.Equal([101, 101, 0, 201, 201, 1, 301, 301, 2, 401, 401, 3], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexOptionalAndNameKernel_OmittedParameterAndIndexerName_UseTheirValues()
    {
        var output = new int[3 * Count];

        StructIndexerKernels.LaunchIndexOptionalAndNameKernel(output, blockDimX: Count);

        // Base + i * step with step 10 omitted and 5 given; V + i * 2 under [IndexerName("Cell")]
        Assert.Equal([10, 5, 4, 11, 6, 5, 12, 7, 6, 13, 8, 7], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexArgumentOrderKernel_ArgumentsThatChangeALocal_AreEvaluatedLeftToRight()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexArgumentOrderKernel(output, blockDimX: Count);

        // x = t, y = t + 1: y * 100 + x
        Assert.Equal([100, 201, 302, 403], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexGetterWritesKernel_GetterThatWritesMemory_IsOrderedWithTheOtherArguments() =>
        OnEveryPath(static () =>
        {
            var data = new int[2 * Count];
            var output = new int[3 * Count];

            StructIndexerKernels.LaunchIndexGetterWritesKernel(data, output, blockDimX: Count);

            // Data[Base + 1] starts at 100 + t. The first argument reads it before the getter adds 1 (the result is
            // (100 + t) * 1000 + t); the call that reads the getter through a function reads the value after the first
            // getter ((101 + t) * 1000 + t), and the getter has run twice at the end (102 + t)
            Assert.Equal([100000, 101000, 102, 101001, 102001, 103, 102002, 103002, 104, 103003, 104003, 105], output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexValueReceiverKernel_ConditionalAndAssignmentReceivers_CallTheGetterOnACopy() =>
        OnEveryPath(static () =>
        {
            var output = new int[6 * Count];

            StructIndexerKernels.LaunchIndexValueReceiverKernel(output, blockDimX: Count);

            // Per thread: (even ? a : b)[1], a.A, b.A, (even ? a : b)[1], (a = b)[1], a.A. The getter increments the
            // A of the struct it is called on, which is a copy of a value, so a.A stays t and b.A stays t + 10
            Assert.Equal(
                [11, 0, 10, 11, 111, 10, 121, 1, 11, 121, 121, 11, 31, 2, 12, 31, 131, 12, 141, 3, 13, 141, 141, 13],
                output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexUnusedFormsKernel_IndexersNoKernelCalls_DoNotStopTheStructFromCompiling() =>
        OnEveryPath(static () =>
        {
            var output = new int[Count];

            StructIndexerKernels.LaunchIndexUnusedFormsKernel(output, blockDimX: Count);

            // An explicit interface implementation, a string argument and an object result are not written as
            // accessor functions of the struct, so the struct compiles with them
            Assert.Equal([1, 4, 7, 10], output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexFieldOfValueReceiverKernel_FieldsOfValues_CallTheGetterOnACopyAndFieldsOfVariablesOnTheVariable() =>
        OnEveryPathAgainstCSharp(static () =>
        {
            var output = new int[8 * Count];

            StructIndexerKernels.LaunchIndexFieldOfValueReceiverKernel(output, blockDimX: Count);

            // Per thread t: (even ? h1 : h2).Inner[1], h1.Inner.A * 100 + h2.Inner.A, h3.Auto[2], h3.Auto.A,
            // x.HAuto.Inner[3], x.HAuto.Inner.A, h1.Inner[1], h1.Inner.A. Only the last getter call has a variable
            // as its receiver, so only h1.Inner.A changes (t to t + 1)
            var expected = new int[8 * Count];
            for (int t = 0; t < Count; t++)
            {
                expected[8 * t] = (t % 2 == 0 ? t + 1 : t + 11) * 10 + 1;
                expected[8 * t + 1] = t * 100 + t + 10;
                expected[8 * t + 2] = (t + 21) * 10 + 2;
                expected[8 * t + 3] = t + 20;
                expected[8 * t + 4] = (t + 31) * 10 + 3;
                expected[8 * t + 5] = t + 30;
                expected[8 * t + 6] = (t + 1) * 10 + 1;
                expected[8 * t + 7] = t + 1;
            }

            Assert.Equal(expected, output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexInlineArrayReceiverKernel_ElementsOfValuesAndVariables_CallTheGetterOnACopyOrOnTheVariable() =>
        OnEveryPathAgainstCSharp(static () =>
        {
            var output = new int[4 * Count];

            StructIndexerKernels.LaunchIndexInlineArrayReceiverKernel(output, blockDimX: Count);

            // Per thread t: (even ? h1 : h2).Buffer[0][1], h1.Buffer[0].A * 100 + h2.Buffer[0].A, h1.Buffer[0][2],
            // h1.Buffer[0].A. Only the read of h1.Buffer[0][2] has a variable as its receiver, so only h1 changes
            var expected = new int[4 * Count];
            for (int t = 0; t < Count; t++)
            {
                expected[4 * t] = (t % 2 == 0 ? t + 1 : t + 11) * 10 + 1;
                expected[4 * t + 1] = t * 100 + t + 10;
                expected[4 * t + 2] = (t + 1) * 10 + 2;
                expected[4 * t + 3] = t + 1;
            }

            Assert.Equal(expected, output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexPointerReceiverKernel_PointerIndirections_CallTheGetterOnTheVariable() =>
        OnEveryPathAgainstCSharp(static () =>
        {
            var output = new int[8 * Count];

            StructIndexerKernels.LaunchIndexPointerReceiverKernel(output, blockDimX: Count);

            // Per thread t: holderPointer->Inner[1], holder.Inner.A, (*holderPointer).Inner[2], holder.Inner.A,
            // (*cellPointer)[1], cell.A, cellPointer[0][1], cell.A. Each receiver is a variable, so each getter
            // call changes it (holder.Inner.A starts at t, cell.A at t + 10)
            var expected = new int[8 * Count];
            for (int t = 0; t < Count; t++)
            {
                expected[8 * t] = (t + 1) * 10 + 1;
                expected[8 * t + 1] = t + 1;
                expected[8 * t + 2] = (t + 2) * 10 + 2;
                expected[8 * t + 3] = t + 2;
                expected[8 * t + 4] = (t + 11) * 10 + 1;
                expected[8 * t + 5] = t + 11;
                expected[8 * t + 6] = (t + 12) * 10 + 1;
                expected[8 * t + 7] = t + 12;
            }

            Assert.Equal(expected, output);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexReadonlySetterInReceiverKernel_ReadonlySetterOnAnInParameter_WritesThePointedArray() =>
        OnEveryPathAgainstCSharp(static () =>
        {
            var data = new int[2 * Count];
            for (var t = 0; t < Count; t++)
            {
                data[2 * t] = t;
            }

            var output = new int[Count];

            StructIndexerKernels.LaunchIndexReadonlySetterInReceiverKernel(data, output, blockDimX: Count);

            // The readonly setter runs on the in parameter and writes Data[Base + 1] = 50 + t; the kernel then reads
            // it back with Data[Base] = t
            Assert.Equal([50, 52, 54, 56], output);
            Assert.Equal([0, 50, 1, 51, 2, 52, 3, 53], data);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexUnusedValueTypesKernel_IndexersOfDeviceLessTypes_DoNotStopTheStructFromCompiling() =>
        OnEveryPathAgainstCSharp(static () =>
        {
            var output = new int[Count];

            StructIndexerKernels.LaunchIndexUnusedValueTypesKernel(output, blockDimX: Count);

            // A decimal or DateTime parameter and a decimal result have no C++ type, so they are not written as
            // accessor functions of the struct, which compiles with them
            Assert.Equal([1, 4, 7, 10], output);
        });

    // The native build of the dialect, the managed path and the kernel's own C# method (the value C# gives) on the CPU
    private static void OnEveryPathAgainstCSharp(Action check)
    {
        OnEveryPath(check);
        RunCSharpPathIfSupported(check);
    }

    // The native build of the dialect, and on the CPU the managed path as well
    private static void OnEveryPath(Action check)
    {
        check();
        RunManagedPathIfSupported(check);
    }
}
