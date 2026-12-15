#include "Texture.h"
#include "../Core/Images/Image.h"
#include "Detail/TextureState.h"
#include "Detail/ColorFormats.h"
#include "Detail/DeviceState.h"
#include "TextureData.h"
#include "../Core/Buffers/Buffer.h"
#include "../Core/Commands/CommandBuffer.h"
#include "../Core/Images/Image.h"
#include "../Core/Images/ImageView.h"
#include "../Core/Samplers/Sampler.h"
#include "../Utils/BifrostLogging.h"
#include "../Vulkan/Forge/VulkanExternalImage.h"
#include <stdexcept>
namespace bifrost::forge::detail
{
    TextureState::~TextureState()
    {
        try
        {
            if (sampler) owner->device->DestroyResource(*sampler);
            if (view && !samplingSource) owner->device->DestroyResource(*view);
            if (image && !external && !samplingSource) owner->device->DestroyResource(*image);
            external.reset();
        }
        catch (const std::exception& e) { BF_LOG_ERROR(e.what()); }
    }
}

namespace bifrost::forge
{
    Texture Texture::WithSampler(const SamplerProperties& options) const
    {
        if (!_state) throw std::invalid_argument("Empty sampled texture.");
        auto source = detail::TextureState::Source(_state);
        if (source->external) throw std::invalid_argument("External interop textures retain their original publication sampler.");
        if (static_cast<unsigned>(options.minFilter) > 1 || static_cast<unsigned>(options.magFilter) > 1 || static_cast<unsigned>(options.addressU) > 3 || static_cast<unsigned>(options.addressV) > 3)
            throw std::invalid_argument("Invalid sampled-view options.");
        if (detail::IsUnsignedColor(ColorFormat()) && (options.minFilter != Filter::Nearest || options.magFilter != Filter::Nearest)) throw std::invalid_argument("Integer sampled views require nearest filtering.");
        auto view = std::make_shared<detail::TextureState>(); view->owner = source->owner; view->samplingSource = source;
        view->width = source->width; view->height = source->height; view->aspect = source->aspect; view->srgb = source->srgb;
        view->image = source->image; view->view = source->view; view->renderAttachment = source->renderAttachment;
        auto settings = options; if (detail::IsUnsignedColor(ColorFormat())) settings.borderColor = BorderColor::IntTransparentBlack;
        view->sampler = &view->owner->device->CreateSampler(settings);
        Texture result; result._state = std::move(view); return result;
    }
    Format Texture::ColorFormat() const { if (!_state) throw std::logic_error("Empty texture."); return _state->aspect == ImageAspect::Color ? _state->image->getProperties().format : Format::Undefined; }
    void Texture::Update(const TextureData& data)
    {
        if (_state && _state->samplingSource) throw std::logic_error("Sampled views are immutable; update their source texture.");
        if (_state && _state->renderAttachment) throw std::logic_error("Render target attachments cannot be updated as RGBA8 textures.");
        if (_state && _state->external) throw std::logic_error("Published external textures are immutable.");
        if (!_state || !_state->image || !_state->owner)
            throw std::logic_error("Texture handle is empty.");
        const auto& properties = _state->image->getProperties();
        if (properties.type != ImageType::Image2D || properties.arrayLayers != 1)
            throw std::logic_error("This update API only supports 2D textures.");
        if (data.width != _state->width || data.height != _state->height || data.srgb != _state->srgb ||
            !data.width || !data.height || uint64_t(data.width) * data.height > SIZE_MAX / 4 ||
            uint64_t(data.width) * data.height * 4 != data.rgba.size())
            throw std::invalid_argument("Texture updates must preserve dimensions, color-space and tightly packed RGBA8 size.");

        const Extent3D extent{data.width, data.height, 1};
        _state->owner->Upload(data.rgba.data(), data.rgba.size(), [&](CommandBuffer& commands, Buffer& staging)
        {
            ImageMemoryBarrier image{};
            image.image = _state->image;
            image.oldLayout = ImageLayout::ShaderReadOnlyOptimal;
            image.newLayout = ImageLayout::TransferDestinationOptimal;
            image.sourceAccess = AccessFlags::ShaderRead;
            image.destinationAccess = AccessFlags::TransferWrite;
            PipelineBarrierInfo begin{};
            begin.sourceStages = PipelineStage::AllCommands;
            begin.destinationStages = PipelineStage::Transfer;
            begin.imageBarriers = {image};
            commands.PipelineBarrier(begin);

            BufferImageCopyRegion copy{};
            copy.imageExtent = extent;
            commands.CopyBufferToImage(staging, *_state->image, image.newLayout, {copy});

            image.oldLayout = image.newLayout;
            image.newLayout = ImageLayout::ShaderReadOnlyOptimal;
            image.sourceAccess = AccessFlags::TransferWrite;
            image.destinationAccess = AccessFlags::ShaderRead;
            PipelineBarrierInfo ready{};
            ready.sourceStages = PipelineStage::Transfer;
            ready.destinationStages = PipelineStage::AllCommands;
            ready.imageBarriers = {image};
            commands.PipelineBarrier(ready);
        });
    }
}
