---
title: "6. Semantics Charter"
site: "G# Documentation"
published: "2026-10-28T00:00:00.000Z"
language: "en"
description: "Which definition a G# kernel follows when C#, the GPU and the CPU evaluation paths disagree, and how G# treats undefined behavior."
---

# 6. Semantics Charter

A G# kernel is C# that runs on an NVIDIA GPU. Three sources could define what a kernel means:

- **C#**: the C# language specification and the documented behavior of the .NET APIs the kernel calls.
- **The GPU**: CUDA C++ and PTX, as executed by the hardware.
- **The CPU paths**: the native C++ build and the managed C# path. They exist to evaluate kernels without a GPU.

This page fixes which source wins in every combination. Every compiler rule and every design follows it.

## 6.1 Principles

1. **The GPU is the target.** The G in G# is the GPU. The CPU paths reproduce the GPU result and check it. G# never makes the GPU slower to match the CPU.
2. **What you write is what runs.** Each GPU thread executes the C# it was given. G# does not add work, insert synchronization, or change how many times something runs unless you asked for it.
3. **Extra meaning needs a marker.** Syntax sugar is welcome, but only behind a marker you wrote: an API such as `AsParallel()` or `Gpu.SyncGrid(body)`, an attribute, or a modifier, in the way `async` marks a method for `await`. Once the marker is there, the compiler may implement its promise in the fastest form that keeps the promised result.
4. **Undefined behavior is an error.** When neither C# nor the GPU defines the result, G# reports an error. It does not quietly pick a meaning.

## 6.2 Which definition wins

