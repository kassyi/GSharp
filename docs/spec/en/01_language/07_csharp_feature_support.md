---
title: "7. C# Language Feature Support in Device Code"
site: "G# Documentation"
published: "2026-12-03T00:00:00.000Z"
language: "en"
description: "For each C# language feature, version by version: whether code in [GpuKernel] and [GpuDeviceFunction] methods may use it, what the compiler reports when it may not, and which issue tracks a form that does not work yet."
---

# 7. C# Language Feature Support in Device Code

This page lists the C# language features that a user may write in a kernel or a device function, one row per feature as you would look it up, and says what happens to it. It is checked against the compiler: every row marked **Supported** has a test that runs it on the managed path and on the native path of the build, with the expected value computed by the same C# on the host.

The sections follow the versions of C#. A section says "Not listed yet" until its version range has been checked.

## Status values

| Status | Meaning |
| :--- | :--- |
| `Supported` | The form works and gives the value C# gives, on the managed path, the native CPU path and CUDA. A short qualifier after it names a limit that was found. |
| `Not supported yet: GSHnnnn (#n)` | The form is a valid use of the device, so it is meant to work. The compiler reports the diagnostic today instead of building it; the issue tracks the work. |
| `Not supported: GSHnnnn - reason` | The form stays rejected: it needs something device code does not have, such as a heap object or an exception. The compiler reports the diagnostic. |
| `Broken: symptom (#n)` | The compiler accepts the form, or reports it only in part, and the result is wrong or the build fails. The issue tracks the fix. |
| `Not applicable: reason` | The form has no meaning in device code, or C# itself rejects it. |
| `Not probed: reason` | The form could not be tried with the tools of this repository; the reason says what is missing. |

A **Broken** row is a defect, not a limit of the design. Where a form is rejected with a diagnostic, the page for that diagnostic explains the rule; see [5. Limitations and Diagnostics](05_limitations.md) for the list.

## C# 1 and 2

The rows below are the forms of C# 1 and C# 2 that a user may write in device code. A form that works the same inside a kernel body, inside a `[GpuDeviceFunction]` and across a `Gpu.SyncThreads()` barrier has one row; a row names the context where it differs.

### Declarations, names and directives

