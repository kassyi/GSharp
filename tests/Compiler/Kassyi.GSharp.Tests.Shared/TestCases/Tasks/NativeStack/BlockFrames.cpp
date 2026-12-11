// __gsharp_block_frames: every block gets frames that are value-initialized, as std::vector<TContext>(n) gives them
struct ProbeFrame {
    int a = 5;
    int b;
    int c[4];
};

static int FrameValueInitialized(const ProbeFrame& frame) {
    return frame.a == 5 && frame.b == 0 && frame.c[0] == 0 && frame.c[1] == 0 && frame.c[2] == 0 && frame.c[3] == 0;
}

static void FillFrames(__gsharp_block_frames<ProbeFrame>& frames, size_t n) {
    for (size_t i = 0; i < n; i++) {
        frames[i].a = 9;
        frames[i].b = 9;
        for (int k = 0; k < 4; k++) {
            frames[i].c[k] = 9;
        }
    }
}

// 0 when a reset to fewer and to more frames value-initializes every frame, else the number of the failed step
extern "C" __declspec(dllexport) int ProbeBlockFramesReset() {
    __gsharp_block_frames<ProbeFrame> frames;
    frames.reset(3);
    for (size_t i = 0; i < 3; i++) {
        if (!FrameValueInitialized(frames[i])) {
            return 1;
        }
    }
    FillFrames(frames, 3);
    frames.reset(2);
    if (frames.end() - frames.begin() != 2 || frames.data() != frames.begin()) {
        return 2;
    }
    for (size_t i = 0; i < 2; i++) {
        if (!FrameValueInitialized(frames[i])) {
            return 3;
        }
    }
    FillFrames(frames, 2);
    frames.reset(6);
    for (size_t i = 0; i < 6; i++) {
        if (!FrameValueInitialized(frames[i])) {
            return 4;
        }
    }
    return 0;
}
