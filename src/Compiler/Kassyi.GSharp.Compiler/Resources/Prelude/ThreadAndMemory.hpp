// --- Thread & Block State ---
extern "C" __declspec(dllexport) GSHARP_EXPORT_INLINE void __gsharp_set_thread_idx(
    uint32_t tx, uint32_t ty, uint32_t tz, uint32_t bx, uint32_t by, uint32_t bz,
    uint32_t dx, uint32_t dy, uint32_t dz, uint32_t gx, uint32_t gy, uint32_t gz) {
    threadIdx.x = tx; threadIdx.y = ty; threadIdx.z = tz;
    blockIdx.x = bx; blockIdx.y = by; blockIdx.z = bz;
    blockDim.x = dx; blockDim.y = dy; blockDim.z = dz;
    gridDim.x = gx; gridDim.y = gy; gridDim.z = gz;
}

// The block and grid values of a block: a launcher sets them once, before the threads of the block run
extern "C" __declspec(dllexport) GSHARP_EXPORT_INLINE void __gsharp_set_block_idx(
    uint32_t bx, uint32_t by, uint32_t bz, uint32_t dx, uint32_t dy, uint32_t dz,
    uint32_t gx, uint32_t gy, uint32_t gz) {
    blockIdx.x = bx; blockIdx.y = by; blockIdx.z = bz;
    blockDim.x = dx; blockDim.y = dy; blockDim.z = dz;
    gridDim.x = gx; gridDim.y = gy; gridDim.z = gz;
}
// The thread index of the thread that runs next, on a block whose values __gsharp_set_block_idx set
extern "C" __declspec(dllexport) GSHARP_EXPORT_INLINE void __gsharp_set_thread_only_idx(
    uint32_t tx, uint32_t ty, uint32_t tz) {
    threadIdx.x = tx; threadIdx.y = ty; threadIdx.z = tz;
}

// --- Gpu.GridStrideLoop ---
// The first index and the step over the linear rank of the whole launch, in the order of cooperative_groups
// grid::thread_rank() / num_threads() (x fastest, blocks in the same order). Both saturate at 2^31: no int index
// reaches it, so index + step never wraps around in 32 bits. The block rank is 64-bit before any product: it stays
// below 2^63 (65535 * 65535 * (2^31 - 1)), as in num_blocks().
__forceinline__ unsigned int __gsharp_grid_stride_start() {
    unsigned long long block = ((unsigned long long)blockIdx.z * gridDim.y + blockIdx.y) * gridDim.x + blockIdx.x;
    if (block >= 0x80000000ull) { return 0x80000000u; }
    unsigned long long rank = block * (blockDim.x * blockDim.y * blockDim.z)
        + (threadIdx.z * blockDim.y + threadIdx.y) * blockDim.x + threadIdx.x;
    return rank >= 0x80000000ull ? 0x80000000u : (unsigned int)rank;
}
__forceinline__ unsigned int __gsharp_grid_stride_step() {
    unsigned long long blocks = (unsigned long long)gridDim.x * (gridDim.y * gridDim.z);
    if (blocks >= 0x80000000ull) { return 0x80000000u; }
    unsigned long long threads = blocks * (blockDim.x * blockDim.y * blockDim.z);
    return threads >= 0x80000000ull ? 0x80000000u : (unsigned int)threads;
}
// The count of Gpu.GridStrideLoop, evaluated once; a negative count runs no iteration, as i < n does in C#
__forceinline__ unsigned int __gsharp_grid_stride_count(int n) { return n < 0 ? 0u : (unsigned int)n; }
// The int loop variable of the loop that the CPU lowering makes of a Gpu.GridStrideLoop (PreLoweringExpander); the
// index is below the count, so below 2^31
__forceinline__ int __gsharp_grid_stride_index(unsigned int index) { return (int)index; }

namespace cg {
    struct grid_group {
        void sync() {}
    };
    inline grid_group this_grid() { return grid_group(); }
}

inline void __syncthreads() {}

