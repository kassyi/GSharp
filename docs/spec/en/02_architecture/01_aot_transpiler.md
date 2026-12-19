---
title: "1. Generator Architecture (`Kassyi.Curius.Compiler`)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document defines the internal architecture of the Ahead-Of-Time (AOT) transpilation layer implemented via Roslyn Source Generators."
---

# 1. Generator Architecture (`Kassyi.Curius.Compiler`)

This document defines the internal architecture of the Ahead-Of-Time (AOT) transpilation layer implemented via Roslyn Source Generators.

## 1.1 Pipeline Overview

The `Kassyi.Curius.Compiler` project intercepts the MSBuild compilation process, analyzes the C# Abstract Syntax Tree
(AST), and generates both the intermediary C++ source strings and the C# execution stubs.

```mermaid
flowchart TD
    A[MSBuild Process] --> B(Kassyi.Curius.Compiler)
    B --> C[Syntax Receiver]
    C -->|"Detects [GpuKernel]"| D[RoslynToCudaVisitor]
    D -->|AST Translation| E[CUDA C++ Source String]
    D -->|Struct Extraction| F[C++ Struct Definitions]
    E --> G[GpuKernelGenerator]
    F --> G
    G -->|Emits| H[C# Launcher Stub .g.cs]
```

1. **Syntax Receiver**: Scans for methods decorated with the `[GpuKernel]` attribute.
2. **AST Translation**: Delegates the syntax node of the decorated method to `RoslynToCudaVisitor`.
3. **Source Construction**: Converts the C# AST into a raw CUDA C++ string.
4. **Stub Emission**: Injects a new `.g.cs` file into the host project containing a launcher method that interfaces with the Curius Runtime (`GpuKernelLoader`).

## 1.2 Translation Algorithm (`RoslynToCudaVisitor`)

The core translation logic resides in the `RoslynToCudaVisitor` class, inheriting from `CSharpSyntaxWalker`. It traverses the C# syntax nodes recursively and emits equivalent C++ tokens.

### 1.2.1 Struct Extraction and Generation

During AST traversal, if the transpiler encounters a user-defined custom `struct` (whether passed by value, by pointer, or used as an array element), it tracks it in a `_usedStructs` set. Before generating the final C++ method, the transpiler dynamically emits the C++ equivalent of all collected `struct` definitions at the top of the source string to ensure type definitions are valid in CUDA.

Structs with the same name in different C# namespaces never share a C++ name: the C++ name is derived from the full C# path (e.g., a C# struct `Math.Vector2` becomes `__curius_ty_Math__Vector2`; see [1.2.6](#126-identifier-naming-cppnameresolver)).

> [!NOTE]
> To prevent Multiple Definition errors (e.g., `class has already been defined`) when multiple kernels utilizing the same struct are JIT-compiled together in a shared dynamic source string, the generator automatically wraps every emitted struct definition with a preprocessor header guard named after the struct's C++ name (e.g., `#ifndef __CURIUS_STRUCT___curius_ty_Math__Vector2__`).

#### Struct Construction and Member Lowering

| C# Construct | Lowered C++ Form | Notes |
| :--- | :--- | :--- |
| Declared struct constructor (including primary constructor) | `__curius_ctor_*(...)` | Runs field and property initializers in declaration order, then the constructor body. Captured primary-constructor parameters are stored at C#'s hidden-field offsets. |
| `Vector2/3/4`, `Float2/3/4` component constructors | C++ brace init (`float3{x, y, z}`) | Scalar-broadcast and composite `Vector` constructors call dialect prelude functions. |
| `new S()` (no declared parameterless constructor) | `default(S)` | No initializers run. Inside generic structs, `new T()` invokes the type argument's parameterless constructor when declared. |
| Object initializer (`new() { X = 1 }`) and `with` expression | IIFE lambda (`[&]() { ... }()`) | Constructs or copies a temporary once, assigns members in written order, and returns the result. |
| `field`-keyword property | Backing field `__curius_bf_*` + accessor member functions | Constructors and initializers targeting getter-only properties write the backing field directly; compound assignments read via the getter and write the backing field. |

Named arguments written out of parameter order are evaluated in written order via sequencing temporaries (§1.6.1). Constructors without a body in the compilation (for example, a non-exported constructor from another assembly or `new Vector3(span)`) are reported as **CURI0003**.

#### Struct Layout Computation and Host-Device Verification

Curius computes both CLR host layout and C++ device layout from a single ordered member list: instance fields, auto-property backing fields, `fixed` buffers, `[InlineArray(N)]` elements, captured primary-constructor hidden fields, and field-like event backing fields (rejected as [CURI0078](../03_bcl_api/diagnostics/CURI0078.md) because delegates have no device representation).

For a struct from a referenced assembly, Curius reads the layout from ECMA-335 metadata. `[StructLayout]` and `[FieldOffset]` are pseudo-custom attributes, and Roslyn's `GetAttributes()` omits them on metadata symbols. So Curius reads layout kind, `Pack`, `Size`, and field offsets directly from the referenced assembly's `TypeDef`, `ClassLayout`, and `FieldLayout` metadata tables.

The C++ struct follows these layout settings:

| C# layout | Emitted C++ |
| :--- | :--- |
| `Pack > 0` | The struct is wrapped in `#pragma pack(push, Pack)` / `#pragma pack(pop)` |
| `LayoutKind.Explicit` | Shared-offset fields become anonymous `union`s; gaps are filled with padding arrays |
| `StructLayout.Size` | Trailing padding, rounded up to `alignof`, checked at C++ compile time via `static_assert` on `sizeof`, `alignof`, and every field's `offsetof` |

CUDA `__align__` vector types ignore `#pragma pack` in nvcc, which causes host/device divergence.

A struct whose layout is the same on host and device is block-copied ("identical"). This needs a statically known layout (`Sequential` or `Explicit`, no array or reference fields), a matching size and member offset/size on host and device, and identical nested structs. At first launch, the generated launcher runs `LayoutGuard` once per kernel (`Unsafe.SizeOf<T>()` and `Unsafe.ByteOffset` per accessible non-pointer field). It throws `InvalidOperationException` if the CLR layout diverges.

A struct whose host and device layouts differ is converted through `AotContexts`. The causes are vector alignment padding, `Size` rounding, `LayoutKind.Auto`, or array fields. Curius then emits a `LayoutKind.Explicit` shadow struct in `AotContexts` (§1.4.4). Arrays of converted structs marshal through pooled `ArrayPool<byte>` buffers and report [CURI0080](../03_bcl_api/diagnostics/CURI0080.md).

For a converted struct, the launcher copies some fields without invoking accessors: hidden primary-constructor fields, `field`-keyword backing fields, and inaccessible (`private` / cross-assembly `internal`) fields. To copy them, it uses a generated mirror struct with matching layout kind, `Pack`, `Size`, and `[FieldOffset]`, after verifying its size and field offsets against the original struct.

### 1.2.2 Parameter Filtering

The transpiler analyzes parameter attributes during signature generation. Kernel parameters are not turned into C++ `#define` macros; every parameter appears in the generated signature.

The `[GpuConstexpr]` attribute (`GpuConstexprAttribute`) marks a kernel parameter with candidate constant values. The candidates are not used yet: the parameter is passed as an ordinary run-time argument. A later release emits one entry point per value, in which the parameter is a C++ `constexpr`.

### 1.2.3 Transpiler Dialect Architecture (Two-Tier Design)

A defining and powerful feature of the Curius Transpiler is its "Two-Tier Architecture." The core AST traversal and logical analysis (e.g., semantic resolution, hoisting, control flow) are entirely decoupled from the target language's syntax generation.

This separation of concerns is achieved through the `ITranspilerDialect` interface. The `RoslynToCudaVisitor` does not hardcode C++ strings directly; instead, it delegates syntax formatting to the active Dialect.

