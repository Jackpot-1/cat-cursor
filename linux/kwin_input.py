"""Optional native KWin mouse-only input plugin client.

Only one asynchronous request can be outstanding. The compositor never waits
for the companion and the companion never blocks its animation tick on input.
"""
import time

PLUGIN = "catcursorinput"
MANAGER = "org.kde.KWin.Plugins"
PATH = "/org/catcursor/Input"
INTERFACE = "org.catcursor.Input1"


class KWinInput:
    def __init__(self, bus, owner, gio, glib):
        self.bus, self.owner, self.gio, self.glib = bus, owner, gio, glib
        self.installed = self.loaded_by_us = self.available = False
        self.pending = self.enabled = self.closed = False
        self.held = self.presses = self.wheel = 0
        self.generation = 0
        self.retry_at = 0
        try:
            # No optional plugin installed: remain in movement-only mode.
            result = self._sync("/Plugins", "org.freedesktop.DBus.Properties", "Get",
                                "(ss)", (MANAGER, "AvailablePlugins"))
            if PLUGIN not in result.unpack()[0]:
                return
            self.installed = True
            result = self._sync("/Plugins", MANAGER, "LoadPlugin", "(s)", (PLUGIN,))
            self.loaded_by_us = bool(result.unpack()[0])
        except Exception:
            # Version mismatch, missing service, or absent plugin are nonfatal.
            pass

    def _sync(self, path, iface, method, signature=None, values=()):
        params = self.glib.Variant(signature, values) if signature else None
        return self.bus.call_sync(self.owner, path, iface, method, params, None,
                                  self.gio.DBusCallFlags.NONE, 1500, None)

    def _async(self, method, callback=None, data=None):
        self.bus.call(self.owner, PATH, INTERFACE, method, None, None,
                      self.gio.DBusCallFlags.NONE, 750, None, callback, data)

    def _clear(self):
        self.held = self.presses = self.wheel = 0

    def _on_result(self, connection, result, generation):
        self.pending = False
        try:
            bits, = connection.call_finish(result).unpack()
            if type(bits) is not int or not 0 <= bits <= 127:
                raise ValueError("bad KWin input packet")
            if self.closed or not self.enabled or generation != self.generation:
                return
            self.held = bits & 7
            self.presses |= (bits >> 3) & 7
            self.wheel |= (bits >> 6) & 1
            self.available = True
        except Exception:
            self.available = False
            self._clear()
            self.retry_at = time.monotonic() + 2

    def read(self, enabled=True):
        if self.closed or not self.installed:
            return (0, (), 0)
        if not enabled:
            if self.enabled:
                self.enabled = False
                self.generation += 1
                self._clear()
                try:
                    self._async("Release")
                except Exception:
                    pass
            return (0, (), 0)
        self.enabled = True
        if not self.pending and time.monotonic() >= self.retry_at:
            self.pending = True
            try:
                self._async("TakeEvents", self._on_result, self.generation)
            except Exception:
                self.pending = self.available = False
                self._clear()
                self.retry_at = time.monotonic() + 2
        # Translate to the platform-independent follower's existing XInput mask.
        held = self.held << 8
        clicks = tuple(i+1 for i in range(3) if self.presses & (1 << i))
        wheel = self.wheel
        self.presses = self.wheel = 0
        return held, clicks, wheel

    @property
    def status(self):
        if self.available:
            return "KDE Wayland · Global clicks and scrolling available"
        if self.installed:
            return "KDE Wayland · Input extension not responding (check KWin version)"
        return "KDE Wayland · Movement only; install the optional KWin input extension"

    def close(self):
        self.closed = True
        self.enabled = False
        self.generation += 1
        self._clear()
        if not self.installed:
            return
        try:
            self._sync(PATH, INTERFACE, "Release")
        except Exception:
            pass
        if self.loaded_by_us:
            try:
                self._sync("/Plugins", MANAGER, "UnloadPlugin", "(s)", (PLUGIN,))
            except Exception:
                pass
            self.loaded_by_us = False