// --- Shared Memory ---
// [WHY] A SharedMemory<T> declaration is one buffer per block, like a CUDA __shared__ variable: every call of a device
// function, from any call site, gets the same buffer. The compiler identifies each declaration by a site key (a hash of
// the declaring method and the ordinal of the declaration in it), so buffers do not depend on the order of allocations.
// Each OpenMP thread owns one arena and resets it at the start of each block it runs (#544); the launcher of a cooperative
// kernel instead gives every block an arena of its own, which keeps the block's shared memory across its grid syncs (#664):
// - A dynamic declaration (a count that is not a C# constant) is a region of the launch's sharedMemBytes, placed with the
//   arithmetic of __gsharp_dsmem_place in Prelude.cu: aligned to max(alignof(T), 16), a launch that does not give it
//   enough bytes is an ArgumentOutOfRangeException, and a region that grows after a later region is placed is an
//   InvalidOperationException.
// - A static declaration (a constant count) has a buffer of its own, which CUDA does not count in sharedMemBytes either.
// The CPU has no limit of its own on the bytes or the number of declarations. The contents are not cleared between blocks
// (CUDA leaves them undefined too). A placement that fails ends the step (__gsharp_trap_abort): there is no memory to
// hand out, so the thread must not go on.

// Every buffer is aligned to 64 bytes, which covers alignof(T) of every type a kernel can declare
constexpr size_t __gsharp_smem_alignment = 64;

inline unsigned char* __gsharp_smem_alloc(size_t bytes) {
    return static_cast<unsigned char*>(::operator new(bytes > 0 ? bytes : 1, std::align_val_t(__gsharp_smem_alignment), std::nothrow));
}

inline void __gsharp_smem_free(unsigned char* data) {
    ::operator delete(data, std::align_val_t(__gsharp_smem_alignment));
}

struct __gsharp_smem_region {
    unsigned long long key;
    size_t offset;
    size_t size;
};

struct __gsharp_smem_static_buffer {
    unsigned long long key;
    size_t size;
    unsigned char* data;
};

struct __gsharp_block_smem {
    __gsharp_block_smem() = default;
    // The arena owns its buffers
    __gsharp_block_smem(const __gsharp_block_smem&) = delete;
    __gsharp_block_smem& operator=(const __gsharp_block_smem&) = delete;

    unsigned char* dynamic_data = nullptr;
    size_t dynamic_capacity = 0;
    size_t dynamic_limit = 0;
    size_t dynamic_cursor = 0;
    std::vector<__gsharp_smem_region> regions;
    // Kept across blocks: a static declaration's buffer is allocated once per arena
    std::vector<__gsharp_smem_static_buffer> static_buffers;
    // The buffers that a static declaration outgrew (another instantiation of a generic device function with a larger T):
    // a thread may still hold a pointer into them, so they live as long as the arena
    std::vector<std::pair<unsigned char*, size_t>> outgrown_buffers;

    ~__gsharp_block_smem() {
        __gsharp_smem_free(dynamic_data);
        for (auto& buffer : static_buffers) {
            __gsharp_smem_free(buffer.data);
        }
        for (const auto& buffer : outgrown_buffers) {
            __gsharp_smem_free(buffer.first);
        }
    }

    // Starts a block with sharedMemBytes of dynamic shared memory. The buffer itself is allocated at the first dynamic
    // placement, inside a kernel step, where a failure reaches the error slot of the launch
    void reset(size_t sharedMemBytes) {
        regions.clear();
        dynamic_cursor = 0;
        dynamic_limit = sharedMemBytes;
    }

    // The dynamic buffer of the block, allocated before its first region is placed and never moved while it has regions
    unsigned char* dynamic_buffer() {
        if (dynamic_capacity < dynamic_limit) {
            __gsharp_smem_free(dynamic_data);
            dynamic_data = __gsharp_smem_alloc(dynamic_limit);
            if (dynamic_data == nullptr) {
                dynamic_capacity = 0;
                __gsharp_trap_abort(GSharpErrorCode::ArgumentOutOfRange, "G#: the dynamic shared memory of a block (sharedMemBytes) could not be allocated");
            }
            dynamic_capacity = dynamic_limit;
        }
        return dynamic_data;
    }

    static bool in_range(uintptr_t addr, const unsigned char* data, size_t bytes) {
        if (data == nullptr || bytes == 0) {
            return false;
        }
        uintptr_t start = reinterpret_cast<uintptr_t>(data);
        return addr >= start && addr - start < bytes;
    }

