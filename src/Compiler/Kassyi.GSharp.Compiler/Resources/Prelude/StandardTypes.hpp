// Shared by the CUDA prelude (Prelude.cu) and the native CPU prelude (Types.hpp), so that the two define these types
// once and cannot differ. The CPU prelude defines __device__ and __host__ as empty (Platform.hpp).
#include <type_traits>

template <typename T>
struct System_Nullable {
    bool HasValue;
    T Value;
    __device__ inline System_Nullable() : HasValue(false), Value() {}
    __device__ inline System_Nullable(decltype(nullptr)) : HasValue(false), Value() {}
    __device__ inline System_Nullable(T val) : HasValue(true), Value(val) {}
    template <typename U>
    __device__ inline System_Nullable(const System_Nullable<U>& other)
        : HasValue(other.HasValue), Value(static_cast<T>(other.Value)) {}
};

// The scope of a C# using: disposes the resource when control leaves the enclosing block (end, return, break, continue,
// goto). Guards of one block are destroyed in reverse order, as C# disposes nested usings.
template <typename T>
struct __gsharp_using_scope {
    T& resource;
    __device__ inline ~__gsharp_using_scope() { resource.__gsharp_dispose(); }
    // Called by a failed check inside the scope (__gsharp_trap_unwind), where the thread ends without the destructor
    __device__ inline void __gsharp_unwind() { resource.__gsharp_dispose(); }
};

template <class T> __device__ __host__ inline const T* __gsharp_temp_address(const T& v) { return &v; }
// Only prvalues reach this helper (planned by ReceiverPlanner); the temporary lives until the end of the full
// expression, unlike __gsharp_temp_address which binds a const reference that must not be written.
template <class T> __device__ __host__ inline T* __gsharp_temp_mutable_address(T&& v) { return &v; }
// A copy of a struct that may lie at an address its alignment does not divide (a struct member of a packed struct).
// nvcc reads a copy-constructed one with the struct's alignment when the source is const (CUDA error 716); memcpy
// assumes no alignment beyond what the compiler can prove for the address, which for a packed member is 1. T is given
// explicitly and the source arrives as a const void*: a T* or T& to an address T's alignment does not divide is
// undefined behavior, and would let the compiler assume that alignment for the memcpy.
// The bytes go to an aligned buffer first: a struct with a const member ([GpuReadOnly]) has no default constructor, so
// the T is copy-constructed from the buffer (aligned reads). Its padding bytes are not determined; a copy that is stored
// back is __gsharp_unaligned_store_guard instead.
template <class T> __device__ __host__ inline T __gsharp_unaligned_copy(const void* source) {
    static_assert(std::is_trivially_copyable<T>::value, "G#: an unaligned receiver is copied by its bytes");
    alignas(T) unsigned char bytes[sizeof(T)];
    memcpy(bytes, source, sizeof(T));
    return T(*reinterpret_cast<const T*>(bytes));
}
// A copy of such a struct that is stored back: the bytes of target as they were (before) and the copy the call writes
// (after, reached through __gsharp_value()), both filled by memcpy and never by a copy of a T, which may leave the padding
// bytes undetermined. The store writes into target the bytes of after that differ from before: the bytes the call
// changed, and no other. C# writes only the fields a call assigns, so a field that another thread writes meanwhile is
// left to it. The store runs at the latest when the guard is destroyed, so a failed check that throws on a CPU path
// (__gsharp_step_abort) still leaves the changes made before it, as C# does. A copy of the guard copies the arrays byte
// by byte, so it holds the same bytes.
template <class T> struct __gsharp_unaligned_store_guard {
    static_assert(std::is_trivially_copyable<T>::value, "G#: an unaligned receiver is copied by its bytes");
    unsigned char* target;
    alignas(T) unsigned char before[sizeof(T)];
    alignas(T) unsigned char after[sizeof(T)];
    __device__ __host__ inline __gsharp_unaligned_store_guard(void* location) : target(static_cast<unsigned char*>(location)) {
        memcpy(before, location, sizeof(T));
        memcpy(after, before, sizeof(T));
    }
    __device__ __host__ inline T& __gsharp_value() { return *reinterpret_cast<T*>(after); }
    __device__ __host__ inline void __gsharp_store() {
        if (target == nullptr) {
            return;
        }
        for (unsigned int i = 0; i < sizeof(T); ++i) {
            if (after[i] != before[i]) {
                target[i] = after[i];
            }
        }
        target = nullptr;
    }
    __device__ __host__ inline ~__gsharp_unaligned_store_guard() { __gsharp_store(); }
};

// T is given explicitly and the location arrives as a void*, as for __gsharp_unaligned_copy. The caller converts the
// address with static_cast, which cannot remove const: a const location stops the build here
template <class T>
__device__ __host__ inline __gsharp_unaligned_store_guard<T> __gsharp_unaligned_store_back(void* target) {
    static_assert(!std::is_const<T>::value, "G#: a const location is never stored back");
    return __gsharp_unaligned_store_guard<T>(target);
}

// T as a single name, so that __gsharp_type<unsigned char>() and __gsharp_type<int*>() are valid functional casts
template <class T> using __gsharp_type = T;
