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
- **The CPU paths**: the native C++ build and the managed C# path, which exist to evaluate kernels without a GPU.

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
| Defines the result | Undefined | **Follow C#** on the GPU and the CPU | Where C# fails with `StackOverflowException`, G# throws `InsufficientExecutionStackException` (a recursive device function on the CPU paths, as long as the stack used between two recursive calls stays within the margin of the check, at most 64 KiB on the native path; past the margin the process can end, and on the managed path a cycle of struct members only and a function without a managed copy have no check, #733; a lambda that calls itself through a delegate variable has no check; the CUDA release build does not check its thread stack); shift counts are masked; signed integer overflow wraps; integer division by zero and reading a null array (`Length`, an element, `foreach`) throw; an out-of-range index and `Nullable<T>.Value` on a null throw on the managed path only today (#718); operands are evaluated left to right |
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

### Checks Kept in Release CUDA Builds

The release CUDA build keeps three checks. Each adds one compare and one branch that normal use does not take:

| Check | Trigger Condition | Exception |
| :--- | :--- | :--- |
| Integer division and remainder | Divisor of `/`, `%`, `/=`, or `%=` may be `0` (§6.4) | `DivideByZeroException` |
| Minimum-value `Math.Abs` | `Math.Abs` on the minimum value of `int`, `long`, `short`, `sbyte`, or `nint` | `OverflowException` |
| Unmatched branch trap | Branch reached only by an unmatched case, such as a `switch` expression without a discard arm (removing it would leave undefined behavior in the output) | `SwitchExpressionException` |

```csharp
int q = a / b;              // kept in release CUDA if b may be 0
int m = Math.Abs(x);        // kept in release CUDA for int/long/short/sbyte/nint MinValue
int r = tag switch          // kept in release CUDA: unmatched arm traps instead of UB
{
    0 => 10,
    1 => 20,
};
```

`Math.Sign(float)` and `Math.Sign(double)` throw `ArithmeticException` for NaN in C#. They are not one of the three checks: the release CUDA build does not test for NaN and gives a value that G# does not define. The native CPU build, the managed path, and the checked CUDA build throw.

```csharp
int s = Math.Sign(x);       // x is NaN: ArithmeticException, except in the release CUDA build
```

A compile error is reported only when the analysis is certain. A form that the analysis can only suspect compiles and is left to the run-time checks, so correct code is never rejected.

A result that a CPU path happens to produce for such a form is never treated as correct. A CPU result that differs from the GPU result points to undefined behavior on the GPU first.

### What Happens When a Thread Fails

When a GPU thread fails a check, it records the `GSharpErrorCode`, the compile-time error site ID, and its 3D thread and block coordinates in the launch's error record. The first failing thread of the launch wins, and that thread ends there: on `sm_70` and later it exits, so the kernel completes and the context stays usable. When the host could not allocate the error record, the thread executes a hardware trap instead, which surfaces as a `CudaException` and leaves the context unusable.

The launcher translates the error record into the matching standard .NET exception with no `InnerException` (`IndexOutOfRangeException`, `DivideByZeroException`, `OverflowException`, `ArgumentOutOfRangeException`, `ArgumentException`, `InvalidOperationException`, `SwitchExpressionException`, `NullReferenceException`, or `NotSupportedException`). For a `Ptr` launch, translation happens at the next synchronization point; the post-launch stream synchronization emitted when `<GSharpCheckedBuild>true</GSharpCheckedBuild>` is enabled covers both. `Exception.Data` is populated with `GSharp.ErrorCode`, `GSharp.ThreadIndex`, `GSharp.BlockIndex`, `GSharp.MemberName`, and `GSharp.SourceLocation`.

After a thread fails, the remaining threads continue to their next grid barrier (`Gpu.SyncGrid` or the grid strategy of `AsParallel()` aggregates), their next mbarrier wait, or the end of the kernel:

| Synchronization Primitive | Behavior After a Thread Fails |
| :--- | :--- |
| Block barriers (`Gpu.SyncThreads`) and warp collectives | Continue normally; they wait only for threads that have not exited. |
| Grid barriers (`Gpu.SyncGrid`, `AsParallel()` grid strategy) | Do not complete once reached after the failure; every block leaves the barrier and skips all code after it. A block that arrived just before the failure was signaled can still complete that barrier for waiting blocks. |

Results written before the failure stay in the output; results the failing thread would have written are not defined.

The native CPU build and the managed path stop the failing thread in the same way: it writes nothing after the failing check, block barriers stop counting it, warp collectives omit it as an exited lane, and a cooperative launch ends at its next grid barrier. When several threads fail, which thread the launch reports is not fixed. CUDA and the native CPU build report the thread that records its failure first, which can vary from run to run. The managed path steps threads sequentially and reports the first failure in that order: the lowest thread among those that fail before the same barrier.

#### Grid Barrier Modes on Failure

[`Gpu.SyncGrid`](../03_bcl_api/gpu_class/SyncGrid.md) accepts a compile-time constant `GridSyncMode` ([`GSH0012`](../03_bcl_api/diagnostics/GSH0012.md)); the CUDA build emits a direct call to the chosen barrier rather than branching at run time.

| Mode | When Failure Signal Is Read | Behavior After a Failure | Trade-off |
| :--- | :--- | :--- | :--- |
| `GridSyncMode.Deterministic` (default, and `Gpu.SyncGrid(body)`) | Before the block arrives | Blocks arriving after a failure leave the barrier and run no code after it. | Safer when code after the barrier reads data written by other blocks (for example, a loop count). |
| `GridSyncMode.Fast` | After the block arrives | An arriving block can complete the barrier; other blocks run one extra interval up to their next grid barrier, mbarrier wait, or kernel end before leaving. | Saves about 0.3 µs per barrier on CUDA (about a quarter of a full-grid barrier), only where written (§6.4). |

With `GridSyncMode.Fast`, the failure is still detected, the launch throws the same exception, and no thread is left waiting at the barrier; only results written during that one extra interval may differ from run to run.

Because code in that interval may read data a failing block never wrote (such as a loop count that could run for a long time before reaching the exit point), use `GridSyncMode.Deterministic` whenever post-barrier code depends on such data. The native CPU build and the managed path execute cooperative kernels in grid phases and treat both modes alike.

### Resource Cleanup (`using`)

A failure inside a `using` disposes the resource as control leaves the `using`, matching C# `finally` semantics. On the CPU paths, an exception thrown by that `Dispose` replaces the first exception.

On the CUDA build, the resource is disposed only for checks written directly inside the `using` scope. That includes statements, lambdas, and local functions declared inside it, such as an unmatched `switch` expression or a failed `StackLinq` terminal.

Other checks do not dispose the resource on CUDA yet. This covers a check in a local function or lambda declared before the `using` and called inside it, and a check inside a called device function. These compile and fail as usual, but the resource is not disposed.

If `Dispose` fails while guards unwind on CUDA, it does not replace the first failure, and outer guards are not run.

A `using` can make a kernel larger. Kernels without a `using` are generated as before. A kernel with a `using` and a failing check grows in code size, because each guard's `Dispose` is copied into every failing check, and it may use more registers.

## 6.4 The cost of following C#

Some C# definitions cost time on the GPU: bounds checks and division-by-zero checks add a test to each access or division. By default, G# follows C# and emits the check. The compiler removes the check where it can prove the access is in range, as the .NET JIT does for loop indices.

### Integer Division, Remainder, and `Math.Abs`