    // Whether an address lies in a shared memory buffer (dynamic or static, including outgrown static buffers) of this
    // arena (#868). Used by atomicAdd(float*, float) to distinguish shared memory (subnormals preserved) from global
    // memory (subnormals flushed to sign-preserving zero), as PTX atom.add.f32 does.
    bool contains(const void* address) const {
        if (address == nullptr) {
            return false;
        }
        uintptr_t addr = reinterpret_cast<uintptr_t>(address);
        if (in_range(addr, dynamic_data, dynamic_cursor)) {
            return true;
        }
        for (const auto& buffer : static_buffers) {
            if (in_range(addr, buffer.data, buffer.size > 0 ? buffer.size : 1)) {
                return true;
            }
        }
        for (const auto& buffer : outgrown_buffers) {
            if (in_range(addr, buffer.first, buffer.second > 0 ? buffer.second : 1)) {
                return true;
            }
        }
        return false;
    }
};

inline thread_local __gsharp_block_smem __gsharp_thread_smem;
// The arena of the block that the calling OpenMP thread runs, when it is not the thread's own (a cooperative kernel)
inline thread_local __gsharp_block_smem* __gsharp_bound_smem = nullptr;

inline __gsharp_block_smem& __gsharp_current_smem() {
    return __gsharp_bound_smem != nullptr ? *__gsharp_bound_smem : __gsharp_thread_smem;
}

// Starts the block that the calling OpenMP thread runs next, in the thread's own arena
inline void __gsharp_reset_smem(uint32_t sharedMemBytes) {
    __gsharp_bound_smem = nullptr;
    __gsharp_thread_smem.reset(sharedMemBytes);
}

// Runs the next step of a block of a cooperative kernel in the block's own arena; nullptr returns to the thread's own
inline void __gsharp_bind_smem(__gsharp_block_smem* arena) {
    __gsharp_bound_smem = arena;
}

// The frames (state machine contexts) of the blocks that one OpenMP thread runs in one launch: allocated for the first
// block, or again for a larger one, and value-initialized for each block, as std::vector<TContext>(n) initializes them.
// Only default construction is required of TContext, as for that vector. A frame is destroyed when the next block resets
// it or the launch ends, not at the end of its block: a context member with a destructor would observe it
template <typename TContext>
struct __gsharp_block_frames {
    TContext* items = nullptr;
    size_t count = 0;
    size_t capacity = 0;
    __gsharp_block_frames() = default;
    __gsharp_block_frames(const __gsharp_block_frames&) = delete;
    __gsharp_block_frames& operator=(const __gsharp_block_frames&) = delete;
    ~__gsharp_block_frames() { delete[] items; }
    // n frames, each TContext(). Throws std::bad_alloc, which the try of the block reports, as for the vector
    void reset(size_t n) {
        if (n > capacity) {
            delete[] items;
            items = nullptr;
            count = 0;
            capacity = 0;
            items = new TContext[n]();
            capacity = n;
        } else {
            for (size_t i = 0; i < n; i++) {
                items[i].~TContext();
                ::new (static_cast<void*>(items + i)) TContext();
            }
        }
        count = n;
    }
    TContext* data() noexcept { return items; }
    TContext* begin() noexcept { return items; }
    TContext* end() noexcept { return items + count; }
    TContext& operator[](size_t i) noexcept { return items[i]; }
};

// A declaration whose count is a C# constant: a buffer of its own, not counted in sharedMemBytes
inline void* __gsharp_allocate_smem_static(unsigned long long siteKey, size_t bytes, size_t alignment) {
    __gsharp_block_smem& arena = __gsharp_current_smem();
    (void)alignment; // every buffer is aligned to __gsharp_smem_alignment
    for (auto& buffer : arena.static_buffers) {
        if (buffer.key == siteKey) {
            if (bytes > buffer.size) {
                // The same declaration in another instantiation of a generic device function, with a larger T
                unsigned char* grown = __gsharp_smem_alloc(bytes);
                if (grown == nullptr) {
                    __gsharp_trap_abort(GSharpErrorCode::InvalidOperation, "G#: the static shared memory of a declaration could not be allocated");
                }
                arena.outgrown_buffers.push_back({buffer.data, buffer.size});
                buffer.data = grown;
                buffer.size = bytes;
            }
            return buffer.data;
        }
    }
    unsigned char* data = __gsharp_smem_alloc(bytes);
    if (data == nullptr) {
        __gsharp_trap_abort(GSharpErrorCode::InvalidOperation, "G#: the static shared memory of a declaration could not be allocated");
    }
    arena.static_buffers.push_back({siteKey, bytes, data});
    return data;
}

