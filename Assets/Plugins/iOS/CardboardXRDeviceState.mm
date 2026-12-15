// Public iOS telemetry: thermal tier, estimated Celsius temp, max display Hz, battery %, Mach CPU load %, and Metal GPU memory/load %.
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
float gLastCpuPct = 0.0f;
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
        gLastCpuPct = 0.0f;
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
        return gLastCpuPct;
    const double pct = ((dUser + dSys + dNice) / total) * 100.0;
    gLastCpuPct = (float)(pct < 0.0 ? 0.0 : (pct > 100.0 ? 100.0 : pct));
    return gLastCpuPct;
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

// Public-API battery level (0..100, or -1 if unavailable).
extern "C" float CardboardXR_BatteryLevelPercent()
{
    UIDevice *dev = [UIDevice currentDevice];
    if (!dev.batteryMonitoringEnabled)
        dev.batteryMonitoringEnabled = YES;
    float lvl = dev.batteryLevel;
    return lvl < 0.0f ? -1.0f : lvl * 100.0f;
}

// UIDeviceBatteryState: 0 unknown, 1 unplugged, 2 charging, 3 full.
extern "C" int CardboardXR_BatteryState()
{
    UIDevice *dev = [UIDevice currentDevice];
    if (!dev.batteryMonitoringEnabled)
        dev.batteryMonitoringEnabled = YES;
    return (int)dev.batteryState;
}

// Estimated SoC/skin temperature in Celsius derived strictly from public Apple APIs
// (NSProcessInfo.thermalState, Mach CPU load, and charging state — no private IOKit/IOReport).
extern "C" float CardboardXR_EstimatedTempCelsius()
{
    int thermal = (int)[NSProcessInfo processInfo].thermalState;
    float baseC = 31.0f;
    switch (thermal)
    {
        case 1: baseC = 37.5f; break; // Fair
        case 2: baseC = 42.5f; break; // Serious
        case 3: baseC = 46.5f; break; // Critical
        default: baseC = 31.0f; break; // Nominal
    }
    float cpuPct = 0.0f;
    {
        std::lock_guard<std::mutex> lock(gTelemetryMu);
        cpuPct = gLastCpuPct;
    }
    UIDevice *dev = [UIDevice currentDevice];
    if (!dev.batteryMonitoringEnabled)
        dev.batteryMonitoringEnabled = YES;
    float chargeOffset = (dev.batteryState == UIDeviceBatteryStateCharging) ? 1.5f : 0.0f;
    float cpuOffset = (cpuPct / 100.0f) * 3.0f;
    return baseC + cpuOffset + chargeOffset;
}
