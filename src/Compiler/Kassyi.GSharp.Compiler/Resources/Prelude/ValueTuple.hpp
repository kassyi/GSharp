// --- A C# ValueTuple in device code (both dialects) ---
// Added to a module only when its device source names System_ValueTuple (NativeModuleAssembler.OnDemandHeaders).
// The fields are those of System.ValueTuple in their declaration order, Item1 to Item7 and then Rest (an eighth element
// and the ones after it are a ValueTuple in Rest), so the device layout is the one TypeLayoutCalculator computes for the
// type. An aggregate without constructors: {} value-initializes it, and the launchers write it field by field.
template <typename... T>
struct System_ValueTuple;

template <typename T1>
struct System_ValueTuple<T1> {
    T1 Item1;
};

template <typename T1, typename T2>
struct System_ValueTuple<T1, T2> {
    T1 Item1;
    T2 Item2;
};

template <typename T1, typename T2, typename T3>
struct System_ValueTuple<T1, T2, T3> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
};

template <typename T1, typename T2, typename T3, typename T4>
struct System_ValueTuple<T1, T2, T3, T4> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
    T4 Item4;
};

template <typename T1, typename T2, typename T3, typename T4, typename T5>
struct System_ValueTuple<T1, T2, T3, T4, T5> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
    T4 Item4;
    T5 Item5;
};

template <typename T1, typename T2, typename T3, typename T4, typename T5, typename T6>
struct System_ValueTuple<T1, T2, T3, T4, T5, T6> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
    T4 Item4;
    T5 Item5;
    T6 Item6;
};

template <typename T1, typename T2, typename T3, typename T4, typename T5, typename T6, typename T7>
struct System_ValueTuple<T1, T2, T3, T4, T5, T6, T7> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
    T4 Item4;
    T5 Item5;
    T6 Item6;
    T7 Item7;
};

template <typename T1, typename T2, typename T3, typename T4, typename T5, typename T6, typename T7, typename TRest>
struct System_ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> {
    T1 Item1;
    T2 Item2;
    T3 Item3;
    T4 Item4;
    T5 Item5;
    T6 Item6;
    T7 Item7;
    TRest Rest;
};
