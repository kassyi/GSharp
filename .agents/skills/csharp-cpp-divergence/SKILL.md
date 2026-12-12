---
name: csharp-cpp-divergence
description: Read before writing or changing code that emits C++ or CUDA for a C# construct, folds constants, maps a BCL member, or reads argument/operand order from Roslyn. A catalog of places where C++/CUDA, MSVC/g++/nvcc or the Roslyn API do not behave as C# or as assumed, each with the bug that showed it, and the oracle-first procedure that catches the next one.
---

# C# to C++/CUDA Divergence Catalog

Why this skill exists: about 150 `fix:` commits came from assuming that C++ (or a toolchain, or a Roslyn API)
behaves like C#, and about 90 more from value-vs-reference and aliasing mistakes. "ASSUMED_SEMANTICS" was the
second most common reason a bug was missed (about 320 commits). Every entry below was cheap to catch with a
10-line `dotnet run` oracle next to the emitted C++.

## 1. Procedure: oracle first

1. Write the smallest C# program that exercises the construct with hostile values (0, -1, MinValue, MaxValue,
   NaN, -0.0, an aliased `ref`, a throwing operand) and run it with `dotnet run`. Its output is the expected value.
2. Run the same program through G# on all three paths (CUDA, native, managed) and compare.
3. Compile the native C++ output with MSVC and g++, and the CUDA output with nvcc (the CUDA prelude refuses a
   compiler without the nvcc version macro). Each compiler has accepted code another rejected.
4. For any constant (NTT primes, roots, Barrett constants, CRT inverses), recompute it with
   `python -I -c` before trusting it (fc967f72d changed all of them without saying so; 93d509216 "fixed" a
   ModAdd wrap that a Python check over 800k inputs shows never happened).

## 2. Evaluation order and sequencing

The rule is generator-invariants §9 (`EvaluationOrder`). About 50 order fixes landed after that rule was
written, each for one more position. Check every new form against this list:

