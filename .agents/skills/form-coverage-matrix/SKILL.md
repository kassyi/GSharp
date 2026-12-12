---
name: form-coverage-matrix
description: Read before adding or fixing any rule that decides something per syntax or operation form in src/Compiler - an analyzer check, a transpiler/lowering rule, a "is this a variable / a write / by reference" predicate, a spill or reconvergence rule, a diagnostic - and before the second fix of the same issue. Build a closed form matrix first, make the default branch fail closed, and share one predicate between the analyzer and the generator.
---

# Form Coverage Matrix

Why this skill exists: in 1,616 `fix:` commits (2026-08-22 .. 2026-12-11), the largest root cause was a rule
that handled some syntax or operation forms and not others (about 260 commits, counting the follow-up fixes
whose underlying cause was the same). 78 issues needed three or more fixes; most of those chains added one
more form per round until a general rule replaced the list. Commit 35b7f5ada says it plainly: "the earlier
list of cases was read as the definition".

## 1. Before writing code: list the universe, not the examples

1. Name the question the rule answers in one sentence ("Does C# evaluate this location once, before the
   later arguments?", "Can this call reach C++ without a mapping?").
2. Pick the closed set the question ranges over and write it down as a table:
   - Expressions: `IOperation` kinds (`OperationKind`), not syntax node types. Syntax has many spellings of one
     operation (`using static` calls are a `SimpleNameSyntax` invocation, #829-era fix 65b2ea926).
   - Members: every `MethodKind` / symbol kind (constructor, accessor, operator, conversion, local function,
     lambda, extension block member, primary constructor, field initializer).
   - Statements a walker must enter: block, if/else (also a non-block else), switch section, labeled
     statement, using / fixed / lock, try/catch/finally, local function body, lambda body, iterator body.
   - Locations: local, parameter (value / ref / in / out), field of a value, field under a ref local, array
     element, span element, inline array, pointer deref, indexer, ref-returning property, `?.` receiver.
     Classify a receiver by the root of its access path, not by its outer shape (the #991 rule that finally
     held, with a 99-cell test matrix).
   - Bodies: a block body and an expression body are two forms (the first
     #2449 follow-ups fixed only the expression-bodied ones); so are local functions, lambdas and extension-block instance members
     (missing from one design's form table; efe9a4376, the generator crashed and every kernel lost its output).
   - Copies: nodes made by lowering (SyncGrid rewrites, iterator inlining) are outside the compilation; resolve
     the original node before asking the semantic model. A closed copy of a generic declaration is a member of a
     derived compilation: ask its semantics through `GetCompilationNode`, and use the original location only to
     report (generator-invariants §2).
   - Callees: a call graph built from `InvocationExpressionSyntax` misses operator-macro targets and
     implicit-`this` receivers. Use the one callee walk (`DirectCallees`, c9ed19e29) instead of a new one;
     82ade2d6f named this root cause in its own body and still patched it locally, and #2273 followed.
3. Fill one row per member of the set: the expected behavior and the test that pins it. A row may say
   "diagnostic GSHxxxx" or "not reachable because ..."; it may not be empty.
4. Commit the table as a comment or a `[Theory]` data source next to the rule, so the next change extends
   the table instead of guessing.

## 2. The default branch fails closed

A classifier over an open set (calls, operators, properties, shell commands, file kinds) ends in a branch for
"anything I did not list". That branch reports a diagnostic or refuses; it never passes the form through.

- Unmapped BCL calls, operators and properties reached C++ as bare names with no diagnostic: #829 (unmapped
  static BCL methods are emitted as their bare name), #512 (GSH0060 lets operators of System types without a
  mapping reach C++), #1731 (GSH0018 misses GPU intrinsic properties), #1721 (GSH0031 sees only invocation
  syntax), #1541 (nameof in GPU code reaches device code). Each was fixed by one closed classifier.
- After closing a list, run the existing E2E suite: closing broke working `Slice` / `CopyTo` once (d70180043).

## 3. One predicate, called from every place that asks the question

- The analyzer and the generator/transpiler must call the same helper. Two copies drifted many times:
  #570 (ProhibitedApiRule rejects BitOperations and Interlocked members that the transpiler maps), #899
  (Math mapped members), GSH0107 decided before the mapping rules (#1537), #461 (the same signature check
  reported by the analyzer and per dialect by the transpiler).
- `tests/**` turns analyzers off, so an analyzer-only fix is invisible to the generator tests (acaa409e7,
  4abb5a28e).
- A diagnostic reported only by the analyzer can be hidden by a `#pragma` or `.editorconfig`, after which the
  generator emits the broken body. "Translatable or not" is decided once, in a predicate the generator also
  calls (`GenericDefinitions.IsLeftOut`, then `AsyncDefinitions.IsLeftOut` in 670aec4e4 for #2573). When
  GSH0040 became analyzer-only, the managed run looped forever (f4eca0c45, then 7ff792b1f).
- Two predicates that answer the same question must say in a comment why they differ, or be merged
  (on the #2665 branch, `ReachesRecursion` and a new cycle check answer differently for imported
  functions).
- Read a trait's definition, not its name: `ReachesBlockBarrier` is also true for a function that reaches only
  a grid sync, and the export record had no trait to tell them apart (#2421 follow-up a41f99a3d).
- Identity is the underlying key, never display text: barrier places de-duplicated by their formatted text
  merged distinct places (#2421 follow-up f6d04c322).
- When narrowing an Error diagnostic, a use the new rule does not recognise must not report (GSH0005 narrowing
  e33309ff0 needed c3a5d5581 the same day, #2339).
- When you introduce a helper, grep every caller of the code it replaces and reroute all of them in the same
  change (SharedMemory storage 4d3e0eebe then 5be9d9d42 for #2000; kernel-only checks never reached device
  functions, #1986).

## 4. The second follow-up fix is a stop sign

Before committing a fix, count the fix pull requests already merged for the same issue, squash merges included:
`gh pr list --state merged --limit 2000 --json number,title,headRefName --jq '.[] | select(.headRefName | test("(^|/)fix/issue-<n>(-|$)")) | "#\(.number) \(.title)"'`.
Do not count merge commits in `git log`: a branch merged into other branches before its pull request shows up
several times (#1307 (CUDA caches ignore the context): three merges, one pull request), and an older squash merge
shows up as none (#397 (stream watchdog makes a destroyed context current)).
Read the listed pull requests and count those that fix one root cause: a feature or tracking issue also
collects review findings that are separate causes, and those do not make a chain. If this one would be the third, stop patching. Write the invariant as a closed rule (section 1), then implement
it once. The commit hook (`scripts/human/check-commit-messages.js`) asks for this: the first fix commit of an
`issue-<n>` branch, when two fix pull requests for the issue are already merged, needs a line
`  - Invariant: <one sentence>` under "- Technical background:". Chains that ended only this way:

| Issue | Fixes | What each round added |
| :- | -: | :- |
| #991 (Suspending call arguments still misordered on CPU) | 10 | one more receiver shape: span local, ref local, field of a variable, field under a ref local, indexer target |
| #1119 (struct constructor reaching a barrier fails without a diagnostic) | 5 | ctors and accessors, then initializers and conversions, then warp intrinsics, then grid barrier |
| #1792 (conditional access `?.`) | 7 | receiver forms, extension rebinding, void bodies one kind at a time |
| #2234 / #2263 / #2408 (goto-loop reconvergence on the CPU paths) | 10+ | one gate per loop shape until the spec rule replaced the list |
| #1272 (field write of an array/span/shared element not recorded for GSH0083) | 4 | one element form per commit |
| #1281 (default expression) | 6 | one position or one compiler (`{}` is only valid as an initializer) per commit |

## 5. Flip-flops mean the question was not answered

If a fix reverses an earlier fix (7c22c6382 made a receiver walk look through casts and `?.`; ed90c98b0
reverted it because those produce a copy), go back to section 1: the table was missing the column that
decides the case (here: "is the result a variable or a value?").

## 6. Forms the issue threads added

Read against the issue discussions (2026-12-12), the long chains kept adding rows from the same few families.
Put these rows in the table before the first fix.

- **Members invoked without call syntax.** A rule about calls, effects or accessors has one row per construct
  that runs user code with no invocation: a getter used as a receiver or reached through implicit `this`,
  compound assignment and `++`, object-initializer and `with` setters, `field`-keyword accessors, `foreach`
  members, `Deconstruct`, `Dispose`, `GetPinnableReference`, user conversions, indexers, method groups and
  delegate `+=`. #1606 (a mutating getter was never counted as a write, as a receiver or through implicit
  `this`; the third fix added initializer and `with` setters), #1726 (three forms bind to a helper the
  transpiler does not see), #1354 (`field`-keyword accessors were emitted as an auto-property).
- **Split points.** "Does this split or suspend" takes its kinds from the split-point classification, never
  from a method name, with one test kernel per kind: `SyncThreads`, `SyncGrid()`, a gap of `SyncGrid(body)`,
  a warp collective, a suspending call, an operator-macro target that reaches a barrier. #668
  (`IsSyncThreadsInvocation` matches `SyncThreads` only), #1119 (warp intrinsics and the grid barrier came in
  later rounds), #788 (arguments spilled only when `IsSuspendingCall` was true).
- **Code moved across a new boundary.** When a pass splits states, turns a call into a suspension point or
  inlines a body, test (a) a local that crosses the boundary per kind (value, `Span`, `stackalloc`,
  `SharedMemory`, compiler temporary), (b) a side-effecting operand evaluated exactly once across a resume,
  (c) the call inside `&&`, `||`, `?:` and `??`, (d) `return`, `break` and `goto` in the moved body.
  #414 (a call hoisted out of `&&` ran unconditionally; `data[cursor++]` ran again on every resume),
  #626 (`return` in an inlined lambda returned from the kernel), #622 (span locals hoisted as null).
- **Consumers of a changed output.** When what a construct emits changes (a C++ array instead of
  `GSharpArray`, a factory call instead of braces, a kept initializer, one file split into stages), list the
  readers of the old output, not only the callers of the old helper: member access, span conversion,
  argument position, jumps over the declaration, hoisting, AOT records, symbol files. #623 (C++ stack arrays
  have no members, so span, `Fill` and `AsSpan` broke), #622 (a kept initializer let a `goto` jump past it),
  #1528 (the AOT record kept only the definition stage).
- **What a widened Error must not report.** Before widening an Error diagnostic, add negative tests for the
  same shape in host-only code, the nearest supported neighbour, and forms another diagnostic already reports.
  #2199 (the walk entered host-only owner methods, then the fix filtered only start methods), #2595 (a check
  rejected struct arrays that `[In]` passes through a copy plan), #2251 (a field store got GSH0003 beside
  GSH0065). This is the mirror of the narrowing rule in §3.
- **Stop rules and cache keys of recursive walks.** A generic-construction or interprocedural walk is tested
  on a fixed hostile set: a struct that holds itself (CS0523), several own-type fields, `G<G<T>>`, a constant
  type argument, more than 64 distinct constructions, 30 chained forwarders, a recursive pair entered from
  both ends; assert the results and a time budget. Cache every node, key the cache on every input that changes
  the result (parameter mask, barrier scope), and never cache a result computed inside an unfinished cycle.
  #1039 and #1150 (stop rules too eager, then too slow: 30 s and 2.6 GB), #1062 (caching only the root was
  exponential), #447 (a summary cached inside a cycle depended on entry order, 6daa44b05).

## 7. Checklist

- [ ] The question is one sentence and the closed set is named (OperationKind / MethodKind / statement kinds / location kinds)
- [ ] Every row of the table has a behavior and a test, or a reason it cannot occur
- [ ] The default branch reports or refuses
- [ ] The analyzer and the generator call the same helper; every old caller is rerouted
- [ ] This is not the third fix for the issue, or the invariant was rewritten first
- [ ] The rows of §6 that apply (implicit invocations, split points, moved code, consumers, must-not-report, walk stop rules) are in the table
- [ ] Each new test fails on a one-line mutant of the fix (see `review-probing` / `property-test-design` §5)

Related: [generator-invariants.md](../../rules/generator-invariants.md) §2 (no silent failures),
[cross-path-parity](../cross-path-parity/SKILL.md), [csharp-cpp-divergence](../csharp-cpp-divergence/SKILL.md).

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #397: [Bug]: Stream completion watchdog can make a destroyed CUDA context current (access violation)
- #414: [Bug]: SyncThreads inside a device function is a silent no-op on the CPU dialect
- #447: [Bug]: GSH0037 rejects a barrier whose condition was reassigned a uniform value
- #461: [Bug]: GSH0065 is reported twice at the same location (analyzer and transpiler both report it)
- #512: [Bug]: GSH0060 lets operators of System types without a mapping reach C++
- #570: [Bug]: ProhibitedApiRule rejects BitOperations and Interlocked members that the transpiler maps
- #622: [Bug]: [SkipLocalsInit] drops new(args) and object initializers
- #623: [Bug]: Arrays that C# zero-fills (stackalloc, new T[N]) are left uninitialized
- #626: [Bug]: Gpu.SyncGrid(body) drops the body on the CPU and syncs inside nested blocks on CUDA
- #668: [Bug]: A ref struct local that crosses a Gpu.SyncGrid gap is not diagnosed
- #788: [Bug]: CPU state-machine lowering evaluates the var argument of a warp shuffle twice and reorders named arguments
- #829: [Bug]: Unmapped static BCL methods are emitted as their bare name and the C++ build fails without a G# diagnostic
- #899: [Bug]: GSH0003 rejects System.Math members that the dialects map
- #991: [Bug]: Suspending call arguments still misordered on CPU
- #1039: [Bug]: GpuKernelAnalyzer and the generator overflow the stack on a cyclic struct (TypeLayoutCalculator recursion)
- #1062: [Bug]: Generic device functions emit no C++ template and crash the CPU state machine when they reach a barrier
- #1119: [Bug]: A struct constructor that calls a device function reaching a barrier fails the native build without a diagnostic
- #1150: [Bug]: The GS0001 spill suppression reaches kernels and functions without the pragma
- #1272: [Bug]: Writing a field of an array, span or shared-memory element is not recorded as a memory write, so GSH0083 is missed
- #1281: [Bug]: default(T) and the default literal in an expression are emitted as {} and do not compile
- #1307: [Bug]: The CUDA module and function caches ignore the context, so a launch after an isolated GpuWorkspace crashes in cuLaunchKernel
- #1354: [Bug]: A property that uses the field keyword in its accessors is emitted as an auto-property, dropping the accessor logic
- #1528: [Bug]: Two structs whose getters or constructors create each other fail the native build (C3646 / C3861, no diagnostic)
- #1537: fix(compiler): report a call of a method without [GpuDeviceFunction] from GPU code (GSH0107)
- #1541: [Bug]: nameof in GPU code is written into the device code and fails the native build with no diagnostic
- #1606: [Bug]: A computed struct property read as a receiver or through the implicit this is not seen by the order of evaluation, so the native CPU build evaluates its getter in the wrong order
- #1721: [Bug]: GSH0031 sees only invocation syntax, so a [GpuKernel] reached through a method group, a function pointer or a pattern-based call runs on the host as plain C#
- #1726: [Bug]: An expression tree lambda, a [CollectionBuilder] collection expression and fixed over an extension GetPinnableReference in GPU code fail the native build without a diagnostic
- #1731: [Bug]: GSH0018 misses GPU intrinsic properties such as ThreadIndex.X read in host code
- #1792: [Bug]: The null-conditional operator ?. in a kernel has no G# diagnostic; the C++ build stops at #error GSH0003 (C1189)
- #1986: [Bug]: An object parameter of a device function is not diagnosed and is written as System_Object in C++
- #2000: [Bug]: out SharedMemory<T> declares the CPU-only wrapper type in the CUDA output
- #2199: [Bug]: A generic struct constructor that constructs its own struct with a deeper type argument overflows the stack of the compiler
- #2234: [Bug]: A goto loop whose last backward goto is inside a block, an if or a loop does not reconverge where CUDA does on the CPU paths
- #2251: [Bug]: A delegate as a device function parameter, an array of delegates or a reassigned delegate local stops the CUDA build (nvcc errors on `auto`) with no G# diagnostic
- #2263: [Bug]: Lanes that come back to a goto loop's label by different backward gotos do not meet there on the CPU paths
- #2273: [Bug]: An operator macro whose target reaches a warp collective, used in a kernel that reaches a barrier, fails the native build (MSVC C2672) without a diagnostic
- #2339: [Bug]: GSH0005 rejects every GpuBigIntExpr local, including ones that are evaluated, compiled to a graph or disposed, as the API documentation writes them
- #2408: [Bug]: The exit branch of an else-if chain before the branch that only jumps back may not reconverge on the CPU paths
- #2421: [Bug]: A block barrier reached by only some threads is released while the rest wait at a grid sync on the managed stack model
- #2449: [Bug]: Warp.ActiveMask() in a loop written inside a local function or lambda returns lanes of other iterations on CUDA
- #2573: [Bug]: The stack-model form of an async device function with [AsyncMethodBuilder] does not compile (CS0161), without a diagnostic
- #2595: [Bug]: A jagged array kernel parameter (int[][]) gets no diagnostic, and the native and CUDA launchers pass the outer array of references as array views
- #2665: [Bug]: Deep recursion in a device function overflows the CUDA thread stack and fails with CudaErrorIllegalAddress and no G# diagnostic or location, while the native CPU path crashes the process
