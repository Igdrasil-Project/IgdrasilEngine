#pragma once
#include <stdint.h>
typedef struct BFForgeGpuPass
{
    double milliseconds;
    uint32_t passIndex, kind, width, height, labelOffset, labelLength;
} BFForgeGpuPass;
