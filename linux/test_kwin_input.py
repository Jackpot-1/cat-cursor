import unittest
from follower import Follower
from kwin_input import KWinInput, PLUGIN

class Reply:
    def __init__(self,*values): self.values=values
    def unpack(self): return self.values

class GLib:
    @staticmethod
    def Variant(signature,values): return values

class Gio:
    class DBusCallFlags:
        NONE=0

class Bus:
    def __init__(self, installed=True, already_loaded=False):
        self.installed=installed
        self.already_loaded=already_loaded
        self.calls=[]
        self.requests=[]
    def call_sync(self,owner,path,iface,method,params,*args):
        self.calls.append((method,params))
        if method=="Get":
            return Reply([PLUGIN] if self.installed else [])
        if method=="LoadPlugin":
            return Reply(not self.already_loaded)
        return Reply()
    def call(self,owner,path,iface,method,params,reply,flags,timeout,cancel,callback,data):
        self.calls.append((method,params))
        if callback:
            self.requests.append((callback,data))
    def call_finish(self,result):
        if isinstance(result,Exception):
            raise result
        return result
    def respond(self,bits):
        callback,data=self.requests.pop(0)
        callback(self,Reply(bits),data)

class KWinInputTests(unittest.TestCase):
    def bridge(self, **kwargs):
        bus=Bus(**kwargs)
        return KWinInput(bus,":1.9",Gio,GLib),bus

    def test_absent_plugin_keeps_position_only(self):
        bridge,bus=self.bridge(installed=False)
        self.assertEqual(bridge.read(),(0,(),0))
        self.assertFalse(bridge.available)
        self.assertEqual([x[0] for x in bus.calls],["Get"])

    def test_single_request_and_clicks_scroll_drag(self):
        bridge,bus=self.bridge()
        follower=Follower()
        self.assertEqual(bridge.read(),(0,(),0))
        for _ in range(20):
            bridge.read()
        self.assertEqual(len(bus.requests),1)
        bus.respond(9)  # left click held
        held,clicks,wheel=bridge.read()
        self.assertEqual((held,clicks,wheel),(0x100,(1,),0))
        self.assertEqual(follower.step(.016,100,0,held,clicks,wheel),"leftPaw")
        self.assertTrue(bridge.available)
        self.assertEqual(bridge.read(),(0x100,(),0)) # no stale repeat
        bus.respond(32) # right press (already released)
        held,clicks,wheel=bridge.read()
        self.assertEqual(follower.step(.016,100,0,held,clicks,wheel),"rightPaw")
        bus.respond(64)
        held,clicks,wheel=bridge.read()
        self.assertEqual(follower.step(.016,100,0,held,clicks,wheel),"roll")
        bus.respond(0)
        self.assertEqual(bridge.read(),(0,(),0))
        bridge.close()
        self.assertIn(("UnloadPlugin",(PLUGIN,)),bus.calls)

    def test_disable_releases_and_discards_inflight_data(self):
        bridge,bus=self.bridge(already_loaded=True)
        bridge.read()
        self.assertEqual(bridge.read(False),(0,(),0))
        self.assertIn(("Release",None),bus.calls)
        bus.respond(9|64)
        self.assertEqual(bridge.read(),(0,(),0))
        bus.respond(64)
        self.assertEqual(bridge.read(),(0,(),1))
        bridge.close()
        # We must not unload another application's existing plugin.
        self.assertNotIn(("UnloadPlugin",(PLUGIN,)),bus.calls)

    def test_invalid_packet_disables_reactions(self):
        bridge,bus=self.bridge()
        bridge.read()
        bus.respond(999)
        self.assertFalse(bridge.available)
        self.assertEqual(bridge.read(),(0,(),0))

if __name__=="__main__":
    unittest.main()
