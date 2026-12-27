using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// The desktop pet still trails the mouse. Only presentation changes: a WPF
/// transparent HwndSource on its own STA dispatcher, with a CPU-composited image.
/// No GDI color key, UpdateLayeredWindow calls, or changing Win32 regions.
sealed class CompanionWindow : IDisposable
{
    sealed class Picture
    {
        public int w, h, x, y;
        public byte[] pixels;
    }
    sealed class Update
    {
        public Picture picture;
        public int x, y;
        public double opacity;
        public bool visible;
    }
    readonly object gate = new object();
    readonly Thread thread;
    Surface canvas; Picture lastGood;
    Update latest;
    volatile bool stopping, wanted, theme, raise;
    long heartbeat = Stopwatch.GetTimestamp();
    IntPtr handle;
    int presented;
    bool warned;
    public bool ThemeChanged { get => theme; set => theme = value; }
    internal int FramesPresented => Volatile.Read(ref presented);
    internal IntPtr Handle => Interlocked.CompareExchange(ref handle, IntPtr.Zero, IntPtr.Zero);

    public CompanionWindow()
    {
        // An unresponsive layered HWND may otherwise be replaced by Windows'
        // rectangular ghost window. The settings and tray are in this same
        // process; this does not change other applications.
        Native.DisableProcessWindowsGhosting();
        thread = new Thread(Run) { IsBackground = true, Name = "cat WPF compositor" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
    }
    public Surface Canvas(int w, int h)
    {
        if (canvas == null || canvas.w != w || canvas.h != h) { canvas?.Dispose(); canvas = new Surface(w, h); }
        return canvas;
    }
    public void Touch() => Interlocked.Exchange(ref heartbeat, Stopwatch.GetTimestamp());
    public void Show(bool on) { wanted = on; Touch(); }
    public void Raise() => raise = true;
    public void Present(int x, int y, double opacity)
    {
        Touch();
        if (opacity > .001 && canvas != null)
        {
            // Crop to the real alpha silhouette. A bad render is never passed
            // to WPF and the last clean picture can still follow the pointer.
            var p = Capture(canvas);
            if (p != null) lastGood = p;
            else if (!warned) { warned = true; Program.RenderNote("Companion rejected a blank or suspicious full-canvas frame."); }
        }
        lock (gate) latest = new Update { picture = lastGood, x = x, y = y, opacity = Math.Max(0, Math.Min(1, opacity)), visible = opacity > .001 };
    }

    static unsafe Picture Capture(Surface s)
    {
        s.PrepareForPresentation();
        byte* bits = (byte*)s.bits;
        int left = s.w, top = s.h, right = 0, bottom = 0, solid = 0;
        for (int y = 0; y < s.h; y++) for (int x = 0; x < s.w; x++)
        {
            int a = bits[(y * s.w + x) * 4 + 3];
            if (a == 0) continue;
            if (a >= 128) solid++;
            left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
        }
        if (right <= left || bottom <= top || solid > s.w * s.h * .65) return null;
        // A rectangle with substantial opacity all around the canvas is not a
        // legitimate pet silhouette. Never publish it, even if its RGB varies.
        int border = 0, samples = 0;
        for (int x = 0; x < s.w; x++)
        {
            if (bits[x * 4 + 3] >= 128) border++;
            if (bits[((s.h - 1) * s.w + x) * 4 + 3] >= 128) border++;
            samples += 2;
        }
        for (int y = 1; y < s.h - 1; y++)
        {
            if (bits[(y * s.w) * 4 + 3] >= 128) border++;
            if (bits[(y * s.w + s.w - 1) * 4 + 3] >= 128) border++;
            samples += 2;
        }
        if (border > samples * .6) return null;
        // A one-pixel transparent margin protects against resampling at an edge.
        int w = right - left + 2, h = bottom - top + 2;
        var pixels = new byte[checked(w * h * 4)];
        for (int y = top; y < bottom; y++)
            Marshal.Copy(IntPtr.Add(s.bits, (y * s.w + left) * 4), pixels, ((y - top + 1) * w + 1) * 4, (right - left) * 4);
        return new Picture { w = w, h = h, x = left - 1, y = top - 1, pixels = pixels };
    }

    IntPtr Hook(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x031A) theme = true;
        if (message == 0x84) { handled = true; return (IntPtr)(-1); } // no hit testing
        if (message == 0x21) { handled = true; return (IntPtr)3; } // never activate
        return IntPtr.Zero;
    }

