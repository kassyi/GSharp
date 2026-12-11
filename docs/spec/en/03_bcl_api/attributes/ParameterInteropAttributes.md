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

A kernel may reassign the parameter when it is `out`, when the kernel assigns it, passes it as `ref`/`out`, or takes a `ref` to it, or when it aliases an assigned parameter of the same type. Shadowed lambda and local-function parameters do not count.

Such a parameter goes through a slot. The launcher reads the slot back after the element data returns to the host. Parameters that share one caller variable share one slot, so a write through one is visible through the other.

The device cannot allocate arrays, so the assigned value must be `null`, the parameter's own value, a launch array-like argument of the same element type, an array that a struct argument holds (at any depth, also in an element of an array of structs), or a slice of one of them. The caller's variable gets that array, sliced as C# slices it. Assigning anything else throws `InvalidOperationException` naming the kernel and parameter. Assigning a stack-allocated array to a `ref`/`out` array parameter is compile error [GSH0091](../diagnostics/GSH0091.md).

A `ref` struct argument that holds a field of the parameter's type may be passed beside it (`K(ref s, ref s.Items)`, `K(ref s, out s.Items)`). The parameter is then that field, so an assignment through one is what the other reads.

Reading the slot back requires synchronization. So a launch on a stream that is being captured into a CUDA Graph throws `InvalidOperationException` before launch. No node is added, and caller variables (including `out`) remain unchanged.

The `Launch{Kernel}Ptr` overload accepts the parameter as `ref GSharpArrayProxy` and returns the proxy left by the kernel. Passing one proxy variable for two parameters of different types (`int[]` and `Span<int>`, or `int[]` and `float[]`) throws `ArgumentException` before launch.

Launchers take `in` and `ref readonly` arrays by value. The kernel gets the array that the caller's variable held at the call.

### `T[]` Fields That the Kernel Assigns

```csharp
// Execution Context: G# Kernel (GPU)
public struct Holder { public int[] Items; }

[GpuKernel]
public static void PickItems(ref Holder h, int[] a, int[] b, bool useSecond)
{
    // ✅ Valid: the caller's h.Items holds b (or a) after the launch
    h.Items = useSecond ? b : a;
}
```

A kernel may assign an array field of a `ref` struct argument, or of an element of an array of structs, as C# lets it. After the launch the caller's field holds the array the kernel assigned: `null`, or one of the launch's arrays (an array argument, or an array that a struct argument holds), found as for a `ref` array parameter.

The elements the kernel wrote go back to the array that the field held before the launch, so a write made before the assignment reaches that array, as in C#. An array that is none of the launch's throws `InvalidOperationException` naming the kernel and the field, after the launch's own error. A kernel that failed reports its own error, and the fields it assigned before it failed hold the arrays it assigned.

On CUDA every empty array has one address, so an empty array assigned to a field is an empty array, not necessarily the one the kernel assigned. A field of another array-like type (`Memory<T>`, `ArraySegment<T>`, ...) that the kernel assigns is not written back yet.

The launcher records and resolves the launch's arrays only when such an assignment can reach the caller:

- a `ref` / `out` struct (or `Nullable` of one) that holds a `T[]`;
- an array, span or memory of such structs (not a `ReadOnlySpan<T>`, `ReadOnlyMemory<T>` or `ImmutableArray<T>`, whose elements the kernel cannot write);
- a struct that holds such an array;
- a `ref` / `out` array parameter of the element type a struct argument holds.

A struct passed by value or `in` is the kernel's copy, and a launchable result type is unmanaged and holds no array, so neither needs it. Any other launch is unchanged.

Every struct keeps `Unmarshal_<S>(ref host, ref native, IntPtr hStream = default)`. A struct of a kernel class with such a kernel also has `Unmarshal_<S>(ref host, ref native, ILaunchArrayRegions? launchArrays, IntPtr hStream = default)`, which the launchers call with the launch's arrays.

