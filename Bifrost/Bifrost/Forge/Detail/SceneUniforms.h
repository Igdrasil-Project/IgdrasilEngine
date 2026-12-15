#pragma once
#include "../Matrix4.h"
#include <cstddef>
#include <cstdint>
namespace bifrost::forge::detail
{
    struct alignas(16) SceneUniforms
    {
        Matrix4 inverseView;
        std::array<float,4> cameraPosition{}, ambient{};
        uint32_t lightCount = 0;
        float time = 0, deltaTime = 0;
        uint32_t frameIndex = 0;
    };
    static_assert(sizeof(SceneUniforms) == 112 && offsetof(SceneUniforms,cameraPosition) == 64 &&
        offsetof(SceneUniforms,ambient) == 80 && offsetof(SceneUniforms,lightCount) == 96 &&
        offsetof(SceneUniforms,time) == 100 && offsetof(SceneUniforms,deltaTime) == 104 &&
        offsetof(SceneUniforms,frameIndex) == 108);
}
