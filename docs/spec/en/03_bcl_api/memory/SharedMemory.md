---
title: "SharedMemory<T> Struct (Curius)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Provides high-speed, on-chip block-local memory allocations."
---

## SharedMemory<T> Struct

## Definition

**Namespace:** `Kassyi.Curius.Core`  
**Assembly:** `Kassyi.Curius.Core.dll`

Provides high-speed, on-chip block-local memory allocations.

```csharp
public readonly ref struct SharedMemory<T> where T : unmanaged
```

## Constructors

| Name | Description |
| --- | --- |
| SharedMemory(int, string, int, string) | Declares static or dynamic shared memory with the specified element capacity. |

## Properties

| Name | Description |
| --- | --- |
| Item[int] | Gets a reference to the element at the specified index. |

## SharedMemory(int, string, int, string)

Declares static or dynamic shared memory with the specified element capacity.

```csharp
public SharedMemory(int size, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = 0,
    [CallerMemberName] string callerMemberName = "");
```

#### Parameters

`size` _int_<br>
The number of elements allocated in shared memory.

`callerFilePath` _string_<br>
The file of the declaration, filled in by the compiler. Do not pass it.

`callerLineNumber` _int_<br>
The line of the declaration, filled in by the compiler. Do not pass it.

`callerMemberName` _string_<br>
The method of the declaration, filled in by the compiler. Do not pass it.

> [!NOTE]
> A `SharedMemory<T>` needs an element count. The parameterless constructor is obsolete as an error, so `new SharedMemory<int>()` and the target-typed `new()` are compile errors (CS0619); calling it anyway throws `InvalidOperationException`. `default` cannot be blocked by the language: `SharedMemory<int> s = default;` and `default(SharedMemory<int>)` are reported as [CURI0003](../diagnostics/CURI0003.md), because shared memory has no size until it is declared with a count.

> [!NOTE]
> More constructors, `SharedMemory(int size, ulong siteKey)` and the ones that also take the place of a dynamic declaration, are hidden from IntelliSense. The Curius compiler uses them in the code it generates for managed execution; do not call them directly.

## Item[int]

Gets a reference to the element at the specified zero-based index in shared memory. The reference can be read, written, or passed as a `ref` argument (for example `Gpu.AtomicAdd(ref cache[0], 1)`).

```csharp
public ref T this[int index] { get; }
```

#### Parameters

`index` _int_<br>
The zero-based element offset.

#### Property Value

`ref T`<br>
A reference to the element at the specified index.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated natively on the host CPU outside of the runtime execution scope. Does not throw when executed via the Curius CPU Emulation Context for testing.

## Examples

### Static Allocation

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using Kassyi.Curius.Core;

// Execution Context: Curius Kernel (GPU)

try {
    // Declares block-local shared memory cache
    var cache = new SharedMemory<float>(256);
    
    // Assigning elements evaluates index and throws on CPU
    cache[0] = 3.14f;
    Console.WriteLine($"Shared memory set. Value: {cache[0]}");
} catch (GpuOnlyException) {
    Console.WriteLine("SharedMemory<T> allocations and accesses can only be executed on the GPU.");
}
```

## Remarks

Maps to `__shared__` memory in CUDA. Shared memory is dramatically faster than global memory and acts as a user-managed L1 cache for the Thread Block.

### One Buffer per Declaration per Block

Each `new SharedMemory<T>(n)` expression in the source is **one buffer per thread block**, exactly like a CUDA `__shared__` variable, which has static storage. This holds in every dialect (CUDA, CPU, managed). Every thread of the block that reaches the declaration sees the same buffer.

A `[GpuDeviceFunction]` that declares shared memory has **one** buffer for that declaration, however many places call it. Two calls of the function, from the same call site or from different ones, read and write the same memory. Different declarations never share memory, even when a kernel and the device function it calls each declare one.

```csharp
[GpuDeviceFunction]
public static int Exchange(int value)
{
    var box = new SharedMemory<int>(256);   // one buffer per block for this line, shared by all callers
    box[ThreadIndex.X] = value;
    Gpu.SyncThreads();
    return box[(ThreadIndex.X + 1) % BlockDimension.X];
}

