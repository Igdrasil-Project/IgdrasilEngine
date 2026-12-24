#pragma once
#include <cmath>
#include <cstdint>
namespace bifrost
{
    struct TimestampSupport
    {
        double periodNanoseconds = 0;
        uint32_t validBits = 0;
        bool IsSupported() const { return validBits > 0 && validBits <= 64 && std::isfinite(periodNanoseconds) && periodNanoseconds > 0; }
        double Milliseconds(uint64_t start, uint64_t end) const
        {
            if (!IsSupported()) return 0;
            const auto mask = validBits == 64 ? UINT64_MAX : (uint64_t(1) << validBits) - 1;
            return double((end-start) & mask) * periodNanoseconds * 1e-6;
        }
    };
}
