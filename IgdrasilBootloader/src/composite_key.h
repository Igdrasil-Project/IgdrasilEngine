#pragma once

#include <cstddef>

namespace bootloader_payload
{
    template<std::size_t N>
    struct KeyBytes
    {
        static_assert(N > 0);
        unsigned char bytes[N];
    };

    // Read each leaf at runtime even when the arithmetic below is inlined.
    template<std::size_t N>
    inline KeyBytes<N> ReadKeyLeaf(const volatile unsigned char (&leaf)[N]) noexcept
    {
        KeyBytes<N> result{};
        for (std::size_t i = 0; i < N; ++i)
            result.bytes[i] = leaf[i];
        return result;
    }

    template<std::size_t N>
    constexpr KeyBytes<N> Xor(const KeyBytes<N>& left, const KeyBytes<N>& right) noexcept
    {
        KeyBytes<N> result{};
        for (std::size_t i = 0; i < N; ++i)
            result.bytes[i] = static_cast<unsigned char>(left.bytes[i] ^ right.bytes[i]);
        return result;
    }

    template<std::size_t N>
    constexpr KeyBytes<N> LMove(const KeyBytes<N>& left, std::size_t shift) noexcept
    {
        KeyBytes<N> result{};
        shift %= N;
        for (std::size_t i = 0; i < N; ++i)
            result.bytes[i] = left.bytes[(i + shift) % N];
        return result;
    }

    template<std::size_t N>
    constexpr KeyBytes<N> RMove(const KeyBytes<N>& left, std::size_t shift) noexcept
    {
        return LMove(left, N - shift % N);
    }

    template<std::size_t N>
    constexpr KeyBytes<N> LShift(const KeyBytes<N>& left, std::size_t shift) noexcept
    {
        KeyBytes<N> result{};
        const auto cycle = shift % 8;
        for (std::size_t i = 0; i < N; ++i)
        {
            const unsigned int value = left.bytes[i];
            result.bytes[i] = static_cast<unsigned char>((value << cycle) | (value >> (8 - cycle)));
        }
        return result;
    }

    template<std::size_t N>
    constexpr KeyBytes<N> RShift(const KeyBytes<N>& left, std::size_t shift) noexcept
    {
        return LShift(left, 8 - shift % 8);
    }

    template<std::size_t L, std::size_t R>
    constexpr KeyBytes<L + R> Concat(const KeyBytes<L>& left, const KeyBytes<R>& right) noexcept
    {
        KeyBytes<L + R> result{};
        for (std::size_t i = 0; i < L; ++i)
            result.bytes[i] = left.bytes[i];
        for (std::size_t i = 0; i < R; ++i)
            result.bytes[L + i] = right.bytes[i];
        return result;
    }
}
