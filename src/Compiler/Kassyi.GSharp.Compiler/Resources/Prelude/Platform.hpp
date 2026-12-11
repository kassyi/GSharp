// The generated code relies on the C++17 order of evaluation (b before a in a = b, the left operand first in << and
// a[i], the function of a call before its arguments). MSVC reports its standard in _MSVC_LANG; __cplusplus stays
// 199711L there without /Zc:__cplusplus.
#if defined(_MSVC_LANG)
static_assert(_MSVC_LANG >= 201703L, "G#: the generated C++ relies on the C++17 order of evaluation; compile it with C++17 or later");
#else
static_assert(__cplusplus >= 201703L, "G#: the generated C++ relies on the C++17 order of evaluation; compile it with C++17 or later");
#endif
#include <cmath>
#include <algorithm>
#include <cstdint>
#if defined(_MSC_VER)
#include <intrin.h>
#pragma warning(disable : 4068 4144)
#endif
#include <vector>
#include <functional>
#include <type_traits>
#include <atomic>
#include <chrono>
#include <cstring>
#include <cstdio>
#include <cstdlib>
#include <limits>
#include <new>
#include <exception>

// NaN and infinity: a C# constant such as float.NaN has no C++ literal (ConstexprLiteral)
#define __gsharp_nan_f (std::numeric_limits<float>::quiet_NaN())
#define __gsharp_inf_f (std::numeric_limits<float>::infinity())
#define __gsharp_nan_d (std::numeric_limits<double>::quiet_NaN())
#define __gsharp_inf_d (std::numeric_limits<double>::infinity())

#define __device__
#define __host__
#define __global__
#if defined(_MSC_VER)
#define __forceinline__ __forceinline
#elif defined(__GNUC__) || defined(__clang__)
#define __forceinline__ inline __attribute__((always_inline))
#else
#define __forceinline__ inline
#endif

#if defined(_MSC_VER)
#define __noinline__ __declspec(noinline)
#elif defined(__GNUC__) || defined(__clang__)
#define __noinline__ __attribute__((noinline))
#else
#define __noinline__
#endif
// A function that only a failing check calls: kept out of line and away from the code that does not fail, as the .NET
// JIT keeps its throw helpers
#if defined(_MSC_VER)
#define __GSHARP_COLD __declspec(noinline)
#elif defined(__GNUC__) || defined(__clang__)
#define __GSHARP_COLD __attribute__((noinline, cold))
#else
#define __GSHARP_COLD
#endif
// The stack pointer of the caller, below its whole frame (large locals included), to compare with the low end of the
// stack of the running GPU thread (__gsharp_ensure_stack), as RuntimeHelpers.EnsureSufficientExecutionStack compares the
// stack pointer of its caller. Never inlined: the frame of this function starts just below the frame of its caller, and
// its own frame address is that stack pointer. No local variable: GCC would keep it in memory
#if defined(_MSC_VER)
__noinline__ inline void* __gsharp_stack_pointer() noexcept { return _AddressOfReturnAddress(); }
#elif defined(__GNUC__) || defined(__clang__)
__noinline__ inline void* __gsharp_stack_pointer() noexcept { return __builtin_frame_address(0); }
#endif
#if defined(_MSC_VER)
#define GSHARP_EXPORT_INLINE inline
#elif defined(__GNUC__) || defined(__clang__)
#define GSHARP_EXPORT_INLINE inline __attribute__((used))
#else
#define GSHARP_EXPORT_INLINE inline
#endif
#define __shared__
#if defined(_MSC_VER)
#define __restrict__ __restrict
#endif

#if !defined(_MSC_VER)
#ifndef __declspec
#define dllexport visibility("default")
#define __declspec(x) __attribute__((x))
#endif
__forceinline__ uint32_t _rotr(uint32_t v, int s) { unsigned int u = (unsigned int)s & 31u; return u == 0 ? v : ((v >> u) | (v << (32u - u))); }
__forceinline__ uint64_t _rotr64(uint64_t v, int s) { unsigned int u = (unsigned int)s & 63u; return u == 0 ? v : ((v >> u) | (v << (64u - u))); }
__forceinline__ uint32_t _rotl(uint32_t v, int s) { unsigned int u = (unsigned int)s & 31u; return u == 0 ? v : ((v << u) | (v >> (32u - u))); }
__forceinline__ uint64_t _rotl64(uint64_t v, int s) { unsigned int u = (unsigned int)s & 63u; return u == 0 ? v : ((v << u) | (v >> (64u - u))); }
__forceinline__ uint32_t __popcnt(uint32_t v) { return (uint32_t)__builtin_popcount(v); }
__forceinline__ uint64_t __popcnt64(uint64_t v) { return (uint64_t)__builtin_popcountll(v); }
__forceinline__ unsigned char _BitScanReverse(unsigned long* idx, uint32_t m) { if (!m) return 0; *idx = (unsigned long)(31 - __builtin_clz(m)); return 1; }
__forceinline__ unsigned char _BitScanReverse64(unsigned long* idx, uint64_t m) { if (!m) return 0; *idx = (unsigned long)(63 - __builtin_clzll(m)); return 1; }
__forceinline__ unsigned char _BitScanForward(unsigned long* idx, uint32_t m) { if (!m) return 0; *idx = (unsigned long)__builtin_ctz(m); return 1; }
__forceinline__ unsigned char _BitScanForward64(unsigned long* idx, uint64_t m) { if (!m) return 0; *idx = (unsigned long)__builtin_ctzll(m); return 1; }
#endif
