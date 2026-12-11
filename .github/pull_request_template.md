<!--
Delete every comment like this one. Many readers are not native English speakers.
- One sentence, one point, 20 words at most. No nested parentheses.
- Start every bullet with a bold topic: "* **Topic:** Summary."
- Keep the four "##" headings and add none. Logs, costs and side topics go in the <details> blocks.
- The body describes the PR as it is now. Answer reviews in comment threads, not here.
-->

<!-- "Fixes" only when this PR really fixes the issue, otherwise "Relates to". -->
Fixes #<issue_number> (<issue title>)

## Why

<!--
The problem, in one or two sentences. Whenever a build or a result changes, add a minimal snippet and fill the
table. Delete both only for docs, tests and tooling.
-->

```csharp
// Minimal kernel that shows the problem
```

| Backend | Before | After |
| :--- | :--- | :--- |
| **Managed (C#)** | | |
| **Native (CPU)** | | |
| **CUDA** | | |

## What Changes

<!-- What a user or the generated code does differently, one bullet each. -->

## Breaking Changes

<!-- "None." or one bullet per break: what breaks, when it happens, and what callers see. -->

## How It Works

<!--
The decisions a reviewer would question, one bullet each. For a bug fix, include the cause.
A decision the reviewer must still make is a bullet that starts "**Open decision:**".
Write "Not needed: <reason>" when nothing needs explaining.
-->

---

<!-- Delete a block that has nothing to say. Keep Verification. -->

<details>
<summary><strong>Performance & Memory Cost</strong></summary>

<!-- "**Unaffected paths:**" with the evidence, and "**Affected paths:**" with the condition, cost and reason. -->

</details>

<details>
<summary><strong>Not in This PR</strong></summary>

<!-- One bullet per item left out, with its tracking issue number and title. -->

</details>

<details>
<summary><strong>Verification</strong></summary>

<!--
"**Tests run:**" commands with pass / fail counts, and what was not run and why.
"**Snapshots / Mutants:**" what was compared and what failed as intended.
-->

</details>