| C# | GPU | Rule | Examples |
| :--- | :--- | :--- | :--- |
| Defines the result | Same result | No conflict | Ordinary arithmetic |
| Defines the result | Undefined | **Follow C#** on the GPU and the CPU | Shift counts are masked; signed integer overflow wraps; integer division by zero and reading a null array (`Length`, an element, `foreach`) throw; an out-of-range index and `Nullable<T>.Value` on a null throw on the managed path only today (#718); operands are evaluated left to right |
| Defines the result | Defines a different result | **Follow the GPU**, except value contracts that C# fixes exactly, which follow C# | Math function accuracy, fused multiply-add, denormal handling follow the GPU; `Math.Round` rounding to even, comparisons and conversions follow C# (`uint` mixed with `int` is computed as `long`) |
| Does not define it (G#-specific APIs) | Defines the result | **Follow the GPU**; the CPU paths match it, even where the CPU would define something else | Warp shuffles, barriers |
| Does not define it | Undefined | **Error** (§6.3) | A data race on the same memory, reading uninitialized shared memory, a barrier in divergent control flow |

Where the GPU result differs from C# (math accuracy, for example), the documentation of the API states the GPU result. An exact variant, when one exists, is a separate API that you call by name.

## 6.3 Undefined behavior is an error

G# treats a form that neither C# nor the GPU defines like `1 / 0` in C#:

| When it is known | C# `1 / 0` | G# |
| :--- | :--- | :--- |
| At compile time, with certainty | `1 / 0` is a compile error | A compile error. The message shows the explicit form that does what you meant |
| Only at run time | `1 / x` throws | A run-time error, with the source location, on the native CPU build, the managed path and the checked CUDA build |
| In the release CUDA build | (C# always checks) | Not checked, except for the three checks listed below: detecting races or bounds while running is too slow for production |

- The release CUDA build keeps three checks, each one compare and one branch that normal use does not take:
  the divisor of an integer `/` and `%` (and `/=`, `%=`) that may be 0 (§6.4); the minimum value of `Math.Abs` of `int`,
  `long`, `short`, `sbyte` and `nint`; and a check placed in a branch that only an unmatched case reaches, such as the
  trap after the last arm of a switch expression without a discard arm (removing it would leave undefined behavior in
  the output).
- A compile error is reported only when the analysis is certain. A form that the analysis can only suspect compiles and is left to the run-time checks, so correct code is never rejected.
- A result that a CPU path happens to produce for such a form is never treated as correct. A CPU result that differs from the GPU result points to undefined behavior on the GPU first.
- When a GPU thread fails a check through the runtime error channel (`__gsharp_trap` / `__gsharp_trap_site`), it records the `GSharpErrorCode`, the compile-time error site ID, and its 3D thread and block coordinates in the error record of its launch (the first failing thread of the launch wins), and ends there: on sm_70 and later it exits, so the kernel completes and the context stays usable. The launcher of the launch (or, for a `Ptr` launch, the next synchronization point; the post-launch stream synchronization emitted when `<GSharpCheckedBuild>true</GSharpCheckedBuild>` is enabled covers both) translates the record into the matching standard .NET exception (`IndexOutOfRangeException`, `DivideByZeroException`, `OverflowException`, `ArgumentOutOfRangeException`, `ArgumentException`, `InvalidOperationException`, `SwitchExpressionException`, `NullReferenceException`, or `NotSupportedException`) with no `InnerException`, and `Exception.Data` populated with `GSharp.ErrorCode`, `GSharp.ThreadIndex`, `GSharp.BlockIndex`, `GSharp.MemberName`, and `GSharp.SourceLocation`.
- After a thread of a launch failed, the other threads run to their next grid barrier (`Gpu.SyncGrid`, the grid strategy of `AsParallel()` aggregates), their next mbarrier wait, or the end of the kernel. A grid barrier that a block reaches after the failure does not complete: every block leaves it, and no thread runs the code after it. Block barriers (`Gpu.SyncThreads`) and warp collectives are not affected, since they wait only for the threads that have not exited. Results written before the failure stay in the output; results the failing thread would have written are not defined. A block that arrived at a grid barrier just before the failure was signaled can still complete it for the blocks that wait there.
- The native CPU build and the managed path stop the failing thread in the same way: it writes nothing after the failing check, and the other threads run on as above (a block barrier no longer counts the failed thread, a warp collective leaves it out as a lane that has exited, and a cooperative launch ends at its next grid barrier). The launch throws the exception of the first failure. When several threads fail, which one the launch reports is not fixed: on CUDA and the native CPU build it is the thread that records its failure first, which can change from run to run; the managed path steps the threads one after another and reports the first failure in that order (the lowest thread among those that fail before the same barrier). A failure inside a `using` disposes the resource as the failure leaves the `using`, as C# does in a `finally`, and an exception of that `Dispose` replaces the first one; the CUDA build does this for a check written inside the scope of the `using`: in a statement, or in a lambda or local function declared inside it (a switch expression with no matching arm, a failed StackLinq terminal). A local function or lambda declared before the `using` and called inside it, and a check inside a called device function, do not dispose yet. On CUDA, a `Dispose` that fails while the guards unwind does not replace the first failure, and the outer guards are not run. Only kernels without a `using` are generated as before: a kernel with a `using` and a failing check grows in code size (the `Dispose` of each guard is copied into every failing check) and may use more registers. A member called on a struct that lies at an offset its alignment does not divide (a struct field of a `[StructLayout(Pack = n)]` struct) runs on an aligned copy when nothing else can tell the copy from the struct: no argument or field of the struct may reach the struct's memory, the member does not return a pointer or a ref-like value or pass one out through an `out` or `ref` parameter, takes no address (`&`, `fixed`, `Unsafe`, `Gpu.CopyAsync`, `Gpu.ConvertToSharedMemory`, `Gpu.LoadCachedGlobal`, `Gpu.StoreCachedGlobal`, the `Gpu.MBarrier*` operations; for an assignment to a property, the getter counts only in a compound assignment or a `++` / `--`), does not exchange data with other threads through the struct (an atomic, a fence, a barrier, a warp operation, `Volatile` or `Thread.MemoryBarrier`), calls no delegate, no function pointer and no device function of another assembly (whose body is not seen here), and the struct has no volatile field; a call that fails these conditions is made on the struct itself, which faults on CUDA. The bytes the member changed are stored back when it returns, except on a copy that C# makes itself (a member that is not `readonly` called on a readonly variable), whose changes C# discards as well; when a check fails inside it, the native CPU build and the managed path keep the changes it made before the check, as C# does, while the CUDA build does not store them back yet, as with the `Dispose` of a `using` around such a call.
- `Gpu.SyncGrid(GridSyncMode.Fast)` gives up part of that guarantee for speed, and only where it is written (§6.4): the arriving block reads the failure signal after its arrival instead of before it, which saves about 0.3 µs per barrier on the CUDA build (about a quarter of a barrier of a full grid). After a failure, the arrival of a block of the failing launch can then complete the barrier, and the other blocks run the code after it up to their next grid barrier, mbarrier wait or the end of the kernel, where they leave. The failure is detected in the same way, the launch throws the same exception, and no thread is left waiting at the barrier; only the results written in that one extra interval may differ from run to run. The code of that interval may read data that the failing block never wrote, so a loop whose count comes from such data can run for a long time before the block reaches the point where it leaves; use `GridSyncMode.Deterministic` when the code after the barrier depends on that. The default, `GridSyncMode.Deterministic`, keeps the behavior of the previous item, and so do the barriers that `Gpu.SyncGrid(body)` inserts. The mode must be a compile-time constant (GSH0012): the CUDA build calls one barrier or the other and does not choose at run time. The native CPU build and the managed path run a cooperative kernel in grid phases and treat both modes alike.

## 6.4 The cost of following C#

Some C# definitions cost time on the GPU: bounds checks and division-by-zero checks add a test to each access or division.

- By default, G# follows C# and emits the check.
- The compiler removes the check where it can prove the access is in range, as the .NET JIT does for loop indices.
- An integer `/` or `%` (and `/=`, `%=`) whose divisor may be 0 throws `DivideByZeroException` on every path: the
  native CPU build, the managed path and the CUDA build, release included (the failing CUDA thread records the error
  and exits, §6.3). A divisor whose constant or type excludes 0 has no check (`x / 7`). `Math.Abs` of the minimum
  value of `int`, `long`, `short`, `sbyte` and `nint` throws `OverflowException` on every path in the same way, release
  CUDA included.
  `MinValue / -1` and `MinValue % -1`, which C# leaves implementation-defined in an unchecked context, give the GPU
  result, `MinValue` and `0`, on every path: the native CPU build and the CUDA build test for `-1` before dividing,
  and the managed path calls a G# function for a division that may reach that case, in a kernel and in a device
  function alike, where the C# operator would throw `OverflowException`. When the compiler cannot prove that the
  dividend is not `MinValue` or the divisor is not `-1`, that `b == -1` branch adds one comparison before the
  division on the GPU; it sets the `MinValue / -1` result (`MinValue` and `0`) and is not an error check (not a
  fourth check in §6.3). The C# execution (`KernelExecution.CSharp`) runs the user's C# as it is and throws
  it. The managed path throws it too in two forms that keep the C# operator (a type that holds device functions must be
  `partial`, class or struct, GSH0036: the rewritten copy of a function is written into a partial declaration of its
  types):
  - the compound assignment (`/=`, `%=`) of an indexer whose receiver or argument writes, may throw, or reads what
    the right side writes (`g[k++] /= -1`): the getter and the setter would evaluate it twice;
  - the compound assignment of a property of a value type whose receiver is not a variable (a call that returns the
    value type by value, `MakeCell().P /= d`; a call that returns a `ref` is a variable and is rewritten), or of a
    property of a type parameter.
  The other compound assignments are rewritten, also where the right side writes the variable of the target or the
  receiver of the property: the target is found once and read before the right side.
- The null check of an array read is removed where the array cannot be `null`: a stack array, and a parameter of a
  device function that is declared non-nullable (`T[]` in a `#nullable enable` context, or a struct that holds such an
  array) and never assigned. A call of a device function checks an argument that may be `null` once, at the call, for
  such a parameter and throws `NullReferenceException` there; this is the one place where G# throws earlier than C#,
  which throws only when such a `null` is read. The exception message explains this difference and notes that declaring
  the parameter nullable (`T[]?`) keeps the C# behavior. A kernel array parameter, and an array field of a struct
  kernel argument, keep the check where they are read, whatever their annotation, since C# passes a `null` to them as
  it is: read them through
  [`Gpu.NotNull`](../03_bcl_api/gpu_class/NotNull.md) to check once, and a local initialized from the call and never
  assigned afterwards is read without a check.
- Removing the remaining checks for speed is explicit: you write a marker, in the same way `[SkipLocalsInit]` turns off zero-initialization in C#. `Gpu.SyncGrid(GridSyncMode.Fast)` is such a marker for the check that a grid barrier makes before a block arrives (§6.3).
- A marker of G# that turns off or weakens a default (a check, a contract, accuracy) has one form: an overload of the API you already call, with an enum argument whose value says what you give up. The default call keeps the full contract, and the overloads of the same name show you that an escape exists. When the API belongs to .NET (`MathF`), G# adds the overload as a C# 14 static extension member of that type; a marker that applies to a whole declaration, such as a kernel, is an enum argument of its attribute. Markers that C# itself defines work as C# defines them (`[SkipLocalsInit]` does; `checked` and `unchecked` are reported as [GSH0003](../03_bcl_api/diagnostics/GSH0003.md) until #723 is done), and markers that add meaning (§6.1) are not affected. `GridSyncMode.Fast` (§6.3) predates this rule and will be renamed to a value that names the check it gives up.

## 6.5 The CPU paths

- The native CPU build and the managed path must produce the GPU result.
- The CPU paths accept every launch that the GPU accepts and reject what any of the declared target GPUs rejects (the limits that every GPU enforces, and the shared memory per block of the GPUs that `GSharpTargetArchitectures` builds for; [launch limits](../02_architecture/01_aot_transpiler.md)). The run time, the speed or the memory of the machine never defines that contract. The capacity of one device (how many blocks of a cooperative launch it holds at once, how much device memory it has) is not part of that contract: the CPU paths have no such capacity, and a program that must fit a device asks that device. A kernel marked `[GpuKernel(AllowOversizedSharedMemory = true)]` is measured against the oversized limit of each target GPU that has one, and against the normal limit of the others.
- A form whose GPU result the CPU cannot reproduce exactly is not supported on the CPU. G# works around technical obstacles, but not limits that come from the definition of the form itself.
- The CPU paths are also checkers: they report the undefined behavior of §6.3 instead of hiding it.
- Where the GPU leaves a value unspecified within bounds, the CPU paths return one value within them, as they do within the accuracy bounds of the approximate math functions. `Warp.ActiveMask()` is such a value: the GPU returns the calling lane, no lane that has exited, and any of the other lanes on the same path (from Volta on it may return fewer). Inside a loop, the GPU value holds only lanes that are in the same iteration of that loop: G# compares the iteration counters of the lanes that run the call together (`__match_any_sync`), which costs one warp instruction per call, and does not do so outside loops or in a loop without thread-dependent control flow. The same holds when the call is in a device function that the loop calls, directly or through other device functions: the caller passes the lanes of its own iteration as a hidden last argument, and `Warp.ActiveMask()` in the callee narrows to them and to the iterations of the loops of the callee. A call inside a loop costs one more `__match_any_sync` per call that reaches `Warp.ActiveMask()`; any other call passes a constant or the mask the caller got. A local function that reaches `Warp.ActiveMask()` gets the lanes of its caller's iteration in the same way, but a loop written inside a local function or a lambda is not kept apart by iteration, so the call in such a loop reads the lanes of the iterations it can meet in that loop. The CPU paths return the classic value, the lanes that took the same way through the thread-dependent branches since the warp last ran together ([Warp guide](../04_guides/01_warp_programming_guide.md)) and that are in the same pass of every enclosing loop the call can still come back to (a pass is one run from the start of the loop back to it). A lane leaves a loop, and is no longer kept apart from the lanes of other passes, at the first statement it reaches that cannot come back to the start of the loop. That sentence is the rule; the cases below are examples of it:
  - in a goto loop, the statement after the one that holds the backward `goto`;
  - in a loop with `continue`, the statement after the one that holds the `continue`;
  - in either kind of loop, the first statement of a branch (of an `if` or a `switch` section) that a statement of the loop can enter and that cannot come back to the start of the loop. In `while (true) { pass++; if (a) { X(); break; } else if (b) { Y(); break; } else continue; }`, `X()` and `Y()` are such statements, so the lanes that reach `X()` in different passes read one mask there; `pass++` can come back to the start of the loop, so the lanes of different passes stay apart at it;
  - the place that a `break` or a jump out of the loop leads to.

  A statement that can still come back to the start of the loop keeps the lanes of different passes apart.

  The lanes that leave there in different passes wait for each other, and while they are still in the loop, lanes of different passes are never in the same mask. A program whose result depends on which subset it gets is not portable between GPUs either.
- To compute that mask on the CPU paths, every method that reaches `Warp.ActiveMask()` wraps thread-dependent branches, loops (and loop bodies with `continue`), calls to suspending device functions, `switch` statements with nested exits, forward-goto ranges, single-entry goto loops (a goto loop is the set of statements from which a goto back to its label can be reached again; its lanes go through its passes in step, and a lane that leaves it waits at the place it leaves (above) until every lane has left the loop), and second-entry join points inside thread-dependent `switch` statements (`goto case`, `goto default`, or cross-section `goto`) that hold a split point in reconvergence regions, so that lanes taking different paths leave any exited regions and wait at the end of the innermost region enclosing their target; jumps from outside into the middle of a forward-goto range or goto loop, and jumps that form a loop through such a join point in a thread-dependent `switch` with a split point, are rejected with `GSH0120`.

## 6.6 Status

This charter was adopted on 2026-10-28. The compiler is being brought in line with it: some forms in §6.2 and §6.3 are not yet checked or diagnosed, and the checked CUDA build does not exist yet. Until then, [5. Limitations and Diagnostics](05_limitations.md) lists what the compiler reports today.

## See also



### Language Specification

- [1. Language Specification](00_index.md)
- [4. Execution and Concurrency Model](04_execution_model.md)
- [5. Limitations and Diagnostics](05_limitations.md)

### Getting Started

- [2. The Mental Model & Safety Net](../00_getting_started/02_mental_model.md)
