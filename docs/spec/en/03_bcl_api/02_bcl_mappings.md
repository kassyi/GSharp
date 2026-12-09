---
title: "10. Standard BCL Mappings"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "The G# Transpiler maps a specific subset of the standard .NET Base Class Library (BCL) directly to optimized NVIDIA CUDA intrinsic hardware instruc..."
---

# 10. Standard BCL Mappings

The G# Transpiler maps a specific subset of the standard .NET Base Class Library (BCL) directly to optimized NVIDIA CUDA intrinsic hardware instructions.

This allows developers to write mathematically intensive kernels using standard .NET syntax (`System.Math`, `System.Numerics`) while guaranteeing zero-overhead native GPU execution.

---

## 10.1 `System.Numerics.BitOperations`

These methods are mapped directly to PTX (Parallel Thread Execution) instructions, ensuring single-cycle or near-single-cycle execution throughput.

| .NET Method | Supported Types | CUDA/PTX Mapping | Description |
| :--- | :--- | :--- | :--- |
| `PopCount(value)` | `uint`, `ulong`, `nuint` | `__popc`, `__popcll` | Counts the number of set bits (1s) in the integer. |
| `LeadingZeroCount(value)` | `uint`, `ulong`, `nuint` | `__gsharp_lzc_32`, `__gsharp_lzc_64` | Counts the number of leading zero bits. |
| `TrailingZeroCount(value)` | `int`, `uint`, `long`, `nint`, `ulong`, `nuint` | `__gsharp_tzc_32`, `__gsharp_tzc_64` | Counts the number of trailing zero bits. |
| `IsPow2(value)` | `int`, `uint`, `long`, `nint`, `ulong`, `nuint` | `__gsharp_is_pow2_{i32,u32,i64,u64}` | Returns whether the specified integer is a power of two. |
| `RoundUpToPowerOf2(value)` | `uint`, `ulong`, `nuint` | `__gsharp_round_up_pow2_{32,64}` | Rounds the integer up to the next power of two, wrapping `0` and values above `2^(W-1)` to `0`. |
| `Log2(value)` | `uint`, `ulong`, `nuint` | `__gsharp_log2_32`, `__gsharp_log2_64` | Returns the integer base-2 logarithm of the specified value. |
| `RotateLeft(value, offset)` | `uint`, `ulong`, `nuint` | `__gsharp_rotl32`, `__gsharp_rotl64` | Rotates the bits of the integer left. |
| `RotateRight(value, offset)` | `uint`, `ulong`, `nuint` | `__gsharp_rotr32`, `__gsharp_rotr64` | Rotates the bits of the integer right. |

#### Example

```csharp
// Execution Context: G# Kernel (GPU)
[GpuKernel]
public static void CalculatePopCount(uint[] data, int[] results)
{
    int tid = ThreadIndex.X + BlockIndex.X * BlockDimension.X;

    // Maps directly to the __popc hardware instruction
    results[tid] = System.Numerics.BitOperations.PopCount(data[tid]);
}
```

---

## 10.2 `System.Threading.Interlocked`

Standard .NET Interlocked operations are safely mapped to CUDA atomic instructions, allowing threads to perform synchronized memory operations without locks.

| .NET Method | Supported Types | CUDA/PTX Mapping |
| :--- | :--- | :--- |
| `Add(ref location, value)` | `int`, `long` | `__gsharp_atomicAdd` |
| `Exchange(ref location, value)` | `int`, `uint`, `ulong` (`atomicExch`); `long` (`__gsharp_atomicExch`) | `atomicExch`, `__gsharp_atomicExch` |
| `CompareExchange(ref location, value, comparand)` | `int`, `uint`, `long`, `ulong` | `__gsharp_atomicCAS` (Compare And Swap) |

The results are the C# results on every path: `Add` returns the new value and wraps on overflow
(`Interlocked.Add(ref x, 1)` with `x == int.MaxValue` returns `int.MinValue`), and the `long` overloads return a signed
`long` (CUDA has only `unsigned long long` atomics; the generated code converts the result back).

