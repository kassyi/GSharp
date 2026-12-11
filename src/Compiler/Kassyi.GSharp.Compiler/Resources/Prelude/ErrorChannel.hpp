// --- Runtime Error Channel (CPU Dialect) ---
inline thread_local uint3 threadIdx;
inline thread_local uint3 blockIdx;
inline thread_local dim3 blockDim;
inline thread_local dim3 gridDim;

// GSharpErrorCode and __gsharp_trap are declared in Types.hpp so GSharpArray<T>::CopyTo can report Argument errors.

struct GSharpErrorSlot {
    std::atomic<int32_t> code{0};
    uint32_t site_id{0};
    uint32_t thread_linear{0};
    uint32_t block_x{0};
    uint32_t block_yz{0};
    const char* message{nullptr};
    // The first report's message, copied: a message formatted at run time (with the place and the values) does not
    // outlive the function that formats it. Reset keeps the text, so a message just consumed stays readable. The text is
    // UTF-8 (the host reads it so); a longer message is cut before the character that does not fit, never inside one.
    // 512 bytes hold the longest message of the prelude (a missing shuffle lane, with its place and hint)
    char text[512]{};

    static inline thread_local const GSharpErrorSlot* current_launch_slot = nullptr;

    inline GSharpErrorSlot() noexcept {
        current_launch_slot = this;
    }

    inline ~GSharpErrorSlot() noexcept {
        if (current_launch_slot == this) {
            current_launch_slot = nullptr;
        }
    }

    inline void Reset() noexcept {
        site_id = 0;
        thread_linear = 0;
        block_x = 0;
        block_yz = 0;
        message = nullptr;
        current_launch_slot = nullptr;
        code.store(0, std::memory_order_release);
    }

    inline bool HasError() const noexcept {
        return code.load(std::memory_order_acquire) != 0;
    }

    inline void CaptureCoordinates() noexcept {
        thread_linear = (threadIdx.x & 0x3FFu) | ((threadIdx.y & 0x3FFu) << 10) | ((threadIdx.z & 0x3FFu) << 20);
        block_x = blockIdx.x;
        block_yz = (blockIdx.y & 0xFFFFu) | ((blockIdx.z & 0xFFFFu) << 16);
    }

    // Records the error when the slot has none yet (the first report of a launch wins); true when it did
    inline bool Report(GSharpErrorCode errCode, const char* msg, uint32_t siteId = 0) noexcept {
        int32_t expected = 0;
        if (!code.compare_exchange_strong(expected, static_cast<int32_t>(errCode),
                                          std::memory_order_acq_rel,
                                          std::memory_order_relaxed)) {
            return false;
        }
        if (current_launch_slot != nullptr && current_launch_slot != this && current_launch_slot->HasError()) {
            site_id = current_launch_slot->site_id;
            thread_linear = current_launch_slot->thread_linear;
            block_x = current_launch_slot->block_x;
            block_yz = current_launch_slot->block_yz;
        } else {
            site_id = siteId;
            CaptureCoordinates();
        }
        CopyMessage(msg);
        return true;
    }

    // Records the error with the given coordinates instead of those of the calling thread, when the slot has none yet. For
    // a report that the launcher makes about a block after the blocks ran: the calling thread then is whichever thread
    // ran last, and its coordinates would name another block than the message does
    inline bool ReportAt(GSharpErrorCode errCode, const char* msg, uint32_t tx, uint32_t ty, uint32_t tz,
                         uint32_t bx, uint32_t by, uint32_t bz) noexcept {
        int32_t expected = 0;
        if (!code.compare_exchange_strong(expected, static_cast<int32_t>(errCode),
                                          std::memory_order_acq_rel,
                                          std::memory_order_relaxed)) {
            return false;
        }
        site_id = 0;
        thread_linear = (tx & 0x3FFu) | ((ty & 0x3FFu) << 10) | ((tz & 0x3FFu) << 20);
        block_x = bx;
        block_yz = (by & 0xFFFFu) | ((bz & 0xFFFFu) << 16);
        CopyMessage(msg);
        return true;
    }