| Feature | C# | Status |
| :--- | :--- | :--- |
| `#define`, `#undef`, `#if`, `#elif`, `#else`, `#endif`, `#line`, `#warning`, `#region` / `#endregion` in the file of a kernel | 1 | Supported |
| `#pragma warning` and `#pragma checksum` in the file of a kernel | 2 | Supported |
| `#region` / `#endregion` in a body that has a barrier | 1 | Broken: generated C# does not compile (#2492) |
| `#error` | 1 | Not applicable: the directive stops every build of the file |
| `extern alias` | 2 | Not probed: the test projects declare no aliased reference |
| The undocumented keywords for varargs and typed references | 1 | Not probed: undocumented keywords with no device meaning |
| Comments, also ones that end in a backslash or hold `//` inside a string or a `char` | 1 | Supported |
| Identifiers: non-ASCII letters, `\u` escapes, verbatim names (`@class`, `@int`) | 1 | Supported |
| Names of C++ keywords and macros (`auto`, `register`, `signed`, `template`) and of CUDA types (`float2`, `dim3`, `int4`) for locals, parameters, structs and device functions | 1 | Supported |
| Identifier that contains `__` | 1 | Not supported yet: [GSH0055](../03_bcl_api/diagnostics/GSH0055.md) (#916) |
| `using` alias of a type or a static type (`using M = System.Math;`), `global::` qualifier, `namespace A.B` and `namespace A { namespace B { } }` | 1, 2 | Supported |
| `::` alias qualifier (`Alias::Type`) | 2 | Broken: generated C# loses the alias (#2490) |
| Attributes on a device function (`[MethodImpl]`, `[Obsolete]`, the `return:` target, a user-defined attribute) and a call to an `[Obsolete]` function | 1 | Supported |
| `[module: ...]` attribute in the file of a kernel | 1 | Supported |
| Kernel in a nested static class, kernel class split over two files (`partial`), `[GpuDeviceFunction]` in a separate static class | 1, 2 | Supported |
| `partial` struct split over two declarations | 2 | Supported |
| `[GpuKernel]` as an instance method, or in a struct | 1 | Not supported: [GSH0111](../03_bcl_api/diagnostics/GSH0111.md) - a kernel is a static entry point |
| `[GpuKernel]` on a generic method | 2 | Not supported yet: [GSH0111](../03_bcl_api/diagnostics/GSH0111.md) (#1752) |
| `[GpuKernel]` that returns a value | 1 | Not probed: a kernel result is not collected by the test harness; the form builds with no diagnostic |
| `yield` in a `[GpuKernel]` | 2 | Not supported: [GSH0046](../03_bcl_api/diagnostics/GSH0046.md) - a kernel is an entry point, not an iterator |
| `[GpuDeviceFunction]` instance method on a class | 1 | Not supported: [GSH0066](../03_bcl_api/diagnostics/GSH0066.md) - device code has no class instances |
| Call to an ordinary static method that has no `[GpuDeviceFunction]` | 1 | Not supported: [GSH0107](../03_bcl_api/diagnostics/GSH0107.md) - the attribute is the explicit marker that a method is device code |
| `extern` (`[DllImport]`) method called from device code | 1 | Not supported: [GSH0107](../03_bcl_api/diagnostics/GSH0107.md) - a managed-only runtime service |

### Literals, constants and types

| Feature | C# | Status |
| :--- | :--- | :--- |
| Integer, `uint`, `long`, `ulong`, hexadecimal and `int.MinValue` literals | 1 | Supported |
| Floating-point literals (`1.5f`, `.5`, `1e3`, `1E-3`, `1d`, `16777217f`) and `char` literals with escapes | 1 | Supported |
| `const` fields and locals with folded expressions; `const string` field with `Length` and an index | 1 | Supported |
| `default(T)` for built-in types, enums, structs, nullable and generic structs | 2 | Supported |
| `sizeof` of a built-in type inside a larger constant expression (`sizeof(int) * 100 + t`), also in an `unsafe` class | 1 | Supported |
| `sizeof(int)` as a lone operand | 1 | Broken: reported as GSH0003 although it is a C# constant (#2507) |
| `sizeof` of a struct | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2526) |
| `typeof(int)` and `typeof(T)` used as a value | 1, 2 | Not supported: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) - a `Type` is a reflection object |
| `decimal` | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2532) |
| `string` local, `string` initialised from a literal, `Length` of it | 1 | Not supported yet: [GSH0002](../03_bcl_api/diagnostics/GSH0002.md) (#2301) |
| `string` parameter of a device function: `Length`, an index, `==`, and `??` of parameters passed on as an argument | 1, 2 | Supported (as a read-only view of constants) |
| `??` of `string` parameters, the result kept in a `string` local | 2 | Not supported yet: [GSH0002](../03_bcl_api/diagnostics/GSH0002.md) (#2301) |
| `string` concatenation | 1 | Not supported: [GSH0002](../03_bcl_api/diagnostics/GSH0002.md) - each concatenation creates a string |
| `switch` on a `string` | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2510) |
| `object`: boxing an `int`, `is` / `as` / unbox, a local set to `null` | 1 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - a boxed value is a heap object |
| Class instance: `new` of a class | 1 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - a class instance is a heap object |
| Class instance as a kernel parameter | 1 | Not supported: [GSH0112](../03_bcl_api/diagnostics/GSH0112.md) - the parameter has no device layout |
| `abstract` class with `virtual` / `override` dispatch | 1 | Not supported: [GSH0066](../03_bcl_api/diagnostics/GSH0066.md) - dynamic dispatch through a class instance |
| Jagged array `int[][]` | 1 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - an array of arrays is a heap graph |
| `List<int>` | 2 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - `List<T>` is a heap collection |
| `KeyValuePair<int, int>` and other BCL generic structs | 2 | Not supported yet: [GSH0088](../03_bcl_api/diagnostics/GSH0088.md) (#2525) |
| Enumerations with every underlying type: arithmetic, casts, comparison, `default` | 1 | Supported |
| `[Flags]` enum with `\|`, `&`, `^`, `~`, compound assignment and `(f & X) != 0` | 1 | Supported |
| `Enum.HasFlag` | 1 | Not supported yet: [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) (#449) |
| `Enum.ToString`, `Enum.IsDefined` | 1 | Not supported: [GSH0002](../03_bcl_api/diagnostics/GSH0002.md) - reflection over enum names |
| `Equals`, `GetHashCode`, `CompareTo` on `int` | 1 | Not supported yet: [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) (#2522) |

### Operators and expressions

| Feature | C# | Status |
| :--- | :--- | :--- |
| `&`, `\|`, `^`, `~` on `int`, `uint`, `long`, `ulong`, `byte` | 1 | Supported |
| `&&`, `\|\|`, `!`, `&`, `\|`, `^` on `bool` with side effects; compound `&=`, `\|=`, `^=` on `bool` | 1 | Supported |
| `+ - * / %` on `int` with negative operands and `int.MinValue`; signed overflow wraps | 1 | Supported |
| `int.MinValue / -1` and `int.MinValue % -1` | 1 | Supported (the result the semantics page fixes: [6. Semantics](06_semantics.md)) |
| `uint` and `ulong` arithmetic: wrap, division, conversion to `double` | 1 | Supported |
| Shifts of `int`, `long`, `ulong` with a count outside the width, or negative | 1 | Supported (the count is masked) |
| `byte`, `short`, `ushort`, `sbyte`, `char` promotion; `uint - int` | 1 | Supported |
| Unary `+ - ! ~`, `-int.MinValue` | 1 | Supported |
| `double` arithmetic, `%`, infinity and NaN results; relational and equality operators with NaN and infinity | 1 | Supported; CUDA fuses a multiply and an add into one operation (also in `double`), so a result built from an inexact product can differ from the CPU paths (#725) |
| `float` arithmetic with special values | 1 | Supported; CUDA fuses a multiply and an add into one operation, so a result built from an overflowing product can differ from the CPU paths (#725) |
| Explicit numeric conversions, in range and wrapping | 1 | Supported |
| `float` / `double` to integer outside the target range, and NaN (unchecked) | 1 | Supported |
| `char` arithmetic, comparison, `++` and casts | 1 | Supported |
| `?:` with mixed operand types and nested, right-associative `?:` | 1 | Supported |
| Precedence of `+ * - / % << & \| ^`; assignment as an operand (`(p = 3) + p`); chained assignment (`p = q = t`) | 1 | Supported |
| `q-- - -q + - -q` (unary minus applied to unary minus) | 1 | Broken: the managed path prints `--q` and decrements twice (#2484) |
| Compound assignment on `int`, `byte`, `short`, `char`, `uint`, `long`, `double`; on an array element, with the index evaluated once | 1 | Supported |
| Prefix and postfix `++` and `--` on `int`, `byte`, `char`, `float`, `long` | 1 | Supported |
| Operands and arguments with side effects are evaluated left to right | 1 | Supported |
| `is` on a value type (always true) | 1 | Supported |
| Statements without an effect: parenthesized assignment, `++` on a discarded result, empty blocks | 1 | Supported |
| `checked` and `unchecked` expressions and blocks | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#723) |
| User-defined binary, unary, relational and equality operators, `++` / `--`, compound assignment, `&` and `\|` with `operator true` / `operator false` | 1 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) (#900) |
| User-defined `operator true` / `operator false` used by `if`, `while`, `?:` or `!` | 1 | Broken: the native and CUDA builds fail, no diagnostic (#2176) |
| User-defined implicit and explicit conversion operators | 1 | Supported |

### Statements

| Feature | C# | Status |
| :--- | :--- | :--- |
| `if` / `else if` / `else`, `while`, `do` / `while`, `for` with several initializers and iterators, `foreach` over an array parameter | 1 | Supported |
| `break` and `continue` in nested loops and in a `switch` in a loop | 1 | Supported |
| `goto` to a label (backward, forward, out of nested loops), `goto case`, `goto default` | 1 | Supported |
| `switch` on `int`, `char`, `long`, `ulong`, `bool` and an enum (also with a value no case names): grouped labels, `default` in the middle, a section that ends in `throw`, `continue` or `goto` | 1, 2 | Supported |
| `return` early in a device function and in a `void` kernel | 1 | Supported |
| Same local name in sibling blocks; `const` locals; several declarators in one declaration | 1 | Supported |
| `throw` statement and `throw` expression on a path that is taken, and on one that is not | 1 | Supported |
| Integer division or remainder by zero; read of a null array | 1 | Supported (throws on every path) |
| `try` / `catch` | 1 | Not supported: [GSH0038](../03_bcl_api/diagnostics/GSH0038.md) - CUDA device code has no exception unwinding |
| `try` / `finally` | 1 | Not supported yet: [GSH0038](../03_bcl_api/diagnostics/GSH0038.md) (#915) |
| `lock` | 1 | Not supported: [GSH0047](../03_bcl_api/diagnostics/GSH0047.md) - a host mutex object; use `Gpu.Atomic` |
| `using` statement over a struct that implements `IDisposable`, also nested and left through `break` | 1 | Supported (without a barrier: see the next row) |
| `using` statement with a `Gpu.SyncThreads()` in its block, or in a body that has a barrier | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#928) |
| Array element out of range, negative index | 1 | Broken: native CPU and CUDA do not throw (#718) |

### Arrays, parameters and calls

| Feature | C# | Status |
| :--- | :--- | :--- |
| `Length` of an array parameter; `== null` and `!= null`; an index of type `uint`, `long`, `byte`, `char`, `short` | 1 | Supported |
| `int[] x = { ... }`, `new int[N]` of a constant size, element writes and `Length` | 1 | Supported |
| `int[] x = { ... }` kept across a barrier | 1 | Broken: generated C# does not compile (#2491) |
| `new int[N]` of a constant size kept across a barrier | 1 | Broken: native CPU build stops with `#error GSH0001` (#1554) |
| `new int[n]` with a thread-dependent `n` | 1 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - a GPU thread stack cannot grow |
| An array passed to a device function and changed there | 1 | Supported |
| `Array.GetLength`, `LongLength`, `Rank`; rectangular arrays `int[,]` and `foreach` over them | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2515) |
| `params` array parameter | 1 | Not supported: [GSH0034](../03_bcl_api/diagnostics/GSH0034.md) - the call creates a heap array |
| `out` and `ref` parameters, early `return` in a `void` function with `out`, the same variable passed twice by `ref` | 1 | Supported |
| Recursive and mutually recursive device functions | 1 | Supported |
| Struct indexer (`this[int]`): get, set, get and set with `+=` | 1 | Broken: the native and CUDA builds fail, no diagnostic (#1033) |
| Struct indexer with two parameters | 1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2531) |

### Structs, properties and interfaces

| Feature | C# | Status |
| :--- | :--- | :--- |
| Struct constructors with parameters, instance methods, mutating methods, `this = ...`, constructor chaining, `readonly` fields | 1 | Supported |
| Struct assignment and by-value passing copy; nested structs; a struct array parameter with member calls on its elements | 1 | Supported |
| Calling a mutating method on a `readonly` field of a struct type mutates a copy | 1 | Supported |
| Struct with a `volatile` field or an `int*` field; `[StructLayout(Explicit)]` with overlapping `[FieldOffset]` fields | 1 | Supported |
| Struct with only a `const` field and a static method; types nested in a struct or a static class | 1 | Supported |
| `static readonly` field of an unmanaged type read in device code | 1 | Not supported yet: [GSH0065](../03_bcl_api/diagnostics/GSH0065.md) (#901) |
| Mutable `static` field, static constructor, or `static` member of a struct that is not a `const` | 1 | Not supported: [GSH0065](../03_bcl_api/diagnostics/GSH0065.md) - host memory |
| Properties with `get` / `set` over a field, computed `get`-only properties, `++` and `+=` on a property; `private set`, `internal set` | 1, 2 | Supported |
| Event declared in a struct | 1 | Not supported: [GSH0078](../03_bcl_api/diagnostics/GSH0078.md) - the backing field is a delegate, a reference type |
| Struct that implements an interface, a method called on the struct type directly | 1 | Supported |
| Struct converted to its interface type and called through it; explicit interface implementation called through a cast | 1 | Not supported yet: [GSH0107](../03_bcl_api/diagnostics/GSH0107.md) (#2533) |
| Struct that overrides `Equals(object)` and `GetHashCode`, or `ToString`, called directly | 1 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md), [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) - the `object` parameter and the `string` result are heap values |
| Fixed-size buffers (`fixed int V[8]`) of `byte`, `short`, `char`, `double`, `bool`, `long`: in a local struct, copied with the struct, as a kernel parameter and as an array element | 2 | Supported |

### Delegates and anonymous methods

| Feature | C# | Status |
| :--- | :--- | :--- |
| `delegate` type, `Func<T, R>` and `Action<T>` converted from a method group and invoked as `f(x)`; `!= null` and `== null` on a delegate | 1, 2 | Supported |
| Anonymous method (`delegate (int x) { ... }`), also capturing a local and with a `ref` parameter | 2 | Supported |
| Delegate as a parameter of a device function (a method group or an anonymous method as the argument) | 1 | Broken: CUDA build fails, no diagnostic (#2251) |
| `f.Invoke(x)` on a delegate | 1 | Broken: the native and CUDA builds fail, no diagnostic (#2485) |
| Anonymous method without a parameter list, converted to a delegate that has parameters | 2 | Broken: the native and CUDA builds fail, no diagnostic (#2489) |
| Delegate creation expression (`new Transform(Square)`) | 1 | Not supported yet: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) (#2521) |
| Anonymous method whose body holds `Gpu.SyncThreads()` | 2 | Not supported yet: [GSH0037](../03_bcl_api/diagnostics/GSH0037.md) (#2057) |
| Multicast delegate (`+=`, `-=`) | 1 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - the target list is a run-time heap object |
| Device function that returns a delegate which captures a parameter | 1 | Not supported: [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) - a returned closure outlives the frame |

### Unsafe code

| Feature | C# | Status |
| :--- | :--- | :--- |
| `unsafe` block in a method without a barrier | 1 | Supported |
| `unsafe` block in a device function that also reaches a barrier | 1 | Broken: generated C# does not compile (#1253) |
| Address-of a local, dereference, pointer to pointer, pointer to a struct (`->`, `(*p).F`), `stackalloc int*` | 1 | Supported (not kept across a barrier: see the next row) |
| Pointer to a local or a `stackalloc` buffer kept across a barrier | 1 | Not supported yet: [GSH0041](../03_bcl_api/diagnostics/GSH0041.md) (#923) |
| `fixed` over an array, over `&array[i]`, over a field of an array element, with several declarators; pointer indexing, arithmetic, difference, comparison and casts | 1 | Supported |
| `Gpu.SyncThreads()` inside a `fixed` block, or a pointer from a `fixed` kept across a barrier | 1 | Not supported yet: [GSH0043](../03_bcl_api/diagnostics/GSH0043.md) (#924) |
| `fixed (char* p = "abc")` over a string literal | 1 | Broken: native and CUDA builds fail, no diagnostic (#2488) |
| `stackalloc` with a thread-dependent size | 1 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - a GPU thread stack cannot grow |

### Nullable values and generics (C# 2)

| Feature | C# | Status |
| :--- | :--- | :--- |
| `int?`: `HasValue`, `Value`, `??`, `GetValueOrDefault`, assignment of `null`, `== null`; `Nullable<int>` spelled out; `Nullable<S>` of a user struct; `int?` and `int?[]` as kernel parameters | 2 | Supported |
| Lifted numeric conversions between `int?`, `long?`, `double?`; `??` chains | 2 | Supported |
| Lifted operators on `int?` and `bool?`: `+ - * / %`, comparisons, `== !=` with a value, `&`, `\|`, `^`, `!`, unary `-` and `~`, `++`, `+=` | 2 | Broken: the native and CUDA builds fail, no diagnostic (#984) |
| `int?.Value` on `null`, `(int)n` of a `null` | 2 | Broken: native CPU and CUDA do not throw (#718) |
| Generic struct with fields and an object initializer, with a constructor, nested and with several type parameters | 2 | Supported |
| Generic struct that declares a `static` field that device code does not use | 2 | Supported |
| Reading the `static` field of a generic struct | 2 | Not supported: [GSH0065](../03_bcl_api/diagnostics/GSH0065.md) - host memory |
| Generic struct with instance device functions, or with constraints | 2 | Not supported yet: [GSH0066](../03_bcl_api/diagnostics/GSH0066.md) (#2513) |
| Static method of a generic struct | 2 | Not supported yet: [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) (#2513) |
| Generic device method, also with constraints (`struct`, an interface, `new()`) | 2 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Generic device method that does not use its type parameter, called as `Const<int>(t)` | 2 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2512) |
| Iterator device function (`yield return`, `yield break`) used by `foreach`, also nested | 2 | Supported |
| `Gpu.SyncThreads()` in the body of a `foreach` over a device iterator | 2 | Broken: generated C# does not compile (#2197) |
| Iterator that returns `IEnumerator<int>`, an iterator that is an instance method of a struct, a generic iterator | 2 | Not supported yet: [GSH0070](../03_bcl_api/diagnostics/GSH0070.md) (#918) |
| A device function that returns an array as `IEnumerable<int>` (it is not an iterator) | 2 | Not supported yet: [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) (#918) |
| `foreach` over a struct with a `GetEnumerator` pattern; `GetEnumerator`, `MoveNext`, `Current` called by hand | 1, 2 | Not supported yet: [GSH0007](../03_bcl_api/diagnostics/GSH0007.md), [GSH0019](../03_bcl_api/diagnostics/GSH0019.md) (#902) |
| `yield return` inside `try` / `finally` | 2 | Not supported: [GSH0038](../03_bcl_api/diagnostics/GSH0038.md) - CUDA device code has no exception unwinding |

## C# 3 to 6

Not listed yet.

## C# 7.0 to 7.3

Not listed yet.

## C# 8 and 9

Not listed yet.

## C# 10 to 12

Not listed yet.

## C# 13 to 15

The compiler builds against Roslyn 5.9 and parses the syntax of C# 13 to 15. Features that a newer compiler adds on top of C# 15 are not listed, because the compiler of this repository does not parse them.

| Feature | C# | Status |
| :--- | :--- | :--- |
| `\e` escape in a `char` literal and a `const char` | 13 | Supported (in a string, `"\e"` is reported as [GSH0002](../03_bcl_api/diagnostics/GSH0002.md), as every string) |
| Implicit index in an object initializer (`new Box { [^1] = v }`) | 13 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2518) |
| `System.Threading.Lock` and `lock (l)` | 13 | Not supported: [GSH0047](../03_bcl_api/diagnostics/GSH0047.md) - a host mutex object; use `Gpu.Atomic` |
| `using (l.EnterScope())` on a `Lock` | 13 | Not supported: [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) - a host mutex object; use `Gpu.Atomic` |
| `params ReadOnlySpan<T>` / `params Span<T>` parameter of a device function | 13 | Not supported yet: [GSH0034](../03_bcl_api/diagnostics/GSH0034.md) (#903) |
| Generic `params ReadOnlySpan<T>` | 13 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| `params IEnumerable<T>` / `params List<T>` | 13 | Not supported: [GSH0112](../03_bcl_api/diagnostics/GSH0112.md) - a managed collection has no device representation |
| `ref` local in an iterator (not used after a `yield`) | 13 | Broken: build fails, no diagnostic (#2504) |
| Address of a local or parameter (`&local`) in an iterator | 13 | Not applicable: C# rejects it (CS9239) |
| Pointer operations in an `unsafe` block of an iterator (not across a `yield`) | 13 | Supported |
| `async` method, `async` kernel, `await` | 13 | Not supported: [GSH0046](../03_bcl_api/diagnostics/GSH0046.md) - a kernel is not a resumable host task |
| `where T : allows ref struct` | 13 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Ref struct implementing an interface, direct call of its device function | 13 | Supported |
| Ref struct implementing an interface, called through a generic constraint | 13 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Default interface method on a ref struct | 13 | Not applicable: C# rejects it (CS9245) |
| Partial property in a struct | 13 | Supported |
| Partial indexer in a struct | 13 | Broken: build fails, no diagnostic (#1033) |
| `[OverloadResolutionPriority]` on a device function overload | 13 | Supported |
| Method group natural type (`var f = Twice; f(t)`) | 13 | Supported |
| Method group or lambda passed to a `Func<>` / `Action<>` parameter of a device function | 13 | Broken: CUDA build fails, no diagnostic (#2251) |
| `field` keyword in `get`, `set` and `init` accessors | 14 | Supported |
| First-class span: an array as the receiver of a `Span<T>` or `ReadOnlySpan<T>` extension | 14 | Supported (an array kept across a barrier: see the next row) |
| `int[]` from a collection expression, kept across a barrier | 12, 14 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| Generic extension on `ReadOnlySpan<T>` called on an array | 14 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| `nameof` of an unbound generic type (`nameof(List<>)`) | 14 | Supported |
| Lambda parameter modifiers without a type: `(ref x)`, `(in x)`, `(x, out r)`, `(ref readonly x)` | 14 | Supported |
| Lambda `(scoped s) => ...` (or `s => ...`) whose parameter is a `Span<T>` | 14 | Broken: CUDA build fails, no diagnostic (#2505) |
| Partial constructor in a struct | 14 | Supported |
| Partial event in a struct, accessors without a delegate field, declared and not subscribed | 14 | Supported |
| `+=` / `-=` on a partial event with accessors | 14 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - read as delegate combination (#2548) |
| Partial event in a struct whose implementing part keeps a delegate field | 14 | Not supported: [GSH0078](../03_bcl_api/diagnostics/GSH0078.md) - the field is a delegate, a reference type with no device layout |
| Extension block: instance and static methods | 14 | Broken: the generator throws and no launcher is made (#885) |
| Extension block: operator | 14 | Broken: internal compiler error (#885) |
| Extension block: static property | 14 | Broken: wrong diagnostic with an empty name (#885) |
| Extension block: instance property | 14 | Broken: build fails, no diagnostic (#885) |
| Extension indexer in an extension block | 15 | Broken: build fails, no diagnostic (#885) |
| Null-conditional assignment on an array (`a?[i] = v`, `a?[i] += v`) | 14 | Supported |
| Null-conditional assignment to a field through a `Nullable<struct>` (`s?.X = v`) | 14 | Not applicable: C# rejects it (CS0131) |
| User-defined compound assignment operator (`void operator +=`) | 14 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) (#900) |
| Optional and named arguments in an `Expression` tree | 14 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - an expression tree is a heap graph |
| Collection expression arguments `[with(...), ..]` on a device `[CollectionBuilder]` type | 15 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2520) |
| Collection expression arguments on `List<T>` | 15 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - `List<T>` is a heap collection |
| Collection expression arguments on an array | 15 | Not applicable: C# rejects it (CS9355) |
| `union` types: construction, `switch`, `is` | 15 | Not supported yet: [GSH0078](../03_bcl_api/diagnostics/GSH0078.md) (#2527) |
| `union` declared and not used by the kernel | 15 | Supported |
| `closed` class hierarchy used in a kernel | 15 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - the cases are classes |
| `closed` class declared and not used by the kernel | 15 | Supported |
| Labeled `break` / `continue` | 15 | Supported (also when the named loop or switch contains a barrier, warp collective or suspending call) |
| Types named with the contextual keywords `@union` / `@closed` | 15 | Supported |
| Extended layout attribute of .NET 11 on a struct | 15 | Not probed: the attribute is new in .NET 11 and the compiler ignores it; the test projects build for .NET 10 |
| Ignored directives (`#:`), UTF-8 literals in the data section, runtime async | 14, 15 | Not applicable: no meaning inside a device body |

## See also

### Language Specification

- [1. Language Specification](00_index.md)
- [2. Lexical Structure and Syntax](02_lexical_and_syntax.md)
- [5. Limitations and Diagnostics](05_limitations.md)
- [6. Semantics Charter](06_semantics.md)
