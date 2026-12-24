#include "VulkanLogicalDevice.h"
#include "../Queries/VulkanTimestampQueryPool.h"
namespace bifrost::vulkan
{
    TimestampSupport VulkanLogicalDevice::GetTimestampSupport(uint32_t family) const
    {
        if (getIsReleased()) throw std::logic_error("Device has been released.");
        const auto& physical = dynamic_cast<const VulkanPhysicalDevice&>(*getParent()).getInternal();
        const auto families = physical.getQueueFamilyProperties();
        if (family >= families.size()) throw std::out_of_range("Unknown timestamp queue family.");
        return {double(physical.getProperties().limits.timestampPeriod),families[family].timestampValidBits};
    }
    std::unique_ptr<TimestampQueryPool> VulkanLogicalDevice::CreateTimestampQueryPoolInternal(uint32_t capacity, uint32_t family)
    { return std::make_unique<VulkanTimestampQueryPool>(*this,capacity,family); }
}