    // Replaces the error that the calling thread reported before: the failure of a Dispose that runs while an earlier
    // failure of the same thread leaves the using, as C# replaces the exception (__gsharp_using_enter)
    inline void Replace(GSharpErrorCode errCode, const char* msg, uint32_t siteId) noexcept {
        site_id = siteId;
        CaptureCoordinates();
        CopyMessage(msg);
        code.store(static_cast<int32_t>(errCode), std::memory_order_release);
    }

private:
    inline void CopyMessage(const char* msg) noexcept {
        if (msg == nullptr) {
            message = nullptr;
            return;
        }
        size_t length = std::strlen(msg);
        if (length >= sizeof(text)) {
            length = sizeof(text) - 1;
            // msg[length] is the first byte left out; while it continues a UTF-8 character, leave that character out
            while (length > 0 && (static_cast<unsigned char>(msg[length]) & 0xC0u) == 0x80u) {
                --length;
            }
        }
        std::memcpy(text, msg, length);
        text[length] = '\0';
        message = text;
    }
};

inline thread_local GSharpErrorSlot __gsharp_host_last_error;
inline thread_local GSharpErrorSlot* __gsharp_active_error_slot = nullptr;

extern "C" __declspec(dllexport) GSHARP_EXPORT_INLINE int32_t __gsharp_consume_last_error(const char** outMessage) {
    int32_t c = __gsharp_host_last_error.code.load(std::memory_order_acquire);
    if (c != 0) {
        if (outMessage != nullptr) {
            *outMessage = __gsharp_host_last_error.message;
        }
        __gsharp_host_last_error.Reset();
    }
    return c;
}

extern "C" __declspec(dllexport) GSHARP_EXPORT_INLINE int32_t __gsharp_consume_last_error_details(
    const char** outMessage,
    uint32_t* outSiteId,
    uint32_t* outThreadLinear,
    uint32_t* outBlockX,
    uint32_t* outBlockYZ) {
    int32_t c = __gsharp_host_last_error.code.load(std::memory_order_acquire);
    if (c != 0) {
        if (outMessage != nullptr) {
            *outMessage = __gsharp_host_last_error.message;
        }
        if (outSiteId != nullptr) {
            *outSiteId = __gsharp_host_last_error.site_id;
        }
        if (outThreadLinear != nullptr) {
            *outThreadLinear = __gsharp_host_last_error.thread_linear;
        }
        if (outBlockX != nullptr) {
            *outBlockX = __gsharp_host_last_error.block_x;
        }
        if (outBlockYZ != nullptr) {
            *outBlockYZ = __gsharp_host_last_error.block_yz;
        }
        __gsharp_host_last_error.Reset();
    }
    return c;
}

// Thrown by a failed check (__gsharp_trap and the functions below) to end the kernel step of the calling thread there,
// as the thread of the GPU exits: the launcher catches it around the step, and the thread does not run again while the
// other threads of the launch run on. The failure was recorded before the throw
struct __gsharp_step_abort {};

// The depth of the comparisons of MemoryExtensions.Sort that the thread is running (Sort.hpp).
inline thread_local int __gsharp_sort_compare_depth = 0;
// Whether the last failure the calling OpenMP thread recorded is the one its launch reports: a using that disposes its
// resource while a failure leaves the using (__gsharp_using_enter) reads it
inline thread_local bool __gsharp_failure_reported = false;
// Set while such a Dispose runs after a failure of this thread that its launch reports: a failure of the Dispose then
// replaces it, as C# replaces the exception
inline thread_local bool __gsharp_failure_replaces = false;

