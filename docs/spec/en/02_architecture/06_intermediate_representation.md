---
title: "6. Intermediate Representation (IR)"
site: "G# Documentation"
published: "2026-12-02T00:00:00.000Z"
language: "en"
description: "A map of the compiler's intermediate representation: why it exists, the passes in order, the folder and first type to open for each pass, and how it is tested."
---

# 6. Intermediate Representation (IR)

This page is a map of the intermediate representation (IR) under `src/Compiler/Kassyi.GSharp.Compiler/Ir/` and of the writers that read it under `src/Compiler/Kassyi.GSharp.Compiler/Backends/`. It says what each pass does to what, and where to start reading. It does not list the C# forms that are supported: that list changes with every pull request, and the test files in section 6.7 are its source of truth.

*Note: You do not need to understand this to write kernels. The design record, with the plan of pull requests, is GitHub issue 1561.*

## 6.1 Why an IR

The syntax transpiler ([2.1](01_aot_transpiler.md)) reads Roslyn syntax nodes and writes text. Each rule (one per kind of expression or statement) has to remember the same cross-cutting facts: the C# order of evaluation, integer semantics, `ref` / value / `in`, null representation, where to put temporaries. A fix lands in one rule while its siblings keep the bug.

The IR makes those decisions once, on a tree built from Roslyn's `IOperation`, and the writers only spell what was decided. The model is Roslyn itself: the compiler binds the source, lowers the bound tree, and only then does the code generator write IL, deciding nothing. Here `IOperation` is the bound tree, the IR passes are the lowering, and a writer is the code generator.

The IR is a tree, not a list of instructions like IL. Loops and `if` keep their structure; there are no basic blocks and no jumps.

The IR also lives inside one transform. Nodes hold symbols and syntax, so the tree is never part of an incremental pipeline model, never kept in a static field, and never outlives the generator or analyzer callback that built it. Within one transform it is shared: the method's emission plan holds an `IrBodyCache` (6.3), so the front stages run once per method, whichever routes ask for the body.

## 6.2 The pipeline

```mermaid
flowchart TD
    A["IOperation of a method body"]
    subgraph FRONT["Shared by every route: IrBodyFronts.Create, once per method"]
        B["Build: IrBuilder"] --> C["Classify: IrClassifier"] --> D["Scan: IrBodyScan"]
    end
    subgraph ROUTE["Once per route: IrBodyLowering.TryLower"]
        E{"Split policy of the route and eligibility: IrBodyScanResult.Reason"}
        F["Decide: IrDecisions, then IrDecisionInvariants"]
        G["Sequence: IrSequencer, then IrSequenceInvariants"]
        H{"Support check: IrCppSupport"}
        E -- eligible --> F --> G --> H
    end
    A --> B
    D --> E
    E -- "ineligible: IrBodyIneligibility" --> S["Syntax transpiler writes the method"]
    H -- "a node is not spelled" --> S
    H -- "all spelled" --> W["Write: IrCppBodyWriter"]
    C -.-> P["Split planning: IrSpillPlanner, through IrBridge"]
```


Only the first three stages (build, classify, and scan) are dialect-independent: `IrBodyFronts.Create` runs them once per method and shares the result. Everything after the scan runs once per route (CUDA, native with one stack per thread, or native written as declared) because each route has its own split policy, dialect-dependent decisions, sequencing, support check, and writer.

The dotted line shows a separate use of the first two stages by the CPU syntax lowering (6.3, Split planning), not a stage of a writer.

Today the IR writer is opt-in, and the syntax transpiler remains the default for all other and ineligible methods (see issue 1561 for the rollout roadmap and issue 2315 for legacy removal):

| Route | Activation | Scope & Status |
| :--- | :--- | :--- |
| **Native C++** (`GSharpIrCpp=true`) | MSBuild property `GSharpIrCpp=true` | Routes eligible native C++ device functions written as declared (without a state machine) to `IrCppBodyWriter`. |
| **CUDA** (test-only) | Internal test switch (`gsharp-ir-cuda`); no MSBuild property yet | Routes device functions written as declared, including suspending ones (barriers and warp operations emit as ordinary calls), excluding functions that reach dynamic `SharedMemory<T>`. |
| **CPU State Machine** (not targeted) | None | Not targeted by an IR writer; CPU paths migrate to one stack per GPU thread (issue 2105), and the state machine is removed with the syntax transpiler (issue 2315). |

