#include "RenderWindow.h"
#include "Detail/WindowState.h"
#include <stdexcept>
namespace bifrost::forge
{
    TimestampSupport RenderWindow::GpuTimestampSupport() const
    {
        if (!_state || _state->closed) throw std::logic_error("Forge window is closed.");
        return _state->owner->device->GetTimestampSupport(_state->owner->graphics->getFamilyIndex());
    }
    void RenderWindow::SetGpuProfiling(bool enabled)
    {
        if (!_state || _state->closed) throw std::logic_error("Forge window is closed.");
        if (_state->active) throw std::logic_error("Change GPU profiling outside an acquired frame.");
        if (enabled && !GpuTimestampSupport().IsSupported()) throw std::logic_error("The selected queue does not support GPU timestamps.");
        _state->gpuProfilingEnabled = enabled;
    }
    const GpuFrameProfile* RenderWindow::PeekGpuProfile(uint64_t& droppedProfiles, bool collect)
    {
        if (!_state || _state->closed) throw std::logic_error("Forge window is closed.");
        if (collect) _state->CollectGpuProfiles();
        droppedProfiles = _state->droppedGpuProfiles;
        return _state->completedGpuProfile ? &*_state->completedGpuProfile : nullptr;
    }
    void RenderWindow::ConsumeGpuProfile(uint64_t serial)
    {
        if (!_state || !_state->completedGpuProfile || _state->completedGpuProfile->serial != serial)
            throw std::logic_error("GPU profile serial changed before consumption.");
        _state->deliveredGpuSerial = serial; _state->completedGpuProfile.reset();
    }
}
