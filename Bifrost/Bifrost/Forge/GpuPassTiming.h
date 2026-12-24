#pragma once
#include <cstdint>
#include <string>
namespace bifrost::forge
{
    struct GpuPassTiming
    {
        std::string name;
        uint32_t kind = 0, width = 0, height = 0;
        double milliseconds = 0;
    };
}
