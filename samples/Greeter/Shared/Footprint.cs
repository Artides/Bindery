using System.Runtime.InteropServices;

namespace Contoso.Greeter.Samples;

/// <summary>The process memory footprint as iOS accounts it (task_vm_info.phys_footprint): .NET and Swift together.</summary>
internal static unsafe partial class Footprint
{
    private const int TaskVmInfo = 22;          // TASK_VM_INFO
    private const int PhysFootprintOffset = 144; // offsetof(task_vm_info_data_t, phys_footprint)

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial uint task_self_trap();

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial int task_info(uint task, int flavor, byte* info, uint* count);

    public static long Bytes()
    {
        byte* info = stackalloc byte[512];
        uint count = 512 / sizeof(int);
        int kr = task_info(task_self_trap(), TaskVmInfo, info, &count);
        if (kr != 0 || count * sizeof(int) < PhysFootprintOffset + sizeof(long))
            throw new InvalidOperationException($"task_info failed ({kr})");
        return *(long*)(info + PhysFootprintOffset);
    }
}
