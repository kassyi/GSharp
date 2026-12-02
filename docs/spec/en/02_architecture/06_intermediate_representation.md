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

Two things that the IR is not:

- It is a tree, not a list of instructions like IL. Loops and `if` keep their structure; there are no basic blocks and no jumps.
- It lives inside one transform. Nodes hold symbols and syntax, so the tree is never part of an incremental pipeline model, never kept in a static field, and never outlives the generator or analyzer callback that built it. Within one transform it is shared: the method's emission plan holds an `IrBodyCache` (6.3), so the front stages run once per method, whichever routes ask for the body.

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


Only the first three stages, build, classify and scan, are the same for every dialect: `IrBodyFronts.Create` runs them once per method and the result is shared. Everything after the scan runs once per route, because a route (CUDA, native with one stack per thread, native written as declared) has its own profile: the split policy that turns the scan into eligibility, the decisions (which read the route's dialect), the sequence pass, the support check and the writer. The dotted line is a separate use of the first two stages by the CPU syntax lowering (6.3, Split planning), not a stage of a writer.

Today the writer is opt-in. Setting the MSBuild property `GSharpIrCpp=true` routes the eligible device functions of the native C++ path (those written as declared, without a state machine) to the IR writer. The CUDA route is written too, but only tests ask for it yet (no MSBuild property sets `gsharp-ir-cuda`): it takes the device functions written as declared, the suspending ones included because CUDA writes a barrier, a warp operation and a suspending call as ordinary calls, but not a function that reaches a dynamic `SharedMemory<T>`. Every other method, and every method that is not eligible, stays on the syntax transpiler, which is still the default. The plan for the other routes, and for making the writers the default, is the table in issue 1561. The state machine of the CPU paths is not a target: the CPU paths move to one stack per GPU thread (issue 2105), no IR writer is written for the state machine, and the syntax transpiler is deleted once the writers are the default (issue 2315, which also deletes the state machine).

## 6.3 The stages

Each stage lists the folder, the type to open first, what goes in and out, and the check that guards it.

### Build

- Folder: `Ir/Building/`. Open `IrBuilder.TryBuild` first.
- In: the method symbol and the compilation. Out: an `IrMethod`, or null for a method without a body in source.
- It makes the decisions that C# itself defines: which argument goes to which parameter and in what order they are evaluated (`IrArgument.EvaluationIndex`), default values, explicit conversion nodes, one statement per declared local, and the value category of each expression (6.4).
- It keeps a constant expression as written (`1 + 2` stays a binary node); whether to fold it is decided later.
- A construct it has no node for yet becomes an opaque node (`IrOpaqueExpression`, `IrOpaqueStatement`) that holds the syntax and the reason (`IrOpaqueReason`). Nothing below an opaque node is decided on the IR.
- Check: `IrInvariants.Verify` (positions, value categories, arguments, variables, scopes). Only the tests run it; no pass does.

### Classify

- Folder: `Ir/Classifying/`. Open `IrClassifier.Classify`.
- In: the built tree. Out: the same tree where every `IrCall` carries an `IrCallClassification`: whether the call is a split point of the CPU paths (a barrier, a warp operation, a suspending device function; `IrSplitClassifier`) and what it may write (`DeviceFunctionEffects`). Opaque nodes record whether their syntax holds a split (`IrOpaqueSplit`).
- Later passes read the classification from the node and never ask the symbol again. A call that reaches a later pass unclassified is an internal error.
- `IrEffects` and `IrTraps` answer, for any expression, what it reads, writes, and whether it may raise a run-time error (a null check, a bounds check, a division). Sequencing uses them.

### Scan and eligibility

- Folder: `Ir/Bodies/`. Open `IrBodyFronts.Create`, then `IrBodyScan.Scan`.
- The scan walks the classified tree once and collects dialect-independent facts. `IrBodyScanResult.Reason` turns them into the first `IrBodyIneligibility` value that applies, under the route's `IrSplitPolicy`. A method with a reason takes no IR route. Read the enum for the current list of reasons.

### Decide

- Folder: `Ir/Decisions/`. Open `IrDecisions.Decide`, then `IrDecider`.
- In: the classified tree and an `IrDecisionContext` (which holds the route's dialect). Out: the same tree shape, where each node of a kind listed in `IrDecisionKinds` holds an `IrDecision` of the matching type, read through a typed property such as `IrCall.Decided`.
- The deciders are grouped by topic: `IrNumericDecider` (integer semantics, conversions, constants), `IrNullDecider` (null representation and checks), `IrCallDecider` (call target and argument forms), `IrAccessorDecider` (property and indexer accessors). Each decision says what to write, not how to spell it.
- Check: `IrDecisionInvariants.Verify` (a node holds the decision of its own kind, and the decision obeys the rules of its fields). Accessor, call and null decisions have their own checks in `Ir/Decisions/Invariants/`.

### Sequence

- Folder: `Ir/Sequencing/`. Open `IrSequencer.Sequence`.
- C# evaluates operands left to right; a C++ expression does not promise that, and C++17 evaluates the right side of an assignment first. The pass finds operands whose C# order would be lost and moves them into an `IrSequence` node: temporaries declared and assigned in order, then the value. Operands that do not interfere are left in place, so the output stays as dense as the source.
- Example. `a[i++] = f(i);` must run `a`, then `i++`, then `f(i)` (which sees the new `i`), then the store. Because the target writes `i` and the value reads it, the pass evaluates the operands that would otherwise run out of order into temporaries, in C# order, and then stores. `a[i] = f(j);` has no interference and is untouched.
- The pass reads a decided tree and makes no decision of its own. Whether two operands interfere comes from the effects of the original operands, by the rule the syntax path uses (`OperandEvaluationOrder.LastSpilledOperand`, reached through `IrSequenceGate`), so the IR holds no second copy of it.
- Check: `IrSequenceInvariants.Verify` (each temporary is declared once, in order, with the type of its initializer; the shapes a writer reads).

### Lower for a route, and the support check

- Folder: `Backends/Cpp/`. Open `IrBodyLowering.TryLower`.
- It runs the stages above for one route: apply the split policy to the scan, decide, verify, sequence, verify, then `IrCppSupport.Check`. The result is an `IrBodyResult`: either an `IrBody` (front result, profile, decided tree, sequenced tree, decision context) or the reason it is ineligible. `IrBodyCache` keeps the shared front and one result per route. It is created inside `MethodEmissionPlan.Create`, only when an IR route was asked for, and is held by that plan value: the generator makes one plan per method and uses it for all the outputs of that method, so the cache lives for one transform of one method and is dropped with the plan.
- The support check is the table of node shapes the writer can spell (`Backends/Cpp/Support/`). A node it does not answer for makes the method ineligible with the shape of the first such node, so a method never reaches the writer with a form the writer cannot spell. This table is what grows when a writer learns a form.
- `CppBodyProfile.For` is the one place that looks at the dialect's capability flags and picks a route and a split policy. The writer reads the profile and never asks which dialect it is on.

### Write

- Folder: `Backends/Cpp/`. Open `IrCppBodyWriter.Write`, then `IrCppStatementWriter`.
- In: an `IrCppContext` (environment, plan of names `IrCppNames`, output tables `IrEmissionOutputs`, the body, the form of `return`). Out: the C++ text of the statements, in the dense form of the syntax transpiler. The writer decides nothing: names are planned before it starts, and it gets no semantic model.
- The writer reaches the legacy transpiler only through the `IIrCppEnvironment` interface (type spelling, used structs, counters). The glue is in `Transpiler/IrCppMethodBodies.cs`, and `MethodEmissionPlan.GetIrBodyFor` decides per method whether to take the route.

### Switch

- `IrRouteSwitch.RequestedRoutes` reads the request: a test asks in its own flow of execution (`IrRouteSwitch.Request`), a project asks through parse-option features that `GSharpIrCpp=true` sets in `build/Kassyi.GSharp.Compiler.targets`. The plan is made once and keeps its routes.

### Split planning (CPU syntax lowering only; transitional)

- Folder: `Ir/Splitting/`. Open `IrSpillPlanner`. The bridge to the syntax lowering is `IrSplitLoweringPass` in `Lowering/IrBridge/`.
- For each statement that holds a split point, the planner decides which operands C# evaluates before the split and so must be evaluated into temporaries first. The rule is that of Roslyn's `SpillSequenceSpiller`: everything evaluated before the last split in an operand list is spilled, in C# order. `IrSpillRewriter` applies a plan and `IrLoweredInvariants` checks the result.
- It is the one use of the IR that runs in the default build, and it does not go through the writers. `AstLoweringPipeline` adds `IrSplitLoweringPass` to the structured passes of both CPU lowerings (the state machine and the stack body). For a method that has a barrier call reachable through blocks and `if` statements, the pass builds the IR (`IrBuilder.TryBuild`), classifies it (`IrClassifier.Classify`, which includes the split classification and `DeviceFunctionEffects`), plans every statement that holds a split (`IrStayInPlace` reads `IrEffects` to decide which operands may stay in place), applies the plans, and prints the lowered statements back to syntax (`IrLoweredSyntaxPrinter`). A method without such a barrier does not build an IR here. Decide and sequence do not run in this path. Statements it cannot plan stay with the older syntax passes.
- This use is transitional. The planner exists for the CPU paths that must resume after a split (a call that splits runs again on every resume), and the plan of issue 1561 writes no IR writer for the state machine, which stays on the syntax path until issue 2105 removes it. `Lowering/` is the legacy side: issue 2315 keeps its structured passes, the bridge's caller included, until the IR writers handle warp sites and reconvergence, and then deletes them. So treat the planner and `Lowering/IrBridge/` as a part that is used only while the CPU syntax lowering remains. Whether the planner itself stays in `Ir/Splitting/` afterwards is not settled in those issues; nothing outside the bridge reads it.
- `Ir/Reconverging/` (reconvergence regions around divergent branches, loops and suspending calls) is checked by tests only: no writer or lowering reads it yet. Issue 1561 lists warp sites and reconvergence points in the CPU writers as a later row, which is where it would be used.

## 6.4 The node model

- `IrMethod` holds the symbol, the parameters, `this` and the body (`IrBlock`).
- Statements (`Ir/Statements/`) are few: block, local declaration, expression statement, `if`, `while`, `return`, and the opaque statement. Expressions (`Ir/Expressions/`) cover operators, conversions, calls, element and member references, assignments, creations, and the nodes passes add (`IrSequence`, `IrRuntimeCall`). Read the two folders for the current set.
- Every `IrExpression` has a type, an `IrCategory` (`Value`, `Location`, `ReadOnlyLocation`, `Pointer`) and an optional constant value. The category is how the holder uses the expression, as Roslyn keeps the ref kind on the use: an assignment target is a `Location`, an argument of an `in` parameter is a `ReadOnlyLocation`.
- A variable is an `IrVariable` with a kind: local, parameter, `this` or temporary. Identity is the instance: one symbol in one inlined-copy region is one variable. `this` is an `IrVariable` of kind `This` (a reference for a struct) that `IrMethod.This` holds. A temporary is made by a pass with `IrVariable.CreateTemporary` and has no C++ name; the writer gets one from `IrCppNames`.
- Nodes are immutable and compared by reference. A pass is an `IrRewriter` that rebuilds a node through `Update` only when a child changed.
- `IrPrinter` writes a tree as text for tests and for looking at what the builder made. It is never compiler output.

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
| Spelling table | `IrCppSpellingComparer`, `IrCppSpelling.NativePlain.expected.yml`, `IrCppSpelling.Cuda.expected.yml` | Each expression the writer supports, spelled from the IR and by the syntax rules of the same dialect; the counts must match the file |
| Route differences | `IrCppRouteComparer`, `IrCppRouteDifferences.NativePlain.expected.yml`, `IrCppRouteDifferences.Cuda.expected.yml` | The C++ of whole methods generated both ways; a difference must fit a kind listed, with a reason, in the file |
| Eligibility table | `IrBodyEligibilityTests`, `IrEligibility.NativePlain.expected.yml`, `IrEligibility.Cuda.expected.yml` | Which methods take the IR route and why the others do not (`IrBodyIneligibility`); the first node the writer cannot spell, per method |
| Opaque coverage | `IrCoverageTests`, `IrOpaqueCoverage.expected.yml` | The nodes the builder keeps opaque, per method; also builds every method and runs `IrInvariants` |
| Agreement of decisions | `IrNullAgreementComparer`, `IrSequenceAgreementTests`, `IrSpillEquivalence` | Decisions, sequences and split plans against the syntax passes they replace |

Each test builds the table again from the current corpus and compares it with the expected file; any difference fails it. The test never edits the expected file. On a difference it writes what it built to a received file in the scratch folder of the checkout, named after the expected file and the test assembly (`IrExpectedFiles.ReceivedPath`), and prints the path. Compare the received file with the expected one, and only if every change is intended, copy it over the expected file. A pull request that teaches a writer a form therefore changes the expected files, and the diff of those files is the review of what became supported. The files count the whole corpus, so a pull request that only adds test cases also moves their totals; check that only the counts the new cases explain have changed.

The layer gate is `CompilerLayerArchitectureTests`. `Ir/`, `Semantics/`, `Dialects/` and `Backends/` must hold no direct reference to a type or extension method declared in `Transpiler/` or `Lowering/`. References that reach them through other folders, such as `Analysis/`, are listed in `CompilerLayerIndirect.expected.yml`. The test compares that list for equality: an added reference and a removed one both fail it until the file is updated the same way as above, so a new indirect reference cannot pass unseen, and a reference that disappears must be taken out of the file.

## See also

- [2. Compiler and Runtime Architecture](00_index.md)
- [2.1 AOT Transpiler Architecture](01_aot_transpiler.md)
- [2.5 Barrier Uniformity Analysis](05_uniformity_analysis.md)
