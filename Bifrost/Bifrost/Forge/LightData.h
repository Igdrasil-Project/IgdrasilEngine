#pragma once
#include <array>
#include <cstddef>
namespace bifrost::forge
{
    /// Rune ABI: normalized direction is where light travels; spot angles are half-cone cosines.
    struct alignas(16) LightData
    {
        std::array<float,4> positionRange{}, directionType{}, colorIntensity{}, parameters{};
    };
    static_assert(sizeof(LightData) == 64 && alignof(LightData) == 16);
    static_assert(offsetof(LightData,positionRange) == 0 && offsetof(LightData,directionType) == 16 &&
        offsetof(LightData,colorIntensity) == 32 && offsetof(LightData,parameters) == 48);
}