## 6.3 The stages

Each stage names the folder and the type to open first, then says what goes in and out and which check guards it.

### Build

Folder: `Ir/Building/`. Open `IrBuilder.TryBuild` first.

The builder takes the method symbol and the compilation and returns an `IrMethod`. It returns null for a method without a body in source.

The builder makes the decisions that C# itself defines. It decides which argument goes to which parameter and in what order they are evaluated (`IrArgument.EvaluationIndex`). It also fills in default values, adds explicit conversion nodes, makes one statement per declared local, and sets the value category of each expression (6.4). It keeps a constant expression as written (`1 + 2` stays a binary node); whether to fold it is decided later.

A construct the builder has no node for yet becomes an opaque node (`IrOpaqueExpression`, `IrOpaqueStatement`). The node holds the syntax and the reason (`IrOpaqueReason`). Nothing below an opaque node is decided on the IR.

The check is `IrInvariants.Verify`, which covers positions, value categories, arguments, variables and scopes. Only the tests run it; no pass does.

### Classify

Folder: `Ir/Classifying/`. Open `IrClassifier.Classify`.

The classifier takes the built tree and returns the same tree, where every `IrCall` carries an `IrCallClassification`. The classification says whether the call is a split point of the CPU paths: a barrier, a warp operation or a suspending device function (`IrSplitClassifier`). It also says what the call may write (`DeviceFunctionEffects`) and whether it may throw (`DeviceFunctionTraps`). Opaque nodes record whether their syntax holds a split (`IrOpaqueSplit`).

Later passes read the classification from the node and never ask the symbol again. A call that reaches a later pass unclassified is an internal error.

Two helpers answer questions about any expression: `IrEffects` and `IrTraps` say what it reads and writes, and whether it may raise a run-time error (a null check, a bounds check, a division). Sequencing uses them.

### Scan and eligibility

Folder: `Ir/Bodies/`. Open `IrBodyFronts.Create`, then `IrBodyScan.Scan`.

The scan walks the classified tree once and collects dialect-independent facts. `IrBodyScanResult.Reason` turns them into the first `IrBodyIneligibility` value that applies, under the route's `IrSplitPolicy`. A method with a reason takes no IR route. Read the enum for the current list of reasons.

### Decide

Folder: `Ir/Decisions/`. Open `IrDecisions.Decide`, then `IrDecider`.

This pass takes the classified tree and an `IrDecisionContext`, which holds the route's dialect. It returns a tree of the same shape. Each node of a kind listed in `IrDecisionKinds` now holds an `IrDecision` of the matching type, read through a typed property such as `IrCall.Decided`.

The deciders are grouped by topic. Each decision says what to write, not how to spell it.

| Decider | Topic |
| :--- | :--- |
| `IrNumericDecider` | Integer semantics, conversions, constants |
| `IrNullDecider` | Null representation and checks |
| `IrCallDecider` | Call target and argument forms |
| `IrAccessorDecider` | Property and indexer accessors |

The check is `IrDecisionInvariants.Verify`: a node holds the decision of its own kind, and the decision obeys the rules of its fields. Accessor, call and null decisions have their own checks in `Ir/Decisions/Invariants/`.

### Sequence

Folder: `Ir/Sequencing/`. Open `IrSequencer.Sequence`.

This pass keeps the C# order of evaluation in the C++ output. C# evaluates operands left to right; a C++ expression does not promise that, and C++17 evaluates the right side of an assignment first. The pass finds operands whose C# order would be lost and moves them into an `IrSequence` node: temporaries declared and assigned in order, then the value. Operands that do not interfere are left in place, so the output stays as dense as the source.

For example, `a[i++] = f(i);` must run `a`, then `i++`, then `f(i)` (which sees the new `i`), then the store. The target writes `i` and the value reads it. So the pass evaluates the operands that would otherwise run out of order into temporaries, in C# order, and then stores. `a[i] = f(j);` has no interference and is untouched.

