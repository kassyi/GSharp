---
title: "System.Runtime.InteropServices: [In] and [Out] Attributes"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Standard .NET attributes used in G# to optimize memory transfers across the PCIe bus."
---

The standard .NET **`[In]`** and **`[Out]`** attributes from `System.Runtime.InteropServices` can be applied to array parameters in `[GpuKernel]` signatures to optimize memory transfers across the PCIe bus.

## Syntax

```csharp
// Execution Context: G# Kernel (GPU)
using System.Runtime.InteropServices;

[GpuKernel]
public static void VectorAdd([In] float[] a, [In] float[] b, [Out] float[] c, int n)
```

## Remarks

- **Default Behavior (`[In, Out]`)**: By default, G# assumes all arrays are read/write. It generates AOT wrapper code that copies data both to the device before kernel execution (`cuMemcpyHtoD`) and back to the host after execution (`cuMemcpyDtoH`).
- **`[In]` Attribute**: Indicates the array is read-only. The AOT transpiler will **skip copying the array back** to the host after execution, saving valuable PCIe bandwidth.
  A kernel write to an `[In]` array therefore never reaches the caller, and neither does a write to an array that its elements hold. The CPU paths (the native launcher and the managed fallback) give the kernel a copy of the array and of every array its elements hold, so that they produce the same result. A read-only container (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`) is never copied back either, so the same holds for the arrays its elements hold.
- **`[Out]` Attribute**: Indicates the array is write-only. The AOT transpiler will **skip copying the array to** the device before execution. It still allocates the required memory on the device (`cuMemAlloc`). The cells that the kernel does not write, for example because the thread that would write them failed and the launch threw, have no defined value after the launch: on CUDA they hold whatever the device memory held.
- **`ref` and `out` array parameters**: A `ref` array-like parameter (`ref T[]`, `ref Span<T>`, ...) that the kernel
  never assigns is passed the way an array parameter without `ref` is passed: its elements are copied as the `[In]` /
  `[Out]` attributes above and the rule for one array passed to several parameters below say, so the kernel's element
  writes reach the caller's array unless `[In]` (or a read-only container) keeps them on the device. When the kernel may
  assign the parameter (an `out` parameter, or an assignment, a `ref` / `out` argument or a `ref` taken of it anywhere
  in the kernel's body, a lambda or local function whose own parameter has the same name aside), or may see such an
  assignment because the caller passes one variable for it and an assigned parameter of the same type, the launcher
  passes it through a slot that it reads back after the launch; parameters that the caller passed one variable for
  share one slot, so an assignment through one is what the other reads, as in C#. The slot is read back
  after the elements went back to the host. The device cannot create an array, so what the kernel assigned is `null`,
  the parameter's own value, or one of the launch's array-like arguments of the same element type, an array that a
  struct argument holds (at any depth, also in an element of an array of structs), or a slice of one of them; the
  caller's variable gets that array (sliced as C# slices it), as a C# call gives it. An array that is none of them
  throws `InvalidOperationException` naming the kernel and the parameter. A `ref` struct argument that holds a field of
  the parameter's type may be passed beside it (`K(ref s, ref s.Items)`, `K(ref s, out s.Items)`): the parameter is then
  that field, so an assignment through one is what the other reads. A launch on a CUDA stream that is being captured
  into a graph throws `InvalidOperationException` before it starts, because the launcher synchronizes to read the slot
  back; the rejected launch adds no node to the graph and leaves the caller's variables, `out` ones included, as they
  were. A stack array assigned to such a parameter is [GSH0091](../diagnostics/GSH0091.md).
  `Launch{Kernel}Ptr` takes such a parameter as `ref GSharpArrayProxy` and gives back the proxy the kernel left.
  One proxy variable passed there for two such parameters whose types differ (`int[]` and `Span<int>`,
  `int[]` and `float[]`), which C# cannot pass one variable for, throws `ArgumentException` before the launch.
  An `in` or `ref readonly` array parameter is taken by value by the launchers, so it holds the array the caller's
  variable held at the call.
- **`T[]` fields that the kernel assigns**: A kernel may assign an array field of a `ref` struct argument, or of an
  element of an array of structs, as C# lets it. The caller's field then holds the array the kernel assigned: `null`,
  or one of the launch's arrays (an array argument, or an array that a struct argument holds), found as for a `ref`
  array parameter. The elements the kernel wrote go back to the array that the field held before the launch, so a write
  made before the assignment reaches that array, as in C#. An array that is none of the launch's throws
  `InvalidOperationException` naming the kernel and the field, after the launch's own error: a kernel that failed
  reports its own error, and the fields it assigned before it failed hold the arrays it assigned. On CUDA every empty
  array has one address, so an empty array assigned to a field is an empty array, not necessarily the one the kernel
  assigned. A field of another array-like type (`Memory<T>`, `ArraySegment<T>`, ...) that the kernel assigns is not
  written back yet. The launcher records and resolves the launch's arrays only when such an assignment can reach the
  caller: a `ref` / `out` struct (or `Nullable` of one) that holds a `T[]`; an array, span or memory of such structs
  (not a `ReadOnlySpan<T>`, `ReadOnlyMemory<T>` or `ImmutableArray<T>`, whose elements the kernel cannot write); a
  struct that holds such an array; or a `ref` / `out` array parameter of the element type a struct argument holds. A
  struct passed by value or `in` is the kernel's copy, and a kernel's result never needs it: a launchable result type
  is unmanaged and holds no array. Any other launch is unchanged. Every struct keeps
  `Unmarshal_<S>(ref host, ref native, IntPtr hStream = default)`; a struct of a kernel class with such a kernel also has
  `Unmarshal_<S>(ref host, ref native, ILaunchArrayRegions? launchArrays, IntPtr hStream = default)`, which the
  launchers call with the launch's arrays. A hand-written call of a generated `Unmarshal_` (after `Launch{Kernel}Ptr`)
  uses the first form, since only the launcher has those arrays; the second form with `null` does the same, except that
  a field whose array length changed, or a `null` field that the kernel gave an array, throws
  `InvalidOperationException`, having nothing to find the array among. Such
  a call resolves nothing: the field keeps the array it held, or becomes
  `null` when the kernel assigned `null`, and on CUDA (and for converted elements on the CPU) receives the elements at
  the field's address after the launch. It is right only when the kernel did not assign the field; use
  `Launch{Kernel}` when the kernel may assign such a field.
- **One array passed to several parameters**: In C# two parameters that receive the same array refer to one object, so
  a write through one of them is seen through the other. The launcher keeps this: every `T[]` argument, and every struct
  field or converted element, that holds the same array (compared by reference, whatever the element type: an `int[]`
  passed again as a `uint[]` is the same array) shares one device region. The region is copied to the device once when
  any of its holders copies in (no `[Out]`), and back to the host once when any of them copies back (no `[In]`, not a
  read-only container). For example, `K([In] int[] a, int[] b)` called as `K(x, x)` reads through `a` what the kernel
  wrote through `b`, and `x` gets the writes. The CPU paths give the kernel the caller's array in that case; they copy
  an `[In]` array only when no other holder that sends the writes back holds it: an array argument that copies back, a
  struct argument with the array in a field at any depth, or an element of an array argument that copies back. `[In]`
  arguments that hold one array share that copy, also when one of them is a field of an element of an `[In]` container.
- **Arguments that overlap one memory**: Slices (`Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `ArraySegment<T>`) of one
  array, a `ref` to an element and the array, one variable passed to two `ref` parameters, or arrays and views
  (`Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`) held in fields of a struct argument (or
  elements of an array-like argument) are one memory in C# as well. When a launch has such an argument beside another
  one (or a struct argument holding view fields beside another view or candidate), the launcher compares their
  addresses: arguments and held fields whose bytes overlap form a group, which gets one device region that each member
  addresses at its offset. The group is one
  holder: it is copied in when any member copies in and copied back when any member copies back, so an `[In]` member
  keeps the kernel's writes from the caller only when every member of its group is `[In]`. Views with different element
  types share the bytes as on the host. A group of elements whose host and device layouts differ (a struct that the
  launcher converts) is converted as a whole, element by element, into one buffer in the device layout, which every
  member addresses at its element offset; a struct passed to two `ref` parameters is the same. A launch without
  overlapping arguments allocates and copies as before. Three forms cannot share one region and throw
  `NotSupportedException` naming the arguments: converted members of different element types, or a converted member
  beside one whose bytes the device reads as they are (their layouts differ in different ways; use an element type
  whose device layout is its host layout, or copy one of the arguments); converted members that do not start at element
  boundaries of each other (use an element type whose device layout is its host layout, or copy one of the arguments);
  and members that overlap at offsets no device address can align for all of their element types (the device alignment
  of each element type counts, not its size — this form throws on every path, CUDA and the CPU paths alike, because C#
  leaves misaligned views to the platform (`MemoryMarshal.Cast`); pass views whose offsets differ by a multiple of the
  element alignment, or copy one of them). The CPU paths pass
  the caller's memory, and give the `[In]` members of a group of `[In]` arguments one shared copy, which members of
  different element types view as on the device: a `Span<T>` or `ReadOnlySpan<T>` reinterprets its bytes, a
  `Memory<T>` or `ReadOnlyMemory<T>` views them through a `MemoryManager<T>`, and a `T[]` of another element type
  of the same size (an `int[]` passed as a `uint[]`) is the same copy. The copy is typed by the members that need an
  array (`T[]`, `ArraySegment<T>`, `ImmutableArray<T>`); those members must agree on the size of their elements, and
  elements that hold references are never reinterpreted. A group that breaks this throws `NotSupportedException` on
  the CPU paths only.