Dialects are not manually implemented in C#. Instead, the transpiler uses a data-driven YAML generation system (`YamlDialectGenerator`). Dialects are defined in `.yml` files that specify the Backend, Capabilities, Types, and Intrinsics. These files are compiled into `ITranspilerDialect` C# classes (e.g., `CuriusCudaDialect.g.cs`) at build time.

Today the transpiler uses two dialects during the build process. Both share core responsibilities like converting C# `ref` to C++ pointers, pointer-arithmetic array accesses, and resolving custom struct dependencies.

`StandardCppDialect` serves the CPU paths. It transpiles C# into standard C++17, compiled as a shared library for the native CPU path, which reproduces the GPU result to check it. OpenMP (`#pragma omp parallel for`) runs the blocks of the grid in parallel. The threads of each block run in turn inside its iteration, as state machines that stop at each barrier when the kernel has barriers or warp operations. This is the default model; `CuriusNativeBarrierModel=Stack` (§1.5.5) runs each GPU thread on its own native stack instead. Barrier synchronization (`Gpu.SyncThreads()`) and warp shuffle operations (`Warp.ShuffleSync`) are supported via `StateMachineLowerer` and `WarpInstructionRewriter`.

`CuriusCudaDialect` serves hardware execution and layers Curius over NVIDIA's CUDA C++. It translates C# syntax into valid CUDA C++ equivalents, maps mathematical built-ins to fast PTX hardware intrinsics (e.g., `__expf`), and manages execution grid dimensions. The compiled CUDA Fatbin payload is signed with a trailing 64-byte Ed25519 digital signature.

Because of this decoupling, Curius can "speak" other languages. By defining a new dialect (e.g., `OpenCLDialect`, `MetalDialect`, or `HlslDialect`) and swapping the `ITranspilerDialect` implementation, the exact same C# kernel can be natively compiled for AMD, Apple Silicon, or DirectX backends without rewriting the core AST transpilation engine.

### 1.2.4 Structural Macro Expansion (`MacroTranspiler`)

To provide C# developers with idiomatic, high-level control structures without incurring runtime delegate invocation overhead, the Curius compiler incorporates a dedicated `MacroTranspiler` subsystem based on extensible transpiler rules.

Instead of translating AST nodes directly into literal C++ function calls, the `MacroTranspiler` intercepts specific method invocations (such as `Gpu.GridStrideLoop` and `Gpu.ForUnroll`) and performs deep structural rewriting of the AST at compile-time (e.g., lambda inlining and native CUDA `for` loop emission).

> [!NOTE]
> For a detailed explanation of the supported macros, their C# syntax, and the resulting CUDA C++ equivalent code, please refer to the API reference:
> **[Gpu Class Reference](../03_bcl_api/gpu_class/00_index.md)**.

### 1.2.5 Call-Site Argument Normalization and Constant Default Synthesis

In C++, function call syntax strictly requires arguments to match the declaration parameter order, and omitting optional arguments depends on default values present in the C++ declaration header. To ensure full compatibility with modern C# call-site ergonomics without violating static determinism, `InvocationExpressionTranspilerRule` performs compile-time argument normalization in these steps:

1. During AST traversal of an `InvocationExpressionSyntax`, query `IMethodSymbol.Parameters` from Roslyn's `SemanticModel`.
2. Bind each parameter declared in the method signature in sequence, from positional and named arguments.
3. Synthesize the compile-time default constant for each optional parameter the caller omits.
4. Emit trailing positional arguments of a `params` array in sequence.

```csharp
Method(b: 2, a: 1);  // emits Method(1, 2)
Method(10);          // emits Method(10, 0), where b has the default 0
```

Named arguments (`NameColonSyntax`) are mapped by parameter name and normalized into their declaration sequence, regardless of caller order.

For an omitted optional parameter (`IParameterSymbol.HasExplicitDefaultValue`), the transpiler writes the default constant literal directly into the argument list. Default expressions are extracted from the declaring syntax (`ParameterSyntax.Default`) or formatted deterministically from `ExplicitDefaultValue` into C++ literal syntax, with appropriate type suffixes and `nullptr` mapping.

For `params` array arguments, the trailing positional arguments keep the caller's order.

The written order of evaluation is kept. C# evaluates the arguments in the written order; C++ evaluates them in an unspecified order. When an argument changes what another reads (a `ref` argument, an increment, a call that writes memory), or a constructor's arguments are written in another order than its parameters, the arguments are evaluated in a braced list, in the written order, and a lambda passes them to the function (§1.6). Constants stay in the call.

### 1.2.6 Identifier Naming (`CppNameResolver`)

The transpiler derives the C++ name of every user declaration from its symbol rather than copying the C# text. Any legal C# name can therefore be used, including C++ keywords (`register`, `template`), alternative tokens (`and`, `not`), verbatim identifiers (`@class`), CUDA built-ins (`threadIdx`), standard macros (`NULL`), and names the generated code calls itself (`min`).

| Declaration | Generated name |
| :--- | :--- |
| Parameter, local, `out var`, `foreach` variable, label, local function, lambda parameter | `__curius_id_{ordinal}_{name}`, where `ordinal` is the declaration's position within the containing method |
| Instance field or property of a struct that Curius emits | `__curius_mb_{name}` |
| Backing field of a property of such a struct whose accessors use the `field` keyword | `__curius_bf_{property name}` (the accessors keep `__curius_mb_{name}`) |
| Struct that Curius emits | `__curius_ty_{path}` |
| Type parameter | `__curius_tp_{name}` |
| Static `[GpuDeviceFunction]` method | `__curius_fn_{path}` |
| `[GpuKernel]` entry point | `__curius_k_{path}`; the CPU dialect also emits `__curius_launch_{path}` (exported launcher) and `__curius_context_{path}` (per-thread context), and the managed CPU path `__curius_statemachine_{path}` |
| `[GpuDeviceFunction]` on the managed CPU path | `__curius_statemachine_{path}` and `__curius_frame_{path}` for a function that suspends; `__curius_managed_{path}` (the managed version) for one that does not and expands an operator macro, directly or through a call |
| Members of dialect-mapped types (`float4.x`), prelude types, external names | unchanged |

The ordinal keeps distinct symbols distinct even when lowering flattens their scopes, for example when the CPU dialect hoists locals into the per-thread context struct. [CURI0055](../03_bcl_api/diagnostics/CURI0055.md) rejects `__` in user identifiers, so these names cannot collide with user code. Because every name is derived, a C++ keyword is an ordinary method or type name ([CURI0056](../03_bcl_api/diagnostics/CURI0056.md) is retired).

#### Global names

Types, device functions and kernels share one C++ scope. So their names encode the whole C# path of the declaration, and two different declarations never get the same name.

The path is the namespaces, the containing types and the declaration itself, joined with `__`. `N1.Outer.Inner` becomes `N1__Outer__Inner`, and a device function `Math.Clamp` becomes `__curius_fn_Math__Clamp`. Inside one segment, `_` is written as `_u`, and any character other than an ASCII letter or digit as `_x` followed by six hexadecimal digits. So `A.B_C` (`A__B_uC`) and `A.B.C` (`A__B__C`) stay apart.

A segment may carry markers after the name:

| Marker | Meaning |
| :--- | :--- |
| `_a{n}` | Generic arity (`G<T>` and `G<T, U>` differ) |
| `_f{n}` | A `file` type: its position among same-named `file` types, ordered by file path |
| `_o{n}` | An overloaded method: its position in declaration order among the methods with that name in the type |

Each overload therefore has its own C++ name, and the overload that C# selected is the one that runs. C++ overload resolution, which differs from C# (an `int` argument is ambiguous between `long` and `double`), never applies.