An integer `/` or `%` (and `/=`, `%=`) whose divisor may be `0` throws `DivideByZeroException` on every path: native CPU, managed, and CUDA (release included, where the failing thread records the error and exits, §6.3). `Math.DivRem(a, b, out remainder)` of `int` and `long` follows the same rules as `/` and `%`, including the `MinValue / -1` result below, and the divisor check stays in release CUDA as it does for `/` and `%`. `Math.DivRem` and `Math.Sign` of `float` and `double` named as a method group (`Func<double, int> f = double.Sign;`) check the same way when the delegate is called; the divisor check of a `DivRem` delegate is always kept, because the divisor is not known where the group is named. A divisor whose constant or type excludes `0` has no check (`x / 7`). `Math.Abs` on the minimum value of `int`, `long`, `short`, `sbyte`, or `nint` throws `OverflowException` on every path in the same way, release CUDA included.

`MinValue / -1` and `MinValue % -1`, which C# leaves implementation-defined in an unchecked context, produce the GPU result (`MinValue` and `0`) on every G# execution path. Each path handles it as described below.

CUDA and the native CPU build test for `-1` before dividing. When the compiler cannot prove that the dividend is not `MinValue` or that the divisor is not `-1`, this `b == -1` branch adds one comparison before the division on the GPU. The branch sets the `MinValue / -1` result (`MinValue` and `0`). It is not an error check, and not a fourth check in §6.3.

The managed path rewrites divisions that may reach that case to call a G# helper, where the C# operator would throw `OverflowException`. It does this in kernels and device functions alike. A type that holds device functions must therefore be `partial` (`class` or `struct`, [`GSH0036`](../03_bcl_api/diagnostics/GSH0036.md)), because the rewritten copy is emitted into a partial declaration of its enclosing types.

Plain C# (`KernelExecution.CSharp`) runs the user's C# as-is and throws `OverflowException`.

Two compound-assignment forms keep the C# operator, so the managed path still throws `OverflowException` there. The first is a compound assignment (`/=`, `%=`) of an indexer whose receiver or argument writes, may throw, or reads what the right side writes (`g[k++] /= -1`); rewriting it would make the getter and setter evaluate that part twice. The second is a compound assignment of a value-type property whose receiver is not a variable, or of a property of a type parameter. A call that returns the value type by value (`MakeCell().P /= d`) is not a variable; a call that returns a `ref` is a variable and is rewritten.

All other compound assignments are rewritten, including when the right side writes the target variable or property receiver: the target is located once and read before the right side.

```csharp
int a = data[0];             // int.MinValue at run time
int b = data[1];             // -1 at run time
int q = a / b;               // int.MinValue on CUDA, native CPU, and managed; throws in KernelExecution.CSharp
int r = a % b;               // 0 on CUDA, native CPU, and managed; throws in KernelExecution.CSharp

g[k++] /= -1;                // managed-path form 1: indexer argument has a side effect -> keeps the C# operator
MakeCell().P /= d;           // managed-path form 2: by-value struct receiver -> keeps the C# operator
```

With constant operands (`int.MinValue / -1`), C# itself reports CS0220 at compile time, so the case above needs run-time values.

### Array Null Checks

The null check on an array read is removed where the array cannot be `null`. That is a stack array, or a non-nullable device function parameter that is never reassigned: `T[]` in a `#nullable enable` context, or a struct that holds such an array.

For such a device function parameter, a call site whose argument may be `null` checks it once at the call and throws `NullReferenceException` there. This is the one place where G# throws earlier than C#, which throws only when the `null` array is read; the exception message explains this difference and notes that declaring the parameter nullable (`T[]?`) preserves the C# behavior.

A kernel array parameter and an array field of a struct kernel argument keep the check where they are read, regardless of nullability annotations, because C# passes `null` to them as-is. Read them through [`Gpu.NotNull`](../03_bcl_api/gpu_class/NotNull.md) to check once: a local initialized from `Gpu.NotNull` and never reassigned afterwards is read without further checks.

```csharp
#nullable enable
[GpuDeviceFunction]
static float Sum(float[] xs)         // checked once at the call site if argument may be null
{
    return xs[0] + xs[1];            // no per-read null checks inside Sum
}

[GpuKernel]
static void Kernel(float[] input)    // kernel parameter: checked on read regardless of annotation
{
    var safe = Gpu.NotNull(input);   // checked once here; reads on 'safe' skip null checks
    float v = safe[0] + safe[1];
}
```

