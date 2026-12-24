#include "CommandBuffer.h"
#include "CommandPool.h"
#include "../Queries/TimestampQueryPool.h"
namespace bifrost
{
    void CommandBuffer::ResetTimestampsInternal(TimestampQueryPool&, uint32_t, uint32_t)
    { throw std::logic_error("Backend does not implement timestamp reset."); }
    void CommandBuffer::WriteTimestampInternal(TimestampQueryPool&, uint32_t, bool)
    { throw std::logic_error("Backend does not implement timestamp writes."); }
    void CommandBuffer::ResetTimestamps(TimestampQueryPool& pool, uint32_t first, uint32_t count)
    {
        EnsureAlive();
        if (_state != CommandBufferState::Recording || _rendering) throw std::logic_error("Timestamp reset requires recording outside rendering.");
        if (pool.getIsReleased() || &pool.getDevice() != &_pool.getDevice() || pool.getFamilyIndex() != _pool.getProperties().familyIndex ||
            !count || first >= pool.getCapacity() || count > pool.getCapacity()-first) throw std::invalid_argument("Invalid timestamp reset range/device/family.");
        ResetTimestampsInternal(pool,first,count);
    }
    void CommandBuffer::WriteTimestamp(TimestampQueryPool& pool, uint32_t index, bool end)
    {
        EnsureAlive();
        if (_state != CommandBufferState::Recording) throw std::logic_error("Timestamp writes require recording.");
        if (pool.getIsReleased() || &pool.getDevice() != &_pool.getDevice() || pool.getFamilyIndex() != _pool.getProperties().familyIndex || index >= pool.getCapacity())
            throw std::invalid_argument("Invalid timestamp query index/device/family.");
        WriteTimestampInternal(pool,index,end);
    }
}
