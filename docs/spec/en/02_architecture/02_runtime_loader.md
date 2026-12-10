---
title: "2. Runtime Execution and AOT Loader Pipeline (`Kassyi.GSharp.Runtime`)"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document defines the internal architecture of the runtime loader, context management, and the native hardware execution pipeline for AOT-compi..."
---

# 2. Runtime Execution and AOT Loader Pipeline (`Kassyi.GSharp.Runtime`)

This document defines the internal architecture of the runtime loader, context management, and the native hardware execution pipeline for AOT-compiled kernels.

## 2.1 Context and Thread Management (`GpuKernelLoader`)

_(Note: `GpuKernelLoader` is maintained for legacy API surface compatibility, but now functions strictly as a lightweight AOT loader.)_

The runtime engine utilizes a robust scope-based context management lifecycle to ensure safe multi-threaded execution without relying on global state.

Instead of a singleton context tracked via `[ThreadStatic]`, the AOT generated launcher stub automatically emits a local scope instance (`using var _cudaCtxScope = new CudaContextScope();`) at the beginning of each kernel invocation. This `CudaContextScope` pushes the active CUDA context to the calling thread (`cuCtxPushCurrent`) and safely pops it upon disposal (`cuCtxPopCurrent`), natively supporting parallel kernel dispatches from multiple host threads.

The runtime initializes the driver once per process, on the first use or query (`cuInit`, `cuDriverGetVersion`, then the global context on device 0), and keeps the result. Without a driver or a device, or when a driver call fails, it switches to the CPU fallback mode.

