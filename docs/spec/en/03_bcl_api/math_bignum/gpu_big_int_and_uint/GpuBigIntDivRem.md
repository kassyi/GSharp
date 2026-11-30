---
title: "GpuBigIntDivRem Class (G#)"
site: "G# Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Provides static arbitrary-precision division, remainder, modulo, Barrett reduction, and root extraction algorithms on the GPU."
---

## GpuBigIntDivRem Class

## Definition

**Namespace:** `Kassyi.GSharp.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.GSharp.Stdlib.GpuMath.dll`

Provides static arbitrary-precision division, remainder, modulo, Barrett reduction, and root extraction algorithms on the GPU using Newton-Raphson approximation and reciprocal multiplication.

```csharp
public static partial class GpuBigIntDivRem
```

Operands and result buffers are [`GpuBigUIntView`](GpuBigUIntView.md)s. A `GpuBigUInt` converts to a view implicitly, so owned values and element views (`array.GetElement(i)`) can be passed alike; the operation borrows them for the duration of the call.

Inheritance: `Object` $\rightarrow$ `GpuBigIntDivRem`

## Methods

| Name | Description |
| --- | --- |
| [Div(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)](#divgpubiguintview-gpubiguintview-gpubiguintview) | Computes arbitrary-precision division (`leftOperand / rightOperand`) on the GPU. |
| [DivRem(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)](#divremgpubiguintview-gpubiguintview-gpubiguintview-gpubiguintview) | Computes arbitrary-precision division and remainder simultaneously on the GPU. |
| [GetActualBits(GpuBigUIntView)](#getactualbitsgpubiguintview) | Calculates the exact number of significant bits in the specified `GpuBigUInt` by inspecting the highest non-zero bit. |
| [Mod(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)](#modgpubiguintview-gpubiguintview-gpubiguintview) | Computes arbitrary-precision modulo (`leftOperand % rightOperand`) on the GPU. |
| [ModPow(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)](#modpowgpubiguintview-gpubiguintview-gpubiguintview-gpubiguintview) | Computes modular exponentiation (`baseVal^exp mod mod`) on the GPU. |
| [Reduce(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, Int32, Int32, GpuBigUIntView, GpuBigUIntView)](#reducegpubiguintview-gpubiguintview-gpubiguintview-int32-int32-gpubiguintview-gpubiguintview) | Performs a Barrett reduction using a precomputed reciprocal. |
| [ReduceZeroSync(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, Int32, Int32, GpuBigUIntView, GpuBigUIntView)](#reducezerosyncgpubiguintview-gpubiguintview-gpubiguintview-int32-int32-gpubiguintview-gpubiguintview) | Performs a zero-sync Barrett reduction using a precomputed reciprocal without host synchronization (CUDA Graph safe). |
| [Sqrt(GpuBigUIntView, GpuBigUIntView)](#sqrtgpubiguintview-gpubiguintview) | Computes the integer square root (`floor(sqrt(leftOperand))`) on the GPU. |

## Div(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)

Computes arbitrary-precision division (`leftOperand / rightOperand`) on the GPU.

```csharp
public static void Div(scoped GpuBigUIntView leftOperand, scoped GpuBigUIntView rightOperand, scoped GpuBigUIntView resultBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The dividend operand.

`rightOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The divisor operand.

`resultBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer receiving the quotient. It may be either operand, or overlap them; the result is the one of separate buffers (see `DivRem`).

#### Exceptions

`ArgumentException`<br>
Thrown when `resultBuffer` is narrower than `leftOperand` (the quotient is at most the dividend); nothing is written. The operands may have different widths; a wider `resultBuffer` gets zeros above the quotient.

`DivideByZeroException`<br>
Thrown when `rightOperand` is zero.

## DivRem(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)

Computes both the quotient and the remainder of two arbitrary-precision unsigned integers on the GPU.

```csharp
public static void DivRem(
    scoped GpuBigUIntView leftOperand,
    scoped GpuBigUIntView rightOperand,
    scoped GpuBigUIntView quotientBuffer,
    scoped GpuBigUIntView remainderBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The dividend operand ($A$).

`rightOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The divisor operand ($B$).

`quotientBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer receiving the quotient ($\lfloor A / B \rfloor$).

`remainderBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer receiving the remainder ($A \bmod B$).

#### Remarks

Either output may be the dividend or the divisor, or overlap them: as GMP's `mpz_tdiv_qr`, an operand that shares memory with an output is copied first, and the result is the one of separate buffers. The quotient and the remainder must not overlap each other.

#### Exceptions

`ArgumentException`<br>
Thrown when `quotientBuffer` and `remainderBuffer` overlap (`ParamName` is `remainderBuffer`), or when either is too short.

`DivideByZeroException`<br>
Thrown when the divisor (`rightOperand`) is zero.

## GetActualBits(GpuBigUIntView)

Calculates the exact number of significant bits in the specified `GpuBigUInt` by inspecting the highest non-zero bit.

```csharp
public static int GetActualBits(scoped GpuBigUIntView gpuBigInt);
```

#### Parameters

`gpuBigInt` _[GpuBigUInt](GpuBigUInt.md)_<br>
The big integer to inspect.

#### Returns

_Int32_<br>
The bit length of the big integer, or `0` if all limb words are zero.

## Mod(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)

Computes arbitrary-precision remainder (modulo) of two numbers on the GPU (`resultBuffer = leftOperand % rightOperand`).

```csharp
public static void Mod(scoped GpuBigUIntView leftOperand, scoped GpuBigUIntView rightOperand, scoped GpuBigUIntView resultBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The dividend operand.

`rightOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The divisor operand.

`resultBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer receiving the remainder. It may be either operand, or overlap them; the result is the one of separate buffers (see `DivRem`).

#### Exceptions

`ArgumentException`<br>
Thrown when `resultBuffer` is narrower than the narrower operand (the remainder is below the divisor and at most the dividend); nothing is written. The operands may have different widths; a wider `resultBuffer` gets zeros above the remainder.

`DivideByZeroException`<br>
Thrown when the divisor (`rightOperand`) is zero.

## ModPow(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)

Computes modular exponentiation (`baseVal^exp mod mod`) on the GPU using binary exponentiation (square-and-multiply).

```csharp
public static void ModPow(scoped GpuBigUIntView baseVal, scoped GpuBigUIntView exp, scoped GpuBigUIntView mod, scoped GpuBigUIntView resultBuffer);
```

#### Parameters

`baseVal` _[GpuBigUInt](GpuBigUInt.md)_<br>
The base value.

`exp` _[GpuBigUInt](GpuBigUInt.md)_<br>
The exponent value.

`mod` _[GpuBigUInt](GpuBigUInt.md)_<br>
The modulus value.

`resultBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer in GPU device memory receiving the modular power.

#### Exceptions

`ArgumentException`<br>
Thrown when `baseVal`, `mod`, and `resultBuffer` have mismatched word lengths.

`DivideByZeroException`<br>
Thrown when the modulus (`mod`) is zero.

`NotSupportedException`<br>
Thrown when the workspace stream is capturing a CUDA graph.

## Reduce(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, Int32, Int32, GpuBigUIntView, GpuBigUIntView)

Performs a Barrett reduction using a precomputed reciprocal.

```csharp
public static void Reduce(
    scoped GpuBigUIntView leftOperand,
    scoped GpuBigUIntView rightOperand,
    scoped GpuBigUIntView reciprocalOfB,
    int targetBits,
    int aActualWords,
    scoped GpuBigUIntView quotientBuffer,
    scoped GpuBigUIntView remainderBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The dividend.

`rightOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The divisor.

`reciprocalOfB` _[GpuBigUInt](GpuBigUInt.md)_<br>
The precomputed reciprocal of the divisor.

`targetBits` _Int32_<br>
The target precision in bits.

`aActualWords` _Int32_<br>
The actual number of words in the dividend.

`quotientBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The buffer to store the computed quotient.

`remainderBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The buffer to store the computed remainder.

#### Exceptions

`ArgumentException`<br>
Thrown when the quotient and remainder buffers overlap each other or an input. Unlike `DivRem`, this building block does not copy its inputs.

## ReduceZeroSync(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView, Int32, Int32, GpuBigUIntView, GpuBigUIntView)

Performs a zero-sync Barrett reduction using a precomputed reciprocal. This method does not synchronize with the CPU for remainder correction, enabling CUDA Graph capture.

```csharp
public static void ReduceZeroSync(
    scoped GpuBigUIntView leftOperand,
    scoped GpuBigUIntView rightOperand,
    scoped GpuBigUIntView reciprocalOfB,
    int targetBits,
    int aActualWords,
    scoped GpuBigUIntView quotientBuffer,
    scoped GpuBigUIntView remainderBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The left operand (dividend).

`rightOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The right operand (divisor).

`reciprocalOfB` _[GpuBigUInt](GpuBigUInt.md)_<br>
The precomputed reciprocal of the right operand.

`targetBits` _Int32_<br>
The target precision in bits.

`aActualWords` _Int32_<br>
The actual word count of the left operand.

`quotientBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The buffer to store the quotient result.

`remainderBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The buffer to store the remainder result.

#### Exceptions

`ArgumentException`<br>
Thrown when the quotient and remainder buffers overlap each other or an input. Unlike `DivRem`, this building block does not copy its inputs.

## Sqrt(GpuBigUIntView, GpuBigUIntView)

Computes the integer square root ($\lfloor\sqrt{\text{leftOperand}}\rfloor$) on the GPU. The operand is shifted left by an even number of bits so that its root fills whole words, that root is taken with an inverse square root, one product and an exact correction, and it is shifted back right by half the shift. The result is exactly the floor of the square root.

A root wider than `GpuWorkspace.SqrtPrecisionDoublingThresholdWords` words takes a half-precision inverse square root by precision doubling driven from the host and one Karp-Markstein step; the result is the same.

```csharp
public static void Sqrt(scoped GpuBigUIntView leftOperand, scoped GpuBigUIntView resultBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUInt](GpuBigUInt.md)_<br>
The non-negative big integer operand.

`resultBuffer` _[GpuBigUInt](GpuBigUInt.md)_<br>
The destination buffer receiving the integer square root. It may be the operand, or overlap it: every path reads the operand completely before it writes the result.

#### Exceptions

`ArgumentException`<br>
Thrown when `resultBuffer` is narrower than half the bits of `leftOperand`, rounded up to words (`ceil(32 * leftOperand.NumWords / 2)` bits); nothing is written. A wider `resultBuffer` gets zeros above the root.

## Examples

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Stdlib.GpuMath

```csharp
using System;
using System.Numerics;
using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(2048, GpuExecutionEngine.GSharpAot);

using var valA = GpuBigUInt.FromBigInteger(workspace, new BigInteger(155), minWords: 4);
using var valB = GpuBigUInt.FromBigInteger(workspace, new BigInteger(10), minWords: 4);

using var q = new GpuBigUInt(workspace, 4);
using var r = new GpuBigUInt(workspace, 4);

// Execute Division and Remainder (using Newton-Raphson approximation under the hood)
GpuBigIntDivRem.DivRem(valA, valB, q, r);
Console.WriteLine($"Quotient={q.ToBigInteger(false)}");
Console.WriteLine($"Remainder={r.ToBigInteger(false)}");

// Execute Integer Square Root
GpuBigIntDivRem.Sqrt(valA, r);
Console.WriteLine($"Sqrt={r.ToBigInteger(false)}");

// Execute Modular Exponentiation
GpuBigIntDivRem.ModPow(valA, valB, valB, r);
Console.WriteLine($"ModPow={r.ToBigInteger(false)}");
```

## See also

### BCL API > Math (BigNum)

- [Standard Math Library (Stdlib.Math)](../../../03_bcl_api/math_bignum/00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../../../03_bcl_api/math_bignum/gpu_big_int_and_uint/00_index.md)
- [GpuWorkspace](../../../03_bcl_api/math_bignum/gpu_workspace/GpuWorkspace.md)

### Guides

- [4. Practical Guides and Best Practices](../../../04_guides/00_index.md)
- [7. Stdlib Math and Lazy Evaluation](../../../04_guides/07_stdlib_math_and_lazy_evaluation.md)
- [4. BigNum Expression Trees Guide](../../../04_guides/04_bignum_expression_trees_guide.md)