    void Run()
    {
        try
        {
            var param = new HwndSourceParameters("Cat Cursor companion", 8, 8)
            {
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                ExtendedWindowStyle = 0x8 | 0x80 | 0x08000000 | 0x20, // topmost, tool, no activate, click-through
                UsesPerPixelOpacity = true
            };
            using (var source = new HwndSource(param))
            {
                source.AddHook(Hook);
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                var visual = new DrawingVisual();
                source.RootVisual = visual;
                IntPtr hwnd = source.Handle;
                Interlocked.Exchange(ref handle, hwnd);
                var dispatcher = Dispatcher.CurrentDispatcher;
                Picture drawn = null; Update current = null;
                double lastOpacity = -1;
                int oldX = int.MinValue, oldY = int.MinValue, oldW = 0, oldH = 0;
                bool shown = false, lost = false;
                var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
                timer.Tick += (sender, args) =>
                {
                    if (stopping) { timer.Stop(); Native.ShowWindow(hwnd, 0); dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); return; }
                    lock (gate) { if (latest != null) { current = latest; latest = null; } }
                    double age = (Stopwatch.GetTimestamp() - Interlocked.Read(ref heartbeat)) / (double)Stopwatch.Frequency;
                    bool on = wanted && current != null && current.visible && current.picture != null && age < 3;
                    if (!on)
                    {
                        if (shown) { Native.ShowWindow(hwnd, 0); shown = false; }
                        if (age >= 3 && !lost) { lost = true; Program.RenderNote("WPF companion hid after its controller stopped responding."); }
                        return;
                    }
                    lost = false;
                    var pic = current.picture;
                    int x = current.x + pic.x, y = current.y + pic.y;
                    bool moved = x != oldX || y != oldY || pic.w != oldW || pic.h != oldH;
                    if (moved || raise)
                    {
                        if (!Native.SetWindowPos(hwnd, (IntPtr)(-1), x, y, pic.w, pic.h, 0x0010)) return;
                        oldX = x; oldY = y; oldW = pic.w; oldH = pic.h; raise = false;
                    }
                    if (drawn != pic || lastOpacity != current.opacity || moved)
                    {
                        var bitmap = BitmapSource.Create(pic.w, pic.h, 96, 96, PixelFormats.Pbgra32, null, pic.pixels, pic.w * 4);
                        bitmap.Freeze();
                        var from = source.CompositionTarget.TransformFromDevice;
                        using (var g = visual.RenderOpen())
                        {
                            g.PushOpacity(current.opacity);
                            g.DrawImage(bitmap, new Rect(0, 0, pic.w * from.M11, pic.h * from.M22));
                            g.Pop();
                        }
                        drawn = pic; lastOpacity = current.opacity;
                        Interlocked.Increment(ref presented);
                    }
                    if (!shown) { Native.ShowWindow(hwnd, 8); shown = true; }
                };
                timer.Start();
                try { Dispatcher.Run(); }
                finally { timer.Stop(); Native.ShowWindow(hwnd, 0); source.RootVisual = null; }
            }
        }
        catch (Exception e) { Program.RenderNote("WPF companion presentation failed: " + e); }
        finally { Interlocked.Exchange(ref handle, IntPtr.Zero); }
    }

    public void Dispose()
    {
        stopping = true; wanted = false;
        // A WPF compositor must never block the input and animation thread
        // during shutdown. The dispatcher will tear itself down on its tick.
        canvas?.Dispose(); canvas = null;
        if (Thread.CurrentThread != thread) thread.Join(150);
    }
}
