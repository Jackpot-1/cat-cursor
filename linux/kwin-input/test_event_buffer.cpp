#include "event_buffer.h"
#include <cassert>

int main()
{
    EventBuffer buffer;
    assert(buffer.take(0) == 0);
    buffer.press(1);
    assert(buffer.take(1) == 9); // left press and held
    assert(buffer.take(1) == 1); // held alone, no repeated attacks
    buffer.press(4);
    buffer.scroll();
    assert(buffer.take(0) == (32 | 64)); // right attack and wheel
    assert(buffer.take(0) == 0);
    buffer.press(2);
    buffer.clear(); // lease expiry / lock discards pending input
    assert(buffer.take(0) == 0);
    buffer.press(128);
    assert(buffer.take(128) == 0); // unsupported extra buttons
}
