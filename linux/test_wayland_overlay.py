import unittest
from wayland_overlay import intersection, WaylandOverlay
from kwin_pointer import KWinPointer

class GeometryTests(unittest.TestCase):
    def test_straddles_negative_origin(self):
        pet=(-25, 80, 100, 50)
        self.assertEqual(intersection(pet,(-1920,0,1920,1080)),(1895,80,25,50))
        self.assertEqual(intersection(pet,(0,0,1920,1080)),(0,80,75,50))

    def test_no_intersection(self):
        self.assertIsNone(intersection((0,0,50,50),(50,0,100,100)))

    def test_full_sprite(self):
        self.assertEqual(intersection((120,200,80,90),(100,100,800,600)),(20,100,80,90))

class PointerTests(unittest.TestCase):
    def test_wait_for_first_position(self):
        p=KWinPointer.__new__(KWinPointer)
        p.coords=None
        self.assertFalse(p.ready)
        p.coords=(-25,99)
        self.assertTrue(p.ready)
        self.assertEqual(p.read(),(-25,99,0,(),0))

    def test_reject_untrusted_sender_and_nonfinite_data(self):
        class Invocation:
            def return_dbus_error(self,*args): self.error=args
            def return_value(self,value): self.value=value
        class Args:
            def __init__(self,*v): self.v=v
            def unpack(self): return self.v
        class Loop:
            def timeout_add(self,delay,callback,inv): return callback(inv)
        p=KWinPointer.__new__(KWinPointer)
        p.owner=":1.3"
        p.coords=None
        p.glib=Loop()
        i=Invocation()
        p._position(None,":1.4",None,None,None,Args("1","2"),i)
        self.assertTrue(hasattr(i,"error"))
        self.assertIsNone(p.coords)
        i=Invocation()
        p._position(None,":1.3",None,None,None,Args("nan","2"),i)
        self.assertTrue(hasattr(i,"error"))
        self.assertIsNone(p.coords)
        i=Invocation()
        p._position(None,":1.3",None,None,None,Args("-20","2.5"),i)
        self.assertEqual(p.coords,(-20,2.5))
        self.assertTrue(hasattr(i,"value"))

if __name__=="__main__":
    unittest.main()
