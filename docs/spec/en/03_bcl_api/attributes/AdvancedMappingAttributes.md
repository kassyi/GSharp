---
title: "Kassyi.GSharp.Core: Advanced Mapping Attributes"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Advanced attributes used primarily by the standard library to map C# constructs to native CUDA C++ representations."
---

## Advanced Mapping Attributes

## Definition

**Namespace:** `Kassyi.GSharp.Core`  
**Assembly:** `Kassyi.GSharp.Core.dll`

The `Kassyi.GSharp.Core` package includes several advanced internal mapping attributes. These are used primarily by the G# Base Class Library (BCL) and the standard library to map C# constructs to native CUDA C++ representations during transpilation.

```csharp
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class CudaIntrinsicAttribute(string targetName) : Attribute
{
    public string TargetName { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class CudaIntrinsicPatternAttribute(string pattern) : Attribute
{
    public string Pattern { get; }
}

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class BclIntrinsicMapAttribute : Attribute

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class GpuOperatorMacroAttribute : Attribute
{
    public GpuOperatorMacroAttribute(Type targetType, string targetMethod);
    public Type TargetType { get; }
    public string TargetMethod { get; }
}
```

## Attributes

### `CudaIntrinsicAttribute`

Maps a C# method, property, or field directly to a CUDA C++ intrinsic or function call.

```csharp
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class CudaIntrinsicAttribute(string targetName) : Attribute
{
    public string TargetName { get; }
}
```

```csharp
[CudaIntrinsic("__popc")]
public static int PopCount(uint value) => 0;
```

### `CudaIntrinsicPatternAttribute`

Maps all members of a class or struct to a CUDA C++ pattern, replacing `{0}` with the lowercase member name.

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class CudaIntrinsicPatternAttribute(string pattern) : Attribute
{
    public string Pattern { get; }
}
```

```csharp
[CudaIntrinsicPattern("threadIdx.{0}")]
public struct ThreadIndex
{
    public static int X => 0; // Emits threadIdx.x
}
```

### `BclIntrinsicMapAttribute`

An assembly-level attribute that maps a BCL method signature directly to a GPU hardware intrinsic without runtime reflection.

```csharp
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class BclIntrinsicMapAttribute : Attribute
{
    public BclIntrinsicMapAttribute(
        string bclTypeFullName,
        string methodName,
        string[] parameterTypeFullNames,
        string cudaIntrinsicName);
}
```

| Property | Type | Description |
| :--- | :--- | :--- |
| `BclTypeFullName` | `string` | Fully qualified name of the target BCL type (e.g., `System.Numerics.BitOperations`). |
| `MethodName` | `string` | Name of the method within the target BCL type. |
| `ParameterTypeFullNames` | `IReadOnlyList<string>` | Fully qualified parameter type names used to resolve the exact overload. |
| `CastFirstArgumentTo` | `string?` | Optional C++ type cast applied to the first argument (e.g., `unsigned int`). |
| `CudaIntrinsicName` | `string` | CUDA C++ or PTX intrinsic function name to emit (e.g., `__popc`). |

### `GpuOperatorMacroAttribute`

Maps a C# operator overload (such as `+` or `*`) to a `[GpuDeviceFunction]` target via `TargetType` and `TargetMethod`.

```csharp
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class GpuOperatorMacroAttribute : Attribute
{
    public GpuOperatorMacroAttribute(Type targetType, string targetMethod);
    public Type TargetType { get; }
    public string TargetMethod { get; }
}
```

An assignment `c = a + b` expands to `TargetMethod(c, a, b)`, or `TargetMethod(ctx, c, a, b)` when the target takes a value-type context parameter first (matching the single parameter or local of that type in scope).

```csharp
// ✅ Expanded as the right side of an assignment statement
c = a + b;

// ✅ Nested use when the target takes 'ref'/'out' unmanaged result
c = c - (a - b);

