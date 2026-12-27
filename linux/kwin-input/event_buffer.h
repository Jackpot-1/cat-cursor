// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include <cstdint>

// Compact, non-recording protocol: bits 0..2 held, 3..5 new presses, bit 6 wheel.
struct EventBuffer
{
    static constexpr std::uint32_t ButtonMask = 7;
    static constexpr std::uint32_t Scroll = 64;
    std::uint32_t pending = 0;

    void press(std::uint32_t button) { pending |= (button & ButtonMask) << 3; }
    void scroll() { pending |= Scroll; }
    void clear() { pending = 0; }
    std::uint32_t take(std::uint32_t held)
    {
        const auto result = (held & ButtonMask) | pending;
        clear();  // no event history or repeated clicks
        return result;
    }
};
