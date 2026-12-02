using __gsharp_tuple_layout___gsharp_tuple_of_2_Int32_Int32 = System_ValueTuple<int, int>;
static_assert(sizeof(__gsharp_tuple_layout___gsharp_tuple_of_2_Int32_Int32)==8,"(int X, int Y): size");
static_assert(alignof(__gsharp_tuple_layout___gsharp_tuple_of_2_Int32_Int32)==4,"(int X, int Y): alignment");
static_assert(offsetof(__gsharp_tuple_layout___gsharp_tuple_of_2_Int32_Int32,Item1)==0,"(int X, int Y).Item1: offset");
static_assert(offsetof(__gsharp_tuple_layout___gsharp_tuple_of_2_Int32_Int32,Item2)==4,"(int X, int Y).Item2: offset");
extern "C" __global__ void __gsharp_k_Kassyi__GSharp__Tests__Shared__Syntax__MicroModifiersTarget__ForeachTupleDeconstruction(GSharpArray<System_ValueTuple<int, int>> __gsharp_id_0_pairs, GSharpArray<int> __gsharp_id_1_output, unsigned int __gsharp_epoch){
__gsharp_launch_epoch = __gsharp_epoch;
int __gsharp_id_2_sum = 0;
/*unsupported:ForEachVariableStatement*/
__gsharp_array_at(__gsharp_id_1_output, 0, "G#: a null array is read at MicroModifiersTests.cs(56,9)")=__gsharp_id_2_sum;
}
