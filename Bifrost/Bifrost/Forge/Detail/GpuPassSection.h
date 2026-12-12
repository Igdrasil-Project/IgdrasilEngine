#pragma once
#include <string>
#include <cstddef>
namespace bifrost::forge::detail
{
    struct GpuPassSection { std::string name; size_t first = 0, count = 0; };
}