- Call arguments: C++ leaves the order unspecified (#608, argument evaluation order).
- Assignment: C++17 evaluates the right side first; C# evaluates the target first (#2666, native CPU path
  throws the right operand's exception first; #2590-era fixes for a ref-returning property).
- Binary operands, compound assignment, warp shuffle arguments (#788, shuffle argument order).
- The receiver/location is evaluated before the arguments and is a variable, not a copy (#991, suspending
  call arguments still misordered on CPU; 10 fixes).
- An operand with a user-defined implicit conversion that throws (#2777).
- A compound assignment or `++` rewritten into read, call, write binds the receiver, the indices and a
  ref-returning call once. Test `Next().F /= d`, `a[i++] %= d` and `GetRef() /= d` (#718: f7a16849a,
  bf69dcd44 and 8458a74e5 each fixed a receiver bound twice; #991: `a[l] += Shuffle(Bump(a, l))` gives 8 on the
  CPU paths where C# gives 1).
- Two operands that each run a check: C# throws the earlier one's exception.
- Roslyn: `IInvocationOperation.Arguments` is in written order, not parameter order; find an argument's parameter
  by `argument.Parameter.Ordinal`, never by its position in the list. Named arguments
  (#1059 / #1260 / #1263 family: the same ordinal-indexing bug existed in four argument writers,
  f8cd3cbcb, 99decb4bb).
- A long chain of sequenced operators must not nest one lambda per operator (#2729; MSVC C1061 nesting limit).
- Partial-type static initializers run in syntax-tree order; the generated part runs last (fixed three
  times on the #2560 branch, once per field kind).

## 3. Integers and literals

| C# | C++ / CUDA | Bug |
| :- | :- | :- |
| `uint + int` is `long` | `unsigned int` | #671 (mixed sign promotion) |
| `-u` (uint) is `long`; `c ? u : n` takes the target type | stays `unsigned int` | -u and mixed ?: fix |
| Unsuffixed decimal literal above int.MaxValue is `uint`/`long` | signed 64-bit, or 32-bit `L` / `UL` under LLP64 (Windows) | 307e434d3, 5225be280 |
| `3 << 33` is 6 (count masked to 5/6 bits) | undefined | 429e6fcac, #722 (signed arithmetic and shifts follow C++) |
| Signed overflow wraps (unchecked) | undefined, also in `atomicAdd`-style Interlocked | #722, 5e36c3246 |
| `MinValue / -1` throws or wraps by spec | undefined under nvcc | #2082 |
| Narrow `++` / `--` on byte/short wraps | promotes to int | #1079 (narrow step), and c4ebf74af for the bug the first fix introduced |
| `const` is a compile-time constant | an emitted variable is not constant for `case` and can be skipped by `goto` | #2187-era fix |
| `1.0 / -0.0` folds to -Infinity | MSVC rejects constant division by zero (C2124) | #2188-era fix |
| `var x = 0;` | `auto` signedness differs | generator-invariants §6 |
| Out-of-range cast through `static_cast` | undefined | c11e54e3b |
| `nint` / `nuint` are integer types like the others | every per-type table (literals, type names, prelude indexer overloads, division guards, `BitOperations` overloads) needs a pointer-sized row; drive them from one `[Theory]` over all integer types | #983 (narrow types fixed, "`nint` is not covered") |

## 4. Floating point

- `Math.Max` / `Min` propagate NaN and order -0 < +0; `fmax` / `fmin` do not (#726, Math.Max NaN).
- Float `atomicAdd` on global memory flushes subnormals (#868, CPU float atomics).
- `Math.Round` is to-even (semantics-charter §2).

## 5. Declarations, scopes and C++ grammar

- A jump past an initialized declaration is ill-formed C++ ([stmt.dcl]); C# allows it (#415 goto declarations,
  #748-era fixes, 93e68bec6). MSVC accepts it, g++ and nvcc reject it.
- `{}` is valid only as an initializer (#1281, default expression; 6 fixes).
- A local function written as a lambda cannot be used before its definition or call itself (d0f8253c1).
- No templates in local scope (4bb968f88).
- `grid[1, 0]` is the comma operator in C++ (#613, multidimensional element access).
- `??=` used as a value (#1101, Nullable<T> type in the generated C++).
- Type spelling: const placement and one `*` per declarator (2053ae233), every generic lambda (an `auto` parameter) has its own
  closure type (5514b5594), a `Func` alias puts the result first (2600d6245; hidden when the test used `Func<int,int>`).
- Generated identifiers: escape C# keywords, never let a user type named `var` capture a generated local,
  keep escaping injective (`My.Lib` and `My_Lib` produced one artifact, 4dcc40d49), keep the output ASCII.

## 6. Aliasing, ref kinds and copies

- One variable may be passed to two `ref` parameters; `f(ref x, ref x)` must give 11, not 10
  (#1061, one variable passed to two ref parameters gets two device copies on CUDA; 11 fixes with #1841).
- Never emit `__restrict__` for a by-ref parameter: nvcc drops the reload after an aliased write
  (#979 no-restrict, #547-era fix a45ab173f then 694372626 for GCC).
- `in` is read-only for the callee, not for the caller: it must see a `ref` write to the same variable
  (#1981, in alias rule; 218b928ac).
- An output may overlap an input: big-integer `DivRem`, shifts, vector targets (#636 divrem aliasing,
  #864 overlapping vector target, #1829 BigIntRef shift alias). Test `op(x, x -> x)`.
- A span or ref local is a location; copying it before the index runs is wrong (#991 family).
- Packed struct members cannot be bound by reference on CUDA (#877).
- Casts and `?.` produce copies, not variables (ed90c98b0 reverted 7c22c6382).
- Decide "may these two launch arguments share storage" from one table of argument kinds by argument kinds
  (value, `ref`, `in`, `out`, array, `Span`/`ReadOnlySpan`, `Memory`, `ArraySegment`, `ImmutableArray`, a struct
  holding any of these at any depth). Compute containment with one transitive closure and a
  `SymbolEqualityComparer` visited set, decide "written" from the body and not from the parameter type, and
  test a non-aliased control so an over-broad rule fails too. #1841 (out clearing changed three times), #1842
  (the in-by-address rule widened level by level, then found over-broad, 9484dba03), #1858 (read-only decided
  from the parameter type, 1d2a3e2a3; every overlapping pair joined, 00ac24b35).

## 7. Toolchain and API assumptions

- MSVC accepts what g++/nvcc reject and the reverse (`long long{}` d78f8e3a4, an MSVC ambiguity b52270f9f,
  g++ declaration order 6d61f13fa, the 128-bit integer type 79279315f). Compile each output with its compilers before claiming done.
- nvcc 13.4 at -O3 miscompiles `c ? T{} : v` when T has a user constructor member; write `T()` (#2022-era fix).
- nvcc keeps `__align__` of float2/float4 under `#pragma pack` (#962-era fix).
- gcc strict aliasing breaks type punning through pointers (a8ef905d7, #1858).
- Inline PTX: an output written before the inputs are read cannot share their register in the PTX nvcc writes:
  NVVM gives every asm output a fresh virtual register, and ptxas keeps the instruction order. A probe of
  `__gsharp_add_cc` (86c88f7e4 removed its `=&r`) with nvcc 13.4 -O3 showed distinct registers for `%0` and
  `%3`/`%4` at every call. The early-clobber constraint matters for host inline asm (g++, clang), not for PTX.
- Roslyn: `OriginalDefinition` drops containing type arguments (03af3423d); the partial definition symbol is
  the bodiless part (1e890f2fc); a fixed buffer is typed as a pointer (3b31a565c); an implicit conversion sits
  above the operand (90b3421e6).
- Roslyn: bind every call or type name you synthesize into generated C# at the position it is emitted
  (speculative binding, or compile the generated file in the test) and check it binds the same symbol,
  overload and type arguments: optional, `in`, named and caller-info arguments, `out var`, a method group, a
  type parameter that an inner type shadows. #2538 (casts covered only typed arguments, 2f97d5d2b; whole-namespace
  imports changed overload binding, ac6cbe605; the exactness check bound another overload, 4c609d0b8), #2565
  (inside `Inner<T>` the `T` rebinds to the inner parameter, 1facdc1f4).
- `Debug.Assert` is removed from a Release generator; never use it as a guard (4a0d57040 then 04ba1fb28).
- `ConcurrentDictionary.GetOrAdd` may run its factory more than once (b59ebb051, 9838a27a1).
- Error site IDs hashed by character offset differ between CRLF and LF checkouts (346b45c14).

## 8. Checklist

- [ ] A `dotnet run` oracle with hostile values gives the expected output, and all three paths match it
- [ ] The native C++ output compiles with MSVC and g++, the CUDA output with nvcc
- [ ] Every operand position of the new form goes through `EvaluationOrder` (or is one C++17 already sequences)
- [ ] Integer forms were checked against the table in §3, floating forms against §4
- [ ] Compound assignments and `++` bind their receiver once; `nint` / `nuint` rows exist in every per-type table
- [ ] Synthesized C# calls bind to the same symbol and overload at their emitted position
- [ ] Aliased calls `f(ref x, ref x)`, `op(x, x -> x)` and non-adjacent pairs `(0, 2)` of N=3 are tested
- [ ] Constants were recomputed outside the code under test
- [ ] No `Debug.Assert` guards behavior

Related: [semantics-charter.md](../../rules/semantics-charter.md), [generator-invariants.md](../../rules/generator-invariants.md) §6 and §9,
[transpiler-emission.md](../../rules/transpiler-emission.md).

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #415: [Bug]: User labels split the CPU state machine without hoisting locals that cross them
- #547: [Bug]: __restrict__ on CUDA ref/out kernel parameters drops re-loads after a barrier
- #608: [Bug]: Device calls evaluate arguments in an unspecified order
- #613: [Bug]: Multi-dimensional element access is emitted as the C++ comma operator
- #636: [Bug]: Division into a target that aliases the dividend fails to converge
- #671: [Bug]: uint mixed with int, short or sbyte is computed as unsigned instead of long
- #718: [Bug]: Array and span bounds, integer division by zero, Nullable.Value, Math.Clamp and Math.Abs(MinValue) are not checked as in C#
- #722: [Bug]: Signed integer arithmetic and shifts follow C++ instead of C# (overflow wrap, shift count mask, >>>) (unconfirmed)
- #726: [Bug]: Math.Max and Math.Min on float and double return the non-NaN operand (fmax / fmin) where .NET returns NaN
- #748: fix(transpiler): zero-fill stack arrays and keep local initializers
- #788: [Bug]: CPU state-machine lowering evaluates the var argument of a warp shuffle twice and reorders named arguments
- #864: [Bug]: A vector targetResult that overlaps an input gives wrong values
- #868: [Bug]: CPU paths keep subnormals and NaN payloads in float atomic add while PTX flushes them
- #877: [Bug]: References to members of packed structs may be misaligned on CUDA
- #962: [Bug]: A [StructLayout(Pack = n)] struct with a CUDA vector field fails nvcc static_asserts instead of a diagnostic
- #979: [Bug]: Kernel pointer parameters are emitted with __restrict__ although C# allows them to alias
- #983: [Bug]: nint and nuint constants and casts in kernels build wrong or not at all
- #991: [Bug]: Suspending call arguments still misordered on CPU
- #1059: [Bug]: BCL intrinsic calls with reordered named arguments pass them to the wrong parameters
- #1061: [Bug]: One variable passed to two ref parameters gets two device copies on CUDA
- #1079: [Bug]: ++ and -- on sbyte, byte, short, ushort and char give the unwrapped value on CUDA (#995 F22)
- #1101: [Bug]: ??= used as a value has type Nullable<T> in the generated C++ and does not compile
- #1260: [Bug]: Gpu.ForUnroll and Gpu.GridStrideLoop read named arguments by position, so reordered arguments bind to the wrong parameters
- #1263: [Bug]: A named argument in its own position followed by a positional argument drops the positional argument in C++
- #1281: [Bug]: default(T) and the default literal in an expression are emitted as {} and do not compile
- #1829: [Bug]: x = x << s on a GpuBigIntRef reads words the shift already overwrote and gives a wrong value
- #1841: [Bug]: One variable passed to an out and a ref kernel parameter reads 0 through the ref, because the launcher clears the out argument first
- #1842: [Bug]: One variable passed to an in and a ref kernel parameter: the in parameter is a copy and misses the writes through the ref
- #1858: [Bug]: Overlapping launch arguments that need unaligned or host-layout device access still throw NotSupportedException on CUDA
- #1981: [Bug]: An in kernel parameter that views the memory of another argument as another type reads the value from before the launch
- #2022: [Bug]: nvcc -O3 miscompiles cond ? T{} : value for a struct with a Nullable field, so default gives the other arm on CUDA
- #2082: [Bug]: int and long MinValue / -1 with constant operands gives 0 instead of MinValue on CUDA
- #2187: [Bug]: A local const used as a case label stops the native CPU build (C2051)
- #2188: [Bug]: Dividing by a float or double const field that is zero stops the native CPU build (C2124)
- #2538: [Bug]: A device function in an extension block makes the generator throw and drop every kernel
- #2560: [Perf]: The C# emitted per kernel makes one Kassyi.GSharp.Tests.Cpu compile peak at 4.8 GB
- #2565: [Bug]: A CUDA launcher called from a static initializer of its kernel class throws NullReferenceException
- #2590: [Bug]: A ref-returning property or indexer on a struct reaches the C++ build without a G# diagnostic and fails to compile
- #2666: [Bug]: When both operands of a binary operator can throw, the native CPU path throws the right operand's exception first
- #2729: [Bug]: A long chain of sequenced binary operators nests one C++ lambda per operator and exceeds the MSVC nesting limit
- #2777: [Bug]: An operand converted by a user-defined implicit conversion that may throw is not ordered after an earlier checked operand, so the native CPU path throws the conversion's exception first
