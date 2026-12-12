#include "Frame.h"
#include "Detail/WindowState.h"
#include <stdexcept>
namespace bifrost::forge
{
    namespace
    {
        void ValidateLabel(const std::string& name)
        { if (name.empty() || name.size() > 65535) throw std::invalid_argument("GPU label must contain 1..65535 UTF-8 bytes."); }
    }
    void Frame::BeginGpuSection(const std::string& name)
    {
        CheckActive();
        if (!_window->gpuProfilingEnabled) return;
        ValidateLabel(name);
        if (!_passActive || _gpuSectionActive) throw std::logic_error("GPU sections require an active graphics pass and cannot be nested.");
        _passes.back().gpuSections.push_back({name,_draws.size(),0}); _gpuSectionActive = true;
    }
    void Frame::EndGpuSection()
    {
        CheckActive();
        if (!_window->gpuProfilingEnabled) return;
        if (!_passActive || !_gpuSectionActive) throw std::logic_error("No GPU pass section is active.");
        auto& section = _passes.back().gpuSections.back(); section.count = _draws.size()-section.first; _gpuSectionActive = false;
    }
    void Frame::LabelGpuPass(const std::string& name)
    {
        CheckActive();
        if (!_window->gpuProfilingEnabled) return;
        ValidateLabel(name);
        if (_passes.empty() || (!_passActive && !_passes.back().compute)) throw std::logic_error("GPU label requires an active pass or the latest dispatch.");
        _passes.back().gpuName = name;
    }
}
