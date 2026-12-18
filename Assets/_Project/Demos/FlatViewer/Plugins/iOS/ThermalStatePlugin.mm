#import <Foundation/Foundation.h>

// Returns 0=Nominal, 1=Fair, 2=Serious, 3=Critical
extern "C" int ThermalState_Get(void)
{
    NSProcessInfoThermalState state = [[NSProcessInfo processInfo] thermalState];
    switch (state)
    {
        case NSProcessInfoThermalStateFair:     return 1;
        case NSProcessInfoThermalStateSerious:  return 2;
        case NSProcessInfoThermalStateCritical: return 3;
        default:                                return 0;
    }
}
