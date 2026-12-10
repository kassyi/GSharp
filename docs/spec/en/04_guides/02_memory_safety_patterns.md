---
title: "11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This specification defines the complete matrix of C# memory management patterns (ownership, lifecycle, disposal, and unsafe escape hatches) enforce..."
---

# 11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)

---

## 11.1 Overview & Core Principles

This specification defines the complete matrix of C# memory management patterns (ownership, lifecycle, disposal, and unsafe escape hatches) enforced by G#.

By encoding these rules into Roslyn Diagnostic Analyzers (`DisposableOwnershipAnalyzer` and `LocalDisposableOwnershipAnalyzer`), G# reports VRAM leaks at compile time, without requiring a garbage collector on the GPU. The cases the analyzers do not track yet are marked **Not Tracked** below (Layer 5).

### 11.1.1 Strict Ownership Model

Standard C# struggles to enforce strict ownership rules for injected `IDisposable` dependencies (e.g., via constructor injection). If a class receives a `GpuWorkspace`, should it dispose it? Or will the caller dispose it? This ambiguity leads to either memory leaks (missed `.Dispose()`) or double-dispose bugs (both caller and receiver calling `.Dispose()`).

To solve this, G# implements a **Strict Ownership Model** applied strictly to `IDisposable` resources. A resource is either borrowed or moved.

**Borrowing** is the default. When an `IDisposable` resource is passed into a method or constructor, it is borrowed, and the receiving class _must not_ call `.Dispose()`. If it does, the analyzer reports `GSH0027` (Double-dispose hazard). Holding a borrowed resource does not require the receiving class to implement `IDisposable` (`GSH0020` is suppressed).

```csharp
// Example: Borrowing
// GpuBigIntLeafExpression does NOT need to implement IDisposable because `value` is borrowed.
public class GpuBigIntLeafExpression(GpuBigInt value) : IGpuBigIntExpression
{
    // ❌ ERROR (GSH0027): Calling value.Dispose() here would cause a double-dispose hazard.
}
```

**Moving** (ownership transfer) needs `[TakesOwnership]` on the parameter. Use it when ownership must be transferred, for example in factories and context wrappers. This explicit contract says that the caller gives up control and the receiving class is now the sole owner.

The analyzer then enforces two rules on the receiving class. It _must_ implement `IDisposable` (`GSH0020`), and it _must_ explicitly call `.Dispose()` on that resource in its own `Dispose()` method (`GSH0022`, `UndisposedGpuScope`). Note that `GSH0021` is obsolete and disabled by default.

```csharp
// Execution Context: Host (CPU)
// Example: Moving / Ownership Transfer
// GpuBigInt MUST implement IDisposable because it takes ownership of `value`.
public readonly struct GpuBigInt([TakesOwnership] GpuBigUInt value, bool isNegative) : IDisposable
{
    // ❌ ERROR (GSH0022) if Dispose is missing or doesn't dispose `value`.
    // Note: Dispose() is only invoked on the Host side.
    public void Dispose()
    {
        value.Dispose(); // ✅ REQUIRED
    }
}
```

This mental model brings compile-time memory safety guarantees to C# without requiring a garbage collector on the GPU.

> [!TIP]
> **What does `[TakesOwnership]` apply to?**
> The analyzer strictly triggers on the `IDisposable` interface.
>
> Value types count too. If a `struct` implements `IDisposable` (e.g., `GpuBigUInt`), `[TakesOwnership]` works perfectly and enforces the ownership rules.
>
> The analyzer completely ignores types that do _not_ implement `IDisposable`, like `int`, `float`, or raw pointers `void*`. Adding `[TakesOwnership]` to a raw pointer is meaningless. Pointers must be managed manually in `unsafe` blocks (see Layer 7).

---

## 11.2 Layer 1: Local Variable Scope (Stack / Method Level)

Lifecycle of resources allocated and scoped within a single method execution.

| Pattern | Code Example | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Discarded Allocation** | `new GpuWorkspace(1024);` | ❌ **Error (`GSH0067`)**: Immediate leak. Instantiated without binding or scope management. |
| **Undisposed Local** | `var ctx = new GpuWorkspace(1024);` | ❌ **Error (`GSH0068`)**: Local variable leaves scope without invoking `Dispose()`. |
| **Scoped Disposal (Standard)** | `using var ctx = new GpuWorkspace(1024);` | ✅ **OK**: Guaranteed automatic disposal upon scope exit. |
| **Explicit Manual Disposal** | `var ctx = ...; ctx.Dispose();` | ✅ **OK**: Satisfies disposal criteria (Warning may suggest `using` preference). |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// ❌ Error: Immediate leak. Instantiated without binding or scope management.
new GpuWorkspace(1024);

