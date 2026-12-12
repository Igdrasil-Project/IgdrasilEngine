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
        std::array<uint32_t,4> lightCount{};
    };
    static_assert(sizeof(SceneUniforms) == 112 && offsetof(SceneUniforms,cameraPosition) == 64 &&
        offsetof(SceneUniforms,ambient) == 80 && offsetof(SceneUniforms,lightCount) == 96);
}
