using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// The window thread never waits for Direct3D or GDI+ to finish a frame.
// One in-flight request; no work queue and no accumulating frame buffers.
sealed class DesktopFrames : IDisposable
{
    internal sealed class Frame
    {
        public Animator anim; public Style style;
        public int w, h; public float scale, ox, oy;
        public byte[] pixels;
        public Exception error;
    }

    readonly object gate = new object();
    readonly Thread thread;
    readonly bool software;
    readonly Action<Animator> beforeDraw;
    Frame request, completed;
    bool busy, stopped;
    long submitted;
    public DesktopFrames(bool forceSoftware, Action<Animator> beforeDraw = null)
    {
        software = forceSoftware; this.beforeDraw = beforeDraw;
        thread = new Thread(Run) { IsBackground = true, Name = software ? "cat desktop WARP" : "cat desktop renderer" };
        thread.SetApartmentState(ApartmentState.MTA); thread.Start();
    }

    public bool Submit(Animator anim, Style style, int w, int h, float scale, float ox, float oy)
    {
        lock (gate)
        {
            if (busy || stopped) return false;
            busy = true; submitted = Stopwatch.GetTimestamp();
            request = new Frame { anim = anim.Snapshot(), style = style, w = w, h = h, scale = scale, ox = ox, oy = oy };
            Monitor.Pulse(gate); return true;
        }
    }
    public Frame Take()
    {
        lock (gate)
        {
            var f = completed;
            if (f != null) { completed = null; busy = false; }
            return f;
        }
    }
    public double BusySeconds
    {
        get { lock (gate) return busy ? (Stopwatch.GetTimestamp() - submitted) / (double)Stopwatch.Frequency : 0; }
    }
    void Run()
    {
        Renderer render = null; Surface surface = null; byte[] buffer = null;
        try
        {
            while (true)
            {
                Frame f;
                lock (gate)
                {
                    while (request == null && !stopped) Monitor.Wait(gate);
                    if (stopped) return;
                    f = request; request = null;
                }
                try
                {
                    beforeDraw?.Invoke(f.anim);
                    lock (gate) { if (stopped) return; }
                    if (f.style.animal != Animal.picture && render == null) render = Renderer.Dedicated(software);
                    if (surface == null || surface.w != f.w || surface.h != f.h)
                    {
                        surface?.Dispose(); surface = null;
                        surface = new Surface(f.w, f.h); buffer = new byte[checked(f.w * f.h * 4)];
                    }
                    Still.Live(surface, f.anim, f.style, f.scale, f.ox, f.oy, renderer: render);
                    Native.GdiFlush();
                    Marshal.Copy(surface.bits, buffer, 0, buffer.Length);
                    f.pixels = buffer;
                }
                catch (Exception e) { f.error = e; }
                lock (gate)
                {
                    if (stopped) return;
                    completed = f;
                    // Buffer is not reused until Take and a new Submit on the
                    // window thread (which copies the completed pixels first).
                }
            }
        }
        finally { try { surface?.Dispose(); render?.Dispose(); } catch (Exception e) { Program.RenderNote("Desktop renderer cleanup: " + e.Message); } }
    }
    // Never join a thread that could be stuck inside a graphics driver.
    // If it eventually returns, it will dispose its own resources.
    public void Dispose() { lock (gate) { stopped = true; request = null; completed = null; Monitor.PulseAll(gate); } }
}

// Audio COM can also block when a device goes to sleep or disconnects. Keep
// that polling off the window thread; a missing sample is harmless.
sealed class DesktopVolume : IDisposable
{
    readonly Thread thread;
    volatile bool stopped;
    int latest = -1;
    public DesktopVolume()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "cat volume" };
        thread.SetApartmentState(ApartmentState.MTA); thread.Start();
    }
    void Run()
    {
        try
        {
            while (!stopped)
            {
                float? v = SystemVolume.Read();
                Volatile.Write(ref latest, v.HasValue ? (int)Math.Round(v.Value * 10000) : -1);
                Thread.Sleep(200);
            }
        }
        catch (Exception e) { Program.RenderNote("Audio polling stopped: " + e.Message); }
        finally { SystemVolume.Close(); }
    }
    public float? Read() { int v = Volatile.Read(ref latest); return v < 0 ? (float?)null : v / 10000f; }
    public void Dispose() { stopped = true; }
}
