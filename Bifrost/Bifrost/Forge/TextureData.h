#pragma once
#include <vector>
#include <cstdint>
namespace bifrost::forge
{
    /// Tightly packed RGBA8 pixels. One mip, linear filtering and repeat addressing.
    struct TextureData { uint32_t width = 0, height = 0; std::vector<uint8_t> rgba; bool srgb = true; uint32_t depth = 1; bool cube = false; bool volume = false; };
}
