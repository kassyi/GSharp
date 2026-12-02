#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Expressions;

/// <summary>
/// The integer <c>Where</c> with its element count on the device
/// (#633 (Where keeps the source length, and empty integer Max returns 0)): everything after <c>v.Where(m)</c>
/// equals System.Linq's <c>Where</c> over the same values.
/// </summary>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class WhereDeviceCountTests : IDisposable
{
    private const int Words = 3;

    private readonly GpuTestWorkspace _testWorkspace;
    private readonly List<IDisposable> _owned = [];

    public WhereDeviceCountTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(1024, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose()
    {
        foreach (var owned in _owned)
        {
            owned.Dispose();
        }

        _testWorkspace.Dispose();
    }

    public static TheoryData<string, BigInteger[], BigInteger[], int> SelectionCases() => new()
    {
        // the #633 repro: Count 2, Min 3; a mask from a second vector; a signed predicate; none; all
        { "greater than 2", [3, 1, 5], [], 2 },
        { "mask", [-5, 3, 7, -2], [1, 0, 1, 1], 1 },
        { "negative", [-100, -3, 50], [], 0 },
        { "none", [1, 2, 3], [], 100 },
        { "all", [5, 6, 7], [], -100 },
    };

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(SelectionCases))]
    public void Consumers_AfterWhere_MatchSystemLinq(string name, BigInteger[] values, BigInteger[] mask, int threshold)
    {
        // P: Count / Sum / Max / Min / Any / All / Skip / Take and the public Evaluate after Where equal System.Linq.
        // "mask" selects where mask == 1; the others select v > threshold, except "negative": v < 0.
        // mutant: Where keeps the capacity as its count (the padding is counted)
        var selected = mask.Length > 0
            ? values.Where((_, i) => mask[i] == 1).ToArray()
            : name == "negative" ? values.Where(v => v < 0).ToArray() : values.Where(v => v > threshold).ToArray();
        var array = CreateArray(values);

        IGpuBigIntVectorExpression Filtered() => array.AsVectorizedEnumerable().Where(Predicate(array, values, mask, name, threshold));

        Assert.Equal(new BigInteger(selected.Length), ReadScalar(Filtered().Count()));
        Assert.Equal(selected.Aggregate(BigInteger.Zero, (s, v) => s + v), ReadScalar(Filtered().Sum()));
        if (selected.Length == 0)
        {
            Assert.Throws<InvalidOperationException>(() => Filtered().Max().Evaluate(Workspace));
            Assert.Throws<InvalidOperationException>(() => Filtered().Min().Evaluate(Workspace));
        }
        else
        {
            Assert.Equal(selected.Max(), ReadScalar(Filtered().Max()));
            Assert.Equal(selected.Min(), ReadScalar(Filtered().Min()));
        }

        using var zero = GpuBigUInt.FromBigInteger(Workspace, 0, Words);
        using var scalarZero = new GpuBigInt(zero.AsBorrowed(), false);
        using var any = Filtered().IsGreaterThan(scalarZero).Any();
        using var all = Filtered().IsGreaterThan(scalarZero).All();
        Assert.Equal(selected.Any(v => v > 0), any.Evaluate(Workspace));
        Assert.Equal(selected.All(v => v > 0), all.Evaluate(Workspace));

        Assert.Equal(new BigInteger(selected.Skip(1).Take(1).Count()), ReadScalar(Filtered().Skip(1).Take(1).Count()));

        using var filtered = Filtered();
        Assert.Throws<InvalidOperationException>(() => filtered.Length);
        Assert.Equal(values.Length, filtered.Capacity);
        Assert.Equal(selected, Read(filtered.Evaluate(Workspace)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2047)]
    [InlineData(2048)]
    [InlineData(2049)]
    [InlineData(4097)]
    [InlineData(5000000)]
    public void LongVectors_CountAndSum(int length)
    {
        // One block (2047, 2048) and several (2049, 4097: the total comes from the last level of the block-sum scan;
        // 5 000 000: three levels). Every third element is selected.
        // mutant: the single-block scan without the total; the multi-block scan without passing the total down
        var values = Enumerable.Range(0, length).Select(i => new BigInteger(i)).ToArray();
        var flags = Enumerable.Range(0, length).Select(i => i % 3 == 0 ? 1u : 0u).ToArray();
        var array = CreateArray(values);
        var predicate = Flags(flags);
        var selected = values.Where((_, i) => i % 3 == 0).ToArray();

        Assert.Equal(new BigInteger(selected.Length), ReadScalar(array.AsVectorizedEnumerable().Where(predicate).Count()));
        Assert.Equal(selected.Aggregate(BigInteger.Zero, (s, v) => s + v),
            ReadScalar(array.AsVectorizedEnumerable().Where(Flags(flags)).Sum()));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NestedWhere_ReadsOnlyTheInnerCount()
    {
        // v.Where(p).Where(m): m has the capacity's length, and its flags after the inner count are 1, so a scan that
        // read past the inner count would count padding. The 8 flags are scanned by 4 threads, each reading positions
        // i and i + 4, so the flags past the count sit in both halves.
        // mutant: the scan without globalA < n (or globalB < n)
        BigInteger[] values = [-9, 4, -7, 8, 6, -1, 3, 2];
        uint[] inner = [0, 1, 0, 0, 0, 0, 1, 0]; // 4, 3: the inner count is 2
        uint[] outer = [1, 0, 1, 1, 1, 1, 1, 1]; // position 0 of the inner result: 4 (positions 2-7 are past the count)
        var array = CreateArray(values);
        var innerSelected = values.Where((_, i) => inner[i] == 1).ToArray();
        var expected = innerSelected.Where((_, i) => outer[i] == 1).ToArray();

        IGpuBigIntVectorExpression Nested() => array.AsVectorizedEnumerable().Where(Flags(inner)).Where(Flags(outer));

        Assert.Equal(new BigInteger(expected.Length), ReadScalar(Nested().Count()));
        Assert.Equal(expected.Max(), ReadScalar(Nested().Max()));
        Assert.Equal(expected.Min(), ReadScalar(Nested().Min()));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PredicateValuesOtherThanOne_AreTrue()
    {
        // A flag vector from outside GpuMath may hold any non-zero value for true; the scan counts each as 1.
        // mutant: the scan without the 0/1 normalization (the positions shift)
        BigInteger[] values = [10, 20, 30, 40];
        var array = CreateArray(values);
        uint[] flags = [2, 0, 0xFFFFFFFF, 1];

        using var filtered = array.AsVectorizedEnumerable().Where(Flags(flags));

        Assert.Equal([new BigInteger(10), 30, 40], Read(filtered.Evaluate(Workspace)));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PredicateOfAnotherLength_IsRejected()
    {
        // mutant: the capacity check removed (the scan reads past the predicate)
        var array = CreateArray([1, 2, 3]);
        using var filtered = array.AsVectorizedEnumerable().Where(Flags([1, 0]));

        Assert.Throws<ArgumentException>(() => filtered.Evaluate(Workspace));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Target_IsNotSupported()
    {
        var array = CreateArray([1, 2, 3]);
        using var filtered = array.AsVectorizedEnumerable().Where(Flags([1, 0, 1]));
        using var target = new GpuBigUIntArray(Workspace, 3, Words);

        Assert.Throws<NotSupportedException>(() => filtered.Evaluate(Workspace, targetResult: target));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CountInAGraph_IsCountedAgainOnEveryLaunch()
    {
        // The count of a Where is computed on the device, so a CUDA graph of Where(...).Count() counts again after the
        // input changed (the reason for keeping the count on the device, decision G4).
        // mutant: Count writes the capacity
        var array = CreateArray([-5, 3, -1, 8]);
        using var zero = GpuBigUInt.FromBigInteger(Workspace, 0, Words);
        var negative = array.AsVectorizedEnumerable().IsLessThan(new GpuBigInt(zero, false));
        var count = array.AsVectorizedEnumerable().Where(negative).Count();

        using var graph = count.CompileToGraph(Workspace);
        graph.Execute();
        var first = graph.Result.Value.ToBigInteger();
        Upload(array, [-5, -3, -1, -8]);
        graph.Execute();
        var second = graph.Result.Value.ToBigInteger();

        Assert.Equal((new BigInteger(2), new BigInteger(4)), (first, second));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SumInAGraph_IsNotSupported()
    {
        // A reduction reads its result header back, which a capture cannot record: NotSupportedException with the
        // reason, instead of a CUDA error (until the capture of a device count is supported)
        var array = CreateArray([-5, 3, -1, 8]);
        var sum = array.AsVectorizedEnumerable().Where(Flags([1, 0, 1, 1])).Sum();

        Assert.Throws<NotSupportedException>(() => sum.CompileToGraph(Workspace));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ZipDivideInAGraph_IsNotSupported()
    {
        // ZipDivide reads its zero-divisor check back, which a capture cannot record: NotSupportedException with the
        // reason, instead of a CUDA error; the workspace still works afterwards.
        // mutant: ZeroDivisorCheck.Open without the capture check (a CUDA error from the read inside the capture)
        var array = CreateArray([4, 9, 16, 25]);
        var divisors = CreateArray([2, 3, 4, 5]);
        var count = array.AsVectorizedEnumerable().Where(Flags([1, 0, 1, 1]))
            .ZipDivide(divisors.AsVectorizedEnumerable())
            .Count();

        Assert.Throws<NotSupportedException>(() => count.CompileToGraph(Workspace));

        Assert.Equal(new BigInteger(3), ReadScalar(array.AsVectorizedEnumerable().Where(Flags([1, 0, 1, 1])).Count()));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void HostLoopAfterWhere_InAGraph_ThrowsAndTheWorkspaceStillWorks()
    {
        // SelectSqrt runs a host loop over the elements, so it reads the device count; inside a capture that is the
        // same InvalidOperationException as the public Evaluate, not a CUDA error that invalidates the capture.
        // mutant: DeviceElementCount.Read without the capture check (AggregateException, CudaErrorStreamCaptureUnsupported)
        var array = CreateArray([4, 9, 16, 25]);
        var flags = Flags([1, 0, 1, 1]);
        var count = array.AsVectorizedEnumerable().Where(flags).SelectSqrt().Count();

        Assert.Throws<InvalidOperationException>(() => count.CompileToGraph(Workspace));

        // The workspace is usable afterwards: the same Where counted without a graph
        Assert.Equal(new BigInteger(3), ReadScalar(array.AsVectorizedEnumerable().Where(Flags([1, 0, 1, 1])).Count()));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PublicEvaluate_InACapture_Throws()
    {
        // The public Evaluate of a filtered vector reads the count; inside a capture that is an InvalidOperationException
        var array = CreateArray([1, 2, 3]);
        using var filtered = array.AsVectorizedEnumerable().Where(Flags([1, 0, 1]));
        filtered.Evaluate(Workspace);

        var provider = Workspace.Provider;
        provider.BeginCapture(Workspace.Stream);
        string? error;
        try
        {
            error = EvaluateAndCatch(filtered);
        }
        finally
        {
            provider.DestroyGraph(provider.EndCapture(Workspace.Stream), IntPtr.Zero);
        }

        Assert.Equal(nameof(InvalidOperationException), error);
    }

    private static readonly string[] s_scalarDivisions = ["SelectDivide", "SelectModulo", "SelectDivideByUInt32"];

    public static TheoryData<string> ScalarDivisions() => new(s_scalarDivisions);

    // Flags that select none, and flags that select one element which Skip(1) then drops (a device count with a skip)
    public static TheoryData<string, uint[], int> NoElementSelections()
    {
        var data = new TheoryData<string, uint[], int>();
        foreach (var operation in s_scalarDivisions)
        {
            data.Add(operation, [0, 0, 0], 0);
            data.Add(operation, [0, 1, 0], 1);
        }

        return data;
    }

    // Divisor 3 truncates and leaves remainders; divisor 1 is the identity
    public static TheoryData<string, uint> NonZeroDivisions()
    {
        var data = new TheoryData<string, uint>();
        foreach (var operation in s_scalarDivisions)
        {
            data.Add(operation, 3);
            data.Add(operation, 1);
        }

        return data;
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(NoElementSelections))]
    public void ScalarDivision_ZeroDivisorAfterWhereSelectingNone_MatchesSystemLinq(string operation, uint[] flags,
        int skip)
    {
        // P: System.Linq divides only the elements, so a zero divisor over a Where that selects nothing divides
        // nothing: Count 0, Sum 0 and an empty Evaluate, while the capacity stays 3.
        // mutant: ZeroDivisorCheck.cs:ThrowIfAnyElement `if (count.Read(workspace) == 0)` -> `if (count.Capacity == 0)`
        // input: SelectDivide, SelectModulo (DivideByZeroException from the capacity)
        // mutant: VectorDivByUInt32Expression.cs:EvaluateElements the `if (divisor == 0)` check moved back before the count is read
        // input: SelectDivideByUInt32
        BigInteger[] values = [1, -2, 3];
        var selected = values.Where((_, i) => flags[i] == 1).Skip(skip).ToArray();
        var expected = selected.Select(v => Reference(v, operation, 0)).ToArray();
        var array = CreateArray(values);

        IGpuBigIntVectorExpression Divided() =>
            DivideBy(array.AsVectorizedEnumerable().Where(Flags(flags)).Skip(skip), operation, 0);

        Assert.Equal(new BigInteger(expected.Length), ReadScalar(Divided().Count()));
        Assert.Equal(expected.Aggregate(BigInteger.Zero, (s, v) => s + v), ReadScalar(Divided().Sum()));
        using var divided = Divided();
        Assert.Equal(expected, Read(divided.Evaluate(Workspace)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(ScalarDivisions))]
    public void ScalarDivision_ZeroDivisorAfterWhereSelectingSome_ThrowsDivideByZeroException(string operation)
    {
        // P: a zero divisor throws as soon as one element is divided, as System.Linq does; the only selected element
        // is the middle one, so the count (1) and not the capacity (3) decides.
        // mutant: ZeroDivisorCheck.cs:ThrowIfAnyElement `PendingThrows.RecordOrThrow(0, new DivideByZeroException());` removed
        // input: SelectDivide, SelectModulo (the division is skipped and Sum is 0)
        // mutant: VectorUnaryExpressions.cs:Apply `if (elements > 0)` -> `if (elements > 1)`
        // input: SelectDivideByUInt32
        // equivalent: removing the check at VectorDivByUInt32Expression.cs:EvaluateElements `if (divisor == 0)`; the element
        // division throws the same exception
        BigInteger[] values = [1, -2, 3];
        uint[] flags = [0, 1, 0];
        var array = CreateArray(values);

        Assert.Throws<DivideByZeroException>(
            () => values.Where((_, i) => flags[i] == 1).Select(v => Reference(v, operation, 0)).ToArray());
        using var sum = DivideBy(array.AsVectorizedEnumerable().Where(Flags(flags)), operation, 0).Sum();
        Assert.Throws<DivideByZeroException>(() => sum.Evaluate(Workspace));
        using var divided = DivideBy(array.AsVectorizedEnumerable().Where(Flags(flags)), operation, 0);
        Assert.Throws<DivideByZeroException>(() => divided.Evaluate(Workspace));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ScalarDivisions))]
    public void ScalarDivision_ZeroDivisorOverAnEmptyVector_ReturnsEmptyResult(string operation)
    {
        // P: a vector of capacity 0 has no element to divide: an empty result and Sum 0, as System.Linq.
        // mutant: VectorDivByUInt32Expression.cs:EvaluateElements the `if (divisor == 0)` check moved back before the count is read
        // input: SelectDivideByUInt32 (it threw before the count was known)
        var array = CreateArray([]);
        var expected = Array.Empty<BigInteger>().Select(v => Reference(v, operation, 0)).ToArray();

        Assert.Equal(expected.Aggregate(BigInteger.Zero, (s, v) => s + v),
            ReadScalar(DivideBy(array.AsVectorizedEnumerable(), operation, 0).Sum()));
        using var divided = DivideBy(array.AsVectorizedEnumerable(), operation, 0);
        Assert.Equal(expected, Read(divided.Evaluate(Workspace)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(NonZeroDivisions))]
    public void ScalarDivision_NonZeroDivisorAfterWhere_MatchesSystemLinq(string operation, uint divisor)
    {
        // P: the zero divisor handling leaves the division by a non-zero divisor as it was: the selected elements
        // divided (truncated toward zero, the remainder with the sign of the dividend), as BigInteger.
        // mutant: VectorBinaryScalarExpressions.cs:Apply `DispatchKernel(workspace, operands, (uint)evalCount);` removed
        // input: SelectDivide, SelectModulo (the results are whatever the cache held)
        // mutant: VectorDivByUInt32Expression.cs:EvaluateElements `if (divisor == 0)` -> `if (divisor == 1)`
        // input: SelectDivideByUInt32 by 1 (DivideByZeroException)
        BigInteger[] values = [7, -9, 10, -11, 4];
        uint[] flags = [1, 0, 1, 1, 0];
        var expected = values.Where((_, i) => flags[i] == 1).Select(v => Reference(v, operation, divisor)).ToArray();
        var array = CreateArray(values);

        using var divided = DivideBy(array.AsVectorizedEnumerable().Where(Flags(flags)), operation, divisor);

        Assert.Equal(expected, Read(divided.Evaluate(Workspace)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SelectDivide", 3u)]
    [InlineData("SelectDivide", 0u)]
    [InlineData("SelectModulo", 3u)]
    [InlineData("SelectModulo", 0u)]
    public void ScalarDivisionInAGraph_ZeroTestOfTheScalar_IsNotSupported(string operation, uint divisor)
    {
        // The zero test of a scalar divisor reads the scalar back, which a capture cannot record: NotSupportedException
        // with the reason, instead of a CUDA error that invalidates the capture; the workspace still works afterwards.
        // The zero divisor goes over a Where that selects none, so the warm-up run before the capture divides nothing.
        // mutant: VectorDivScalarExpression.cs:DividesByZero `ThrowIfCapturingScalarTest(workspace)` removed
        // input: SelectDivide (AggregateException, CudaErrorStreamCaptureInvalidated)
        var array = CreateArray([4, 9, 16, 25]);
        uint[] flags = divisor == 0 ? [0, 0, 0, 0] : [1, 0, 1, 1];
        var count = DivideBy(array.AsVectorizedEnumerable().Where(Flags(flags)), operation, divisor).Count();

        Assert.Throws<NotSupportedException>(() => count.CompileToGraph(Workspace));

        Assert.Equal(new BigInteger(3), ReadScalar(array.AsVectorizedEnumerable().Where(Flags([1, 0, 1, 1])).Count()));
    }

    // The scalar division named by the theory data, by a non-negative divisor
    private IGpuBigIntVectorExpression DivideBy(IGpuBigIntVectorExpression source, string operation, uint divisor)
    {
        using var scalar = new GpuBigInt(Keep(GpuBigUInt.FromBigInteger(Workspace, divisor, Words)).AsBorrowed(), false);
        return operation switch
        {
            "SelectDivide" => source.SelectDivide(scalar),
            "SelectModulo" => source.SelectModulo(scalar),
            "SelectDivideByUInt32" => source.SelectDivideByUInt32(divisor),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
    }

    // The same operation on BigInteger: division truncates toward zero, the remainder has the dividend's sign
    private static BigInteger Reference(BigInteger value, string operation, uint divisor) =>
        operation == "SelectModulo" ? BigInteger.Remainder(value, divisor) : BigInteger.Divide(value, divisor);

    // A view cannot be captured by a lambda, so Assert.Throws cannot take the evaluation
    private string? EvaluateAndCatch(IGpuBigIntVectorExpression expression)
    {
        try
        {
            _ = expression.Evaluate(Workspace).Length;
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.GetType().Name;
        }
    }

    private IGpuBoolVectorExpression Predicate(GpuBigIntArray array, BigInteger[] values, BigInteger[] mask,
        string name, int threshold)
    {
        if (mask.Length > 0)
        {
            var maskArray = CreateArray(mask);
            return maskArray.AsVectorizedEnumerable().IsEqualTo(new GpuBigInt(Keep(GpuBigUInt.FromBigInteger(Workspace, 1, Words)), false));
        }

        var scalar = Keep(GpuBigUInt.FromBigInteger(Workspace, BigInteger.Abs(threshold), Words));
        using var signed = new GpuBigInt(scalar.AsBorrowed(), threshold < 0);
        return name == "negative"
            ? array.AsVectorizedEnumerable().IsLessThan(new GpuBigInt(Keep(GpuBigUInt.FromBigInteger(Workspace, 0, Words)), false))
            : array.AsVectorizedEnumerable().IsGreaterThan(signed);
    }

    private GpuBigUInt Keep(GpuBigUInt value)
    {
        _owned.Add(value);
        return value;
    }

    private IGpuBoolVectorExpression Flags(uint[] flags)
    {
        var array = new GpuBigUIntArray(Workspace, flags.Length, 1);
        Workspace.Provider.CopyHostToDevice(array.DevicePointer, flags, flags.Length, Workspace.Stream);
        _owned.Add(array);
        return new FlagsLeaf(array);
    }

    private BigInteger ReadScalar(GpuBigIntExpr expression)
    {
        using var result = expression.Evaluate(Workspace);
        return result.Value.ToBigInteger(result.IsNegative);
    }

    private GpuBigIntArray CreateArray(BigInteger[] values)
    {
        var array = new GpuBigIntArray(Workspace, values.Length, Words);
        _owned.Add(array);
        Upload(array, values);
        return array;
    }

    private void Upload(GpuBigIntArray array, BigInteger[] values)
    {
        var words = new uint[values.Length * Words];
        var signs = new uint[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var magnitude = BigInteger.Abs(values[i]);
            for (var w = 0; w < Words; w++)
            {
                words[i * Words + w] = (uint)((magnitude >> (32 * w)) & uint.MaxValue);
            }

            signs[i] = values[i].Sign < 0 ? 1u : 0u;
        }

        if (values.Length > 0)
        {
            Workspace.Provider.CopyHostToDevice(array.Values.DevicePointer, words, words.Length, Workspace.Stream);
            Workspace.Provider.CopyHostToDevice(array.Signs.DevicePointer, signs, signs.Length, Workspace.Stream);
        }
    }

    private BigInteger[] Read(GpuBigIntArrayView array)
    {
        var words = new uint[array.Length * Words];
        var signs = new uint[array.Length];
        if (array.Length > 0)
        {
            Workspace.Provider.CopyDeviceToHost(words, array.Values.DevicePointer, words.Length, Workspace.Stream);
            Workspace.Provider.CopyDeviceToHost(signs, array.Signs.DevicePointer, signs.Length, Workspace.Stream);
        }

        var result = new BigInteger[array.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var value = BigInteger.Zero;
            for (var w = Words - 1; w >= 0; w--)
            {
                value = (value << 32) | words[i * Words + w];
            }

            result[i] = signs[i] != 0 ? -value : value;
        }

        return result;
    }

    // A flag vector as a caller outside GpuMath would implement it: any non-zero value is true
    private sealed class FlagsLeaf(GpuBigUIntArray flags) : IGpuBoolVectorExpression
    {
        public int Length => flags.Length;

        public GpuBigUIntArrayView Evaluate(GpuWorkspace workspace) => flags;

        public void Dispose()
        {
            // The flags belong to the test
        }
    }
}