The pass reads a decided tree and makes no decision of its own. Whether two operands interfere comes from the effects of the original operands. It uses the rule of the syntax path (`OperandEvaluationOrder.LastSpilledOperand`, reached through `IrSequenceGate`), so the IR holds no second copy of it.

The check is `IrSequenceInvariants.Verify`: each temporary is declared once, in order, with the type of its initializer, and the tree has the shapes a writer reads.

### Lower for a route, and the support check

Folder: `Backends/Cpp/`. Open `IrBodyLowering.TryLower`.

`IrBodyLowering.TryLower` runs the route stages and returns an `IrBodyResult`, which holds an `IrBody` or an ineligibility reason. The stages run in this order:

1. Apply the split policy to the scan.
2. Decide, then verify.
3. Sequence, then verify.
4. Run the support check, `IrCppSupport.Check`.

`IrBodyCache` holds the shared front and one result per route. It is made inside `MethodEmissionPlan.Create`, only when an IR route is requested. So it lives for one transform of one method and is dropped with the plan.

The support check is the table of node shapes the writer can spell (`Backends/Cpp/Support/`). A node it does not answer for makes the method ineligible, with the shape of the first such node as the reason. So a method never reaches the writer with a form the writer cannot spell. This table is what grows when a writer learns a form.

`CppBodyProfile.For` is the one place that looks at the dialect's capability flags. It picks a route and a split policy. The writer reads the profile and never asks which dialect it is on.

### Write

Folder: `Backends/Cpp/`. Open `IrCppBodyWriter.Write`, then `IrCppStatementWriter`.

The writer takes an `IrCppContext` and returns the C++ text of the statements, in the dense form of the syntax transpiler. The context holds the environment, the plan of names (`IrCppNames`), the output tables (`IrEmissionOutputs`), the body and the form of `return`. The writer decides nothing: names are planned before it starts, and it gets no semantic model.

The writer reaches the legacy transpiler only through the `IIrCppEnvironment` interface (type spelling, used structs, counters). The glue is in `Transpiler/IrCppMethodBodies.cs`, and `MethodEmissionPlan.GetIrBodyFor` decides per method whether to take the route.

### Switch

`IrRouteSwitch.RequestedRoutes` reads which routes are requested. A test asks in its own flow of execution (`IrRouteSwitch.Request`). A project asks through parse-option features that `GSharpIrCpp=true` sets in `build/Kassyi.GSharp.Compiler.targets`. The plan is made once and keeps its routes.

### Split planning (CPU syntax lowering only; transitional)

On the CPU paths, a thread that reaches a barrier stops there and resumes later, and the call that splits runs again on every resume. So whatever C# evaluates before that call in the same statement must be computed once, before the split, and kept in a temporary. Split planning decides which operands those are. It is the only IR pass that runs in a default build, and it calls no IR writer.

```csharp
total = shared[i] + Reduce(v);   // Reduce calls Gpu.SyncThreads

// written out, in effect, as:
var t0 = shared[i];
total = t0 + Reduce(v);
```

C# reads `shared[i]` before `Reduce` starts, but another thread may write `shared[i]` while this one waits at the barrier, so the planner evaluates it first. A constant, or a local that no other name reaches, could not change across the split and stays in place (`IrStayInPlace`). The general rule is the one Roslyn's `SpillSequenceSpiller` uses for `await`: in each list of operands, every operand before the last one that holds a split is evaluated first, in C# order.

`AstLoweringPipeline` adds the bridge, `IrSplitLoweringPass` in `Lowering/IrBridge/`, to both CPU lowerings (the state machine and the stack body). A split point is any call that `BarrierHelper.IsPhaseBarrier` accepts: a block or grid barrier, a warp collective such as `Warp.ShuffleSync` or `Warp.ActiveMask`, a reconvergence point, or a call to a device function that may suspend. For a method with a split point reachable through blocks and `if` statements, the bridge does four things in order:

1. Builds and classifies the IR (`IrBuilder.TryBuild`, `IrClassifier.Classify`).
2. Plans each statement (`IrSpillPlanner` in `Ir/Splitting/`, which reads `IrEffects`).
3. Applies the plan (`IrSpillRewriter`) and checks the result (`IrLoweredInvariants`).
4. Prints the statement back as syntax (`IrLoweredSyntaxPrinter`).

A method without such a split point never builds the IR. Decide and sequence never run here. A statement the planner cannot plan stays with the syntax passes.

The pass is transitional. It exists only because the CPU paths resume after a split: the plan of issue 1561 writes no IR writer for the state machine, and issue 2105 removes the state machine. Issue 2315 deletes `Lowering/` and `Lowering/IrBridge/` once the IR writers handle warp sites and reconvergence. Whether `Ir/Splitting/` stays after that is not decided.

`Ir/Reconverging/` builds reconvergence regions around divergent branches, loops and suspending calls. Only tests read it today. Issue 1561 lists warp sites and reconvergence points in the CPU writers as a later row, and that is where it would be used.

## 6.4 The node model

An `IrMethod` holds the symbol, the parameters, `this` and the body (`IrBlock`).

Statements (`Ir/Statements/`) are few: block, local declaration, expression statement, `if`, `while`, `return`, and the opaque statement. Expressions (`Ir/Expressions/`) cover operators, conversions, calls, element and member references, assignments, creations, and the nodes passes add (`IrSequence`, `IrRuntimeCall`). Read the two folders for the current set.

Every `IrExpression` has a type, an `IrCategory` and an optional constant value. The category is one of `Value`, `Location`, `ReadOnlyLocation` and `Pointer`. It says how the holder uses the expression, as Roslyn keeps the ref kind on the use: an assignment target is a `Location`, and an argument of an `in` parameter is a `ReadOnlyLocation`.

A variable is an `IrVariable` with a kind: local, parameter, `this` or temporary. Identity is the instance: one symbol in one inlined-copy region is one variable. `this` is an `IrVariable` of kind `This` (a reference for a struct) that `IrMethod.This` holds. A pass makes a temporary with `IrVariable.CreateTemporary`; it has no C++ name, and the writer gets one from `IrCppNames`.

Nodes are immutable and compared by reference. A pass is an `IrRewriter` that rebuilds a node through `Update` only when a child changed.

`IrPrinter` writes a tree as text for tests and for looking at what the builder made. It is never compiler output.

### Where a node comes from

Every node has an `IrSource`: the tree, the start and length of the span, the inlined-copy region, and whether the compiler made the node (`Synthesized`). A synthesized node keeps the span of the syntax it was made for, so a diagnostic or an error site always points into the user's source (`IrSource.ToLocation`; the writer registers run-time error sites with it in `IrEmissionOutputs.RegisterErrorSite`). Parentheses and the span that includes them (`IrExpression.SpellingSpan`) are kept for spelling only; the writers add the parentheses precedence needs.

## 6.5 Layers

The IR sits in a one-way layering described in issue 2313, from the writers down:

| Folder | Role |
| :--- | :--- |
| `Backends/` | Writers: read the IR and write text; reach the legacy transpiler only through an interface |
| `Ir/` | The tree and its passes |
| `Analysis/` and `Semantics/` | Program analysis (effects, uniformity), and the language rules shared by the IR and the syntax path (numeric, null checks, calls, order of evaluation). Today they reference each other, so they are one layer for now |
| `Dialects/` | The target dialects (CUDA, standard C++, stack C++) and their capability flags |

A folder may reference the rows below it, not the rows above it. The target model, with more layers below these (layout, infrastructure) and above (generator entry points), is in issue 2313; the table shows only the part the IR touches.

`Transpiler/` (the syntax transpiler) and `Lowering/` (syntax-to-syntax lowering) are the legacy side. They may use the IR; the IR and the writers must not use them. `Lowering/IrBridge/` is where they do.

## 6.6 Naming