A driver that supports a CUDA version older than 13.0 (`cuDriverGetVersion` below 13000) is not a fallback case; see [Prerequisites](../00_getting_started/01_prerequisites.md#1-gpu-execution-default--recommended). With such a driver, the queries do not throw: `IsDriverAvailable` and `IsCpuFallbackMode` are `false`, and `DriverUnavailableReason` holds the message. The message names the CUDA version the driver supports and the required one; for the fallback cases, it names the failed call or the missing library.

GPU use then throws a `NotSupportedException` with that message. This covers `EnsureInitialized`, `GlobalContext` and a `CudaContextScope`, and so every launch, transfer, stream completion and event timer. `ForceCpuFallback` still runs on the CPU and does not touch the driver. The bindings of `cuda_driver_api.yml` therefore bind the versioned symbols of the CUDA 13 `cuda.h` (`cuEventElapsedTime_v2`, `cuMemAllocHost_v2`, ...) without a fallback for older drivers.

## 2.2 AOT Module Loading and Validation

G# eliminates all runtime compilation overhead by requiring all C# kernels to be compiled into native NVIDIA Fatbins during the MSBuild AOT phase. The runtime operates exclusively as a secure, lightweight module loader, with zero dependencies on local toolchains.

### 2.2.1 GPU AOT Kernel Loading (`GpuKernelLoader.LoadAotKernel`)

The `LoadAotKernel` method validates the precompiled AOT binary and loads it directly into the CUDA driver. It checks that the binary matches the expected compilation output and the target hardware, in two steps:

1. Verify the Ed25519 digital signature (`AotSignatureValidator`).
2. Verify the compute capability (`FatbinParser`), before invoking the CUDA driver.

The signature guards against tampering and unauthorized binary injection. Every valid AOT binary is signed during the build phase with a trailing 64-byte Ed25519 digital signature. The runtime extracts the signature and verifies the payload against pinned trusted public keys (`GpuSecurityPolicy.EmbeddedKeys`).

The compute capability check parses the Fatbin header. It verifies that the Fatbin contains at least one compatible CUBIN or PTX image for the active GPU (`sm_XX`). A CUBIN matches devices with the same major version and an equal or newer minor version. PTX matches any device with an equal or newer compute capability (JIT-compiled by the driver).

The driver may still refuse the module with `CUDA_ERROR_NO_BINARY_FOR_GPU`, for example for an architecture-specific `sm_90a` CUBIN or a desktop CUBIN on Tegra 8.7. The loader then throws `InvalidOperationException` naming the device and listing the Fatbin images.

If the driver is older than the CUDA Toolkit that emitted the PTX (`CUDA_ERROR_UNSUPPORTED_PTX_VERSION`), the loader throws `InvalidOperationException` too. The message names the cause and both fixes: update the driver, or add the GPU's architecture to `GSharpTargetArchitectures`.

### 2.2.2 CPU AOT Kernel Loading (`CpuKernelLoader.LoadAotKernel`)

When a kernel is compiled using the `StandardCppDialect` (Standard C++ fallback), it generates standard dynamic
libraries (`.dll` or `.so`) rather than CUDA Fatbins.
The `CpuKernelLoader` serves as the runtime equivalent for CPU execution. It works in three steps:

1. Read the compiled host library and perform the same 64-byte Ed25519 signature verification, through `AotSignatureValidator.ExtractAndVerify` against `GpuSecurityPolicy.EmbeddedKeys`.
2. Load the library into the host process through the standard OS APIs (`NativeLibrary.Load`), and retrieve the exported kernel symbol with `NativeLibrary.TryGetExport`.
3. Return a strongly-typed managed delegate through `Marshal.GetDelegateForFunctionPointer<TDelegate>`.

The generated C# stub invokes the native CPU code directly through this delegate, with the exact same API signature as the GPU launcher. So the CPU fallback execution is entirely transparent to the caller.

### 2.2.3 Caching and Memory Management

Loaded handles are cached in thread-safe concurrent dictionaries (`ConcurrentDictionary`). Once validated and loaded (either via `cuModuleLoadDataEx` or `NativeLibrary.Load`), the resulting `CUfunction` or `Delegate` handles are kept in `CudaModuleCache` and `CpuKernelLoader`.

The cache keys allocate nothing, to avoid string allocations during high-frequency kernel dispatches. `CudaModuleCache` indexes modules by `(IntPtr Context, AotSignatureValidator.Hash256 Hash)` and functions by `(IntPtr Context, AotSignatureValidator.Hash256 Hash, string KernelName)`. Subsequent calls retrieve the cached handle in $O(1)$ time with zero GC pressure.

The `Hash256` value type holds the first 32 bytes of the Ed25519 signature at the end of the binary. `CudaModuleCache.ReadSignatureHash` reads it without verifying it. The signature is verified by `AotSignatureValidator.ExtractAndVerify` when the module is loaded into a context.

Each context loads its own module. CUDA modules and functions belong to their loading context, so GPU caches are keyed by context. The first launch in a context (the innermost `CudaContextScope`, such as an isolated `GpuWorkspace`, or the global context) loads the module there. Each generated launcher caches its last resolved function and context ID: it reuses them with zero driver calls in the same context and resolves again in another.

`GpuKernelLoader.DestroyContext` evicts the destroyed context's modules. New contexts receive fresh IDs even when the driver reuses the native handle, which prevents stale launches.

Developers can call `GpuKernelLoader.Shutdown()` or `CpuKernelLoader.Shutdown()` to unload all cached modules (`cuModuleUnload` / `NativeLibrary.Free`). This prevents resource leaks when kernels are no longer needed. A kernel launched after `GpuKernelLoader.Shutdown()` loads its module again: the generated launcher keeps its function together with the loader's module generation, which `Shutdown` advances. `Shutdown` must not run while another thread launches a kernel.

## 2.3 Execution and Marshaling (`KernelLauncher`)

Upon successful module loading, the runtime yields a `CUfunction` handle (or a CPU Delegate). The generated source produces two distinct launcher stubs to handle different marshaling requirements:

### 2.3.1 Host Launcher (`LaunchKernelName`)

This stub accepts standard C# managed arrays (e.g., `T[]`, custom structs). It runs these steps:

1. Marshal deep structs through `Marshal_T`.
2. Determine the `gridDim` and `blockDim` parameters based on the workload size.
3. Construct the `IntPtr` argument array and invoke `cuLaunchKernel` (or the CPU delegate).
4. After execution, invoke `Unmarshal_T` to copy results back to the managed arrays, and clean up handles.

Step 1 applies when a parameter is a custom struct containing nested arrays or diverging layouts. `Marshal_T` then performs deep traversals: it populates the `AotContexts.<Name>` shadow struct, allocates device memory, and copies host data to the device (unless optimized out by `[Out]`).

### 2.3.2 Pointer Launcher (`Launch{Kernel}Ptr`)

This stub accepts only raw pointers (`T*`), device abstractions (e.g., `GpuBuffer<T>`), or native shadow structs (`AotContexts`). It allocates nothing: it completely bypasses all managed array (`T[]`) pinning, deep struct marshaling, and memory allocation logic.

**Passing structs with managed arrays to a `Ptr` launcher is prohibited; callers pass pre-allocated device pointers or shadow structs.**

The stub only determines `gridDim` and `blockDim`, then immediately constructs the `IntPtr` argument array and invokes `cuLaunchKernel`.

## 2.4 Telemetry and Logging Architecture

The diagnostic logging system (`Kassyi.GSharp.Core.Logger`) writes synchronously to standard output (`Console.WriteLine` / `Console.Error.WriteLine`), delegating actual I/O buffering and persistence responsibility to the console host. This design eliminates background queue contention and prevents log truncation or dropped entries under extreme parallel test and kernel execution workloads.

Console output can be suppressed per flow. `Logger.WriteToConsole` is backed by `AsyncLocal<bool>`, so an asynchronous test flow can suppress console output without affecting concurrent workers.

`Logger.PerformanceTimer` and `Logger.MeasureScope` accumulate elapsed stage timings into a thread-safe `ConcurrentDictionary<string, long>`.

## 2.5 Runtime Utilities

### 2.5.1 `GpuBuffer<T>` (Native Memory Wrapper)

G# introduces the `GpuBuffer<T>` abstraction in the Runtime space to provide a safe, strongly-typed unmanaged memory wrapper over raw CUDA device pointers. It enables zero-allocation device memory management and seamless Host-to-Device/Device-to-Host transfers.

```csharp
// Execution Context: Host (CPU)
// Safely allocate and copy memory without raw P/Invoke overhead
using var buffer = new GpuBuffer<int>(1024);

// Synchronously copies data from Host (ReadOnlySpan<T>) to Device
buffer.CopyToDevice(hostSpan);

// Access the raw CUdeviceptr for kernel invocation
IntPtr devPtr = buffer.DevicePointer;
```

### 2.5.2 CUDA Event Timers (`CudaEventTimer`)

The runtime provides `CudaEventTimer`, an abstraction over native CUDA Driver Events (`cuEventCreate`, `cuEventRecord`, `cuEventElapsedTime`) to allow highly precise, asynchronous GPU throughput measurements without stalling the host pipeline.

```csharp
// Execution Context: Host (CPU)
using var timer = new CudaEventTimer();

timer.Start();
// Launch device kernel asynchronously
LaunchKernelName(args);
timer.Stop();

Console.WriteLine($"Kernel executed in: {timer.ElapsedMilliseconds()} ms");
```

## 2.6 Device Exception Channel (`DeviceErrorSlot`)

G# surfaces GPU device traps, hardware assertions, and sequence errors as standard .NET exceptions (such as `ArgumentOutOfRangeException`, `IndexOutOfRangeException`, and `InvalidOperationException`) carrying exact source locations and 3D thread/block coordinates (#729).

### 2.6.1 Process-Wide Single Error Slot Architecture

A single pinned, host-mapped memory slot (`GSharpDeviceErrorSlot`, 24 bytes) is shared process-wide across all CUDA modules, streams, and execution contexts.

On the device, only the thread that wins the slot writes it. When a device trap occurs on any thread, the warp elects a single leader via active mask ballot. The leader executes an atomic CAS on the slot's error code to claim first-writer status.

The winning leader records the error site ID, the module ID, the packed 3D thread coordinates, and the direct 3D block coordinates (`blockIdx.x` and packed `blockIdx.y | (blockIdx.z << 16)`). The error site ID is a 31-bit hash of the file name, the start and end line and column, and the trap kind. The leader executes double system memory fences before and after setting the ready bit.

On `sm_70` and newer, a failing thread does not end the CUDA context: failing G# threads record their error and execute `exit` without faulting the GPU or invalidating the CUDA context (§2.6.2, §2.6.4). Only a real GPU fault or hardware `trap` invalidates the CUDA context and causes subsequent operations on it to fail.

The host consumes the slot. When host synchronization or driver error handling runs (`CudaDriverApi.ThrowIfError`, stream completion, or `ThrowIfDeviceError`), the slot is atomically consumed and reset by whichever check runs first. Loading a module (`GetOrLoadModule`) intentionally does not check or reset the error slot, so an unrelated module load cannot consume an in-flight kernel's trap details.

### 2.6.2 Known Limits of the CUDA Error Records

Generated launchers isolate errors using per-launch epochs (`LaunchErrorRecords`) whenever possible, falling back to the shared error slot for CUDA graph captures or when the per-launch ring is full.

| Mode | Error Storage & Consumption | Abort-Word Handling (Cooperative / mbarrier Kernels) |
| :--- | :--- | :--- |
| **Per-Launch Ring (epochs 0..255)** | Each launch owns a slot in the 256-entry ring; its own launcher reads and throws its error. | Failing threads set the launch's abort word so barrier waiters exit cleanly; no extra pre-launch node is needed. |
| **CUDA Graph Capture (bit 31)** | Captured launches keep their arguments across replays and write to the shared slot; synchronization after `cuGraphLaunch` throws it (checked builds skip synchronization during capture). | Barrier-waiting kernels take a capture epoch (bit 31) and enqueue a 1-thread `__gsharp_clear_capture_abort` node before the kernel (~0.8 us/replay vs 7–15 us for a 4-byte memset on RTX 3070 Ti, driver 621.14). Other captured kernels use epoch 0 and add no node. |
| **Shared Range Fallback (>256 in-flight or unallocated)** | Used when the ring is unallocated or 256 launches are in flight; takes a bit-31 epoch and writes to the shared slot. The launcher throws its own matching record if still present, or `InvalidOperationException` naming the kernel if only its abort word remains. | Enqueues `__gsharp_clear_capture_abort` before barrier-waiting kernels (preventing stale words from 2^31 epochs earlier). Launchers returning reassigned `ref`/`out` arrays also clear and re-read the abort word to avoid returning failed assignments. |

Blocks that leave a grid barrier after a failure take back their arrival while the barrier is incomplete. On driver 621.14, a graph preserves cooperative grid workspace across replays, so an unremoved arrival would let the next replay pass barriers early; taking it back is also safe if a driver clears the workspace.

A launch of one block does not wait on the arrival counter (sm_70 and later). The block barriers inside the grid barrier already wait for every thread, so the leader only reads the abort word: in `Deterministic` it neither adds nor polls, and in `Fast` its add of 2^31 completes the barrier by itself, so it skips only the poll. The leader recognizes the launch by its add (only the single block of a one-block launch adds exactly 2^31) and tests it in the same branch as the abort word, so a launch of several blocks takes no extra instruction.

These modes have the following known limits.

Any stream synchronization can consume a shared-slot error (cross-stream consumption). It need not be the stream that ran the graph or shared-range launch.

The first error wins on the shared slot. When multiple captured or shared-range launches fail before synchronization, only the first detailed error is kept. Later failures exit (or throw `InvalidOperationException` on shared-range launchers).

Capture epochs alias modulo 4096. Capture epochs are never released. Two live graphs of the same module (or a live graph and a shared-range launch) whose epochs differ by a multiple of 4096 share an abort word. So a concurrent pre-launch clear can clear the other's abort word and stall barrier waiters until TDR.

Duplicate graph instantiations share epochs. When two executable graphs are instantiated from the same captured graph, a failure in one releases barriers in the other. The other may then finish with partial results without throwing. G# instantiates each captured graph once.

Shared-range launches that return `ref`/`out` arrays have a race window. Suppose a shared-range launch has no matching record in the shared slot, and a concurrent mod-4096 graph replay or shared-range pre-launch clears its abort word before the launcher reads it. Then the launcher sees no failure and returns the reassigned array reference.

Ring overflow can end in a hard trap. If a launch's ring slot still holds an unconsumed error from 256 epochs earlier, the launch writes to the shared slot. If the shared slot is also occupied (or a shared-range failure collides with a ring-overflow record), the failing thread executes `trap` (faulting the context) rather than silently returning partial results.

The epoch counter wraps around every 2^31 launches. At that point the host clears all loaded modules' abort words without synchronizing non-blocking streams. So a concurrently failing launch on a non-blocking stream can lose its abort word and stall until TDR.

### 2.6.3 Native CPU Consistency

The native CPU execution path (`CpuKernelLoader`) mirrors this architecture using thread-local `GSharpErrorSlot` instances exporting `__gsharp_consume_last_error_details`. The runtime unpacks thread and block coordinates with identical layout decoding, producing uniform exception types, messages, and `Exception.Data` key-value pairs across CUDA GPU and native CPU targets.

### 2.6.4 Kernel Pools and GPU Faults on Windows

A failing G# thread records its error and exits, so an ordinary device error (such as an out-of-range index or failed switch expression) does not fault the GPU and costs nothing beyond the exception.

A real GPU fault is different: a hardware `trap` that ends the CUDA context (the overflow cases in §2.6.2, or a launch without error records) or an illegal memory access in a release build. On Windows, each real fault logs `nvlddmkm` Event 153 entries in the System event log (one for a plain CUDA program, two for a G# test process), resets the GPU engine, and writes a live kernel dump.

The following was measured on one Windows 11 machine (WDDM).

A first measurement (driver 610.88) read only `\Memory\Pool Nonpaged Bytes` and `\Memory\Pool Paged Bytes`. A plain CUDA program whose kernel ends in `trap;` ran 200 times, and the growth of the counters was taken for memory the faults left behind.

A second measurement also read the kernel pool tag table at each step. On driver 621.24, 200 such faults grew the counters by about 400 MB nonpaged and 330 MB paged. But nearly all of it was in file system and filter tags (caches of unrelated disk activity after a reboot). The tags of the NVIDIA driver grew by 2 MB, and the memory outside any tag did not grow. 50 faults right after a reboot on 621.14 grew nothing.

Over nine days of test runs (about 10,600 Event 153 entries), the pools reached 8.3 GB nonpaged and 11.1 GB paged, and a reboot returned them to 1.8 GB and 2.1 GB. No tag data was taken then, so what held that memory is not known.

No pool growth that a GPU fault causes has been shown. The pool counters alone cannot tell, so when they grow during a workload that faults, list the pool tags that grew (poolmon) on an otherwise idle machine before suspecting the driver. Only Windows was measured; Linux has not been measured.

Do not retry a faulting kernel in a loop. Fix the fault, or run the kernel through a launcher whose error records are available, so that a failing thread exits instead of faulting. Each fault still resets the GPU engine, and a long series of them has frozen a machine.

## See also

### Getting Started

- [0. Getting Started with G# (GSharp)](../00_getting_started/00_index.md)
- [1. Prerequisites & Installation](../00_getting_started/01_prerequisites.md)

### Architecture

- [2. Compiler and Runtime Architecture](00_index.md)
- [8. Comprehensive Example](03_comprehensive_example.md)
