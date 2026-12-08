---
title: "4. BigNum (BigInt/BigFloat) Internal Architecture"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document details the internal compiler implementation, data layout, and mathematical algorithms used under the hood for the `GpuBigInt` and `G..."
---

# 4. BigNum (BigInt/BigFloat) Internal Architecture

This document details the internal compiler implementation, data layout, and mathematical algorithms used under the hood for the `GpuBigInt` and `GpuBigFloat` modules.

*Note: You do not need to understand this to use the math modules.*

---

## 4.1 GpuBigFloat Architecture

### 4.1.1 Overview & Core Architecture

Arbitrary-precision GPU floating-point operations require predictable memory access, zero dynamic heap allocations, and zero dynamic dispatch. The module defines two primary floating-point value types:

1. **`GpuBigUFloat`**: Unsigned arbitrary-precision floating-point number.
2. **`GpuBigFloat`**: Signed arbitrary-precision floating-point number wrapping `GpuBigUFloat`.

#### 4.1.1.1 Structural Layout & Memory Safety

The floating-point types are small host-side structs with sequential layout (`[StructLayout(LayoutKind.Sequential)]`).
The digits are not in the struct: the significand is a `GpuBigUInt`, a handle to limbs in GPU device memory.

```csharp
// Execution Context: Host (CPU)
namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum;

