---
title: "System.Runtime.InteropServices: [In] and [Out] Attributes"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Standard .NET attributes used in G# to optimize memory transfers across the PCIe bus."
---

## Parameter Interop Attributes (`[In]`, `[Out]`)

## Definition

**Namespace:** `System.Runtime.InteropServices`  
**Assembly:** `System.Runtime.dll`

Controls host-to-device and device-to-host memory transfers for array and view parameters in `[GpuKernel]` methods.

```csharp
// Execution Context: G# Kernel (GPU)
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

[GpuKernel]
public static void VectorAdd([In] float[] a, [In] float[] b, [Out] float[] c, int n)
```

Applying `[In]` and `[Out]` eliminates redundant PCIe transfers in performance-critical kernels.

## Remarks

### Transfer Directions

By default, G# treats array parameters as read/write (`[In, Out]`). Use `[In]`, `[Out]`, or read-only containers to restrict transfer direction.

| Annotation / Type | Host -> Device | Device -> Host | Notes |
| :--- | :---: | :---: | :--- |
| Default (`[In, Out]`) | Yes (`cuMemcpyHtoD`) | Yes (`cuMemcpyDtoH`) | Copies full data before and after launch. |
| `[In]` | Yes | **Skipped** | Kernel writes to the array (or nested arrays in its elements) never reach the caller, unless the same array is also passed to a writable parameter: the two share one region, which is copied back (see [aliasing](#shared-arrays-and-overlapping-memory-aliasing)). CPU paths (native and managed) pass a copy of the array and any nested arrays so results match. |
| `[Out]` | **Skipped** | Yes | Allocates device memory (`cuMemAlloc`) without initializing it. Unwritten elements (for example, if a thread fails and the launch throws) have undefined values on CUDA. |
| `ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>` | Yes | **Skipped** | Never copied back; same isolation applies to arrays held by their elements. |

### `ref` and `out` Array and Span Reassignment

When a kernel never reassigns a `ref` array-like parameter (`ref T[]`, `ref Span<T>`, ...), the launcher passes it like a plain array parameter. Element writes follow the transfer table above.

```csharp
// Execution Context: G# Kernel (GPU)
[GpuKernel]
public static void SelectSlice(int[] a, int[] b, bool useSecond, out Span<int> chosen)
{
    // ✅ Valid: reassigns to one of the launch's array arguments (or a slice / null)
    chosen = useSecond ? b.AsSpan(0, 4) : a.AsSpan(0, 4);
}
```

When a kernel may reassign the parameter (`out`, an assignment, passing it as `ref`/`out`, taking a `ref` to it, or aliasing it with an assigned parameter of the same type—excluding shadowed lambda/local-function parameters):

- **Slot read-back**: The launcher passes the parameter through a slot and reads it back after element data returns to the host. Parameters sharing one caller variable share one slot, so writes through one are visible through the other.
- **Allowed values**: Because the device cannot allocate arrays, the assigned value must be `null`, the parameter's own value, or a launch array-like argument of the same element type (or a slice of one). Assigning anything else (including an array stored inside a struct argument) throws `InvalidOperationException` naming the kernel and parameter.
- **Stack arrays**: Assigning a stack-allocated array to a `ref`/`out` array parameter is compile error [GSH0091](../diagnostics/GSH0091.md).
- **CUDA Graph capture**: Launching on a stream currently being captured into a CUDA Graph throws `InvalidOperationException` before launch (reading the slot back requires synchronization). No node is added, and caller variables (including `out`) remain unchanged.
- **`Launch{Kernel}Ptr` overload**: Accepts the parameter as `ref GSharpArrayProxy` and returns the proxy left by the kernel. Passing one proxy variable for two parameters of different types (`int[]` and `Span<int>`, or `int[]` and `float[]`) throws `ArgumentException` before launch.
- **`in` / `ref readonly` arrays**: Taken by value by launchers, holding the array the caller's variable held at the call.

### Shared Arrays and Overlapping Memory Aliasing

In C#, two parameters receiving the same array—or overlapping slices of one array—refer to the same memory. G# preserves this aliasing across parameters, struct fields, and converted elements.

```csharp
// Execution Context: Host (CPU)
int[] x = [1, 2, 3, 4];

// K([In] int[] a, int[] b): both share one device region.
// Writes through 'b' are visible through 'a', and 'x' receives the writes.
Kernels.LaunchK(x, x, gridDimX: 1, blockDimX: 4);
```

- **Shared array references**: Every `T[]` argument, struct field, or converted element holding the same array reference (even with different element types, such as `int[]` and `uint[]`) shares one device region. The region copies in once if any holder copies in (no `[Out]`) and copies back once if any holder copies back (no `[In]`, not a read-only container).
- **CPU path copies for `[In]`**: CPU paths pass the caller's array directly whenever any write-back holder (array argument, struct field at any depth, or element of a write-back array) shares it. They copy an `[In]` array only when every holder is `[In]`, and all `[In]` holders share that copy.
- **Overlapping views**: Slices (`Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`), an element `ref` beside its array, one variable passed to two `ref` parameters, or views in struct fields/elements are grouped by overlapping address ranges into one device region addressed by offset. A group copies in if any member copies in and copies back if any member copies back.
- **Layout conversion**: Views with different element types share raw bytes as on the host. Overlapping members whose host and device layouts differ are converted element-by-element into one device-layout buffer addressed by element offset. Non-overlapping launches allocate and copy normally.

Three overlapping forms cannot share one device region and throw `NotSupportedException` naming the offending arguments:

| Overlapping Form | Reason | Mitigation |
| :--- | :--- | :--- |
| Converted members of different element types, or a converted member overlapping a raw-byte member | Host-to-device layouts differ incompatibly. | Use an element type whose device layout matches its host layout, or copy one argument. |
| Converted members that do not start at each other's element boundaries | Element-wise conversion cannot align both views. | Use an element type whose device layout matches its host layout, or copy one argument. |
| Members overlapping at offsets no device address can align for all element types (by device alignment, not size) | C# leaves misaligned views (`MemoryMarshal.Cast`) platform-defined; throws on CUDA and CPU paths alike. | Pass views whose offsets differ by a multiple of the element alignment, or copy one view. |

On CPU paths, an all-`[In]` overlapping group receives one shared copy: `Span<T>` / `ReadOnlySpan<T>` reinterprets bytes, `Memory<T>` / `ReadOnlyMemory<T>` views them through `MemoryManager<T>`, and same-size arrays (`int[]` as `uint[]`) share the copy. The copy is typed by array-backed members (`T[]`, `ArraySegment<T>`, `ImmutableArray<T>`), which must agree on element size and never reinterpret reference-holding elements; otherwise CPU paths throw `NotSupportedException`.

### `in` / `ref readonly` Parameters Beside Writable Arguments

C# passes `in` parameters by reference, so a write through any alias (`ref` of another type, `Unsafe.As`, `MemoryMarshal.Cast`, or an explicit-layout union) is visible through the `in` parameter.

```csharp
// Execution Context: G# Kernel (GPU)
[GpuKernel]
public static void ReadAliased(in int src, ref int dst)
{
    dst = 42;
    // If the caller passed the same variable for src and dst, src now reads 42.
    int observed = src;
}
```

- **By-address dispatch**: When a kernel has an `in` / `ref readonly` parameter alongside any parameter with writable memory (`ref`/`out`, writable array/span/view including `[In]` arrays, arrays/views inside a struct or `in` struct at any depth, or a pointer), the kernel receives the `in` parameter by address and re-reads it after every write. Read-only containers (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, `[GpuReadOnly]` arrays) do not count as writable memory.
- **Runtime alias check**: The launcher compares the `in` argument against other by-reference arguments, copies it in only, and runs the by-address kernel form only when an overlap exists. Without an alias, it runs the by-value form.
- **Nested arrays in `in` structs**: Writes through an `in` struct to arrays it holds reach the caller's arrays; the struct itself is not written back.
- **Launcher signature**: Every non-array, non-`ref struct` `in` / `ref readonly` kernel parameter is emitted as `in T` on the launcher regardless of other parameters. Callers may omit `in` (passing a copy for literals, conversions, or properties), but method groups of such launchers do not convert to delegates without `in`.

## Examples

### Optimizing Vector Addition Transfers

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
using System;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

// Execution Context: G# Kernel (GPU)
Console.WriteLine("VectorKernels defined with [In] and [Out] transfer attributes.");

public static partial class VectorKernels
{
    [GpuKernel]
    public static void VectorAdd([In] float[] a, [In] float[] b, [Out] float[] c)
    {
        int i = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (i < c.Length)
        {
            c[i] = a[i] + b[i];
        }
    }
}
```

Host code invokes the generated launcher (it needs the G# compiler package in the project, which writes the launcher); only `a` and `b` are copied to the GPU, and only `c` is copied back:

```csharp
// Execution Context: Host (CPU)
float[] a = [1f, 2f, 3f, 4f];
float[] b = [10f, 20f, 30f, 40f];
float[] c = new float[4];

VectorKernels.LaunchVectorAdd(a, b, c, gridDimX: 1, blockDimX: 4);
```

## See also

### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [2. Type System and Mapping](../../01_language/03_type_system.md)

### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [8. Comprehensive Example](../../02_architecture/03_comprehensive_example.md)

### BCL API > Memory

- [Memory Management](../memory/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)](../../04_guides/02_memory_safety_patterns.md)
