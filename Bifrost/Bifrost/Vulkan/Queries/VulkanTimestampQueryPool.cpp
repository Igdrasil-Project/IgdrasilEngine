#include "VulkanTimestampQueryPool.h"
#include "../LogicalDevices/VulkanLogicalDevice.h"
namespace bifrost::vulkan
{
    VulkanTimestampQueryPool::VulkanTimestampQueryPool(VulkanLogicalDevice& device, uint32_t capacity, uint32_t family)
        : TimestampQueryPool(device,capacity,family,device.GetTimestampSupport(family))
    {
        vk::QueryPoolCreateInfo info{}; info.queryType = vk::QueryType::eTimestamp; info.queryCount = capacity;
        _pool = vk::raii::QueryPool(device.getInternal(),info);
    }
    bool VulkanTimestampQueryPool::TryReadInternal(uint32_t first, uint32_t count, std::vector<uint64_t>& values) const
    {
        auto result = _pool.getResults<uint64_t>(first,count,size_t(count)*16,16,
            vk::QueryResultFlagBits::e64 | vk::QueryResultFlagBits::eWithAvailability);
        if (result.result == vk::Result::eNotReady) return false;
        for (uint32_t index = 0; index < count; ++index) if (!result.value[index*2+1]) return false;
        std::vector<uint64_t> ready(count);
        for (uint32_t index = 0; index < count; ++index) ready[index] = result.value[index*2];
        values = std::move(ready); return true;
    }
    void VulkanTimestampQueryPool::Release()
    {
        if (getIsReleased()) return;
        // Caller synchronizes pool lifetime. In particular slot replacement/close already completes its fence.
        _pool.clear(); DeviceResource::Release();
    }
}
