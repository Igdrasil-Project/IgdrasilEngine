#pragma once
#include "Frame.h"
#include "Detail/InputEvent.h"
#include "GpuFrameProfile.h"
#include "../Core/Queries/TimestampSupport.h"
namespace bifrost::forge
{
    class RenderContext;
    /// Context-associated window. Update returns false after close; empty BeginFrame means retry/suspended.
    class RenderWindow
    {
        friend class RenderContext;
        std::shared_ptr<detail::WindowState> _state;
    public:
        RenderWindow() = default;
        ~RenderWindow();
        RenderWindow(RenderWindow&&) noexcept;
        RenderWindow& operator=(RenderWindow&&) noexcept;
        RenderWindow(const RenderWindow&) = delete;
        RenderWindow& operator=(const RenderWindow&) = delete;
        bool Update();
        /// Hides and releases cursor bounds during camera look; restores its position on release.
        bool IsCursorCaptured() const;
        Frame BeginFrame();
        TimestampSupport GpuTimestampSupport() const;
        void SetGpuProfiling(bool enabled);
        const GpuFrameProfile* PeekGpuProfile(uint64_t& droppedProfiles, bool collect = true);
        void ConsumeGpuProfile(uint64_t serial);
        /// Logical client dimensions in the same units as cursor positions.
        void GetClientSize(int& width, int& height) const;
        void SetSize(uint32_t width, uint32_t height);
        void SetMinimized(bool minimized);
        void SetCursorCaptured(bool captured);
        uint32_t DrainInput(detail::InputEvent* destination, uint32_t capacity);
        void Close() noexcept;
    };
}