// Records a failure of the calling thread into the slot of its launch (the host slot outside a launch). The first
// failure of a launch wins across OpenMP threads; the managed launch wrapper inspects the slot and throws.
inline void __gsharp_record_failure(GSharpErrorCode code, const char* message, uint32_t site_id) noexcept
{
    GSharpErrorSlot& slot =
        __gsharp_active_error_slot != nullptr ? *__gsharp_active_error_slot : __gsharp_host_last_error;
    if (__gsharp_failure_replaces) {
        slot.Replace(code, message, site_id);
        return;
    }
    __gsharp_failure_reported = slot.Report(code, message, site_id);
}

// [WHY] .NET wraps an exception thrown by the comparison of a sort: IndexOutOfRangeException becomes ArgumentException
// (the comparer is inconsistent) and any other InvalidOperationException (ArraySortHelper.Sort).
inline void __gsharp_translate_sort_failure(GSharpErrorCode& code, const char*& message) noexcept
{
    if (__gsharp_sort_compare_depth <= 0) {
        return;
    }
    if (code == GSharpErrorCode::IndexOutOfRange) {
        code = GSharpErrorCode::Argument;
        message = "Unable to sort because the IComparer.Compare() method returns inconsistent results.";
    } else {
        code = GSharpErrorCode::InvalidOperation;
        message = "Failed to compare two elements in the array.";
    }
}

// A construct the CPU dialect cannot execute (e.g. Gpu.InlinePtx): fails with NotSupportedException
[[noreturn]] __GSHARP_COLD inline void __gsharp_unsupported(const char* message)
{
    __gsharp_record_failure(GSharpErrorCode::NotSupported, message, 0u);
    throw __gsharp_step_abort{};
}

// A failed check (e.g. an empty sequence or an index out of range in StackLinq): records the failure and ends the step.
// Declared in Types.hpp, so that GSharpArray<T> can report its argument errors.
[[noreturn]] __GSHARP_COLD inline void __gsharp_trap(GSharpErrorCode code, const char* message)
{
    __gsharp_translate_sort_failure(code, message);
    __gsharp_record_failure(code, message, 0u);
    throw __gsharp_step_abort{};
}

// The same, with the place of the check in the kernel's error site table
[[noreturn]] __GSHARP_COLD inline void __gsharp_trap_site(GSharpErrorCode code, uint32_t site_id)
{
    const char* message = nullptr;
    __gsharp_translate_sort_failure(code, message);
    __gsharp_record_failure(code, message, site_id);
    throw __gsharp_step_abort{};
}

[[noreturn]] inline void __gsharp_trap(GSharpErrorCode code, uint32_t site_id)
{
    __gsharp_trap_site(code, site_id);
}

// A failure after which the step cannot go on (a shared memory placement that fails, no arm of a switch expression
// matches, a null array read). Every failed check ends the step, so this is __gsharp_trap under the name that the CUDA
// prelude shares
[[noreturn]] inline void __gsharp_trap_abort(GSharpErrorCode code, const char* message)
{
    __gsharp_trap(code, message);
}

[[noreturn]] inline void __gsharp_trap_abort(GSharpErrorCode code, uint32_t site_id)
{
    __gsharp_trap_site(code, site_id);
}

// --- The stack of the running GPU thread (a function that can call itself checks it, RecursionCycles) ---
// C# fails a call that finds the stack exhausted (StackOverflowException, which a program cannot catch); G# fails it with
// InsufficientExecutionStackException from the place of the function, as RuntimeHelpers.EnsureSufficientExecutionStack
// does, before the stack is gone.

// The lowest address that the stack of the running GPU thread may reach before a call of a recursive device function
// fails: the low end of the stack plus a margin for one more frame, its calls that do not recurse and the unwinding of
// the failure (CoreCLR keeps 128 KiB for TryEnsureSufficientExecutionStack). 0 until the calling OS thread has asked; the
// stack model sets it to the stack of each GPU thread it resumes (StackThreads.hpp)
inline thread_local uintptr_t __gsharp_stack_floor = 0;

