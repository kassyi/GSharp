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
struct __curius_using_scope {
    T& resource;
    __device__ inline ~__curius_using_scope() { resource.__curius_dispose(); }
    // Called by a failed check inside the scope (__curius_trap_unwind), where the thread ends without the destructor
    __device__ inline void __curius_unwind() { resource.__curius_dispose(); }
};

template <class T> __device__ __host__ inline const T* __curius_temp_address(const T& v) { return &v; }
// A copy of a variable that C# passes as a value: __curius_temp_address<int>(__curius_value_copy<int>(x)). Not a cast:
// MSVC without /Zc:rvalueCast, and nvcc on Windows after it, take static_cast<int>(x) and (int)x of an int x as x itself.
// By value: no reference can be bound to a member of a packed struct.
template <class T> __device__ __host__ inline T __curius_value_copy(T v) { return v; }
// Only prvalues reach this helper (planned by ReceiverPlanner); the temporary lives until the end of the full
// expression, unlike __curius_temp_address which binds a const reference that must not be written.
template <class T> __device__ __host__ inline T* __curius_temp_mutable_address(T&& v) { return &v; }
// A copy of a struct that may lie at an address its alignment does not divide (a struct member of a packed struct).
// nvcc reads a copy-constructed one with the struct's alignment when the source is const (CUDA error 716); memcpy
// assumes no alignment beyond what the compiler can prove for the address, which for a packed member is 1. T is given
// explicitly and the source arrives as a const void*: a T* or T& to an address T's alignment does not divide is
// undefined behavior, and would let the compiler assume that alignment for the memcpy.
// The bytes go to an aligned buffer first: a struct with a const member ([GpuReadOnly]) has no default constructor, so
// the T is copy-constructed from the buffer (aligned reads). Its padding bytes are not determined; a copy that is stored
// back is __curius_unaligned_store_guard instead.
template <class T> __device__ __host__ inline T __curius_unaligned_copy(const void* source) {
    static_assert(std::is_trivially_copyable<T>::value, "Curius: an unaligned receiver is copied by its bytes");
    alignas(T) unsigned char bytes[sizeof(T)];
    memcpy(bytes, source, sizeof(T));
    return T(*reinterpret_cast<const T*>(bytes));
}
// A copy of such a struct that is stored back: the bytes of target as they were (before) and the copy the call writes
// (after, reached through __curius_value()), both filled by memcpy and never by a copy of a T, which may leave the padding
// bytes undetermined. The store writes into target the bytes of after that differ from before: the bytes the call
// changed, and no other. C# writes only the fields a call assigns, so a field that another thread writes meanwhile is
// left to it. The store runs at the latest when the guard is destroyed, so a failed check that throws on a CPU path
// (__curius_step_abort) still leaves the changes made before it, as C# does. A copy of the guard copies the arrays byte
// by byte, so it holds the same bytes.
template <class T> struct __curius_unaligned_store_guard {
    static_assert(std::is_trivially_copyable<T>::value, "Curius: an unaligned receiver is copied by its bytes");
    unsigned char* target;
    alignas(T) unsigned char before[sizeof(T)];
    alignas(T) unsigned char after[sizeof(T)];
    __device__ __host__ inline __curius_unaligned_store_guard(void* location) : target(static_cast<unsigned char*>(location)) {
        memcpy(before, location, sizeof(T));
        memcpy(after, before, sizeof(T));
    }
    __device__ __host__ inline T& __curius_value() { return *reinterpret_cast<T*>(after); }
    __device__ __host__ inline void __curius_store() {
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
    __device__ __host__ inline ~__curius_unaligned_store_guard() { __curius_store(); }
};

// T is given explicitly and the location arrives as a void*, as for __curius_unaligned_copy. The caller converts the
// address with static_cast, which cannot remove const: a const location stops the build here
template <class T>
__device__ __host__ inline __curius_unaligned_store_guard<T> __curius_unaligned_store_back(void* target) {
    static_assert(!std::is_const<T>::value, "Curius: a const location is never stored back");
    return __curius_unaligned_store_guard<T>(target);
}

// The operands of a call that must be evaluated in the order written, and the call over them:
// __curius_args{A, B}.call([&](auto&& a, auto&& b) { return f(a, b); }). A braced list is evaluated from left to right
// (C++17 [dcl.init.list]/4), and the temporaries of an operand live until the end of the full expression, as they do in
// f(A, B). The operands are held by value: an operand passed by reference is written as its address.
template <class... T> struct __curius_args;
template <class... T> __curius_args(T...) -> __curius_args<T...>;
template <class A> struct __curius_args<A> {
    A a;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a); }
};
template <class A, class B> struct __curius_args<A, B> {
    A a; B b;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b); }
};
template <class A, class B, class C> struct __curius_args<A, B, C> {
    A a; B b; C c;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c); }
};
template <class A, class B, class C, class D> struct __curius_args<A, B, C, D> {
    A a; B b; C c; D d;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c, d); }
};
template <class A, class B, class C, class D, class E> struct __curius_args<A, B, C, D, E> {
    A a; B b; C c; D d; E e;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c, d, e); }
};
template <class A, class B, class C, class D, class E, class F> struct __curius_args<A, B, C, D, E, F> {
    A a; B b; C c; D d; E e; F f;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c, d, e, f); }
};
template <class A, class B, class C, class D, class E, class F, class G> struct __curius_args<A, B, C, D, E, F, G> {
    A a; B b; C c; D d; E e; F f; G g;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c, d, e, f, g); }
};
template <class A, class B, class C, class D, class E, class F, class G, class H> struct __curius_args<A, B, C, D, E, F, G, H> {
    A a; B b; C c; D d; E e; F f; G g; H h;
    template <class Fn> __device__ __host__ decltype(auto) call(Fn&& fn) { return fn(a, b, c, d, e, f, g, h); }
};

// The C++ form of a C# SharedMemory<T>, in a struct field and in the frame of a state machine: the pointer to the
// block's buffer, with the operators that read it as one
template <typename T>
struct Kassyi_Curius_Core_SharedMemory {
    T* data;
    // The length of the Span<T> that the C# SharedMemory<T> holds, which nothing reads here: it gives the wrapper the
    // size of the C# struct, so that a struct with a SharedMemory<T> field has the layout of its C# struct
    int length;
    // A const wrapper is a readonly handle (a field read through an in or readonly receiver): the handle cannot be
    // assigned, while the memory it points to stays writable, as the elements of a readonly C# SharedMemory<T> are
    __device__ inline T& operator[](int index) const { return data[index]; }
    // The frame of a state machine keeps a SharedMemory<T> local, which a device function result or a copy assigns
    __device__ inline Kassyi_Curius_Core_SharedMemory<T>& operator=(T* pointer) { data = pointer; return *this; }
    __device__ inline operator T*() const { return data; }
};

// T as a single name, so that __curius_type<unsigned char>() and __curius_type<int*>() are valid functional casts
template <class T> using __curius_type = T;