// A declaration whose count is known at run time: a region of the launch's sharedMemBytes, with the rules of
// __gsharp_dsmem_place (Prelude.cu). place is the declaration in the C# source, for the message
inline void* __gsharp_allocate_smem_dynamic(unsigned long long siteKey, long long count, size_t elementSize,
                                            size_t alignment, const char* place) {
    // Before anything is placed, with the message of the managed path and of CUDA
    if (count < 0) {
        char text[512];
        std::snprintf(text, sizeof(text), "G#: the count of a shared memory declaration is negative (%lld, %s)", count,
                      place);
        __gsharp_trap_abort(GSharpErrorCode::ArgumentOutOfRange, text);
    }
    // An int count times the size of an element fits in 64 bits
    unsigned long long bytes = (unsigned long long)count * elementSize;
    __gsharp_block_smem& arena = __gsharp_current_smem();
    size_t align = alignment > 16 ? alignment : 16;
    __gsharp_smem_region* region = nullptr;
    for (auto& candidate : arena.regions) {
        if (candidate.key == siteKey) {
            region = &candidate;
            break;
        }
    }
    if (region == nullptr) {
        size_t offset = (arena.dynamic_cursor + align - 1) & ~(align - 1);
        arena.regions.push_back({siteKey, offset, 0});
        region = &arena.regions.back();
        // An empty region ends at its own offset and stays the last one until another region is placed
        arena.dynamic_cursor = offset;
    } else if (bytes > region->size && region->offset + region->size != arena.dynamic_cursor) {
        char text[512];
        std::snprintf(text, sizeof(text), "G#: a shared memory declaration grew after a later declaration (%s)", place);
        __gsharp_trap_abort(GSharpErrorCode::InvalidOperation, text);
    }
    if (bytes > region->size) {
        unsigned long long limit = arena.dynamic_limit;
        if (bytes > limit || (unsigned long long)region->offset + bytes > limit) {
            char text[512];
            std::snprintf(text, sizeof(text),
                          "G#: dynamic shared memory exceeds sharedMemBytes (%s needs %llu bytes at offset %llu; sharedMemBytes is %llu)",
                          place, bytes, (unsigned long long)region->offset, limit);
            __gsharp_trap_abort(GSharpErrorCode::ArgumentOutOfRange, text);
        }
        region->size = (size_t)bytes;
        arena.dynamic_cursor = region->offset + (size_t)bytes;
    }
    return arena.dynamic_buffer() + region->offset;
}

// --- Grid syncs of cooperative kernels (#664) ---
// [WHY] The native launcher of a cooperative kernel runs the grid in phases: in each phase every block runs until all of
// its threads have reached Gpu.SyncGrid or finished, and the next phase starts when every block has reached the grid
// sync. The implicit barrier at the end of the OpenMP loop over the blocks is the grid barrier, so the result does not
// depend on the number of OpenMP threads or their schedule. On the GPU a block that finishes while the other blocks wait,
// or a block whose thread 0 finishes while its other threads wait, never arrives at the grid sync, which then never
// completes; the CPU paths report both.
constexpr uint8_t __gsharp_block_at_grid_sync = 1;
constexpr uint8_t __gsharp_block_finished = 2;
// A block whose threads wait at Gpu.SyncThreads and at Gpu.SyncGrid at once (#2421): on the GPU the grid barrier waits at
// __syncthreads inside, which the block barrier of the other threads would pair with, so the launch may never complete
constexpr uint8_t __gsharp_block_barrier_split = 3;
// A block whose thread 0 finished while its other threads wait at the grid sync: it is reported after the phase too, in
// block order with the split blocks, so that the lowest block is named whatever the schedule
constexpr uint8_t __gsharp_block_representative_finished = 4;

