#include "WindowState.h"
#include "RenderTargetState.h"
#include "../../Core/Frames/FrameLoop.h"
#include "../../Core/Commands/CommandBuffer.h"
#include "../../Core/Queries/TimestampQueryPool.h"
#include <algorithm>
namespace bifrost::forge::detail
{
    void WindowState::CollectGpuProfiles()
    {
        if (!loop || closed) return;
        for (uint32_t index = 0; index < slots.size(); ++index)
        {
            auto& capture = slots[index].gpu;
            // A GPU reset may not have executed yet: old availability cannot identify this capture generation.
            if (!capture.pending || !loop->IsSlotComplete(index)) continue;
            std::vector<uint64_t> values;
            if (!capture.pool->TryRead(0,capture.queryCount,values)) continue;
            const auto support = capture.pool->getSupport();
            capture.frame.milliseconds = support.Milliseconds(values[0],values[1]);
            for (size_t pass = 0; pass < capture.frame.passes.size(); ++pass)
                capture.frame.passes[pass].milliseconds = support.Milliseconds(values[2+pass*2],values[3+pass*2]);
            capture.pending = false;
            if (capture.frame.serial <= deliveredGpuSerial || (completedGpuProfile && capture.frame.serial <= completedGpuProfile->serial))
            { ++droppedGpuProfiles; capture.frame.passes.clear(); continue; }
            if (completedGpuProfile) ++droppedGpuProfiles;
            completedGpuProfile = std::move(capture.frame);
        }
    }
    void WindowState::BeginGpuCapture(std::vector<PassRequest>& passes)
    {
        auto& capture = slots.at(current.slot).gpu; capture.recorded = false;
        if (!gpuProfilingEnabled) return;
        if (capture.pending) { ++droppedGpuProfiles; capture.pending = false; }
        GpuFrameProfile frame; frame.serial = current.serial;
        size_t labelBytes = 0;
        for (auto& pass : passes)
        {
            if (!pass.compute)
            {
                std::vector<GpuPassSection> sections;
                auto cursor = pass.first;
                const auto defaultName = pass.gpuName.empty() ? (pass.target ? "Graphics" : "Window") : pass.gpuName;
                for (const auto& section : pass.gpuSections)
                {
                    if (section.first < cursor || section.first > pass.first+pass.count || section.count > pass.first+pass.count-section.first)
                        throw std::logic_error("GPU pass sections do not match queued geometry.");
                    if (cursor < section.first) sections.push_back({defaultName,cursor,section.first-cursor});
                    sections.push_back(section); cursor = section.first+section.count;
                }
                if (cursor < pass.first+pass.count || sections.empty()) sections.push_back({defaultName,cursor,pass.first+pass.count-cursor});
                pass.gpuSections = std::move(sections);
            }
            const auto width = pass.target ? pass.target->description.width : current.width;
            const auto height = pass.target ? pass.target->description.height : current.height;
            if (pass.compute) frame.passes.push_back({pass.gpuName.empty() ? "Compute" : pass.gpuName,1,width,height,0});
            else for (const auto& section : pass.gpuSections) frame.passes.push_back({section.name,0,width,height,0});
        }
        for (const auto& pass : frame.passes) labelBytes += pass.name.size();
        if (frame.passes.size() > 65536 || labelBytes > 64*1024*1024) throw std::length_error("GPU profile exceeds 65536 passes/64 MiB labels.");
        const auto count = uint32_t(2+frame.passes.size()*2);
        if (!capture.pool || capture.pool->getCapacity() < count)
        {
            uint32_t capacity = 16; while (capacity < count) capacity *= 2;
            auto* replacement = &owner->device->CreateTimestampQueryPool(capacity,owner->graphics->getFamilyIndex());
            if (capture.pool) owner->device->DestroyResource(*capture.pool);
            capture.pool = replacement;
        }
        capture.frame = std::move(frame); capture.queryCount = count;
        current.commands->ResetTimestamps(*capture.pool,0,count);
        current.commands->WriteTimestamp(*capture.pool,0,false); capture.recorded = true;
    }
    void WindowState::GpuTimestamp(uint32_t timing, bool end)
    {
        auto& capture = slots.at(current.slot).gpu;
        if (capture.recorded) current.commands->WriteTimestamp(*capture.pool,2+timing*2+(end ? 1 : 0),end);
    }
    void WindowState::EndGpuCapture()
    {
        auto& capture = slots.at(current.slot).gpu;
        if (capture.recorded) current.commands->WriteTimestamp(*capture.pool,1,true);
    }
    void WindowState::CommitGpuCapture()
    {
        auto& capture = slots.at(current.slot).gpu;
        capture.pending = capture.recorded; capture.recorded = false;
    }
}