// ❌ Error: Local variable leaves scope without invoking `Dispose()`.
void BadScope() {
    var ctx = new GpuWorkspace(1024);
} // ctx leaks here

// ✅ OK: Guaranteed automatic disposal upon scope exit.
void GoodScope() {
    using var ctx = new GpuWorkspace(1024);
}

// ✅ OK: Satisfies disposal criteria (Warning may suggest `using` preference).
void ManualScope() {
    var ctx = new GpuWorkspace(1024);
    ctx.Dispose();
}
```

> [!NOTE]
> **Limits of the Layer 1 check.** The check is not flow-sensitive: one `Dispose()` (or `using`) anywhere in the method satisfies it, so a disposal that only some paths reach is not reported. It tracks only resources created in place with `new` (a discarded `new` expression, or a local initialized with one), not a local assigned later, nor a discarded call result. A local that is returned, assigned, captured by a lambda, passed to a constructor (`new T(..., ctx, ...)`, following Roslyn CA2000 `dispose_ownership_transfer_at_constructor`), or passed to a `[TakesOwnership]` / `ref` / `out` parameter counts as moved (Layer 2). See [GSH0067](../03_bcl_api/diagnostics/GSH0067.md) and [GSH0068](../03_bcl_api/diagnostics/GSH0068.md).

---

## 11.3 Layer 2: Ownership Transfer (Outward Propagation)

Patterns where the allocating method does not dispose of the resource, but cleanly transfers ownership responsibility to the caller or downstream consumer.

| Pattern | Code Example | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Return Value Transfer** | `return new GpuWorkspace(1024);` | ✅ **OK**: Ownership propagates to the caller. The call-site variable is now subject to Layer 1 validation. |
| **Output Parameter (`out`)** | `out var ctx = new GpuWorkspace(1024);` | ✅ **OK**: Ownership propagates to the caller's target variable. |
| **Deferred Enumeration (`yield`)** | `yield return new GpuWorkspace(1024);` | ✅ **OK**: Ownership transfers to the `IEnumerable` consumer. The consumer must explicitly dispose the yielded items. |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// ✅ OK: Ownership propagates to the caller. The call-site variable is now subject to Layer 1 validation.
public GpuWorkspace CreateContext() {
    return new GpuWorkspace(1024);
}

// ✅ OK: Ownership propagates to the caller's target variable.
public void TryCreate(out GpuWorkspace ctx) {
    ctx = new GpuWorkspace(1024);
}

// ✅ OK: Ownership transfers to the `IEnumerable` consumer. The consumer must explicitly dispose the yielded items.
public IEnumerable<GpuWorkspace> GenerateContexts() {
    yield return new GpuWorkspace(1024);
}
public void ConsumeContexts() {
    foreach (var ctx in GenerateContexts()) {
        using (ctx) { 
            // use ctx 
        }
    }
}
```

---

## 11.4 Layer 3: Class Fields & Member Lifecycles (Object-Level Synchronization)

Patterns where resources are retained as class fields and their lifecycle is tied to the containing object's lifetime.

| Pattern | Code Example & Preconditions | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Missing `IDisposable` on Class** | `class A { GpuWorkspace _c = new(); }` | ❌ **Error (GSH0020)**: Class `A` holds a disposable GPU resource but does not implement `IDisposable`. |
| **Undisposed Field in `Dispose()`** | `class A : IDisposable { GpuWorkspace _c = new(); public void Dispose() { } }` | ❌ **Error (GSH0022)**: The `Dispose()` method must explicitly invoke `.Dispose()` on the owned `IGpuResourceScope` (note: `GSH0021` is obsolete/disabled). |
| **Clean Chained Disposal** | `class A : IDisposable { ... public void Dispose() { _c.Dispose(); } }` | ✅ **OK**: Layer 3 validation passed. Resource lifecycle is safely chained. |
| **Unsafe Field Overwrite** | `_c = new GpuWorkspace(1024);` (Reassignment) | ❌ **Antipattern**: Reassigning an owned field without prior disposal leaks the previous instance (note: `GSH0022` is `UndisposedGpuScope` in `Dispose()`, not field reassignment). |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// ❌ Error (GSH0020): Class `A` holds a disposable GPU resource but does not implement `IDisposable`.
class A {
    GpuWorkspace _c = new GpuWorkspace(1024);
}

