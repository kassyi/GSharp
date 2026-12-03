---
title: "Ntt and DualNtt Structs (G#)"
site: "G# Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Context parameters for single-pass and dual-pass NTT operations in GPU big integer kernels."
---

## Ntt and DualNtt Structs

## Definition

**Namespace:** `Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms`  
**Assembly:** `Kassyi.GSharp.Stdlib.GpuMath.dll`

Context parameters for NTT-related operations (`Ntt`, formerly `NttContext`) and dual-pass NTT GPU execution (`DualNtt`).

```csharp
public struct Ntt
{
    public int TransformLength;
    public int ResidueCount;
    public uint InverseLength1;
    public uint InverseLength2;
    public uint InverseLength3;
    public BufferContext Buffers;
    public TwiddleFactorContext TwiddleFactors;
}

public struct DualNtt
{
    public uint[] Buffer1;
    public uint[] Buffer2;
    public uint[] TemporaryBuffer;
    [GpuReadOnly] public uint[] Twiddle1;
    [GpuReadOnly] public uint[] Twiddle2;
    public NttGridContext Grid;
}

public struct NttResidues
{
    public uint[]? Words;
}
```

## Structs

| Name | Description |
| --- | --- |
| [Ntt](#ntt-struct) | Context parameters for NTT-related operations in Fermat and Newton-Raphson sequences. |
| [DualNtt](#dualntt-struct) | Context parameters for dual-pass NTT GPU execution. |
| [NttResidues](#nttresidues-struct) | The NTT residue columns of one operand (one per prime, back to back) in transform order, reused across mega-kernel products. |

## Ntt Struct

Context parameters for NTT-related operations in Fermat and Newton-Raphson sequences.

```csharp
public struct Ntt
{
    public int TransformLength;
    public int ResidueCount;
    public uint InverseLength1;
    public uint InverseLength2;
    public uint InverseLength3;
    public BufferContext Buffers;
    public TwiddleFactorContext TwiddleFactors;
}
```

`ResidueCount` is the number of residue columns (primes) that each transform of a Newton-Raphson mega-kernel runs in one pass: 3 for the three-prime products of 32-bit digits (inverse square root and reciprocal), 2 for the dual-prime products of 16-bit digits (modular exponentiation). `InverseLength1`, `InverseLength2` and `InverseLength3` are `1 / TransformLength` modulo the first, second and third NTT prime, the scale of the inverse transform (`InverseLength3` is read by the three-prime products only).

## DualNtt Struct

Context parameters for dual-pass NTT GPU execution.

```csharp
public struct DualNtt
{
    public uint[] Buffer1;
    public uint[] Buffer2;
    public uint[] TemporaryBuffer;
    [GpuReadOnly] public uint[] Twiddle1;
    [GpuReadOnly] public uint[] Twiddle2;
    public NttGridContext Grid;
}
```

`Grid` holds the six-step grid dimensions `M`, `N1` and `N2` (see [NttGridContext](NumberTheoreticTransformKernelArgs.md#nttgridcontext-struct)).

## NttResidues Struct

Holds the NTT residue columns of one operand in transform order, one column per prime, in one array: with a transform of `M` points, column `k` (prime `k + 1`) is the range `[k * M, (k + 1) * M)` of `Words`. Used by `NttConvolutionScratchContext` (`Product`, `Kept1`, `Kept2`, and `Kept3`) to reuse forward transforms across cooperative mega-kernel products.

```csharp
public struct NttResidues
{
    public uint[]? Words;
}
```

## Examples

### Creating an Ntt Context

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Stdlib.GpuMath

```csharp
using System;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

var context = new Ntt
{
    TransformLength = 1024,
    Buffers = new BufferContext
    {
        Buffer1 = new uint[1024],
        Buffer2 = new uint[1024],
        Buffer3 = new uint[1024],
        TemporaryBuffer = new uint[1024]
    }
};

Console.WriteLine($"NTT Transform Length: {context.TransformLength}");
Console.WriteLine($"Buffer1 Size: {context.Buffers.Buffer1.Length}");
```

## See also

### BCL API > Math (BigNum)

- [Standard Math Library (Stdlib.Math)](../../../../03_bcl_api/math_bignum/00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../../../../03_bcl_api/math_bignum/gpu_big_int_and_uint/00_index.md)
- [GpuBigIntContext and Algorithm Context Structs](BigIntKernelContext.md)
- [NumberTheoreticTransform Struct](NumberTheoreticTransformKernelArgs.md)
