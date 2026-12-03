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

The compiler accepts `record struct`, `with`, lambdas with natural types, `required` members and the other forms below as C# defines them. A form that is listed as not supported yet is reported by the compiler (or fails the build, where the row says so) and is tracked by the issue named in the row.

| Feature | C# | Status |
| :--- | :--- | :--- |
| Positional `record struct`: construction, `with`, property read and `+=` | 10 | Supported |
| `readonly record struct`: construction and `with` | 10 | Supported |
| Non-positional `record struct` with an `init` property and an object initializer | 10 | Supported |
| Positional parameter matched by a field that the record declares | 10 | Supported |
| `record struct` that declares `ToString` or `PrintMembers` (not called from device code) | 10 | Supported |
| `record struct` `==`, `!=`, `Equals` and `GetHashCode` (also on a `readonly record struct`) | 10 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md), [GSH0107](../03_bcl_api/diagnostics/GSH0107.md) (#900) |
| `record struct` deconstruction (`var (a, b) = p;`, `p.Deconstruct(out ...)`) | 10 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| `record class` | 10 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - a class instance is a managed heap object; device code has no heap |
| `with` on a plain, readonly or nested struct | 10 | Supported |
| `with` on an anonymous type | 10 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2516) |
| `global using`, `global using static` and `global using` alias | 10 | Supported |
| File-scoped namespace | 10 | Supported |
| Parameterless struct constructor | 10 | Supported |
| Field initializers in a struct | 10 | Supported |
| Lambda natural type (`var f = (int x) => x * 2;`) | 10 | Supported |
| Method group natural type and conversion (`var f = Twice;`, `Func<int, int> g = Twice;`) | 10 | Supported |
| Attributes on a lambda, on its parameters and on its return value | 10 | Supported |
| Explicit return type of a lambda (`long (int x) => ...`) | 10 | Supported |
| Extended property pattern (`o is { In.A: > 3 }`) in `is`, in a `switch` statement and in a `switch` expression | 10 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2509) |
| Constant interpolated string (`const string K = $"{A}cde";`) | 10 | Supported |
| Custom interpolated string handler | 10 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2529) |
| `[CallerArgumentExpression]` | 10 | Supported |
| Deconstruction that assigns one variable and declares another (`(a, var b) = ...`) | 10 | Supported |
| Variable declared by a deconstruction before `Gpu.SyncThreads()` and used after it | 10 | Broken: managed CPU build fails, no diagnostic (#967) |
| `[AsyncMethodBuilder]` on a device function that the kernel calls without `await` | 10 | Broken: build fails with the stack barrier model, no diagnostic (issue to be filed) |
| `async` device function returning `Task<int>`, `await` | 10 | Not supported: [GSH0004](../03_bcl_api/diagnostics/GSH0004.md) - a kernel is not a resumable host task |
| Implicit implementation of a non-public interface member | 10 | Not applicable: C# rejects the form (CS0737) |
| `#line (l, c)-(l, c) n "file"`, `#line hidden` and `#line default` in a device body | 10 | Supported |
| Improved definite assignment | 10 | Not applicable: a compile-time analysis with no code change |
| Raw string literal passed to a `string` parameter of a device function or used as a `const string` | 11 | Supported |
| Newline inside an interpolation hole of a constant string | 11 | Supported |
| `static abstract` / `static virtual` interface member called through the concrete struct | 11 | Supported |
| `static abstract` member or operator called through a type parameter (`T.Make(v)`) | 11 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Generic device function constrained to `INumber<T>` | 11 | Not supported yet: [GSH0123](../03_bcl_api/diagnostics/GSH0123.md) (#2512) |
| Generic math members of primitives (`int.Abs`, `int.Clamp`, `uint.PopCount`, `uint.RotateLeft`, ...) | 11 | Not supported yet: [GSH0109](../03_bcl_api/diagnostics/GSH0109.md) (#2523) |
| List pattern and slice pattern in `is` (on a local array, a `Span<int>`, a kernel array parameter or a `string` parameter) | 11 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2509) |
| List pattern in a `switch` expression or a `switch` statement | 11 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2509) |
| `required` members (property and field) with an object initializer | 11 | Supported |
| Constant string pattern on a `ReadOnlySpan<char>` (`s is "abc"`, `case "abc"`) | 11 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2510) |
| Auto-default struct (a constructor that leaves fields unassigned) | 11 | Supported |
| `operator checked +` and the other checked user-defined operators | 11 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) (#900) |
| `checked(a + b)` and `checked { }` | 1, 11 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#723) |
| UTF-8 string literal (`"abc"u8`) | 11 | Not supported yet: build fails without a diagnostic (#2499) |
| `>>>` and `>>>=` on integer types | 11 | Supported |
| User-defined `operator >>>` and `operator <<(S, S)` with a struct count | 11 | Not supported yet: [GSH0060](../03_bcl_api/diagnostics/GSH0060.md) (#900) |
| Ref field of a ref struct (also `ref readonly`) | 11 | Not supported yet: build fails without a diagnostic (#2500) |
| Ref struct with a ref field held across `Gpu.SyncThreads()` | 11 | Not supported yet: [GSH0039](../03_bcl_api/diagnostics/GSH0039.md) (#921) |
| `scoped` parameter (`scoped Span<int>`, `scoped ref int`) | 11 | Supported |
| `scoped` local (`scoped Span<int> s = ...;`) | 11 | Not supported yet: build fails without a diagnostic (#2501) |
| `file` types | 11 | Supported |
| Generic attribute (`[Marker<int>(3)]`) | 11 | Supported |
| `nint`, `nuint` and `IntPtr` arithmetic | 11 | Supported (their static members such as `nint.MaxValue` are [GSH0065](../03_bcl_api/diagnostics/GSH0065.md)) |
| `nameof` of a parameter in an attribute of its method | 11 | Supported |
| Primary constructor on a struct | 12 | Supported |
| Primary constructor on a class | 12 | Not supported: [GSH0001](../03_bcl_api/diagnostics/GSH0001.md) - a class instance is a managed heap object; device code has no heap |
| Collection expression for an array local (`int[] a = [t, 1];`) | 12 | Supported (kept across a barrier: see the next row) |
| `int[]` from a collection expression, kept across a barrier | 12 | Broken: every thread reads one value on the native CPU path, no diagnostic (#2481) |
| Collection expression for a `Span<int>`, a `ReadOnlySpan<int>` or an argument | 12 | Supported |
| Empty collection expression `[]` for a `Span<int>` or a `ReadOnlySpan<int>` | 12 | Supported |
| Empty collection expression `[]` for an array | 12 | Not supported: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) - a zero-length array cannot be told apart from a null array |
| Spread element (`[..a, 9]`) | 12 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2519) |
| Collection expression for `IEnumerable<int>` | 12 | Not supported: [GSH0071](../03_bcl_api/diagnostics/GSH0071.md) - an array seen as `IEnumerable<int>` is an iterator value that may not be passed, returned or reassigned |
| Collection expression for `List<int>` or `IReadOnlyList<int>` | 12 | Broken: build fails, no diagnostic (#2503) |
| Collection expression for a `[CollectionBuilder]` type | 12 | Supported |
| Collection expression for a struct with an `Add` method | 12 | Broken: build fails, no diagnostic (#1984) |
| `[InlineArray]` struct: indexing, struct elements, as a struct field | 12 | Supported |
| `[InlineArray]` struct converted to `Span<T>` or `ReadOnlySpan<T>` | 12 | Not supported yet: build fails without a diagnostic (#2502) |
| `[InlineArray]` struct indexed from the end (`b[^1]`) or by a range | 12 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2511) |
| Default parameter values on a lambda | 12 | Supported |
| `params` array on a lambda | 12 | Not supported: [GSH0034](../03_bcl_api/diagnostics/GSH0034.md) - a `params` call creates a heap array |
| `using` alias for a builtin, array, struct or nullable type | 12 | Supported |
| `using` alias for a pointer type (`using unsafe P = int*;`) | 12 | Supported |
| `using` alias for a tuple type | 12 | Not supported yet: [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) (#2298) |
| Instance member through the type name in `nameof` (`nameof(S.Items.Length)`) | 12 | Supported |
| `ref readonly` parameter of a device function (called with `ref` and `in`) and of a kernel | 12 | Supported |
| `[Experimental]` on a device function or a struct used in device code | 12 | Broken: generated C# of the CPU dialect fails to compile (#2506) |
| Interceptors (`[InterceptsLocation]`) | 12 | Broken: the CPU paths run the original method (#1727) |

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
