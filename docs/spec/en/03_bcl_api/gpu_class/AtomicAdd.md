---
title: "Gpu.AtomicAdd Method (G#)"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Performs an atomic read-modify-write addition to a memory address."
---

## Gpu.AtomicAdd Method

## Definition

**Namespace:** `Kassyi.GSharp.Core`  
**Assembly:** `Kassyi.GSharp.Core.dll`

Performs an atomic read-modify-write addition to a memory address.

## Overloads

| Name | Description |
| --- | --- |
| [AtomicAdd(ref int, int)](#atomicadd-ref-int-int) | Performs an atomic read-modify-write addition on a 32-bit signed integer. |
| [AtomicAdd(ref uint, uint)](#atomicadd-ref-uint-uint) | Performs an atomic read-modify-write addition on a 32-bit unsigned integer. |
| [AtomicAdd(ref ulong, ulong)](#atomicadd-ref-ulong-ulong) | Performs an atomic read-modify-write addition on a 64-bit unsigned integer. |
| [AtomicAdd(ref float, float)](#atomicadd-ref-float-float) | Performs an atomic read-modify-write addition on a single-precision floating-point number. |

## AtomicAdd(ref int, int)

Performs an atomic read-modify-write addition on a 32-bit signed integer.

```csharp
[CudaIntrinsic("atomicAdd")]
public static int AtomicAdd(ref int address, int val);
```

#### Parameters

`address` <i>ref int</i><br>
A `ref` pointer to the memory location to be updated.

`val` <i>int</i><br>
The value to add to the address.

#### Returns

<i>int</i><br>
The old value observed at `address` before the addition occurred.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside of a managed execution context.

## AtomicAdd(ref uint, uint)

Performs an atomic read-modify-write addition on a 32-bit unsigned integer.

```csharp
public static uint AtomicAdd(ref uint address, uint val);
```

#### Parameters

`address` <i>ref uint</i><br>
A `ref` pointer to the memory location to be updated.

`val` <i>uint</i><br>
The value to add to the address.

#### Returns

<i>uint</i><br>
The old value observed at `address` before the addition occurred.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside of a managed execution context.

## AtomicAdd(ref ulong, ulong)

Performs an atomic read-modify-write addition on a 64-bit unsigned integer.

```csharp
public static ulong AtomicAdd(ref ulong address, ulong val);
```

#### Parameters

`address` <i>ref ulong</i><br>
A `ref` pointer to the memory location to be updated.

`val` <i>ulong</i><br>
The value to add to the address.

#### Returns

<i>ulong</i><br>
The old value observed at `address` before the addition occurred.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside of a managed execution context.

## AtomicAdd(ref float, float)

Performs an atomic read-modify-write addition on a single-precision floating-point number.

```csharp
[CudaIntrinsic("atomicAdd")]
public static float AtomicAdd(ref float address, float val);
```

#### Parameters

`address` <i>ref float</i><br>
A `ref` pointer to the memory location to be updated.

`val` <i>float</i><br>
The value to add to the address.

#### Returns

<i>float</i><br>
The old value observed at `address` before the addition occurred.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside of a managed execution context.

## Examples

### Histogram Generation

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
// Execution Context: G# Kernel (GPU)
using System;
using Kassyi.GSharp.Core;

try {
    int sharedCounter = 0;
    // On GPU, this safely increments the counter across multiple threads
    int oldValue = Gpu.AtomicAdd(ref sharedCounter, 1);
    Console.WriteLine($"AtomicAdd returned old value: {oldValue}, new counter value: {sharedCounter}");
} catch (GpuOnlyException) {
    Console.WriteLine("Gpu.AtomicAdd can only be executed on the GPU.");
}
```

## Remarks

Maps to `atomicAdd(&address, val)` in CUDA PTX. This intrinsic prevents race conditions when multiple threads concurrently write to the same global or shared memory location.

On the CPU paths the `Gpu.Atomic*` family runs as well: the native CPU library through relaxed `std::atomic` operations, and managed execution through `System.Threading.Interlocked`. Each returns the old value and wraps integer results as CUDA does. Managed execution runs every thread of the launch one after another, so the operations on one address happen in that order, which is one of the orders the GPU may choose; the native CPU library runs the threads of a block one after another and the blocks in parallel.

> [!NOTE]
> **Interlocked vs Gpu.AtomicAdd**
>
> G# supports both `System.Threading.Interlocked` and `Gpu.AtomicAdd`. How should you choose?
>
> - **Use `Interlocked` (Recommended):** For standard integer atomics (e.g., `Interlocked.Add(ref myInt, 1)`). This is the C# standard, making your code highly portable and compatible with CPU fallback modes.
> - **Use `Gpu.AtomicAdd`:** When you need an atomic addition on `float`. The standard C# `.NET` BCL does not support floating-point atomic additions natively via `Interlocked`, but GPU hardware does. `Gpu.AtomicAdd` has `int`, `uint`, `ulong` and `float` overloads; there is no `double` overload.

## See also

### BCL API > Memory

- [Memory Management](../memory/00_index.md)
- [SharedMemory<T> Struct (G#)](../memory/SharedMemory.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Warp Primitives and Thread Masking Guide](../../04_guides/01_warp_programming_guide.md)
