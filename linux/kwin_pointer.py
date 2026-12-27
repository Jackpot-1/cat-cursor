"""KWin Wayland logical pointer bridge, with no input capture or permissions."""
import json
import math
import os
from pathlib import Path
import tempfile

XML = """<node><interface name="org.catcursor.Pointer">
<method name="Position"><arg name="x" type="s" direction="in"/>
<arg name="y" type="s" direction="in"/></method>
</interface></node>"""
PATH = "/org/catcursor/Pointer"
SERVICE = "org.kde.KWin"
SCRIPTING = "org.kde.kwin.Scripting"

class KWinPointer:
    opcode = None  # KWin scripting exposes position, but not mouse buttons/wheel.

    def __init__(self, gio, glib, script_path=None):
        self.gio, self.glib = gio, glib
        self.coords = None
        self.registration = 0
        self.name = "cat-cursor-" + str(os.getpid())
        self.loaded = False
        self.temp = None
        self.bus = gio.bus_get_sync(gio.BusType.SESSION, None)
        try:
            self.owner = self.bus.call_sync(
                "org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", "GetNameOwner",
                glib.Variant("(s)", (SERVICE,)), None,
                gio.DBusCallFlags.NONE, 3000, None).unpack()[0]
            info = gio.DBusNodeInfo.new_for_xml(XML)
            # Keep the introspection object alive for the lifetime of the export.
            self.info = info
            self.registration = self.bus.register_object(
                PATH, info.interfaces[0], self._position, None, None)
            self.temp = tempfile.TemporaryDirectory(prefix="cat-cursor-")
            source = Path(script_path or Path(__file__).with_name("kwin_pointer.js")).read_text()
            script = Path(self.temp.name) / "pointer.js"
            source = source.replace('"__RECEIVER__"', json.dumps(self.bus.get_unique_name()))
            script.write_text(source)
            result = self._call("/Scripting", SCRIPTING, "loadScript",
                                "(ss)", (str(script), self.name))
            sid = result.unpack()[0]
            if sid < 0:
                raise RuntimeError("KWin refused to load the cursor script")
            self.loaded = True
            # Plasma 6. Older Plasma 5 uses /<id>.
            self._call("/Scripting/Script" + str(sid), "org.kde.kwin.Script", "run")
        except Exception:
            self.close()
            raise

    def _call(self, path, interface, method, signature=None, values=()):
        params = self.glib.Variant(signature, values) if signature else None
        return self.bus.call_sync(SERVICE, path, interface, method, params, None,
                                  self.gio.DBusCallFlags.NONE, 3000, None)

    def _position(self, connection, sender, path, interface, method, params, invocation):
        # Only the compositor that loaded this script can update the pet.
        if sender != self.owner:
            invocation.return_dbus_error("org.catcursor.Pointer.Denied", "Not KWin")
            return
        try:
            x, y = map(float, params.unpack())
            if not all(math.isfinite(v) and abs(v) < 1000000 for v in (x, y)):
                raise ValueError("invalid coordinates")
            self.coords = (x, y)
        except (TypeError, ValueError):
            invocation.return_dbus_error("org.catcursor.Pointer.Invalid", "Invalid position")
            return
        # Delay acknowledgement by one frame. KWin keeps at most one call
        # outstanding, so high-polling mice cannot flood the session bus.
        self.glib.timeout_add(12, self._ack, invocation)

    @staticmethod
    def _ack(invocation):
        invocation.return_value(None)
        return False

    @property
    def ready(self):
        return self.coords is not None

    def position(self):
        return (*(self.coords or (0, 0)), 0)

    def read(self):
        return (*self.position(), (), 0)

    def close(self):
        if self.loaded:
            self.loaded = False
            try:
                self._call("/Scripting", SCRIPTING, "unloadScript", "(s)", (self.name,))
            except Exception:
                pass
        if self.registration:
            self.bus.unregister_object(self.registration)
            self.registration = 0
        if self.temp:
            self.temp.cleanup()
            self.temp = None
