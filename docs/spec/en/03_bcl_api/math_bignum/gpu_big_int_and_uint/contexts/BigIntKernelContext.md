---
title: "GpuBigIntContext and Algorithm Context Structs (G#)"
site: "G# Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Context parameter structs for BigInt GPU kernels, Newton-Raphson mega-kernels, and NTT operations."
---

## GpuBigIntContext and Algorithm Context Structs

## Definition

**Namespace:** `Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms`  
**Assembly:** `Kassyi.GSharp.Stdlib.GpuMath.dll`

Context parameter structures for basic `GpuBigInt` GPU kernels, `MacroTranspiler` expansions, and Newton-Raphson mega-kernels (`NewtonRaphsonContext`, `ModPowNttContext`).

> [!NOTE]
> `BigIntKernelContext` was streamlined to `GpuBigIntContext` (with top-level `OperandContext`, `BufferContext`, `DimensionContext`, `TwiddleFactorContext`, and `WorkspaceStateContext` structs in `Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms`).

```csharp
public struct GpuBigIntContext
public struct OperandContext
public struct BufferContext
public struct TwiddleFactorContext
public struct DimensionContext
public struct WorkspaceStateContext
public struct NewtonRaphsonContext
public struct ModPowNttContext
```

## Structs

| Name | Description |
| --- | --- |
| [GpuBigIntContext](#gpubigintcontext-struct) | Context parameters for basic BigInt GPU kernels and `MacroTranspiler` expansions. |
| [OperandContext](#operandcontext-struct) | Encapsulates input operands, constant parameters, and destination buffers for arithmetic kernels. |
| [BufferContext](#buffercontext-struct) | Encapsulates device scratch buffers and intermediate memory arrays for multi-precision calculations. |
| [TwiddleFactorContext](#twiddlefactorcontext-struct) | Encapsulates precomputed forward and inverse NTT twiddle factors for multi-prime moduli. |
| [DimensionContext](#dimensioncontext-struct) | Encapsulates multi-precision word sizes, bit widths, and iteration counts for big integer algorithms. |
| [WorkspaceStateContext](#workspacestatecontext-struct) | Encapsulates the complete workspace scratch memory state for Newton-Raphson mega-kernels. |
| [NewtonRaphsonContext](#newtonraphsoncontext-struct) | Context parameters for the Newton-Raphson Sqrt and Reciprocal (`DivRem`) MegaKernels. |
| [ModPowNttContext](#modpownttcontext-struct) | Encapsulates parameters and scratch state for NTT-based modular exponentiation. |

## GpuBigIntContext Struct

Context parameters for basic BigInt GPU kernels and `MacroTranspiler` expansions.

```csharp
public struct GpuBigIntContext
{
    public OperandContext Operands;
    public int NumberOfWords;
}
```

## OperandContext Struct

Encapsulates input operands, constant parameters, and destination buffers for arithmetic kernels.

```csharp
public struct OperandContext
{
    [GpuReadOnly] public uint[] LeftOperand;
    [GpuReadOnly] public uint[] RightOperand;
    public uint[] TargetOperand;
    public uint[] ResultBuffer;
    public uint[] Constant;
    public uint[] Constant3;
    public long[] CarryBuffer;
}
```

## BufferContext Struct

Encapsulates device scratch buffers and intermediate memory arrays for multi-precision calculations.

```csharp
public struct BufferContext
{
    public uint[] Buffer1;
    public uint[] Buffer2;
    public uint[] Buffer3;
    public uint[] ValueT;
    public uint[] Quotient;
    public uint[] Remainder;
    public uint[] RemainderMask;
    public uint[] TemporaryBuffer;
    public long[] CarryBuffer;
}
```

## TwiddleFactorContext Struct

Encapsulates precomputed forward and inverse NTT twiddle factors for multi-prime moduli.

```csharp
public struct TwiddleFactorContext
{
    [GpuReadOnly] public uint[] Forward;
    [GpuReadOnly] public uint[] Inverse;
}
```

`Forward` and `Inverse` hold one table of `M` words per prime back to back: the table of prime `k + 1` is the range
`[k * M, (k + 1) * M)`.

## DimensionContext Struct

Encapsulates multi-precision word sizes, bit widths, and iteration counts for big integer algorithms.

```csharp
public struct DimensionContext
{
    public int NumberOfWords;
    public int NumberOfWordsExtended;
    public int Exponent;
    public int BitOffset2E1;
    public int MarginWords;
    public int ActualBits;
    public int MarginBits;
    public int Iterations;
    public int TargetBits;
    public int NumBits;
}
```

## WorkspaceStateContext Struct

Encapsulates the complete workspace scratch memory state for Newton-Raphson mega-kernels.

```csharp
public struct WorkspaceStateContext
{
    public IterationScratchContext Iteration;
    public NttConvolutionScratchContext NttScratch;
}
```

## NewtonRaphsonContext Struct

Context parameters for the Newton-Raphson Sqrt and Reciprocal (`DivRem`) MegaKernels.

```csharp
public struct NewtonRaphsonContext
{
    public OperandContext Operands;
    public DimensionContext Dimensions;
    public Ntt Ntt;
    public WorkspaceStateContext Workspace;
    public long[]? CarryBuffer;
    public uint[]? CorrectionStatus;
}
```

## ModPowNttContext Struct

Encapsulates parameters and scratch state for NTT-based modular exponentiation.

```csharp
public struct ModPowNttContext
{
    public NewtonRaphsonContext Core;
    [GpuReadOnly] public uint[] ReciprocalMod;
    public ExponentSliceContext Exponent;
}
```

## Examples

### Creating a GpuBigIntContext

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Stdlib.GpuMath

```csharp
using System;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

// Create and initialize a context for a basic BigInt kernel
var context = new GpuBigIntContext
{
    NumberOfWords = 4,
    Operands = new OperandContext
    {
        LeftOperand = [1, 2, 3, 4],
        RightOperand = [5, 6, 7, 8],
        ResultBuffer = new uint[4],
        CarryBuffer = new long[4]
    }
};

Console.WriteLine($"Kernel Context created for {context.NumberOfWords} words.");
Console.WriteLine($"LeftOperand Length: {context.Operands.LeftOperand.Length}");
```

## See also

### BCL API > Math (BigNum)

- [Standard Math Library (Stdlib.Math)](../../../../03_bcl_api/math_bignum/00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../../../../03_bcl_api/math_bignum/gpu_big_int_and_uint/00_index.md)
- [Ntt and DualNtt Structs](NttContext.md)
- [Fermat Struct](FermatContext.md)
- [NumberTheoreticTransform Struct](NumberTheoreticTransformKernelArgs.md)
