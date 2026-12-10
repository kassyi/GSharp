---
title: "3. Type System and Mapping"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document specifies the strict mapping rules between C# primitive types and CUDA C++ types, as well as the pointer and memory semantics enforced by the G# framework."
---

# 3. Type System and Mapping

This document specifies how G# maps C# primitive types, custom structs, arrays, pointers, and constants to CUDA C++, along with the memory and initialization rules enforced on device code.

## 3.1 Primitive Type Mappings

> [!NOTE]
> `nint` and `nuint` are supported as 64-bit integers on every path (arithmetic, conversions, struct fields, stack-array elements, parameters, kernel parameters, and results). Their static members (`nint.MaxValue`, `nint.Zero`, `nint.Size`) report [GSH0065](../03_bcl_api/diagnostics/GSH0065.md) (#2524).

G# maps .NET `SpecialType` primitives directly to CUDA C++ types. Any type outside this mapping or the supported struct and vector types reports a compile-time error.

| C# Type | .NET SpecialType | CUDA C++ Type | Size (Bytes) |
| :--- | :--- | :--- | :--- |
| `int` | `System_Int32` | `int` | 4 |
| `uint` | `System_UInt32` | `unsigned int` | 4 |
| `short` | `System_Int16` | `short` | 2 |
| `ushort` | `System_UInt16` | `unsigned short` | 2 |
| `byte` | `System_Byte` | `unsigned char` | 1 |
| `sbyte` | `System_SByte` | `signed char` | 1 |
| `long` | `System_Int64` | `long long` | 8 |
| `ulong` | `System_UInt64` | `unsigned long long` | 8 |
| `float` | `System_Single` | `float` | 4 |
| `double` | `System_Double` | `double` | 8 |
| `bool` | `System_Boolean` | `bool` | 1 |
| `char` | `System_Char` | `char16_t` | 2 |

### 3.1.1 Arithmetic Conversions

G# follows C# numeric promotions rather than C++ usual arithmetic conversions. Where `uint` meets a signed type (`int`, `short`, `sbyte`), C# promotes to `long` (64 bits), negates `uint` as `long`, and converts both branches of a target-typed conditional to its type. The transpiler emits explicit casts so the GPU and CPU paths produce the C# result.

| C# | Type in C# | Generated C++ |
| :--- | :--- | :--- |
| `u + n`, `u < n` (`uint u`, `int n`) | `long` | `(long long)u+(long long)n`, `(long long)u<(long long)n` |
| `u + s` (`short s` or `sbyte s`) | `long` | `(long long)u+(long long)s` |
| `u - 8` (a non-negative `int` constant) | `uint` | `u-8` |
| `u + -8` | `long` | `(long long)u+(-8LL)` |
| `-u` | `long` | `-(long long)u` |
| `long y = c ? u : n;` | `long` | `(c?(long long)u:(long long)n)` |

```csharp
// Execution Context: Device (GPU)
uint index = indices[tid];
int limit = limits[tid];        // may be negative
if (index < limit)              // compared as long: false when limit is negative
{
    output[tid] = data[index];
}
```

A mixed comparison or division runs as a 64-bit operation on the GPU. Convert one operand when you want 32-bit arithmetic:

```csharp
// Execution Context: Device (GPU)
uint sum = u + (uint)n;         // uint + uint: 32-bit arithmetic
```

## 3.2 Custom Structs (User-Defined Types)

G# supports custom C# `struct` types (including `readonly struct`, `record struct`, `readonly record struct`, and `ref struct`). When device code uses a struct as a parameter, local variable, or array element, the transpiler emits an equivalent C++ struct in dependency order and handles namespace collisions automatically.

### 3.2.1 Supported Struct Members

| Member / Feature | Status | Rules & Diagnostics |
| :--- | :--- | :--- |
| Primitive, enum, vector, and nested struct fields | Supported | Emitted in dependency order. Types with no device form (such as `decimal` or `DateTime`) report [GSH0079](../03_bcl_api/diagnostics/GSH0079.md). |
| 1D managed array fields (`T[]`) | Supported | Marshaled automatically via deep struct marshaling; `Length` is available on the device (bounds checks follow [6. Semantics](06_semantics.md)). Other reference fields (`class`, `string`, field-like `event`) report [GSH0078](../03_bcl_api/diagnostics/GSH0078.md). |
| Private / internal fields | Supported | Cross host–device boundaries like public fields. Every field type must be accessible from the kernel's class; a private nested field type reports [GSH0108](../03_bcl_api/diagnostics/GSH0108.md). |
| Constructors & primary constructors | Supported | Supported for structs declared in the compilation. Constructors without source bodies (for example, from another assembly without exported device code) report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). |
| Auto-properties, computed properties, `field` properties | Supported | Accessors run as in C#. Passing a `field`-backed property to a macro that writes by reference reports [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). |
| `[GpuDeviceFunction]` instance methods | Supported (non-generic structs) | Ordinary, non-suspending methods follow C# receiver semantics (mutating or `readonly`, with defensive copies when needed). Generic structs, classes, non-ordinary methods, or methods reaching barriers/warp collectives report [GSH0066](../03_bcl_api/diagnostics/GSH0066.md). Unmarked calls report [GSH0107](../03_bcl_api/diagnostics/GSH0107.md). Method groups (`Func<int> f = s.Get;`) report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). |
| User-defined conversions & `Dispose()` | Supported | Explicit/implicit conversions and `Dispose()` invoked by `using` are transpiled. Other user-defined operators report [GSH0060](../03_bcl_api/diagnostics/GSH0060.md). (`operator true`/`false` currently fails native/CUDA builds without a diagnostic, #2176.) |

> [!NOTE]
> **Pass-by-Value Limit:** CUDA kernel parameter space holds at most 32,764 bytes. Exceeding this limit reports [GSH0064](../03_bcl_api/diagnostics/GSH0064.md); pass large structs in an array or buffer instead.

### 3.2.2 Inline Arrays and Fixed Buffers

G# supports fixed-size, stack-allocated arrays inside structs for fast local memory access. An `[InlineArray(N)]` struct supports device-side indexing (`arr[i]`). An `unsafe fixed` buffer such as `public fixed uint Buffer[16];` maps to a fixed-size C++ array and supports indexing and pointer arithmetic.

### 3.2.3 Struct Instantiation, `with`, and `field` Properties

Device code can instantiate structs with `new MyStruct()`, target-typed `new()`, object initializers, primary constructors, and `with` expressions. Arguments are evaluated in the written order, and `new S()` without a declared parameterless constructor evaluates to `default(S)`.

`with` expressions copy the struct once, assign the specified fields or properties (calling `set`/`init` accessors where defined), and leave the original value unchanged. Using `with` on a `class`/`record class` or assigning a `[GpuReadOnly]` member reports [GSH0003](../03_bcl_api/diagnostics/GSH0003.md).

```csharp
// Execution Context: Device (GPU)
public partial record struct Point(float X, float Y) // partial: it declares device functions (GSH0036)
{
    public float Scale
    {
        get;
        set => field = value < 0.0f ? 0.0f : value; // ✅ C# 14 'field' property
    }

    [GpuDeviceFunction]
    public readonly float LengthSquared() => (X * X + Y * Y) * Scale;

    [GpuDeviceFunction]
    public void Offset(float dx, float dy)
    {
        X += dx;
        Y += dy;
    }
}

[GpuKernel]
public static void TransformPoints(Point[] points)
{
    int tid = ThreadIndex.X;
    Point p = new(1.0f, 2.0f) { Scale = 1.5f }; // ✅ Primary constructor + initializer
    Point moved = p with { X = 5.0f };          // ✅ Shallow copy with modified member
    moved.Offset(0.5f, -0.5f);                  // ✅ Mutating [GpuDeviceFunction] method
    points[tid] = moved;
}
```

```csharp
// Execution Context: Device (GPU)
public partial struct BadStruct
{
    public int Value;
    public int Unmarked() => Value + 1;

    [GpuDeviceFunction]
    public void SyncInsideMethod()
    {
        Gpu.SyncThreads(); // ❌ GSH0066: instance [GpuDeviceFunction] cannot reach a barrier
    }
}

[GpuKernel]
public static void InvalidUsage(BadStruct s)
{
    int a = s.Unmarked();            // ❌ GSH0107: missing [GpuDeviceFunction]
    Func<int> f = s.Unmarked;        // ❌ GSH0003: method group on struct instance
}
```

### 3.2.4 Struct Layout and Host-Device Transfer

G# supports `[StructLayout]` with `LayoutKind.Sequential` (default), `LayoutKind.Explicit` (with `[FieldOffset]`), and `LayoutKind.Auto`, as well as `Pack` and `Size`.

`Pack` caps field alignment on both host and device. CUDA vector types (`Float2`, `Float4`, `Double2`, and similar) are the exception: `nvcc` does not lower their alignment under `#pragma pack`.

With `[FieldOffset]`, fields that share an offset map to a C++ `union`. Partially overlapping fields, misaligned offsets, union arms with mismatched host/device layouts, and non-array reference fields report [GSH0078](../03_bcl_api/diagnostics/GSH0078.md). Unsupported field types report [GSH0079](../03_bcl_api/diagnostics/GSH0079.md).

`Size` sets a minimum byte size. On the device, the total size is rounded up to a multiple of the struct's alignment.

When a struct crosses between host and device, G# selects one of two transfer strategies:

| Transfer Mode | When Used | Runtime Behavior & Diagnostics |
| :--- | :--- | :--- |
| **Identical (Block Copy)** | `Sequential` or `Explicit` layout with no array/reference fields, matching total size, and matching offsets/sizes for every member and nested struct. | Zero conversion overhead: single values and struct arrays transfer as one contiguous memory block. |
| **Converted (`AotContexts`)** | Host and device layouts differ (for example, vector alignment padding, `Size` rounding, `LayoutKind.Auto`, or `T[]` array fields). | Copies members individually through generated `{KernelClass}.AotContexts.{Name}` helpers (name collisions report [GSH0058](../03_bcl_api/diagnostics/GSH0058.md)). Passing a struct array or returning a converted struct warns [GSH0080](../03_bcl_api/diagnostics/GSH0080.md); an array of structs containing `T[]` fields warns [GSH0081](../03_bcl_api/diagnostics/GSH0081.md). |

```csharp
// ✅ Identical (Block Copy): same offsets and the same total size (32 bytes) on host and device
public struct AlignedParticle
{
    public Float4 Position; // offset 0
    public Float4 Velocity; // offset 16
}

// Converted: same offsets, but the device rounds the size up to the 16-byte alignment of Float4
public struct TaggedParticle
{
    public Float4 Position; // offset 0
    public int Id;          // offset 16; 20 bytes on the host, 32 bytes on the device
}

// Converted (AotContexts): CUDA pads Float4 to offset 16, while CLR places it at offset 4
public struct PaddedParticle
{
    public byte Tag;        // offset 0
    public Float4 Position; // host offset 4, device offset 16 -> GSH0080 on arrays/returns
}
```

For compiler-internal details on layout verification, shadow structs, and metadata extraction, see [Generator Architecture](../02_architecture/01_aot_transpiler.md).

### 3.2.5 Vector Value Types and Alignment

G# maps vector structs in `Kassyi.GSharp.Core` (`Float2/3/4`, `Int2/3/4`, `UInt2/3/4`, `Double2/3/4`, `Long2/3/4`, `ULong2/3/4`) and `System.Numerics` (`Vector2`, `Vector3`, `Vector4`) directly to native CUDA vector types (`float2`, `float4`, `double4`, and so on) for wide coalesced memory loads and stores.

C# uppercase fields (`.X`, `.Y`, `.Z`, `.W`) map to CUDA lowercase fields (`.x`, `.y`, `.z`, `.w`). Device alignment follows the target dialect. A 2-component vector aligns to its total size, a 3-component vector to its element size, and a 4-component vector to 16 bytes:

| Vector types | Size (bytes) | Device alignment (bytes) |
| :--- | :--- | :--- |
| `Float2`, `Vector2`, `Int2`, `UInt2` | 8 | 8 |
| `Double2`, `Long2`, `ULong2` | 16 | 16 |
| `Float3`, `Vector3`, `Int3`, `UInt3` | 12 | 4 |
| `Double3`, `Long3`, `ULong3` | 24 | 8 |
| `Float4`, `Vector4`, `Int4`, `UInt4` | 16 | 16 |
| `Double4`, `Long4`, `ULong4` | 32 | 16 |

On the CLR host, sequentially laid-out vectors align to their scalar element size (4 or 8 bytes). Place 2-component and 4-component vectors at naturally aligned offsets (such as offset 0) to keep enclosing structs block-copied.

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void VectorLoadStore(Float4* input, Float4* output)
{
    // Triggers a 128-bit coalesced memory load
    Float4 vec = input[ThreadIndex.X];

    vec.X += 1.0f;
    vec.Y *= 2.0f;

    // Triggers a 128-bit coalesced memory store
    output[ThreadIndex.X] = vec;
}
```

### 3.2.6 Kernel Argument Contexts and Deep Struct Marshaling

You can group kernel parameters into a context struct that holds 1D managed arrays (`T[]`) alongside scalars and nested structs.

A struct containing array fields is always transferred in **Converted** mode. The generated launcher pins host arrays, copies data to and from the device, deduplicates aliased array fields so they share one device buffer on CUDA, and releases all device allocations when the launch completes. Passing an array of structs that contain array fields warns [GSH0081](../03_bcl_api/diagnostics/GSH0081.md).

For runnable examples, see [Deep Struct Marshaling Guide](../04_guides/11_deep_struct_marshaling_guide.md). For marshaling internals, see [Generator Architecture](../02_architecture/01_aot_transpiler.md).

## 3.3 Memory Model and Pointers

G# enforces strict rules on memory access to ensure valid device pointer dereferencing and thread safety.

### 3.3.1 Arrays as Pointers

C# 1D arrays passed as kernel parameters reside in GPU global memory and carry both their device pointer and `.Length` on the device. Multidimensional arrays (`int[,]`) are unsupported; flatten them to 1D arrays and compute offsets manually (for example, `y * width + x`).

When you call the generated `Launch*` wrapper, host arrays are automatically pinned, copied to the device, and copied back after kernel execution.

#### Null and Empty Arrays

Array-like kernel arguments (`T[]`, `Span<T>`, `Memory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`) preserve C# null and empty semantics on every path. The launcher never replaces `null` with an empty array or vice versa, regardless of nullable annotations.

| Argument Value | `is null` / `== null` | `Length`, Indexing, `foreach` | Notes |
| :--- | :--- | :--- | :--- |
| `null` array (`int[]`) | `true` (never throws) | Throws `NullReferenceException` with source location | Converting a `null` array to `Span<T>` does not throw and yields an empty span. |
| Empty array (`Array.Empty<int>()`) | `false` | `Length == 0`; indexing throws `IndexOutOfRangeException` in managed execution. On CUDA an `int` index is not checked in any build, and a `uint`, `long` or `ulong` index is checked only in a checked build (`GSharpCheckedBuild=true`). The native CPU path checks a `uint`, `long` or `ulong` index in every build, but not an `int` index yet (#718). Do not rely on the exception outside managed execution ([§6.2](06_semantics.md#62-which-definition-wins)) | Distinct from `null` on both host and device. |
| `default(ImmutableArray<T>)` | `IsDefault` is `true` | Throws `NullReferenceException` | Matches C# `ImmutableArray<T>` behavior. |
| `Span<T>` / `Memory<T>` / `ArraySegment<T>` / `ImmutableArray<T>` over an empty array | Not `default` (unequal to `null`). A `default` view is empty too; empty does not imply `default` | `Length == 0` | `(Memory<T>?)Memory<T>.Empty` has a value (`HasValue == true`). |

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void SafeArrayCheck(int[]? data, int[] output)
{
    if (data is null || data.Length == 0)   // ✅ Safe: null check short-circuits before Length
        return;
    output[ThreadIndex.X] = data[ThreadIndex.X];
}
```

### 3.3.2 Modifiers (`ref` and `out`)

C# parameter modifiers map to pointer semantics in device code. Both `ref T` and `out T` transpile to `T*`, and C# compiler rules still enforce definite assignment for `out`. Passing a `ref` or `out` parameter on to another device function passes the same pointer, without creating `T**`. Accessing fields on a `ref` or `out` struct emits `->` in C++.

### 3.3.3 Pointer Mathematics and `unsafe` Native Pointers

Explicit pointer variables (`int* ptr`) inside `unsafe` blocks are supported for primitive types and unmanaged structs. Pointer arithmetic transpiles 1:1 to CUDA C++ (for example, `int* ptr = data + offset;`).

## 3.4 Implicit Typing (`var`)

> [!WARNING]
> G# prohibits initializing `var` with untyped bare numeric literals ([GSH0009](../03_bcl_api/diagnostics/GSH0009.md)). This prevents silent signedness or precision bugs in C++ `auto` inference. Always include a decimal point, an exponent, or a `u`/`U`/`l`/`L` suffix (`2f` alone still reports GSH0009).
>
> ```csharp
> var count = 0;         // ❌ GSH0009
> var limit = 0u;        // ✅ Explicitly uint
> var magnitude = 1.0f;  // ✅ Explicitly float
> var scale = 2f;        // ❌ GSH0009: no decimal point or exponent
> ```

G# supports `var` for local variables and maps it to C++ `auto`.

```csharp
// Execution Context: Device (GPU)
var origin = new Point(0.0f, 0.0f);
var distance = origin.X;
```

## 3.5 Prohibited Allocations

Device code cannot allocate on the heap. `new` cannot instantiate classes or other reference types (for example, `new List<int>()`). Use `stackalloc` with `Span<T>`, an `[InlineArray]` struct with a count, `SharedMemory<T>`, struct instantiation, or a constant-size local array instead. A constant-size local array (`int[] a = new int[10];`) becomes a thread-local stack array; see [§3.6](#36-local-initialization-and-skiplocalsinit).

```csharp
// Execution Context: Device (GPU)
var list = new List<int>();   // ❌ GSH0001: reference-type allocation
int[] a = new int[10];        // ✅ Thread-local stack array
```

Strings and boxing are prohibited for the same reason. `string` is a managed reference type, so device code cannot allocate or concatenate it. Casting value types to `object` or to interfaces (boxing and unboxing) is prohibited.

Perform all dynamic heap allocations on the host before launching the kernel.

## 3.6 Local Initialization and `[SkipLocalsInit]`

C# zero-fills `stackalloc T[N]` without an initializer and `new T[N]`. G# preserves this behavior on every dialect by emitting value-initialized C++ arrays.

```csharp
// Execution Context: Device (GPU)
Span<int> s = stackalloc int[4];          // zero-filled: int s[4]{};
ReadOnlySpan<int> r = stackalloc int[4];  // zero-filled: const int r[4]{};
int[] a = new int[4];                     // zero-filled: int a[4]{};
```

`[SkipLocalsInit]` omits the zero fill for `stackalloc T[N]` without an initializer (`int s[4];`). Reading an element before writing it is undefined behavior in emitted C++, so initialize every element before reading. G# checks for `[SkipLocalsInit]` on the same scopes as Roslyn: the method, property, enclosing method of a local function or lambda, containing types, and module.

Two forms are always zeroed, even under `[SkipLocalsInit]`: `new T[N]`, and `ReadOnlySpan<T>` over `stackalloc`, which emits a `const` C++ array.

A `stackalloc` inside a loop body is zeroed on every iteration (matching CA2014). Declare it before the loop if one allocation is enough. A `stackalloc` in an expression (an argument, a pointer declaration, or a loop condition) is zeroed on each evaluation unless `[SkipLocalsInit]` applies.

The cost of the zero fill depends on how the array is indexed. `nvcc` keeps compile-time-indexed arrays in registers and eliminates dead zero stores. Dynamically indexed arrays live in local memory and pay for zero stores on every evaluation. Add `[SkipLocalsInit]` when every element is written before being read.

Explicit initializers (`Pair p = default;`, `default(Pair)`, `new Pair()`, `new()`, `new(1, 2)`, and object initializers) always keep their C# value under `[SkipLocalsInit]`. An uninitialized local (`Pair p;`) emits no initializer and avoids zero-fill overhead for large structs in local memory.

## 3.7 Constants (`const`)

G# supports `const` fields and local variables by evaluating compile-time constant values during transpilation:

| C# form | Generated C++ |
| :--- | :--- |
| Class or struct `const` field (`public const uint MyConst = 42;`) | Substituted directly as a literal |
| Local constant (`const int offset = 5;`) | A `const` variable, which enables standard `nvcc` constant folding |
| Struct field marked `[GpuReadOnly]` | A `const` qualifier in the generated C++ struct definition |

## See also

### BCL API > Attributes

- [Attributes](../03_bcl_api/attributes/00_index.md)
- [ConstantAttribute Class (G#)](../03_bcl_api/attributes/ConstantAttribute.md)

### BCL API > Math Primitives

- [Math and BitOperations](../03_bcl_api/math_primitives/00_index.md)
- [Vector2, Vector3, Vector4 Structs (System.Numerics)](../03_bcl_api/math_primitives/VectorTypes.md)
