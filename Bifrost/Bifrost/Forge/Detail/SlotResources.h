#pragma once
#include "TextureSlots.h"
#include "DrawRequest.h"
#include "PassRequest.h"
#include "GpuCaptureSlot.h"
#include "SceneLightBuffer.h"
#include "ScenePassResources.h"
#include <memory>
#include <vector>
namespace bifrost { class DescriptorPool; class DescriptorSet; class Buffer; class Image; class ImageView; }
namespace bifrost::forge::detail
{
    struct TextureState;
    struct SlotResources
    {
        GpuCaptureSlot gpu;
        std::vector<SceneLightBuffer> sceneLights;
        std::vector<ScenePassResources> scenePasses;
        DescriptorPool* pool = nullptr;
        uint32_t capacity = 0;
        std::vector<Buffer*> uniforms;
        std::vector<void*> mappedUniforms;
        std::vector<Buffer*> parameters, computeUniforms;
        struct UniformSlice { size_t camera, parameters; };
        std::vector<UniformSlice> computeSlices;
        std::vector<uint8_t> computeBytes;
        // Reused only after the frame scheduler has waited for this slot's submission.
        std::vector<DescriptorSet*> sets;
        DescriptorPool* computePool = nullptr;
        uint32_t computeCapacity = 0;
        std::vector<DescriptorSet*> computeSets;
        // A weak identity avoids keeping unused textures alive or mistaking reused
        // allocation addresses for descriptors that still contain the same image.
        std::vector<std::weak_ptr<TextureState>> descriptorTextures;
        std::vector<std::weak_ptr<TextureState>> descriptorDepthTextures, descriptorIdTextures;
        std::vector<std::array<std::weak_ptr<TextureState>,NamedTextureCount>> descriptorParameterTextures;
        std::vector<Buffer*> descriptorParameters;
        std::vector<size_t> descriptorParameterSizes;
        std::vector<std::weak_ptr<Buffer>> descriptorStorage;
        Image* depth = nullptr;
        ImageView* depthView = nullptr;
        bool depthInitialized = false;
        bool depthContentValid = false, stencilContentValid = false;
        // Pins every snapshot referenced by the preceding GPU submission of this slot.
        uint64_t retainedSerial = 0;
        std::vector<DrawRequest> retained;
        std::vector<PassRequest> retainedPasses;
    };
}