// ❌ Error (GSH0022): The Dispose() method must explicitly invoke .Dispose() on the owned
// IGpuResourceScope '_c' (GSH0021 is obsolete).
class B : IDisposable {
    GpuWorkspace _c = new GpuWorkspace(1024);
    public void Dispose() { }
}

// ✅ OK: Layer 3 validation passed. Resource lifecycle is safely chained.
class C : IDisposable {
    GpuWorkspace _c = new GpuWorkspace(1024);
    public void Dispose() {
        _c.Dispose();
    }
}

// ❌ Antipattern: Reassigning an owned field without prior disposal leaks the previous instance.
class D : IDisposable {
    GpuWorkspace _c = new GpuWorkspace(1024);
    public void Reassign() {
        _c = new GpuWorkspace(1024);
    }
    public void Dispose() { _c.Dispose(); }
}
```

---

## 11.5 Layer 4: Dependency Injection & Borrowing (Inward Handover)

Patterns where an existing resource is injected from the outside. Distinguishes between **Borrowing** and **Ownership Acquisition**.

| Pattern | Code Example | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Standard Injection (Borrowing)** | `public A(GpuWorkspace c) { _c = c; }` | **Default: Borrowed**: Class `A` does not own `_c`. Calling `_c.Dispose()` inside `A.Dispose()` is flagged as a double-dispose hazard. |
| **Explicit Ownership Transfer** | `public A([TakesOwnership] GpuWorkspace c)` | ✅ **OK**: Explicit attribute transfers ownership. Class `A` is now required to dispose of `_c` in its `Dispose()` implementation. |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// Default (Borrowed): Class `A` does not own `_c`.
// Calling `_c.Dispose()` inside `A.Dispose()` is flagged as a double-dispose hazard.
public class A(GpuWorkspace c) {
    private readonly GpuWorkspace _c = c;
}

// ✅ OK: Explicit attribute transfers ownership.
// Class `B` is now required to dispose of `_c` in its `Dispose()` implementation.
public class B([TakesOwnership] GpuWorkspace c) : IDisposable {
    private readonly GpuWorkspace _c = c;
    public void Dispose() => _c.Dispose();
}
```

---

## 11.6 Layer 5: Collections & Multi-Resource Management (List, Array, Dictionary)

Aggregation of multiple disposable GPU instances.

| Pattern | Code Example | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Collection Ingestion** | `var list = new List<GpuWorkspace>(); list.Add(new GpuWorkspace(1024));` | **Not Tracked**: Collection element ownership is not currently tracked by the analyzer. |
| **Manual Loop Disposal** | `foreach (var c in list) c.Dispose();` | ✅ **Required**: The developer must manually ensure exhaustive traversal and disposal. |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// Not Tracked: Collection element ownership is not currently tracked by the analyzer.
var list = new List<GpuWorkspace>();
list.Add(new GpuWorkspace(1024));

// ✅ Required: The developer must manually ensure exhaustive traversal and disposal.
class SafeContainer : IDisposable {
    List<GpuWorkspace> _list = new();
    public void Dispose() {
        foreach (var c in _list) c.Dispose();
    }
}
```

---

## 11.7 Layer 6: Constructor Exception Safety (Partial Allocation Leaks)

Handling partial failures during object initialization when multiple resources are allocated.

| Pattern | Code Example | Analyzer Evaluation & Diagnostics |
| :--- | :--- | :--- |
| **Unguarded Multi-Allocation** | `_c1 = new GpuWorkspace(1024); _c2 = new GpuWorkspace(1024); /* If _c2 throws, _c1 leaks */` | ❌ **Error**: Multiple allocations in a constructor must be wrapped in `try { ... } catch { _c1?.Dispose(); throw; }`. |
| **Safe Factory Pattern** | `public static A Create() { ... }` | ✅ **OK**: Preferred architecture. Assembles resources within a protected `using`/`try` scope before constructing `A`. |

**Code Examples:**

```csharp
// Execution Context: Host (CPU)

// ❌ Error: Multiple allocations in a constructor can leak if one throws.
class UnsafeAlloc : IDisposable {
    GpuWorkspace _c1, _c2;
    public UnsafeAlloc() {
        _c1 = new GpuWorkspace(1024);
        _c2 = new GpuWorkspace(1024); // If this throws, _c1 is permanently leaked
    }
    public void Dispose() { _c1.Dispose(); _c2.Dispose(); }
}

