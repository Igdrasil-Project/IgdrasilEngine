#pragma once
#include "../LightData.h"
#include <vector>
namespace bifrost::forge::detail
{
    struct SceneLightingData
    {
        std::vector<LightData> lights;
        std::array<float,4> ambient = {1,1,1,0};
    };
}
