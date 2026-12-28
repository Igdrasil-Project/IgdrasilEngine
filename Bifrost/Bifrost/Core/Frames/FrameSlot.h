#pragma once
#include <cstdint>
namespace bifrost
{
    class CommandPool; class CommandBuffer; class Fence; class Semaphore;
    struct FrameSlot
    {
        CommandPool* pool = nullptr;
        CommandBuffer* commands = nullptr;
        Fence* completed = nullptr;
        Fence* acquired = nullptr;
        Semaphore* available = nullptr;
        uint64_t submittedSerial = 0;
        bool submitted = false, acquisitionPending = false;
    };
}
