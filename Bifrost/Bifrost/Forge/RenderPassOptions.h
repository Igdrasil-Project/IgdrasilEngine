#pragma once
#include "../Core/Rendering/AttachmentLoadOperation.h"
#include "ColorAttachmentOptions.h"
#include <vector>
#include <cstddef>
#include "../Core/Rendering/AttachmentStoreOperation.h"
namespace bifrost::forge
{
    struct RenderPassOptions
    {
        AttachmentLoadOperation colorLoad = AttachmentLoadOperation::Clear, depthLoad = AttachmentLoadOperation::Clear, stencilLoad = AttachmentLoadOperation::Clear;
        AttachmentStoreOperation colorStore = AttachmentStoreOperation::Store, depthStore = AttachmentStoreOperation::Store, stencilStore = AttachmentStoreOperation::Store;
        std::vector<ColorAttachmentOptions> colors;
        AttachmentLoadOperation ColorLoad(std::size_t index) const { return colors.empty() ? colorLoad : colors.at(index).load; }
        AttachmentStoreOperation ColorStore(std::size_t index) const { return colors.empty() ? colorStore : colors.at(index).store; }
        float clearDepth = 1;
        uint32_t clearStencil = 0;
    };
}
