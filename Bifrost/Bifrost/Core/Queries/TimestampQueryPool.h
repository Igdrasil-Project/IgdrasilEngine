#pragma once
#include "../Resources/DeviceResource.h"
#include "TimestampSupport.h"
#include <vector>
namespace bifrost
{
    /// Device-owned timestamps for one queue family. Caller must complete GPU use before releasing/resetting.
    class TimestampQueryPool : public DeviceResource
    {
        uint32_t _capacity, _family;
        TimestampSupport _support;
    protected:
        TimestampQueryPool(LogicalDevice& device, uint32_t capacity, uint32_t family, TimestampSupport support)
            : DeviceResource(device), _capacity(capacity), _family(family), _support(support) {}
        virtual bool TryReadInternal(uint32_t first, uint32_t count, std::vector<uint64_t>& values) const = 0;
    public:
        uint32_t getCapacity() const { return _capacity; }
        uint32_t getFamilyIndex() const { return _family; }
        TimestampSupport getSupport() const { return _support; }
        /// Never waits. Call only after the submission using this generation has completed; availability alone cannot identify resets.
        bool TryRead(uint32_t first, uint32_t count, std::vector<uint64_t>& values) const
        {
            EnsureAlive();
            if (!count || first >= _capacity || count > _capacity-first) throw std::out_of_range("Timestamp query range exceeds pool capacity.");
            return TryReadInternal(first,count,values);
        }
    };
}