### Explicit Opt-Out Markers

Removing remaining checks for speed is always explicit: you write a marker, in the same way `[SkipLocalsInit]` turns off zero-initialization in C#. `Gpu.SyncGrid(GridSyncMode.Fast)` is such a marker for the pre-arrival failure check on a grid barrier (§6.3).

Every G# marker that weakens or turns off a default (a check, a stronger contract, or accuracy) follows one form: an overload of the API you already call, taking an enum argument whose value names what you give up. The default call keeps the full contract, and the overloads of the same name make the escape discoverable. For .NET APIs such as `MathF`, G# provides the overload as a C# 14 static extension member on that type. For a whole declaration such as a kernel, the marker is an enum argument on its attribute.

```csharp
// Planned form only: MathAccuracy and SharedMemoryLimit do not exist yet (names show the pattern).
MathF.Exp(x, MathAccuracy.Fast);               // C# 14 static extension overload on a .NET type
Warp.ActiveMask(ActiveMaskScope.AnyIteration); // overload on a G# API (exists)
[GpuKernel(SharedMemoryLimit.Oversized)]       // enum argument on a declaration attribute
```

Markers defined by C# itself keep their C# meaning (`[SkipLocalsInit]` works as in C#; `checked` and `unchecked` are reported as [`GSH0003`](../03_bcl_api/diagnostics/GSH0003.md) until #723 is done), and markers that add meaning (§6.1) are not affected. `GridSyncMode.Fast` (§6.3) predates this rule and will be renamed to a value that names the check it gives up.

## 6.5 The CPU paths

The native CPU build and the managed path must produce the GPU result. They are also checkers: they report the undefined behavior of §6.3 instead of hiding it.

The CPU paths accept every launch that the GPU accepts and reject what any of the declared target GPUs rejects. That means the limits every GPU enforces, plus the shared memory per block of the GPUs targeted by `GSharpTargetArchitectures` ([launch limits](../02_architecture/01_aot_transpiler.md)). A kernel marked `[GpuKernel(AllowOversizedSharedMemory = true)]` is checked against the oversized limit of each target GPU that has one, and against the normal limit of the others.

Machine speed, run time, and host memory never define that contract. Single-device capacity (how many cooperative blocks fit at once, or how much device memory a GPU has) is also outside it. The CPU paths have no such capacity, so a program that must fit a specific device queries that device.

A form whose GPU result the CPU cannot reproduce exactly is not supported on the CPU. G# works around technical obstacles, but not limits that come from the definition of the form itself.

### `Warp.ActiveMask()` Inside Loops

Where the GPU leaves a value unspecified within bounds, the CPU paths return one valid value within those bounds, just as they do for approximate math functions. `Warp.ActiveMask()` is such a value: the GPU returns the calling lane, no lane that has exited, and any subset of the other lanes on the same path (from Volta onward, it may return fewer).

On the GPU, inside a loop, the returned mask holds only lanes in the same iteration of that loop. G# compares the iteration counters of the lanes that execute the call together (`__match_any_sync`), which costs one warp instruction for each enclosing loop whose iteration it tells apart. It omits this outside loops and in loops without thread-dependent control flow. `Warp.ActiveMask(ActiveMaskScope.AnyIteration)` gives up the separation: it is the plain `__activemask()`, which may also hold lanes of other iterations of the loop and costs no `__match_any_sync`. The CPU paths return the value of `Warp.ActiveMask()` for it.

The same holds across calls. When a loop calls a device function that reaches `Warp.ActiveMask()` (directly or through other device functions), the caller passes its iteration's lane mask as a hidden last argument. The callee narrows `Warp.ActiveMask()` to those lanes and to the iterations of its own loops. Each call site inside a loop that reaches `Warp.ActiveMask()` costs one additional `__match_any_sync`; other calls pass a constant or forward the caller's mask.