> [!NOTE]
> **Interlocked vs Gpu.AtomicAdd**
> 
> G# supports both `System.Threading.Interlocked` and `Gpu.AtomicAdd`. How should you choose?
>
> Use `Interlocked` (recommended) for standard integer atomics, such as `Interlocked.Add(ref myInt, 1)`. It is the C# standard, so your code stays portable and works with the CPU fallback modes.
>
> Use `Gpu.AtomicAdd` when you need atomic operations on `float` or `double`. The standard .NET BCL does not offer floating-point atomic additions through `Interlocked`, but GPU hardware does. `Gpu.AtomicAdd` gives you those hardware-accelerated floating-point atomics.

---

## 10.3 `System.Math` and `System.MathF`

> [!NOTE]
> **Performance and Precision Considerations:**
> When using standard Math functions, be cautious of unintended double-precision promotion. For a detailed breakdown of precision vs. performance on GPU architectures, and why `float` is heavily favored over `double`, see the **[Precision and Performance Guide](../04_guides/05_precision_and_performance_guide.md)**.

A wide variety of standard mathematical operations are mapped to the CUDA `math_functions.h` standard library.
_(Note: These functions adhere to IEEE-754 precision. For raw, uncompromised speed at the cost of slight precision loss, use `Kassyi.GSharp.Core.FastMath` instead)._

| .NET Method | CUDA Mapping (MathF - Single Float) | CUDA Mapping (Math - Double) |
| :--- | :--- | :--- |
| `Math.Abs` / `MathF.Abs` | `fabsf` | `fabs` |
| `Math.Min` / `MathF.Min` / `float.Min` / `double.Min` | `__gsharp_min_f32` | `__gsharp_min_f64` |
| `Math.Max` / `MathF.Max` / `float.Max` / `double.Max` | `__gsharp_max_f32` | `__gsharp_max_f64` |
| `float.MinNumber` / `double.MinNumber` | `__gsharp_min_number_f32` (`fminf`) | `__gsharp_min_number_f64` (`fmin`) |
| `float.MaxNumber` / `double.MaxNumber` | `__gsharp_max_number_f32` (`fmaxf`) | `__gsharp_max_number_f64` (`fmax`) |
| `MathF.MaxMagnitude` / `float.MaxMagnitude`, `Math.MaxMagnitude` / `double.MaxMagnitude` | `__gsharp_max_magnitude_f32` | `__gsharp_max_magnitude_f64` |
| `MathF.MinMagnitude` / `float.MinMagnitude`, `Math.MinMagnitude` / `double.MinMagnitude` | `__gsharp_min_magnitude_f32` | `__gsharp_min_magnitude_f64` |
| `MathF.CopySign` / `float.CopySign`, `Math.CopySign` / `double.CopySign` | `__gsharp_copysign_f32` | `__gsharp_copysign_f64` |
| `MathF.ILogB` / `float.ILogB`, `Math.ILogB` / `double.ILogB` | `__gsharp_ilogb_f32` | `__gsharp_ilogb_f64` |
| `Math.Sign` / `MathF.Sign` / `float.Sign` / `double.Sign` (`float`, `double`) | `__gsharp_sign_f32` | `__gsharp_sign_f64` |
| `Math.Sqrt` / `MathF.Sqrt` | `sqrtf` | `sqrt` |
| `Math.Exp` / `MathF.Exp` | `expf` | `exp` |
| `Math.Log` / `MathF.Log` | `logf` | `log` |
| `Math.Sin` / `MathF.Sin` | `sinf` | `sin` |
| `Math.Cos` / `MathF.Cos` | `cosf` | `cos` |
| `Math.Tan` / `MathF.Tan` | `tanf` | `tan` |
| `Math.Round(double)` / `MathF.Round(float)` | `rintf` | `rint` |
| `Math.Ceiling` / `MathF.Ceiling` | `ceilf` | `ceil` |
| `Math.Floor` / `MathF.Floor` | `floorf` | `floor` |
| `Math.Pow` / `MathF.Pow` | `powf` | `pow` |

#### NaN, Rounding, and Integer Overloads

