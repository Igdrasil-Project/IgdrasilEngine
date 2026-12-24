#pragma once
#include "DeviceState.h"
#include "../../Core/Images/ImageAspect.h"
namespace bifrost { class Image; class ImageView; class Sampler; }
namespace bifrost::vulkan { class VulkanExternalImage; }
namespace bifrost::forge::detail
{
    struct TextureState
    {
        std::shared_ptr<DeviceState> owner;
        std::shared_ptr<TextureState> samplingSource;
        static std::shared_ptr<TextureState> Source(const std::shared_ptr<TextureState>& texture)
        { return texture && texture->samplingSource ? texture->samplingSource : texture; }
        uint32_t width = 0, height = 0;
        bool srgb = true;
        Image* image = nullptr;
        ImageView* view = nullptr;
        Sampler* sampler = nullptr;
        std::shared_ptr<vulkan::VulkanExternalImage> external;
        bool externalPublished = false;
        bool renderAttachment = false, initialized = false, contentValid = false;
        ImageAspect aspect = ImageAspect::Color;
        ~TextureState();
    };
}
