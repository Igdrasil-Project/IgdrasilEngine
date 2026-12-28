#pragma once
#include <cstdint>

namespace bifrost::forge::detail
{
    inline constexpr uint32_t NamedTextureCount = 16;
    inline constexpr uint32_t SampledTextureCount = NamedTextureCount + 3; // Color, depth, IDs.

    // Match ForgeParameterLayout. Keep 12..16 reserved for the existing engine bindings.
    constexpr uint32_t TextureBinding(uint32_t slot) { return slot < 8 ? 4 + slot : 17 + (slot - 8); }
}