A local function that reaches `Warp.ActiveMask()` receives its caller's iteration mask in the same way. A loop written inside a local function or lambda is separated by iteration like a loop in a kernel body: each call of the local function or lambda counts the iterations of its own loops. The same holds for the body of `Gpu.SyncGrid`, `Gpu.ForUnroll`, `Gpu.GridStrideLoop` and `Gpu.SingleThread`, and for a `Gpu.SyncGrid` body nested in another. A `Gpu.ForUnroll`, `Gpu.SingleThread` or `Gpu.SyncGrid` body written inside a loop also reads the iteration of that loop, because it runs where the macro is called. The remaining gap is a lambda that is invoked inside a loop of the code that holds it, including a lambda made in such a body. A read in it is narrowed to the iterations of the loops inside the lambda, and to the mask of the function that holds the lambda, but not to the iteration of the caller's loop that invokes it, so it can hold lanes of other iterations of that loop.

The CPU paths return the classic value. That is the set of lanes that took the same path through thread-dependent branches since the warp last ran together ([Warp guide](../04_guides/01_warp_programming_guide.md)), and that are in the same pass of every enclosing loop the call can still return to. A pass is one trip from the start of the loop back to it.

A lane leaves a loop, and is no longer separated from lanes of other passes, at the first statement it reaches that cannot return to the start of the loop. Examples of this boundary:

- In a `goto` loop: the statement after the one holding the backward `goto`.
- In a loop with `continue`: the statement after the one holding the `continue`.
- In either kind of loop: the first statement of a branch (an `if` or `switch` section) reachable from the loop that cannot return to the start of the loop.
- The target of a `break` or any jump out of the loop.

```csharp
while (true)
{
    pass++;               // separated per iteration (can still return to loop start)

    if (a)
    {
        X();              // merged across iterations (cannot return to loop start)
        break;
    }
    else if (b)
    {
        Y();              // merged across iterations (cannot return to loop start)
        break;
    }
    else
    {
        continue;
    }
}
```

Any statement that can still return to the start of the loop keeps lanes of different passes apart. Lanes that leave in different passes wait for each other at the exit point, and while they remain in the loop, lanes of different passes never appear in the same mask. A program whose result depends on which subset of lanes it receives is not portable between GPUs either.

#### Reconvergence Regions on CPU Paths

To compute that mask on the CPU paths, every method that reaches `Warp.ActiveMask()` wraps the following constructs in reconvergence regions so that lanes taking different paths leave any exited regions and wait at the end of the innermost region enclosing their target:

- Thread-dependent branches.
- Loops (and loop bodies containing `continue`).
- Calls to suspending device functions.
- `switch` statements with nested exits.
- Forward-`goto` ranges.
- Single-entry `goto` loops.
- Second-entry join points inside thread-dependent `switch` statements (`goto case`, `goto default`, or cross-section `goto`) that contain a split point.

A single-entry `goto` loop is the set of statements from which a backward `goto` to its label can be reached again. Lanes step through its passes together, and a lane that leaves waits at its exit point until every lane has left the loop.

Two unstructured jump patterns cannot be wrapped safely and are rejected with [`GSH0120`](../03_bcl_api/diagnostics/GSH0120.md). One is a jump from outside into the middle of a forward-`goto` range or a `goto` loop. The other is a jump that forms a loop through a second-entry join point in a thread-dependent `switch` that contains a split point.

## 6.6 Status

This charter was adopted on 2026-10-28. The compiler is being brought in line with it: some forms in §6.2 and §6.3 are not yet checked or diagnosed, and the checked CUDA build does not exist yet. Until then, [5. Limitations and Diagnostics](05_limitations.md) lists what the compiler reports today.

## See also



### Language Specification

- [1. Language Specification](00_index.md)
- [4. Execution and Concurrency Model](04_execution_model.md)
- [5. Limitations and Diagnostics](05_limitations.md)

### Getting Started

- [2. The Mental Model & Safety Net](../00_getting_started/02_mental_model.md)
