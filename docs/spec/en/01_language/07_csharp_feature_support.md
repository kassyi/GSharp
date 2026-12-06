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

Each form that can run was run in a device function, inline in a kernel, and with a `Gpu.SyncThreads()` between the declaration and the use of its state, on the managed path, the native CPU path and CUDA; each form that the compiler rejects was compiled to see its diagnostic. A local array kept across a barrier is a separate limit; see its row.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Implicitly typed local (`var`) with a typed initializer (`int`, `long`, `float`, `uint`, `byte`) | 3 | Supported |
| `var` initialized with an integer literal without a suffix (`var z = 5;`) | 3 | Not supported yet: [GSH0009](../03_bcl_api/diagnostics/GSH0009.md) (#930) |
| Implicitly typed array (`new[] { t, -t, 0 }`), also with a best common type (`new[] { 1, 2.5 }`) | 3 | Supported; not across a barrier on the native CPU path (#1554) |
| Implicitly typed array of arrays (`new[] { new[] { 1 }, new[] { 2 } }`) | 3 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - an array of arrays is a heap graph |
| `foreach` over a `new[] { ... }` expression | 3 | Not supported yet: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) (#912) |
| Anonymous type (`new { X = t, Y = 2 }`) | 3 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2516) |
| Object initializer on a struct: fields, property setters, nested (`In = { A = 1 }`), after a constructor call, in written order | 3 | Supported |
| Object initializer on a class | 3 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - a class instance is a heap object |
| Collection initializer on `List<T>` | 3 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - `List<T>` is a heap collection |
| Collection initializer on a struct whose `Add` is an instance `[GpuDeviceFunction]`, also with several arguments | 3 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2517) |
| Collection initializer through an extension `Add`, `this ref` or by value (the by-value form adds to a copy, as in C#) | 6 | Supported |
| Index initializer on a struct indexer (`new S { [0] = t }`) | 6 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2518) |
| Expression lambda, statement lambda, lambda converted to a user-defined delegate type, `Action` / `Func` local called with call syntax | 3 | Supported |
| Lambda that captures a local changed after the lambda is created, or changes a captured local | 3 | Supported (called after a barrier too) |
| Lambda that captures a `foreach` variable or a local declared in a loop body (a new variable per iteration) | 3, 5 | Broken: every lambda sees the last iteration on the native CPU path, CUDA build fails, no diagnostic (#2482) |
| Lambda that captures the `for` variable | 3 | Broken: CUDA build fails, no diagnostic (#2251) |
| Lambda that outlives the block of its captured local | 3 | Broken: reads a dead reference on the native CPU path (#2482) |
| `Func<A, R>` with a result type other than the argument type (`Func<int, long>`) | 3 | Broken: wrong result on the native CPU path (#2483) |
| Lambda that returns a struct (`Func<int, Pair>`) | 3 | Broken: native CPU build fails, no diagnostic (#2483) |
| Lambda passed to a device function with a `Func<>` parameter | 3 | Broken: CUDA build fails, no diagnostic (#2251) |
| `f.Invoke(x)` on a delegate local | 3 | Broken: build fails, no diagnostic (#2485) |
| `Func<Derived>` converted to `Func<Base>` (variance conversion of class type arguments) | 4 | Broken: native CPU build fails, no diagnostic (#2493) |
| Lambda converted to an expression tree (`Expression<Func<int, int>>`) | 3 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - an expression tree is a heap graph |
| Extension method on `int`, on a struct (the method changes its copy), on an array | 3 | Supported (an array kept across a barrier: see the row on an `int[]` kept across a barrier) |
| Generic extension method (`Id<T>(this T x)`) | 3 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Query expression (`from .. where .. select ..`) | 3 | Not supported: [GSH0008](../03_bcl_api/diagnostics/GSH0008.md) - `System.Linq` is outside the tenets of G# |
| Auto-implemented property on a struct (`get; set;`, `private set`), also in a struct that is a kernel parameter | 3 | Supported |
| Partial method with an implementing part, and without one (the call and its arguments are removed, as in C#) | 3 | Supported |
| `dynamic` | 4 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - dynamic dispatch |
| Named arguments: reordered, with an omitted optional argument, evaluated in the written order | 4 | Supported |
| Optional parameter with a literal default: negative `int`, `-0.0` (the sign is kept), `float`, `bool`, `char`, `int? = null`; also on a `[GpuKernel]`, with named arguments at the launcher | 4 | Supported |
| Optional parameter whose default is an enum member, `long.MinValue`, a constant expression (`K * 2`) or `new T()` | 4 | Broken: build fails, no diagnostic (#2487) |
| Optional parameter of a struct type with `= default` or `= default(T)` | 4 | Broken: internal compiler error GSH0048 (#2487) |
| Optional `string` parameter of a device function with a literal or `null` default | 4 | Supported |
| Struct that implements a generic interface declared with `out T`; its method is called directly on the struct | 4 | Supported |
| COM interop forms (omitted `ref`, indexed properties, embedded interop types) | 4 | Not applicable: a COM call cannot be made from device code |
| `async` kernel, `async` device function, `await` | 5 | Not supported: [GSH0046](../03_bcl_api/diagnostics/GSH0046.md) - a kernel is not a resumable host task (in a device function the parts are reported as GSH0004, GSH0003, GSH0109 and GSH0065) |
| `[CallerLineNumber]`, `[CallerMemberName]`, `[CallerFilePath]` parameters | 5 | Supported |
| `nameof(...)`, also passed as a string argument to a device function | 6 | Supported |
| Interpolated string without holes (`$"abc"`) | 6 | Supported |
| Interpolated string with a hole (`$"v{t}"`) | 6 | Not supported: [GSH0002](../03_bcl_api/diagnostics/GSH0002.md) - each one creates a new string |
| `?.` and `?[]` on an array, on a kernel array parameter that is null or not, and on a `Nullable<struct>` field or property | 6 | Supported (a local array kept across a barrier: see the row on an `int[]` kept across a barrier) |
| `int[]` from a collection expression (or `new[]`) kept across a barrier: `?.`, `?[]`, extension receiver, `a?[i] = v` | 6, 12 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| `?.` call of an instance method on a `Nullable<struct>` | 6 | Broken: build fails, no diagnostic (#2486) |
| `?.` method call on `int?` (`x?.GetHashCode()`) | 6 | Not supported yet: [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) (#2522) |
| `f?.Invoke(x)` on a delegate local | 6 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2521) |
| Expression-bodied method, `void` method, static method and get-only property | 6 | Supported |
| Expression-bodied indexer of a struct | 6 | Broken: build fails, no diagnostic (#1033) |
| Expression-bodied user-defined operator | 6 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) (#900) |
| Auto-property initializer (`{ get; set; } = 5`, `{ get; } = 7`) and getter-only auto-property assigned in the constructor; `default(T)` runs no initializer | 6 | Supported |
| Exception filter (`catch (E) when (c)`), `await` in `catch` and `finally` | 6 | Not supported: [GSH0038](../03_bcl_api/diagnostics/GSH0038.md) - CUDA device code has no exception unwinding (in a device function the `try` statement is reported as GSH0003) |
| `using static` of a static class (members, constants, device functions) and of an enum type | 6 | Supported |
| Improved overload resolution | 6 | Not applicable: Roslyn chooses the overload at compile time and G# sees the chosen method |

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