A constructed generic struct uses the name of its definition; the type arguments become C++ template arguments. A name longer than 200 characters is cut and ends with `_h` and a 10-digit hash of the whole name.

The generated wrapper source of a kernel class is added under the encoded path of the class (`N1__K.g.cs`), so kernel classes with the same name in different namespaces can coexist.

When nvcc or the host C++ compiler fails, the build log adds a line that maps the generated names in its output back to C# names (`__curius_id_0_data = data`, `__curius_fn_Math__Clamp = Math.Clamp`).

C# names written inside a `Gpu.InlinePtx` string literal are not renamed; reference C# values through interpolation holes instead (see [Gpu.InlinePtx](../03_bcl_api/gpu_class/InlinePtx.md)).

## 1.3 Output Buffer Contract & Auto-Allocation

Traditionally, standard C# methods can return arbitrary values, while GPU kernels are required to return `void`. Curius bridges this gap by offering two approaches to outputting data.

The first is an explicit output buffer, for `void` kernels. This is the recommended approach for strict zero-allocation environments:

1. Allocate an output array (e.g., `float[] results`) on the host.
2. Pass it directly into the generated `Launch` wrapper.
3. The transpiler maps this array to a device pointer and copies the mutated data back to the host after execution.

The second is an auto-allocated return, for developer ergonomics. `[GpuKernel]` methods can return unmanaged value types or single-dimensional arrays. When a kernel specifies a non-void return type:

1. The `Launch` method dynamically allocates an output array of size `gridDim * blockDim` on the host.
2. Under the hood, the transpiler injects an implicit `__curius_auto_result` device pointer into the kernel signature.
3. Each thread evaluates the `return` statement and assigns the result directly into `__curius_auto_result[tid]`.
4. The `Launch` wrapper returns the populated array.

When the returned struct lays out differently on the device ([CURI0080](../03_bcl_api/diagnostics/CURI0080.md)), the device writes it in its own layout into a shadow array. The launcher converts it back element by element (`Unmarshal_`) before returning.

## 1.4 Stub Emission (`GpuKernelGenerator`)

Once the CUDA C++ string is constructed, `GpuKernelGenerator` injects a launcher method into the user's codebase.

### 1.4.1 Generated Host API Specifications

The generator emits the host launcher into the user's kernel class. The class must be declared with the `partial` modifier (enforced by `CURI0036`). The Source Generator adds launcher methods and nested interop contexts directly into `[ContainingType]` (e.g., `MyKernels`).

The generated method name is always `Launch` followed by the original kernel name (e.g., `Launch[KernelName]`). For raw pointer / device-memory dispatch, a companion overload `Launch[KernelName]Ptr` is generated.

The CUDA and the CPU dialect emit the same launchers with the same signatures and accessibility: `Launch[KernelName]`, `Launch[KernelName]Ptr`, and the typed `Launch[KernelName]Ptr` of an overloaded kernel. So code that calls them builds with either dialect. On the CPU dialect, `Launch[KernelName]Ptr` takes host addresses and calls the native CPU launcher through an unmanaged function pointer (`delegate* unmanaged[Cdecl]`, from `CpuKernelLoader.LoadAotKernelPtr`). It runs only on the native CPU path for now. On the managed path (`KernelExecution.Managed`, or no native library) it throws `NotSupportedException`, and under `KernelExecution.CSharp` it throws as the CUDA one does.

For an overloaded kernel, `Launch[KernelName]` stays a C# overload with the kernel's own parameter types. The `IntPtr` form of `Launch[KernelName]Ptr` would erase the element types. So an overloaded kernel's public `Launch[KernelName]Ptr` takes each array-like and `ref` / `out` parameter as a typed `GpuBuffer<T>` and forwards to a private `IntPtr` implementation. The other per-kernel host members are keyed `[KernelName]__o{n}`.

Kernels whose launch wrappers or warmup methods still get the same name and parameter types are reported as [CURI0059](../03_bcl_api/diagnostics/CURI0059.md). Examples are overloads such as `int[]` and `ref int`, or the kernels `Scale(ref S)` and `ScalePtr(nint)`, whose `LaunchScalePtr` both take an `IntPtr`.

The generator appends eight implicit trailing parameters to every launcher method. They control CUDA execution dimensions, dynamic shared memory, and compile-time macro definitions:

| Parameter | Type | Default |
| :--- | :--- | :--- |
| `gridDimX`, `gridDimY`, `gridDimZ` | `uint` | 1 |
| `blockDimX`, `blockDimY`, `blockDimZ` | `uint` | 1 |
| `sharedMemBytes` | `uint` | 0 |
| `hStream` | `IntPtr` | `default` |
| `macros` | `ReadOnlySpan<KeyValuePair<string, string>>` | `default` |

If the kernel returns `void`, the launcher returns `void`. If the kernel returns a value type `T`, the launcher returns an array `T[]` allocated to the size of `gridDim * blockDim`.

If a kernel entry point (`[GpuKernel]`) defines default parameter values (e.g., `int stride = 1`), `WrapperEmitter` keeps those default values in the generated host launcher method signature. Callers on the CPU host can then invoke the kernel without the trailing optional arguments, or with C# named arguments.

```csharp
// Original Kernel Signature
// public partial class MyKernels {
//     [GpuKernel] public static T KernelName(int arg1, int stride = 1) { ... }
// }

// Generated Launcher Signature (in partial class MyKernels)
public partial class MyKernels
{
    public static T[] LaunchKernelName(
        int arg1, // Original parameters
        int stride = 1, // Preserved default parameter value
        uint gridDimX = 1, uint gridDimY = 1, uint gridDimZ = 1,
        uint blockDimX = 1, uint blockDimY = 1, uint blockDimZ = 1,
        uint sharedMemBytes = 0,
        IntPtr hStream = default,
        ReadOnlySpan<KeyValuePair<string, string>> macros = default);
}
```

#### Launch Limits

Before any work, every launcher (CUDA, native CPU, managed, and `[CudaImport]` / YAML `moduleName` launchers) checks dimensions through `LaunchLimits.CheckLaunch`, throwing `ArgumentOutOfRangeException` (`ParamName` set to the dimension) instead of deferring to `CUDA_ERROR_INVALID_VALUE`:

| Parameter | Minimum | Maximum | Notes |
| :--- | ---: | ---: | :--- |
| `gridDimX` | 1 | $2^{31} - 1$ | Grid block counts use 64-bit loops in the native CPU launcher |
| `gridDimY` | 1 | 65535 |  |
| `gridDimZ` | 1 | 65535 |  |
| `blockDimX` | 1 | 1024 |  |
| `blockDimY` | 1 | 1024 |  |
| `blockDimZ` | 1 | 64 | Total threads per block (`X * Y * Z`) must be at most 1024 |

