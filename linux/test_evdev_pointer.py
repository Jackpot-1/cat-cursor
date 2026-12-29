import json
import unittest

import evdev_pointer as P

RECTS = [(0, 0, 2560, 1440), (2560, 0, 2560, 1440), (5120, 0, 1920, 1080)]
ev = lambda kind, code, value: P.EVENT.pack(0, 0, kind, code, value)


class ReckonerTest(unittest.TestCase):
    def test_unknown_until_synced(self):
        r = P.Reckoner(1.0)
        r.move(5, 5, RECTS)
        self.assertIsNone(r.coords)

    def test_moves_and_scales(self):
        r = P.Reckoner(0.5)
        r.sync(100, 100)
        r.move(10, -20, RECTS)
        self.assertEqual(r.coords, (105, 90))

    def test_crosses_to_next_output(self):
        r = P.Reckoner(1.0)
        r.sync(2550, 700)
        r.move(30, 0, RECTS)
        self.assertEqual(r.coords, (2580, 700))

    def test_clamps_at_layout_edge(self):
        r = P.Reckoner(1.0)
        r.sync(10, 10)
        r.move(-500, -500, RECTS)
        self.assertEqual(r.coords, (0, 0))

    def test_clamps_into_current_output_over_a_void(self):
        r = P.Reckoner(1.0)
        r.sync(5100, 1400)
        r.move(100, 0, RECTS)
        self.assertEqual(r.coords, (5119, 1400))


class MouseTest(unittest.TestCase):
    def test_buttons_wheel_motion(self):
        m = P.Mouse(pattern="/nonexistent/*")
        m.feed(ev(1, 0x110, 1) + ev(2, 0, 4) + ev(2, 1, -3) + ev(2, 8, -1))
        self.assertEqual(m.read(), (0x100, [1], -1, 4, -3))
        m.feed(ev(1, 0x110, 0))
        self.assertEqual(m.read(), (0, [], 0, 0, 0))

    def test_keyboard_keys_ignored(self):
        m = P.Mouse(pattern="/nonexistent/*")
        m.feed(ev(1, 30, 1))
        self.assertEqual(m.read(), (0, [], 0, 0, 0))

    def test_capability_bits(self):
        self.assertTrue(P.has_bit("1f0000 0 0 0 0", 0x110, 64))
        self.assertFalse(P.has_bit("120013", 0x110, 64))


class ResyncTest(unittest.TestCase):
    def test_policy(self):
        due = P.resync_due
        self.assertTrue(due(synced=False, moved=False, idle=0, since=1))
        self.assertFalse(due(synced=False, moved=False, idle=0, since=.1))
        self.assertTrue(due(synced=True, moved=True, idle=1, since=30))
        self.assertFalse(due(synced=True, moved=False, idle=9, since=99))
        self.assertFalse(due(synced=True, moved=True, idle=.1, since=99))
        self.assertFalse(due(synced=True, moved=True, idle=1, since=5))


def event(output, window, ws="ws-1"):
    return (json.dumps({"event": "workspaces", "data": [
        {"id": "ws-9", "output": "X", "focused": False, "focused_window": "z"},
        {"id": ws, "output": output, "focused": True, "focused_window": window}]}) + "\n").encode()

class FocusTest(unittest.TestCase):
    def test_first_snapshot_is_not_a_change(self):
        self.assertFalse(P.FocusTracker().feed(event("A", "1")))

    def test_output_or_window_change_is(self):
        t = P.FocusTracker(); t.feed(event("A", "1"))
        self.assertTrue(t.feed(event("B", "2", "ws-2")))
        self.assertTrue(t.feed(event("B", "3", "ws-2")))
        self.assertFalse(t.feed(event("B", "3", "ws-2")))

    def test_partial_lines_and_junk(self):
        t = P.FocusTracker(); t.feed(event("A", "1"))
        line = event("B", "2")
        self.assertFalse(t.feed(b"not json\n[1]\n" + line[:10]))
        self.assertTrue(t.feed(line[10:]))

    def test_probe_policy(self):
        due = P.focus_probe_due
        self.assertTrue(due(pending=True, since_click=5, since_probe=5))
        self.assertFalse(due(pending=False, since_click=5, since_probe=5))
        self.assertFalse(due(pending=True, since_click=.1, since_probe=5))
        self.assertFalse(due(pending=True, since_click=5, since_probe=.1))

if __name__ == "__main__":
    unittest.main()
