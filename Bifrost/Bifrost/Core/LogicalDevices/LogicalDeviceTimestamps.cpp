#include "LogicalDevice.h"
#include "../Queries/TimestampQueryPool.h"
#include <algorithm>
namespace bifrost
{
    std::unique_ptr<TimestampQueryPool> LogicalDevice::CreateTimestampQueryPoolInternal(uint32_t, uint32_t)
    { throw std::logic_error("This backend does not implement timestamp queries."); }
    TimestampQueryPool& LogicalDevice::CreateTimestampQueryPool(uint32_t capacity, uint32_t family)
    {
        if (getIsReleased()) throw std::logic_error("Device has been released.");
        if (!capacity || std::none_of(_queues.begin(),_queues.end(),[family](const auto& queue) { return queue->getFamilyIndex() == family && !queue->getIsReleased(); }))
            throw std::invalid_argument("Timestamp queries require positive capacity and an enabled queue family.");
        if (!GetTimestampSupport(family).IsSupported()) throw std::logic_error("Queue does not support GPU timestamps.");
        auto resource = CreateTimestampQueryPoolInternal(capacity,family);
        if (!resource) throw std::runtime_error("Backend returned an empty timestamp pool.");
        auto& result = *resource; _resources.push_back(std::move(resource)); return result;
    }
}
