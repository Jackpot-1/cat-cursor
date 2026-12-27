"""Global pointer coordinates and XInput2 raw mouse events, via system Xlib."""
import ctypes as C
import ctypes.util

class Cookie(C.Structure):
    _fields_ = [("type", C.c_int), ("serial", C.c_ulong), ("send_event", C.c_int),
                ("display", C.c_void_p), ("extension", C.c_int), ("evtype", C.c_int),
                ("cookie", C.c_uint), ("data", C.c_void_p)]

class RawEvent(C.Structure):
    _fields_ = [("type", C.c_int), ("serial", C.c_ulong), ("send_event", C.c_int),
                ("display", C.c_void_p), ("extension", C.c_int), ("evtype", C.c_int),
                ("time", C.c_ulong), ("deviceid", C.c_int), ("sourceid", C.c_int),
                ("detail", C.c_int), ("flags", C.c_int)]

class Mask(C.Structure):
    _fields_ = [("deviceid", C.c_int), ("mask_len", C.c_int),
                ("mask", C.POINTER(C.c_ubyte))]

def fn(lib, name, restype, *argtypes):
    f = getattr(lib, name)
    f.restype, f.argtypes = restype, list(argtypes)
    return f

class Pointer:
    def __init__(self):
        self.x = C.CDLL(ctypes.util.find_library("X11") or "libX11.so.6")
        D, W, I, U = C.c_void_p, C.c_ulong, C.c_int, C.c_uint
        pi, pw, pu = C.POINTER(I), C.POINTER(W), C.POINTER(U)
        self.d = fn(self.x,"XOpenDisplay",D,C.c_char_p)(None)
        if not self.d:
            raise RuntimeError("No X11 display. Log in to an Xorg/X11 desktop session.")
        self.root = fn(self.x,"XDefaultRootWindow",W,D)(self.d)
        self.query = fn(self.x,"XQueryPointer",I,D,W,pw,pw,pi,pi,pi,pi,pu)
        self.pending = fn(self.x,"XPending",I,D)
        self.next = fn(self.x,"XNextEvent",I,D,D)
        self.get_data = fn(self.x,"XGetEventData",I,D,C.POINTER(Cookie))
        self.free_data = fn(self.x,"XFreeEventData",None,D,C.POINTER(Cookie))
        self.close_display = fn(self.x,"XCloseDisplay",I,D)
        self.opcode = None
        self.last_mask = 0
        self.last_xy = (0,0)
        try:
            xi = C.CDLL(ctypes.util.find_library("Xi") or "libXi.so.6")
            major, event, error = I(), I(), I()
            query_ext = fn(self.x,"XQueryExtension",I,D,C.c_char_p,pi,pi,pi)
            if query_ext(self.d,b"XInputExtension",C.byref(major),C.byref(event),C.byref(error)):
                vmajor, vminor = I(2), I(0)
                query_version = fn(xi,"XIQueryVersion",I,D,pi,pi)
                if query_version(self.d,C.byref(vmajor),C.byref(vminor)) == 0 and vmajor.value >= 2:
                    # XI_RawButtonPress=15, XI_RawButtonRelease=16.
                    data = (C.c_ubyte*4)()
                    for ev in (15,16):
                        data[ev//8] |= 1 << (ev%8)
                    mask = Mask(1,len(data),data) # XIAllMasterDevices
                    if fn(xi,"XISelectEvents",I,D,W,C.POINTER(Mask),I)(self.d,self.root,C.byref(mask),1) == 0:
                        self.opcode = major.value
                    fn(self.x,"XFlush",I,D)(self.d)
        except OSError:
            pass

    def position(self):
        root, child = C.c_ulong(), C.c_ulong()
        rx, ry, wx, wy = [C.c_int() for _ in range(4)]
        mask = C.c_uint()
        if self.query(self.d,self.root,C.byref(root),C.byref(child),
                      C.byref(rx),C.byref(ry),C.byref(wx),C.byref(wy),C.byref(mask)):
            self.last_xy = (rx.value,ry.value)
        return *self.last_xy, mask.value

    def read(self):
        x,y,mask = self.position()
        clicks, wheel = [], 0
        raw_clicks = self.opcode is not None
        ev = (C.c_long*24)()
        # Xlib event queue is independent of GTK's window event queue.
        for _ in range(256):
            if not self.pending(self.d):
                break
            self.next(self.d,C.byref(ev))
            cookie = C.cast(C.byref(ev),C.POINTER(Cookie))
            if cookie.contents.type != 35 or cookie.contents.extension != self.opcode:
                continue
            if self.get_data(self.d,cookie):
                try:
                    if cookie.contents.evtype == 15 and cookie.contents.data:
                        b = C.cast(cookie.contents.data,C.POINTER(RawEvent)).contents.detail
                        if b in (1,2,3):
                            clicks.append(b)
                        elif b in (4,6):
                            wheel += 1
                        elif b in (5,7):
                            wheel -= 1
                finally:
                    self.free_data(self.d,cookie)
        if not raw_clicks:
            for i,bit in enumerate((0x100,0x200,0x400),1):
                if mask & bit and not self.last_mask & bit:
                    clicks.append(i)
        self.last_mask = mask
        return x,y,mask,clicks,wheel

    def close(self):
        if self.d:
            self.close_display(self.d)
            self.d = None
