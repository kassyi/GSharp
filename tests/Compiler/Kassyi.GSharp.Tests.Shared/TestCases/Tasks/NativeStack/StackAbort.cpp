// A block that aborts after a barrier (a GPU thread throws std::bad_alloc) leaves started, unfinished stacks. They
// must not be kept: a later launch on the same OpenMP threads would resume the old kernel body on them.
#include <cstdio>

static void RunAbortBlock(__gsharp_stack_block& block, uint32_t tpb, uint32_t bx, uint32_t blocks) {
    __gsharp_stack_thread* contexts = block.threads.data();
    bool anyActive = true;
    while (anyActive) {
        anyActive = false;
        for (uint32_t t = 0; t < tpb; ++t) {
            if (contexts[t].__gsharp_state != -1 && !contexts[t].__gsharp_yielded_for_block_barrier) {
                __gsharp_set_thread_idx(t, 0, 0, bx, 0, 0, tpb, 1, 1, blocks, 1, 1);
                __gsharp_stack_resume(contexts[t]);
                if (contexts[t].__gsharp_state != -1 && !contexts[t].__gsharp_yielded_for_block_barrier) {
                    anyActive = true;
                }
            }
        }
        if (!anyActive) {
            for (uint32_t t = 0; t < tpb; ++t) {
                if (contexts[t].__gsharp_yielded_for_block_barrier) {
                    contexts[t].__gsharp_yielded_for_block_barrier = false;
                    anyActive = true;
                }
            }
        }
    }
}

// mode 0: every thread writes out[gid] = f(gid, salt). mode 1: thread 0 of block `abortBlock` throws std::bad_alloc
// after the second barrier, so the other threads of that block stay started and unfinished when the block ends.
// Returns the number of aborted blocks; *created gets the stacks created by all OpenMP threads in this launch.
extern "C" __declspec(dllexport) int ProbeAbortLaunch(int mode, int threads, uint32_t blocks, uint32_t tpb, int salt,
                                                      int abortBlock, int* out, uint64_t* created, int* endsOut) {
    std::atomic<int> ends{0};
    int aborted = 0;
    uint64_t createdSum = 0;
#pragma omp parallel num_threads(threads) reduction(+ : aborted, createdSum)
    {
        uint64_t before = __gsharp_stack_get_created_count();
        {
            __gsharp_stack_pool stacks;
#pragma omp for schedule(dynamic)
            for (int64_t b = 0; b < (int64_t)blocks; b++) {
                try {
                    auto body = [&]() {
                        uint32_t tid = threadIdx.x;
                        uint32_t gid = blockIdx.x * tpb + tid;
                        volatile int local[64];
                        for (int i = 0; i < 64; i++) {
                            local[i] = (int)gid * 7 + i + salt;
                        }
                        __gsharp_stack_barrier();
                        int sum = 0;
                        for (int i = 0; i < 64; i++) {
                            sum += local[i];
                        }
                        __gsharp_stack_barrier();
                        if (mode == 1 && tid == 0 && (int)blockIdx.x == abortBlock) {
                            throw std::bad_alloc();
                        }
                        out[gid] = sum + salt;
                        ends.fetch_add(1);
                    };
                    __gsharp_stack_block block(stacks, tpb, body, "Probe.Abort");
                    RunAbortBlock(block, tpb, (uint32_t)b, blocks);
                } catch (const std::bad_alloc&) {
                    aborted++;
                }
            }
        }
        createdSum += __gsharp_stack_get_created_count() - before;
    }
    *created = createdSum;
    *endsOut = ends.load();
    return aborted;
}

// Destroys the stacks kept by the calling thread and by the OpenMP threads of a team of `threads`, which the launches
// above leave behind (each kept fiber holds committed memory until its thread ends)
extern "C" __declspec(dllexport) void ProbeAbortDropKept(int threads) {
#pragma omp parallel num_threads(threads)
    {
        __gsharp_stack_drop_kept();
    }
    __gsharp_stack_drop_kept();
}
