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
| Extension block: static method with `[GpuDeviceFunction]` | 14 | Supported on every path: C# compiles it to a static method of the class around the block, and G# names and calls it as that method. A block with type parameters works when the member does not name them; naming one is [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) |
| Extension block: instance method with `[GpuDeviceFunction]` | 14 | Reported: [GSH0066](../03_bcl_api/diagnostics/GSH0066.md) (the receiver of the block has no place in the device function forms) (#885) |
| Extension block: `[GpuKernel]` | 14 | Reported: [GSH0111](../03_bcl_api/diagnostics/GSH0111.md) |
| Extension block: operator | 14 | Broken: internal compiler error (#885) |
| Extension block: static property | 14 | Reported: [GSH0065](../03_bcl_api/diagnostics/GSH0065.md), naming the class around the block, as for every static property (#885) |
| Extension block: instance property | 14 | An accessor with `[GpuDeviceFunction]` is reported: [GSH0066](../03_bcl_api/diagnostics/GSH0066.md). Without the attribute: broken, the build fails with no diagnostic (#885) |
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
