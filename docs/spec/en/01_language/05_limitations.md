---
title: "5. Limitations and Diagnostics"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document outlines the strict limitations imposed on C# code executed within the G# framework and details the diagnostic strategies employed to..."
---

# 5. Limitations and Diagnostics

This document summarizes the C# language constraints enforced inside G# device code (`[GpuKernel]` and `[GpuDeviceFunction]`), dialect differences between CUDA and CPU paths, and how compiler diagnostics report violations.

> [!IMPORTANT]
> **Host vs. Device Boundaries:** G# separates host code (CPU) from device code (`[GpuKernel]` and `[GpuDeviceFunction]`). The restrictions below apply only to device code; standard C# features such as `string`, `System.Linq`, and heap allocations remain available on the host.

## 5.1 Prohibited C# Features inside [GpuKernel]

GPUs have no garbage collector, no runtime type metadata, and no standard .NET heap. For the complete C# 1–15 matrix, see [7. C# Language Feature Support](07_csharp_feature_support.md).

| Feature | Status | Summary & Diagnostics |
| :--- | :--- | :--- |
| **Object Instantiation (`new`)** | Prohibited (classes) | No GPU heap or GC ([GSH0001](../03_bcl_api/diagnostics/GSH0001.md)). Structs, `SharedMemory<T>`, `stackalloc`, constant local arrays, and `[]` are supported. |
| **Strings (`string`)** | Partial | Prohibited as kernel parameters or locals ([GSH0002](../03_bcl_api/diagnostics/GSH0002.md)). Read-only UTF-16 `string` parameters work in `[GpuDeviceFunction]` (`Length`, indexing, `foreach`, `==`, `string.IsNullOrEmpty`). |
| **`decimal`** | Prohibited | No native CUDA type or literal ([GSH0003](../03_bcl_api/diagnostics/GSH0003.md)). Convert to `double` or `float` on the host. |
| **Console I/O (`Console.WriteLine`)** | Prohibited | Standard I/O streams are unavailable on the GPU. Write to a telemetry buffer instead (see [Print Debugging](../04_guides/06_antipatterns_and_best_practices.md#6-print-debugging-the-consolewriteline-trap)). |
| **LINQ (`System.Linq`)** | Prohibited | Uses heap-allocated iterators and delegates ([GSH0008](../03_bcl_api/diagnostics/GSH0008.md)). Use `Kassyi.ZeroAlloc.Linq` (`AsStackEnumerable()`). |
| **`foreach` Loops** | Partial | Heap `IEnumerator` loops are prohibited ([GSH0007](../03_bcl_api/diagnostics/GSH0007.md)). Arrays, `Span<T>`, `ReadOnlySpan<T>`, `[InlineArray]`, and `[GpuDeviceFunction]` iterators ([GSH0070](../03_bcl_api/diagnostics/GSH0070.md)–[GSH0073](../03_bcl_api/diagnostics/GSH0073.md)) are supported. |
| **Virtual Methods & Interfaces** | Prohibited | Dynamic dispatch (v-tables) is unsupported in AOT device code. |
| **`throw`** | Supported (`throw new X(...)`) | Ends the failing thread and rethrows `X` on the host with location and constant message. `throw;`, `throw ex;`, and non-constant messages report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). |
| **`try` / `catch` / `finally`** | Prohibited | Exception unwinding is unsupported on the GPU ([GSH0038](../03_bcl_api/diagnostics/GSH0038.md) / [GSH0003](../03_bcl_api/diagnostics/GSH0003.md)). |
| **Recursion** | Restricted | Limited by small GPU thread stacks. A recursion that runs out of stack throws `InsufficientExecutionStackException` on the CPU paths, unless the stack used between two recursive calls exceeds the margin of the check (at most 64 KiB on the native path): the recursive frame, the non-recursive functions it calls and the `Dispose` calls that run while the exception unwinds count together, so very large locals or a deep chain of calls can run into the end of the stack, which can end the process. Two forms have no check on the managed path: a cycle made only of struct members, and a function that has no managed copy. A lambda that calls itself through a delegate variable has no check on any CPU path. On CUDA a recursion that runs out of stack ends the launch with an illegal address error. `GSharpNativeStackBytes` sizes only the native stacks of the kernels that run on the native stack model; a kernel without a block barrier runs on the OS thread stack (see [Native CPU Barrier Model and Stack Sizing](../02_architecture/01_aot_transpiler.md)). Recursive functions reaching a barrier or warp collective report [GSH0061](../03_bcl_api/diagnostics/GSH0061.md) / [GSH0045](../03_bcl_api/diagnostics/GSH0045.md). |
| **Reflection** | Prohibited | .NET reflection metadata is absent on the GPU. |
| **Generics** | Partial | Closed generic structs are supported. Generic kernels ([GSH0111](../03_bcl_api/diagnostics/GSH0111.md)), generic device functions using type parameters ([GSH0123](../03_bcl_api/diagnostics/GSH0123.md)), and generic iterators ([GSH0070](../03_bcl_api/diagnostics/GSH0070.md)) are rejected. |
| **Delegates & Lambdas** | Partial | Non-capturing and value-capturing lambdas and local functions are supported. Reference-type captures and several delegate patterns are unsupported (see [feature matrix](07_csharp_feature_support.md)). |
| **`switch` Expressions** | Partial | Constant and discard (`_`) arms are supported; `when` and other patterns report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). `ref switch` is not supported by C#. |
| **Expression Bodies, Defaults, `? :`, Braceless `if`** | Supported | Supported across kernels and device functions; an optional argument that is omitted is written as the default value the compiler bound (see [feature matrix](07_csharp_feature_support.md)). |