- **An `in` parameter beside an argument the kernel can write**: C# passes `in` by reference, so a write through any
  other reference to the same memory shows through the `in` parameter, whatever type the writer sees the memory as (a
  `ref` of another type, `Unsafe.As`, `MemoryMarshal.Cast`, an explicit-layout union). A kernel whose `in` (or
  `ref readonly`) parameter has another parameter with memory the kernel can write receives that `in` parameter by
  address: a `ref` or `out` parameter, a writable array, span or view (an `[In]` array too, which the kernel can write),
  the arrays and views that a struct argument or an `in` struct holds, at any depth, and a pointer. A read-only
  container (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, a `[GpuReadOnly]` array) is no such memory.
  The types do not matter: a reference may reach memory of any type, and the kernel reads the `in` value again after
  every write. The launcher compares the `in` argument with the other by-reference arguments as above, copies it in
  only, and runs the by-address form of the kernel only when it overlaps one of them; a launch without an alias runs the
  by-value form. A write through an `in` struct to the arrays it holds reaches the caller's arrays, and the struct
  itself is not written back. The launcher takes every `in` and `ref readonly` parameter of a kernel (that is no array,
  span or other `ref struct`) as `in T`, so the signature does not depend on which arguments the kernel can write; a
  call may omit the `in` keyword, as in C#, and passes a copy then (a literal, a converted value, a property). A method
  group of such a launcher no longer converts to a delegate type whose parameter is not `in`. Any other parameter is a
  value.

