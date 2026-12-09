using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using Kassyi.GSharp.Compiler.Transpiler.Managed;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;
using Kassyi.GSharp.Runtime;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// The managed fallback hands every thread of a block a span into the block's shared memory. A region must never move
/// for a later declaration, and a repeated request with a larger count grows the region and keeps its contents.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryRegionManagedTests : TranspilerTestBase
{
    private static readonly Action<Action> s_runManaged = RunManaged;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void LaterDeclaration_ManagedExecution_KeepsEarlierBuffer() =>
        SharedMemoryRegionScenarios.LaterDeclarationKeepsEarlierBuffer(s_runManaged);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void MixedElementTypes_ManagedExecution_KeepTheirOwnValues() =>
        SharedMemoryRegionScenarios.MixedElementTypes(s_runManaged);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GrowingDeclaration_ManagedExecution_KeepsLargerCount() =>
        SharedMemoryRegionScenarios.GrowingDeclaration(s_runManaged);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Allocate_HeldSpan_SurvivesLaterDeclarations()
    {
        WithBlock(() =>
        {
            var held = ManagedGpuContext.AllocateSharedMemory<int>(100UL, 4);
            held[0] = 7;

            // Enough declarations to outgrow any buffer that is resized on demand
            for (ulong key = 101UL; key < 141UL; key++)
            {
                ManagedGpuContext.AllocateSharedMemory<long>(key, 64)[0] = (long)key;
            }

            Assert.Equal(7, held[0]);
            held[1] = 8;
            Assert.Equal(8, ManagedGpuContext.AllocateSharedMemory<int>(100UL, 4)[1]);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_SmallerRepeatedRequest_ReturnsPrefixOfSameRegion()
    {
        WithBlock(() =>
        {
            var full = ManagedGpuContext.AllocateSharedMemory<int>(200UL, 8);
            full[7] = 3;

            var prefix = ManagedGpuContext.AllocateSharedMemory<int>(200UL, 4);
            Assert.Equal(4, prefix.Length);
            prefix[0] = 11;

            Assert.Equal(11, full[0]);
            Assert.Equal(3, ManagedGpuContext.AllocateSharedMemory<int>(200UL, 8)[7]);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_SameKeyWithDifferentElementType_GetsSeparateRegion()
    {
        WithBlock(() =>
        {
            // One generic device function, two instantiations: CUDA gives each its own __shared__ array
            ManagedGpuContext.AllocateSharedMemory<int>(300UL, 4)[0] = 7;
            ManagedGpuContext.AllocateSharedMemory<float>(300UL, 4)[0] = 1.5f;

            Assert.Equal(7, ManagedGpuContext.AllocateSharedMemory<int>(300UL, 4)[0]);
            Assert.Equal(1.5f, ManagedGpuContext.AllocateSharedMemory<float>(300UL, 4)[0]);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_NewGrid_ForgetsRegionSizes()
    {
        WithBlock(() =>
        {
            ManagedGpuContext.AllocateSharedMemory<int>(400UL, 4);

            // The grid before it has ended, as it does in a launch
            ManagedGpuContext.EndGrid();
            ManagedGpuContext.InitializeGrid(1);
            var larger = ManagedGpuContext.AllocateSharedMemory<int>(400UL, 16);

            Assert.Equal(16, larger.Length);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_NewGrid_ReusesLargeEnoughBuffer()
    {
        WithBlock(() =>
        {
            var first = ManagedGpuContext.AllocateSharedMemory<int>(450UL, 16);

            // The grid before it has ended, as it does in a launch
            ManagedGpuContext.EndGrid();
            ManagedGpuContext.InitializeGrid(1);
            var second = ManagedGpuContext.AllocateSharedMemory<int>(450UL, 4);

            Assert.Equal(4, second.Length);
            Assert.True(Unsafe.AreSame(ref MemoryMarshal.GetReference(first), ref MemoryMarshal.GetReference(second)));
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_LargerRepeatedRequest_GrowsAndKeepsContents()
    {
        WithBlock(() =>
        {
            ManagedGpuContext.AllocateSharedMemory<int>(500UL, 4)[3] = 99;
            ManagedGpuContext.AllocateSharedMemory<int>(501UL, 4)[0] = 5;

            var grown = ManagedGpuContext.AllocateSharedMemory<int>(500UL, 8);
            grown[7] = 42;

            Assert.Equal(8, grown.Length);
            Assert.Equal(99, grown[3]);
            Assert.Equal(42, ManagedGpuContext.AllocateSharedMemory<int>(500UL, 8)[7]);
            Assert.Equal(5, ManagedGpuContext.AllocateSharedMemory<int>(501UL, 4)[0]);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_LargerRequestWithinReusedBuffer_GrowsInPlace()
    {
        WithBlock(() =>
        {
            ManagedGpuContext.AllocateSharedMemory<int>(600UL, 16);

            // The grid before it has ended, as it does in a launch
            ManagedGpuContext.EndGrid();
            ManagedGpuContext.InitializeGrid(1);
            var small = ManagedGpuContext.AllocateSharedMemory<int>(600UL, 4);
            small[0] = 13;
            var grown = ManagedGpuContext.AllocateSharedMemory<int>(600UL, 16);

            // The buffer kept from the previous grid already fits, so the region does not move
            Assert.Equal(16, grown.Length);
            Assert.True(Unsafe.AreSame(ref MemoryMarshal.GetReference(small), ref MemoryMarshal.GetReference(grown)));
            Assert.Equal(13, grown[0]);
        });
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("", 0, "", 12638153115695167455UL)]
    [InlineData("a.cs", 10, "M", 5490221886580183845UL)]
    [InlineData("P:/src/Kernels.cu.cs", 42, "ReduceKernel", 6238177414468702278UL)]
    [InlineData("\u65e5\u672c.cs", int.MaxValue, "\u30e1\u30bd\u30c3\u30c9", 1140269122134921303UL)]
    [InlineData("x.cs", -1, "M", 10450852572731352005UL)]
    public void Declaration_SiteKey_IsPinnedFnv1A64(string path, int line, string member, ulong siteKey)
    {
#pragma warning disable GSH0018 // Unit test of ManagedGpuContext 64-bit FNV-1a site-key parity via SharedMemory<T>(size, path, line, member)
        // The key is shared with the compiler's 64-bit key space; pin its exact value.
        WithBlock(() =>
        {
            var byCaller = new SharedMemory<int>(4, path, line, member);
            byCaller[0] = 9;

            Assert.Equal(9, new SharedMemory<int>(4, siteKey)[0]);
            Assert.Equal(0, new SharedMemory<int>(4, path, unchecked(line + 1), member)[0]);
        });
#pragma warning restore GSH0018
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("SomeFile.cs", 1)]
    [InlineData("P:/path/to/MyKernel.cu.cs", 100)]
    [InlineData("\u65e5\u672c.cs", 999)]
    [InlineData("", 0)]
    public void TypeKeyedSiteKey_Computation_MatchesCompilerComputation(string path, int line)
    {
#pragma warning disable GSH0018 // Unit test comparing TypeKeyedSharedMemoryCollector.ComputeSiteKey against SharedMemory<T> managed lookup
        var compilerKey = TypeKeyedSharedMemoryCollector.ComputeSiteKey(path, line);
        WithBlock(() =>
        {
            var smemByCaller = new SharedMemory<int>(4, path, line, ".ctor");
            smemByCaller[0] = 777;

            var smemByKey = new SharedMemory<int>(4, compilerKey);
            Assert.Equal(777, smemByKey[0]);
        });
#pragma warning restore GSH0018
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RegisterTypeKeyedSites_Registration_EnablesTypeKeySaltOnlyForRegisteredSites()
    {
#pragma warning disable GSH0018 // Unit test of ManagedGpuContext.RegisterTypeKeyedSites and BeginTypeKeyScope/EndTypeKeyScope
        const string filePath = "TestTypeKeyedRegistration.cs";
        const int registeredLine = 42;
        const int unregisteredLine = 43;

        var registeredKey = TypeKeyedSharedMemoryCollector.ComputeSiteKey(filePath, registeredLine);
        ManagedGpuContext.RegisterTypeKeyedSites([registeredKey]);

        WithBlock(() =>
        {
            // Outside scope: both use raw keys
            var smemReg0 = new SharedMemory<int>(4, filePath, registeredLine, ".ctor");
            smemReg0[0] = 111;
            var smemUnreg0 = new SharedMemory<int>(4, filePath, unregisteredLine, ".ctor");
            smemUnreg0[0] = 222;

            // Inside scope: registered site gets salted, unregistered site does not
            var salt = ManagedGpuContext.BeginTypeKeyScope<int>();
            try
            {
                var smemRegScoped = new SharedMemory<int>(4, filePath, registeredLine, ".ctor");
                // Salted: gets a fresh slot, initial value 0
                Assert.Equal(0, smemRegScoped[0]);

                var smemUnregScoped = new SharedMemory<int>(4, filePath, unregisteredLine, ".ctor");
                // Unsalted: sees the same shared slot (222)
                Assert.Equal(222, smemUnregScoped[0]);
            }
            finally
            {
                ManagedGpuContext.EndTypeKeyScope(salt, 0);
            }
        });
#pragma warning restore GSH0018
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefIndexer_WriteThroughRef_IsVisibleOnSubsequentReads()
    {
        var output = new int[2];
        RunManaged(() => SharedMemoryRegionManagedKernels.LaunchRefIndexerWriteThroughKernel(output));
        Assert.Equal([77, 123], output);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Allocate_OnFreshThreadAfterInitOnCaller_ThrowsInvalidOperation()
    {
        RunOnFreshThread(() =>
        {
            try
            {
                ManagedThreadContext.Set(new GpuThreadContext(0, 0, 0, 0, 0, 0, 32, 1, 1, 1, 1, 1));
                ManagedGpuContext.InitializeGrid(1);
                ManagedGpuContext.AllocateSharedMemory<int>(800UL, 4)[0] = 42;

                RunOnFreshThread(() =>
                {
                    try
                    {
                        ManagedThreadContext.Set(new GpuThreadContext(0, 0, 0, 0, 0, 0, 32, 1, 1, 1, 1, 1));
                        var ex = Assert.Throws<InvalidOperationException>(() =>
                            ManagedGpuContext.AllocateSharedMemory<int>(800UL, 4));
                        Assert.Contains("Grid not initialized", ex.Message, StringComparison.Ordinal);
                    }
                    finally
                    {
                        ManagedThreadContext.Clear();
                    }
                });
            }
            finally
            {
                ManagedGpuContext.EndGrid();
                ManagedThreadContext.Clear();
            }
        });
    }

    private static void WithBlock(Action body) => RunOnFreshThread(() =>
    {
        try
        {
            ManagedThreadContext.Set(new GpuThreadContext(0, 0, 0, 0, 0, 0, 32, 1, 1, 1, 1, 1));
            ManagedGpuContext.InitializeGrid(1);
            body();
        }
        finally
        {
            ManagedThreadContext.Clear();
        }
    });

    private static void RunManaged(Action launch) => RunOnFreshThread(() =>
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            launch();
        }
    });

    // The block buffer lives in thread-static state and is kept between launches. A fresh thread starts without one, so
    // the first declarations must grow it, which is what the regression needs.
    private static void RunOnFreshThread(Action body)
    {
        var failures = new ConcurrentQueue<Exception>();
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                failures.Enqueue(ex);
            }
        });
        thread.Start();
        thread.Join();

        if (failures.TryDequeue(out var failure))
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
