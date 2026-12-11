---
title: "2. Lexical and Syntactic Grammar"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document defines the subset of C# lexical and syntactic rules supported by the G# transpiler."
---

# 2. Lexical and Syntactic Grammar

This document defines the C# statements, variables, operators, and control-flow constructs supported inside G# device code (`[GpuKernel]` and `[GpuDeviceFunction]`).

## 2.1 Supported Statements and Control Flow

| C# Construct | Supported | CUDA Equivalent | Notes |
| :--- | :---: | :--- | :--- |
| `if` / `else if` / `else` | Yes | `if` / `else` | Standard branching. Single-statement branches are automatically wrapped in `{ }`. |
| `for` loop | Yes | `for` loop | Supported. Use `Gpu.Hint.Unroll()` to request compile-time unrolling. |
| `while` / `do...while` | Yes | `while` / `do...while` | Standard loops are supported. |
| `switch` statement | Yes | `switch` statement | Constant labels are supported; other pattern labels report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). See [§2.5.1](#251-switch-statements-and-expressions). |
| `switch` expression | Yes | Zero-allocation branch | Constant and discard (`_`) arms are supported; `when` and other patterns report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). See [§2.5.1](#251-switch-statements-and-expressions). |
| `break` / `continue` | Yes | `break` / `continue` | Supported in loops and switches, including C# 15 labeled `break` / `continue` across barriers (#1990). |
| `return` | Yes | `return` | Kernels can return primitives and value structs; the host launcher handles output buffer copy-back. |
| Expression-bodied (`=>`) | Yes | Function body | Supported for `void` and value-returning methods. |
| Local functions / Lambdas | Yes | C++ lambdas | Capturing and non-capturing forms are supported with reference capture. See [§2.5.2](#252-local-functions-and-lambdas). |
| `goto` | Yes | `goto` | Supported on CUDA and CPU paths. Jumping across a barrier reports [GSH0040](../03_bcl_api/diagnostics/GSH0040.md). |
| `yield return` | Yes (`[GpuDeviceFunction]`) | Inlined `foreach` body | Supported in static `[GpuDeviceFunction]` iterators returning `IEnumerable<T>`. See [§2.5.3](#253-device-iterators-yield-return). |
| `try` / `catch` / `finally` | No | - | Device code does not support exception unwinding ([GSH0038](../03_bcl_api/diagnostics/GSH0038.md) / [GSH0003](../03_bcl_api/diagnostics/GSH0003.md)). |
| `await` / `async` | No | - | Asynchronous execution inside a kernel is unsupported ([GSH0046](../03_bcl_api/diagnostics/GSH0046.md)). |
| `lock` | No | - | Use `Gpu.AtomicAdd` or `Gpu.SyncThreads()` instead ([GSH0047](../03_bcl_api/diagnostics/GSH0047.md)). |

## 2.2 Variables and Scoping

Local variables in G# map directly to native C++ variables in GPU registers or thread-local memory.

| Feature | Support | Notes |
| :--- | :--- | :--- |
| Variable shadowing | Yes | Follows standard C# scoping rules. |
| Inline `out var` | Yes | Using the variable after `Gpu.SyncThreads()` currently stops the managed build (#967). |
| Target-typed `new()` | Yes | For value types (`struct`). |
| Heap allocation (`new Class()`) | No | [GSH0001](../03_bcl_api/diagnostics/GSH0001.md). All local variables must be primitives or structs. |
| Array `.Length` | Yes | Folded to a compile-time constant for constant-sized local arrays and `[InlineArray]` structs. |
| Default literal (`default`) | Yes | Transpiled to zero-initialization. |
| Default parameters and named arguments | Yes | Across kernels, device functions, and local functions (see [§2.5.5](#255-default-parameters-and-named-arguments)). |

### 2.2.1 Implicit Typing (`var`) and Literal Suffixes

G# supports `var` and maps it to C++ `auto`. To prevent signedness and precision mismatches, initializing `var` with a bare numeric literal that has no `.`, no `e`/`E`, and no `u`/`U`/`l`/`L` suffix reports [GSH0009](../03_bcl_api/diagnostics/GSH0009.md) (#930). Because the check looks for `e`/`E` in the literal text, hexadecimal `0x1e` is accepted while `0xF` is rejected.

```csharp
// Execution Context: Device (GPU)
var a = 5u;      // ✅ Explicit uint suffix
var b = 1.0f;    // ✅ Decimal point + float suffix
var c = 0x1e;    // ✅ Contains 'e' in literal text
var d = 5;       // ❌ GSH0009: bare integer literal
var e = 2f;      // ❌ GSH0009: no decimal point or exponent
var f = 0xF;     // ❌ GSH0009: no 'e'/'E' or u/l suffix
```

### 2.2.2 Tuple Swaps, Deconstruction, and `ValueTuple`

Tuple swaps and deconstructions are supported when the right-hand side is a tuple literal, a conditional of tuple literals, or a value of a tuple type (a variable or the result of a device function), including nested tuples and discards `_`. Target locations are evaluated left to right, then the right-hand side, then assignments—so swaps never overwrite unread values.

`ValueTuple` values can be kernel or device function parameters (including `ref`), array elements (`(int, long)[]`), and struct fields, with named elements (`pair.A`) and 8+ elements (`t.Item9`). Because the CLR lays out tuples automatically, launchers copy tuple elements individually into declaration order on the device.

Tuple literals (typed locals, arguments and return values of device functions, nested and of nine or more elements) and `==` / `!=` on tuples are supported. Two forms report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298): deconstructing a value that has a `Deconstruct` method instead of a tuple type, and using a deconstruction's result value. `==` / `!=` also reports it for a `Nullable` tuple and for an element type that has no `==` in device code (`string`, a struct, `nint`). A tuple containing a non-array reference type, such as `(int, string)`, reports [GSH0112](../03_bcl_api/diagnostics/GSH0112.md).

A deconstructed variable used after `Gpu.SyncThreads()` stops the managed build (#967).

```csharp
// Execution Context: Device (GPU)
(a, b) = (b, a);                              // ✅ Tuple swap
var (first, (second, _)) = (x, (y, z));       // ✅ Nested deconstruction with discard
(a, b) = flag ? (b, a) : (a, b);              // ✅ Conditional tuple swap

(int p, int q) = pair;                        // ✅ Deconstruction of a ValueTuple variable

// ❌ GSH0003: a Deconstruct method has no device form
(int u, int v) = point;
```

### 2.2.3 Local Stack Arrays, `stackalloc`, and Collection Expressions

A local variable initialized with a constant-size `new T[N]`, `stackalloc`, array initializer, or C# 12 collection expression (`[]`) becomes a thread-local C++ stack array. Zero-filling follows [Type System §3.6](03_type_system.md#36-local-initialization-and-skiplocalsinit).

A stack array lives only until the end of its innermost block, `switch` section, or statement body. Reassigning it, returning it, or storing a view or pointer to it in an outer variable, a parameter, or heap/global memory reports [GSH0091](../03_bcl_api/diagnostics/GSH0091.md).

A `new T[N]` is a stack array only as a local variable initializer. Anywhere else it reports [GSH0001](../03_bcl_api/diagnostics/GSH0001.md). A zero-length array (not a span) reports [GSH0003](../03_bcl_api/diagnostics/GSH0003.md). As a span, `stackalloc T[0]` or `[]` produces an empty span (and a `null` pointer for `T*`).

`stackalloc` and collection expressions can also appear directly in arguments (`Sum([1, 2])`, `Len(stackalloc int[4])`), pointer declarations, or `for` headers. Local arrays pass as `Span<T>`, `ReadOnlySpan<T>`, or `T[]` arguments. They work with `Slice`, `Fill`, `AsSpan`, and StackLinq (`AsStackEnumerable()`).

A collection expression that targets a `[CollectionBuilder]` type passes the span to the builder. `fixed (T* p = s)` calls `GetPinnableReference()` when that method is a static `[GpuDeviceFunction]`; other forms report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md#expression-trees-and-implicit-calls-that-device-code-cannot-make).

```csharp
// Execution Context: Device (GPU)
int[] local = new int[4];              // ✅ Zero-filled stack array
Span<int> view = [1, 2, 3, 4];         // ✅ C# 12 collection expression
int total = Sum(stackalloc int[] { 1, 2 }); // ✅ Inline stackalloc argument

// ❌ GSH0001: new T[N] used directly as an argument
int bad1 = Sum(new int[4]);

// ❌ GSH0091: stack array cannot be reassigned or returned
local = otherArray;
```

### 2.2.4 Extension Methods and C# 14 Extension Blocks

Classic `static` extension methods (`this T value`) are supported and transpile to direct static C++ calls.

C# 14 `extension(...)` blocks are supported for `static [GpuDeviceFunction]` methods (type parameters on the block are allowed only if the method does not reference them; referencing one reports [GSH0003](../03_bcl_api/diagnostics/GSH0003.md)). Instance extension methods and instance extension property accessors with `[GpuDeviceFunction]` report [GSH0066](../03_bcl_api/diagnostics/GSH0066.md), static extension properties report [GSH0065](../03_bcl_api/diagnostics/GSH0065.md), and `[GpuKernel]` inside an extension block reports [GSH0111](../03_bcl_api/diagnostics/GSH0111.md).

```csharp
// Execution Context: Device (GPU)
public static partial class MathExtensions
{
    // ✅ Classic extension method
    [GpuDeviceFunction]
    public static float Square(this float x) => x * x;

    extension(float)
    {
        // ✅ C# 14 static extension method
        [GpuDeviceFunction]
        public static float DoubleValue(float x) => x * 2.0f;
    }

    extension(float x)
    {
        // ❌ GSH0066: instance extension method is not supported
        [GpuDeviceFunction]
        public float Half() => x * 0.5f;
    }
}
```

## 2.3 Operators

Standard C# operators map to CUDA C++ with identical precedence and associativity:

| Category | Operators |
| :--- | :--- |
| Arithmetic | `+`, `-`, `*`, `/`, `%` |
| Bitwise | `&`, `\|`, `^`, `~`, `<<`, `>>`, `>>>` |
| Logical and relational | `&&`, `\|\|`, `!` (with short-circuiting), `==`, `!=`, `<`, `>`, `<=`, `>=` |
| Assignment | `=`, `+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `\|=`, `^=`, `<<=`, `>>=`, `>>>=` |
| Conditional and null-coalescing | `? :`, `??`, `??=`, with zero-allocation branching |
| Pointer (inside `unsafe` methods or blocks) | `*`, `&`, `->`, `ptr++`, `ptr--` |

Floating-point `%` and `%=` use C `fmod` semantics to match C#. Signed integer arithmetic (`+`, `-`, `*`, unary `-`, `++`, `--`) wraps with C# two's complement semantics where overflow is possible, which avoids C++ undefined behavior. Shift counts are masked per C# rules (`& 31` for 32-bit, `& 63` for 64-bit).

Computed struct properties support compound assignment, increment/decrement, and chained assignment (`x = s.P = v`). User-defined or lifted operators and `??=` on computed properties report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md).

Built-in `sizeof` is accepted inside a larger constant expression (`sizeof(int) * 10`) or a `const` initializer (`const int Size = sizeof(int);`). Standalone `sizeof(int)`, `sizeof(nint)`, and `sizeof(MyStruct)` report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2507, #2526).

Operands, arguments, and assignment targets are evaluated left to right, as in C#. When one operand modifies state that another reads (such as `F(Next(ref i), Next(ref i))`), the transpiler evaluates the operands into temporaries in C# order. Expressions that do not interfere are emitted as written.

### 2.3.1 Null-Conditional Access (`?.`, `?[]`, `?[]=`)

G# supports `a?.Length` and `a?[i]` on arrays, `s?.Field` on `Nullable<T>` structs, and C# 14 null-conditional element assignment (`a?[i] = v`, `a?[i] += v`) on arrays. The receiver is evaluated once; indices, arguments, and right-hand values run only when the receiver is non-null.

| Form | Result |
| :--- | :--- |
| `?[]` on `Nullable<T>` | [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) |
| `?.` on a nullable array view or vector (`Vector2?`, `Float2?`) | [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) |
| A `void` extension method called via `?.` in a `for` header | [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) |
| A suspending method (barrier or warp collective) inside a null-conditional access | [GSH0062](../03_bcl_api/diagnostics/GSH0062.md) |
| An unmapped method on a primitive nullable (`int? x; x?.GetHashCode()`) | [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) (#2522) |
| An instance method call on `Nullable<struct>` (`n?.Add(3)`) | Currently fails native/CUDA builds without a diagnostic (#2486) |

```csharp
// Execution Context: Device (GPU)
int len = data?.Length ?? 0;    // ✅ Null-conditional property on array
int val = data?[tid] ?? -1;     // ✅ Null-conditional element read
data?[tid] = val + 1;           // ✅ C# 14 null-conditional element assignment

Float2? maybeVec = default;
float x = maybeVec?.X ?? 0.0f;  // ❌ GSH0003: ?. on nullable vector type
```

## 2.4 Preprocessor Directives

C# preprocessor directives (`#if`, `#define`) are evaluated by Roslyn during compilation and are not emitted as CUDA C++ preprocessor directives.

Kernel parameters are not turned into C++ `#define` macros. `[GpuConstexpr]` ([`GpuConstexprAttribute`](../03_bcl_api/attributes/ConstantAttribute.md)) currently passes parameters as ordinary run-time arguments; compile-time `constexpr` specialization is planned for a future release.

## 2.5 In-Depth Syntax Guides

### 2.5.1 `switch` Statements and Expressions

> [!NOTE]
> **Zero-Allocation Branching:** `switch` expressions lower to zero-allocation branches that `nvcc` optimizes directly during PTX generation.

Both `switch` statements and `switch` expressions support constant patterns (literals, `const` fields, enum members, and `null` on nullable values) plus `default` / discard (`_`) arms. Other patterns (relational, logical, type, property) and `when` clauses report [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2508).

A `switch` statement shares one scope across its sections, as in C#. Barriers and warp collectives inside a section work on both CUDA and CPU paths. One case is not supported: a local that requires initialization at its declaration (such as a stack array, `SharedMemory<T>`, or a span over a stack array), declared in one section and used in another, reports [GSH0003](../03_bcl_api/diagnostics/GSH0003.md).

A `switch` expression evaluates its input once (`int`, `float`, `double`, `enum`, `Nullable<T>`, and similar). It compares the input with the arms in order, using C# equality: `double.NaN` matches NaN, `0.0` matches `-0.0`, and `null` matches a null nullable. If no arm matches, every path throws `SwitchExpressionException`. The check remains in release CUDA builds unless a `_` arm is present, and `UnmatchedValue` is not set on native/CUDA paths.

C# does not support `ref switch` expressions. Use `if`/`else` or `ref ? :` instead.

**Example: Constant Pattern Matching**

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void CategorizeValuesKernel(int[] input, float[] output)
{
    int tid = ThreadIndex.X;
    int val = input[tid];

    // ✅ Constant and discard arms are supported
    output[tid] = val switch
    {
        -1 => 0.0f,
        0 => 0.0f,
        1 => 3.14159f,
        2 => 2.71828f,
        _ => -1.0f
    };
}
```

### 2.5.2 Local Functions and Lambdas

> [!IMPORTANT]
> **Closure Constraints:** Local functions and lambdas can capture primitives, structs, and kernel parameters by reference (`[&]`). Capturing managed reference types is prohibited. On the native CPU path, a lambda capturing a `foreach` or loop-body variable sees the final iteration's value if called after the iteration ends, and a lambda kept past its captured local's scope reads a dead reference (#2482).

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void LocalMathKernel(int[] data, int factor)
{
    int tid = ThreadIndex.X;

    int LocalAdd(int a, int b) => a + b;
    var multiply = (int x) => x * factor; // ✅ Captures primitive parameter

    data[tid] = multiply(LocalAdd(data[tid], 100));
}
```

### 2.5.3 Device Iterators (`yield return`)

A static `[GpuDeviceFunction]` returning `IEnumerable<T>` (where `T` is a value type) can use `yield return`. G# inlines the iterator body directly into each consuming `foreach` loop with zero allocation.

`yield return` is prohibited inside `[GpuKernel]` ([GSH0046](../03_bcl_api/diagnostics/GSH0046.md)). [GSH0070](../03_bcl_api/diagnostics/GSH0070.md)–[GSH0073](../03_bcl_api/diagnostics/GSH0073.md) enforce the rules for iterator shape, consumption, barriers, and expansion size. With analyzers disabled, a barrier in a `foreach` over a device iterator fails the managed build (#2197), and a `ref` local in an iterator fails native/CUDA builds (#2504).

```csharp
// Execution Context: Device (GPU)
[GpuDeviceFunction]
public static IEnumerable<int> Neighbors(int x)
{
    yield return x - 1;
    yield return x + 1;
}

[GpuKernel]
public static void SumNeighbors(int[] data, int[] output)
{
    int tid = ThreadIndex.X;
    int sum = 0;
    foreach (int n in Neighbors(data[tid])) // ✅ Inlined with zero heap allocation
    {
        sum += n;
    }
    output[tid] = sum;
}
```

### 2.5.4 `null` to `nullptr` Mapping

G# maps C# `null` literals to C++ `nullptr` so pointer comparisons remain strictly typed under `nvcc`.

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void ProcessPointer(int* ptr)
{
    if (ptr == null)
    {
        return;
    }
}
```

### 2.5.5 Default Parameters and Named Arguments

G# supports optional parameters (default constant values) and named arguments across `[GpuKernel]`, `[GpuDeviceFunction]`, and local functions. At compile time, the transpiler reorders named arguments to parameter declaration order and fills omitted optional parameters with their constant defaults. Explicit default parameter values on `[GpuKernel]` methods are also preserved on the generated host `Launch*` wrappers.

```csharp
// Execution Context: Device (GPU)
public static partial class MathDeviceHelpers
{
    [GpuDeviceFunction]
    public static int ComputeStep(int input, int offset = 0, int scale = 1)
    {
        return (input + offset) * scale;
    }

    [GpuKernel]
    public static void SampleKernel(int[] data)
    {
        int tid = ThreadIndex.X;

        int r1 = ComputeStep(data[tid]);                       // offset = 0, scale = 1
        int r2 = ComputeStep(data[tid], scale: 2, offset: 5);  // reordered to (5, 2)
        int r3 = ComputeStep(data[tid], scale: 4);             // offset = 0, scale = 4

        data[tid] = r1 + r2 + r3;
    }
}
```

For details on emitted CUDA C++ naming and wrapper generation, see [Generator Architecture](../02_architecture/01_aot_transpiler.md).

## 2.6 C# Language Feature Support (C# 1 to 15)

The compiler builds against Roslyn 5.9 and parses C# 1 through C# 15 syntax. For a version-by-version matrix of what device code supports, diagnoses, or rejects, see [7. C# Language Feature Support in Device Code](07_csharp_feature_support.md).

## See also

### Language Specification

- [1. Language Specification](00_index.md)
- [3. Type System and Mapping](03_type_system.md)
- [5. Limitations and Diagnostics](05_limitations.md)
- [7. C# Language Feature Support in Device Code](07_csharp_feature_support.md)
