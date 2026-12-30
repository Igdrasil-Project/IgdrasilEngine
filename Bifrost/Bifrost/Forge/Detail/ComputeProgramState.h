#pragma once
#include "TextureSlots.h"
#include <array>
#include <vector>
#include "DeviceState.h"
namespace bifrost { class Shader; class ComputePipeline; }
namespace bifrost { class Buffer; }
namespace bifrost::forge::detail
{
    struct TextureState;
    // Only immutable pipeline objects are shared. Dispatch snapshots still
    // retain the individual program's parameters and resource bindings.
    struct ComputeKernel
    {
        std::shared_ptr<DeviceState> owner;
        ShaderProperties source;
        Format outputFormat{};
        Shader* shader = nullptr;
        ComputePipeline* pipeline = nullptr;
        bool usesSceneResources = false;
        bool usesWork = false;
        ~ComputeKernel();
    };
    struct ComputeProgramState
    {
        std::shared_ptr<DeviceState> owner;
        std::shared_ptr<const std::vector<uint8_t>> parameters;
        std::shared_ptr<Buffer> storage;
        std::array<std::shared_ptr<TextureState>,NamedTextureCount> textureParameters{};
        std::shared_ptr<ComputeKernel> kernel;
        ComputePipeline* pipeline = nullptr;
        bool usesSceneResources = false;
        bool usesWork = false;
        Format outputFormat = Format::R8G8B8A8Unorm;
        std::shared_ptr<TextureState> fallback;

        void ValidateDispatch(uint32_t x, uint32_t y, uint32_t z) const;
    };
}