inline uintptr_t __gsharp_stack_floor_of(uintptr_t low, uintptr_t high) noexcept
{
    const uintptr_t half = (high - low) / 2;
    return low + (half < 64u * 1024u ? half : 64u * 1024u);
}

#if defined(_WIN32)
extern "C" {
__declspec(dllimport) void __stdcall GetCurrentThreadStackLimits(unsigned long long* low, unsigned long long* high);
}
#elif defined(__linux__)
#include <pthread.h>
#endif

// The floor of the stack that the calling thread (or fiber) runs on; 1 (never reached, no check) when the platform does
// not say where the stack is
inline uintptr_t __gsharp_os_stack_floor() noexcept
{
#if defined(_WIN32)
    unsigned long long low = 0;
    unsigned long long high = 0;
    GetCurrentThreadStackLimits(&low, &high);
    return high > low ? __gsharp_stack_floor_of(static_cast<uintptr_t>(low), static_cast<uintptr_t>(high)) : 1u;
#elif defined(__linux__)
    pthread_attr_t attributes;
    if (pthread_getattr_np(pthread_self(), &attributes) != 0) {
        return 1u;
    }
    void* low = nullptr;
    size_t size = 0;
    const int result = pthread_attr_getstack(&attributes, &low, &size);
    pthread_attr_destroy(&attributes);
    if (result != 0 || size == 0) {
        return 1u;
    }
    const uintptr_t bottom = reinterpret_cast<uintptr_t>(low);
    return __gsharp_stack_floor_of(bottom, bottom + size);
#else
    return 1u;
#endif
}

[[noreturn]] __GSHARP_COLD inline void __gsharp_stack_exhausted(uint32_t site_id)
{
    __gsharp_trap_site(GSharpErrorCode::InsufficientExecutionStack, site_id);
}

[[noreturn]] __GSHARP_COLD inline void __gsharp_stack_exhausted(const char* message)
{
    __gsharp_trap(GSharpErrorCode::InsufficientExecutionStack, message);
}

// The first statement of a device function, struct member or local function that can call itself (RecursionCycles). The
// site is the error site of the function (uint32_t) or a message that names it (const char*)
template <typename TSite>
inline void __gsharp_ensure_stack_check(TSite site)
{
    uintptr_t floor = __gsharp_stack_floor;
    if (floor == 0) {
        floor = __gsharp_os_stack_floor();
        __gsharp_stack_floor = floor;
    }
    if (reinterpret_cast<uintptr_t>(__GSHARP_FRAME_ADDRESS()) < floor) {
        __gsharp_stack_exhausted(site);
    }
}

// [WHY] The check lives in a local that the function keeps until it returns, and its destructor runs after the
// recursive call. Without that, GCC and Clang at -O2 turn the recursion of `n == 0 ? 0 : 1 + F(n - 1)` (a call in tail
// position, or one followed only by an addition) into a loop: the stack never grows, the check never fails, and a
// depth that C# overflows runs to the end. The empty volatile asm in the destructor is no instruction; it only keeps
// the call from being the last thing the function does. MSVC does not make that transformation.
struct __gsharp_stack_scope {
    template <typename TSite>
    explicit __gsharp_stack_scope(TSite site)
    {
        __gsharp_ensure_stack_check(site);
    }
    __gsharp_stack_scope(const __gsharp_stack_scope&) = delete;
    __gsharp_stack_scope& operator=(const __gsharp_stack_scope&) = delete;
#if defined(__GNUC__) || defined(__clang__)
    ~__gsharp_stack_scope() { __asm__ volatile("" ::: "memory"); }
#endif
};
#define __gsharp_ensure_stack(site) __gsharp_stack_scope __gsharp_stack_scope_local(site)

