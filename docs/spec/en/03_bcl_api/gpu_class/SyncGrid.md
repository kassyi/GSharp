---
title: "Gpu.SyncGrid Method (G#)"
site: "G# Documentation"
published: "2026-09-26T00:00:00.000Z"
language: "en"
description: "Synchronizes all threads across a cooperative thread grid."
---

## Gpu.SyncGrid Method

## Definition

**Namespace:** `Kassyi.GSharp.Core`  
**Assembly:** `Kassyi.GSharp.Core.dll`

Synchronizes all threads across a cooperative thread grid.

## Overloads

| Name | Description |
| --- | --- |
| [SyncGrid(GridSyncMode)](#syncgridgridsyncmode) | Synchronizes all threads across a cooperative thread grid. |
| [SyncGrid(Action)](#syncgridaction) | Synchronizes all threads across a cooperative thread grid and automatically handles synchronization barriers across the provided block of statements. |

## SyncGrid(GridSyncMode)

Synchronizes all threads across a cooperative thread grid.

```csharp
public static void SyncGrid(GridSyncMode mode = GridSyncMode.Deterministic);
```

#### Parameters

`mode` _GridSyncMode_<br>
What the barrier does after a thread of the launch failed. Must be a compile-time constant ([GSH0012](../diagnostics/GSH0012.md)); a constant that names no member of `GridSyncMode` is [GSH0003](../diagnostics/GSH0003.md).

| Mode | After a thread of the launch failed |
| :--- | :--- |
| `Deterministic` (default) | A block reads the failure signal before it arrives. A grid barrier reached after the failure does not complete, so no thread runs the code after it. |
| `Fast` | A block reads the failure signal after it arrives, which saves about 0.3 µs per barrier (about a quarter of a barrier of a full grid). The arrival of a block of the failing launch can complete the barrier, and the other blocks then run the code after it up to their next grid barrier, mbarrier wait or the end of the kernel, where they leave. |

In both modes, the launch throws the recorded exception and no thread hangs at the barrier; only results written in the extra interval of `Fast` may vary between runs ([Semantics Charter §6.3](../../01_language/06_semantics.md#63-undefined-behavior-is-an-error)). That interval may read unwritten data from the failing block, so a loop whose bound comes from such data can run for a long time before exiting—use `GridSyncMode.Deterministic` when code after the barrier depends on it.

CUDA calls a dedicated barrier for each mode with no run-time branch on the mode. On sm_70 and later, a launch of one block does not wait on the global arrival counter: the block barriers inside the grid barrier already wait for every thread, so it never polls, and in `Deterministic` it does not touch the counter at all (in `Fast` its one add completes the barrier by itself). In a launch of one block, when a thread failed before the barrier, no thread runs the code after it, in both modes. The native CPU and managed paths run cooperative kernels in grid phases and treat both modes identically.

```csharp
Gpu.SyncGrid();                    // Deterministic
Gpu.SyncGrid(GridSyncMode.Fast);   // Fast
```

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown whenever the method itself runs on the host CPU. In a kernel, every dialect replaces the call (managed execution splits the kernel into grid phases at it), so the method body never runs there.

## SyncGrid(Action)

Synchronizes all threads across a cooperative thread grid and automatically handles synchronization barriers across the provided block of statements.

```csharp
public static void SyncGrid(Action body);
```

#### Parameters

`body` _Action_<br>
A delegate or lambda expressing the body to execute with synchronization barriers.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU.

## Remarks

The `Gpu.SyncGrid` method acts as a barrier at which all threads in a cooperative grid must wait before any thread is allowed to proceed. On sm_70 and later it is transpiled to the G# grid barrier of the prelude (`__gsharp_grid_sync();`, or `__gsharp_grid_sync_fast();` for `GridSyncMode.Fast`), which uses the barrier counter of the Cooperative Groups grid workspace; before sm_70 both are `cg::this_grid().sync();`. The barriers that `Gpu.SyncGrid(Action)` inserts are `Deterministic`.

The `Gpu.SyncGrid(Action)` overload requires an inline lambda expression. Passing a delegate variable or method group is a compiler error, [GSH0003](../diagnostics/GSH0003.md).

```csharp
Gpu.SyncGrid(() => { Step1(); Step2(); });   // ✅ inline lambda
Gpu.SyncGrid(body);                          // ❌ delegate variable (GSH0003)
```

`SyncGrid` requires the kernel to be launched as a cooperative kernel. Using it in a non-cooperative kernel is a compiler error, [GSH0030](../diagnostics/GSH0030.md). GSH0030 checks the body of the kernel only. A grid sync that a non-cooperative kernel reaches through a device function is an error at run time on the CPU paths (see [On the CPU Paths](#on-the-cpu-paths)).

Every thread in the grid must execute each `SyncGrid` statement; divergent control flow causes GPU deadlocks. Do not place `SyncGrid` inside a conditional statement (`if`) unless the condition evaluates identically for all threads in the grid. Make sure no thread returns early before it reaches the barrier. A `return` inside a `Gpu.SyncGrid(() => { ... })` body is different: the thread still takes part in the automatic barriers of the body (see [Return in a Body](#return-in-a-body)).

### Runtime Deadlock Traps

While the compiler ensures your kernel is capable of grid synchronization (via `GSH0030`), **you must also ensure that all threads in the grid reach the barrier at runtime**.

**Divergent If Statements**:

```csharp
[GpuKernel(Cooperative = true)]
public static void DivergentIfDeadlock()
{
    // ❌ BAD: Divergent condition. Threads where X != 0 will not reach the barrier, causing a deadlock.
    if (ThreadIndex.X == 0)
    {
        Gpu.SyncGrid();
    }

    // ✅ GOOD: Identical condition for all threads in the grid.
    if (Context.IsGlobalConditionMet)
    {
        Gpu.SyncGrid();
    }
}
```

**Early Returns**:

```csharp
[GpuKernel(Cooperative = true)]
public static void EarlyReturnDeadlock(int[] data)
{
    if (BlockIndex.X * BlockDimension.X + ThreadIndex.X >= data.Length)
    {
        // ❌ BAD: Out-of-bounds threads return early and disappear.
        // They will never reach the SyncGrid below, deadlocking the surviving threads!
        return;
    }

    // Surviving threads wait forever for the early-returned threads.
    Gpu.SyncGrid();
}
```

_To fix the early return deadlock, either ensure `SyncGrid` happens before the early return, or use thread-masking techniques (like `SingleThread`) instead of early returns._

**Barriers After a Return in a Body**:

A `return` in a `Gpu.SyncGrid(() => { ... })` body skips the remaining statements of the body on that thread, but the thread still passes the automatic grid barriers between them (and an explicit `Gpu.SyncGrid();` statement of the body). A barrier inside a skipped statement is different: `Gpu.SyncThreads()`, a warp shuffle, or a call of a device function that reaches one is not reached by the threads that returned. When the condition of the `return` differs between threads, that barrier diverges. Ensuring that does not happen is your responsibility; the compiler does not report it.

```csharp
[GpuKernel(Cooperative = true)]
public static void BarrierAfterDivergentReturn(int[] data)
{
    int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
    Gpu.SyncGrid(() =>
    {
        if (tid % 2 == 0) return;   // Even threads skip the rest of the body
        Gpu.SyncThreads();          // BAD: only the odd threads of the block reach this block barrier
        data[tid] += 1;
    });
}
```

### On the CPU Paths

The CPU paths (the native CPU library and managed execution) run a cooperative kernel in grid phases. In each phase every block runs until all of its threads have reached `Gpu.SyncGrid` or finished, and the next phase starts only when every block has reached the grid sync. A thread therefore reads what the other blocks wrote before the grid sync, as on the GPU, and the result does not depend on the number of host threads. Each block keeps its shared memory across its grid syncs.

Where the GPU would never complete the grid sync, or does not define it, the CPU paths throw `InvalidOperationException`:

| Case | Message |
| :--- | :--- |
| A block finishes while other blocks wait at `Gpu.SyncGrid` (every thread of the block returned before it) | `G#: block (0,0,0) of Kernels.EarlyExitKernel finished while other blocks wait at Gpu.SyncGrid; on the GPU the grid sync never completes` |
| Thread 0 of a block finishes while the other threads of its block wait at `Gpu.SyncGrid` (the GPU's grid sync waits for thread 0 of every block) | `G#: thread (0,0,0) of block (1,0,0) of Kernels.Kernel finished while other threads of its block wait at Gpu.SyncGrid; on the GPU the grid sync never completes` |
| A thread waits at `Gpu.SyncThreads` while another thread of its block waits at `Gpu.SyncGrid` (every CPU path: native, managed and the managed stack model) | `G#: thread (0,0,0) of block (0,0,0) of Kernels.MixedKernel waits at Gpu.SyncThreads at Kernels.cu.cs(13,33) while thread (1,0,0) of its block waits at Gpu.SyncGrid at Kernels.cu.cs(14,9); every thread of a block must wait at the same barrier, or the GPU may never complete the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where Gpu.SyncGrid follows it directly` |
| A kernel that is not `[GpuKernel(Cooperative = true)]` reaches `Gpu.SyncGrid` through a device function | `G#: Gpu.SyncGrid reached in Kernels.Kernel, which is not [GpuKernel(Cooperative = true)]` |

The first two are what the GPU leaves waiting forever; the CPU paths report the block that finished first. Other threads of a block that finish before a grid sync are not checked. The split between `Gpu.SyncThreads` and `Gpu.SyncGrid` is reported for the lowest-numbered block that stops with threads at both, naming the lowest-numbered thread of each kind and the place of its barrier; a thread that has finished is not counted at the block barrier. When a lower block is split and a higher block has a thread 0 that finished, the split is named, and the other way round the finished thread, on every CPU path. The managed stack model knows the place where each thread waits. The native and managed paths that run the kernel as a state machine do not record it: they name the `Gpu.SyncThreads` and the `Gpu.SyncGrid` calls that the kernel reaches (in its own body and in the device functions it calls), as candidates. With one candidate of a kind the thread waits there, so its place is named; with N of a kind the text reads `one of N places, the first <place>`. A device function of another assembly is a candidate at its call, as its export record says that it reaches a barrier but not where; a call of one that reaches a grid sync is a candidate of the block barriers too, after the calls that are known to be one. The error slot of a native launch keeps 511 bytes of a message: when a long kernel name and several places do not leave room for the last sentence of the text (the advice), every path leaves that sentence out.

```csharp
[GpuKernel(Cooperative = true)]
public static void EarlyExitKernel(int[] a)
{
    if (BlockIndex.X == 0)
    {
        return;   // BAD: block 0 never reaches the grid sync; the CPU paths throw, the GPU waits forever
    }

    a[BlockIndex.X] = 1;
    Gpu.SyncGrid();
    a[0] += 1;
}
```

### Automatic Grid Syncs in a Body

When using the delegate-based syntax (`Gpu.SyncGrid(() => { ... })`), the compiler inserts a grid synchronization barrier (`__gsharp_grid_sync();`) between the top-level statements of the body.

> [!IMPORTANT]
> Automatic grid barriers are inserted **only between** consecutive top-level executable statements of the lambda body—never after the final statement, and never inside nested blocks. The exception is the body of a nested `Gpu.SyncGrid(() => { ... })`, which gets barriers between its own statements wherever it is in the kernel body. One that is itself a top-level statement is flattened into the enclosing body (see [Nested Flattening](#nested-flattening)); one inside a uniform loop syncs within each iteration (Example 4). A barrier inside a local function is [GSH0037](../diagnostics/GSH0037.md), also in the body of a nested `Gpu.SyncGrid` there. Prepare variables outside the block to avoid unintended grid stalls.

There is no barrier after the final statement: barriers go strictly **between** consecutive top-level statements. If code outside the block needs all threads to finish the final statement, call `Gpu.SyncGrid();` right after the block (Example 1).

A nested block counts as one statement. This covers a `for` or `if` statement, the body of `Gpu.ForUnroll`, `Gpu.GridStrideLoop`, or `Gpu.SingleThread`, and a local function body. Nothing inside them is synchronized automatically, because divergent loops or branches would deadlock. Place a nested `Gpu.SyncGrid(() => { ... })` inside a uniform loop instead (Example 4).

Every executable statement triggers a barrier. Local variable declarations (`var args = ...;`) and assignments (`args.Buffer = temp;`) are executable statements and trigger interleaved barriers. Prepare parameter structs and locals outside the block, and keep only GPU calls inside (Example 2). Empty statements (including labeled `L: ;`) and local function declarations do not run and add no barrier, and no automatic barrier is placed next to an explicit `Gpu.SyncGrid();`.

Parallel-dependent constructs such as `Gpu.GridStrideLoop` inside a single-thread block trigger [GSH0035](../diagnostics/GSH0035.md) (Example 3).

On the native and managed CPU paths, each barrier ends a state-machine phase and waits for the whole grid before any thread continues (see [On the CPU Paths](#on-the-cpu-paths)). Barriers occur at exactly the same points as on CUDA.

#### Example 1: Terminal Barrier Handling

```csharp
// Hazard: No barrier is emitted after Step2()
Gpu.SyncGrid(() =>
{
    ExecuteStep1();
    ExecuteStep2(); // ❌ __gsharp_grid_sync() is NOT inserted here!
});
// If another kernel or subsequent statement expects Step2 to be fully finished across all blocks,
// threads might diverge or race without an explicit barrier.

// ✅ Recommended Pattern: Explicit trailing sync when downstream logic depends on block completion
Gpu.SyncGrid(() =>
{
    ExecuteStep1();
    ExecuteStep2();
});
Gpu.SyncGrid(); // Explicitly ensures all grid blocks finish Step2() before continuing.
```

#### Example 2: Variable Preparation Outside the Block

```csharp
// ❌ Anti-Pattern: In-block variable mutation introduces unwanted grid syncs
Gpu.SyncGrid(() =>
{
    var args = new TransformArgs { Length = 1024 };
    // __gsharp_grid_sync() is inserted after the local variable declaration!
    ExecuteForwardNtt(args);
    // __gsharp_grid_sync() is inserted after kernel invocation
    args.Buffer = tempBuffer;
    // __gsharp_grid_sync() is inserted after assignment!
    ExecuteInverseNtt(args);
});

// ✅ Best Practice: Prepare variables outside; place only pure GPU invocations inside
var argsFwd = new TransformArgs { Length = 1024, Buffer = mainBuffer };
var argsInv = new TransformArgs { Length = 1024, Buffer = tempBuffer };

Gpu.SyncGrid(() =>
{
    ExecuteForwardNtt(argsFwd);
    ExecuteInverseNtt(argsInv); // Only one clean sync between the two stages
});
```

#### Example 3: Parallel-Dependent Calls (GSH0035 Guard)

```csharp
// ❌ Compiler Error (GSH0035): GridStrideLoop invoked from single-thread context
Gpu.SingleThread(() =>
{
    // GSH0035: Cannot invoke parallel-dependent method from single-thread context
    Gpu.GridStrideLoop(1024, i => data[i] = 0);
});

// ✅ Correct Pattern: Keep parallel-distributed loops outside single-thread blocks
Gpu.SingleThread(() =>
{
    dataLength = ComputeTotalWords();
});
Gpu.SyncGrid();

// Executes across all threads and blocks concurrently
Gpu.GridStrideLoop(dataLength, i =>
{
    data[i] = 0;
});
```

#### Example 4: Synchronizing Inside a Uniform Loop

```csharp
Gpu.SyncGrid(() =>
{
    Prepare();
    for (int k = 0; k < 2; k++) // The same number of iterations on every thread
    {
        // The loop is one statement of the outer body; this body syncs between its own statements
        Gpu.SyncGrid(() =>
        {
            Step1(k);
            Step2(k);
        });
    }
    Finish();
});
```

### Flattening and Nesting

The compiler supports **nested `SyncGrid` blocks by flattening them**. A `Gpu.SyncGrid(() => { ... })` that is a top-level statement of another body (or the expression body of one, `Gpu.SyncGrid(() => Gpu.SyncGrid(() => { ... }))`) adds its statements to the gaps of the enclosing body. Each nested body is still emitted in a scope of its own, so its locals stay its own, as in C#.

### Return in a Body

A `return` in the body ends the body for the thread, as it ends the lambda in C#: the thread runs none of the remaining statements of the body, and the kernel continues after the `Gpu.SyncGrid` call. The thread still takes part in the grid synchronizations of the remaining statements, so a `return` whose condition differs between threads does not deadlock at the automatic barriers.

A `return` in a nested body ends only that body. A `return` in a lambda or a local function inside the body leaves that function, as usual.

A local declared after a `return` stays visible to the statements after it, and so does an `out` variable (`Read(out var x);`). Its initializer does not run on the threads that returned.

Some forms after a `return` are reported as [GSH0003](../diagnostics/GSH0003.md): a `ref`, `scoped` or `using` local, a deconstruction (`var (a, b) = ...`), a pattern variable (`if (x is int v)`) that stays in scope after its statement, and a local of a `SharedMemory<T>`, array-like or iterator type. Anywhere in the body, a `goto` to a label outside its own statement is also reported as GSH0003.

```csharp
[GpuKernel(Cooperative = true)]
public static void ReturnInBody(int[] a, int[] b, int n)
{
    int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
    Gpu.SyncGrid(() =>
    {
        if (tid >= n) return;          // Ends the body for this thread only
        int v = a[tid];                // Not run by the threads that returned
        b[tid] = v + a[(tid + 1) % n]; // The threads that returned still pass the grid sync before this statement
    });
    a[tid] += 1;                       // Runs on every thread
}
```

### Empty Block Elimination (No-op)

If a `SyncGrid` block contains no executable statements, the compiler will completely eliminate it and treat it as a No-op. It will not generate any empty blocks or redundant synchronization barriers in the resulting CUDA C++ code.

## Examples

### Interleaved Statement Barriers

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
Gpu.SyncGrid(() =>
{
    Kernel1();
    Kernel2();
    Kernel3();
});
```

Transpiled CUDA C++ output:

```cpp
{
    Kernel1();
    __gsharp_grid_sync();
    Kernel2();
    __gsharp_grid_sync();
    Kernel3();
    // Note: No synchronization barrier is inserted after the last statement.
}
```

### Nested Flattening

A nested `SyncGrid` structure:

```csharp
Gpu.SyncGrid(() =>
{
    statement1();
    Gpu.SyncGrid(() =>
    {
        statement2();
    });
});
```

Will be transpiled as flattened sequential statements with barriers safely inserted at the boundaries; the nested body keeps a scope of its own:

```cpp
{
    statement1();
    __gsharp_grid_sync();
    {
        statement2();
    }
}
```

### Empty Block Elimination

An empty block generates zero output in C++:

```csharp
Gpu.SyncGrid(() => { }); // No-op
```

## See Also

### BCL API Reference

- [BCL API and Hardware Intrinsics Reference](../00_index.md)
- [SyncThreads](SyncThreads.md)
- [SingleThread](SingleThread.md)
- [GpuKernelAttribute](../attributes/GpuKernelAttribute.md)
- [Diagnostics and Exceptions](../01_diagnostics_and_exceptions.md)

### Transpiler Diagnostics

- [Diagnostic Reference Catalog](../diagnostics/00_index.md)
- [GSH0030: SyncGrid requires a cooperative kernel](../diagnostics/GSH0030.md)
- [GSH0003: Unsupported syntax in GPU kernel](../diagnostics/GSH0003.md)

### Guides

- [Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Warp Primitives and Thread Masking Guide](../../04_guides/01_warp_programming_guide.md)
- [The CPU to GPU Paradigm Shift: Anti-Patterns & Best Practices](../../04_guides/06_antipatterns_and_best_practices.md)
