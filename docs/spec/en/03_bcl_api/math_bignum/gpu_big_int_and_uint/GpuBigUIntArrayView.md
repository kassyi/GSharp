---
title: "GpuBigUIntArrayView Struct (G#)"
site: "G# Documentation"
published: "2026-10-28T00:00:00.000Z"
language: "en"
description: "A borrowed, stack-only view of a range of elements of a GpuBigUIntArray."
---

## GpuBigUIntArrayView Struct

## Definition

**Namespace:** `Kassyi.GSharp.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.GSharp.Stdlib.GpuMath.dll`

A borrowed view of a contiguous range of elements of a [`GpuBigUIntArray`](GpuBigUIntArray.md), returned by `GpuBigUIntArray.Slice`.

```csharp
public readonly ref struct GpuBigUIntArrayView
```

## Remarks

The rules of [`GpuBigUIntView`](GpuBigUIntView.md) apply: the view lives only inside the method that obtained it, has no `Dispose`, and must not be used after the array is disposed (its `DevicePointer` then throws `ObjectDisposedException`). A `GpuBigUIntArray` converts to a view implicitly.

## Properties

| Name | Description |
| --- | --- |
| `Workspace` | The `GpuWorkspace` of the viewed buffer. |
| `Length` | The number of elements. |
| `WordsPerElement` | The number of 32-bit words per element. |
| `TotalWords` | `Length * WordsPerElement`. |
| `DevicePointer` | The device address of the first element. |
| `IsEmpty` | `true` for `default(GpuBigUIntArrayView)`. |

## Methods

| Name | Description |
| --- | --- |
| `GetElement(int index)` | A [`GpuBigUIntView`](GpuBigUIntView.md) of one element. |
| `Slice(int elementOffset, int elementCount)` | A view of a range of the elements. |
| `ToProxy()` | The words of the view as a kernel array argument of `TotalWords` words, for a `Launch{Kernel}Ptr` launcher or a shadow struct field. |
| `ToString()` | Returns the length, the words per element and the buffer handle, for debugging; it does not read device memory. |

## Operators

| Name | Description |
| --- | --- |
| `implicit operator GpuBigUIntArrayView(GpuBigUIntArray)` | Converts an owned `GpuBigUIntArray` to a view of its buffer without copying. |

## Examples

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Stdlib.GpuMath

```csharp
using System;
using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
using var array = new GpuBigUIntArray(workspace, length: 4, wordsPerElement: 2);
using var seed = new GpuBigUInt(workspace, [77u]);

array.GetElement(2).CopyFrom(seed);

// Slice elements [2..4) and read back an element via the borrowed view
GpuBigUIntArrayView slice = array.Slice(elementOffset: 2, elementCount: 2);
GpuBigUIntView firstInSlice = slice.GetElement(0);

Console.WriteLine($"Slice length: {slice.Length}, Total words: {slice.TotalWords}, First: {firstInSlice.ToBigInteger()}");
```