// ❌ Compound assignment, increment/decrement, or standalone use (GSH0003)
c += a + b; // Write: t = a + b; c = c + t;
++x;
```

#### Overload Resolution

When `TargetMethod` is overloaded, G# selects the best overload using C# overload resolution rules (using the operator's return type for the result and its parameter types for operands), not declaration order:

- **Candidates**: Static, non-generic `[GpuDeviceFunction]` methods of that name with one parameter per result and operand (optionally preceded by the context).
- **Parameter matching**: Value parameters accept implicit conversions (including user-defined conversions). `ref`, `out`, `in`, and `ref readonly` parameters require an exact type match, and only the result parameter may be `ref` or `out`.
- **Better function member**: The winning candidate must have no operand that converts better to another candidate and at least one operand that converts better to it. Exact type matches win; otherwise, the better conversion target wins (implicit conversion one way only, or signed integral over unsigned integral). Built-in conversions do not beat user-defined ones (`Shl(uint[], uint[], long)` vs `Shl(uint[], uint[], ShiftCount)` for an `int` shift is ambiguous). For equal types, a value parameter beats `in` / `ref readonly`.
- **Errors**: No applicable overload, an ambiguity (such as identical signatures with and without a context), or an assignment target that does not convert to the result parameter reports [GSH0003](../diagnostics/GSH0003.md).

#### Expansion and Nesting Rules

- **Allowed positions**: Only as the right-hand side of an assignment statement (inside parentheses or casts) or as an operand of another operator macro there. Standalone expressions (`++x;`), declaration initializers, and call arguments report [GSH0003](../diagnostics/GSH0003.md).
- **Nested macros**: A nested macro (`c = c - (a - b)`) evaluates into a temporary in C# evaluation order when its target takes the result as a `ref` or `out` parameter of an unmanaged type (`Combine(ref Value result, Value left, Value right)`). Earlier operands that the call could mutate are saved to temporaries first. Targets that write into existing storage (`Add(uint[] result, ...)`) have no temporary, so nesting them reports [GSH0003](../diagnostics/GSH0003.md).
- **Short-circuit `&&` and `||`**: When `&` or `|` is an operator macro, `c = a && b` follows C# §12.14.3 (`T.false(a) ? a : T.&(a, b)`) and `c = a || b` follows `T.true(a) ? a : T.|(a, b)`. The left operand evaluates once into a temporary; G# emits `operator true` / `operator false` as device functions. Nested operator macros in the right operand run only when the test fails.
- **Disallowed forms**: Compound assignments whose operator or right side is a macro (`c += a + b`), increment/decrement macros (`r = ++x`), and lifted nullable operators report [GSH0003](../diagnostics/GSH0003.md).
- **Target storage**: Unless the target takes the result as `out`, the assignment target must already be assigned before the assignment (`Value c; c = a + b;` and unassigned struct local fields report [GSH0003](../diagnostics/GSH0003.md)).

#### Managed CPU Execution and Accessibility

- **Managed path**: Expands each operator macro into the C# call to the chosen overload (casting value operands to match). For any non-suspending `[GpuDeviceFunction]` that expands an operator macro (or calls one that does), G# emits a hidden managed version that managed kernels invoke; direct host calls still run your original method and throw `GpuOnlyException`.
- **Accessibility**: Target methods need not be accessible at the call site; the managed path calls inaccessible targets via a generated `[UnsafeAccessor]` stub. However, if the declaring `struct` itself is inaccessible (the runtime only supports inaccessible `class` types), G# reports [GSH0003](../diagnostics/GSH0003.md) on the CPU dialect and in libraries exporting device code.

## Examples

### Custom GPU Intrinsics

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
using System;
using Kassyi.GSharp.Core;

// Execution Context: G# Kernel (GPU)

// Trigger top-level statements (must appear before type declarations)
KernelExample.Run();

[CudaIntrinsicPattern("threadIdx.{0}")]
public struct CustomThreadIndex
{
    // The G# transpiler replaces invocations of this property with "threadIdx.x".
    // In standard C# (for unit tests or CPU fallback), it returns a placeholder value.
    public static int X => 0;
}

public static class NativeFunctions
{
    // The G# transpiler replaces calls to this method with the CUDA C++ function "__popc".
    [CudaIntrinsic("__popc")]
    public static int PopCount(uint value) => 0;
}

// Example usage within a GPU kernel
public class KernelExample
{
    public static void Run()
    {
        int tx = CustomThreadIndex.X;
        int popc = NativeFunctions.PopCount(42);

        Console.WriteLine($"CustomThreadIndex.X = {tx}");
        Console.WriteLine($"NativeFunctions.PopCount(42) = {popc}");
    }
}
```

## See also

### BCL API

- [BCL API and Hardware Intrinsics Reference](../00_index.md)
- [10. Standard BCL Mappings](../02_bcl_mappings.md)

### BCL API > Gpu Class

- [Gpu Class](../gpu_class/00_index.md)
- [Gpu.InlinePtx Method (G#)](../gpu_class/InlinePtx.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced: Extending GpuBigInt with Custom Algorithms](../../04_guides/08_advanced_custom_math_kernels.md)
