// Shared by the CUDA prelude (Prelude.cu) and the native CPU prelude (Types.hpp), so that the two define these types
// once and cannot differ. The CPU prelude defines __device__ and __host__ as empty (Platform.hpp).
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
// nvcc reads a copy-constructed one with the struct's alignment when the source is const (CUDA error 716); memcpy reads
// it with the alignment the source really has, which a struct member of a packed struct passes on to the reference.
// The bytes go to an aligned buffer first: a struct with a const member ([GpuReadOnly]) has no default constructor, so
// the T is copy-constructed from the buffer (aligned reads), and the buffer is copied over it again so that its padding
// bytes are the source's too (the store back compares every byte).
template <class T> __device__ __host__ inline T __gsharp_unaligned_copy(const T& source) {
    alignas(T) unsigned char bytes[sizeof(T)];
    memcpy(bytes, &source, sizeof(T));
    T copy(*reinterpret_cast<const T*>(bytes));
    memcpy((void*)&copy, bytes, sizeof(T));
    return copy;
}
// Stores back the bytes of value that differ from snapshot (the copy as it was taken) into target: the bytes the call
// changed, and no other. C# writes only the fields a call assigns, so a field that another thread writes meanwhile is
// left to it. The store runs at the latest when the guard is destroyed, so a failed check that throws on a CPU path
// (__gsharp_step_abort) still leaves the changes made before it, as C# does.
template <class T> struct __gsharp_unaligned_store_guard {
    unsigned char* target;
    const T* snapshot;
    const T* value;
    __device__ __host__ inline void __gsharp_store() {
        if (target == nullptr) {
            return;
        }
        const unsigned char* before = reinterpret_cast<const unsigned char*>(snapshot);
        const unsigned char* after = reinterpret_cast<const unsigned char*>(value);
        for (unsigned int i = 0; i < sizeof(T); ++i) {
            if (after[i] != before[i]) {
                target[i] = after[i];
            }
        }
        target = nullptr;
    }
    __device__ __host__ inline ~__gsharp_unaligned_store_guard() { __gsharp_store(); }
};

template <class T>
__device__ __host__ inline __gsharp_unaligned_store_guard<T> __gsharp_unaligned_store_back(void* target, const T& snapshot,
    const T& value) {
    return __gsharp_unaligned_store_guard<T>{static_cast<unsigned char*>(target), &snapshot, &value};
}

// T as a single name, so that __gsharp_type<unsigned char>() and __gsharp_type<int*>() are valid functional casts
template <class T> using __gsharp_type = T;
