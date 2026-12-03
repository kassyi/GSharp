---
trigger: model_decision
description: Read before filing or triaging an issue, choosing a milestone, or picking what to work on next - milestones M1 to M5 and Future, how to assign one, the order of work.
---

# Issue Priority (GitHub Milestones)

Issue priority is managed with GitHub milestones. Labels (`bug`, `feature`, ...) describe the kind of issue; the milestone describes the order in which issues are handled.
An issue can have only one milestone, so priorities cannot contradict each other.

## 1. Current policy (2026-10-25)

Fixing bugs and cleaning up code take priority over new features. New development that is needed to fix a bug (for example, adding a diagnostic) goes into the same milestone as that bug.
Clean the code and flush out the bugs first, then grow the semantic libraries (such as `GpuGraph`).

## 2. Milestones

The numbers follow severity. `Future` is an open-ended place for new work, so it has no number and is never closed.

| Milestone | What goes in |
| :- | :- |
| `M1 Wrong Results` | Values become wrong without a diagnostic, a crash, an infinite loop, or a failure to launch |
| `M2 Build Failures & Missing Diagnostics` | The generated C++ does not compile, an internal error, or something that should be diagnosed is not |
| `M3 Unconfirmed Suspicions` | Suspicions not yet reproduced. Move to M1 or M2 once reproduced; close if it does not reproduce |
| `M4 Bug-Finding Infrastructure` | Holes that let bugs through, such as tests or analyzers that do not run and snapshots that are not compared; the tools for finding bugs |
| `M5 Cleanup` | Removal, consolidation, replacing deprecated APIs |
| `Future` | Semantic libraries, new features, performance |

## 3. How to assign

Apply the following from the top; the first match decides the milestone.

1. Not yet reproduced -> `M3`
2. Gives a wrong result or a run-time failure with no diagnostic -> `M1`
3. The build fails, or a diagnostic should appear but does not -> `M2`
4. A test or check that does not work, or a tool for finding bugs -> `M4`
5. Cleanup only, with no change in behavior -> `M5`
6. Anything else (new features, performance) -> `Future`

An issue with the symptoms of two milestones takes the heavier one, which is the one higher in this list. Do not judge
it by the symptom that shows first. For example, a bug that fails the build with one compiler and gives a wrong value
with another is `M1`.

Every open issue must have exactly one milestone. Issues without one can be listed with the following command.

```sh
gh issue list --state open --limit 500 --json number,title,milestone --jq '.[] | select(.milestone == null) | "\(.number)\t\(.title)"'
```

## 4. Order of work

The priority order is `M1` -> `M2` -> `M5`. `M1` is the highest and `M5` the lowest. `Future` is an open-ended place for new development; do not start it while issues remain in `M1` to `M5`.
`M3` and `M4` are small per issue, and settling them fixes what `M1` and `M2` contain. They may run in parallel with `M1`, but are never put ahead of it.
The order within a milestone is decided by sorting on the GitHub milestone page.

## 5. What agents do

- When filing an issue (`/issue`), propose a milestone together with the labels and attach it with `gh issue create --milestone "<name>"`. A bug (`bug` label, a `tracking` parent excepted) must carry a `found-by:*` label (`audit`, `matrix`, `differential`, `review`, `operation`; a hook denies `gh issue create` without one) and, in `M1` or `M2`, goes into its tracking table; the hook does not check `gh issue edit`.
- A parent issue of sub-issues gets the `tracking` label and a title ending in `(tracking)`; the bug curve skips it.
- Keep the GitHub Status of the issues you own current: set **In progress** when you start one (design work included), and **Backlog** when you stop it. The `issue-status.yml` workflow sets **In review** when a non-draft pull request names the issue (a closing keyword or a `<type>/issue-<n>-<slug>` branch), moves it back to **In progress** when that pull request becomes a draft or closes with the issue still open, and gives a new issue without a status **Backlog**; it skips pull requests from forks and issues with the `tracking` label, whose stages come as separate pull requests, so set a tracking issue yourself. Set a status with `gh api graphql -f query='mutation{setIssueStatus(input:{issueId:"<issue node id>",statusId:"<status id>"}){issue{number status{name}}}}'`; the status ids come from `gh api graphql -f query='{repository(owner:"kassyi",name:"GSharp"){planningStatuses(first:20){nodes{id name}}}}'`.
- Changing a milestone, and creating or closing a milestone, are public actions, so get the user's approval first.
- When an `M3` issue is investigated and reproduced, propose where to move it (`M1` or `M2`).
- Ask the user before closing a milestone whose issues are all done. When creating a new one, use the next free number (`M6 ...`).
