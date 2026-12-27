import unittest
from follower import Follower

class FollowerTests(unittest.TestCase):
    def test_trails_then_catches_up(self):
        f=Follower(0,0)
        self.assertIn(f.step(.016,300,100),("walk","run"))
        self.assertLess(f.x,150)
        for _ in range(150): f.step(.016,300,100)
        self.assertAlmostEqual(f.x,300-26*.8,delta=1)
        self.assertAlmostEqual(f.y,100+12*.8,delta=1)

    def test_left_and_right_attacks(self):
        f=Follower()
        self.assertEqual(f.step(.016,0,0,clicks=[1]),"leftPaw")
        self.assertEqual(f.step(.016,0,0,clicks=[3]),"rightPaw")
        self.assertEqual(f.drain_sounds(),["leftPaw","rightPaw"])

    def test_global_scroll_roll_then_resume(self):
        f=Follower()
        self.assertEqual(f.step(.016,0,0,wheel=1),"roll")
        for _ in range(10):
            self.assertEqual(f.step(.016,0,0),"roll")
        for _ in range(120):
            f.step(.016,0,0)
        self.assertEqual(f.act,"play_yarn")

    def test_uninterrupted_idle_play_and_naps(self):
        f=Follower()
        for _ in range(120):
            f.step(.016,0,0)
        self.assertEqual(f.act,"play_yarn")
        for _ in range(60*60):
            self.assertEqual(f.step(1/60,0,0),"play_yarn")
        for _ in range(20*60):
            f.step(1/60,0,0)
        self.assertEqual(f.act,"sleep")
        self.assertEqual(f.step(.016,300,0),"wake")

    def test_no_toy_and_naps_disabled(self):
        f=Follower()
        modes=set()
        for _ in range(90*60):
            modes.add(f.step(1/60,0,0,toy="none",naps=False))
        self.assertIn("idle",modes)
        self.assertIn("sit",modes)
        self.assertIn("stretch",modes)
        self.assertNotIn("sleep",modes)
        self.assertFalse(any(x.startswith("play") for x in modes))

if __name__=="__main__":
    unittest.main()
