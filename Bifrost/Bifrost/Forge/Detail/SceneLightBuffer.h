#pragma once
#include <vector>
namespace bifrost { class Buffer; }
namespace bifrost::forge::detail
{
    struct SceneLightBuffer
    {
        Buffer* buffer = nullptr;
        // Geometric capacity growth keeps the old prefix until window close, avoiding idle-on-release.
        std::vector<Buffer*> retired;
    };
}
