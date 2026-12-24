#include "Frame.h"
#include "Detail/WindowState.h"
#include "Detail/SceneLightingData.h"
#include <algorithm>
#include <cmath>
#include <stdexcept>
namespace bifrost::forge
{
    void Frame::SetLighting(std::vector<LightData> lights, const std::array<float,4>& ambient)
    {
        CheckActive();
        if (_passActive) throw std::logic_error("Set scene lighting outside an active graphics pass.");
        if (_passes.empty() && !_draws.empty()) throw std::logic_error("Set lighting before implicit window draws, or use explicit passes.");
        const auto limit = (std::min)(uint32_t(65536),_window->owner->device->getParent()->getProperties().limits.maxStorageBufferRange/uint32_t(sizeof(LightData)));
        if (lights.size() > limit) throw std::length_error("Scene light count exceeds 65536/device maxStorageBufferRange; lights are never truncated.");
        for (auto v : ambient) if (!std::isfinite(v) || v < 0) throw std::invalid_argument("Ambient color/intensity must be finite and nonnegative.");
        for (const auto& light : lights)
        {
            for (const auto* field : {&light.positionRange,&light.directionType,&light.colorIntensity,&light.parameters})
                for (auto v : *field) if (!std::isfinite(v)) throw std::invalid_argument("Light data must be finite.");
            const auto type = light.directionType[3];
            if (type != 0 && type != 1 && type != 2) throw std::invalid_argument("Rune light type must be 0,1,2.");
            for (auto v : light.colorIntensity) if (v < 0) throw std::invalid_argument("Light color/intensity must be nonnegative.");
            if (light.parameters[2] != 0 || light.parameters[3] != 0) throw std::invalid_argument("Reserved light parameters must be zero.");
            if (type == 0)
            { for (auto v : light.positionRange) if (v != 0) throw std::invalid_argument("Directional position/range must be zero."); }
            else if (light.positionRange[3] <= 0) throw std::invalid_argument("Local light range must be positive.");
            const auto& d = light.directionType; const auto length = d[0]*d[0]+d[1]*d[1]+d[2]*d[2];
            if (type == 1 ? length != 0 : std::abs(length-1) > 0.001f) throw std::invalid_argument("Light direction must be normalized (zero for point lights).");
            if (type == 2)
            {
                if (light.parameters[0] > 1 || light.parameters[1] <= 0 || light.parameters[0] < light.parameters[1])
                    throw std::invalid_argument("Spotlight cosines must satisfy 0 < outer <= inner <= 1.");
            }
            else for (auto v : light.parameters) if (v != 0) throw std::invalid_argument("Unused spotlight parameters must be zero.");
        }
        auto data = std::make_shared<detail::SceneLightingData>(); data->lights = std::move(lights); data->ambient = ambient;
        _lighting = std::move(data);
    }
}
