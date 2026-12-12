#pragma once
#include "GpuPassTiming.h"
#include <vector>
namespace bifrost::forge
{
    struct GpuFrameProfile
    {
        uint64_t serial = 0;
        double milliseconds = 0;
        std::vector<GpuPassTiming> passes;
    };
}
