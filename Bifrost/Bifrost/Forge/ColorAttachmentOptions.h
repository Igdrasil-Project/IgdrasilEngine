#pragma once
#include "../Core/Rendering/AttachmentLoadOperation.h"
#include "../Core/Rendering/AttachmentStoreOperation.h"
#include <array>
#include <cstdint>
namespace bifrost::forge
{
    struct ColorAttachmentOptions
    {
        AttachmentLoadOperation load = AttachmentLoadOperation::Clear;
        AttachmentStoreOperation store = AttachmentStoreOperation::Store;
        std::array<float,4> clear{};
        std::array<uint32_t,4> clearUint{};
    };
}
