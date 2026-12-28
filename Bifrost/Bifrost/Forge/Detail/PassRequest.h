#pragma once
#include "TextureSlots.h"
#include <array>
#include <vector>
#include "../RenderView.h"
#include "../RenderPassOptions.h"
#include "GpuPassSection.h"
#include <memory>
namespace bifrost { class Buffer; }
namespace bifrost::forge::detail
{
    struct RenderTargetState;
    struct ComputeProgramState;
    struct TextureState;
    struct SceneLightingData;
    struct PassRequest
    {
        std::shared_ptr<RenderTargetState> target;
        RenderView view;
        RenderPassOptions options;
        size_t first = 0, count = 0;
        std::shared_ptr<ComputeProgramState> compute;
        std::shared_ptr<TextureState> inputColor, inputDepth, inputIds;
        uint32_t outputIndex = 0, groupsX = 1, groupsY = 1, groupsZ = 1;
        std::shared_ptr<const std::vector<uint8_t>> parameters;
        std::shared_ptr<Buffer> storage;
        std::shared_ptr<Buffer> work;
        uint64_t indirectOffset = UINT64_MAX;
        std::array<std::shared_ptr<TextureState>,NamedTextureCount> textureParameters{};
        std::string gpuName;
        std::vector<GpuPassSection> gpuSections;
        std::shared_ptr<const SceneLightingData> lighting;
    };
}
