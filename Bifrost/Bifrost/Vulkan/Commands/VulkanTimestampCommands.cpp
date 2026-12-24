#include "VulkanCommandBuffer.h"
#include "../Queries/VulkanTimestampQueryPool.h"
namespace bifrost::vulkan
{
    void VulkanCommandBuffer::ResetTimestampsInternal(TimestampQueryPool& pool, uint32_t first, uint32_t count)
    { _buffer.resetQueryPool(*dynamic_cast<VulkanTimestampQueryPool&>(pool).getInternal(),first,count); }
    void VulkanCommandBuffer::WriteTimestampInternal(TimestampQueryPool& pool, uint32_t index, bool end)
    { _buffer.writeTimestamp(end ? vk::PipelineStageFlagBits::eBottomOfPipe : vk::PipelineStageFlagBits::eTopOfPipe,
        *dynamic_cast<VulkanTimestampQueryPool&>(pool).getInternal(),index); }
}
