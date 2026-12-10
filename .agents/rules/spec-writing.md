---
trigger: model_decision
description: Read before writing or editing documentation under docs/spec/ - paragraph length, code-first snippets, user-facing vs compiler internals split, flat lookup tables, and the MSDN API page template.
paths: "docs/spec/**"
---

# Specification Writing Guidelines (`docs/spec/`)

Follow these rules whenever you write or edit documentation under `docs/spec/`.

## 1. Short Paragraphs and Plain English

- Keep each paragraph to at most 4 sentences (~80 words).
- Write short, direct sentences that are easy for non-native English readers to parse. Avoid nested clauses and long chains of parentheticals.
- Use a table or bullet list for 3 or more parallel items of the same kind: names, values, conditions, rules of one line each. Use a numbered list for steps that run in order.
- Never turn an explanation into a list. If a bullet needs more than one sentence, or the bullets carry bold labels (`**Scope**:`, `**Status**:`) to tell different kinds of content apart, it is prose cut into pieces: write it as short paragraphs, each opening with its point, and add a code example or a table where it shows the point faster.
- Never write planning or scratch words (such as `Step 1`, `Phase 1`, or `tmp/`) into specification pages.

## 2. Code-First Explanations

- Pair syntax rules, evaluation order, aliasing rules, and error conditions with short C# snippets (10 lines or fewer).
- Mark valid and invalid examples explicitly with `✅` (valid) and `❌` (error / diagnostic ID, warnings included) so readers can scan the contract before reading prose. Use them actively, on every line whose validity is the point of the example.
- `✅` and `❌` are the only emoji allowed anywhere under `docs/spec/` and in agent rules. Never use any other (`✨`, `⚠️`, ...), also not as a "correct" or "caution" mark: write the word instead (`Hazard:`, `Converted:`).

```csharp
// ✅ Constant size in local initializer
int[] buf = new int[4];

// ❌ Reference-type allocation in a GPU kernel (GSH0001)
var list = new List<int>();
```

## 3. Separate User-Facing Spec from Compiler Internals

- Keep `docs/spec/en/01_language/` and `docs/spec/en/03_bcl_api/` focused on what users write and observe.
- Keep compiler implementation details out of `01_language/` and `03_bcl_api/`:
  - Generated identifiers (`__gsharp_*`, mangled C++ names)
  - IIFE lambda lowering and state-machine rewrite mechanics
  - Mirror struct layout plumbing and shadow-array marshaling internals
  - ECMA-335 metadata encoding details
- Document those internals under `docs/spec/en/02_architecture/` instead, and link to `02_architecture/` when deeper context helps.

## 4. AI-Grep Flat Lookup Tables

Keep catalog and matrix pages structured as flat, one-item-per-row Markdown tables so both humans and tools can grep them reliably:

- `docs/spec/en/01_language/07_csharp_feature_support.md`
- `docs/spec/en/03_bcl_api/diagnostics/00_index.md`
- `docs/spec/en/03_bcl_api/linq/StackLinqExtensions.md`
- `docs/spec/en/03_bcl_api/math_bignum/**/kernels/*.md`
- `docs/spec/en/03_bcl_api/math_bignum/**/providers/*.md`

Keep each table cell concise (~30 words max). Run `node scripts/agent/format-markdown-table.js <path>` after editing Markdown tables.

## 5. Individual API Pages (`03_bcl_api/`)

Individual type and member reference pages under `docs/spec/en/03_bcl_api/` follow the MSDN template defined in `.agents/workflows/sync-spec.ja.prompt.md`:

- Start headings at `##` (H2); do not use `#` (H1) on individual API pages.
- Include `## Definition` with `**Namespace:**`, `**Assembly:**`, a concise summary, and the C# type/member signature.
- Under `## Examples`, precede each runnable C# snippet with its minimal assembly requirement note:

```markdown
> [!NOTE]
> Requires assemblies: Kassyi.GSharp.Core
```