Using these attributes appropriately is highly recommended for performance-critical kernels, as redundant PCIe transfers can drastically degrade performance compared to native C++ CUDA.

## Examples

### Hash Kernel Data Transfer Optimization

> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core

```csharp
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

// Execution Context: Host (CPU) Transpiler Inspection

Example.Run();

public class Example
{
    [GpuKernel]
    public static unsafe void HashKernel([In] byte[] input, [Out] uint[] output, int numMessages)
    {
        // The AOT wrapper will only copy 'input' to the GPU, and only copy 'output' back to the CPU.
    }

    public static void Run()
    {
        var method = typeof(Example).GetMethod(nameof(HashKernel));
        
        var inputParam = method.GetParameters()[0];
        var outputParam = method.GetParameters()[1];

        Console.WriteLine($"Parameter '{inputParam.Name}' has [In]: {inputParam.GetCustomAttribute<InAttribute>() != null}");
        Console.WriteLine($"Parameter '{outputParam.Name}' has [Out]: {outputParam.GetCustomAttribute<OutAttribute>() != null}");
    }
}
```

## See also



### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [2. Type System and Mapping](../../01_language/03_type_system.md)

### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [8. Comprehensive Example](../../02_architecture/03_comprehensive_example.md)

### BCL API > Memory

- [Memory Management](../memory/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)](../../04_guides/02_memory_safety_patterns.md)

