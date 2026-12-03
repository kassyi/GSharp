# Compiler Helper Catalog

Read this before adding code to `src/Compiler/Kassyi.GSharp.Compiler`. The catalog maps an intent to the helper that
already implements it. If a row fits, use the helper; do not write the logic again. Paths are relative to the compiler
project.

Do not read the whole catalog. Either grep the folder `.agents/skills/gsharp-transpiler-guidelines/references/helpers/`
(from the repository root) for a word of your intent (a table row is one line, so a hit is the whole row), or pick the
file from the table below and read only that file.

| File | Look here for | Example intents |
| ----- | ----- | ----- |
| [symbols.md](helpers/symbols.md) | Questions about symbols and G# attributes: kernel or device function, G# attributes, `Gpu` macros and grid barriers, removed and `[Conditional]` calls (`RemovedCalls`), execution space | Is this a kernel? Does a symbol carry a G# attribute? Does C# remove this call? Which `Gpu` macro is this call? |
| [layout.md](helpers/layout.md) | Struct layout: native and host offsets and sizes, struct ABI members, shadow structs and host mirrors, how a value crosses the host-device boundary | Does a struct need a shadow struct? Native offset of a field. Host size and alignment of a type |
| [analysis.md](helpers/analysis.md) | Program analysis: control flow graphs, uniformity and barrier divergence, effects and traps, uninitialized reads, suspension and reach, eligibility of the stack models | Does a device function reach a barrier? What does an expression read and write? May it trap? |
| [roslyn.md](helpers/roslyn.md) | Roslyn-only queries with no G# meaning: node to symbol or type, original-span locations, syntax and operation helpers, collection queries | Symbol of a node. Location for a diagnostic after lowering. Strip outer parentheses |
| [semantics.md](helpers/semantics.md) | Language decisions: integer semantics, numeric conversions, constant at use, null proofs, stack arrays, evaluation order (the `Semantics/` rows other than calls and the managed path) | Does this division need a check? The C# result of an integer operator. Is an array read proven non-null? |
| [calls.md](helpers/calls.md) | Which method a call reaches (`CallTargetClassifier`), operator macros, implicit calls, argument matching, caller-info values, iterators, StackLinq chains, and the decisions of the managed path (routing, file-local names, call forms) | What does this call reach? Match arguments to parameters. Which bodies does the managed path copy? Is this a StackLinq method? |
| [ir.md](helpers/ir.md) | The intermediate representation (IR): building, classifying, the spill plan, sequencing, reconvergence, decisions on IR nodes | Build the IR of a body. Spill an argument across a split. The effects of an IR expression |
| [lowering.md](helpers/lowering.md) | Lowering that stays: annotations, original spans after lowering, `foreach` and `Gpu.ForUnroll` expansion, the structured passes the stack models use | Attach a lowering annotation. Expand a `Gpu.ForUnroll`. The body of a stack model |
| [writing.md](helpers/writing.md) | Writing generated code: `SourceWriter`, C++ names and literals, error sites, string constants, dialect spelling, the IR writers, struct definitions written from syntax | Conditional text. C++ name of a user symbol. C++ literal of a constant. Assign an error site |
| [marshaling.md](helpers/marshaling.md) | Host launchers: parameter transfer, array sharing, launch plans and the emitters of the host wrapper | How a kernel parameter crosses to the device. Which parameters may hold one array |
| [host-names.md](helpers/host-names.md) | The names a generated launcher writes, host runtime type names, and what the generated code may name | The host wrapper member names. Fully qualified runtime type names. Is a generated member visible enough? |
| [modules.md](helpers/modules.md) | Native modules and artifacts: `Aot/`, `NativeApi/`, `[CudaImport]` modules, module names, generic copies, device exports | Name of a module. Split a native module into units. Closed copy of a generic kernel |
| [diagnostics.md](helpers/diagnostics.md) | Defining and reporting a diagnostic from an analyzer, the transpiler or a kernel validation rule; restrictions shared by the analyzer and the transpiler; barrier divergence | Define a diagnostic. Report from an analyzer. Decide a G# restriction. Is a barrier divergent |
| [generator-models.md](helpers/generator-models.md) | Models of the incremental generator pipeline: arrays in models, stable hashes, launch limits | An array field in a pipeline model. A stable hash across processes |

### Legacy files

The files below describe the syntax transpiler and the CPU state machine, which the IR writers and the stack models replace.
Use them only inside that code: new code, IR code in particular, never calls their helpers, and a row is added to them only
for a helper added to that legacy code itself.