**Example: Read-only `string` device view**

```csharp
// Execution Context: Device (GPU)
[GpuDeviceFunction]
public static int FirstCodeUnit(string tag) =>
    string.IsNullOrEmpty(tag) ? 0 : tag[0]; // ✅ Read-only UTF-16 string parameter

[GpuKernel]
public static void UseStringView(int[] output)
{
    output[ThreadIndex.X] = FirstCodeUnit("A"); // ✅ Constant string passed to device function
    // string s = "A";                          // ❌ GSH0002: string local in kernel
}
```

**Example: `throw new` vs. `try` / `catch`**

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void ValidateInput(int[] data, int[] output)
{
    int tid = ThreadIndex.X;
    if (data[tid] < 0)
        throw new ArgumentOutOfRangeException(nameof(data), "Negative input."); // ✅ Constant message

    // throw new InvalidOperationException("bad: " + tid); // ❌ GSH0003: non-constant message
    // try { output[tid] = data[tid]; } catch { }          // ❌ GSH0038: try-catch unsupported
    output[tid] = data[tid];
}
```

## 5.2 Dialect Syntax Support

The GPU (CUDA) is the target. The native C++ and managed CPU paths exist to reproduce and verify GPU results; a result produced only on CPU is never treated as authoritative ([Semantics Charter §6.5](06_semantics.md#65-the-cpu-paths)).

| Feature | CUDA | CPU State Machine (Default) | CPU Stack Opt-In |
| :--- | :--- | :--- | :--- |
| **Block barriers (`Gpu.SyncThreads()`)** | Native `__syncthreads()`. | Threads run as state machines yielding at barriers; blocks run via OpenMP on native CPU. | Opt-in via `GSharpNativeBarrierModel=Stack` and `GSharpManagedBarrierModel=Stack`; eligible threads run on their own stack. |
| **Grid barriers (`Gpu.SyncGrid()`)** | Cooperative grid sync. | Runs in grid phases across blocks on both native and managed CPU paths. | Runs in grid phases on per-thread stacks where eligible. |
| **Warp intrinsics (`Warp.*`)** | Native PTX instructions. | Splits the method at each warp operation so lanes exchange values at the same point. | Eligible threads run on their own stacks; lanes exchange values at the same call as in the state machine. |
| **Diagnostic exemptions** | Accepts `GSH0062` and `GSH0121` shapes in CUDA-only builds (with `GSharpExportDeviceCode=false` for device functions). | Enforces all state-machine shape diagnostics below. | Lifts [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) and [GSH0041](../03_bcl_api/diagnostics/GSH0041.md) when both native and managed models are `Stack` and the method runs on stacks. |

Where the GPU leaves the value of `Warp.ActiveMask()` open, both CPU models return one of the values the GPU may return ([Semantics Charter §6.5](06_semantics.md#65-the-cpu-paths)).

Because the CPU state machine cannot split every control-flow shape into resumable states, the following diagnostics apply across dialects (subject to the exemptions in the table above):

- [GSH0037](../03_bcl_api/diagnostics/GSH0037.md): A barrier inside a lambda or local function that CPU dialects cannot split.
- [GSH0039](../03_bcl_api/diagnostics/GSH0039.md): A `ref` variable or `ref struct` (such as `Span<T>`) held across a barrier.
- [GSH0040](../03_bcl_api/diagnostics/GSH0040.md): A `goto` jumping across a barrier.
- [GSH0041](../03_bcl_api/diagnostics/GSH0041.md): A pointer to a local variable or `stackalloc` memory held across a barrier.
- [GSH0061](../03_bcl_api/diagnostics/GSH0061.md): A recursive device function reaching a barrier or warp collective.
- [GSH0062](../03_bcl_api/diagnostics/GSH0062.md): A barrier or warp collective called from a lambda, local function, `switch` arm, `when` clause, `?.`, or right operand of `??`.
- [GSH0120](../03_bcl_api/diagnostics/GSH0120.md): A `goto` jumping into a reconvergence region in a method that reaches `Warp.ActiveMask()`.
- [GSH0121](../03_bcl_api/diagnostics/GSH0121.md): A `goto` targeting an inner chained label (`first: second:`) across a state boundary (temporary).

Other CPU path differences:

- `Gpu.InlinePtx`, mbarrier, WMMA, and `Gpu.ConvertToSharedMemory` have no CPU equivalent: [GSH0054](../03_bcl_api/diagnostics/GSH0054.md) warns and the call fails at run time.
- `Gpu.SmId()` returns `0`, and `Gpu.Clock()` / `Gpu.Clock64()` report monotonic clock nanoseconds rather than SM cycles.
- Two `SharedMemory<T>` declarations on one line share a buffer in managed execution ([GSH0063](../03_bcl_api/diagnostics/GSH0063.md)).
- Exceeding 16 nested thread-dependent branches/loops in a method that reaches `Warp.ActiveMask()` throws `InvalidOperationException` on CPU paths.

## 5.3 Standard Diagnostics and Warnings

Because G# relies on the Roslyn C# compiler before transpilation, standard C# rules still apply.

### 5.3.1 Suppressing Pointer Warnings

Kernels that use raw pointers (such as `int*`) must be marked `unsafe`, and the project must enable `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`.

### 5.3.2 Dereference Warnings (`CS8602`)

Under Nullable Reference Types, raw pointer or array operations may trigger `CS8602`. Suppress locally with `#pragma warning disable CS8602` or configure analyzer rules when nullability is guaranteed by the host launcher.

## 5.4 Custom G# Diagnostics

The `Kassyi.GSharp.Compiler` analyzer and generator pipeline enforces device constraints at compile time using `GSHxxxx` (transpiler/kernel rules), `SLQ0001` (StackLinq depth), and `RS0030` (banned APIs) diagnostics. Diagnostics cover unsupported device syntax and heap allocations, barrier and warp-uniformity rules, struct layout and marshaling, GPU resource disposal, and cross-assembly or `[CudaImport]` interop.

For the full diagnostic table, causes, and Before/After fix examples, see the [Diagnostics Reference Catalog](../03_bcl_api/diagnostics/00_index.md).

## See also

### Language Specification

- [7. C# Language Feature Support in Device Code](07_csharp_feature_support.md)
- [6. Semantics](06_semantics.md)

### BCL API

- [BCL API and Hardware Intrinsics Reference](../03_bcl_api/00_index.md)
- [7. Diagnostics and Exceptions](../03_bcl_api/01_diagnostics_and_exceptions.md)
- [Transpiler and Analyzer Diagnostics (GSHxxxx)](../03_bcl_api/diagnostics/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [The CPU to GPU Paradigm Shift: Anti-Patterns & Best Practices](../04_guides/06_antipatterns_and_best_practices.md)