`Math.Max`, `Math.Min`, `MathF.Max`, `MathF.Min`, `float.Max`, `float.Min`, `double.Max`, and `double.Min` propagate NaN. They follow the .NET / IEEE 754:2019 `maximum` / `minimum`: the result is NaN if either input is NaN, and `+0.0 > -0.0`. On sm_80+, `float` uses a single `max.NaN.f32` instruction, and `double` adds a NaN check.

`float.MaxNumber` / `MinNumber` and `double.MaxNumber` / `MinNumber` ignore NaN inputs instead. `MaxNumber` maps to `fmaxf` / `fmax` and `MinNumber` to `fminf` / `fmin`, one instruction each for both types. To test for NaN, use `float.IsNaN` rather than payload equality, because CUDA NaN payloads can differ from .NET.

`MaxMagnitude`, `MinMagnitude`, and `CopySign` are bit operations. They return one of their operands, or the operand with the sign of the other, so the payload of a NaN and the sign of a zero are kept, unlike `Max` and `Min` above. `MaxMagnitude(-2, 2)` is `2`, and `MinMagnitude(-2, 2)` is `-2`. `ILogB` returns `int.MinValue` for `0`, and `int.MaxValue` for NaN and infinities (the `ilogb` of CUDA returns `INT_MIN` for NaN, so it is not used).

`Math.Sign` of a `float` or `double` throws `ArithmeticException` for NaN, as in C#, on the native CPU build, the managed path, and the checked CUDA build. The release CUDA build does not test for NaN (§6.3 of the [semantics charter](../01_language/06_semantics.md)), so the value it gives for NaN is not defined.

`Math.Clamp` compares against `min` first, as .NET does. So `Math.Clamp(float.NaN, 0f, 1f)` is `NaN`, and the sign of zero is preserved.

`Math.Round` / `MathF.Round` round half to even (`Math.Round(2.5) == 2`) through `rint` / `rintf`, not `round`. Only the single-argument `double` and `float` overloads are supported. Overloads that take digits, `MidpointRounding`, or `decimal` report [`GSH0109`](diagnostics/GSH0109.md).

`Math.Min`, `Math.Max`, and `Math.Clamp` also support `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `nint`, and `nuint`. `Math.Abs` (`sbyte`, `short`, `int`, `long`, `nint`) throws `OverflowException` on `MinValue`, as in C#. `Math.Sign` supports `sbyte`, `short`, `int`, `long`, `nint`, `float`, and `double`. `Math.BigMul` supports `int * int` (a `long`), `uint * uint` (a `ulong`), and the `out` forms of `long`, `ulong`, `nint`, and `nuint`, which return the high half and write the low half. `BigMul` forms that return `Int128` or `UInt128`, and the tuple overloads of `Math.DivRem`, report [`GSH0109`](diagnostics/GSH0109.md). `Math.DivRem(a, b, out remainder)` of `int` and `long` divides as `/` and `%` do (§6.4). Constants (`Math.PI`, `Math.E`, `MathF.PI`) emit their literal values.

The C++ dialect maps the same members as CUDA. Any other member or generic math overload (such as `Math.Round(double, int)`, `MathF.Cbrt`, `int.Max`, or `float.Clamp`) reports [`GSH0109`](diagnostics/GSH0109.md).

```csharp
// Execution Context: G# Kernel (GPU)
float a = float.NaN;
float b = 3.5f;

float propagated = MathF.Max(a, b);       // NaN (IEEE maximum, matches .NET)
float ignored    = float.MaxNumber(a, b); // 3.5f (single fmaxf instruction)
```

---

## 10.4 `System.MemoryExtensions.Sort`

`Sort` sorts a span (and optional paired items) in place on the calling thread. It is **not** a cooperative sort: calling it from every thread on the same span causes a data race. Guard shared-span sorts so only one thread runs them (for example `if ((ThreadIndex.X | ThreadIndex.Y | ThreadIndex.Z | BlockIndex.X | BlockIndex.Y | BlockIndex.Z) == 0)`).

Both the CUDA and CPU dialects use a zero-allocation port of .NET's introsort (`ArraySortHelper`, dotnet/runtime commit `e750854de9`, MIT License; see `THIRD-PARTY-NOTICES.txt`). Every path produces exactly the same order as .NET, including the order of equal keys, NaN keys first, and `-0.0 == 0.0`. A comparer struct is copied once and reused for the entire sort, matching .NET 10.

```csharp
// Execution Context: G# Kernel (GPU)
public readonly struct DescendingIntComparer : IComparer<int>
{
    public int Compare(int x, int y) => x < y ? 1 : x > y ? -1 : 0; // int.CompareTo is GSH0109
}