// Reports thread 0 of a block that finished while the block's other threads wait at a grid sync
inline void __gsharp_report_representative_finished(GSharpErrorSlot* error, int32_t bx, int32_t by, int32_t bz,
                                                    const char* kernel) {
    char text[512];
    std::snprintf(text, sizeof(text),
                  "G#: thread (0,0,0) of block (%d,%d,%d) of %s finished while other threads of its block wait at Gpu.SyncGrid; on the GPU the grid sync never completes",
                  bx, by, bz, kernel);
    error->ReportAt(GSharpErrorCode::InvalidOperation, text, 0, 0, 0, (uint32_t)bx, (uint32_t)by, (uint32_t)bz);
}

// Ends a phase of the grid: true when every block waits at a grid sync, so that the next phase starts; false when every
// block has finished or the launch failed. A phase in which some blocks finished while others wait is reported
inline bool __gsharp_end_grid_phase(GSharpErrorSlot* error, const uint8_t* status, int64_t totalBlocks,
                                    uint32_t gridDimX, uint32_t gridDimY, const char* kernel) {
    if (error->HasError()) {
        return false;
    }
    int64_t firstFinished = -1;
    bool anyWaiting = false;
    for (int64_t block = 0; block < totalBlocks; block++) {
        if (status[block] == __gsharp_block_at_grid_sync) {
            anyWaiting = true;
        } else if (firstFinished < 0) {
            firstFinished = block;
        }
    }
    if (anyWaiting && firstFinished >= 0) {
        int32_t x = (int32_t)(firstFinished % gridDimX);
        int32_t y = (int32_t)((firstFinished / gridDimX) % gridDimY);
        int32_t z = (int32_t)(firstFinished / ((int64_t)gridDimX * gridDimY));
        char text[512];
        std::snprintf(text, sizeof(text),
                      "G#: block (%d,%d,%d) of %s finished while other blocks wait at Gpu.SyncGrid; on the GPU the grid sync never completes",
                      x, y, z, kernel);
        error->ReportAt(GSharpErrorCode::InvalidOperation, text, 0, 0, 0, (uint32_t)x, (uint32_t)y, (uint32_t)z);
        return false;
    }
    return anyWaiting;
}

// Whether a thread of the block waits at Gpu.SyncThreads while another waits at Gpu.SyncGrid; the launcher asks it where no
// thread of the block can run, before it releases the block barrier
template <typename TContext>
inline bool __gsharp_block_barrier_meets_grid_sync(const TContext* contexts, int32_t threads) {
    bool atBarrier = false;
    bool atGridSync = false;
    for (int32_t t = 0; t < threads; t++) {
        if (contexts[t].__gsharp_yielded_for_block_barrier) {
            atBarrier = true;
        } else if (contexts[t].__gsharp_yielded_for_grid_sync) {
            atGridSync = true;
        }
    }
    return atBarrier && atGridSync;
}