// The failure path of a using on the CPU. The transpiler writes the body of a using in a try, and its catch disposes
// the resource as C# runs Dispose in a finally, then rethrows (UsingCpuEmitter):
//   catch (...) { int o = __gsharp_using_enter(); try { r.__gsharp_dispose(); } catch (...) {
//   __gsharp_using_dispose_failed(); } __gsharp_using_leave(o); throw; }
// A failure of that Dispose ends there: when the failure in flight is a failed check of this thread (recorded) that
// its launch reports, the new failure replaces it, as the exception of a finally replaces the one in flight in C#.
// [WHY] The helpers are cold and take no address of the resource, so that the normal path of the using keeps the
// resource in registers (GCC keeps a local in memory once its address escapes) and is the body followed by the call of
// Dispose.

// Starts the Dispose of a failure: returns the state to restore (__gsharp_using_leave)
__GSHARP_COLD inline int __gsharp_using_enter() noexcept
{
    bool recorded = false;
    try {
        throw;
    } catch (const __gsharp_step_abort&) {
        recorded = true;
    } catch (...) {
        // Any other exception (std::bad_alloc) was not recorded as a failed check; the launcher records it
    }
    int outer = __gsharp_failure_replaces ? 1 : 0;
    __gsharp_failure_replaces = recorded && __gsharp_failure_reported;
    return outer;
}

// The same for a using of a function that can call itself (RecursionCycles): its catch only keeps the exception and
// leaves, and the Dispose runs after it with the exception in pending (UsingCpuEmitter).
// [WHY] MSVC runs the funclet of a catch below the frame that threw, and the throw inside it starts the next unwinding
// lower still: a Dispose in the catch of every level of a recursion that has run out of stack would use more stack at each
// level and end the process
__GSHARP_COLD inline int __gsharp_using_enter(const std::exception_ptr& pending) noexcept
{
    bool recorded = false;
    try {
        std::rethrow_exception(pending);
    } catch (const __gsharp_step_abort&) {
        recorded = true;
    } catch (...) {
        // Any other exception (std::bad_alloc) was not recorded as a failed check; the launcher records it
    }
    int outer = __gsharp_failure_replaces ? 1 : 0;
    __gsharp_failure_replaces = recorded && __gsharp_failure_reported;
    return outer;
}

// A failure of that Dispose: a failed check was recorded (or replaced) before the throw
__GSHARP_COLD inline void __gsharp_using_dispose_failed() noexcept
{
    try {
        throw;
    } catch (const __gsharp_step_abort&) {
        // Recorded before the throw
    } catch (const std::bad_alloc&) {
        __gsharp_record_failure(GSharpErrorCode::InvalidOperation,
                                "G#: the native CPU path could not allocate memory for a kernel step", 0u);
    } catch (...) {
        // No other exception reaches a kernel step
    }
}

__GSHARP_COLD inline void __gsharp_using_leave(int outer) noexcept
{
    __gsharp_failure_replaces = outer != 0;
}

// The array that an array-typed C# expression reads (Length, an element, foreach): a null array ends the step with
// NullReferenceException, as C# throws (#706). The step
// ends (__gsharp_trap_abort) because the read would dereference nullptr next. An rvalue is returned by value, so that a
// range-based for over it does not keep a reference to a destroyed temporary. The place is the site of the kernel's
// error site table (uint32_t) or, in a device function, a message that names it (const char*)
template <typename A, typename S>
inline A __gsharp_array_ref(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __gsharp_trap_abort(GSharpErrorCode::NullReference, site);
    }
    return static_cast<A&&>(array);
}

// The call of a delegate that may be null. C# throws NullReferenceException at the call, after the delegate and the
// arguments are evaluated (callvirt Invoke), which an empty std::function does not: it throws std::bad_function_call,
// which nothing catches. __gsharp_delegate_call(<delegate>)(<site>, <arguments>) tests the delegate in the call, so
// the C++17 order is the C# order: the delegate (the postfix expression), then the arguments, then the check. The place
// is as for __gsharp_array_ref. A std::function and a function pointer can be null; a closure cannot
template <typename T>
struct __gsharp_delegate_nullable : std::false_type {};
template <typename Signature>
struct __gsharp_delegate_nullable<std::function<Signature>> : std::true_type {};
template <typename R, typename... P>
struct __gsharp_delegate_nullable<R (*)(P...)> : std::true_type {};

