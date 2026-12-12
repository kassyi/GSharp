---
name: design-and-review-gates
description: Use when writing or reviewing a design doc, a brief for an implementer, an issue that claims "no diagnostic" or "works on X", or when reviewing a PR that implements a design. Checks that the premises were measured on current main, that the new path is proven to have run, that planned PR splits landed, and that a fix covers the rule and not only the reported case.
---

# Design and review gates

Most GSharp fixes (979 of 1616, about 3 in 5, by the classification) would have been stopped before any code was written,
by a design that enumerated the forms and checked its premises. This skill is the gate for the two
design stages: writing the design and reviewing the result. The implementer stage has its own checklists in
`form-coverage-matrix`, `cross-path-parity` and `csharp-cpp-divergence`.

## When writing a design or a brief

1. **Measure every premise on current main, and write down how.** Briefs stated a 3.5 to 7x speed-up where
   the measurement showed 1.11x; one design analysed a PR series 180 commits behind main that still ran the state
   machine; another design's barrier-release premise was wrong. A premise without a command and its output is a guess.
2. **Re-check the design against main before the implementer starts**, and again before the last PR of a
   series. Rebase a long-lived series, or the design describes code that no longer exists.
3. **Check that an issue's claim is not an artefact of the test setup.** The root `.editorconfig` has a `[tests/**]` section
   with `generated_code = true`, which turns analyzers off. Of five issues that said "no diagnostic" or "works
   on CUDA", four were false for this reason (#2280, #2326, #2321, #2325; also #2010, #2279, #2272). Before
   filing or designing from such a claim, build the repro with analyzers on, outside `tests/**`, and paste the
   diagnostics list. No change has turned them back on yet.
4. **Enumerate the forms in the design, not later.** Use the matrices in `form-coverage-matrix`: block and
   expression bodies, local functions and lambdas, extension-block members, lowering copies, `ref`/`in`/`out`,
   generic closed copies. One design's form table had no extension-block row and every kernel lost its output
   (efe9a4376).
