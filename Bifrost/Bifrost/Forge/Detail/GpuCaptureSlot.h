#pragma once
#include "../GpuFrameProfile.h"
namespace bifrost { class TimestampQueryPool; }
namespace bifrost::forge::detail
{
    struct GpuCaptureSlot
    {
        TimestampQueryPool* pool = nullptr;
        GpuFrameProfile frame;
        uint32_t queryCount = 0;
        bool recorded = false, pending = false;
    };
}