[GpuKernel]
public static void SortSlices(int[] data, int sliceLen)
{
    int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
    Span<int> slice = data.AsSpan(tid * sliceLen, sliceLen);

    slice.Sort(new DescendingIntComparer()); // ✅ Custom IComparer<T> struct
    slice.Sort((x, y) => x < y ? -1 : x > y ? 1 : 0); // ✅ Inline Comparison<T> lambda
}
```

| Overload | Supported form |
| :--- | :--- |
| `Sort(span)` | Elements that are a number other than `nint` and `nuint`, `char`, `bool` or an enum (ordered by value), or a user struct that implements `IComparable<T>` in the same compilation |
| `Sort(span, comparer)` | A non-generic user struct that implements one `IComparer<T>` in the same compilation; `null` and `Comparer<T>.Default` sort by the default order |
| `Sort(span, comparison)` | A lambda or a `[GpuDeviceFunction]` method group |
| `Sort(keys, items)` | As `Sort(span)`; each item moves with its key |
| `Sort(keys, items, comparer)` | As `Sort(span, comparer)` |
| `Sort(keys, items, comparison)` | As `Sort(span, comparison)` |

Everything else is reported as `GSH0003` at the argument that causes it: a comparer that is a class, an interface or a generic struct, a comparer struct that implements `IComparer<T>` for more than one `T`, a `Comparison<T>` variable or `null`, elements without a default order (`nint` and `nuint` keys included), and named arguments in another order than the parameters.

The span, the items and the comparer are evaluated once each, in the C# order. As in .NET, keys and items of different lengths throw `ArgumentException`, and so does a comparer whose results are inconsistent when the partition scan runs past the span. A failure inside the comparison is wrapped as .NET wraps it: an index out of range becomes `ArgumentException`, anything else `InvalidOperationException`. On the CPU paths these are the .NET exceptions; on CUDA the kernel stops with a trap.

---

## 10.5 `System.Span<T>`, `System.ReadOnlySpan<T>`, `System.MemoryExtensions`, and `System.Array`

In addition to `MemoryExtensions.Sort`, G# maps the following slice, view, and in-place mutation members of `Span<T>`, `ReadOnlySpan<T>`, `MemoryExtensions`, and `System.Array` on both the CUDA and CPU dialects. As with `Sort`, each write call executes sequentially in the calling thread; to mutate a shared buffer once, guard the call so only one thread runs it or assign each thread a disjoint slice (for example `data.AsSpan(gtid * k, k)`).

| Member / Overload | Supported Receiver / Arguments | Behavior |
| :--- | :--- | :--- |
| `Span<T>.Length`, `ReadOnlySpan<T>.Length`, `Array.Length` | `Span<T>`, `ReadOnlySpan<T>`, `T[]` | Element count (`int`). |
| `Span<T>.IsEmpty`, `ReadOnlySpan<T>.IsEmpty` | `Span<T>`, `ReadOnlySpan<T>` | `true` when `Length == 0`. |
| `Span<T>.Empty`, `ReadOnlySpan<T>.Empty` | Static property | An empty span (`Length == 0`). |
| `Span<T>.Slice(int)`, `Slice(int, int)` | `Span<T>`, `ReadOnlySpan<T>` | Returns a sub-span view without copying. |
| `MemoryExtensions.AsSpan<T>(T[])`, `AsSpan<T>(T[], int)`, `AsSpan<T>(T[], int, int)` | `T[]` | Views the array or a sub-range as a `Span<T>`. |
| `Span<T>.Fill(T)` | `Span<T>` | Sets every element of the span to the value. |
| `Span<T>.Clear()` | `Span<T>` | Resets every element of the span to `default(T)`. |
| `Span<T>.CopyTo(Span<T>)`, `ReadOnlySpan<T>.CopyTo(Span<T>)`, `MemoryExtensions.CopyTo<T>(T[], Span<T>)` | `Span<T>`, `ReadOnlySpan<T>`, `T[]` source; `Span<T>` destination | Copies all source elements to the destination with `memmove` overlap semantics. If `destination.Length < source.Length`, throws `ArgumentException` on CPU or traps on CUDA without modifying the destination. |
| `Span<T>.TryCopyTo(Span<T>)`, `ReadOnlySpan<T>.TryCopyTo(Span<T>)` | `Span<T>`, `ReadOnlySpan<T>` source; `Span<T>` destination | Copies all source elements and returns `true` when `destination.Length >= source.Length`; otherwise leaves the destination unchanged and returns `false`. |
| `MemoryExtensions.Reverse<T>(Span<T>)`, `MemoryExtensions.Reverse<T>(T[])` | `Span<T>`, `T[]` | Reverses the elements of the span or array in place. |
| `Array.Fill<T>(T[], T)`, `Array.Fill<T>(T[], T, int, int)` | `T[]` | Fills the whole array or the `(startIndex, count)` slice. |
| `Array.Clear(Array)`, `Array.Clear(Array, int, int)` | `T[]` | Clears the whole array or the `(index, length)` slice. |
| `Array.Reverse(Array)`, `Array.Reverse<T>(T[])`, `Array.Reverse(Array, int, int)`, `Array.Reverse<T>(T[], int, int)` | `T[]` | Reverses the whole array or the `(index, length)` slice in place. |
| `Array.Copy(Array, Array, int)`, `Array.Copy(Array, int, Array, int, int)` | `T[]` source and destination (`int` indices/length) | Copies `length` elements from source to destination with `memmove` overlap semantics. |
| `Array.Sort<T>(T[])`, `Array.Sort<TKey, TValue>(TKey[], TValue[])` | `T[]` | Sorts the 1D array in place using the same introsort rules as `MemoryExtensions.Sort` (§10.4). |

All other members and overloads of `Span<T>`, `ReadOnlySpan<T>`, `MemoryExtensions`, and `System.Array`—including search and comparison helpers (`IndexOf`, `Contains`, `SequenceEqual`, `StartsWith`, `EndsWith`, `BinarySearch`), `Replace` overloads, `ToArray`, `AsSpan` overloads taking `Index` or `Range`, `GetPinnableReference`, non-generic or range/comparer `Array.Sort` overloads, and uninvoked method groups—are rejected at compile time with `GSH0003`.

---

## 10.6 `System.Nullable<T>`

G# supports value-type nullability inside GPU device code without heap allocations. The compiler lowers `Nullable<T>` structs and their query/access methods directly into C++ structs and conditional expressions while preserving C# evaluation order and side-effect guarantees.

| Member / Overload | Supported Types | Behavior & Lowering |
| :--- | :--- | :--- |
| `Nullable<T>.HasValue` | Any value type `T` | Evaluates to `true` if a value is present; mapped to the `.HasValue` field. |
| `Nullable<T>.Value` | Any value type `T` | Retrieves the underlying value; mapped to the `.Value` field. |
| `Nullable<T>.GetValueOrDefault()` | Any value type `T` | Evaluates to `(opt.HasValue ? opt.Value : default(T))`. |
| `Nullable<T>.GetValueOrDefault(T fallback)` | Any value type `T` | Evaluates to `(opt.HasValue ? opt.Value : fallback)`. |

When evaluating the receiver or the fallback argument involves potential side effects or expressions that cannot safely be repeated or skipped, the transpiler emits sequenced evaluation using temporary variables to strictly uphold C#'s evaluation order.

## See also

### Architecture

- [2. Compiler and Runtime Architecture](../02_architecture/00_index.md)
- [1. Generator Architecture (`Kassyi.GSharp.Compiler`)](../02_architecture/01_aot_transpiler.md)

### BCL API > Attributes

- [Attributes](attributes/00_index.md)
- [Kassyi.GSharp.Core: Advanced Mapping Attributes](attributes/AdvancedMappingAttributes.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [Advanced: Extending GpuBigInt with Custom Algorithms](../04_guides/08_advanced_custom_math_kernels.md)