[GpuKernel]
public static void ExchangeKernel(int[] data)
{
    var tile = new SharedMemory<int>(256);  // a separate buffer: another declaration
    tile[ThreadIndex.X] = data[ThreadIndex.X];
    data[ThreadIndex.X] = Exchange(tile[ThreadIndex.X]) + Exchange(1);  // both calls use the buffer of 'box'
}
```

A declaration in a member of a generic struct (a constructor, a property or indexer accessor, a conversion operator, or `operator true` / `operator false`) is one buffer per **closed** struct type, as the member function of a C++ class template has one `__shared__` variable per specialization. A struct nested in a generic one (`Outer<byte>.Inner`) counts too. The native CPU path and managed execution give each closed type its own buffer as CUDA does:

```csharp
public struct Cell<T> where T : unmanaged
{
    // One buffer per block for Cell<byte>, another for Cell<short>
    public int Slot => CellFunctions.Read(new SharedMemory<int>(32));
}

public static partial class CellFunctions
{
    [GpuDeviceFunction]
    public static int Read(SharedMemory<int> box) => box[ThreadIndex.X];
}
```

The rule covers static declarations. A dynamic declaration (a count that is not a C# constant) in a `static` `[GpuDeviceFunction]` is one region per declaration, whichever closed type runs it (see [Dynamic Shared Memory](#dynamic-shared-memory)); a constructor or accessor of a generic struct cannot hold one on CUDA (CURI0003). A `static` `[GpuDeviceFunction]` of a generic struct is emitted once for the struct definition, so its declarations are one buffer for all closed types in every dialect.

Managed execution selects the buffer by entering the key scope of the closed struct around each use that a kernel or a device function makes of such a member: a property, an indexer, a constructor, an object initializer, a `with` expression, a deconstruction, and a conversion or a truth test (`if (cell)`, `cell ? a : b`, `while (cell)`) that C# runs on the value of an expression. A use inside another use takes the scope of its own closed type.

The other members of a struct run as ordinary C# there and keep the scope of their caller. Only an accessor, a constructor, a conversion or a truth operator that uses its own closed type is in the right scope. Every other use, and the uses that no one scope can serve (the elements of a `foreach`, the conversions of a compound assignment, the items of a spread element, the test of the left operand of `&&` and `||`, and a conversion whose result is a `ref struct`), are reported as [CURI0128](../diagnostics/CURI0128.md).

The CPU and managed dialects allocate shared memory at run time, not statically. To keep one buffer per declaration, the compiler gives every declaration a **site key**: a 64-bit FNV-1a hash of the declaring method's documentation comment ID and the declaration's ordinal. The native CPU runtime looks up buffers by site key. The managed runtime looks up static buffers by site key and element type. For generic device functions, the key comes from the generic definition (see [Generic device functions](#generic-device-functions)).

Under managed execution, each static declaration gets its own buffer, while dynamic declarations share one `sharedMemBytes` array placed by the CUDA rules. Regions never move, so an existing `SharedMemory<T>` stays valid as other threads declare more shared memory. A dynamic declaration grows in place only when it is the last region placed (see [Growing a declaration](#growing-a-declaration)).

Managed execution runs barrier-free device functions as ordinary C#, without rewriting them. It identifies each declaration there by `[CallerFilePath]`, `[CallerLineNumber]`, and `[CallerMemberName]`. So two `SharedMemory<T>` declarations on the same line (in one method, or in overloads of the same name) share a buffer and trigger [CURI0063](../diagnostics/CURI0063.md): put each declaration on its own line. Managed mode also treats such declarations as static (not placed in or checked against `sharedMemBytes`), whereas native CPU and CUDA check them normally.

### Dynamic Shared Memory

A declaration whose count is a C# constant (`new SharedMemory<float>(256)`, or a `const` field) is **static**: on CUDA it becomes `__shared__ T name[N]`, its size is fixed at compile time, and [CURI0013](../diagnostics/CURI0013.md) warns above 32 KB. A constant count of 0 declares empty shared memory, like `new int[0]` (CUDA, which has no array of 0 elements, declares one element that C# cannot reach); a negative constant count is an error, [CURI0117](../diagnostics/CURI0117.md), as C# rejects an array of a negative constant size. Any other count (a parameter, `BlockDimension.X`, a non-constant expression) makes the declaration **dynamic**. Dynamic declarations live in the dynamic shared memory of the launch, whose size the host passes as `sharedMemBytes`:

```csharp
// TileKernel declares two dynamic SharedMemory<float>(n) with n = 256: two 1024-byte regions, each starting at a
// multiple of 16 bytes
Kernels.LaunchTileKernel(data, n, blockDimX: 256, sharedMemBytes: 2 * 256 * sizeof(float));
```

#### Placement

On CUDA the compiler carves every dynamic declaration out of the one dynamic buffer of the launch. The rules of [One Buffer per Declaration per Block](#one-buffer-per-declaration-per-block) hold for dynamic declarations in every dialect (rule 1 below); rules 2 to 4 describe how CUDA places them:

1. **One region per declaration per block.** A declaration reached again (a second call of the device function, another caller, a loop, recursion) returns the same region.
2. **On CUDA, placed in the order a thread first reaches each declaration.** The first dynamic declaration a thread reaches starts at offset 0; each one it reaches later for the first time starts after the end of the previous one. The order is the run-time order, not the order in the source: a region in a device function is placed where the thread is when it first calls that function.
3. **On CUDA, aligned to 16 bytes.** Each region starts at a multiple of `max(alignof(T), 16)` bytes, and the dynamic buffer itself is 16-byte aligned.
4. **Device functions.** A dynamic declaration in a `[GpuDeviceFunction]` is placed in the same buffer as those of the kernel that calls it, and never overlaps them.

With the alignment of rule 3, `cp.async` (`Gpu.CopyAsync`) and 16-byte vector loads and stores are aligned for every element of a 16-byte type. Static declarations are not part of the dynamic buffer and do not count toward `sharedMemBytes`. Under rule 4, a device function called from two kernels is placed independently in each kernel's launch.

The other dialects place regions differently, so a layout computed for CUDA does not describe them.

The CPU (native) runtime keeps one table per block. The first thread of the block to reach a dynamic declaration places its region with the CUDA arithmetic (rules 2 and 3), in a buffer of exactly `sharedMemBytes`. So a launch that CUDA rejects for its size fails on the CPU too. Static declarations get a buffer each, are not counted in `sharedMemBytes`, and have no limit of size or number on the CPU.

Managed execution places the dynamic declarations like the native CPU path: one array of `sharedMemBytes` per block, with the CUDA arithmetic. A static declaration gets an array of its own.

On CUDA, each thread keeps a region table with one slot per reachable dynamic declaration (ordered by site key), populated in run-time order. Any device function that reaches a dynamic declaration receives this table as a hidden last parameter.

Because of that hidden parameter, such a device function cannot be passed as a delegate (`Func<int, int> f = Scratch;`) or called from a struct member (method, computed property, or operator). The compiler reports [CURI0003](../diagnostics/CURI0003.md) in every dialect; call it directly from a kernel, another device function, or a local function/lambda inside one.

#### Computing `sharedMemBytes`

Because of the alignment, the size is **not** the sum of `n * sizeof(T)`. Walk the dynamic declarations in the order a thread first reaches them:

```text
offset = 0
for each dynamic declaration, in the order first reached:
    offset = align_up(offset, max(alignof(T), 16))
    offset = offset + n * sizeof(T)
