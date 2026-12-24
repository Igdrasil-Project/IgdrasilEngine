#pragma once
#include <stdint.h>
typedef struct BFForgeGpuProfile
{
    uint64_t frameSerial;
    double milliseconds;
    uint64_t droppedProfiles;
    uint32_t passCount, labelBytes;
} BFForgeGpuProfile;
