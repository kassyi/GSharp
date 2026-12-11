// Probes of the stacks that an OS thread keeps between launches (__gsharp_stack_kept in StackThreads.hpp)
static void RunKeepBlock(__gsharp_stack_block& block, uint32_t threadsPerBlock) {
    __gsharp_stack_thread* contexts = block.threads.data();
    bool anyActive = true;
    while (anyActive) {
        anyActive = false;
        for (uint32_t t = 0; t < threadsPerBlock; ++t) {
            if (contexts[t].__gsharp_state != -1) {
                __gsharp_set_thread_idx(t, 0, 0, 0, 0, 0, threadsPerBlock, 1, 1, 1, 1, 1);
                __gsharp_stack_resume(contexts[t]);
                if (contexts[t].__gsharp_state != -1) {
                    anyActive = true;
                }
            }
        }
    }
}

__noinline__ static uint8_t TouchStackBytes(volatile uint8_t seed) {
    volatile uint8_t buffer[128u * 1024u];
    for (size_t i = 0; i < sizeof(buffer); i += 4096u) {
        buffer[i] = static_cast<uint8_t>(seed + i);
    }
    return buffer[0];
}

// Starts the calling thread from no kept stacks
static void ResetKeptStacks() {
    __gsharp_active_error_slot = nullptr;
    __gsharp_consume_last_error(nullptr);
    __gsharp_stack_drop_kept();
}

extern "C" __declspec(dllexport) void ProbeKeepReset() {
    ResetKeptStacks();
}

// One pool and one block of `threads` GPU threads that end at once: the stacks created, and the stacks the thread keeps
// after the pool has ended
extern "C" __declspec(dllexport) void ProbeKeepLaunch(uint32_t threads, uint64_t* created, uint64_t* kept) {
    uint64_t before = __gsharp_stack_get_created_count();
    {
        __gsharp_stack_pool stacks;
        auto body = [&]() {};
        __gsharp_stack_block block(stacks, threads, body, "Probe.Keep");
        RunKeepBlock(block, threads);
    }
    *created = __gsharp_stack_get_created_count() - before;
    *kept = __gsharp_stack_get_kept_count();
}

// A stack of twice the module's size is released and then a stack of the module's size: neither the pool reuses the
// first for the second, nor the thread keeps the first after the pool ends. createdNext: a new pool asks for the big
// one
extern "C" __declspec(dllexport) void ProbeKeepOtherSize(
    uint64_t* createdInPool, uint64_t* keptAfter, uint64_t* createdNext) {
    ResetKeptStacks();
    uint64_t before = __gsharp_stack_get_created_count();
    {
        __gsharp_stack_pool stacks;
        __gsharp_stack_free_entry big = stacks.acquire(2u * __GSHARP_STACK_RESERVE_BYTES);
        stacks.release(big);
        __gsharp_stack_free_entry normal = stacks.acquire(__GSHARP_STACK_RESERVE_BYTES);
        stacks.release(normal);
        *createdInPool = __gsharp_stack_get_created_count() - before;
    }
    *keptAfter = __gsharp_stack_get_kept_count();
    before = __gsharp_stack_get_created_count();
    {
        __gsharp_stack_pool stacks;
        __gsharp_stack_free_entry big = stacks.acquire(2u * __GSHARP_STACK_RESERVE_BYTES);
        stacks.release(big);
    }
    *createdNext = __gsharp_stack_get_created_count() - before;
    __gsharp_stack_drop_kept();
}

// Four GPU threads, the first of which touches 128 KiB of its stack: the stacks the thread keeps afterwards
extern "C" __declspec(dllexport) void ProbeKeepDeepFiber(uint64_t* kept) {
    ResetKeptStacks();
    {
        __gsharp_stack_pool stacks;
        auto body = [&]() {
            if (threadIdx.x == 0u) {
                TouchStackBytes(7);
            }
        };
        __gsharp_stack_block block(stacks, 4, body, "Probe.Deep");
        RunKeepBlock(block, 4);
    }
    *kept = __gsharp_stack_get_kept_count();
    __gsharp_stack_drop_kept();
}
