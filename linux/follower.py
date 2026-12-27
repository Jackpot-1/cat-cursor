"""Platform-independent cursor follower and animation selector."""
import math
import random

class Follower:
    def __init__(self, x=0, y=0):
        self.x, self.y = x, y
        self.last = (x, y)
        self.side = -1
        self.idle = 0.0
        self.act = "idle"
        self.elapsed = 0.0
        self.hold = 0.0
        self.toy = "yarn"
        self.sounds = []
        self.napping = False

    def change(self, act, restart=False):
        if self.act != act or restart:
            self.act, self.elapsed = act, 0.0

    def step(self, dt, x, y, buttons=0, clicks=(), wheel=0,
             toy="yarn", naps=True, scale=0.8, durations=None):
        dt = min(.05, max(.001, dt))
        durations = durations or {}
        dx, dy = x-self.last[0], y-self.last[1]
        self.last = (x, y)
        motion = math.hypot(dx, dy)
        if abs(dx) > .5:
            self.side = 1 if dx > 0 else -1
        if motion > .5 or clicks or wheel:
            self.idle = 0
        else:
            self.idle += dt
        self.elapsed += dt
        self.hold = max(0, self.hold-dt)
        # Follow an offset behind the actual pointer using an independent spring.
        # The cursor itself never changes, and the pet catches up after movement.
        target_x = x - self.side * 26 * scale
        target_y = y + 12 * scale
        ex, ey = target_x-self.x, target_y-self.y
        error = math.hypot(ex, ey)
        f = 1-math.exp(-11*dt)
        self.x += ex*f
        self.y += ey*f
        moving = error > 7*scale or motion/dt > 35*scale

        if wheel:
            if self.act != "roll":
                self.sounds.append("roll")
            self.change("roll")
            self.hold = .7
        elif clicks:
            a = "bothPaws" if 2 in clicks else "rightPaw" if 3 in clicks else "leftPaw"
            self.change(a, True)
            self.hold = durations.get(a, .5)
            self.sounds.append(a)
        elif self.hold > 0:
            pass
        elif buttons & 0x100 and moving:
            self.change("drag")
        elif self.act == "wake" and self.elapsed < durations.get("wake", .9):
            pass
        elif moving:
            if self.act == "sleep":
                self.change("wake")
            else:
                self.change("run" if error/dt*f > 175*scale else "walk")
            self.napping = False
        elif naps and self.idle > (40 if toy == "none" else 80):
            self.change("sleep")
            self.napping = True
        elif self.idle > 1.25 and toy != "none":
            if toy == "any":
                if not self.act.startswith("play_"):
                    self.toy = random.choice(("yarn", "mouse", "feather", "fish"))
            else:
                self.toy = toy
            self.change("play_" + self.toy)
        elif self.idle > 6:
            # Alternate a brief stretch with an independently animated sit.
            if self.act == "stretch" and self.elapsed < durations.get("stretch", 1.3):
                pass
            elif self.act == "sit" and self.elapsed >= 12:
                self.change("stretch")
            else:
                self.change("sit")
        else:
            self.change("idle")
        return self.act

    def drain_sounds(self):
        sounds, self.sounds = self.sounds, []
        return sounds
