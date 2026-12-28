#pragma once
#include "../../Core/LogicalDevices/LogicalDevice.h"
#include "../../Utils/BifrostLogging.h"
#include <exception>

namespace bifrost::vulkan
{
    // Scoped to destruction of one retired allocation and its owned children
    // (e.g. descriptor sets). Independent manual Vulkan releases still wait.
    inline thread_local const LogicalDevice* retiringDevice = nullptr;

    // Destruction must continue even when a lost device cannot become idle.
    inline void WaitForResourceIdle(LogicalDevice& device) noexcept
    {
        if (retiringDevice == &device) return;
        try { if (!device.getIsReleased()) device.WaitIdle(); }
        catch (const std::exception& e) { BF_LOG_ERROR(e.what()); }
    }
}
