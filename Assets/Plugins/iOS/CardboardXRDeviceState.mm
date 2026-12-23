// Public iOS telemetry: thermal tier, max display Hz, Mach CPU load %, and Metal GPU memory/load %.
// Uses only public Apple frameworks (Foundation, UIKit, Metal, mach/mach.h).

#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#import <UIKit/UIKit.h>
#import <mach/mach.h>
#include <mutex>

namespace {
std::mutex gTelemetryMu;
bool gHasPrevCpu = false;
natural_t gPrevUser = 0;
natural_t gPrevSys = 0;
natural_t gPrevIdle = 0;
natural_t gPrevNice = 0;
id<MTLDevice> gMetalDevice = nil;
} // namespace

// NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical.
extern "C" int CardboardXR_ThermalState()
{
    return (int)[NSProcessInfo processInfo].thermalState;
}

extern "C" int CardboardXR_ScreenMaximumFramesPerSecond()
{
    return (int)[UIScreen mainScreen].maximumFramesPerSecond;
}

extern "C" float CardboardXR_CpuLoadPercent()
{
    host_cpu_load_info_data_t info{};
    mach_msg_type_number_t count = HOST_CPU_LOAD_INFO_COUNT;
    if (host_statistics(mach_host_self(), HOST_CPU_LOAD_INFO,
                        reinterpret_cast<host_info_t>(&info), &count) != KERN_SUCCESS)
    {
        return -1.0f;
    }
    const natural_t user = info.cpu_ticks[CPU_STATE_USER];
    const natural_t sys  = info.cpu_ticks[CPU_STATE_SYSTEM];
    const natural_t idle = info.cpu_ticks[CPU_STATE_IDLE];
    const natural_t nice = info.cpu_ticks[CPU_STATE_NICE];

    std::lock_guard<std::mutex> lock(gTelemetryMu);
    if (!gHasPrevCpu)
    {
        gHasPrevCpu = true;
        gPrevUser = user;
        gPrevSys = sys;
        gPrevIdle = idle;
        gPrevNice = nice;
        return 0.0f;
    }
    const double dUser = (double)(natural_t)(user - gPrevUser);
    const double dSys  = (double)(natural_t)(sys - gPrevSys);
    const double dIdle = (double)(natural_t)(idle - gPrevIdle);
    const double dNice = (double)(natural_t)(nice - gPrevNice);
    gPrevUser = user;
    gPrevSys = sys;
    gPrevIdle = idle;
    gPrevNice = nice;

    const double total = dUser + dSys + dIdle + dNice;
    if (total <= 0.0)
        return 0.0f;
    const double pct = ((dUser + dSys + dNice) / total) * 100.0;
    return (float)(pct < 0.0 ? 0.0 : (pct > 100.0 ? 100.0 : pct));
}

extern "C" float CardboardXR_GpuAllocatedMB()
{
    std::lock_guard<std::mutex> lock(gTelemetryMu);
    if (gMetalDevice == nil)
        gMetalDevice = MTLCreateSystemDefaultDevice();
    if (gMetalDevice == nil)
        return -1.0f;
    return (float)((double)gMetalDevice.currentAllocatedSize / (1024.0 * 1024.0));
}

extern "C" float CardboardXR_GpuWorkingSetMB()
{
    std::lock_guard<std::mutex> lock(gTelemetryMu);
    if (gMetalDevice == nil)
        gMetalDevice = MTLCreateSystemDefaultDevice();
    if (gMetalDevice == nil)
        return -1.0f;
    return (float)((double)gMetalDevice.recommendedMaxWorkingSetSize / (1024.0 * 1024.0));
}