5. **Design the generator backstop with the analyzer.** An Error that only the analyzer reports can be
   suppressed, and then the generator emits the broken body. Name the shared predicate in the design
   (`AsyncDefinitions.IsLeftOut`, 670aec4e4). csc also drops analyzer diagnostics when the build has compile
   errors, so for a form the analyzer rejects the generator emits code that still compiles (a launcher that
   throws keeps callers binding, where leaving it out gives CS0117), and the analyzer's diagnostic is what the
   build shows. Prove it with a real `dotnet build` of a consumer project (#808, e256198d5: the real build showed
   only CS0122 until the generator stopped naming the type; #1119, 4f9a37229).
6. **One owner per fact.** If two walkers would compute the same fact (callees, recursion, barrier reach),
   the design names the one that owns it and the others call it (82ade2d6f, c9ed19e29).
7. **Put OS and toolchain limits in the design**: stack size, `vm.max_map_count`, mmap and mprotect failure,
   gcc tail calls that hide stack growth, nvcc version differences (d7a2ce9d3, fdc14072d, 21016fb6e for kept
   stacks; #2665 for recursion depth).
8. **Take the oracle from the target, not from the old model.** A CPU model written from the old CPU path
   inherits its bugs; take expected values from GPU runs or from C# itself. Where the GPU leaves a value open
   within bounds (`Warp.ActiveMask()`), one recorded GPU result is not an oracle: check the bounds the spec gives.
9. **Track planned splits.** If the design says "PR 2 adds X", record X as an open item with an owner. #2429
   was a dropped split PR, not a design gap. The semantics spec promises bounds for `Warp.ActiveMask()` in
   loops that CUDA does not keep for a loop with a thread-dependent jump (#2336, open): a spec must not claim
   more than main does, or must name the open issue next to the claim.
10. **Say what the fix must not do**, for example narrowing an Error must not leave unrecognised uses silent
    (GSH0005, e33309ff0 then c3a5d5581 the same day, #2339).

## When reviewing an implementation

1. **Prove the new path ran.** Count launches, frames or calls on the new path and fail on 0. A fallback that
   quietly takes the old path makes every test pass. Keep the list of expected fallbacks as a checked-in file
   that the test compares (one survey of the test kernels found 174 real ReachesWarpShuffle fallbacks and 59 real Cooperative ones).
2. **Diff the outputs, not only the pass/fail.** Compare the paths canonically (normalised floats; sorted only where the output is a multiset) so
   that two paths agreeing on UB is visible: in the #2573 work MSVC gave -1 and nvcc gave 0.
3. **Fix the rule, not the reported case.** Ask "which other forms reach this code?" before approving. Read
   the trait's definition, not its name (`ReachesBlockBarrier` is true for a grid sync, a41f99a3d). Identity is
   a key, never display text (f6d04c322, #2421 follow-ups).
4. **Count the chain.** If this is the third fix for the same issue, stop approving patches and ask for the
   invariant to be rewritten (count merged fix pull requests as `form-coverage-matrix` section 4 does).
5. **Check the message against the diff.** Commits claimed a ModAdd fix that changed nothing (93d509216,
   7fece29f6), replaced NTT primes and Barrett constants without saying so (fc967f72d), fixed only a newly
   copied file (466d78717), or added a hard-coded absolute log path
   (e86d78937). A reviewer reads every hunk the message does not explain.
6. **Mutation check with non-zero data.** A test that passes on zero-filled buffers does not show anything;
   fill with a pattern and flip the fix to see it fail.
7. **No snapshot approval by copy.** `.received.*` must never be committed or renamed to `.verified.*`
   without reading the diff (d668a46f3 committed 19 received files).
8. **Read-only conclusions are labelled.** Say "read, not run" when a finding was not executed, and turn it
   into a probe (whether 86c88f7e4 could drop the early-clobber `=&r` from inline PTX was read as a risk; a
   20-line nvcc probe settled it as safe).

9. **Close the issue's open lines in the fix PR.** Copy every "Not checked" or "read, not run" sentence of
   the issue into the PR checklist, and run it or file it before merging. #2421 ("Not checked: what the state
   machine does for this kernel"; a second fix followed), #2550 ("The effect on Linux was read, not run").

## Evidence

Numbers come from 1616 `fix:` commits up to 2026-12-11, classified by reading each message and checking 149
against their diffs. On 2026-12-12 the 528 issues linked to 1045 of those commits were read: the issue text
agreed with the classification for 396, partly for 109 and disagreed for 23. "Would have been stopped at design" means the miss was an unenumerated form, an assumed
semantic, an unmodelled state or an approximate analysis.

## Referenced issues

Titles of the issues and pull requests cited above, as GitHub shows them. A "-era fix" or "family"
reference points at a fix made around that issue, not at its subject.

- #808: [Bug]: Private fields of a converted struct give CS0122 in generated code with no G# diagnostic
- #1119: [Bug]: A struct constructor that calls a device function reaching a barrier fails the native build without a diagnostic
- #2010: [Bug]: A frame view of a stack array declared after a barrier reads storage whose lifetime ended on the native CPU path
- #2272: [Bug]: A device function without a managed stack form, passed as a method group, keeps its caller on the stack model and the generated C# fails with CS0117
- #2279: [Bug]: Warp.ActiveMask() inside a local function called in a branch returns the wrong mask on the CPU paths
- #2280: [Bug]: A using whose scope holds a barrier or Warp.ActiveMask() skips Dispose or reports the wrong mask on the CPU paths without a diagnostic
- #2321: [Bug]: An instance device function of a partial struct that reaches a barrier fails the managed build (CS0120) in every configuration
- #2325: [Feature]: Expand operator macros in local declaration initializers (GSH0003 today)
- #2326: [Bug]: fixed in a loop left by continue before Warp.ActiveMask crashes or stalls on every CPU configuration
- #2336: [Bug]: Warp.ActiveMask() inside a loop with a thread-dependent jump returns lanes of other iterations on CUDA
- #2339: [Bug]: GSH0005 rejects every GpuBigIntExpr local, including ones that are evaluated, compiled to a graph or disposed, as the API documentation writes them
- #2421: [Bug]: A block barrier reached by only some threads is released while the rest wait at a grid sync on the managed stack model
- #2429: [Bug]: Warp.ActiveMask() reached through a device function inside a loop returns lanes of other iterations on CUDA
- #2550: [Bug]: Tests.Cpu breaks its memory budget in some runs: the budget counts uncollected garbage and the breach message reports the peak after the gcdump
- #2573: [Bug]: The stack-model form of an async device function with [AsyncMethodBuilder] does not compile (CS0161), without a diagnostic
- #2665: [Bug]: Deep recursion in a device function overflows the CUDA thread stack and fails with CudaErrorIllegalAddress and no G# diagnostic or location, while the native CPU path crashes the process
