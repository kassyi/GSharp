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

Not listed yet.

## C# 3 to 6

Not listed yet.

## C# 7.0 to 7.3

Rows about a barrier (`Gpu.SyncThreads()`) say what happens when the variable of the row is used after it; where a row does not mention a barrier, the form was tried with and without one and gives the same value.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Tuple local created with `default` and filled element by element (`p.Item1`, declared names, a `long` and an `int` element, nine elements) | 7.0 | Supported |
| Tuple variable passed to a device function, returned from one, passed `ref` or `out` | 7.0 | Supported (not when an `out` variable is used after a barrier: see the `out var` rows below) |
| Tuple as a struct field (element assignment) and as a kernel parameter | 7.0 | Supported |
| Swap of locals `(a, b) = (b, a)` | 7.0 | Supported |
| Tuple literal held in a local (`(int, int) p = (a, b)`, named, nested) or in a struct field initializer | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| Tuple literal as the argument or the return value of a device function | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| Tuple element names inferred from variables (`var p = (a, b); p.a`) | 7.1 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| `==` and `!=` on tuple literals | 7.3 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| `==` and `!=` on two tuple variables | 7.3 | Broken: native and CUDA builds fail, no diagnostic (#2298) |
| Local array of tuples (`new (int, int)[3]`) | 7.0 | Broken: CPU dialect stops with a wrong message, CUDA builds (#2496) |
| Deconstruction declaration of a tuple literal (`var (a, b) = (x, y)`, typed, nested, with discards) | 7.0 | Supported (not when a variable is used after a barrier: see the next row) |
| Deconstruction declaration whose variables are used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| Deconstruction assignment to existing locals, array elements, fields and a computed property | 7.0 | Supported |
| Deconstruction of a value that is not a tuple literal (`Deconstruct` method, tuple variable, device function result), `foreach (var (a, b) in tuples)`, a deconstruction assignment whose value is used | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| Discards: `_ = expr`, `out _`, `(_, x) = ...` | 7.0 | Supported |
| `is` with a declaration pattern (`v is int i`, `n is int v` on a `Nullable`, a struct type), negated, in `while`, `&&`, `\|\|` and `?:` | 7.0 | Supported (not when the pattern variable is used after a barrier: see the row below) |
| `is null` on a `Nullable<T>` | 7.0 | Supported |
| `is` with a constant written as a literal (`v is 0`, `v is -16`) | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2508) |
| `is` with a constant written as a name (`v is K`, `c is Color.Blue`) | 7.0 | Broken: always true on the native and CUDA paths, no diagnostic (#2227) |
| `var` pattern (`v is var w`) | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2508) |
| Type pattern on an `object` (`o is int i`) | 7.0 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - a boxed value is a heap object with a run-time type |
| Pattern variable of an `is` expression used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| `switch` statement with constant cases and `default` | 7.0 | Supported |
| `switch` statement with pattern labels that have a `when` clause (`case int i when ...`, `case 1 when ...`) | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2508) |
| `switch` statement on a `Nullable<int>` with `case null` | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2508) |
| Pattern matching on a generic type parameter (`T v; v is int i`) | 7.1 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Local function: capturing, recursive, mutually recursive, declared after use, in a loop, with optional, `ref` and `out` parameters, converted to a delegate | 7.0 | Supported |
| Generic local function | 7.0 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2514) |
| Local function that contains `Gpu.SyncThreads()` | 7.0 | Not supported yet: [GSH0037](../03_bcl_api/diagnostics/GSH0037.md) (#2057) |
| Local function that is an iterator (`yield return`) | 7.0 | Not supported yet: [GSH0070](../03_bcl_api/diagnostics/GSH0070.md) (#918) |
| Local function with a `params` array | 7.0 | Not supported: [GSH0034](../03_bcl_api/diagnostics/GSH0034.md) - a `params` call creates a heap array |
| `out var`, `out int x`, `out _`, in a condition, a loop condition and a lambda, with a struct type | 7.0 | Supported (not when the variable is used after a barrier: see the next row) |
| `out var` local used after a barrier | 7.0 | Broken: managed build fails, no diagnostic (#967) |
| `ref` local of a local, a struct field, an array element or a `Span` element, passed on as a `ref` argument | 7.0 | Supported |
| `ref` or `ref readonly` local held across a barrier | 7.0 | Not supported yet: [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) (#921) |
| `ref` return of an array element or a struct field, conditional `ref` return, `ref readonly` return | 7.0, 7.2 | Supported (a result held across a barrier: see the row above) |
| Conditional `ref` expression (`ref (c ? ref a : ref b)`) | 7.2 | Supported |
| `ref` extension methods (`this ref int`, `this ref Struct`, `this in Struct`) | 7.2 | Supported |
| `ref` local reassigned (`x = ref y`), also from a conditional `ref` | 7.3 | Supported |
| `ref` local reassigned across a barrier | 7.3 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) on the CPU dialect (#921) |
| `ref` local reassigned to elements of a stack array | 7.3 | Not supported yet: [GSH0091](../03_bcl_api/diagnostics/GSH0091.md) (#914) |
| `for (ref int x = ref p; ...; x = ref q)` | 7.3 | Broken: native build fails, no diagnostic (#2494) |
| `foreach (ref int x in span)` and `foreach (ref readonly int x in span)` | 7.3 | Supported |
| `foreach (ref ...)` with a barrier in the body | 7.3 | Not supported yet: [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) (#921) |
| Throw expression (`?? throw`, `c ? a : throw`, `=> throw`) | 7.0 | Supported (an executed throw ends the launch with the exception) |
| Binary literals and digit separators | 7.0 | Supported |
| Leading digit separator (`0b_1010`, `0x_FF`) | 7.2 | Supported |
| Expression-bodied constructor, accessors and method of a struct | 7.0 | Supported |
| Struct indexer whose accessors are expression-bodied (`get => ...`, `set => ...`) | 7.0 | Broken: native build fails, no diagnostic (#1033) |
| Expression-bodied finalizer | 7.0 | Not applicable: a class cannot be created in device code |
| Generalized async return type (`async ValueTask<int>`) | 7.0 | Not supported: [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) - a device function returns a value, not a resumable host task |
| `async Main | 7.1 | Not applicable: a host entry point, not device code |
| `default` literal | 7.1 | Supported |
| Non-trailing named arguments (`Mix(a: t, 2, c: 3)`) | 7.2 | Supported |
| `private protected` member of a kernel class | 7.2 | Supported |
| `readonly struct` and `readonly ref struct` | 7.2 | Supported |
| `in` parameter of a device function and of a kernel | 7.2 | Supported |
| User-defined `ref struct` (with a `Span` field, passed `ref`, returned) | 7.2 | Supported |
| `ref struct` held across a barrier | 7.2 | Not supported yet: [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) (#921) |
| `stackalloc` with an initializer (`Span<int>`, `int*`, a sized array, as an argument) | 7.3 | Supported |
| `stackalloc` span held across a barrier | 7.3 | Not supported yet: [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) (#921) |
| `fixed` on a `Span<int>` (through `GetPinnableReference`) | 7.3 | Supported |
| `fixed` on a struct with an instance `GetPinnableReference` | 7.3 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2530) |
| Indexing a fixed-size buffer without a `fixed` statement | 7.3 | Supported |
| Generic struct with `where T : unmanaged`, `struct, Enum` or `Delegate` | 7.3 | Supported |
| Generic device function with an `unmanaged` or `Enum` constraint | 7.3 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Attribute on the backing field (`[field: ...]` on an automatic property) | 7.3 | Supported |
| Expression variable in a constructor initializer or a struct field initializer | 7.3 | Broken: native build fails, no diagnostic (#2495) |
| Expression variable in a static field initializer read by device code | 7.3 | Not supported: [GSH0065](../03_bcl_api/diagnostics/GSH0065.md) - static fields live in host memory |
| Expression variable in a query | 7.3 | Not supported: [GSH0008](../03_bcl_api/diagnostics/GSH0008.md) - a query needs `System.Linq` |
| Improved overload candidates: overloads by `int`, `long`, `float` and struct, a method group converted to a delegate | 7.3 | Supported |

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