A hand-written call of a generated `Unmarshal_` (after `Launch{Kernel}Ptr`) uses the first form, since only the launcher has those arrays. The second form with `null` does the same, except that a field whose array length changed, or a `null` field that the kernel gave an array, throws `InvalidOperationException`, having nothing to find the array among. Such a call resolves nothing: the field keeps the array it held, or becomes `null` when the kernel assigned `null`, and on CUDA (and for converted elements on the CPU) receives the elements at the field's address after the launch. It is right only when the kernel did not assign the field; use `Launch{Kernel}` when the kernel may assign such a field.

### Shared Arrays and Overlapping Memory Aliasing

In C#, two parameters receiving the same array—or overlapping slices of one array—refer to the same memory. G# preserves this aliasing across parameters, struct fields, and converted elements.

```csharp
// Execution Context: Host (CPU)
int[] x = [1, 2, 3, 4];

// K([In] int[] a, int[] b): both share one device region.
// Writes through 'b' are visible through 'a', and 'x' receives the writes.
Kernels.LaunchK(x, x, gridDimX: 1, blockDimX: 4);
```

Every `T[]` argument, struct field, or converted element that holds the same array reference shares one device region, even with different element types such as `int[]` and `uint[]`. The region copies in once if any holder copies in (no `[Out]`). It copies back once if any holder copies back (no `[In]`, not a read-only container).

The CPU paths pass the caller's array directly whenever a write-back holder shares it: an array argument, a struct field at any depth, or an element of a write-back array. They copy an `[In]` array only when every holder is `[In]`, and all `[In]` holders share that copy.

Overlapping views are grouped by address range into one device region addressed by offset. This covers slices (`Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`), an element `ref` beside its array, one variable passed to two `ref` parameters, and views in struct fields or elements. A group copies in if any member copies in, and copies back if any member copies back.

Views with different element types share raw bytes, as on the host. Overlapping members whose host and device layouts differ are converted element by element into one device-layout buffer addressed by element offset. Launches without overlap allocate and copy normally.

Arguments that the kernel only reads (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, `in` parameters) never join a group with each other. Each is copied apart, so overlapping read-only views work whatever their element types, offsets and layouts, and the kernel reads the same values as C#. They join a group only through an argument the kernel can write (`Span<T>`, `Memory<T>`, `[In]` arrays and views, `ref`, `out`). An argument that the kernel pins (`fixed (int* p = span)`), takes the address of, passes on (to a device function, as a slice or through `MemoryMarshal`), or reaches through a property, indexer or `GetEnumerator` that you wrote (their bodies may pin and write; auto-properties and the members of `System` types do not count) is treated as writable, because a pointer or a reference can write the memory; it joins a group with every argument it overlaps, as a writable one does.

Three overlapping forms that include a writable argument cannot share one device region and throw `NotSupportedException` naming the offending arguments. Read-only arguments are copied apart only from each other: a writable argument that overlaps them takes them into its group. So pass the arguments that the kernel only reads as `ReadOnlySpan<T>`, and copy a writable argument that overlaps them yourself:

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

A kernel can receive an `in` / `ref readonly` parameter by address. It does so when the kernel also has a parameter with writable memory: `ref`/`out`, a writable array, span or view (`[In]` arrays included), arrays or views inside a struct or `in` struct at any depth, or a pointer. The kernel then re-reads the `in` parameter after every write. Read-only containers (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, `[GpuReadOnly]` arrays) do not count as writable memory.

The launcher decides at run time. It compares the `in` argument against the other by-reference arguments and copies it in only. It runs the by-address kernel form only when an overlap exists; without an alias, it runs the by-value form.

Writes through an `in` struct to arrays it holds reach the caller's arrays. The struct itself is not written back.

On the launcher, every `in` / `ref readonly` kernel parameter that is not an array or a `ref struct` is emitted as `in T`, whatever the other parameters are. Callers may omit `in`, which passes a copy for literals, conversions, or properties. But method groups of such launchers do not convert to delegates without `in`.

## Examples

### Optimizing Vector Addition Transfers

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
using System;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

// Execution Context: Host (CPU)
Console.WriteLine("VectorKernels defined with [In] and [Out] transfer attributes.");

// Execution Context: G# Kernel (GPU)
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
