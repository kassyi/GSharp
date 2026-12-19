---
title: "7. C# Language Feature Support in Device Code"
site: "Curius Documentation"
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
| `Not supported yet: CURInnnn (#n)` | The form is a valid use of the device, so it is meant to work. The compiler reports the diagnostic today instead of building it; the issue tracks the work. |
| `Not supported: CURInnnn - reason` | The form stays rejected: it needs something device code does not have, such as a heap object or an exception. The compiler reports the diagnostic. |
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
| `extern alias` (`X::Type` of an extern alias) | 2 | Supported in the body of a kernel or device function, in a local that lives across a barrier, and when the directive is in a namespace declaration: the generated managed file repeats the `extern alias` directives of the declaring file. Not supported as the type of a kernel parameter: the generated launchers write the type as `global::` and the managed build fails with CS0400 and CS1503 (#2966). Not probed on the native and CUDA paths |
| The undocumented keywords for varargs and typed references | 1 | Not probed: undocumented keywords with no device meaning |
| Comments, also ones that end in a backslash or hold `//` inside a string or a `char` | 1 | Supported |
| Identifiers spelled with `\u` escapes (that name an ASCII identifier) and verbatim names (`@class`, `@int`) | 1 | Supported |
| Identifiers with non-ASCII letters (`é`) | 1 | Broken: native build fails on non-UTF-8 Windows code pages, no diagnostic (#2579) |
| Names of C++ keywords and macros (`auto`, `register`, `signed`, `template`) and of CUDA types (`float2`, `dim3`, `int4`) for locals, parameters, structs and device functions | 1 | Supported |
| Identifier that contains `__` | 1 | Not supported yet: [CURI0055](../03_bcl_api/diagnostics/CURI0055.md) (#916) |
| `using` alias of a type or a static type (`using M = System.Math;`), `global::` qualifier, `namespace A.B` and `namespace A { namespace B { } }` | 1, 2 | Supported |
| `::` alias qualifier of a `using` alias (`Alias::Type`), also of a generic type | 2 | Supported |
| Attributes on a device function (`[MethodImpl]`, `[Obsolete]`, the `return:` target, a user-defined attribute) and a call to an `[Obsolete]` function | 1 | Supported |
| `[module: ...]` attribute in the file of a kernel | 1 | Supported |
| Kernel in a nested static class, kernel class split over two files (`partial`), `[GpuDeviceFunction]` in a separate static class | 1, 2 | Supported |
| `partial` struct split over two declarations | 2 | Supported |
| `[GpuKernel]` as an instance method, or in a struct | 1 | Not supported: [CURI0111](../03_bcl_api/diagnostics/CURI0111.md) - a kernel is a static entry point |
| `[GpuKernel]` on a generic method | 2 | Not supported yet: [CURI0111](../03_bcl_api/diagnostics/CURI0111.md) (#1752) |
| `[GpuKernel]` that returns a value | 1 | Not probed: a kernel result is not collected by the test harness; the form builds with no diagnostic |
| `yield` in a `[GpuKernel]` | 2 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) - a kernel is an entry point, not an iterator |
| `[GpuDeviceFunction]` instance method on a class | 1 | Not supported: [CURI0066](../03_bcl_api/diagnostics/CURI0066.md) - device code has no class instances |
| Call to an ordinary static method that has no `[GpuDeviceFunction]` | 1 | Not supported: [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) - the attribute is the explicit marker that a method is device code |
| `extern` (`[DllImport]`) method called from device code | 1 | Not supported: [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) - a managed-only runtime service |

### Literals, constants and types

| Feature | C# | Status |
| :--- | :--- | :--- |
| Integer, `uint`, `long`, `ulong`, hexadecimal and `int.MinValue` literals | 1 | Supported |
| Floating-point literals (`1.5f`, `.5`, `1e3`, `1E-3`, `1d`, `16777217f`) and `char` literals with escapes | 1 | Supported |
| `const` fields and locals with folded expressions; `const string` field with `Length` and an index | 1 | Supported |
| `default(T)` for built-in types, enums, structs, nullable and generic structs | 2 | Supported |
| `sizeof` of a built-in type inside a larger constant expression (`sizeof(int) * 100 + t`), also in an `unsafe` class | 1 | Supported |
| `sizeof(int)` as a lone operand, and `sizeof` of an enum (the size of its underlying type) | 1 | Supported |
| `sizeof` of a struct | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2526) |
| `typeof(int)` and `typeof(T)` used as a value | 1, 2 | Not supported: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) - a `Type` is a reflection object |
| `decimal` | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2532) |
| `string` local, `string` initialised from a literal, `Length` of it | 1 | Not supported yet: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) (#2301) |
| `string` parameter of a device function: `Length`, an index, `==`, and `??` of parameters passed on as an argument | 1, 2 | Supported (as a read-only view of constants) |
| `??` of `string` parameters, the result kept in a `string` local | 2 | Not supported yet: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) (#2301) |
| `string` concatenation | 1 | Not supported: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) - each concatenation creates a string |
| `switch` on a `string` | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2510) |
| `object`: boxing an `int`, `is` / `as` / unbox, a local set to `null` | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - a boxed value is a heap object |
| Class instance: `new` of a class | 1 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a class instance is a heap object |
| Class instance as a kernel parameter | 1 | Not supported: [CURI0112](../03_bcl_api/diagnostics/CURI0112.md) - the parameter has no device layout |
| `abstract` class with `virtual` / `override` dispatch | 1 | Not supported: [CURI0066](../03_bcl_api/diagnostics/CURI0066.md) - dynamic dispatch through a class instance |
| Jagged array `int[][]` as a kernel parameter | 1 | Not supported: [CURI0112](../03_bcl_api/diagnostics/CURI0112.md) - the rows are managed references (#1708 plans a launch form) |
| Jagged array `int[][]` created in device code (`int[][] rows = new int[2][]`) with kernel arrays assigned to its elements, also passed to a device function | 1 | Supported |
| Jagged array created in device code and returned from a device function (`return rows;`) | 1 | Not supported: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) for the return type, and [CURI0091](../03_bcl_api/diagnostics/CURI0091.md) for the stack array |
| Jagged array created in device code with a length that is not a constant (`new int[n][]`) | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) |
| Row creation in device code (`rows[0] = new int[3]`) | 1 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a new array is a heap object |
| `List<int>` | 2 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - `List<T>` is a heap collection |
| `KeyValuePair<int, int>` and other BCL generic structs | 2 | Not supported yet: [CURI0088](../03_bcl_api/diagnostics/CURI0088.md) (#2525) |
| Enumerations with every underlying type: arithmetic, casts, comparison, `default` | 1 | Supported |
| `[Flags]` enum with `\|`, `&`, `^`, `~`, compound assignment and `(f & X) != 0` | 1 | Supported |
| `Enum.HasFlag` | 1 | Not supported yet: [CURI0109](../03_bcl_api/diagnostics/CURI0109.md) (#449) |
| `Enum.ToString`, `Enum.IsDefined` | 1 | Not supported: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) - reflection over enum names |
| `Equals`, `GetHashCode`, `CompareTo` on `int` | 1 | Not supported yet: [CURI0109](../03_bcl_api/diagnostics/CURI0109.md) (#2522) |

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
| `q-- - -q + - -q`, `+ ++q`, `- --q` (a prefix operator next to an operand that begins with the same sign) | 1 | Supported |
| Compound assignment on `int`, `byte`, `short`, `char`, `uint`, `long`, `double`; on an array element, with the index evaluated once | 1 | Supported |
| Prefix and postfix `++` and `--` on `int`, `byte`, `char`, `float`, `long` | 1 | Supported |
| Operands and arguments with side effects are evaluated left to right | 1 | Supported |
| `is` on a value type (always true) | 1 | Supported |
| Statements without an effect: parenthesized assignment, `++` on a discarded result, empty blocks | 1 | Supported |
| `checked` and `unchecked` expressions and blocks | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#723) |
| User-defined binary, unary, relational and equality operators, `++` / `--`, compound assignment, `&` and `\|` with `operator true` / `operator false` | 1 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) (#900) |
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
| `try` / `catch` | 1 | Not supported: [CURI0038](../03_bcl_api/diagnostics/CURI0038.md) - CUDA device code has no exception unwinding |
| `try` / `finally` | 1 | Not supported yet: [CURI0038](../03_bcl_api/diagnostics/CURI0038.md) (#915) |
| `lock` | 1 | Not supported: [CURI0047](../03_bcl_api/diagnostics/CURI0047.md) - a host mutex object; use `Gpu.Atomic` |
| `using` statement over a struct that implements `IDisposable`, also nested and left through `break` | 1 | Supported (without a barrier: see the next row) |
| `using` statement with a `Gpu.SyncThreads()` in its block, or in a body that has a barrier | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#928) |
| Array element out of range, negative index | 1 | Broken: native CPU and CUDA do not throw (#718) |

### Arrays, parameters and calls

| Feature | C# | Status |
| :--- | :--- | :--- |
| `Length` of an array parameter; `== null` and `!= null`; an index of type `uint`, `long`, `byte`, `char`, `short` | 1 | Supported |
| `int[] x = { ... }`, `new int[N]` of a constant size, element writes and `Length` | 1 | Supported |
| `int[] x = { ... }` kept across a barrier | 1 | Broken: generated C# does not compile (#2491) |
| `new int[N]` of a constant size kept across a barrier | 1 | Not supported yet on the native CPU build: the build stops with `#error` naming [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#1554) |
| `new int[n]` with a thread-dependent `n` | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - a GPU thread stack cannot grow |
| An array passed to a device function and changed there | 1 | Supported |
| `Array.GetLength`, `LongLength`, `Rank`; rectangular arrays `int[,]` and `foreach` over them | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2515) |
| `params` array parameter | 1 | Not supported: [CURI0034](../03_bcl_api/diagnostics/CURI0034.md) - the call creates a heap array |
| `out` and `ref` parameters, early `return` in a `void` function with `out`, the same variable passed twice by `ref` | 1 | Supported |
| Recursive and mutually recursive device functions | 1 | Supported |
| Struct indexer (`this[int]`) of a struct of the same compilation: get, and set as an assignment statement (`s[i] = v;`) | 1 | Supported |
| Struct indexer: `s[i] += v`, `s[i]++`, an assignment whose value is used, `ref` return, `params` or by-reference parameter, a parameter or result of a reference type (`string`, `object`, a class), an index that the assigned value reads or writes, a read whose indexes read or write the same variable as each other and as the receiver (`g[i++][i++, i]`), a struct that lies at an unaligned offset of a `[StructLayout(Pack = n)]` struct (also through a pointer, `p->Inner[i]`), an indexer of a struct from another assembly | 1 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#1033) |
| Struct indexer with two parameters, positional or named, with an optional parameter | 1 | Supported |

### Structs, properties and interfaces

| Feature | C# | Status |
| :--- | :--- | :--- |
| Struct constructors with parameters, instance methods, mutating methods, `this = ...`, constructor chaining, `readonly` fields | 1 | Supported |
| Struct assignment and by-value passing copy; nested structs; a struct array parameter with member calls on its elements | 1 | Supported |
| Calling a mutating method on a `readonly` field of a struct type mutates a copy | 1 | Supported |
| Struct with a `volatile` field or an `int*` field; `[StructLayout(Explicit)]` with overlapping `[FieldOffset]` fields | 1 | Supported |
| Struct with only a `const` field and a static method; types nested in a struct or a static class | 1 | Supported |
| `static readonly` field of an unmanaged type read in device code | 1 | Not supported yet: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md) (#901) |
| Mutable `static` field, static constructor, or `static` member of a struct that is not a `const` | 1 | Not supported: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md) - host memory |
| Properties with `get` / `set` over a field, computed `get`-only properties, `++` and `+=` on a property; `private set`, `internal set` | 1, 2 | Supported |
| Event declared in a struct | 1 | Not supported: [CURI0078](../03_bcl_api/diagnostics/CURI0078.md) - the backing field is a delegate, a reference type |
| Struct that implements an interface, a method called on the struct type directly | 1 | Supported |
| Struct converted to its interface type and called through it; explicit interface implementation called through a cast | 1 | Not supported yet: [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) (#2533) |
| Struct that overrides `Equals(object)` and `GetHashCode`, or `ToString`, called directly | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md), [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) - the `object` parameter and the `string` result are heap values |
| Fixed-size buffers (`fixed int V[8]`) of `byte`, `short`, `char`, `double`, `bool`, `long`: in a local struct, copied with the struct, as a kernel parameter and as an array element | 2 | Supported |

### Delegates and anonymous methods

| Feature | C# | Status |
| :--- | :--- | :--- |
| `delegate` type, `Func<T, R>` and `Action<T>` converted from a method group and invoked as `f(x)`; `!= null` and `== null` on a delegate | 1, 2 | Supported |
| Anonymous method (`delegate (int x) { ... }`), also capturing a local and with a `ref` parameter | 2 | Supported |
| Delegate as a parameter of a device function (a method group or an anonymous method as the argument) | 1 | Broken: CUDA build fails, no diagnostic (#2251) |
| `f.Invoke(x)` on a delegate | 1 | Broken: the native and CUDA builds fail, no diagnostic (#2485) |
| Anonymous method without a parameter list, converted to a delegate that has parameters | 2 | Broken: the native and CUDA builds fail, no diagnostic (#2489) |
| Delegate creation expression (`new Transform(Square)`) | 1 | Not supported yet: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) (#2521) |
| Anonymous method whose body holds `Gpu.SyncThreads()` | 2 | Not supported yet: [CURI0037](../03_bcl_api/diagnostics/CURI0037.md) (#2057) |
| Multicast delegate (`+=`, `-=`) | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - the target list is a run-time heap object |
| Device function that returns a delegate which captures a parameter | 1 | Not supported: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) - a returned closure outlives the frame |

### Unsafe code

| Feature | C# | Status |
| :--- | :--- | :--- |
| `unsafe` block in a method without a barrier | 1 | Supported |
| `unsafe` block in a device function that also reaches a barrier | 1 | Broken: generated C# does not compile (#1253) |
| Address-of a local, dereference, pointer to pointer, pointer to a struct (`->`, `(*p).F`), `stackalloc int*` | 1 | Supported (not kept across a barrier: see the next row) |
| Pointer to a local or a `stackalloc` buffer kept across a barrier | 1 | Not supported yet: [CURI0041](../03_bcl_api/diagnostics/CURI0041.md) (#923) |
| `fixed` over an array, over `&array[i]`, over a field of an array element, with several declarators; pointer indexing, arithmetic, difference, comparison and casts; `fixed (T* p = array)` gives `null` when the array is empty (`&array[i]` on an empty array is an out-of-range index) | 1 | Supported |
| `Gpu.SyncThreads()` inside a `fixed` block, or a pointer from a `fixed` kept across a barrier | 1 | Not supported yet: [CURI0043](../03_bcl_api/diagnostics/CURI0043.md) (#924) |
| `fixed (char* p = "abc")` over a string literal | 1 | Supported (reads the UTF-16 code units and the terminating zero of a string literal, a constant, `null` or a string parameter of a device function (a string kernel parameter, which is the only string that could come from the host, is [CURI0002](../03_bcl_api/diagnostics/CURI0002.md), as is a string that the device cannot make, such as `s + s`); the pointer may only be read: a store through it (also through a copy, a moved pointer, a cast, or a member of an element), or a use that may store (a ref to an element, an argument of a callee that is not shown to only read it, a store into a field, a conversion to a non-pointer) is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md)) |
| `stackalloc` with a thread-dependent size | 1 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - a GPU thread stack cannot grow |

### Nullable values and generics (C# 2)

| Feature | C# | Status |
| :--- | :--- | :--- |
| `int?`: `HasValue`, `Value`, `??`, `GetValueOrDefault`, assignment of `null`, `== null`; `Nullable<int>` spelled out; `Nullable<S>` of a user struct; `int?` and `int?[]` as kernel parameters | 2 | Supported |
| Lifted numeric conversions between `int?`, `long?`, `double?`; `??` chains | 2 | Supported |
| Lifted binary operators on `int?`, `short?`, `double?` and `bool?`: `+ - * / %`, `<< >>`, `& \| ^`, comparisons, `== !=` with a value or `null` (an arithmetic or shift operator, and a bitwise operator on integers, gives null when an operand is null; on `bool?`, `^` gives null when an operand is null, `false & null` is `false` and `true \| null` is `true`, and `&` and `\|` give null otherwise when an operand is null; `<`, `>`, `<=` and `>=` give false; `==` is true for two nulls and `!=` is true when exactly one operand is null; `int.MinValue / -1` gives `int.MinValue` on every path, as it does without the lifting) | 2 | Supported |
| Lifted unary operators `!`, `-`, `~` and `++` / `--` (prefix and postfix) on `int?`, `short?`, `byte?` and `bool?`; compound assignment (`+=` and the others) on a `Nullable` variable | 2 | Supported (not as `++` or `+=` on a computed property: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) names the form) |
| `int?.Value` on `null`, `(int)n` of a `null` | 2 | Broken: native CPU and CUDA do not throw (#718) |
| Generic struct with fields and an object initializer, with a constructor, nested and with several type parameters | 2 | Supported |
| Generic struct that declares a `static` field that device code does not use | 2 | Supported |
| Reading the `static` field of a generic struct | 2 | Not supported: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md) - host memory |
| Generic struct with instance device functions | 2 | Not supported yet: [CURI0066](../03_bcl_api/diagnostics/CURI0066.md) (#2513) |
| Static device function that returns its own generic struct (a factory `Make`) | 2 | Not supported yet: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) (#2513) |
| Generic device method, also with constraints (`struct`, an interface, `new()`) | 2 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Generic device method that does not use its type parameter, called as `Const<int>(t)` | 2 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2512) |
| Iterator device function (`yield return`, `yield break`) used by `foreach`, also nested | 2 | Supported |
| `Gpu.SyncThreads()` in the body of a `foreach` over a device iterator | 2 | Broken: generated C# does not compile (#2197) |
| Iterator that returns `IEnumerator<int>`, an iterator that is an instance method of a struct, a generic iterator | 2 | Not supported yet: [CURI0070](../03_bcl_api/diagnostics/CURI0070.md) (#918) |
| A device function that returns an array as `IEnumerable<int>` (it is not an iterator) | 2 | Not supported yet: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) (#918) |
| `foreach` over a struct with a `GetEnumerator` pattern; `GetEnumerator`, `MoveNext`, `Current` called by hand | 1, 2 | Not supported yet: [CURI0007](../03_bcl_api/diagnostics/CURI0007.md), [CURI0019](../03_bcl_api/diagnostics/CURI0019.md) (#902) |
| `yield return` inside `try` / `finally` | 2 | Not supported: [CURI0038](../03_bcl_api/diagnostics/CURI0038.md) - CUDA device code has no exception unwinding |

## C# 3 to 6

Each form that can run was run in a device function, inline in a kernel, and with a `Gpu.SyncThreads()` between the declaration and the use of its state, on the managed path, the native CPU path and CUDA; each form that the compiler rejects was compiled to see its diagnostic. The `Gpu.SyncThreads()` variant was run for the forms whose state can live across it; the optional `string` parameter was run without one. A local array kept across a barrier is a separate limit; see its row.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Implicitly typed local (`var`) with a typed initializer (`int`, `long`, `float`, `uint`, `byte`) | 3 | Supported |
| `var` initialized with a numeric literal whose text has no `.`, `e`, `E`, `u` or `l` (`var z = 5;`, `var f = 2f;`) | 3 | Not supported yet: [CURI0009](../03_bcl_api/diagnostics/CURI0009.md) (#930) |
| Implicitly typed array (`new[] { t, -t, 0 }`), also with a best common type (`new[] { 1, 2.5 }`) | 3 | Supported; not across a barrier on the native CPU path (#1554) |
| Implicitly typed array of arrays (`new[] { new[] { 1 }, new[] { 2 } }`) | 3 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - an array of arrays is a heap graph |
| `foreach` over a `new[] { ... }` expression | 3 | Not supported yet: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) (#912) |
| Anonymous type (`new { X = t, Y = 2 }`) | 3 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2516) |
| Object initializer on a struct: fields, property setters, nested (`In = { A = 1 }`), after a constructor call, in written order | 3 | Supported |
| Object initializer on a class | 3 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a class instance is a heap object |
| Collection initializer on `List<T>` | 3 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - `List<T>` is a heap collection |
| Collection initializer on a struct whose `Add` is an instance `[GpuDeviceFunction]`, also with several arguments | 3 | Supported (an `Add` without `[GpuDeviceFunction]` reports [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) at the element) |
| Collection initializer through an extension `Add`, `this ref` or by value (the by-value form adds to a copy, as in C#) | 6 | Supported |
| Index initializer on a struct indexer (`new S { [0] = t }`) | 6 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2518) |
| Expression lambda, statement lambda, lambda converted to a user-defined delegate type, `Action` / `Func` local called with call syntax | 3 | Supported |
| Lambda that captures a local changed after the lambda is created, or changes a captured local | 3 | Supported (called after a barrier too) while the lambda stays inside the scope of the local; a lambda kept past that scope is [CURI0127](../03_bcl_api/diagnostics/CURI0127.md) when the local can change after the lambda is made |
| Lambda that captures a `foreach` variable or a local declared in a loop body (a new variable per iteration) | 3, 5 | Supported for a lambda that is called in its iteration. One that is returned from the loop gets a copy of the variable when nothing writes it after the lambda is made, otherwise it is [CURI0127](../03_bcl_api/diagnostics/CURI0127.md). A function that returns two different lambdas, such as one from the loop and one after it, fails the native CPU build and the CUDA build with no diagnostic. Assigning the lambda to a delegate variable outside the loop is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md): each lambda has a type of its own on the device |
| Lambda that captures the `for` variable | 3 | A lambda kept past the loop is [CURI0127](../03_bcl_api/diagnostics/CURI0127.md) on every path (the `for` variable changes after the lambda is made). A lambda that is not kept past the loop is still broken on CUDA: the CUDA build fails with no diagnostic (#2251) |
| Lambda that outlives the block of its captured local | 3 | Supported for a lambda that a local function returns, when nothing writes the local after the lambda is made (the closure holds a copy), otherwise [CURI0127](../03_bcl_api/diagnostics/CURI0127.md). Assigning the lambda to a delegate variable outside the block is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md). A state machine kernel that keeps the variable in its frame across a barrier is also CURI0127 unless both CPU barrier models are `Stack` |
| `Func<A, R>` with a result type other than the argument type (`Func<int, long>`) | 3 | Broken: wrong result on the native CPU path (#2483) |
| Lambda that returns a struct (`Func<int, Pair>`) | 3 | Broken: native CPU build fails, no diagnostic (#2483) |
| Lambda passed to a device function with a `Func<>` parameter | 3 | Broken: CUDA build fails, no diagnostic (#2251) |
| `f.Invoke(x)` on a delegate local | 3 | Broken: build fails, no diagnostic (#2485) |
| `Func<Derived>` converted to `Func<Base>` (variance conversion of class type arguments) | 4 | Broken: native CPU build fails, no diagnostic (#2493) |
| Lambda converted to an expression tree (`Expression<Func<int, int>>`) | 3 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - an expression tree is a heap graph |
| Extension method on `int`, on a struct (the method changes its copy), on an array | 3 | Supported (an array kept across a barrier: see the row on an `int[]` kept across a barrier) |
| Generic extension method (`Id<T>(this T x)`) | 3 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Query expression (`from .. where .. select ..`) | 3 | Not supported: [CURI0008](../03_bcl_api/diagnostics/CURI0008.md) - `System.Linq` is outside the tenets of Curius |
| Auto-implemented property on a struct (`get; set;`, `private set`), also in a struct that is a kernel parameter | 3 | Supported |
| Partial method with an implementing part, and without one (the call and its arguments are removed, as in C#) | 3 | Supported |
| `dynamic` | 4 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - dynamic dispatch |
| Named arguments: reordered, with an omitted optional argument, evaluated in the written order | 4 | Supported |
| Optional parameter with a literal default: negative `int`, `-0.0` (the sign is kept), `float`, `bool`, `char`, `int? = null`; also on a `[GpuKernel]`, with named arguments at the launcher | 4 | Supported |
| Optional parameter whose default is an enum member, `long.MinValue`, a constant expression (`K * 2`) or `new T()` | 4 | Supported |
| Optional parameter of a struct type with `= default` or `= default(T)` | 4 | Supported |
| Optional `string` parameter of a device function with a literal or `null` default | 4 | Supported |
| Struct that implements a generic interface declared with `out T`; its method is called directly on the struct | 4 | Supported |
| COM interop forms (omitted `ref`, indexed properties, embedded interop types) | 4 | Not applicable: a COM call cannot be made from device code |
| `async` kernel, `async` device function, `await` | 5 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) - a kernel is not a resumable host task (in a device function the parts are reported as CURI0004, CURI0003, CURI0109 and CURI0065) |
| `[CallerLineNumber]`, `[CallerMemberName]`, `[CallerFilePath]` parameters | 5 | Supported |
| `nameof(...)`, also passed as a string argument to a device function | 6 | Supported |
| Interpolated string without holes (`$"abc"`) | 6 | Supported |
| Interpolated string with a hole (`$"v{t}"`) | 6 | Not supported: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) - each one creates a new string |
| `?.` and `?[]` on an array, on a kernel array parameter that is null or not, and on a `Nullable<struct>` field or property | 6 | Supported (a local array kept across a barrier: see the row on an `int[]` kept across a barrier) |
| `int[]` from a collection expression (or `new[]`) kept across a barrier: `?.`, `?[]`, extension receiver, `a?[i] = v` (C# 14) | 6, 12, 14 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| `?.` call of an instance method on a `Nullable<struct>` (`s?.Method()`, also a method that changes the struct, which changes the copy) | 6 | Supported |
| `?.` method call on `int?` (`x?.GetHashCode()`) | 6 | Not supported yet: [CURI0109](../03_bcl_api/diagnostics/CURI0109.md) (#2522) |
| `f?.Invoke(x)` on a delegate local | 6 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2521) |
| Expression-bodied method, `void` method, static method and get-only property | 6 | Supported |
| Expression-bodied indexer of a struct | 6 | Supported |
| Expression-bodied user-defined operator | 6 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) (#900) |
| Auto-property initializer (`{ get; set; } = 5`, `{ get; } = 7`) and getter-only auto-property assigned in the constructor; `default(T)` runs no initializer | 6 | Supported |
| Exception filter (`catch (E) when (c)`) and the `try` that holds it | 6 | Not supported: [CURI0038](../03_bcl_api/diagnostics/CURI0038.md) - CUDA device code has no exception unwinding (in a device function the `try` statement is reported as CURI0003) |
| `await` in `catch` and `finally` | 6 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) - a kernel is not a resumable host task (the enclosing `try` is CURI0038) |
| `using static` of a static class (members, constants, device functions) and of an enum type | 6 | Supported |
| Improved overload resolution | 6 | Not applicable: Roslyn chooses the overload at compile time and Curius sees the chosen method |

## C# 7.0 to 7.3

Rows about a barrier (`Gpu.SyncThreads()`) say what happens when the variable of the row is used after it; where a row does not mention a barrier, the form was tried with and without one and gives the same value.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Tuple local created with `default` and filled element by element (`p.Item1`, declared names, a `long` and an `int` element, nine elements) | 7.0 | Supported |
| Tuple variable passed to a device function, returned from one, passed `ref` or `out` | 7.0 | Supported (not when an `out` variable is used after a barrier: see the `out var` rows below) |
| Tuple as a struct field (element assignment) and as a kernel parameter | 7.0 | Supported |
| Swap of locals `(a, b) = (b, a)` | 7.0 | Supported |
| `var p = (a, y);` with a `Nullable` element, kept as it is | 7.0 | Supported |
| Tuple literal held in a typed local (`(int, int) p = (a, b)`, `(long, long) w = (x, 2)`, named, nested) | 7.0 | Supported |
| Tuple literal in a struct field initializer | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2298) |
| Tuple literal as the return value of a device function (`(int, int) Pair(int x) => (x + 1, x * 2)`) | 7.0 | Supported |
| Tuple literal as the argument of a device function | 7.0 | Supported |
| Tuple element names inferred from variables (`var p = (a, b); p.a`) | 7.1 | Supported |
| `==` and `!=` on tuples: literals, tuple variables, nested tuples, `Nullable` elements, `null` elements of a literal (`(a, 1) == (null, 1)`), elements of different types (every element is evaluated, left to right) | 7.3 | Supported |
| `==` and `!=` on a `Nullable` tuple (`(int, int)?`), or on tuples with an element that has no `==` in device code (`string`, a struct, `nint`) | 7.3 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2298) |
| Local array of tuples (`new (int, int)[3]`) | 7.0 | Not supported yet when kept across a barrier on the native CPU build: the build stops with `#error` naming [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2496); CUDA builds |
| Deconstruction declaration of a tuple literal (`var (a, b) = (x, y)`, typed, nested, with discards) | 7.0 | Supported (not when a variable is used after a barrier: see the next row) |
| Deconstruction declaration whose variables are used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| Deconstruction assignment to existing locals, array elements, fields and a computed property | 7.0 | Supported |
| Deconstruction of a tuple variable or of a tuple that a device function returns (`var (a, b) = p;`, `var (a, b) = Pair(x);`), also through an implicit user-defined conversion of an element and an explicit tuple conversion (`var (a, b) = ((long, long))p;`) | 7.0 | Supported |
| Deconstruction of a value that is not a tuple (`Deconstruct` method), `foreach (var (a, b) in tuples)`, a deconstruction assignment whose value is used | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2298) |
| Discards: `_ = expr`, `out _`, `(_, x) = ...` | 7.0 | Supported |
| `is` with a declaration pattern (`v is int i`, `n is int v` on a `Nullable`, a struct type), negated, in `while`, `&&`, `\|\|` and `?:` | 7.0 | Supported (not when the pattern variable is used after a barrier: see the row below) |
| `is null` on a `Nullable<T>` | 7.0 | Supported |
| `is` with a constant written as a literal (`v is 0`, `v is -16`) | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| `is` with a constant written as a name (`v is K`, `c is Color.Blue`) | 7.0 | Supported (a comparison with the constant; the operand is evaluated once; a `string` operand is compared by value, so `null` and `""` differ; the `null` constant on a `string`, and an operand that is not a primitive, an enum, a string or a `Nullable<T>` of a primitive or an enum, are [CURI0003](../03_bcl_api/diagnostics/CURI0003.md)) |
| `var` pattern (`v is var w`) | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| Type pattern on an `object` (`o is int i`) | 7.0 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - a boxed value is a heap object with a run-time type |
| Pattern variable of an `is` expression used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| `switch` statement with constant cases and `default` | 7.0 | Supported |
| `switch` statement with pattern labels that have a `when` clause (`case int i when ...`, `case 1 when ...`) | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| `switch` statement on a `Nullable<int>` (or another integer, `char`, `bool` or enum) with `case null` and `goto case null`; on a `Nullable` of a struct, `float` or `double`, `case null` and `default` | 7.0 | Supported (not with a barrier in a section on the native CPU build: the build stops with `#error` naming [CURI0003](../03_bcl_api/diagnostics/CURI0003.md)) |
| Pattern matching on a generic type parameter (`T v; v is int i`) | 7.1 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Local function: capturing, recursive, mutually recursive, declared after use, in a loop, with optional, `ref` and `out` parameters, converted to a delegate | 7.0 | Supported |
| Generic local function | 7.0 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2514) |
| Local function that contains `Gpu.SyncThreads()` | 7.0 | Not supported yet: [CURI0037](../03_bcl_api/diagnostics/CURI0037.md) (#2057) |
| Local function that is an iterator (`yield return`) | 7.0 | Not supported yet: [CURI0070](../03_bcl_api/diagnostics/CURI0070.md) (#918) |
| Local function with a `params` array | 7.0 | Not supported: [CURI0034](../03_bcl_api/diagnostics/CURI0034.md) - a `params` call creates a heap array |
| `out var`, `out int x`, `out _`, in a condition, a loop condition and a lambda, with a struct type | 7.0 | Supported (not when the variable is used after a barrier: see the next row) |
| `out var` local used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| `ref` local of a local, a struct field, an array element or a `Span` element, passed on as a `ref` argument | 7.0 | Supported |
| `ref` or `ref readonly` local held across a barrier | 7.0 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| `ref` return of an array element or a struct field, conditional `ref` return, `ref readonly` return | 7.0, 7.2 | Supported (a result held across a barrier: see the row above) |
| Conditional `ref` expression (`ref (c ? ref a : ref b)`) | 7.2 | Supported |
| `ref` extension methods (`this ref int`, `this ref Struct`, `this in Struct`) | 7.2 | Supported |
| `ref` local reassigned (`x = ref y`), also from a conditional `ref` | 7.3 | Supported |
| `ref` local reassigned across a barrier | 7.3 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) on the CPU dialect (#921) |
| `ref` local reassigned to elements of a stack array | 7.3 | Not supported yet: [CURI0091](../03_bcl_api/diagnostics/CURI0091.md) (#914) |
| `for (ref int x = ref p; ...; x = ref q)` | 7.3 | Supported |
| `foreach (ref int x in span)` and `foreach (ref readonly int x in span)` | 7.3 | Supported |
| `foreach (ref ...)` with a barrier in the body | 7.3 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| Throw expression (`?? throw`, `c ? a : throw`, `=> throw`) | 7.0 | Supported (an executed throw ends the launch with the exception) |
| Binary literals and digit separators | 7.0 | Supported |
| Leading digit separator (`0b_1010`, `0x_FF`) | 7.2 | Supported |
| Expression-bodied constructor, accessors and method of a struct | 7.0 | Supported |
| Struct indexer whose accessors are expression-bodied (`get => ...`, `set => ...`) | 7.0 | Supported |
| Expression-bodied finalizer | 7.0 | Not applicable: a class cannot be created in device code |
| Generalized async return type (`async ValueTask<int>`) | 7.0 | Not supported: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) (a device function returns a value, not a resumable host task) and [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) (the function is async), both at the method name |
| Generalized async return type with its own `[AsyncMethodBuilder]`, in an `async` device function that has no `await` | 7.0 | Not supported yet: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) (#2588) - the builder would have to run, which needs generic device functions and calls through an interface constraint |
| `async` local function, lambda or anonymous method inside a kernel or device function | 5, 7.0 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md), reported at the local function or at the `async` keyword; the enclosing kernel or device function gets no copy |
| `async Main | 7.1 | Not applicable: a host entry point, not device code |
| `default` literal | 7.1 | Supported |
| Non-trailing named arguments (`Mix(a: t, 2, c: 3)`) | 7.2 | Supported |
| `private protected` member of a kernel class | 7.2 | Supported |
| `readonly struct` and `readonly ref struct` | 7.2 | Supported |
| `in` parameter of a device function and of a kernel | 7.2 | Supported |
| User-defined `ref struct` (with a `Span` field, passed `ref`, returned) | 7.2 | Supported |
| `ref struct` held across a barrier | 7.2 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| `stackalloc` with an initializer (`Span<int>`, `int*`, a sized array, as an argument) | 7.3 | Supported |
| `stackalloc` span held across a barrier | 7.3 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| `fixed` on a `Span<int>` (through `GetPinnableReference`); the pointer is `null` when the span is empty | 7.3 | Supported |
| `fixed` on a struct with an instance `GetPinnableReference` | 7.3 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2530) |
| Indexing a fixed-size buffer without a `fixed` statement | 7.3 | Supported |
| Generic struct with `where T : unmanaged`, `struct, Enum` or `Delegate` | 7.3 | Supported |
| Generic device function with an `unmanaged` or `Enum` constraint | 7.3 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Attribute on the backing field (`[field: ...]` on an automatic property) | 7.3 | Supported |
| `out var` in a constructor initializer or a struct field initializer | 7.3 | Supported (the variable is declared before the call; two initializers or a constructor parameter may use the same name) |
| Pattern variable (`x is int k`) over a value type in a constructor initializer or a struct field initializer | 7.3 | Supported (the variable is declared before the call, as an `out var` is; a reference-type operand is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md), as in the rows above) |
| Expression variable in a static field initializer read by device code | 7.3 | Not supported: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md) - static fields live in host memory |
| Expression variable in a query | 7.3 | Not supported: [CURI0008](../03_bcl_api/diagnostics/CURI0008.md) - a query needs `System.Linq` |
| Improved overload candidates: overloads by `int`, `long`, `float` and struct, a method group converted to a delegate | 7.3 | Supported |

## C# 8 and 9

| Feature | C# | Status |
| :--- | :--- | :--- |
| Nullable reference types: `T?` annotations, `!`, `?.` and `??` on array locals and parameters | 8 | Supported |
| `??=` on a `Nullable<T>` local, on an element of a stack array of nullables and on a nullable field | 8 | Supported |
| `??` on an unconstrained type parameter (`T Or<T>(T a, T b) => a ?? b`) | 8 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) - the diagnostic of every generic device function, also one without `??` |
| Index from end `a[^k]` read on an array or a span, and as an assignment target (`a[^k] = v`, `+=`, `++`) | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Implicit index support: `r[^1]` on a user struct with `Length` and an `int` indexer | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| `System.Index` as a value (`Index ix = ^k`, `Index.FromEnd`, `GetOffset`, `a[ix]`) | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Range `s[1..3]`, `s[..2]`, `s[^2..]` on a `Span<T>` or `ReadOnlySpan<T>` | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Range on an array (`a[1..3]`) | 8 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - the C# form copies into a new array |
| `System.Range` as a value (`Range r = 1..^1`, `s[r]`, `GetOffsetAndLength`) | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Implicit range support: `w[1..3]` on a user struct with `Length` and `Slice(int, int)` | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Async streams (an asynchronous iterator method, `await foreach`), `await using`, and an async enumerator provided by an extension method | 8, 9 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) - a kernel is not a resumable host task |
| Property pattern (`p is { X: 0, Y: var y }`, `{ }` with a designation on a nullable, `{ Length: 3 }` on an array) in `is`, a switch statement and a switch expression | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2509) |
| Positional pattern (`p is (0, var y)`) and tuple patterns (`(a, b) switch { (0, 0) => ... }`) | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2509) |
| `x is null`, `x is not null` on a `Nullable<int>` and on an array; `n is int m` on a nullable | 7, 8 | Supported |
| Empty pattern without a designation: `n is { }`, `n is not { }`, `a is { }` | 8 | Supported |
| Constant pattern written as a name: `c is Color.Green`, `v is Five` (enum member, `const` field) | 7 | Supported (a comparison with the constant) |
| Relational, logical (`and`, `or`, `not`) and parenthesized patterns in `is`, also a literal constant combined with `not` or `or` | 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| Relational and logical pattern labels in a switch statement (`case < 0`, `case 1 or 2`, `case not 1`); a constant label and an enum label are supported | 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| `p is null` and `p is not null` on a pointer; `case null:` on a pointer | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| Switch expression on `int`, `long`, `ulong`, `byte`, `char`, `bool`, `float` and enum constants, with a discard arm, nested or as an argument | 8 | Supported |
| Switch expression on a `const` field, on a `Nullable<int>` with a `null` arm, with a `throw` arm and with arms of different types | 8, 9 | Supported |
| Switch expression arm with `when` | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| Relational, logical (`or`, `and`, `not`) and type patterns in a switch expression arm | 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2508) |
| `null` constant arm of a switch expression on a pointer | 8 | Supported |
| Switch expression and switch statement on a `string` | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2510) |
| `@$"..."` and `$@"..."` as a constant exception message | 8 | Supported |
| `@$"..."` assigned to a `string` local | 8 | Not supported: [CURI0002](../03_bcl_api/diagnostics/CURI0002.md) - an interpolated string creates a new string |
| `using` declaration (`using var x = new S();`) on an `IDisposable` struct: disposal in reverse order, also at an early `return` | 8 | Supported |
| `using` declaration with `Gpu.SyncThreads()` in its scope | 8 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#928) |
| Disposable `ref struct` (pattern-based `Dispose`) with `using var` and `using (...)` | 8 | Supported |
| Static local functions (value and `ref` parameters, expression body, called after a barrier) | 8 | Supported |
| Name shadowing: a lambda or local function parameter hides an outer local | 8 | Supported |
| Unmanaged constructed types: `UPair<int>*` and `stackalloc UPair<int>[2]` | 8 | Supported |
| `[Obsolete]` on a property accessor of a struct | 8 | Supported |
| Readonly members (`readonly` method, property and accessor; call through `in`; a call of a non-readonly method through `in` works on a copy) | 8 | Supported (the instance methods need `[GpuDeviceFunction]` and a `partial` struct, as for every struct method) |
| Default interface member of a struct called through an interface-typed local (`IScale s = new TripleScale(); s.Apply(v)`) | 8 | Not supported: [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) - dynamic dispatch through an interface |
| Default interface member called through a `T : IScale` constraint in a generic device function | 8 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2533) |
| Non-virtual static interface members called through the interface name (`IP.Twice(x)`, `static readonly` field) | 8 | Not supported yet: [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) (#2528) |
| `stackalloc` in a nested expression (`c ? stackalloc int[2] {..} : stackalloc int[3] {..}`, as an argument) | 8 | Supported |
| A span from a nested `stackalloc` held across a barrier | 8 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| `where T : notnull` on a generic struct | 8 | Supported |
| `where T : notnull` on a generic device function | 8 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) - the diagnostic of every generic device function |
| Override with implicit `class` / `struct` constraints, covariant return types, `[ModuleInitializer]`, `where U : default`, variance-safe static interface members | 8, 9 | Not applicable: class-only or declaration-only forms; a kernel next to them runs |
| Lambda discard parameters (`(_, _) => 7`) | 9 | Supported |
| Function pointer type and indirect call (`delegate*<int, int> fp = ...; fp(v)`) | 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2534) |
| Address of a device function (`&Twice`) | 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2534); the IR of the address also breaks an invariant (#2557) |
| Attributes on local functions, their parameters and return value | 9 | Supported |
| Extern local function (`[DllImport] static extern int F();`) | 9 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - an external call has no body to run on the device |
| Target-typed `new()` as a local initializer, an argument, a return value, an array element, a conditional branch and a nested initializer | 9 | Supported |
| Target-typed conditional with a nullable target (`int? n = c ? v : null`, `long? l = c ? null : 1`, `S? p = c ? null : new S { ... }`) | 9 | Supported |
| `[MemberNotNull]` | 9 | Not probed: the attribute is ambiguous in the test projects, which reference the compiler assembly that declares it |
| Extension `GetEnumerator` for `foreach` | 9 | Not supported yet: [CURI0007](../03_bcl_api/diagnostics/CURI0007.md) (#902) |
| `nint` and `nuint`: arithmetic, comparison, shifts, conversions, as a struct field, a stack array element, a parameter, a kernel parameter and a result | 9 | Supported (64-bit on every path) |
| `Math.Abs`, `Math.Max`, `Math.Min`, `Math.Sign` on `nint` and `nuint` | 9 | Supported |
| `nint.MaxValue`, `nint.MinValue`, `nuint.MaxValue`, `nint.Zero`, `nint.Size` | 9 | Not supported yet: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md) (#2524) |
| `sizeof(int)` or `sizeof(long)` as the whole expression | 1, 9 | Supported |
| `sizeof(int)` and `sizeof(long)` inside a larger constant expression (`sizeof(int) * 10`) | 1, 9 | Supported |
| `sizeof(nint)`, `sizeof(S)` and `sizeof` of a constructed unmanaged type | 8, 9 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2526) |
| Extended partial methods (`public static partial int F(int)`, also `[GpuKernel]`) | 9 | Supported |
| Top-level statements in the file that declares a kernel | 9 | Not applicable: a test project has its own entry point; the kernel generates |
| `init` accessors on a struct (auto, with a body, in a constructor initializer) | 9 | Supported |
| `record class` (`new`, `with`, as a kernel parameter) | 9 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a record class is a heap object |
| Static anonymous functions (`static x => ...`, `static delegate (int x) { ... }`) | 9 | Supported |
| `[SkipLocalsInit]` on a kernel, a device function and a type | 9 | Supported |
| `[SkipLocalsInit]` `stackalloc` span held across a barrier | 9 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |

## C# 10 to 12

The compiler accepts `record struct`, `with`, lambdas with natural types, `required` members and the other forms below as C# defines them. A form that is listed as not supported yet is reported by the compiler and tracked by the issue named in the row.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Positional `record struct`: construction, `with`, property read and `+=` | 10 | Supported |
| `readonly record struct`: construction and `with` | 10 | Supported |
| Non-positional `record struct` with an `init` property and an object initializer | 10 | Supported |
| Positional parameter matched by a field that the record declares | 10 | Supported |
| `record struct` that declares `ToString` or `PrintMembers` (not called from device code) | 10 | Supported |
| `record struct` `==`, `!=`, `Equals` and `GetHashCode` (also on a `readonly record struct`) | 10 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md), [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) (#900) |
| `record struct` deconstruction (`var (a, b) = p;`, `p.Deconstruct(out ...)`) | 10 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2298) |
| `record class` | 10 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a class instance is a managed heap object; device code has no heap |
| `with` on a plain, readonly or nested struct | 10 | Supported |
| `with` on an anonymous type | 10 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2516) |
| `global using`, `global using static` and `global using` alias | 10 | Supported |
| File-scoped namespace | 10 | Supported |
| Parameterless struct constructor | 10 | Supported |
| Field initializers in a struct | 10 | Supported |
| Lambda natural type (`var f = (int x) => x * 2;`) | 10 | Supported |
| Method group natural type and conversion (`var f = Twice;`, `Func<int, int> g = Twice;`) | 10 | Supported |
| Attributes on a lambda, on its parameters and on its return value | 10 | Supported |
| Explicit return type of a lambda (`long (int x) => ...`) | 10 | Supported |
| Extended property pattern (`o is { In.A: > 3 }`) in `is`, in a `switch` statement and in a `switch` expression | 10 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2509) |
| Constant interpolated string (`const string K = $"{A}cde";`) | 10 | Supported |
| Custom interpolated string handler | 10 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2529) |
| `[CallerArgumentExpression]` | 10 | Supported |
| Deconstruction that assigns one variable and declares another (`(a, var b) = ...`) | 10 | Supported |
| Variable declared by a deconstruction before `Gpu.SyncThreads()` and used after it | 10 | Broken: managed CPU build fails, no diagnostic (#967) |
| `[AsyncMethodBuilder]` on a device function that the kernel calls without `await` | 10 | Broken: build fails with the stack barrier model, no diagnostic (#2573) |
| `async` device function returning `Task<int>`, `await` | 10 | Not supported: [CURI0004](../03_bcl_api/diagnostics/CURI0004.md) - a kernel is not a resumable host task |
| `#line (l, c)-(l, c) n "file"`, `#line hidden` and `#line default` in a device body | 10 | Supported |
| Improved definite assignment | 10 | Not applicable: a compile-time analysis with no code change |
| Raw string literal passed to a `string` parameter of a device function or used as a `const string` | 11 | Supported |
| Newline inside an interpolation hole of a constant string | 11 | Supported |
| Static method that implements a `static abstract` interface member, called by type name (`S.Make(v)`) | 11 | Supported |
| `static abstract` or `static virtual` member, or operator, called through a type parameter (`T.Make(v)`) | 11 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Generic device function constrained to `INumber<T>` | 11 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Generic math members of primitives (`int.Abs`, `int.Clamp`, `uint.PopCount`, `uint.RotateLeft`, ...) | 11 | Not supported yet: [CURI0109](../03_bcl_api/diagnostics/CURI0109.md) (#2523) |
| List pattern and slice pattern in `is` (on a local array, a `Span<int>`, a kernel array parameter or a `string` parameter) | 11 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2509) |
| List pattern in a `switch` expression or a `switch` statement | 11 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2509) |
| `required` members (property and field) with an object initializer | 11 | Supported |
| Constant string pattern on a `ReadOnlySpan<char>` (`s is "abc"`, `case "abc"`) | 11 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2510) |
| Auto-default struct (a constructor that leaves fields unassigned) | 11 | Supported |
| `operator checked +` and the other checked user-defined operators | 11 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) (#900) |
| `checked(a + b)` and `checked { }` | 1, 11 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#723) |
| UTF-8 string literal (`"abc"u8`) | 11 | Broken: build fails, no diagnostic (#2499) |
| `>>>` and `>>>=` on integer types | 11 | Supported |
| User-defined `operator >>>` and `operator <<(S, S)` with a struct count | 11 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) (#900) |
| Ref field of a ref struct (also `ref readonly`) | 11 | Broken: build fails, no diagnostic (#2500) |
| Ref struct with a ref field held across `Gpu.SyncThreads()` | 11 | Not supported yet: [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) (#921) |
| `scoped` parameter (`scoped Span<int>`, `scoped ref int`) | 11 | Supported |
| `scoped` local (`scoped Span<int> s = ...;`) | 11 | Broken: build fails, no diagnostic (#2501) |
| `file` types | 11 | Supported |
| Generic attribute (`[Marker<int>(3)]`) | 11 | Supported |
| Numeric `IntPtr` and `UIntPtr` (C# 11); `nint` and `nuint` (C# 9) arithmetic, parameters and fields, also above 2^32 | 11 | Supported |
| `nameof` of a parameter in an attribute of its method | 11 | Supported |
| Primary constructor on a struct | 12 | Supported |
| Primary constructor on a class | 12 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - a class instance is a managed heap object; device code has no heap |
| Collection expression for an array local (`int[] a = [t, 1];`) | 12 | Supported (kept across a barrier: see the next row) |
| `int[]` from a collection expression, kept across a barrier | 12 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| Collection expression for a `Span<int>`, a `ReadOnlySpan<int>` or an argument | 12 | Supported |
| Empty collection expression `[]` for a `Span<int>` or a `ReadOnlySpan<int>` | 12 | Supported |
| Empty collection expression `[]` for an array | 12 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - a zero-length array cannot be told apart from a null array |
| Spread element (`[..a, 9]`) | 12 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2519) |
| Collection expression for `IEnumerable<int>`, `IReadOnlyCollection<int>` or `IReadOnlyList<int>` | 12 | Not supported yet: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - device code cannot represent an interface value |
| Collection expression for `List<int>`, `IList<int>`, `ICollection<int>` or `HashSet<int>` | 12 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - device code cannot represent a class or an interface value |
| Collection expression for a `[CollectionBuilder]` type | 12 | Supported (a builder that reaches a barrier: #1900) |
| Collection expression for a struct with an `Add` method | 12 | Supported: the constructor runs, then each element is evaluated and `Add` is called for it, in the written order, as in C#; a spread over an array, a `Span<T>` or a `ReadOnlySpan<T>` calls `Add` for each item. A generic `Add`, one that reaches a barrier, a spread over another sequence and a `with(...)` element report [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) at the element; an `Add` without `[GpuDeviceFunction]` reports [CURI0107](../03_bcl_api/diagnostics/CURI0107.md) |
| `[InlineArray]` struct: indexing, struct elements, as a struct field | 12 | Supported |
| `[InlineArray]` struct converted to `Span<T>` or `ReadOnlySpan<T>` | 12 | Broken: build fails, no diagnostic (#2502) |
| `[InlineArray]` struct indexed from the end (`b[^1]`) or by a range | 12 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2511) |
| Default parameter values on a lambda | 12 | Supported |
| `params` array on a lambda | 12 | Not supported: [CURI0034](../03_bcl_api/diagnostics/CURI0034.md) - a `params` call creates a heap array |
| `using` alias for a builtin, array, struct or nullable type | 12 | Supported |
| `using` alias for a pointer type (`using unsafe P = int*;`) | 12 | Supported |
| `using` alias for a tuple type (`using IntPair = (int A, int B);`, a local of the alias type) | 12 | Supported |
| Instance member through the type name in `nameof` (`nameof(S.Items.Length)`) | 12 | Supported |
| `ref readonly` parameter of a device function (called with `ref` and `in`) and of a kernel | 12 | Supported |
| `[Experimental]` on a device function or a struct used in device code | 12 | Broken: generated C# of the CPU dialect fails to compile (#2506) |
| Interceptors (`[InterceptsLocation]`) | 12 | Broken: the CPU paths run the original method (#1727) |

## C# 13 to 15

The compiler builds against Roslyn 5.9 and parses the syntax of C# 13 to 15. Features that a newer compiler adds on top of C# 15 are not listed, because the compiler of this repository does not parse them.

| Feature | C# | Status |
| :--- | :--- | :--- |
| `\e` escape in a `char` literal and a `const char` | 13 | Supported (in a string, `"\e"` is reported as [CURI0002](../03_bcl_api/diagnostics/CURI0002.md), as every string) |
| Implicit index in an object initializer (`new Box { [^1] = v }`) | 13 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2518) |
| `System.Threading.Lock` and `lock (l)` | 13 | Not supported: [CURI0047](../03_bcl_api/diagnostics/CURI0047.md) - a host mutex object; use `Gpu.Atomic` |
| `using (l.EnterScope())` on a `Lock` | 13 | Not supported: [CURI0109](../03_bcl_api/diagnostics/CURI0109.md) - a host mutex object; use `Gpu.Atomic` |
| `params ReadOnlySpan<T>` / `params Span<T>` parameter of a device function | 13 | Not supported yet: [CURI0034](../03_bcl_api/diagnostics/CURI0034.md) (#903) |
| Generic `params ReadOnlySpan<T>` | 13 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| `params IEnumerable<T>` / `params List<T>` | 13 | Not supported: [CURI0112](../03_bcl_api/diagnostics/CURI0112.md) - a managed collection has no device representation |
| `ref` local in an iterator (not used after a `yield`) | 13 | Broken: build fails, no diagnostic (#2504) |
| Address of a local or parameter (`&local`) in an iterator | 13 | Not applicable: C# rejects it (CS9239) |
| Pointer operations in an `unsafe` block of an iterator (not across a `yield`) | 13 | Supported |
| `async` method, `async` kernel, `await` | 13 | Not supported: [CURI0046](../03_bcl_api/diagnostics/CURI0046.md) - a kernel is not a resumable host task; an `async` device function (with or without `await`) is reported at its name and gets no copy. Lowering an `async` function without `await` through its builder is planned in #2588 (Lower await-less async device functions through their AsyncMethodBuilder) |
| `where T : allows ref struct` | 13 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Ref struct implementing an interface, direct call of its device function | 13 | Supported |
| Ref struct implementing an interface, called through a generic constraint | 13 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| Default interface method on a ref struct | 13 | Not applicable: C# rejects it (CS9245) |
| Partial property in a struct | 13 | Supported |
| Partial indexer in a struct | 13 | Broken: build fails, no diagnostic (#1033) |
| `[OverloadResolutionPriority]` on a device function overload | 13 | Supported |
| Method group natural type (`var f = Twice; f(t)`) | 13 | Supported |
| Method group or lambda passed to a `Func<>` / `Action<>` parameter of a device function | 13 | Broken: CUDA build fails, no diagnostic (#2251) |
| `field` keyword in `get`, `set` and `init` accessors | 14 | Supported |
| First-class span: an array as the receiver of a `Span<T>` or `ReadOnlySpan<T>` extension | 14 | Supported (an array kept across a barrier: see the next row) |
| `int[]` from a collection expression, kept across a barrier | 12, 14 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| Generic extension on `ReadOnlySpan<T>` called on an array | 14 | Not supported yet: [CURI0123](../03_bcl_api/diagnostics/CURI0123.md) (#2512) |
| `nameof` of an unbound generic type (`nameof(List<>)`) | 14 | Supported |
| Lambda parameter modifiers without a type: `(ref x)`, `(in x)`, `(x, out r)`, `(ref readonly x)` | 14 | Supported |
| Lambda `(scoped s) => ...` (or `s => ...`) whose parameter is a `Span<T>` | 14 | Supported (the lambda parameter is written with its inferred type) |
| Partial constructor in a struct | 14 | Supported |
| Partial event in a struct, accessors without a delegate field, declared and not subscribed | 14 | Supported |
| `+=` / `-=` on a partial event with accessors | 14 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - read as delegate combination (#2548) |
| Partial event in a struct whose implementing part keeps a delegate field | 14 | Not supported: [CURI0078](../03_bcl_api/diagnostics/CURI0078.md) - the field is a delegate, a reference type with no device layout |
| Extension block: static method with `[GpuDeviceFunction]` | 14 | Supported on every path: C# compiles it to a static method of the class around the block, and Curius names and calls it as that method. A block with type parameters works when the member does not name them; naming one is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) |
| Extension block: instance method with `[GpuDeviceFunction]` | 14 | Reported: [CURI0066](../03_bcl_api/diagnostics/CURI0066.md) (the receiver of the block has no place in the device function forms) (#885) |
| Extension block: `[GpuKernel]` | 14 | Reported: [CURI0111](../03_bcl_api/diagnostics/CURI0111.md) |
| Extension block: operator | 14 | Broken: internal compiler error (#885) |
| Extension block: static property | 14 | Reported: [CURI0065](../03_bcl_api/diagnostics/CURI0065.md), naming the class around the block, as for every static property (#885) |
| Extension block: instance property | 14 | An accessor with `[GpuDeviceFunction]` is reported: [CURI0066](../03_bcl_api/diagnostics/CURI0066.md). Without the attribute: broken, the build fails with no diagnostic (#885) |
| Extension indexer in an extension block | 15 | Broken: build fails, no diagnostic (#885) |
| Null-conditional assignment on an array (`a?[i] = v`, `a?[i] += v`) | 14 | Supported |
| Null-conditional assignment to a field through a `Nullable<struct>` (`s?.X = v`) | 14 | Not applicable: C# rejects it (CS0131) |
| User-defined compound assignment operator (`void operator +=`) | 14 | Not supported yet: [CURI0060](../03_bcl_api/diagnostics/CURI0060.md) (#900) |
| Optional and named arguments in an `Expression` tree | 14 | Not supported: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) - an expression tree is a heap graph |
| Collection expression arguments `[with(...), ..]` on a device `[CollectionBuilder]` type | 15 | Not supported yet: [CURI0003](../03_bcl_api/diagnostics/CURI0003.md) (#2520) |
| Collection expression arguments on `List<T>` | 15 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - `List<T>` is a class |
| Collection expression arguments on an array | 15 | Not applicable: C# rejects it (CS9355) |
| `union` types: construction, `switch`, `is` | 15 | Not supported yet: [CURI0078](../03_bcl_api/diagnostics/CURI0078.md) (#2527) |
| `union` declared and not used by the kernel | 15 | Supported |
| `closed` class hierarchy used in a kernel | 15 | Not supported: [CURI0001](../03_bcl_api/diagnostics/CURI0001.md) - the cases are classes |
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