sharedMemBytes >= offset
```

For example, two declarations of 3 `int` each need **28** bytes, not 24: the first region takes bytes 0 to 11, and the second starts at 16 and ends at 28. A kernel that passed the packed sum (24) traps on CUDA. When every element type is aligned to 16 bytes or less, `Σ (n_i * sizeof(T_i) + 15)` is always enough. A declaration that is reached with several counts needs its largest count.

The same calculation in C#, for the host code that launches the kernel:

```csharp
static int AlignUp(int offset, int alignment) => (offset + alignment - 1) / alignment * alignment;

int n = 3;
int bytes = 0;
bytes = AlignUp(bytes, 16) + n * sizeof(int); // first declaration:  0 .. 12
bytes = AlignUp(bytes, 16) + n * sizeof(int); // second declaration: 16 .. 28
Console.WriteLine(bytes); // 28
```

#### Size limit per block

On CUDA a block can use 48 KB of shared memory (static plus dynamic) on every GPU, and more on GPUs that allow it once the kernel opts in (99 KB on sm_86 and sm_89, 163 KB on sm_80, 227 KB on sm_90). The `sharedMemBytes` of the launch is the request: when it is larger than what the kernel currently allows, the CUDA launcher (also the launcher of a `[CudaImport]` kernel) opts the kernel in to the device maximum (`cuFuncSetAttribute(CU_FUNC_ATTRIBUTE_MAX_DYNAMIC_SHARED_SIZE_BYTES)`). It does this once per kernel, so later launches make no extra driver call. The opt-in only permits the memory the launch asks for; it adds no work or synchronization and does not change the results.

GPUs of compute capability 10.7 have a third, oversized configuration of up to 327 KB per block, at the cost of an L1 cache of 8 KB while the kernel runs. A kernel uses it only when it is declared with `[GpuKernel(AllowOversizedSharedMemory = true)]` and a launch asks for more than 227 KB; see [AllowOversizedSharedMemory](../attributes/GpuKernelAttribute.md#allowoversizedsharedmemory).

When the static shared memory of the kernel plus `sharedMemBytes` is more than the device allows per block, the CUDA launcher throws `ArgumentOutOfRangeException` (`ParamName` `sharedMemBytes`) before the launch, naming the kernel, the requested bytes, the limit and the driver error:

```text
Curius: sharedMemBytes 101377 plus 0 bytes of static shared memory exceeds the 101376 bytes of shared memory per block of this GPU (sm_86); the GPU rejects the launch with CUDA_ERROR_INVALID_VALUE (Kernels.TileKernel).
```

The CPU paths (native, managed and C# execution, and the C# execution of a CUDA build) check `sharedMemBytes` plus the static shared memory of the kernel (taken as 0 for now) against the smallest opt-in limit over the target GPUs from `CuriusTargetArchitectures` ([§1.5.1](../../02_architecture/01_aot_transpiler.md#151-target-gpu-architectures-curiustargetarchitectures), default `sm_86` = 101376 bytes), and throw the same `ArgumentOutOfRangeException` before any thread runs:

```text
Curius: sharedMemBytes 101377 plus 0 bytes of static shared memory exceeds the 101376 bytes of shared memory per block of the target GPU sm_86 (CuriusTargetArchitectures); the GPU rejects the launch with CUDA_ERROR_INVALID_VALUE (Kernels.TileKernel).
```

A constant launch argument that the launcher rejects on every path is reported when the project is built: a dimension that is 0 or above the limit of every GPU, a block of more than 1024 threads, and a `sharedMemBytes` that no target GPU has ([CURI0130](../diagnostics/CURI0130.md)). On the CPU dialect a constant `sharedMemBytes` above the smallest target GPU is already CURI0130, because the CPU paths reject it. On the CUDA dialect one that only some target GPUs have is the warning [CURI0131](../diagnostics/CURI0131.md), and so is one that no target GPU has when the project also builds PTX that newer GPUs run, as it does by default: a newer GPU may have the memory. Architecture-specific PTX (`compute_90a`) runs on its own GPU only and does not count.

#### Growing a declaration

A declaration reached again with a larger count grows its region. On CUDA and the CPU, while the region is the last one placed, it grows in place and keeps its contents. A region first reached with a count of 0 starts at the current end of the buffer, so it can grow in place as long as no other region is placed after it.

When another region has been placed after it, the paths differ. On CUDA the region cannot move (moving would need every thread of the block at the same point), so the check fails: on `sm_70` and later the failing thread records the error and exits, and the launch throws `InvalidOperationException`; the thread traps only when error recording is unavailable (see Run-time checks below). On the CPU, the launch throws the same `InvalidOperationException`. Managed execution does the same as the native CPU path and throws `InvalidOperationException`.

Declare a region that grows last, or declare it with its largest count first.

#### Run-time checks

| Condition | CUDA | CPU (native) | Managed |
| :--- | :--- | :--- | :--- |
| The regions end past `sharedMemBytes` | Throws `ArgumentOutOfRangeException` (`sm_70+`) / Trap (`< sm_70`) | `ArgumentOutOfRangeException` naming the declaration, the bytes it needs, and `sharedMemBytes` | Same exception (except in unrewritten barrier-free device functions) |
| A negative count | Throws `ArgumentOutOfRangeException` (`sm_70+`) / Trap (`< sm_70`), in every build | Same exception, naming the count and declaration | Same exception, naming the count and declaration |
| A count of 0 | Empty region | Empty region | Empty region; element access throws `IndexOutOfRangeException` |
| A larger count for a region that is not the last | Throws `InvalidOperationException` (`sm_70+`) / Trap (`< sm_70`) | `InvalidOperationException` | Same exception |

A negative count fails first on every path, before placement. (A negative constant count on a static declaration is compile error [CURI0117](../diagnostics/CURI0117.md).) Bounds are then checked with `bytes > sharedMemBytes || offset + bytes > sharedMemBytes`.

On `sm_70` and later, a failed check on CUDA records the error and ends the thread without faulting the GPU. The launch throws the .NET exception listed above, and the CUDA context stays healthy for later launches. Only when error recording is unavailable (no error record for the launch, or `< sm_70`) does the thread execute a hardware trap. The trap surfaces as `CudaException` and poisons the CUDA context.

CPU paths accept up to the target GPU's opt-in limit directly, checked against `CuriusTargetArchitectures` before any thread runs. Always size `sharedMemBytes` with the alignment formula above, and keep counts non-negative.

#### Threads must reach dynamic declarations alike

The CUDA table of regions belongs to each **thread**: a thread places a region where its own table says the end of the buffer is, with the count it computed. Every thread of the block gets the same layout only when all threads reach the dynamic declarations in the same order and with the same counts. The CPU and managed runtimes keep one set of regions per block, set up by the first thread to reach each declaration, so a kernel that breaks this rule may also give different results in different dialects.

The analyzer reports [CURI0077](../diagnostics/CURI0077.md) (a warning) for a dynamic declaration, or a call to a device function that reaches one, under a thread-variant condition, and for a dynamic declaration whose count depends on the thread. Declare the shared memory before the branch, with a count every thread computes alike:

```csharp
[GpuKernel]
public static void HalfKernel(int[] output, int n)
{
    int tid = ThreadIndex.X;
    var half = new SharedMemory<int>(n);   // every thread reaches it, with the same n
    if (tid < 16)
    {
        half[tid] = tid;
        output[tid] = half[tid];
    }
}
```

#### Generic device functions

A generic device function that uses its type parameters, such as one that declares `SharedMemory<T>`, is rejected ([CURI0123](../diagnostics/CURI0123.md)). One that does not use them is compiled once, as one function for every type argument, so each of its declarations is one buffer for all type arguments in every dialect.

### CPU Emulation (Testing)

When executing GPU kernels on the host CPU for testing purposes, `SharedMemory<T>` is fully emulated using host memory (`Span<T>` over `stackalloc` or pooled arrays). 

To accurately simulate block-scoped synchronization (`Gpu.SyncThreads()`) without the massive overhead of OS threads, the Curius Source Generator transforms the kernel into an **AOT Flat State Machine**. This enables **Bulk Synchronous Parallel (BSP)** execution, distributing execution phases across the host's logical CPU cores.

#### Emulation Constraints & Support Matrix

Due to architectural differences between CUDA's SIMT hardware and C# CPU emulation (which relies on AOT State Machine lowering), several strict constraints apply. 
Violations are either statically blocked by Roslyn Analyzers at compile-time or explicitly marked as undefined behavior.

| Feature / Pattern | CPU Emulation Support | Diagnostic / Mitigation |
| :--- | :---: | :--- |
| **Uniform `SyncThreads()`** | **Fully Supported** | Standard patterns like tiling and reductions work identically to the GPU. |
| **`SyncThreads()` inside Loops** | **Supported (AST Lowering)** | `for`/`while` loops containing barriers are automatically lowered into flat `goto` structures by the Curius Source Generator. |
| **Divergent Barriers** | **Avoid** | `SyncThreads()` inside thread-dependent conditional branches (e.g., `if (threadIdx.X < 16)`) triggers the warning [CURI0083](../diagnostics/CURI0083.md); a barrier inside the body of `Gpu.GridStrideLoop`, `Gpu.SingleThread` or a local function is the error [CURI0037](../diagnostics/CURI0037.md). |
| **Exception Handling** | **Strictly Prohibited** | `try-catch-finally` blocks inside kernels cannot cross barrier bounds and trigger a Roslyn compile-time error ([CURI0038](../diagnostics/CURI0038.md)). |
| **Cross-Barrier `ref struct`** | **Strictly Prohibited** | `ref` variables or `ref struct`s (e.g., `Span<T>`) cannot be held across barriers. Triggers a Roslyn compile-time error ([CURI0039](../diagnostics/CURI0039.md)). |
| **Cross-Barrier `goto`** | **Strictly Prohibited** | `goto` statements cannot jump across barrier bounds. Triggers a Roslyn compile-time error ([CURI0040](../diagnostics/CURI0040.md)). |
| **Cross-Barrier Local Pointer** | **Strictly Prohibited** | Pointers to local variables (`&x`) or `stackalloc` memory cannot be held across barriers. Triggers a Roslyn compile-time error ([CURI0041](../diagnostics/CURI0041.md)). |
| **Barriers outside GPU code** | **Strictly Prohibited** | `Gpu.SyncThreads()` can be called only in a `[GpuKernel]` or `[GpuDeviceFunction]` method; any other method triggers a Roslyn compile-time error ([CURI0042](../diagnostics/CURI0042.md)). Inside those methods, a barrier in a local function or in a lambda other than the body of `Gpu.ForUnroll` or `Gpu.SyncGrid(body)` is the error [CURI0037](../diagnostics/CURI0037.md). |
| **Barriers inside `fixed` blocks** | **Strictly Prohibited** | Suspending inside a `fixed` block releases the GC pin, risking access violations. Triggers a Roslyn compile-time error ([CURI0043](../diagnostics/CURI0043.md)). |
| **Kernel Parameters (`ref`/`out`/`in`)** | **Supported** | The host launcher passes kernel parameters again on every state machine resume, so `ref`/`out`/`in`/`ref readonly` and `ref struct` parameters (`Span<T>`, `ReadOnlySpan<T>`) work across barriers. |
| **Recursive Barriers** | **Strictly Prohibited** | Recursive local functions containing barriers cause infinite AST inlining and are blocked. Triggers a Roslyn compile-time error ([CURI0045](../diagnostics/CURI0045.md)). |
| **State Machine Conflicts** | **Strictly Prohibited** | `async`, `await`, `yield`, and `lock` conflict with the Curius state machine. Triggers Roslyn compile-time errors ([CURI0046](../diagnostics/CURI0046.md), [CURI0047](../diagnostics/CURI0047.md)). |
| **Implicit Warp Synchronization** | **Unsupported (Undefined)** | Relying on hardware lock-step execution without explicit barriers causes memory races on the CPU. Always use explicit barriers. |
| **Address Space Checks** | **Unsupported (Undefined)** | Emulation cannot detect if a shared memory pointer is erroneously passed as a global pointer. This will only fault on the actual GPU. |

#### Hardware-Level Emulation Limitations (Undefined Behaviors)

While the Curius Source Generator ensures C# language-level safety and control flow fidelity, simulating the physical CUDA SIMT architecture on a standard CPU (.NET) introduces unavoidable hardware-level discrepancies. It is physically impossible to emulate all undefined behaviors. Two representative limitations follow.

The CPU can hide data races (memory consistency model). CPUs such as x64 enforce a relatively strong memory model (like Total Store Order), while GPUs use a very weak memory model. A kernel with a data race may therefore run correctly on the CPU by chance, and corrupt data or deadlock only on the GPU.

The managed CPU path reports a race between two threads of one block as a [`GpuDataRaceException`](../01_diagnostics_and_exceptions.md#gpudataraceexception). It does not report races between blocks, and the native CPU library detects no races. A launch without the exception does not prove that the kernel is free of races.

Floating-point (FP32) and FMA results differ in the lowest bits. GPU hardware uses specialized arithmetic units (for example, for Fast Math `__sinf`, `__expf`, and hardware FMA) whose algorithms differ from the standard CPU `.NET` `MathF` libraries. So Golden Master tests that compare floating-point outputs between the CPU emulator and actual GPU execution will typically mismatch at the lowest bits (ULP differences).

## See also



### BCL API > Gpu Class

- [Gpu Class](../gpu_class/00_index.md)
- [Gpu.SyncThreads Method (Curius)](../gpu_class/SyncThreads.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Warp Primitives and Thread Masking Guide](../../04_guides/01_warp_programming_guide.md)
- [11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)](../../04_guides/02_memory_safety_patterns.md)