// ✅ OK: Preferred architecture using a Safe Factory Pattern.
class SafeAlloc : IDisposable {
    GpuWorkspace _c1, _c2;
    private SafeAlloc([TakesOwnership] GpuWorkspace c1, [TakesOwnership] GpuWorkspace c2) {
        _c1 = c1; _c2 = c2;
    }
    public static SafeAlloc Create() {
        var c1 = new GpuWorkspace(1024);
        try {
            var c2 = new GpuWorkspace(1024);
            return new SafeAlloc(c1, c2); // Transfer ownership
        } catch {
            c1.Dispose(); // Clean up if c2 allocation fails
            throw;
        }
    }
    public void Dispose() { _c1.Dispose(); _c2.Dispose(); }
}
```

---

## 11.8 Layer 7: Unsafe Contexts & Escape Hatches (Privileged Unmanaged Operations)

Honoring C#'s foundational philosophy: **"Safe by default, explicitly bounded in `unsafe` blocks for low-level systems programming."**

| Pattern | Code Example | Analyzer Evaluation & Transpilation Behavior |
| :--- | :--- | :--- |
| **Unbounded Pointer Operation** | `int* ptr = ...;` (Without `unsafe` block) | ❌ **C# Compile Error**: Prohibited by standard C# language semantics. |
| **Stack Allocation (`stackalloc`)** | `unsafe { int* p = stackalloc int[10]; }` | ✅ **OK (No Warning)**: The storage is a C++ local array declared before the statement (`int __gsharp_stackalloc_1[10];`), and `p` points to it after it is zero-filled, as C# does. Reclaimed on scope exit; keeping `p` beyond the scope is GSH0091. |
| **Memory Pinning (`fixed`)** | `unsafe { fixed (byte* p = arr) { ... } }` | ✅ **OK (No Warning)**: GC pinning and unpinning are scoped to the block. Fully safe. |
| **Dynamic Device-side Allocation** | `unsafe { void* p = Gpu.Unsafe.Malloc(sz); }` | **Warning (GSH0029)**: Emits a compiler warning: _"Manual unmanaged memory allocation detected. Ensure corresponding Free is called."_ Preserves developer freedom for advanced kernel development. |

**Code Examples:**

```csharp
// Execution Context: G# Kernel (GPU)

// ❌ C# Compile Error: Prohibited by standard C# language semantics.
int* ptr = ...;

// ✅ OK (No Warning): The storage is a C++ local array declared before the statement, zero-filled as in C#.
// Reclaimed on scope exit.
unsafe {
    int* p = stackalloc int[10];
}

// ✅ OK (No Warning): GC pinning and unpinning are scoped to the block. Fully safe.
unsafe {
    fixed (byte* p = arr) {
        // Use p safely
    }
}

// Warning (GSH0029): Emits a compiler warning: "Manual unmanaged memory allocation detected."
// Preserves developer freedom for advanced kernel development but requires manual Gpu.Unsafe.Free().
// Malloc(int size) returns a void*; Free(void* ptr) releases it.
unsafe {
    void* p = Gpu.Unsafe.Malloc(sz);
    // ... use p ...
    Gpu.Unsafe.Free(p);
}
```

---

## 11.9 Conclusion: Absolute Safety Harmonized with Developer Freedom

G# implements these 7 layers as static Roslyn Diagnostic Analyzers. In standard code, they catch human-error VRAM leaks at compile time, except the cases marked Not Tracked. In advanced systems code, explicit `unsafe` scopes preserve the full expressiveness and power of low-level GPU programming.

This achieves a memory management architecture that brings C#'s expressive ergonomics and safety directly to bare-metal CUDA execution.

## See also




### Getting Started

- [0. Getting Started with G# (GSharp)](../00_getting_started/00_index.md)
- [2. The Mental Model & Safety Net](../00_getting_started/02_mental_model.md)

### BCL API > Attributes

- [Attributes](../03_bcl_api/attributes/00_index.md)
- [Kassyi.GSharp.Core: TakesOwnershipAttribute class](../03_bcl_api/attributes/TakesOwnershipAttribute.md)

### BCL API > Memory

- [Memory Management](../03_bcl_api/memory/00_index.md)
- [SharedMemory<T> Struct (G#)](../03_bcl_api/memory/SharedMemory.md)

