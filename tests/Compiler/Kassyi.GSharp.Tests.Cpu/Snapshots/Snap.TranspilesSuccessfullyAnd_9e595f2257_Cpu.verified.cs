#ifndef __GSHARP_STRUCT___gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e__
#define __GSHARP_STRUCT___gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e__
struct __gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e
{
int __gsharp_mb_First;
int __gsharp_mb_Second;
}
;
static_assert(sizeof(__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e)==8,"Kassyi.GSharp.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>: size");
static_assert(alignof(__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e)==4,"Kassyi.GSharp.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>: alignment");
static_assert(offsetof(__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e,__gsharp_mb_First)==0,"Kassyi.GSharp.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>.First: offset");
static_assert(offsetof(__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e,__gsharp_mb_Second)==4,"Kassyi.GSharp.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>.Second: offset");
#endif
extern "C" __declspec(dllexport) void __gsharp_k_Kassyi__GSharp__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(GSharpArray<__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e> __gsharp_id_0_items, GSharpArray<int> __gsharp_id_1_output){
__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e __gsharp_id_2_p = __gsharp_array_at(__gsharp_id_0_items, 0, "G#: a null array is read at StringsAndAttributesTests.cs(45,35)");
__gsharp_array_at(__gsharp_id_1_output, 0, "G#: a null array is read at StringsAndAttributesTests.cs(46,9)")=__gsharp_add_i32(__gsharp_id_2_p.__gsharp_mb_First,__gsharp_id_2_p.__gsharp_mb_Second);
}
extern "C" __declspec(dllexport) void __gsharp_launch_Kassyi__GSharp__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(uint32_t __gsharp_grid_dim_x, uint32_t __gsharp_grid_dim_y, uint32_t __gsharp_grid_dim_z, uint32_t __gsharp_block_dim_x, uint32_t __gsharp_block_dim_y, uint32_t __gsharp_block_dim_z, uint32_t __gsharp_shared_mem_bytes, int64_t __gsharp_total_blocks, GSharpArray<__gsharp_ty_Kassyi__GSharp__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e> __gsharp_id_0_items, GSharpArray<int> __gsharp_id_1_output)
{
__gsharp_host_last_error.Reset();
GSharpErrorSlot __gsharp_launch_error;
#pragma omp parallel for schedule(dynamic)
for (int64_t __gsharp_block_index = 0; __gsharp_block_index < __gsharp_total_blocks; __gsharp_block_index++)
{
try
{
int32_t __gsharp_bx = (int32_t)(__gsharp_block_index % __gsharp_grid_dim_x);
int32_t __gsharp_by = (int32_t)((__gsharp_block_index / __gsharp_grid_dim_x) % __gsharp_grid_dim_y);
int32_t __gsharp_bz = (int32_t)(__gsharp_block_index / ((int64_t)__gsharp_grid_dim_x * __gsharp_grid_dim_y));
__gsharp_reset_smem(__gsharp_shared_mem_bytes);
__gsharp_set_block_idx(__gsharp_bx, __gsharp_by, __gsharp_bz, __gsharp_block_dim_x, __gsharp_block_dim_y, __gsharp_block_dim_z, __gsharp_grid_dim_x, __gsharp_grid_dim_y, __gsharp_grid_dim_z);
__gsharp_active_error_slot = &__gsharp_launch_error;
int32_t __gsharp_threads_per_block = (int32_t)(__gsharp_block_dim_x * __gsharp_block_dim_y * __gsharp_block_dim_z);
for (int32_t __gsharp_tz = 0; __gsharp_tz < (int32_t)__gsharp_block_dim_z; __gsharp_tz++)
{
for (int32_t __gsharp_ty = 0; __gsharp_ty < (int32_t)__gsharp_block_dim_y; __gsharp_ty++)
{
for (int32_t __gsharp_tx = 0; __gsharp_tx < (int32_t)__gsharp_block_dim_x; __gsharp_tx++)
{
try
{
__gsharp_set_thread_only_idx(__gsharp_tx, __gsharp_ty, __gsharp_tz);
__gsharp_k_Kassyi__GSharp__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(__gsharp_id_0_items, __gsharp_id_1_output);
}
catch (const __gsharp_step_abort&) {}
}
}
}
}
catch (const __gsharp_step_abort&) {}
catch (const std::bad_alloc&)
{
__gsharp_launch_error.Report(GSharpErrorCode::InvalidOperation, "G#: the native CPU path could not allocate memory for a kernel step");
}
}
if (__gsharp_launch_error.HasError()) {
__gsharp_host_last_error.Report(static_cast<GSharpErrorCode>(__gsharp_launch_error.code.load(std::memory_order_acquire)), __gsharp_launch_error.message);
}
}
