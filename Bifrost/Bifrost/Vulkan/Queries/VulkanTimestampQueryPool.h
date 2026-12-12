#pragma once
#include "../../Core/Queries/TimestampQueryPool.h"
#include <vulkan/vulkan_raii.hpp>
namespace bifrost::vulkan
{
    class VulkanLogicalDevice;
    class VulkanTimestampQueryPool final : public TimestampQueryPool
    {
        vk::raii::QueryPool _pool = nullptr;
    protected:
        bool TryReadInternal(uint32_t first, uint32_t count, std::vector<uint64_t>& values) const override;
    public:
        VulkanTimestampQueryPool(VulkanLogicalDevice& device, uint32_t capacity, uint32_t family);
        ~VulkanTimestampQueryPool() override { Release(); }
        const vk::raii::QueryPool& getInternal() const { return _pool; }
        void Release() override;
    };
}
