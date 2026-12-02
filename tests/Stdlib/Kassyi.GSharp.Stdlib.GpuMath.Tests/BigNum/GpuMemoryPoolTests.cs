namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Release and reuse of pooled device buffers, observed through <see cref="GpuBigUInt.DevicePointer"/>.
/// </summary>
/// <remarks>
/// The pool of <c>DefaultGpuMemoryManager</c> keeps freed buffers per word count in a <c>ConcurrentBag</c>, which hands
/// the buffers added by the same thread back last in, first out. Each test uses its own workspace and a word count
/// (37, 41) that no other allocation in the test uses, so a freed buffer is the next one handed out for that count.
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class GpuMemoryPoolTests : IDisposable
{
    private const int PoolWords = 37;

    private readonly GpuTestWorkspace _testWorkspace;

    public GpuMemoryPoolTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(64, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_ReturnsBufferToPool_RepeatedReuse()
    {
        // A disposed value goes back to the pool and is handed out again, every time (not only the first time).
        // mutant: DefaultGpuMemoryManager.Free `bag.Add(handle.Buffer)` removed
        // mutant: GpuBigUInt.Dispose `MemoryManager.Free(Handle)` removed
        var first = new GpuBigUInt(Workspace, PoolWords);
        var pointer = first.DevicePointer;
        first.Dispose();
        for (var round = 0; round < 3; round++)
        {
            var again = new GpuBigUInt(Workspace, PoolWords);
            Assert.Equal((round, pointer), (round, again.DevicePointer));
            again.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UIntArrayDispose_ReturnsBufferToPool()
    {
        // GpuBigUIntArray.Dispose frees its buffer (Length * WordsPerElement words) into the pool.
        // mutant: GpuBigUIntArray.Dispose `Workspace.MemoryManager.Free(Handle)` removed
        var array = new GpuBigUIntArray(Workspace, PoolWords, 1);
        var pointer = array.DevicePointer;
        array.Dispose();
        for (var round = 0; round < 3; round++)
        {
            var again = new GpuBigUIntArray(Workspace, PoolWords, 1);
            Assert.Equal((round, pointer), (round, again.DevicePointer));
            again.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IntArrayDispose_ReturnsValuesAndSignsToPool()
    {
        // GpuBigIntArray.Dispose frees both its values and its signs. With one word per element both are 37 words,
        // so the next two 37-word allocations get exactly those two buffers.
        // mutant: GpuBigIntArray.Dispose `Values.Dispose()` removed
        // mutant: GpuBigIntArray.Dispose `Signs.Dispose()` removed
        var array = new GpuBigIntArray(Workspace, PoolWords, 1);
        IntPtr[] freed = [array.Values.DevicePointer, array.Signs.DevicePointer];
        array.Dispose();

        using var x = new GpuBigUInt(Workspace, PoolWords);
        using var y = new GpuBigUInt(Workspace, PoolWords);
        Assert.Equal(freed.Order(), new[] { x.DevicePointer, y.DevicePointer }.Order());
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RentTemp_Dispose_ReturnsBufferToPool()
    {
        // A rented buffer is owned: disposing it puts it back into the pool, and RentTemp hands it out again (#631).
        // mutant: GpuWorkspace.RentTemp wraps a borrowed handle (Dispose frees nothing)
        var temp = Workspace.RentTemp(PoolWords);
        Assert.True(temp.OwnsBuffer);
        var pointer = temp.DevicePointer;
        temp.Dispose();
        for (var round = 0; round < 3; round++)
        {
            var again = Workspace.RentTemp(PoolWords);
            Assert.Equal((round, pointer), (round, again.DevicePointer));
            again.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_TwiceOnCopies_DoesNotPoolTwice()
    {
        // GpuBigUInt is a value type: disposing two copies of one value must put its buffer into the pool once,
        // or the next two allocations would share one buffer.
        // mutant: DefaultGpuMemoryManager.Free `!handle.Buffer.TryRetire(...)` -> `handle.Buffer.TryRetire(...)`
        // mutant: DefaultGpuMemoryManager.Free the `return` after a lost TryRetire removed
        var a = new GpuBigUInt(Workspace, PoolWords);
        var b = a;
        var pointer = a.DevicePointer;
        a.Dispose();
        b.Dispose();

        using var x = new GpuBigUInt(Workspace, PoolWords);
        using var y = new GpuBigUInt(Workspace, PoolWords);
        Assert.Equal(pointer, x.DevicePointer);
        Assert.NotEqual(x.DevicePointer, y.DevicePointer);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void BorrowedView_Dispose_DoesNotReleaseOwner()
    {
        // A borrowed value does not own its buffer: disposing it keeps the owner's buffer out of the pool.
        // mutant: GpuBigUInt.Dispose without the `Handle.OwnsBuffer` check
        using var owner = new GpuBigUInt(Workspace, PoolWords);
        var view = owner.Handle.AsBorrowedBigUInt(Workspace);
        Assert.False(view.OwnsBuffer);
        view.Dispose();

        using var other = new GpuBigUInt(Workspace, PoolWords);
        Assert.NotEqual(owner.DevicePointer, other.DevicePointer);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DivideByUInt32_Zero_ThrowsAndReleasesQuotient()
    {
        // The quotient is allocated before the divisor is checked; when the division throws, it goes back to the pool.
        // The dividend is allocated first so that the quotient takes the pooled buffer `pooled`.
        // mutant: GpuBigUInt.DivideByUInt32 `quotient.Dispose()` removed
        using var dividend = new GpuBigUInt(Workspace, new uint[PoolWords]);
        var spare = new GpuBigUInt(Workspace, PoolWords);
        var pooled = spare.DevicePointer;
        spare.Dispose();

        Assert.Throws<DivideByZeroException>(() => dividend.DivideByUInt32(0));

        using var next = new GpuBigUInt(Workspace, PoolWords);
        Assert.Equal(pooled, next.DevicePointer);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FreshAllocation_IsZeroed()
    {
        // A newly allocated value reads as zero even when the driver hands back memory that held other data.
        // FromBigInteger(workspace, 0) relies on this (GpuBigUInt.cs:FromBigInteger).
        // mutant: DefaultGpuMemoryManager.Allocate `provider.ClearMemoryAsync(ptr, numWords, stream)` removed
        var provider = Workspace.Provider;
        var reused = 0;
        foreach (var numWords in new[] { 41, 1024, 1 << 20 })
        {
            var dirty = provider.AllocateMemory(numWords);
            var ones = Enumerable.Repeat(uint.MaxValue, numWords).ToArray();
            provider.CopyHostToDevice(dirty, ones, numWords);
            provider.FreeMemory(dirty);

            // The workspace pool holds no buffer of this size, so the manager allocates from the driver.
            using var fresh = new GpuBigUInt(Workspace, numWords);
            if (fresh.DevicePointer != dirty)
            {
                // The driver gave out another address; that address need not hold the pattern.
                continue;
            }

            reused++;
            Assert.Equal(new uint[numWords], fresh.ToHostArray());
        }

        Skip.If(reused == 0, "The driver never handed back the freed address, so the zero fill was not observed.");
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PooledBuffer_IsZeroedWhenRentedAgain()
    {
        // A buffer that held data reads as zero when the pool hands it out again. The ModInverse, ModPow, reciprocal
        // and inverse square root handlers rely on this and do not clear the buffers they allocate.
        // mutant: DefaultGpuMemoryManager.Free `provider.ClearMemoryAsync(buffer.Pointer, buffer.TotalWords, stream)` removed
        var dirty = new GpuBigUInt(Workspace, Enumerable.Repeat(uint.MaxValue, PoolWords).ToArray());
        var pointer = dirty.DevicePointer;
        dirty.Dispose();

        using var again = Workspace.RentTemp(PoolWords);

        // The same buffer, so the pool path (not a fresh driver allocation) produced it.
        Assert.Equal(pointer, again.DevicePointer);
        Assert.Equal(new uint[PoolWords], again.ToHostArray());
    }
}
