# Compiler Helper Catalog: Legacy: managed transpiler

Part of the [helper catalog](../helpers.md), which also explains how to read the tables (paths, and a method called on
a receiver written with a leading dot) and where a new helper goes.

> These helpers belong to the syntax transpiler (or the state machine lowering), which the IR writers of #1561 (or
> the stack model of #2105) replace. Use them only inside that code. New code, IR code in particular, must not call
> them: when new code needs one, move the logic to its surviving layer (`Semantics/`, `Backends/`, ...) first and move
> its row to the surviving file. Do not add rows here except for a helper added to this legacy code itself.

Helpers of `Transpiler/Managed/`.

| Intent | Use | Do not write |
| ----- | ----- | ----- |
| The sites and frame offsets that a managed stack form writes for its warp collectives and the calls that reach one; a site or offset the layout does not have is an internal error, never 0 | `ManagedStackWarpLayout.Create`, `.GetSite`, `.GetCallOffset` (`Size`) | calling `.TryGetSite` of the `WarpFrameLayout` in a rewriter and taking 0 when it fails |
| The managed copy of a `Gpu.ForUnroll` / `Gpu.GridStrideLoop` / `Gpu.SingleThread` lambda body: rename the body's locals that shadow a local or parameter in scope at the call (CS0136 once the body is a block of the method) to their C++ function-scope name | `ManagedShadowedLocals.GetNamesInScope`, `ManagedShadowedLocals.Rename` (used by `ManagedExecutionRewriter`) | renaming every local of the body, a counter-based name of its own, matching the locals by identifier text |
| A name of a kernel or device function body that the managed fallback copies into a generated file (which has none of the user's `using` directives): a namespace, type or static member written with its full path from `global::`, an alias as what it names, an extension call as the static call (inside a null-conditional access whose binding it is called on, `q?[i].M()`, `s?.M()`, the access is written on its receiver in a pattern variable: `ManagedConditionalAccess.NeedsReceiverVariable`, `ManagedConditionalAccess.IsStatement`, `ManagedConditionalAccess.GetVoidBodyAccess`, `ManagedConditionalAccess.CreateValue`, `ManagedConditionalAccess.CreateStatement`, `ManagedConditionalAccess.CreateReceiverMarker`; the managed rewriter and the qualifier write it alike through `ManagedConditionalAccessWriter` (`.TryVisitAccess`, `.TryVisitStatement`, `.TryWriteBody`, `.VisitCallable`)), `nameof` as its string | `ManagedNameQualifier.Qualify` (a whole node); from a rewriter `ManagedNameQualifier.QualifyName`, `ManagedNameQualifier.TryRewriteInvocation`, `ManagedNameQualifier.ParenthesizeInterpolation`, `ManagedNameQualifier.GetNamedSymbol`, `ManagedNameQualifier.GetContainerName` | a `using` copied into the generated file, a special case per type name |
| The C# expansion of an operator macro (the resolver's overload with value arguments cast to its parameter types, the context spelled as the rewritten body spells it, inner operator macros and the operands before them in temporaries in the C# order) | `ManagedOperatorMacroExpander.Expand` | |
| A target that the body cannot name (private to another type, internal to another assembly), reached through an `[UnsafeAccessor]` stub | `ManagedAccessorSet` (`.IsAccessible`, `.Spell`, `.WriteTo`) | |
| The C# modifier of a `RefKind` in managed code: on an argument (`ref`, `out`, `in`); on a parameter (also `ref readonly`) the message helper `.FormatRefKind` | `ManagedRefKinds.ArgumentKeyword`, `ManagedRefKinds.ArgumentModifier`, `.FormatRefKind` | a `switch` over `RefKind` in each emitter |
| The version itself (the user's signature and body, rewritten with `ManagedBodyKind.ManagedVersion`) | `ManagedCSharpTranspiler.GenerateManagedVersion` | |
| The attribute that hides a generated managed member (versions, state machines, contexts, frames) from IntelliSense | `ManagedStateMachineEmitter.EditorBrowsableNever` | |
| Restore `#pragma warning disable` and `#nullable` directives after a generated managed method | `ManagedWarningRestore.Create`, `ManagedWarningRestore.Append` | |
| The managed form of the source of a lowered `foreach` over an `ArraySegment<T>` that lowering marked (`LoweringAnnotations.SegmentCheckAnnotationKind`): `<source>.Slice(0)`, which throws `InvalidOperationException` for a default segment as C# does at the loop entry (#1828) | `ManagedSegmentSource.Rewrite` | |
| The managed rewrite of an access that the plan reports (`ManagedRaceAccess`): the call that takes the location by reference and hands it back (`load`, `write_ref`, `update_ref`, `write_out`, `read_variable`, `store`, the atomic and `??=` stagings), numbered in source order, and the table of the sites that the numbers index | `ManagedExecutionRewriter.PlanRaceReport`, `ManagedExecutionRewriter.WrapRaceReport`, `ManagedRaceSiteTable.Write` | |