Every top-level type under `Ir/` starts with `Ir`, and so do the types under `Backends/` that read the IR. The prefix keeps the IR types apart from the Roslyn types of the same name that sit beside them in the same files (`IrConversion` and Roslyn's `Conversion`). The rule is in the repository file .agents/rules/gsharp-naming-conventions.md.

## 6.7 How it is tested

Tests of the IR are mostly agreements with the syntax route, which is the oracle. They live in `tests/Compiler/Kassyi.GSharp.Tests.Shared/Transpiler/Ir/` (comparers and expected files) and in `tests/Compiler/Kassyi.GSharp.Tests.Cpu/Backends/Cpp/` and `tests/Compiler/Kassyi.GSharp.Tests.Cpu/Transpiler/Ir/` (the tests that run them). The corpus is every GPU method of the test cases and the differential kernels.

| Check | Where to look | What it compares |
| :--- | :--- | :--- |
| Spelling table | `IrCppSpellingComparer`, `IrCppSpelling.NativePlain.expected.yml`, `IrCppSpelling.Cuda.expected.yml` | Each expression the writer supports, spelled from the IR and by the syntax rules of the same dialect; nested by file and method, one line per key with the count of each outcome (`matched`, `mismatched`, `legacyFailed`, `unobservable`); the counts must match the file |
| Route differences | `IrCppRouteComparer`, `IrCppRouteDifferences.NativePlain.expected.yml`, `IrCppRouteDifferences.Cuda.expected.yml` | The C++ of whole methods generated both ways; a difference must fit a kind listed, with a reason, in the file |
| Eligibility table | `IrBodyEligibilityTests`, `IrEligibility.NativePlain.expected.yml`, `IrEligibility.Cuda.expected.yml`, `IrEligibility.Managed.expected.yml` | Which methods take the IR route and why the others do not (`IrBodyIneligibility`); one line per method of the population with its reason and detail, one per method and node the writer cannot spell, one per method with its emission kind (the plain native file only, for every GPU method), and for CUDA one per method that only the plain native route takes |
| Opaque coverage | `IrCoverageTests`, `IrOpaqueCoverage.expected.yml` | The nodes the builder keeps opaque, per method; also builds every method and runs `IrInvariants` |
| Agreement of decisions | `IrNullAgreementComparer`, `IrSequenceAgreementTests`, `IrSpillEquivalence` | Decisions, sequences and split plans against the syntax passes they replace |

Each test rebuilds its table from the current corpus and compares it against the expected file without modifying it. On a mismatch, the test writes a received file to the scratch folder (`IrExpectedFiles.ReceivedPath`) and prints its path; review the diff and copy it over the expected file only when every change is intended.

The expected files of the spelling, eligibility and opaque-coverage tables are written per method. A pull request that adds or changes a method changes the lines of that method only, so pull requests that touch different methods usually merge without a conflict. Two pull requests still conflict when they add methods in the same sorted gap, or when one changes the last line of a method and the other adds the method sorted right after it. Methods of a file with the same name share one entry. The test output holds the totals over the whole corpus, which the files do not.

The eligibility and opaque-coverage files (`IrCorpusCounts`) are flat: one flow mapping per line with the file, the method, the fields of the category and a count, sorted by file and method. The spelling files (`IrNestedCorpusCounts`) are nested: a mapping per file, in it a mapping per method, in it one line per key with its outcomes, such as `"IrBinary/Helper": {matched: 5, unobservable: 2}`. An outcome with no count is not written.

When the writer learns a form, the lines of the methods it affects change. Check that only the lines explained by the change moved.

The layer gate is `CompilerLayerArchitectureTests`. `Ir/`, `Semantics/`, `Dialects/` and `Backends/` must hold no direct reference to a type or extension method declared in `Transpiler/` or `Lowering/`. References that reach them through other folders, such as `Analysis/`, are listed in `CompilerLayerIndirect.expected.yml`. The test compares that list for equality: an added reference and a removed one both fail it until the file is updated the same way as above, so a new indirect reference cannot pass unseen, and a reference that disappears must be taken out of the file.

## See also

- [2. Compiler and Runtime Architecture](00_index.md)
- [2.1 AOT Transpiler Architecture](01_aot_transpiler.md)
- [2.5 Barrier Uniformity Analysis](05_uniformity_analysis.md)