| File | Look here for | Example intents |
| ----- | ----- | ----- |
| [legacy-transpiler-rules.md](helpers/legacy-transpiler-rules.md) | Transpiler rules and the syntax forms they handle (called only from `Transpiler/`): a syntax kind or call, `goto` and switch sections, `Gpu.SyncGrid` and `Gpu.SingleThread` bodies, statement and expression forms | Handle a new `SyntaxKind`. Handle a `Gpu.*` macro statement. A `goto` that jumps past a declaration |
| [legacy-transpiler-emitting.md](helpers/legacy-transpiler-emitting.md) | Helpers that take `TranspileContext` or write C++ from syntax: array and null checks, integer emission, constant strings, structs, order of evaluation | Write a null check of an array. Keep the C# order of evaluation. Emit a dynamic shared memory placement |
| [legacy-transpiler-managed.md](helpers/legacy-transpiler-managed.md) | The managed transpiler (`Transpiler/Managed/`): managed names, accessors, the managed version | Qualify a name in a managed copy. Restore a `#pragma` after a generated method |
| [legacy-state-machine.md](helpers/legacy-state-machine.md) | The CPU state machine: branch, loop and `foreach` flattening, hoisted locals and frames, resume locals, state labels | Flatten a `switch` that holds a barrier. Where a hoisted local is kept |

A method called on a receiver (an extension or instance method) is written with a leading dot: `.GetSymbol` means
`model.GetSymbol(node)`, `.AppendIf` means `writer.AppendIf(...)`. Static members are written `Type.Member`.
`scripts/check-helpers.js` checks both forms in every file of `helpers/` and reports a receiver method written as
`Type.Member`; run it after adding or renaming a helper.
Script conventions and the catalog of agent scripts are in [agent-scripts.md](../../../rules/agent-scripts.md).

## 7. Adding a helper

- Add one when the third copy of the same logic appears, or when one definition must stay consistent across analyzers and
  emitters (as `GpuExecutionSpace` and `GpuMacroClassifier` do). Two similar lines in one file are not a reason.
- Where it goes:
  - Roslyn-only queries with no G# meaning: `Extensions/`.
  - Language decisions (pure queries returning a value from a type, symbol, `IOperation`, or analysis result, without
    writing C++ or taking `TranspileContext`): `Semantics/`. Keep every type in the single namespace
    `Kassyi.GSharp.Compiler.Semantics`; subfolders under `Semantics/` (`Numeric/`, `Calls/`, `Managed/`) are for
    organization only.
  - IR writers and context-free C++ spelling helpers (shared formatting functions that write to `SourceWriter` without
    `TranspileContext`): `Backends/`.
  - Used outside the transpiler by analyzers, generator, marshaling, or models (when not a language decision or backend
    writer): at the project root, a named static class when it is one type (`GpuExecutionSpace`), a folder of its own
    when several types belong together (`ErrorSites/`, `Dialects/`: the dialect interface the whole compiler uses sits
    beside its implementation, not under `Transpiler/`).
  - Legacy code (the syntax transpiler under `Transpiler/` and the state machine passes of `Lowering/`): new code does not
    add helpers to it. A fix inside that code may add a helper there (the subfolder of its feature under
    `Transpiler/Helpers/`: `NullChecks/`, `Numeric/`, `Literals/`, `StackArrays/`, `Calls/`, `Locals/`, `ResumeLocals/`, or
    `Transpiler/Helpers/` itself for emission helpers used across features; rule-local emission next to its rule under
    `Transpiler/Rules/`), and its row then goes into the legacy file of that code. Never add a language decision to
    `Transpiler/Helpers/` or `Transpiler/Rules/`. `GlobalUsings.cs` opens
    `Kassyi.GSharp.Compiler.Semantics` once its first type exists; add no new `Kassyi.GSharp.Compiler.*` namespace to it
    beyond that (`scripts/agent/update_usings.js` never promotes one). `CompilerLayerArchitectureTests` counts references by symbol,
    so a global using does not hide a layer violation from it.
  - Generator plumbing: `Helpers/`.
- Then add a row in the same change, to the file under `helpers/` that the table above names for the folder of the helper.
- A new row never goes into a legacy file (`legacy-*.md`) unless the helper itself is added to that legacy code (see above); put it
  in the surviving file of the folder the helper is in. When a helper moves out of a legacy layer, move its row from the legacy file
  to the surviving file in the same change.
