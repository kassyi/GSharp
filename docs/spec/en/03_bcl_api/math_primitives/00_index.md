---
title: "Math and BitOperations"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Standard math functions, fast math approximations, and hardware bit operations."
---

# Math and BitOperations (Primitives)

Standard math functions, fast math approximations, and hardware bit operations.

> [!NOTE]
> **Device & Host Execution**
> Because these are standard C# BCL methods (like `System.Math.Sin`), they can naturally be executed on the Host (CPU). GSharp's transpiler extends this capability, allowing them to also be executed seamlessly inside GPU kernels (Device).

## In This Section

- [Math_Abs](Math_Abs.md): Returns the absolute value of a specified number.
- [Math_Min](Math_Min.md): Returns the smaller of two specified numbers.
- [Math_Max](Math_Max.md): Returns the larger of two specified numbers.
- [Math_Exp](Math_Exp.md): Returns e raised to the specified power.
- [Math_Log](Math_Log.md): Returns the natural logarithm of a specified number.
- [Math_Sqrt](Math_Sqrt.md): Returns the square root of a specified number.

- [Math_Sin](Math_Sin.md): Returns the sine of the specified angle.
- [Math_Cos](Math_Cos.md): Returns the cosine of the specified angle.
- [Math_Tan](Math_Tan.md): Returns the tangent of the specified angle.
- [FastMath_Exp](FastMath_Exp.md): Returns e raised to the specified power using hardware fast-math.
- [FastMath_Log](FastMath_Log.md): Returns the natural logarithm using hardware fast-math.
- [FastMath_Sqrt](FastMath_Sqrt.md): Returns the square root using hardware fast-math.
- [FastMath_Abs](FastMath_Abs.md): Returns the absolute value using hardware fast-math.
- [BitOperations_PopCount](BitOperations_PopCount.md): Returns the population count of a mask.
- [BitOperations_LeadingZeroCount](BitOperations_LeadingZeroCount.md): Count the number of leading zero bits.
- [BitOperations_TrailingZeroCount](BitOperations_TrailingZeroCount.md): Count the number of trailing zero bits.
- [VectorTypes](VectorTypes.md): SIMD vector types like float3, int4.

## Members Without a Page

These BCL members are also supported in kernels:

| Member | Overloads |
| :--- | :--- |
| `BitOperations.Log2`, `BitOperations.RotateLeft`, `BitOperations.RotateRight` | `uint`, `ulong`, `nuint` |
| `BitOperations.IsPow2` | `int`, `uint`, `long`, `nint`, `ulong`, `nuint` |
| `BitOperations.RoundUpToPowerOf2` | `uint`, `ulong`, `nuint` |
| `Math.Clamp` | `float`, `double`, `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `nint`, `nuint` (`min > max` throws `ArgumentException` in C#; constant bounds with `min > max` are [GSH0122](../diagnostics/GSH0122.md), and the native CPU build and CUDA do not check bounds known only at run time yet, #718) |
| `Math.Sign` | `sbyte`, `short`, `int`, `long`, `nint`, `float`, `double` (NaN throws `ArithmeticException` except in the release CUDA build) |
| `Math.BigMul` | `int`, `uint` (the 64-bit product), `long`, `ulong`, `nint`, `nuint` with an `out` low half; the forms that return `Int128` or `UInt128` are not supported |
| `Math.DivRem` | `int`, `long` with an `out` remainder (the tuple overloads are not supported) |
| `MathF.CopySign`, `MathF.ILogB`, `MathF.MaxMagnitude`, `MathF.MinMagnitude`, and the same members of `Math`, `float`, and `double` | `float` / `double` |
| `Math.Floor`, `Math.Ceiling`, `Math.Round` / `MathF.Floor`, `MathF.Ceiling`, `MathF.Round` | `double` / `float` (one-argument `Round`, which rounds half to even) |
| `Math.Pow` / `MathF.Pow` | `double` / `float` |
| `float.Max`, `float.Min`, `float.MaxNumber`, `float.MinNumber`, and the same members of `double` | `float` / `double` |

## See also



### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [2. Type System and Mapping](../../01_language/03_type_system.md)

### BCL API

- [BCL API and Hardware Intrinsics Reference](../00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced Math & Lazy Evaluation (Expression Trees)](../../04_guides/07_stdlib_math_and_lazy_evaluation.md)

