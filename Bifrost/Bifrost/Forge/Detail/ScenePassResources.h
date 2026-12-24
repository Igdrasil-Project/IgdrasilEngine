#pragma once
namespace bifrost { class Buffer; class DescriptorSet; class DescriptorPool; }
namespace bifrost::forge::detail
{
    struct ScenePassResources
    {
        Buffer* uniform = nullptr;
        DescriptorPool* pool = nullptr;
        DescriptorSet* set = nullptr;
    };
}