The managed path stores per-thread contexts in one array, so a launch with more threads than `Array.MaxLength` throws `NotSupportedException` there (#1443).

#### Dynamic Shared Memory Opt-In

The CUDA path (`DynamicSharedMemoryOptIn`) checks `sharedMemBytes` against the real device. For kernels with `AllowOversizedSharedMemory`, the launcher calls `DynamicSharedMemoryOptIn.Prepare` with `allowsOversizedSharedMemory: true`. This sets `CU_FUNC_ATTRIBUTE_SHARED_MEMORY_MODE` to `ALLOW_OVERSIZED_SHARED_MEMORY` once per function when the device reports a sufficient `CuDeviceAttribute.MaxOversizedSharedMemoryPerBlock`.

The CPU paths check against the target GPUs instead (`LaunchLimits.CheckTargetSharedMemory` / `CheckCpuLaunch`). Native, managed, and C# execution launchers check `sharedMemBytes` plus static shared memory (currently 0) against the smallest opt-in limit over the target GPUs in `CuriusTargetArchitectures` (§1.5.1). They throw `ArgumentOutOfRangeException` (`ParamName: sharedMemBytes`) before any thread runs.

With `AllowOversizedSharedMemory`, the CPU check uses each target GPU's oversized limit when available (334848 bytes on compute capability 10.7). It raises the CPU constant only when every target GPU supports it. Kernels without the property keep the standard limit, and name the property in the error message whenever the two limits differ.

### 1.4.2 Ahead-Of-Time (AOT) Fatbin Loading

The generated launcher method does **not** dynamically construct or compile C++ strings at runtime. Instead, it uses an Ahead-Of-Time (AOT) loading strategy: the launcher invokes `GpuKernelLoader.LoadAotKernel` to load a pre-compiled `.fatbin` or `.dll` payload directly from disk. The `macros` argument in the launcher signature (intended for dynamic `#define` injections) is unused in the current AOT implementation.

### 1.4.3 Zero-Allocation Pointer Marshaling

The launcher generates `unsafe` memory marshaling code to construct the kernel parameters array. To achieve zero-allocation kernel dispatch, the launcher allocates the parameter array on the stack using `stackalloc void*[N]`, completely bypassing the garbage collector (GC) and eliminating heap allocation overhead.

If a parameter is an array, the launcher computes its byte size, allocates GPU memory (`cuMemAlloc_v2`), pins the host array (`GCHandle.Alloc`), and copies the data Host-to-Device (`cuMemcpyHtoD_v2`).

### 1.4.4 Deep Struct Marshaling & `AotContexts` Architecture

For structs whose host and device layouts diverge—including context structs containing managed arrays (`T[]`)—the generator emits a nested `AotContexts` static partial class inside the user's `partial` kernel class (enforced by `CURI0036`):

```csharp
namespace UserNamespace
{
    public partial class MyKernels
    {
        // 1. Nested AOT Context for Interop and Custom Struct Layouts
        public static partial class AotContexts
        {
            // Emitted shadow struct with explicit field offsets matching CUDA alignment
            [StructLayout(LayoutKind.Explicit, Size = 16)]
            public unsafe partial struct CustomPoint
            {
                [FieldOffset(0)] public float X;
                [FieldOffset(4)] public float Y;
            }

            public static unsafe void Marshal_CustomPoint(...) { ... }
        }

        // 2. High-Level Launch Stub (Managed Types)
        public static unsafe void LaunchMyKernel(ref CustomPoint point, ...) { ... }

        // 3. Low-Level Launch Stub (Native/Device Pointers)
        public static unsafe void LaunchMyKernelPtr(IntPtr pointPtr, ...) { ... }
    }
}
```

Each converted struct is emitted as a `LayoutKind.Explicit` shadow struct (`AotContexts.<Name>`). The name is that of the C# struct with any trailing `Context` suffix and the namespace stripped. A constructed generic struct, or a struct nested in a constructed class, appends the key of each type argument, so that constructions get shadows of their own: `Box<int>` is `AotContexts.Box_Int32`, `Box<long>` is `AotContexts.Box_Int64`, and `Pair<Q<int>, int>` is `AotContexts.Pair_Q1_Int32_Int32` (a type argument that is itself constructed names its arity). A struct nested in a constructed generic struct is nested in that struct's shadow: `P<int>.Inner` is `AotContexts.P_Int32.Inner`. A struct nested in a class inside a generic struct is not, so the type arguments of the struct are part of its name: `S<long>.C.Leaf` is `AotContexts.Leaf_Int64`. A name that is also the name of a member of the shadow (a field or its `DebugName_{field}` constant), of the shadow around it or of a member of that shadow gets a trailing `_` until it is none of them: the shadow of `Box<int>` gets one when `Box<T>` has a field `Box_Int32`. These readable names carry no namespace, so two structs of one kernel class can share one: `N1.Pair` and `N2.Pair`, `FooContext` and `Foo`, `Box<N1.S>` and `Box<N2.S>`. Each of them then takes the name of its C++ type instead, which spells the whole C# path (`AotContexts.__curius_ty_N1__Pair`), and so does a shadow that would have the name of a helper of another struct (`Marshal_Box<int>` next to `Box<int>`, whose helper is `Marshal_Box_Int32`). The kernels of a class decide the names together, also across the files of a partial class. Two structs with the same C# path in two assemblies report [CURI0058](../03_bcl_api/diagnostics/CURI0058.md). Every `T[]` field becomes a 16-byte `CuriusArrayProxy` (device pointer, length, and flags) on the host and a 16-byte `CuriusArray<T>` in emitted C++.

On CUDA, `Marshal_<Key>` tracks host arrays by reference in the launch's `DeviceArrayRegions` table, so aliased fields across struct members or arguments share one device buffer. It allocates via `cuMemAllocAsync` and pins each host array with `GCHandle.Alloc(..., GCHandleType.Pinned)` around `cuMemcpyHtoDAsync_v2` (and `cuMemcpyDtoHAsync_v2` in `Unmarshal_<Key>`). It frees all device regions in the launcher's `finally` block via `DeviceArrayRegions.Free`. Arrays of structs containing array fields warn [CURI0081](../03_bcl_api/diagnostics/CURI0081.md).

On the native CPU path, `Marshal_<Key>` pins each non-null host array (or converted element shadow array) with `GCHandle.Alloc(..., GCHandleType.Pinned)`. It records the handle in a per-argument `List<IntPtr>`, passes the pinned address in place, and frees every handle in `finally`.

Most callers use `Launch*` and never touch `AotContexts`. Advanced callers using `Launch*Ptr`, direct `cuLaunchKernel`, or zero-copy VRAM buffers can reference `MyKernels.AotContexts.<Name>` directly.

> [!IMPORTANT]
> Implicit deep marshaling applies **only to the standard `Launch*` (host-array) path**. The zero-allocation
> `Launch*Ptr` overload takes the native shadow struct (`AotContexts.<Name>`), whose array fields are 16-byte
> `CuriusArrayProxy` descriptors holding pre-allocated device pointers, so a struct containing managed arrays (`T[]`)
> does not convert to its parameter type and the call does not compile.

```csharp
// Execution Context: Curius Kernel (GPU)
// Example: A struct containing a managed array field
public struct AdvancedContext
{
    public float[] Data;
}

public partial class MyKernels
{
    [GpuKernel]
    public static void Process(AdvancedContext ctx) { /* ... */ }
}

// Host Invocation:
var ctx = new AdvancedContext { Data = new float[100] };

// ✅ Allowed: The host-array launcher automatically performs deep struct marshaling
MyKernels.LaunchProcess(ref ctx);

// ❌ Does not compile: the Ptr overload takes the native struct (AotContexts.AdvancedContext)
// whose array fields are pre-allocated device pointers, not a struct containing a managed array (T[]).
MyKernels.LaunchProcessPtr(ctx);
```

Primitive types are passed directly using zero-allocation pointer pinning via the `fixed` statement (e.g., `fixed (float* p = &val)`), avoiding heap allocations such as `Marshal.AllocHGlobal`. Parameters marked with `[GpuConstexpr]` (`GpuConstexprAttribute`) are marshaled as ordinary arguments: candidate values are not yet specialized into separate entry points.

For execution and cleanup, the launcher runs these steps:

1. Invoke `CpuKernelLoader.LoadAotKernel` or `GpuKernelLoader.LoadAotKernel`.
2. Dispatch the kernel (e.g., `cuLaunchKernel`).
3. Copy mutated arrays back Device-to-Host (`cuMemcpyDtoH_v2`).
4. Free allocated device memory.

### 1.4.5 CPU Launcher Generation (`WriteCpuLauncher`)

When the transpiler is configured to use the `StandardCppDialect` (Standard C++), the generator automatically invokes
`WriteCpuLauncher`. This process emits a standard `extern "C"` C++ wrapper function named
`__curius_launch_<Namespace>__<Type>__<Kernel>` (e.g., `__curius_launch_DebugReduc__ComprehensiveSpecKernel__ProcessPhysics`
for the kernel of [the comprehensive example](03_comprehensive_example.md)). The wrapper
runs the blocks of the grid in an OpenMP `parallel for` and, inside each block, runs its threads in turn (in rounds of
a state machine when the kernel has barriers or warp operations). This enables the generated native binary to be
directly invoked from C# via P/Invoke on CPU-only machines without modifying the host C# API signature.

> [!NOTE]
> The CPU compilation task (`CompileCppToNativeTask`) supports Windows via MSVC (`cl.exe`, `vswhere.exe`) and Linux /
> POSIX via `GccClangToolchain` (`g++`, `clang++`), generating `.dll` or `.so` native shared libraries. Furthermore,
> the build process (`ArtifactHelper.cs`) appends a 64-byte Ed25519 digital signature to the end of every compiled
> artifact (`.fatbin`, `.dll`, and `.so`) for integrity validation (`AotSignatureValidator`).

## 1.5 MSBuild Configuration Properties

The `GpuKernelGenerator` reads several MSBuild properties via `AnalyzerConfigOptions` to control the compilation pipeline. These properties must be prefixed with `build_property.` when accessed:

| Property | Meaning | Default when unset |
| :--- | :--- | :--- |
| `CuriusTargetDialect` | The target transpilation dialect (e.g., `Cuda` or `Cpu`) |  |
| `CuriusEmitSource` | If `true`, the compiler embeds the generated C++ source in the assembly as string constants | `false` |
| `IntermediateOutputPath` | Where to output generated artifacts and intermediate files |  |
| `CuriusExportDeviceCode` | If `false`, the assembly writes no device code records for other assemblies and no managed state machines for them (§1.7) | `true` |
| `CuriusNativeBarrierModel` | How the native CPU path executes kernels that reach block barriers or warp collectives: `StateMachine` or `Stack` (§1.5.5) | `StateMachine` |
| `CuriusNativeStackBytes` | Per-GPU-thread reserved stack size in bytes when `CuriusNativeBarrierModel=Stack` (§1.5.5; integer multiple of `65536` from `131072` to `1073741824`) | `1048576` |
| `CuriusNativeCompiler` | The compiler of the Windows native CPU module: `Msvc` or `ClangCl` (§1.5.6) | `Msvc` |
| `CuriusNativeInstructionSet` | The x86-64 level the native module may assume: `x86-64`, `x86-64-v3` or `x86-64-v4` (§1.5.6) | `x86-64` (`x86-64-v3` with `ClangCl`) |
| `CuriusClangClPath` | The full path of `clang-cl.exe` when `CuriusNativeCompiler=ClangCl` (§1.5.6) | empty (searched) |

`CuriusEmitSource` embeds the constants `{Kernel}_Source` and the shared `Source` of the prelude and device code classes. A user who needs the whole translation unit concatenates the shared prelude, the shared device code and `{Kernel}_Source`.

Set `CuriusExportDeviceCode` to `false` in an application or a test assembly that no other assembly calls into; a library keeps the default.

### 1.5.1 Target GPU Architectures (`CuriusTargetArchitectures`)

`CuriusTargetArchitectures` selects the GPU code that nvcc puts into the fatbin and sets the per-block shared memory limit written into CPU launchers (`LaunchLimits.CheckTargetSharedMemory`). Both the `CuriusCompileCuda` target and the source generator (`build_property.CuriusTargetArchitectures`) read this `;`-separated list.

Each entry uses one of the forms below. `code=sm_XY` adds native SASS for compute capability X.Y, and `code=compute_XY` adds PTX that the driver JIT-compiles at load time. `XY` is the compute capability without the dot (`89`, `100`), optionally followed by `a` or `f` (`sm_90a`, which keeps the suffix on PTX as well).

| Entry | nvcc options |
| :--- | :--- |
| `compute_XY,sm_XY` / `compute_XY,compute_XY` | `-gencode arch=compute_XY,code=sm_XY` / `code=compute_XY` |
| `sm_XY` | `-gencode arch=compute_XY,code=sm_XY -gencode arch=compute_XY,code=compute_XY` (what `nvcc -arch=sm_XY` means) |
| `compute_XY` | `-gencode arch=compute_XY,code=compute_XY` |

Any other entry (a typo, an `arch,code` pair whose `arch` is an `sm_` architecture, a missing half) stops the build with error `CURI5004`, which names the entry. The `CuriusValidateCudaArchitectures` target checks the entries in every build that sets the property, also when the CUDA compilation is skipped (no nvcc, `CuriusSkipCudaCompilation`, a project without kernels); it does not run nvcc.

When the property is empty, the default is `compute_86,sm_86;compute_86,compute_86` (`CompileCudaToFatbinTask.DefaultTargetArchitectures`):

| GPU compute capability | What runs |
| :--- | :--- |
| 8.6, 8.9 (for example RTX 30xx, RTX 40xx) | The sm_86 SASS. A cubin runs on its own major version from its minor version up |
| 8.7 (Jetson Orin, Tegra), 9.0 and newer (Hopper, Blackwell) | The compute_86 PTX, JIT-compiled by the driver on the first load and then kept in the driver's JIT cache (`CUDA_CACHE_PATH`). Tegra GPUs are not binary compatible with the desktop sm_86 SASS |
| 7.5 (Turing, T4), 8.0 (A100) | Nothing: loading the module throws `InvalidOperationException`, which names the GPU and lists the images in the fatbin |

Both default entries come from one compute_86 PTX, so the PTX costs only its space in the fatbin, not build time. To run on 7.5 or 8.0 GPUs, list them with the default entries:

```xml
<PropertyGroup>
  <CuriusTargetArchitectures>compute_75,sm_75;compute_80,sm_80;compute_86,sm_86;compute_86,compute_86</CuriusTargetArchitectures>
</PropertyGroup>
```

Each additional SASS architecture runs ptxas once more and adds its code to the fatbin. Keep the compute_86 PTX entry so that newer GPUs can still JIT-compile the module. A kernel that uses an instruction an older architecture lacks fails to build for that architecture.

Next to each fatbin, the build writes `<fatbin>.nvcc`, a record of the nvcc options, the source list, the public key the fatbin is signed with (`CURIUS_SIGNING_KEY`) and the nvcc version used. A fatbin is rebuilt when its sources are newer or when the record differs from the current command, so changing `CuriusTargetArchitectures` (or the default, the signing key or the CUDA Toolkit) rebuilds the fatbin on the next build without cleaning `obj/`. For the fatbins that `CuriusCompileCuda` builds, the record is listed in `FileWrites`, so `dotnet clean` removes it.

The record does not cover the `NVCC_PREPEND_FLAGS` / `NVCC_APPEND_FLAGS` environment variables, the version of the host C++ compiler, or the headers that the generated source includes. After changing one of them, rebuild (`dotnet build --no-incremental`) or delete the fatbins under `obj/`.

#### Shared Memory Limit of the Target GPUs

From `CuriusTargetArchitectures`, the generator finds every compute capability in its table (`GpuArchitectureLimits.Table`) that the fatbin may run on (SASS runs on its own major version from its minor version up, except Tegra `8.7`; an `a` suffix (`sm_90a`) runs on that compute capability only; an `f` suffix (`sm_100f`) runs on its family; PTX `compute_XY` runs on `X.Y` and every newer GPU) and takes the smallest per-block shared memory limit with opt-in over them (with the default setting, `sm_86`'s 99 KB = 101376 bytes):

| Compute capability | Shared memory per block (with opt-in) |
| :--- | :--- |
| 7.5 | 64 KB (65536 bytes) |
| 8.0, 8.7 (Tegra) | 163 KB (166912 bytes) |
| 8.6, 8.9 | 99 KB (101376 bytes) |
| 9.0, 10.0, 10.3, 10.7, 11.0 | 227 KB (232448 bytes; on 10.7, the 327 KB oversized mode requires a kernel marker) |
| 12.0, 12.1 | 99 KB (101376 bytes) |

When `CuriusTargetArchitectures` names a compute capability that is not in the table, the generator reports warning [CURI0114](../03_bcl_api/diagnostics/CURI0114.md) once per project with kernels. If no known compute capability is reached, only the fixed dimension limits (`LaunchLimits.CheckLaunch`) are emitted.

### 1.5.2 Native Sources and the Artifact Manifest

Each time the generator writes the native module (`Kassyi.Curius.Kernels_{assembly}.g.cu` or `.g.cpp`, with the assembly name escaped as the generated names are (`Kassyi.Curius.Benchmarks` gives `Kassyi.Curius.Kernels_Kassyi_x00002eCurius_x00002eBenchmarks`), with its `.csym.json`), it also writes `$(IntermediateOutputPath)Kassyi.Curius.Kernels.artifacts`, which lists the file name of that module. An assembly without kernels gets an empty list. The `CuriusCompileCuda` and `CuriusCompileCpu` targets compile only the listed `.cu` and `.cpp` files, not every such file under `obj/`, and add them, the manifest and the symbol files to `FileWrites`.

A source that an earlier build wrote and the current one did not (the other dialect after `CuriusTargetDialect` changed, an old assembly name, kernels that were all removed) is therefore not compiled again, and MSBuild's `IncrementalClean` deletes it together with its fatbin or native library at the end of the build. The generator writes nothing in an IDE design-time build, so the manifest of the last real build stays in place.

A build also writes `$(IntermediateOutputPath)Kassyi.Curius.Kernels.modules`, the list of the fatbins and native modules it made. A publish that does not build a project (`dotnet publish --no-build`) copies the files of this list, for the published project and the projects it references, and needs no nvcc or C++ compiler. Each native compile deletes the list first. The publish stops with an error when a project with kernels has no list (its last build failed, or an older version of Curius made it) or when a listed file is missing; build the project again.

### 1.5.3 Minimum .NET SDK Version Check (CURI5005)

Curius builds its Roslyn source generator against Roslyn 5.9, which is bundled in .NET SDK 10.0.400 and later. Building a project that references Curius with an older .NET SDK (such as SDK 10.0.303 / Roslyn 5.6) stops the build before C# compilation begins with error `CURI5005`:

```
error CURI5005: Curius needs the .NET SDK 10.0.400 or later (Roslyn 5.9) because its source generator is built against Roslyn 5.9; this build uses <version>.
```

The `CuriusCheckMinimumSdkVersion` target in `Kassyi.Curius.Compiler.targets` checks `$(NETCoreSdkVersion)` before `CoreCompile` using `[MSBuild]::VersionLessThan`.

### 1.5.4 Minimum CUDA Toolkit Version Check (CURI5006)

The CUDA build needs the CUDA Toolkit 13.0 or later. `CompileCudaToFatbinTask` runs `nvcc --version` before it compiles, reads the release from the line `Cuda compilation tools, release <major>.<minor>, ...`, and stops the build with error `CURI5006` when the major release is below 13. For nvcc 12.0 found as `nvcc` on `PATH`, the message is `Curius needs the CUDA Toolkit 13.0 or later; the nvcc run as 'nvcc' is CUDA 12.0. Put a newer nvcc first on PATH, or set CURIUS_TEST_NO_CUDA=1 to build without CUDA.`

An older nvcc is not only unsupported: in the reported runs with CUDA 12.0, the build of `Kassyi.Curius.Stdlib.GpuMath` did not finish, and cicc ran for more than 20 minutes without output. Without the check the build therefore hangs instead of failing. An output without a readable release line passes the check. The Ubuntu package `nvidia-cuda-toolkit` installs CUDA 12.0 (Ubuntu 24.04) at `/usr/bin/nvcc`; see the prerequisites for the NVIDIA repository.

### 1.5.5 Native CPU Barrier Model and Stack Sizing (`CuriusNativeBarrierModel`, `CuriusNativeStackBytes`)

`CuriusNativeBarrierModel` accepts `StateMachine` (default) or `Stack`; `CuriusValidateNativeBarrierModel` validates it before `CoreCompile`. Under `Stack` on the CPU dialect, each GPU thread in a block runs its body on its own native stack. On Windows the stacks are Windows Fibers. On x86-64 Linux they use `mmap` with `MAP_NORESERVE` and a 64 KiB `PROT_NONE` guard page, compiled with `-fstack-clash-protection` on GCC/Clang. The property is ignored on the CUDA dialect.

`CuriusNativeStackBytes` sets the virtual address space reserved per GPU thread stack (in bytes) when `CuriusNativeBarrierModel=Stack` on the CPU dialect. It defaults to `1048576` (1 MiB, `#define __CURIUS_STACK_RESERVE_BYTES (1024u * 1024u)`). It must be an integer multiple of `65536` from `131072` (128 KiB) to `1073741824` (1 GiB) on all OSes. `CuriusValidateNativeStackBytes` in `Kassyi.Curius.Compiler.targets` validates it before `CoreCompile`. Linux places a 64 KiB `PROT_NONE` guard region at the low end of every stack, so `131072` is the minimum on every OS.

A stack overflow ends only the thread that overflows. A GPU thread that hits its stack guard on the native CPU stack model records `CuriusErrorCode.InsufficientExecutionStack` and ends without terminating the process. The remaining threads of the block continue. The host launcher then throws `InsufficientExecutionStackException` naming the thread, block, kernel, reserved stack size in KiB, and `CuriusNativeStackBytes`.

A device function that can call itself (`RecursionCycles.IsRecursive`: a cycle of constructed methods in the call graph, a struct member and a local function included) starts with `__curius_ensure_stack(<site>)`. On the native CPU path it compares the stack pointer with a per-thread floor, the low end of the stack plus a margin of at most 128 KiB (half the stack when that is less), and fails the thread with the same error code before the guard is reached. This also covers the state-machine model and plain loops, where the floor is that of the OS thread. The managed path calls `RuntimeHelpers.TryEnsureSufficientExecutionStack` in the managed copy of the function. The CUDA release prelude defines the function empty, so the release build has no extra instruction. The margin bounds what runs between two checks: the frame of the recursive function, the deepest chain of non-recursive functions it calls and the `Dispose` calls that run while the exception unwinds. Raising the exception takes stack of its own below the last frame (on Windows x64 the catch runs before the stack is unwound), so the documented limit for their sum is half the margin: 64 KiB with the full margin of 128 KiB. Below 256 KiB of stack on Windows and 320 KiB on Linux the margin is half the usable stack (on Linux the stack less its 64 KiB guard), so the limit is a quarter of it: at `CuriusNativeStackBytes` = 131072 it is 16 KiB on Linux and 32 KiB on Windows. The C++ compiler can inline functions that call each other into one frame, so the frames of all functions of one cycle count together. GCC would also inline a recursive function into itself and put several levels into one frame; `GccClangToolchain` passes `--param=large-stack-frame-growth=0`, which stops inlining that makes a large frame larger. GCC ignores that parameter for an `always_inline` function (`[GpuInline]` or `AggressiveInlining`), so its frame is merged into the frame of its caller. When the sum of the frames exceeds this limit (very large locals, or a call of a function with such a frame), the stack guard can be reached first: under the native stack model the guard fails the thread with the same exception, outside it (the OS thread of the state-machine model or a plain loop) the process can end, and for a function with such a frame that does not recurse itself the managed path can end the process as well. A recursive function with a `using` disposes its resources in a way that needs no stack at each level: the catch keeps the exception, the dispose runs outside the catch, and the exception is rethrown. A launch that fails with an illegal address gets a note naming the last kernel submitted to that CUDA context through its generated launcher that reaches such a function and its functions, whichever kernel faulted. Each context keeps its own note, the one written last when two threads launch into it at once. `GpuKernelLoader.DestroyContext` drops the note of its context and `GpuKernelLoader.Shutdown` drops every note. A note also keeps the ID of its context (`cuCtxGetId`), so a later context that gets the handle of a context that ended another way does not inherit its note. When the driver gives no ID at the launch or at the fault, the two cannot be compared and the note is used. A launch captured into a CUDA graph is noted when it is captured, and a graph replay is not tracked. The note is given because the CUDA thread stack (`CU_LIMIT_STACK_SIZE` of the context, which the driver raises for a launch that needs more and does not lower again) is a likely cause.

The stacks outlive the launch. When a launch ends, each OS thread keeps the stacks it used, up to 256 stacks and 256 MiB of reserved address space, and its next launch reuses them: the OS creates and deletes stacks one at a time for the whole process, so creating them for every launch stops the launch from scaling with threads. On Windows x64 a fiber whose stack has committed more than 64 KiB is not kept. On Linux the stacks that all threads keep take at most a quarter of `vm.max_map_count`. On Windows, and on Linux with Clang or `-fno-gnu-unique`, each native module has its own kept stacks and its own quarter; with the default GCC the kept stacks and their total are shared by all native modules, so the cap is per thread across modules, and a module with another stack size discards the stacks of the others. A thread frees its stacks when it ends.

### 1.5.6 Native CPU Compiler on Windows (`CuriusNativeCompiler`, `CuriusNativeInstructionSet`)

```xml
<PropertyGroup Condition="'$(OS)' == 'Windows_NT'">
  <CuriusNativeCompiler>ClangCl</CuriusNativeCompiler>
  <!-- only for machines with AVX-512 -->
  <CuriusNativeInstructionSet>x86-64-v4</CuriusNativeInstructionSet>
</PropertyGroup>
```

By default the Windows native CPU module is built with MSVC (`cl.exe`). `CuriusNativeCompiler=ClangCl` builds it with the LLVM `clang-cl.exe` instead, on top of the same Visual Studio environment (the MSVC STL, the C runtime and the Windows SDK) and linked with `link.exe`. The compiler does not change what a kernel computes: the generated C++ is the same, each C++ operation is rounded once (`-ffp-contract=off`, no FMA contraction), an endless loop is kept (`-fno-finite-loops`), and the checks of the generated code do not depend on the compiler. `CuriusValidateNativeCompiler` validates both values before `CoreCompile`.

| `CuriusNativeCompiler` | `CuriusNativeInstructionSet` | Result |
| :- | :- | :- |
| `Msvc` (or empty) | empty, `x86-64` | the default build |
| `Msvc` | `x86-64-v3`, `x86-64-v4` | error: the level needs `ClangCl` |
| `ClangCl` | empty, `x86-64-v3` | built for x86-64-v3 (AVX2, FMA, BMI1, BMI2, LZCNT, MOVBE), CPU check on load |
| `ClangCl` | `x86-64-v4` | built for x86-64-v4 (AVX-512 F, BW, CD, DQ, VL), CPU check on load |
| `ClangCl` | `x86-64` | built for the baseline, no CPU check |
| `ClangCl` with `CuriusMultiTarget` | any | error: clang-cl builds x64 only |
| `ClangCl` with `CuriusNativeSanitizers` | any | error: build the sanitized variant with `Msvc` |

A value that is not in the list (`Gcc`, `v2`) is an error on every operating system. A valid value is ignored on Linux and macOS, where the native module is always built by GCC or Clang: `CuriusNativeCompiler=ClangCl` there gives warning `CURI5009` and builds the default module, and `CuriusNativeInstructionSet` has no effect.

`CuriusClangClPath` names `clang-cl.exe`; when it is set it is the only place searched. Otherwise the build looks in `%ProgramFiles%\LLVM\bin` (LLVM for Windows, `winget install LLVM.LLVM`), then in the "C++ Clang Compiler for Windows" component of Visual Studio. `PATH` is not searched. A usable install has `bin\clang-cl.exe`, `bin\libomp.dll` and `lib\libomp.lib`. The build does not read the configuration file of the installation (`clang-cl.cfg`), so the target and the flags do not depend on it. `CuriusNativeCompiler` and `CuriusNativeInstructionSet` are properties of the build, not arguments of an API: they give up no check and no result, so the opt-out form of the [semantics charter](../01_language/06_semantics.md) does not apply.

| Code | Severity | Meaning |
| :- | :- | :- |
| `CURI5007` | error | `CuriusNativeCompiler=ClangCl`, but no usable clang-cl was found; the message lists each place probed and why it was rejected. Also when the installed Visual Studio needs a newer Clang (error `STL1000`): update LLVM |
| `CURI5008` | warning | clang-cl needs Visual Studio (`vswhere.exe`, `vcvarsall.bat`), which was not found; native kernel compilation is skipped and execution falls back to the managed C# runner |
| `CURI5009` | warning | `CuriusNativeCompiler=ClangCl` on a non-Windows build; the GCC/Clang toolchain is used |

clang-cl uses LLVM's OpenMP runtime, not `vcomp140.dll`. The build copies `libomp.dll` next to the native module (the output folder, so a `ProjectReference` consumer gets it too), and `dotnet publish` writes it once for all projects built with the same LLVM; projects built with two LLVM installations stop the publish with `NETSDK1152`. A different `libomp.dll` that the process loaded earlier (another LLVM, or a package such as PyTorch) is used in its place; with Intel's OpenMP runtime in the same process, `OMP: Error #15` can stop the process. `libomp.dll` is not signed with the Curius key. Use one compiler for all projects of an application: two OpenMP runtimes in one process each start their own thread pool.

A module built above the baseline checks the CPU twice. The managed loader (`CpuKernelLoader`) reads the level from the `.gsisa` section of the module and, before it loads the module, compares it with CPUID and the XSAVE state the OS enabled; a CPU that lacks a feature gets a `PlatformNotSupportedException` that names the features and the property to change. The module itself has a DLL entry point that makes the same check before the C runtime starts, so a load that bypasses the managed loader fails with `ERROR_DLL_INIT_FAILED` instead of running an illegal instruction.

The native compile of the generated C++ takes about three times as long with clang-cl as with MSVC (measured on the generated sources of the test project: 41 s against 127 s of compiler time in total, 3.3 times on four parallel compiles). The choice of level changes the time by about 2 percent. The default stays MSVC, so a default build is not slower.

### 1.5.7 Endless Loops in the GCC / Clang Native Build

C# defines a loop that never ends, and a kernel may contain one. C++ lets the compiler assume that a loop without I/O, volatile or atomic accesses ends, even when it writes memory. At `-O2` g++ and clang++ delete such a loop or everything that leads to it. `GccClangToolchain` therefore passes `-fno-finite-loops`, so the native build keeps the loop as C# defines it.

```csharp
uint x = seed[0] | 1u; // x stays odd
while (x != 0u) { x = (x * 5u) | 1u; } // ✅ Kept in the native build: the thread never leaves the loop
```

The option is documented from GCC 10 and Clang 12, and an older compiler stops the build on an unknown option. The toolchain reads the version line of `--version` and leaves the option out for GCC before 10 and Clang before 12, so such a compiler may still delete an endless loop. A line without a readable version is taken as a new compiler.

With the option, Clang may no longer vectorize or unroll a loop whose counter may wrap past its limit and never end, such as `i <= n; i++` with `n` equal to `int.MaxValue`, or `i < n; i += 2`. Clang 18 does not vectorize the first one; Clang 23 does, behind a run-time check. The common form `i < n; i++` keeps its speed.

## 1.6 Expression Lowering (IIFE)

To support expressive C# syntax like `switch` expressions, tuple swaps `(a,b) = (b,a)`, and null-coalescing `??` without incurring managed heap allocations or breaking C++ structural constraints, the transpiler employs **Immediately Invoked Function Expressions (IIFE)**.

When the transpiler encounters these nodes in the Roslyn AST, it lowers them into inline C++ lambda closures:

```cpp
// Execution Context: Generated C++ (GPU)
// C# switch expression lowered to C++ IIFE
output = [&]() {
    switch(val) {
        case 1: return 3.14f;
        default: return -1.0f;
    }
}();
```

### 1.6.1 Evaluation Order Sequences

The same lambda keeps the C# order of evaluation where C++ does not (binary operands, the target and the value of an
assignment; call arguments use the braced list below). `EvaluationOrder` decides from what each operand reads and writes (`ExpressionEffects`; a
call by what its callee writes, `DeviceFunctionEffects`) whether two operands interfere, and only then stores them in
temporaries, up to the last one that interferes:

```cpp
// Execution Context: Generated C++ (GPU)
// C#: a[i] = Next(ref i);   C++17 would evaluate Next(&i) before a[i]
([&]() {
auto __curius_seq_0 = a;
auto __curius_seq_1 = i;
int __curius_seq_2 = Next(&i);
return __curius_array_at(__curius_seq_0, __curius_seq_1, <site>) = __curius_seq_2;
}());
```

The arguments of a call are evaluated in a braced list, which C++17 evaluates from left to right, and passed to the
function by a lambda. The list keeps each argument as the call would write it, and the temporaries of an argument live
until the end of the full expression. A function that returns one of them by reference can therefore be read by the
enclosing call:

```cpp
// Execution Context: Generated C++ (GPU)
// C#: Plus(in MaxOf(i + 1, i++), 3)   MaxOf returns one of its in parameters by reference
Plus(&(__curius_args{__curius_temp_address<int>(i + 1), __curius_temp_address<int>(i++)}
    .call([&](auto&& __curius_seq_0, auto&& __curius_seq_1) -> decltype(auto) {
        return MaxOf(__curius_seq_0,__curius_seq_1); })), 3);
```

The element of a simple assignment is stored through the array and the index in temporaries: C# checks the element
(null, bounds) when it stores the value, after the right side (C# spec §12.21.2, and the CLR for an element of every
type, a struct included), so it is not bound before the right side is evaluated.

A check that may throw (`ExpressionTraps`: the null check of an array read, an integer division, a checked operation,
the value of a `Nullable<T>`, a call) interferes with a write to memory in another operand
(`ExpressionEffects.ThrowInterferesWith`): C# decides whether the write is made before the exception. A check never
interferes with a read, or with a write to a local, which ends with the thread that throws (a kernel has no `try`):

```cpp
// Execution Context: Generated C++ (CPU)
// C#: o[0] = Bump(o) + a.Length;   MSVC would check a before it calls Bump
([&]() {
auto __curius_seq_0 = Bump(o);
auto __curius_seq_1 = __curius_array_ref(a, <site>).length;
return __curius_add_i32(__curius_seq_0,__curius_seq_1);
}());
```

## 1.7 Device Code Across Assemblies (`[assembly: GpuDeviceExport]`)

A kernel can call a `[GpuDeviceFunction]` of a referenced assembly and use its structs (with constructors, computed properties, and `Dispose`). The native module still compiles as one translation unit so nvcc and the host C++ compiler can inline across assembly boundaries.

| Side / Aspect | Mechanism |
| :--- | :--- |
| **Library side** | Emits one `[assembly: GpuDeviceExport(...)]` per device function and struct in `CuriusSharedDeviceExports.g.cs`, storing CUDA and C++ text, referenced and defined global names (`__curius_ctor_*`), and consumer analysis facts (barrier suspension, block barriers, parallel execution / CURI0035, dynamic shared memory, write effects). Structs not recorded by any Curius assembly (e.g., `Kassyi.Curius.Core` vectors) remain inline under their include guards. |
| **Consumer side** | Reads records from assembly metadata (zero file I/O), traverses referenced `__curius_fn_` / `__curius_ty_` / `__curius_ctor_` names, and emits only reachable declarations, structs, `Dispose` definitions, and bodies before local device code (placing suspending callees before callers on CPU dialects). |
| **Versioning** | Each record carries a hash of the preludes, `InternalNames.yml`, and record format. Records from another Curius version or failed dialect transpilations are skipped. |
| **Diagnostics** | Unimportable transitive uses report at the call/use site: missing record ([CURI0088](../03_bcl_api/diagnostics/CURI0088.md)), version mismatch or dialect failure ([CURI0089](../03_bcl_api/diagnostics/CURI0089.md)), duplicate C++ name across assemblies ([CURI0090](../03_bcl_api/diagnostics/CURI0090.md)), or cross-assembly iterator ([CURI0003](../03_bcl_api/diagnostics/CURI0003.md)). |

For the managed fallback, the library emits a managed state machine for each suspending function. It goes in the declaring `partial` class, with the function's accessibility (`public` if all enclosing types are `public`, else `internal`). If the frame holds a `private` nested type, the frame stays `private`. The library then exports `__curius_number_frame_` and `__curius_enter_` entry points (`PrivateManagedFrame`), which let consumers hold the frame as `object?`.

A state machine is omitted if a containing type is non-`partial`, a file-local type appears in the body or frame, or a suspending callee lacks one. Consumers that need it then report [CURI0089](../03_bcl_api/diagnostics/CURI0089.md). Non-suspending functions that expand an operator macro emit `__curius_managed_{path}` (`ManagedVersion`) for managed callers.

## 1.8 Build Properties (`CuriusCheckedBuild`)

The MSBuild property `<CuriusCheckedBuild>true</CuriusCheckedBuild>` configures the transpiler and launcher stubs for synchronized device assertion and exception checking.

In checked builds, the CUDA launcher synchronizes right after launch. It calls `LaunchErrorRecords.SynchronizeAndThrowIfLaunchError(hStream, epoch)` to synchronize the stream and throw any device error as a .NET exception before returning.

During CUDA graph capture, the launch has not executed while the stream is capturing. So the launcher neither synchronizes nor reads a record; replay errors throw on post-graph synchronization (as in release builds). Owned launch epochs are only acquired outside capture, so only launches without one query `cuStreamIsCapturing`.

The compiler defines `#define CURIUS_CHECKED 1` at the beginning of the emitted native module prelude. This enables device-side bounds checks and assertions.

Some prelude headers are added on demand. A type of the base class library that only some modules use (a `string`, held as a view of UTF-16 code units) is defined in its own header. The header is appended to the prelude of a module only when the module's device code names that type. A module that does not use it compiles not one byte more.

The device error channel (#729) and issue #716 divide the work. The device error channel provides the core runtime exception channel, slot recording, block coordinate decoding, error site registration, and standard .NET exception mapping plumbing. Issue #716 builds upon this foundation by adding comprehensive device-side invariant assertions and structured bounds diagnostics across standard library math and collection primitives.

## See also

### Language Specification

- [1. Language Specification](../01_language/00_index.md)
- [1. Foundation and Domain](../01_language/01_introduction.md)

### Architecture

- [2. Compiler and Runtime Architecture](00_index.md)
- [8. Comprehensive Example](03_comprehensive_example.md)
