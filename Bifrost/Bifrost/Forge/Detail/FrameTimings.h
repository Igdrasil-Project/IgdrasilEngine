#pragma once
#include <chrono>
#include <cstdio>
#include <cstdlib>
namespace bifrost::detail
{
    // CPU wall times in ms. Allocation time is included in record.
    // Line format: serial, passes, fence, acquire, record, scene, descriptors,
    // compute, allocations, buffer count, command end, submit, present.
    struct FrameTimings
    {
        using Clock = std::chrono::steady_clock;
        using Stamp = Clock::time_point;
        static bool Enabled()
        {
            static const bool enabled = [] {
#ifdef _MSC_VER
                char flag[2]{}; size_t length{};
                return getenv_s(&length, flag, sizeof(flag), "SEP_FORGE_TIMINGS") == 0 && flag[0] == '1';
#else
                auto flag = std::getenv("SEP_FORGE_TIMINGS"); return flag && *flag == '1';
#endif
            }();
            return enabled;
        }
        static Stamp Start() { return Enabled() ? Clock::now() : Stamp{}; }
        static double Ms(Stamp start) { return Enabled() ? std::chrono::duration<double,std::milli>(Clock::now()-start).count() : 0; }
        double fence{}, acquire{}, record{}, scene{}, descriptors{}, compute{}, allocations{}, end{}, submit{}, present{};
        unsigned buffers{};
        size_t passCount{};
        void Log(unsigned long long serial, size_t passes) const
        {
            if (Enabled()) std::fprintf(stderr,"ForgeCPU %llu %zu %.4f %.4f %.4f %.4f %.4f %.4f %.4f %u %.4f %.4f %.4f\n",
                serial,passes,fence,acquire,record,scene,descriptors,compute,allocations,buffers,end,submit,present);
        }
    };
    inline thread_local FrameTimings cpuFrame;
}
