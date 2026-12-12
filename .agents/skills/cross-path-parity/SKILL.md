---
name: cross-path-parity
description: Read before changing behavior that G# implements in more than one place - CUDA vs native C++ vs managed C#, state-machine vs stack lowering, analyzer vs generator, IR route vs syntax route, CPU prelude vs CUDA prelude, read vs write, a method and its mirror (ShiftLeft/ShiftRight, int/float), MSBuild targets that share a pattern - and before calling a fix done. Lists the path pairs that drifted and the check that finds the twin.
---

# Cross-Path Parity

Why this skill exists: about 170 of 1,616 `fix:` commits were a guard, conversion or check present on one
path and missing on its counterpart. Another 170 were found only after testing a single path. G# keeps the
same semantics in several implementations, and a fix in one of them is half a fix until its twins are checked.
The count is low: read against the issue text (2026-12-12), 38 of the 134 issues whose text named a twin
("X already does this", "the other path has its own check") had no fix labelled as an asymmetry, because a
diff shows only the side it changed.

## 1. The path inventory

Before editing, find which rows your change touches and open every cell of those rows.

| Concern | Paths that must agree | Drift seen |
| :- | :- | :- |
| Kernel semantics | CUDA output, native C++ output, managed C# state machine | #2082 (int/long MinValue / -1 gives 0 on CUDA; the CPU had the guard), #2100 (native drops arguments of an unsupported intrinsic, managed evaluates them), #1787-era fix (CUDA `using` wrote all declarators before the guards; CPU nested them), #513-era fix (CPU launcher passed structs in host layout) |
| Lowering | state-machine form, stack form (`LowerForStack`) | 825c9d79c (LabeledJumpRewriter missing from the stack form) |
| Diagnostics | analyzer, generator/transpiler, kernel validation | #461 (duplicate reports), #570 / #899 / #1537 (allowed by one, rejected by the other), #1524-era fix (tests disable analyzers) |
| Expression routes | IR route, syntax route | #1606 (receiver getter order) |
| Preludes | CUDA prelude, CPU prelude | ae609d207 (fixed in the CPU prelude only), #726 (Math.Max NaN in one mapping) |
| Mirror methods | ShiftLeft / ShiftRight, Add / Sub, int / float twins, Read / Write | 2200244a2 (negative count rejected in ShiftRight only, #752), 53de7dd67 (#633), d0544503d (#638) |
| Copies of one helper | every copy of a symbol check or layout calculator | StructLayout Pack fixed in three copies (c8c00cfb0, f28cb8b57, d732df66c); StackLinq namespace anchored in one copy only (d3aae7a1e); a copied FirstStatementOf (88b8d3fae) |
| Layout & alignment | CPU alignment check, CUDA alignment check | #1858 (overlapping launch arguments that need unaligned or host-layout device access throw on CUDA) |
| MSBuild targets | sibling targets with Inputs/Outputs | #1894 (GenerateYamlDialects lacked the generator DLL in Inputs that its siblings had) |
| Host vs kernel | host-side widening, kernel-side widening | 1fb042dbd |
| Failure stop | how each path stops a thread on a failed check (record and return, abort exception, `exit`) and what state it leaves set | #1714 (the native trap recorded the error and returned; the abort left a thread-static key salt set), #1770 (`exit` skips the guard's destructor, so `Dispose` never runs), #1409 (a new trap stopped inline while the other checks had moved to `exit`), #1608 |
| Launch arguments | every carrier (`T[]`, `T[]?`, `Span`, `Memory`, `ArraySegment`, `ImmutableArray`, a struct field holding an array, `ref`/`in`/`out` scalars, multidimensional arrays, the return value) on every launcher family (`[GpuKernel]` on CUDA, native and managed, module launchers for `[CudaImport]` and YAML bindings, the C# execution scope) | #860 (span-like arguments, a field vs an argument), #1061 (module launchers "have the same aliasing gap"), #704 (a returned struct read back with the host layout while arguments were converted) |
| Passes over one lowering | analyzer split placement vs the lowered code; the boundaries used by the lowerer, the hoister and the goto rewriter | #1004 (liveness places reads before the split that the lowered code evaluates after it), #415 (the lowerer splits at every label, the hoister only at barriers), #788 (an argument emitted before and after the split) |

## 2. Procedure

1. **Grep the twin before you edit.** Search for the function, the diagnostic ID, the emitted token and the
   name of the helper you are changing under `src/`, including `Resources/*.cu` / prelude files and every
   dialect YAML. List the hits in your notes.
2. **Apply the change to every cell or write why a cell is exempt** (one line, in the commit body under
   "Technical background"). An exemption without a reason is a bug report waiting to happen.
3. **Test each path, not one.** A change to kernel semantics needs an assertion on the CUDA run, the native
   CPU run and the managed run (the differential path, `just` recipes in test-execution.md). A change to a
   diagnostic needs one test with analyzers on (outside `tests/**` defaults) and one generator snapshot.
4. **Mirror methods get a shared test table.** One `[Theory]` drives both directions with the same boundary
   inputs (0, -1, count >= width, MinValue).
5. **When CPU and GPU disagree, suspect undefined behavior on the GPU first** (semantics-charter §3), then
   check which path lacks the guard.
6. **When a commit message says a sibling still has the bug, file it.** 4612213bb's body says IsZeroKernel,
   IsOneKernel and CompareToKernel keep the same shuffle-inside-grid-stride bug; check that an issue exists.

7. **When the issue names a correct twin, start from it.** Audit issues often say which code already does
   it right: #1504 (Roslyn `FormatLiteral` in one emitter), #1713 (the `[CudaImport]` planner rejects what the
   other planner accepts), #1673, #1833, #1889. Call or share that code instead of writing a third version,
   and say in the commit that the cause is an asymmetry.
8. **Before merging two copies, turn every difference into a test row.** Diff the copies (or the analyzer's
   and the generator's case lists), write a boundary test that tells them apart, and keep, row by row, the behavior a probe
   shows right. Never keep a whole copy because it is the loosest, and never take the union without a test row. #2460 (the merged span-type helper first kept the loosest
   copy, f257bd8c5), #2121 (a deduplication lost GSH0121 for a generic case the generator did not cover).

## 3. Checklist

- [ ] The rows of the inventory this change touches are named
- [ ] Every cell was changed, or exempted with a reason in the commit body
- [ ] Kernel-semantics changes are asserted on CUDA, native and managed
- [ ] Diagnostic changes are tested with analyzers on and in a generator snapshot
- [ ] Mirror methods share one test table
- [ ] A new check stops the thread the same way on every path and leaves no state set that a later check or another thread reads (Failure stop row)
- [ ] Merged copies kept, per test row, the behavior a boundary test proves right, not the loosest copy
- [ ] Every new helper has all old callers rerouted (grep shows no direct call left)

Related: [form-coverage-matrix](../form-coverage-matrix/SKILL.md), [semantics-charter.md](../../rules/semantics-charter.md),
user-level `review-probing` (Neighbour Grep).

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #415: [Bug]: User labels split the CPU state machine without hoisting locals that cross them
- #461: [Bug]: GSH0065 is reported twice at the same location (analyzer and transpiler both report it)
- #513: [Bug]: Inline array fields are copied in the C# layout: elements read as zero on CUDA, launch failure or garbage when the element has an array field
- #570: [Bug]: ProhibitedApiRule rejects BitOperations and Interlocked members that the transpiler maps
- #633: [Bug]: Where keeps the source length, and empty integer Max returns 0
- #638: [Bug]: GpuBigUInt and GpuBigInt Equals and GetHashCode disagree
- #704: [Bug]: A kernel that returns a struct whose host and device layouts differ is read back with the host layout (unconfirmed)
- #726: [Bug]: Math.Max and Math.Min on float and double return the non-NaN operand (fmax / fmin) where .NET returns NaN
- #752: fix(gpumath): round big-float operations toward zero and check exponents
- #788: [Bug]: CPU state-machine lowering evaluates the var argument of a warp shuffle twice and reorders named arguments
- #860: [Bug]: Array arguments treat null as empty without a marker
- #899: [Bug]: GSH0003 rejects System.Math members that the dialects map
- #1004: [Bug]: GSH0039 / GSH0041 miss spans and stack pointers that the CPU state machine reads again after a split
- #1061: [Bug]: One variable passed to two ref parameters gets two device copies on CUDA
- #1409: [Bug]: Reading an element of a null array in a CUDA kernel fails the launch instead of throwing NullReferenceException
- #1504: [Bug]: NativeApi string literals leave U+2028 and other line separators unescaped, so the generated C# does not compile
- #1524: fix(compiler): do not define StackLinq enumerables as device structs
- #1537: fix(compiler): report a call of a method without [GpuDeviceFunction] from GPU code (GSH0107)
- #1606: [Bug]: A computed struct property read as a receiver or through the implicit this is not seen by the order of evaluation, so the native CPU build evaluates its getter in the wrong order
- #1608: [Bug]: A deep chain of vectorized GpuBigInt expressions overflows the stack in DeviceCounted.Evaluate
- #1673: [Bug]: A type in a namespace named with a keyword (@event) makes the generated managed C# fail to compile
- #1713: [Bug]: A YAML moduleName launcher passes a [StructLayout(LayoutKind.Auto)] struct with the CLR's field order, so the kernel reads its fields at the wrong offsets
- #1714: [Bug]: The native CPU path keeps running a thread after a failed C# check, so writes after the throwing statement stay in the output
- #1770: [Bug]: A failed C# check inside using skips Dispose on CUDA
- #1787: [Bug]: A failing initializer in a using declaration with several variables does not dispose the variables before it
- #1833: [Bug]: Array.Reverse(array, index, length) past the end throws ArgumentOutOfRangeException instead of ArgumentException on the native CPU path
- #1858: [Bug]: Overlapping launch arguments that need unaligned or host-layout device access still throw NotSupportedException on CUDA
- #1889: [Bug]: Job queue: cancelling a running --gpu job can leave its GPU holder running and block the GPU
- #1894: [Bug]: GenerateYamlDialects does not rerun when the generator changes, so stale dialect sources break the build after a branch switch
- #2082: [Bug]: int and long MinValue / -1 with constant operands gives 0 instead of MinValue on CUDA
- #2100: [Bug]: The native CPU path drops the arguments of an intrinsic it does not support, while the managed path evaluates them
- #2121: [Bug]: A goto to the inner label of chained labels fails the CPU build with CS0159
- #2460: [Cleanup]: Weekly review of helpers copied by merged pull requests (tracking)
