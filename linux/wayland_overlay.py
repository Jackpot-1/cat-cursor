"""Native layer-shell surfaces. Screen coordinates stay in logical pixels."""

def intersection(rect, bounds):
    x, y, w, h = rect
    bx, by, bw, bh = bounds
    left, top = max(x, bx), max(y, by)
    right, bottom = min(x+w, bx+bw), min(y+h, by+bh)
    if right <= left or bottom <= top:
        return None
    return (left-bx, top-by, right-left, bottom-top)


class WaylandOverlay:
    def __init__(self, display, make_window):
        self.display, self.make_window = display, make_window
        self.windows = {}
        self.signals = [
            display.connect("monitor-added", self._monitors_changed),
            display.connect("monitor-removed", self._monitors_changed),
        ]
        self._monitors_changed()

    def _monitors_changed(self, *_):
        monitors = [self.display.get_monitor(i) for i in range(self.display.get_n_monitors())]
        for monitor in list(self.windows):
            if monitor not in monitors:
                self.windows.pop(monitor).destroy()
        for monitor in monitors:
            if monitor not in self.windows:
                self.windows[monitor] = self.make_window(monitor)

    def show_frame(self, rect, frame, side, opacity):
        for monitor, window in self.windows.items():
            g = monitor.get_geometry()
            bounds = (g.x, g.y, g.width, g.height)
            visible = intersection(rect, bounds)
            if visible is None:
                # Keep no full-screen buffers on unrelated monitors.
                window.hide()
                window.sprite_rect = None
                continue
            # Preserve the full sprite position when the pet straddles an edge.
            sprite = (rect[0]-g.x, rect[1]-g.y, rect[2], rect[3])
            window.update_sprite(sprite, frame, side, opacity)

    def hide(self):
        for window in self.windows.values():
            window.hide()
            window.sprite_rect = None

    def destroy(self):
        for signal in self.signals:
            self.display.disconnect(signal)
        for window in self.windows.values():
            window.destroy()
        self.windows.clear()
