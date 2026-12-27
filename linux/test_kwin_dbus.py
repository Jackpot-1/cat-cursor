"""Exercise real session-bus marshalling against a minimal fake KWin service."""
import os
import subprocess
import sys
import unittest
from pathlib import Path

try:
    from gi.repository import Gio, GLib
except ImportError:
    Gio = GLib = None

from kwin_pointer import KWinPointer, PATH

SERVICE_XML = """<node><interface name="org.kde.kwin.Scripting">
<method name="loadScript"><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="i" direction="out"/></method>
<method name="unloadScript"><arg type="s" direction="in"/><arg type="b" direction="out"/></method>
</interface><interface name="org.kde.kwin.Script"><method name="run"/></interface></node>"""

def fake_kwin():
    bus=Gio.bus_get_sync(Gio.BusType.SESSION,None)
    bus.call_sync("org.freedesktop.DBus","/org/freedesktop/DBus","org.freedesktop.DBus",
                  "RequestName",GLib.Variant("(su)",("org.kde.KWin",0)),None,
                  Gio.DBusCallFlags.NONE,3000,None)
    info=Gio.DBusNodeInfo.new_for_xml(SERVICE_XML)
    loop=GLib.MainLoop()
    receiver=None
    def handle(connection,sender,path,interface,method,params,invocation):
        nonlocal receiver
        if method=="loadScript":
            filename,name=params.unpack()
            assert name.startswith("cat-cursor-")
            assert sender in Path(filename).read_text()
            receiver=sender
            invocation.return_value(GLib.Variant("(i)",(42,)))
        elif method=="run":
            invocation.return_value(None)
            bus.call(receiver,PATH,"org.catcursor.Pointer","Position",
                     GLib.Variant("(ss)",("-125","300.5")),None,Gio.DBusCallFlags.NONE,
                     3000,None,None,None)
        else:
            invocation.return_value(GLib.Variant("(b)",(True,)))
            GLib.timeout_add(50,lambda: (loop.quit(),False)[1])
    bus.register_object("/Scripting",info.interfaces[0],handle,None,None)
    bus.register_object("/Scripting/Script42",info.interfaces[1],handle,None,None)
    print("ready",flush=True)
    loop.run()

@unittest.skipUnless(Gio is not None and os.environ.get("CAT_CURSOR_TEST_DBUS")=="1",
                     "requires isolated D-Bus session")
class SessionBusTests(unittest.TestCase):
    def test_real_bridge_round_trip_and_unload(self):
        server=subprocess.Popen([sys.executable,__file__,"--fake-kwin"],stdout=subprocess.PIPE,text=True)
        try:
            self.assertEqual(server.stdout.readline().strip(),"ready")
            pointer=KWinPointer(Gio,GLib)
            try:
                loop=GLib.MainLoop()
                def check():
                    if pointer.ready:
                        loop.quit()
                        return False
                    return True
                GLib.timeout_add(15,check)
                timeout=GLib.timeout_add(3000,lambda:(loop.quit(),False)[1])
                loop.run()
                if pointer.ready:
                    GLib.source_remove(timeout)
                self.assertEqual(pointer.read(),(-125,300.5,0,(),0))
                # Allow the throttled acknowledgement to reach the fake script.
                for _ in range(5):
                    while GLib.MainContext.default().pending():
                        GLib.MainContext.default().iteration(False)
            finally:
                pointer.close()
            self.assertEqual(server.wait(timeout=3),0,"KWin script was not unloaded")
        finally:
            if server.poll() is None:
                server.terminate()
                server.wait(timeout=3)
            server.stdout.close()

if __name__=="__main__":
    if "--fake-kwin" in sys.argv:
        fake_kwin()
    else:
        unittest.main()