template <typename F>
struct __gsharp_delegate_target
{
    F&& delegate_value;

    template <typename S, typename... A>
    inline decltype(auto) operator()(S site, A&&... args) const
    {
        if constexpr (__gsharp_delegate_nullable<std::remove_cv_t<std::remove_reference_t<F>>>::value)
        {
            if (!delegate_value)
            {
                __gsharp_trap_abort(GSharpErrorCode::NullReference, site);
            }
        }
        return delegate_value(static_cast<A&&>(args)...);
    }
};

template <typename F>
inline __gsharp_delegate_target<F> __gsharp_delegate_call(F&& delegate_value)
{
    return __gsharp_delegate_target<F>{static_cast<F&&>(delegate_value)};
}

// A copy of a delegate whose type has no name to write (a closure on the device): the value that an argument held when it
// was evaluated, not the variable that a later write changes (an in argument written as an assignment)
template <typename F>
inline std::decay_t<F> __gsharp_delegate_copy(const F& delegate_value)
{
    return delegate_value;
}

// delegate == null and delegate is null
template <typename F>
inline bool __gsharp_delegate_is_null(const F& delegate_value)
{
    if constexpr (__gsharp_delegate_nullable<std::remove_cv_t<F>>::value)
    {
        return !delegate_value;
    }
    else
    {
        return false;
    }
}

// The ArraySegment<T> that a foreach reads: a default one has no array, which C# reports as InvalidOperationException
// ("The underlying array is null.") when the loop starts. The place is as for __gsharp_array_ref
template <typename A, typename S>
inline A __gsharp_segment_ref(A&& segment, S site)
{
    if (segment.data == nullptr)
    {
        __gsharp_trap_abort(GSharpErrorCode::InvalidOperation, site);
    }
    return static_cast<A&&>(segment);
}

// The array that a StackLinq query starts from (AsStackEnumerable, or the source of a fused chain): a null array fails
// as the C# method throws ArgumentNullException ("source"). The place is as for __gsharp_array_ref
template <typename A, typename S>
inline A __gsharp_source_argument(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __gsharp_trap_abort(GSharpErrorCode::ArgumentNull, site);
    }
    return static_cast<A&&>(array);
}

// The element array[index] as a location, with the check of __gsharp_array_ref. The array and the index are both
// evaluated before the check, as C# evaluates them before ldelem / stelem throws (#706)
template <typename A, typename I, typename S>
inline decltype(auto) __gsharp_array_at(A&& array, I index, S site)
{
    if (array.data == nullptr)
    {
        __gsharp_trap_abort(GSharpErrorCode::NullReference, site);
    }
    return array[index];
}

// The array of Gpu.NotNull(array): a null array ends the step with NullReferenceException, as the C# method throws
template <typename A, typename S>
inline A __gsharp_array_not_null(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __gsharp_trap_abort(GSharpErrorCode::NullReference, site);
    }
    return static_cast<A&&>(array);
}

// A by-value struct argument of a device function whose parameter reaches non-nullable array fields (#1409, #2044):
// each check tests one field with its own site as __gsharp_array_ref checks an array, at the call, and the struct
// is passed on
template <typename T, typename... Check>
inline T __gsharp_struct_ref(T&& value, Check... check)
{
    (static_cast<void>(check(value)), ...);
    return static_cast<T&&>(value);
}

// Marks the comparison of a sort that the thread is running, while it lives (Sort.hpp)
struct __gsharp_sort_compare_scope
{
    inline __gsharp_sort_compare_scope() noexcept { __gsharp_sort_compare_depth++; }
    inline ~__gsharp_sort_compare_scope() { __gsharp_sort_compare_depth--; }
};