// Reports the lowest block of the phase that __gsharp_block_barrier_split or __gsharp_block_representative_finished
// marks, unless the launch already failed: a split block names its lowest thread of each kind, a block whose thread 0
// finished names that thread. The blocks run in parallel and the error slot keeps the report that came first in time, so
// the report is made after the phase, in block order, as __gsharp_end_grid_phase does; the text of a split is the one of
// ManagedGpuContext.BlockBarrierWhileGridSync
template <typename TContext>
inline void __gsharp_report_phase_blocks(GSharpErrorSlot* error, const uint8_t* status, int64_t totalBlocks,
                                         const TContext* gridContexts, int32_t threadsPerBlock,
                                         uint32_t gridDimX, uint32_t gridDimY, uint32_t blockDimX,
                                         uint32_t blockDimY, const char* kernel, const char* barrierPlaces,
                                         const char* gridSyncPlaces) {
    if (error->HasError()) {
        return;
    }
    for (int64_t block = 0; block < totalBlocks; block++) {
        if (status[block] != __gsharp_block_barrier_split && status[block] != __gsharp_block_representative_finished) {
            continue;
        }
        int32_t x = (int32_t)(block % gridDimX);
        int32_t y = (int32_t)((block / gridDimX) % gridDimY);
        int32_t z = (int32_t)(block / ((int64_t)gridDimX * gridDimY));
        if (status[block] == __gsharp_block_representative_finished) {
            __gsharp_report_representative_finished(error, x, y, z, kernel);
            return;
        }
        const TContext* contexts = gridContexts + (size_t)block * threadsPerBlock;
        int32_t barrierThread = -1;
        int32_t gridSyncThread = -1;
        for (int32_t t = 0; t < threadsPerBlock; t++) {
            if (contexts[t].__gsharp_yielded_for_block_barrier) {
                if (barrierThread < 0) {
                    barrierThread = t;
                }
            } else if (contexts[t].__gsharp_yielded_for_grid_sync && gridSyncThread < 0) {
                gridSyncThread = t;
            }
        }
        uint32_t b = (uint32_t)barrierThread;
        uint32_t g = (uint32_t)gridSyncThread;
        // The error slot keeps 511 bytes of a message. The advice that ends the text is left out when the text does not
        // fit with it, as ManagedGpuContext.BlockBarrierWhileGridSync does, so that every path words the report alike
        constexpr size_t slotTextBytes = 511;
        const char advice[] = "; every thread of a block must wait at the same barrier, or the GPU may never complete the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where Gpu.SyncGrid follows it directly";
        char text[2048];
        int head = std::snprintf(text, sizeof(text),
                                 "G#: thread (%u,%u,%u) of block (%d,%d,%d) of %s waits at Gpu.SyncThreads at %s while thread (%u,%u,%u) of its block waits at Gpu.SyncGrid at %s",
                                 b % blockDimX, b / blockDimX % blockDimY, b / (blockDimX * blockDimY), x, y, z, kernel,
                                 barrierPlaces, g % blockDimX, g / blockDimX % blockDimY, g / (blockDimX * blockDimY),
                                 gridSyncPlaces);
        if (head >= 0 && (size_t)head + sizeof(advice) - 1 <= slotTextBytes) {
            std::memcpy(text + head, advice, sizeof(advice));
        }
        // The coordinates of the slot are those of the block that the text names and of the thread that it names first:
        // the calling thread ran some other block last
        error->ReportAt(GSharpErrorCode::InvalidOperation, text, b % blockDimX, b / blockDimX % blockDimY,
                        b / (blockDimX * blockDimY), (uint32_t)x, (uint32_t)y, (uint32_t)z);
        return;
    }
}

// Gpu.ThreadFence, ThreadFenceBlock and ThreadFenceSystem: the threads of a launch share host memory, so each is a full
// fence, which orders at least what the narrower GPU scopes order
inline void __threadfence() { std::atomic_thread_fence(std::memory_order_seq_cst); }
inline void __threadfence_block() { std::atomic_thread_fence(std::memory_order_seq_cst); }
inline void __threadfence_system() { std::atomic_thread_fence(std::memory_order_seq_cst); }

// Gpu.LoadCachedGlobal / StoreCachedGlobal: the cache hint has no CPU counterpart; the value is the same
template <typename T>
inline T __ldcg(const T* address) { return *address; }
template <typename T>
inline void __stcg(T* address, T value) { *address = value; }

// Gpu.Prefetch, PrefetchUniform and ApplyPriorityL2: hints that change no value, so nothing to do on the CPU
inline void __gsharp_prefetch_l2(long long) {}
inline void __gsharp_prefetch_uniform(long long) {}
inline void __gsharp_apply_priority_l2(long long, unsigned int, float) {}

// Gpu.Clock and Gpu.Clock64: a counter that only grows while the launch runs, as the cycle counter of an SM does. The
// CPU counts nanoseconds of the monotonic clock instead of cycles; Clock keeps the low 32 bits, as %clock wraps
inline unsigned long long __gsharp_clock64() {
    return (unsigned long long)std::chrono::duration_cast<std::chrono::nanoseconds>(
        std::chrono::steady_clock::now().time_since_epoch()).count();
}
inline unsigned int __gsharp_clock() { return (unsigned int)__gsharp_clock64(); }

template <typename T>
inline void __gsharp_cp_async(T* dst, const T* src) {
    *dst = *src;
}
inline void __gsharp_cp_async_commit_group() {}
inline void __gsharp_cp_async_wait_group(int) {}
inline void __gsharp_cp_async_wait_all() {}