// A handle to an unsigned big integer whose limbs are in GPU device memory
[StructLayout(LayoutKind.Sequential)]
public readonly partial struct GpuBigUInt
{
    public GpuWorkspace Workspace { get; }
    public GpuBigIntMemoryHandle Handle { get; }
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBigUFloat
{
    public GpuBigUInt Significand { get; }
    public int Exponent { get; }
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBigFloat
{
    public GpuBigUFloat UFloat { get; }
    public bool IsNegative { get; }
}
```

| Field | Meaning |
| :--- | :--- |
| `Significand` (mantissa) | A `GpuBigUInt` holding the significant digits |
| `Exponent` | 32-bit signed integer representing the binary power ($2^{\text{Exponent}}$) |
| `IsNegative` | Sign flag: `true` for negative, `false` for non-negative |

The limbs of the significand are in GPU device memory, allocated from the pool of its `GpuWorkspace` (`GpuWorkspace.MemoryManager`). The length is chosen per value, not fixed by the type.

The structs themselves allocate nothing on the managed heap, but the significand owns a device buffer. `GpuBigUInt`, `GpuBigUFloat` and `GpuBigFloat` implement `IDisposable` (through `IGpuBigNumber<TSelf>`), and `Dispose()` returns the buffer to the workspace pool.

`GpuBigUInt<TSize>` is a different type. It is a value type whose limbs are an inline array (`TSize`, such as `LimbBuffer4`) in the struct itself, with no device allocation. It backs the fixed-width integers of [§4.1.7.1](#4171-concrete-fixed-size-wrappers) (`GpuUInt128`, `GpuUInt256`, `GpuUInt512`).

---

### 4.1.2 Radix Point Alignment (Bit-Shifting)

When performing addition ($A + B$) or subtraction ($A - B$), the operands must be aligned to a common radix point before significand operations.

Given two operands:
$$A = (-1)^{S_A} \cdot M_A \cdot 2^{E_A}$$
$$B = (-1)^{S_B} \cdot M_B \cdot 2^{E_B}$$

#### 4.1.2.1 Alignment Algorithm

1. Compute the exponent difference $\Delta E = |E_A - E_B|$.
2. Set the common target exponent $E_{\text{common}} = \max(E_A, E_B)$.
3. Shift the significand of the operand with the smaller exponent right by $\Delta E$ bits: if $E_A < E_B$, $M_A' = M_A \gg \Delta E$; if $E_B < E_A$, $M_B' = M_B \gg \Delta E$.

If $\Delta E \ge \text{BitLength}(M)$, the smaller operand's significand shifts completely past the precision window. Shifted-out bits are collapsed into a **Sticky Bit** ($S$) to preserve rounding accuracy during IEEE 754 ties-to-even evaluation.

---

### 4.1.3 Normalization & Rounding

#### 4.1.3.1 Normalization Process

Following an arithmetic operation, the resulting significand $M_{\text{raw}}$ may overflow (carry out) or underflow (leading zeros). Normalization adjusts $M_{\text{raw}}$ so that its Most Significant Bit (MSB) aligns with the top bit of the allocated significand size:

1. **Overflow Normalization**:
   If addition produces a carry bit, shift $M_{\text{raw}}$ right by 1 bit and increment $E$:
   $$M_{\text{norm}} = M_{\text{raw}} \gg 1, \quad E_{\text{norm}} = E_{\text{common}} + 1$$
2. **Underflow Normalization**:
   If subtraction results in leading zeros, compute Leading Zero Count $\text{LZC}(M_{\text{raw}})$, shift $M_{\text{raw}}$ left by $\text{LZC}$, and decrement $E$:
   $$M_{\text{norm}} = M_{\text{raw}} \ll \text{LZC}, \quad E_{\text{norm}} = E_{\text{common}} - \text{LZC}$$

#### 4.1.3.2 Rounding

There is one rounding, toward zero, and no rounding mode. A result keeps $p = 32n$ bits for the $n$ words of its significand and the discarded low bits are dropped, so a value that fits in $p$ bits is exact. See [Rounding](../03_bcl_api/math_bignum/gpu_big_float/00_index.md#rounding) for the operations it covers and the exponent overflow rule.

---

### 4.1.4 Algorithmic Complexity

Because floating-point operations ultimately delegate to integer significand arithmetic (plus exponent manipulation and bit-alignment), the computational time complexity scales with the configured precision ($N$ words):

| Operation | Total work | Steps |
| :--- | :--- | :--- |
| Addition / Subtraction | $\mathcal{O}(N)$ | Compute $\Delta E$, shift the significand ($\mathcal{O}(N)$), parallel ripple-carry addition ($\mathcal{O}(N)$), normalize ($\mathcal{O}(N)$) |
| Multiplication | $\mathcal{O}(N \log N)$ | Add exponents ($\mathcal{O}(1)$); multiply significands with the underlying `GpuBigInt` NTT logic ($\mathcal{O}(N \log N)$) |
| Division | $\mathcal{O}(N \log N)$ | Subtract exponents ($\mathcal{O}(1)$); divide significands with Newton-Raphson iteration ($\mathcal{O}(N \log N)$) |

---

### 4.1.5 Boundary Conditions & Edge Cases

| Boundary Condition | Expected Behavior |
| :--- | :--- |
| **Zero Significand** | Represented as $M = 0$ and $E = 0$. $0 + X = X$ and $0 \times X = 0$. |
| **Exact Power of Two** | $M$ has exactly 1 bit set. Alignment and normalization preserve bit position. |
| **Exponent Overflow** | Exponent exceeds `int.MaxValue`. The current implementation triggers checked-arithmetic overflow. |
| **Exponent Underflow** | Exponent drops below `int.MinValue`. The current implementation triggers checked-arithmetic underflow. |
| **Maximum Shift ($\Delta E \ge \text{Bits}$)** | Smaller operand becomes 0 with Sticky Bit $S = 1$ if any non-zero bits were shifted out. |
| **Sign Equivalence ($+0$ vs $-0$)** | Signed float $-0$ and $+0$ compare equal ($+0 == -0$). |

---

### 4.1.6 Preconditions & Invariants

1. **Unmanaged Type Constraint**: Type parameter `TSize` must be `unmanaged` to allow raw memory copy and GPU kernel execution.
2. **Static Alignment Invariant**: Field offsets for `Significand`, `Exponent`, and `IsNegative` are fixed at compile time.
3. **No Dynamic Allocation**: No `new` heap allocations occur inside device-side floating-point logic.

---

### 4.1.7 C# 12 Ergonomics & Developer Experience (DX)

To provide an intuitive, zero-allocation developer experience natively in C#, the module leverages advanced C# 12 features such as `[InlineArray]` and `[CollectionBuilder]`.

#### 4.1.7.1 Concrete Fixed-Size Wrappers

Instead of requiring users to specify generic size parameters (e.g., `GpuBigUInt<LimbBuffer4>`) and define
`global using` aliases, the module provides ready-to-use concrete wrapper types for common precisions:

- **Fixed-Width Integers**: `GpuUInt128`, `GpuUInt256`, `GpuUInt512`

These structs act as ultra-thin, zero-overhead wrappers around `GpuBigUInt<LimbBuffer4>`, `GpuBigUInt<LimbBuffer8>`, and
`GpuBigUInt<LimbBuffer16>`. They provide implicit conversions and operator overloads for seamless arithmetic.

#### 4.1.7.2 Zero-Allocation Collection Expressions

Traditional C# arrays (`new uint[] { 1, 2 }`) allocate memory on the managed heap, which is strictly prohibited for GPU device-side execution. To solve this, the module implements zero-allocation initialization using C# 12 Collection Expressions:

```csharp
// Execution Context: Host (CPU)
// Seamlessly initializes a 128-bit GPU big integer from an array-like syntax.
// The C# compiler optimizes this into a stack/register allocated sequence.
GpuUInt128 significand = [0xFFFFFFFF, 0x00000000, 0x00000000, 0x00000000];
```

Two attributes make this work. `[InlineArray]` defines the zero-allocation, fixed-size backing buffers (`LimbBuffer4`, `LimbBuffer8`, `LimbBuffer16`).

`[CollectionBuilder]` decorates the fixed-width integer structs (`[CollectionBuilder(typeof(GpuUInt128), nameof(GpuUInt128.Create))]`). It intercepts the `[ ... ]` syntax and copies a `ReadOnlySpan<uint>` into the inline limb arrays. This never triggers a heap allocation and does not rely on boxed `IEnumerable<T>` interfaces.

---

## 4.2 GpuBigInt Architecture

### Algorithmic Complexity

Because floating-point operations ultimately delegate to integer significand arithmetic (plus exponent manipulation and bit-alignment), the computational time complexity scales with the configured precision ($N$ words):

| Operation | Complexity | Algorithm / Notes |
| :--- | :--- | :--- |
| **Addition / Subtraction** | $\mathcal{O}(N)$ | Highly parallelized across CUDA blocks. |
| **Multiplication** | $\mathcal{O}(N \log N)$ | Number Theoretic Transform (NTT) / Fast Fourier Transform (FFT). |
| **Division** | $\mathcal{O}(N \log N)$ | Newton-Raphson Iteration (utilizing NTT Multiplication). |
| **Square Root** | $\mathcal{O}(N \log N)$ | Newton-Raphson inverse square root (one cooperative mega-kernel up to `GpuWorkspace.SqrtPrecisionDoublingThresholdWords` root words), one multiplication and an exact correction to the floor; above the threshold, a half-precision inverse square root by host-driven precision doubling, one Karp-Markstein step and the same correction. |
| **Power of 10** | $\mathcal{O}(N \log N)$ | Binary Exponentiation (dominated by NTT multiplication). |
| **Bitwise Operations** | $\mathcal{O}(N)$ | Approaching $\mathcal{O}(1)$ step time due to massive parallelism. |
| **GCD** | $\mathcal{O}(N^2)$ to $\mathcal{O}(N \log^2 N)$ | Lehmer's GCD algorithm optimized for GPU execution. |
| **ModPow** | $\mathcal{O}(K \cdot N \log N)$ | Binary Exponentiation with Montgomery/Barrett Reduction ($K$ = bit-length of $b$). |
| **Fermat PRP Loop** | $\mathcal{O}(E \cdot N \log N)$ | Fermat PRP test of $2^{2E+1} - 2^E + 11$: a chain of $2E + 1$ NTT squarings, each reduced by a three-pass fold, under the Gerbicz-Li check. |
| **BBP Verification** | $\mathcal{O}(N \log N \cdot \log D)$ | BBP Formula with Modular Exponentiation ($D$ = hex digits). |

### Multi-Engine Architecture

The module utilizes a highly decoupled **Multi-Engine Execution Model** (`GpuExecutionEngine`). The physical file structure is divided into specific domains (`Kernels/`, `Providers/`, `Contexts/`, `Interop/`) to maintain modularity.

```mermaid
flowchart LR
    Host["C# GpuBigInt (Host Wrapper)"] --> Context["GpuWorkspace"]
    Context -->|Provider| AOT["GSharpKernelProvider (AOT Fatbin)"]
    Context -->|Fallback| CPU["CSharpCpuBigIntProvider (Native CPU)"]
```

The host wrapper, C# `GpuBigInt`, is an `IDisposable` `readonly struct` that owns a `GpuBigUInt` (the handle to the GPU device memory) and a sign. It provides the high-level API for the host application to allocate, copy, and invoke operations.

The G# kernel engine (`GpuExecutionEngine.GSharpAot`) is handled by `Providers/GSharpKernelProvider.cs`. It dispatches to compiled G# device kernels, written in C# with `[GpuKernel]` and compiled Ahead-Of-Time into GPU FATBIN modules.

The CPU fallback backend (`CSharpCpuBigIntProvider`) runs purely on the CPU. It executes identical arithmetic logic deterministically on the host CPU, for non-GPU testing and debugging.

### Precision-Doubling Inverse Square Root

This section applies to a `SqrtFloor` root wider than `GpuWorkspace.SqrtPrecisionDoublingThresholdWords`.

#### Problem

Let $n$ be the number of words of the root, and let $A$ be the top $w = n + 1$ words of the operand, so that $A$ has $32w$ or $32w - 1$ bits. We want an approximation of $1 / \sqrt{A}$ at the precision the square root step needs. At a precision of $p$ words, the target value is

$$Y^\ast(p) = \frac{2^{16w - 2 + 32p}}{\sqrt{A}}.$$

#### Method

Newton's method for $1 / \sqrt{A}$ replaces an approximation $Y$ by a correction proportional to $Y\,(1 - A Y^2)$. Each step roughly doubles the number of correct bits, so there is no point in running early steps at full precision. The iteration therefore runs in stages $p_1 < p_2 < \dots < p_K$ of growing precision, each with about twice the words of the one before:

$$p_K = p_y = \max\left(3, \left\lfloor \frac{n}{2} \right\rfloor + 1\right), \qquad p_{k-1} = \left\lceil \frac{p_k}{2} \right\rceil + 1.$$

The one exception is a stage of 3 words, for which the formula would give 3 again: it is preceded by a stage of 2 words. The schedule thus starts at a first stage of $p_1 = 2$ words, whose value comes from an initial guess with about 30 correct bits.

#### One stage in fixed point

Let $p$ be the precision of the stage and $d_w = \max(2, \lceil p / 2 \rceil)$. The input $Y$ of a stage is the result of the stage before, multiplied by $2^{32(p - p_{k-1})}$, and $Y_t$ is the top $d_w$ words of $Y$. A stage computes, in this order,

$$S = \left\lfloor \frac{Y^2}{2^{32(p - 1)}} \right\rfloor, \qquad A_k = \left\lfloor \frac{A}{2^{32(w - p - 1)}} \right\rfloor,$$

$$D = \left\lfloor \frac{2^{64p + 60} - A_k S}{2^{32p + 60}} \right\rfloor, \qquad \Delta Y = \left\lfloor \frac{Y_t D}{2^{32 d_w + 1}} \right\rfloor,$$

and sets $Y' = Y + \Delta Y$.

Here $S$ is $Y^2$ scaled to $p$ words and $A_k$ is $A$ cut to $p + 1$ words. When $A$ has fewer words than that ($w < p + 1$, only for $n \le 2$), $A_k = A \cdot 2^{32(p + 1 - w)}$ instead, which is exact. $D$ is the scaled residual $1 - A Y^2$, which can be negative, and $\Delta Y$ is the Newton correction. These four floors and the cut of $Y$ to $Y_t$ are the only roundings in a stage; every other product is exact.

#### Error bound

**Proposition.** Let $w \ge 2$, and let the input $Y_0$ of the first stage satisfy

$$Y_0 \le Y^\ast(2), \qquad \frac{Y^\ast(2) - Y_0}{Y^\ast(2)} \le 5 \cdot 2^{-32}.$$

Then in every stage

$$|D| < 2^{32 d_w - 1},$$

with at least 24 bits to spare, and every stage with $p_k \ge 3$ satisfies

$$-\frac{5}{4} - 2^{-21} < Y_k - Y^\ast(p_k) < 2^{-29}.$$

The error bound is relative: read as an absolute error, the hypothesis would allow errors four times as large, and the constants above would not hold. The initial guess meets the hypothesis: it is strictly below $Y^\ast(2)$, with a relative error below $5 \cdot 2^{-32} \approx 2^{-29.678}$ (`InitialGuessSquareRootFromLeadingBits`).

Both constants are tight. The 24 spare bits are reached at $p = 3$, and a bound of $1$ in place of $\frac{5}{4}$ fails for $w = 2$, $A = 2^{62} + 1$.

**Corollary.** Let $P = 16w - 2 + 32 p_y = 16n + 14 + 32 p_y$ be the exponent of $Y^\ast(p_y)$, and let $y = Y - 2$, where $Y$ is the value of the last stage. Then

$$0 \le \left\lfloor \frac{2^P}{\sqrt{A}} \right\rfloor - y \le 3,$$

that is, $y$ is never above the true inverse root and at most 3 below it. This is the input of the square root step below. The difference is in fact at least 1, and 3 is reached at $A = 2^{32w - 2}$; the step below needs only the bound as stated.

#### Implementation notes

- The host runs the stages with ordinary launches (`GpuBigIntDivRem.InverseSqrtDoubling.cs`); `ApproximateInverseSqrt` always uses the cooperative mega-kernel.
- The first stage reads `InitialGuessSquareRootFromLeadingBits(A, 16w + 62)` directly into its top two words.
- The device has only unsigned multiplication, shifts and modular addition. $D$ is therefore stored as $D + 2^{32 d_w - 1}$, which is non-negative by the proposition, and the product is formed as $Y_t (D + 2^{32 d_w - 1}) - Y_t \cdot 2^{32 d_w - 1}$ modulo $2^{32(p + d_w + 1)}$. No synchronization is needed for the sign.
- Debug builds check the bound on $D$ on the device (`BigIntWideOps.CheckFitsBits`); release builds launch nothing for it.
- The last stage feeds the square root step directly, without a full-width shift of $Y$.

### Karp-Markstein Square Root

This section applies to `SqrtFloor` above `GpuWorkspace.SqrtPrecisionDoublingThresholdWords` (`GpuBigIntDivRem.SqrtKarpMarkstein.cs`).

#### Problem

Let $a$ be the operand and $n$ the number of words of its root. We want $\lfloor \sqrt{a} \rfloor$. Write

$$w = n + 1, \qquad A = \left\lfloor \frac{a}{2^{32(n - 1)}} \right\rfloor, \qquad j = \left\lfloor \frac{n}{2} \right\rfloor.$$

#### Method

Running the precision doubling all the way to full precision would be wasteful. The Karp–Markstein idea is to stop at half precision: a half-precision root $s$ and the half-precision inverse root $y$ from the previous section give the full root by one correction proportional to $y\,(a - s^2)$.

#### Constants

The step uses three exponents:

$$h = 16(n + 1), \qquad P = 16n + 14 + 32 p_y, \qquad T = 32n - 1.$$

$h$ is the bit length of the half root: $A = \lfloor a / 2^{64n - 2h} \rfloor$ and $s = s_0 \cdot 2^{32n - h}$. $P$ is the scale of $y \approx 2^P / \sqrt{A}$, and $T$ is the shift of the remainder. The shift of the correction then follows:

$$u = P + 32n - h + 1 = T + 32 p_y,$$

so that $2^{P - u} / \sqrt{A} \approx 1 / (2 \sqrt{a})$.

These values put every cut on a word boundary. $A$ is the top $n + 1$ words of $a$, $y$ has $p_y$ words, and $\delta$ is the part of $y\,d'$ above word $p_y$. With them the bound below holds with a margin of about half a unit. Smaller exponents may work, but G# neither uses nor proves them.

#### Algorithm

Take $y = Y - 2$ from the previous section, so that $0 \le \lfloor 2^P / \sqrt{A} \rfloor - y \le 3$.

1. Half-precision root:

   $$A_t = \left\lfloor \frac{A}{2^{32j}} \right\rfloor, \qquad s_0 = \left\lfloor \frac{A_t\, y}{2^{P - 32j}} \right\rfloor, \qquad s = s_0 \cdot 2^{16n - 16}.$$

2. Remainder:

   $$d_{hi} = A - s_0^2, \qquad d' = \left\lfloor \frac{d_{hi}}{2^{31}} \right\rfloor = \left\lfloor \frac{a - s^2}{2^T} \right\rfloor.$$

3. Correction:

   $$\delta = \left\lfloor \frac{y\, d'}{2^{32 p_y}} \right\rfloor, \qquad r'' = s + \delta.$$

#### Error bound

**Proposition.** For every $n \ge 1$,

$$r'' - \left\lfloor \sqrt{a} \right\rfloor \in \{-1, 0\}.$$

So `SqrtFloorCorrection` needs at most one step to reach $\lfloor \sqrt{a} \rfloor$.

#### Implementation notes

- Word counts: $A_t$ has $\lceil n / 2 \rceil + 1$ words, $s_0$ has $\lfloor n / 2 \rfloor + 1$, $d_{hi}$ has $\lceil n / 2 \rceil + 1$, $d'$ has $\lceil n / 2 \rceil$, and $r''$ has $n$.
- $d_{hi}$ is a checked subtraction. It stays below $2^{16n + 21}$, and $d'$ below $2^{16n - 10}$; both follow from $2^P / \sqrt{A} - y < \frac{13}{4} + 2^{-21}$, which the Proposition of the previous section gives, and not from the Corollary alone. Debug builds check only that $d'$ fits its $\lceil n / 2 \rceil$ words (`BigIntWideOps.CheckFitsBits`). $r''$ is a checked addition.
- $\delta$ is the top $\lceil n / 2 \rceil$ words of $y d'$, read in place without a copy.
- The correction computes $a - r''^2$ from $r''^2$: on this NTT one squaring costs less than the two products of $d - 2 s \delta - \delta^2$.

### Cooperative Mega-Kernel NTT

The Newton mega-kernels multiply inside one cooperative launch of `G` blocks of `B` threads (`G <= ` SM count), in
one of two digit widths:

| Kernel | Digits | Primes | Transform length `M` |
| :--- | :--- | ---: | :--- |
| `InverseSqrtNewtonRaphsonMegaKernel`, `ReciprocalNewtonRaphsonMegaKernel` | 32-bit (the words of the operands, reduced modulo each prime) | 3 | the smallest power of two that holds the words of the product, at least 2 (`TransformLengthFor32`) |
| `ModPowNttMegaKernel` | 16-bit (two digits per word) | 2 | the power of two that holds twice the words of the product (`TransformLengthFor16`) |

The primes are stored as contiguous residue columns of `M` words in one buffer (`NttResidues.Words`, `3M` or `2M` words). Twiddle tables always hold all three primes; two-column kernels read the first two. Every pass runs all columns before the next grid sync, and every digit width yields the exact same integer product.

| Aspect | 3-Prime (32-bit digits) | 2-Prime (16-bit digits) |
| :--- | :--- | :--- |
| **Exactness & CRT** | Exact up to `MaxProductWords` (`2^24`) words (`2^24 * (2^32 - 1)^2 < P1 * P2 * P3`). Reconstructed as 96-bit 3-word coefficients via Garner's algorithm (`NttPrimeArithmetic.ReconstructCrt3`). | Recovers coefficients below `2^57`. |
| **Transform trade-off** | Halves `M` (1.5× columns), cutting total work by >50% at large `M` and avoiding transposes plus two grid syncs above `2^16`. | Used by `ModPowNttMegaKernel`: runs in one block (cannot spread a third column across blocks) where two columns need fewer butterfly stages. |
| **Carry resolution** | `ExecuteResolveNttCarries3Word` sums low(`i`), mid(`i - 1`), and high(`i - 2`) (total `< 2^34`, high `< 2^24`), then runs `ResolveChunkCarries`. | Runs `ResolveChunkCarries` directly (shares one static shared-memory allocation with the 3-prime path). |

`GpuBigIntNttKernels` runs a transform in one of three shapes (the syncs below are per transform, all columns
together):

| `M` | Shape | Grid syncs per transform |
| :--- | :--- | ---: |
| `<= SharedRowMaxTransformLength` (1024) | One shared-memory row, on one block | 1 |
| `<= StridedColumnMaxTransformLength` (`2^16`) | `N1 x N2` (row-major, `N2` the smallest power of two with `N2^2 >= M`): the `N2` columns of length `N1` in place, then the `N1` rows of length `N2` | 2 |
| larger | The same split with two transposes through `TemporaryBuffer` around the rows of length `N1` | 4 |

#### Transform reuse

Operands that stay unchanged across products are transformed only once. They go into kept residue slots (`NttConvolutionScratchContext.Kept1`..`Kept3`, each an `NttResidues` of both columns). Products with them use pointwise multiplication (`ExecuteNttPointwiseResidues`) without re-running the forward NTT.

In `InverseSqrt`, `â` is transformed once before the loop (`Kept2`) and `x̂` once per iteration (`Kept1`). In `Reciprocal`, the kept operands are `b̂` (`Kept2`) and `x̂` (`Kept1`). In `ModPow`, `R̂` (`Kept2`) and `Q̂` (`Kept3`) are transformed once on `StartWord == 0` (persisting across chunked launches), and `x̂Sq` (`Kept1`) once per exponent bit.

| Kernel | Transforms per iteration / bit (before) | Transforms per iteration / bit (after) |
| :--- | ---: | ---: |
| `InverseSqrtNewtonRaphsonMegaKernel` | 9 (6 forward + 3 inverse) | 6 (3 forward + 3 inverse; final correction 9 → 5) |
| `ReciprocalNewtonRaphsonMegaKernel` | 6 (4 forward + 2 inverse) | 4 (2 forward + 2 inverse; final correction 3 → 2) |
| `ModPowNttMegaKernel` (bit 1 / bit 0) | 18 / 9 | 12 / 6 |

#### Residue columns in one pass

`ExecuteNttSharedRow` transforms all columns (`NumberTheoreticTransform.ResidueCount`) in one pass, without a grid sync between them. Column `k` uses modulus `PrimeModulusAt(k)`, with element and twiddle indices starting at `k * M`. Public `NumberTheoreticTransform` kernels keep a single column when `ResidueCount <= 1`.

The layout of the row space is chosen once per launch from uniform values:

| Layout | When Selected | How Rows Are Distributed |
| :--- | :--- | :--- |
| **Combined row space** | `ResidueCount > 1` and `ceil(rows / G) < rowsPerBatch` | All columns form one `ResidueCount * rows` space; block `b` takes global rows `b + kG` and resolves column `g >> log2(rows)` per batch (a warp may span columns when row length `< 64`). Pass time no longer scales with column count. |
| **Per-column batches** | Otherwise | Each column fills its own batches sequentially with one modulus per block, placing row 0 of column `k` on block `(k * rows) mod G`. |

`TransposeTileBatches` moves all `matrixCount` matrices in one pass, using a single-slot `TemporaryBuffer` (`3M` or `2M` words). Host-precomputed `1 / M` moduli (`Ntt.InverseLength1`..`3`) avoid per-thread modular exponentiation in CRT.

#### Rows, columns and tiles

Rows are transformed in batches. `ExecuteNttSharedRow` gives each butterfly one thread, so a block holds `rowsPerBatch = max(1, floor(B / (L / 2)))` rows of `L` points at once. It synchronizes once per batch instead of once per row. Block `b` takes rows `b + kG`, `k = 0 .. ceil((rows - b) / G) - 1`, counted from the first block of its column, or in the row space of all the columns; the last batch of a block may be short.

Each row is computed exactly as it would be alone, so the result does not depend on `B` or `G`.

Columns are read in place. Row `x` of the first forward pass (the last inverse pass) is column `x` of the buffer, with element `e` at `x + e * N2` (`NumberTheoreticTransform.ColumnStride`). This places the same values in the same words as transposing, transforming row `x` and transposing back. It saves the two transposes and their two grid syncs.

Tiles are moved in batches. The transposes (`GpuBigIntFermatKernels.TransposeTileBatches`) move one `32 x 32` tile with every 256 threads, so a block moves `min(3, B / 256)` tiles at once. The limit is three, not four: four tiles take 16.5 KB of static shared memory. With the 34048 bytes of rows of a `2^25`-point transform, a block would then need more than the 48 KB it gets without opting in.

The transpose is called through a function that is not inlined (`TransposeTiles`). Inlined, it takes the mega-kernels past 64 registers per thread.

#### Measured limits

The two shape limits are measured. Both are constants, so another GPU changes one number:

- Up to 1024 points, one row on one SM is faster than the split with blocks of 512 threads or more; above 1024 the split is faster at every block size.
- Up to `2^16` points, reading the columns in place is faster than transposing them; from `2^17`, transposing is faster, at every block size of 512 threads or more.

#### Shared memory, block size and registers

The launcher passes `(R + R / 32) * 4 + 256` bytes of dynamic shared memory, with `R = max(2 * 1024, L)`. `L` is the longest row: `M` up to 1024 points, else `max(N1, N2)`. This gives 8704 bytes up to `2^22` points, 17152 at `2^23`–`2^24`, and 34048 at `2^25`. Kernels add 13072 bytes of static shared memory (12672 for tiles, 400 for other buffers).

The block size comes from `CooperativeMegaKernelLauncher.ChooseBlockDim`. It is a pure function of `M`, the SM count, the largest fitting block, and the candidates (`1024 / 768 / 512 / 256`); results never depend on block size. The rule picks the smallest fitting candidate `c` with `M <= 2 * SMs * c`, else the largest fitting block. Below this bound every block finishes in one batch (`<= 2c` points per block); above it the grid caps at one block per SM, and larger blocks run fewer batches.

The rule evaluates `M`, not `2M`, because columns run sequentially per block. The grid size accounts for columns via `min(max(2, ceil(2M / B)), SMs)`, which gives at least one block per column. The single-block `ModPow` calls `ChooseBlockDim` with `SMs = 1`: 256 threads up to 512 points, 512 at 1024, and the largest fitting block above (768 on `sm_86` at 78 registers/thread).

A block of 1024 threads fits an SM only with at most 64 registers per thread. The inverse square root uses 61, and the reciprocal 64: exactly the limit, with no margin. The occupancy test (`MegaKernelOccupancyTests`) asks the driver whether each mega-kernel fits with 1024 threads (ModPow with 768) at the least and the most shared memory. This matters because, when 1024 threads do not fit, the launcher takes 768 threads without a word.

### Standalone NTT Products (`Mul`)

`GpuBigIntMath.Mul` (and the squares of the Fermat and Pietrzak paths) multiplies without a cooperative launch: the
tableless 3-prime 35-bit NTT of `Ntt35ConvolutionLauncher`, one ordinary launch per pass. The three primes of an operand
are separate buffers of `M` words, and a launch transforms them together: its grid has three rows, and the blocks of
grid row `Y` work on prime `Y + 1` (`MultiplyNttTablelessSharedRowResiduesKernel`,
`MultiplyNttFusedMiddleSquareRowResiduesKernel`, `MultiplyNttFusedMiddleMultiplyRowResiduesKernel`). The rows of a
transform are independent, so a pass takes as many blocks as before on each prime, and the grid is three times as wide
for the same launch. A transpose stays one launch per prime (`MultiplyNttTransposeKernel`): three matrices at once are
slower than three launches, since the tiles of the three matrices compete for the L2 cache. Each prime needs its own
transpose target (`NttProductScratch.TmpBufs`, three buffers of `M` words).

| Product | Transform of `M > 512` points | Launches before | Launches now |
| :--- | :--- | ---: | ---: |
| `Mul(a, b)` | unpack, forward `b` (row, 3 transposes, row), forward `a` (row, 3 transposes), fused middle pass with the pointwise product, 3 transposes, inverse row, CRT and carries (2) | 31 | 17 |
| `Mul(a, a)` | unpack, forward row, 3 transposes, fused middle pass, 3 transposes, inverse row, CRT and carries (2) | 18 | 12 |

The fused middle pass of a square squares the transformed row in shared memory between the forward and the inverse butterflies; the
middle pass of a product (`ExecuteNttFusedMiddleMultiplyRow`) multiplies it by the same row of `b`'s transform instead, so a product
has no pointwise launch of its own and no pass over the whole buffer between its transforms. A transform of up to 512 points is one
row: one launch for all three primes, the launch of the fused product or square included.
The result is the same bit for bit: a prime's blocks run the same code on the same data as before.

### Execution Strategy & Memory Management

When `.Evaluate()` is called, the expression tree is executed using an optimized plan managed by `GpuWorkspace`.

```mermaid
flowchart TD
    Eval[".Evaluate()"] --> Ctx["GpuWorkspace"]
    Ctx --> Pool["Buffer Pooling (RentTemp)\nZero cudaMalloc overhead"]
    Pool --> Engine["GSharpKernelProvider"]
```

The context routes execution to the specified engine. It pre-allocates working buffers within the workspace memory manager, to avoid `cudaMalloc` overhead during computation. It also dispatches fused MegaKernels to minimize global memory bandwidth.

Intermediate values (`GpuBigIntExpr`) come from the `RentTemp` object pool, so they create no garbage. A rented buffer is owned and returns to the pool when it is disposed. Buffers freed while a CUDA graph is captured stay with the graph until it is disposed.

### GPU Debugging Best Practices (CPU-First / TDD Workflow)

Debugging complex mathematical algorithms directly within GpuBigInt kernels is exceptionally difficult due to the lack of GPU breakpoints and obscured JIT transpile errors. Always follow this workflow:

```mermaid
flowchart LR
    A["1. CPU Reference\n(Implement in C#)"] --> B["2. Validate\n(Unit Test on CPU)"]
    B --> C["3. Migrate to Device\n(Add [GpuKernel])"]
    C --> D{"Error / Hang?"}
    D -- Yes --> E["Check ask-xxx.log\n(NVCC Compiler Logs)"]
    D -- No --> F["Success"]
```

1. Implement the mathematical logic entirely in standard C# within a temporary CPU-side scratch project, as a CPU reference.
2. Once the CPU code is mathematically sound and unit-tested, add the `[GpuDeviceFunction]` / `[GpuKernel]` attributes and deploy it to the GPU.
3. If a GPU test fails or hangs unexpectedly, check the background `ask-xxx.log` (NVCC compilation logs) to make sure the transpiler has not silently dropped a method.

### Zero-Allocation BigInt Building (`GpuBigUIntBuilder` and `LimbBuffer`)

To construct large constant values or intermediate configurations natively inside GPU kernels (e.g., setting up initial states) without allocating memory on the managed heap, G# provides the `GpuBigUIntBuilder` and `LimbBuffer` structures.

`LimbBuffer` is a memory-safe, generic abstraction over the C# 12 `[System.Runtime.CompilerServices.InlineArray]` feature. It allocates fixed-size limb arrays (e.g., 8, 16, or 32 words) directly on the local execution stack (registers/local memory).

`GpuBigUIntBuilder` is a mutating builder struct that wraps a `LimbBuffer`. It provides host-like API methods (such as `Add`, `ShiftLeft`, `SetBit`) to construct and manipulate small-to-medium arbitrary precision integers directly on the device. The final result is then written to global memory.

```csharp
// Execution Context: G# Kernel (GPU)
// Example: Using GpuBigUIntBuilder inside a [GpuKernel]
[GpuKernel]
public static void SetupInitialState(uint[] globalOutput)
{
    // Create a 16-word (512-bit) structure from a ReadOnlySpan
    ReadOnlySpan<uint> limbs = [12345, 0, 0, 0];
    var builder = GpuBigUIntBuilder.Create<LimbBuffer16>(limbs);
    
    // ...
}
```

## See also



### BCL API > Math Bignum

- [Standard Math Library (Stdlib.Math)](../03_bcl_api/math_bignum/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [4. BigNum Expression Trees Guide](../04_guides/04_bignum_expression_trees_guide.md)

