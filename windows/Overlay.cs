using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

/// A see-through window that always stays on top.
class Layer : NativeWindow, IDisposable
{
    Surface s, desktop; readonly bool clickable;
    int[] lastRegion; bool regionWarning, backdropWarning, presentWarning;
    bool wantedVisible, shown; int lastAlpha = -1;
    int lastX = int.MinValue, lastY = int.MinValue, lastW, lastH;
    public bool ThemeChanged { get; set; }
    public Layer(bool clickable) { this.clickable = clickable; CreateHandle(new CreateParams { Caption = "Cat Cursor layer", Style = unchecked((int)0x80000000), ExStyle = 0x80000 | 0x8 | 0x80 | 0x08000000 | (clickable ? 0 : 0x20) }); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x031A) ThemeChanged = true;
        if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; }
        if (m.Msg == 0x0F)
        {
            // Ordinary GDI painting + a color key, not UpdateLayeredWindow's
            // per-pixel alpha surface. Repaints after occlusion use the last RGB frame.
            var dc = Native.BeginPaint(m.HWnd, out var paint);
            try { if (dc != IntPtr.Zero && desktop != null) Native.BitBlt(dc, 0, 0, desktop.w, desktop.h, desktop.dc, 0, 0, 0x00CC0020); }
            finally { Native.EndPaint(m.HWnd, ref paint); }
            m.Result = IntPtr.Zero; return;
        }
        if (!clickable && m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }
        if (!clickable && m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
        base.WndProc(ref m);
    }
    public Surface Canvas(int w, int h) { if (s == null || s.w != w || s.h != h) { s?.Dispose(); s = new Surface(w, h); } return s; }
    void Visible(bool on)
    {
        if (shown == on) return;
        Native.ShowWindow(Handle, on ? 8 : 0); shown = on;
        if (on) Repaint();
    }
    void Repaint() { Native.InvalidateRect(Handle, IntPtr.Zero, false); Native.UpdateWindow(Handle); }
    public void Present(int x, int y, double alpha)
    {
        int opacity = (int)Math.Round(255 * Math.Max(0, Math.Min(1, alpha)));
        if (opacity == 0) { Visible(false); lastAlpha = 0; return; }
        s.PrepareForPresentation();
        if (s.RecoveredOpaqueBackdrop && !backdropWarning)
        {
            backdropWarning = true;
            Program.RenderNote("Recovered near-black opaque backdrop at all four canvas corners.");
        }
        if (desktop == null || desktop.w != s.w || desktop.h != s.h)
        {
            desktop?.Dispose(); desktop = new Surface(s.w, s.h);
        }
        s.CopyDesktopKeyTo(desktop);
        // Color key is an independent transparency mechanism even when the
        // desktop compositor drops the alpha channel. Global opacity still works.
        if (lastAlpha != opacity)
        {
            if (!Native.SetLayeredWindowAttributes(Handle, Surface.DesktopKey, (byte)opacity, 3))
            {
                if (!presentWarning) { presentWarning = true; Program.RenderNote("Color-key window setup failed: " + System.Runtime.InteropServices.Marshal.GetLastWin32Error()); }
                Visible(false); return; // never display a rectangular unkeyed window
            }
            lastAlpha = opacity;
        }
        if (lastX != x || lastY != y || lastW != s.w || lastH != s.h)
        {
            if (!Native.SetWindowPos(Handle, IntPtr.Zero, x, y, s.w, s.h, 0x0014)) { Visible(false); return; }
            lastX = x; lastY = y; lastW = s.w; lastH = s.h;
        }
        // Apply the silhouette after the window has its final size, before
        // painting, without requesting an intermediate background redraw.
        var next = s.VisibleRegion(Surface.DesktopAlphaCutoff);
        if (lastRegion == null || !lastRegion.SequenceEqual(next))
        {
            IntPtr region = next[2] == 0 ? Native.CreateRectRgn(0, 0, 0, 0) :
                Native.ExtCreateRegion(IntPtr.Zero, (uint)(next.Length * sizeof(int)), next);
            if (region != IntPtr.Zero && Native.SetWindowRgn(Handle, region, false) != 0) lastRegion = next;
            else
            {
                if (region != IntPtr.Zero) Native.DeleteObject(region);
                if (!regionWarning) { regionWarning = true; Program.RenderNote("Could not set desktop silhouette region."); }
                // No stale silhouette: color key still protects the background.
                Native.SetWindowRgn(Handle, IntPtr.Zero, false); lastRegion = null;
            }
        }
        Repaint();
        if (wantedVisible) Visible(true);
    }
    public void Show(bool on) { wantedVisible = on; Visible(on && lastAlpha > 0 && desktop != null); }
    public void Raise() { if (shown) Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x413); }
    public void Dispose() { DestroyHandle(); desktop?.Dispose(); s?.Dispose(); desktop = null; s = null; }
}

/// Hears clicks and scrolling anywhere on the screen. It never registers for the keyboard.
sealed class Ears : NativeWindow, IDisposable
{
    public int left, right, other, events; public double scroll;
    readonly byte[] buf = new byte[128];
    public Ears()
    {
        CreateHandle(new CreateParams { Parent = (IntPtr)(-3) });
        Native.RegisterRawInputDevices(new[] { new Native.RAWDEVICE { page = 1, usage = 2, flags = 0x100, target = Handle } }, 1, 8 + IntPtr.Size);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xFF)
        {
            int n = buf.Length, head = 8 + 2 * IntPtr.Size;
            if (Native.GetRawInputData(m.LParam, 0x10000003, buf, ref n, head) > 0 && BitConverter.ToInt32(buf, 0) == 0)
            {
                events++; int f = BitConverter.ToUInt16(buf, head + 4); short d = BitConverter.ToInt16(buf, head + 6);
                if ((f & 1) != 0) left++; if ((f & 4) != 0) right++; if ((f & 0x10) != 0) other++;
                if ((f & 0xC00) != 0) scroll += d / 120.0 * 6;
            }
        }
        base.WndProc(ref m);
    }
    public void Dispose() => DestroyHandle();
}

/// Observes only wheel messages; never consumes input or installs a keyboard hook.
/// A dedicated message loop keeps the callback responsive even during GPU work.
sealed class WheelListener : IDisposable
{
    readonly Thread thread;
    readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
    readonly Native.MouseHook callback; readonly Native.WinEventHook scrollEvent;
    IntPtr hook, scrollHook, valueHook; uint threadId; int pending, lastDelta, fallback, lastWheelTick;
    public WheelListener()
    {
        callback = OnMouse; scrollEvent = OnScrollEvent;
        thread = new Thread(Run) { IsBackground = true, Name = "cat wheel" };
        thread.Start(); ready.Wait();
    }
    void Run()
    {
        try
        {
            threadId = Native.GetCurrentThreadId();
            Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // create the thread's message queue
            hook = Native.SetWindowsHookEx(14, callback, Native.GetModuleHandle(null), 0);
            // Precision touchpads can scroll native controls directly, bypassing wheel messages.
            // Observe only scrollbar accessibility events; do not consume or inject input.
            scrollHook = Native.SetWinEventHook(0x12, 0x13, IntPtr.Zero, scrollEvent, 0, 0, 2);
            valueHook = Native.SetWinEventHook(0x800E, 0x800E, IntPtr.Zero, scrollEvent, 0, 0, 2);
        }
        finally { ready.Set(); }
        if (hook == IntPtr.Zero && scrollHook == IntPtr.Zero && valueHook == IntPtr.Zero) return; // raw input remains available
        try
        {
            while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg); Native.DispatchMessage(ref msg);
            }
        }
        finally { if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook); if (scrollHook != IntPtr.Zero) Native.UnhookWinEvent(scrollHook); if (valueHook != IntPtr.Zero) Native.UnhookWinEvent(valueHook); hook = IntPtr.Zero; }
    }
    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code == 0 && (message == (IntPtr)0x20A || message == (IntPtr)0x20E))
        {
            // MSLLHOOKSTRUCT.mouseData follows POINT (two 32-bit coordinates).
            short delta = unchecked((short)(System.Runtime.InteropServices.Marshal.ReadInt32(data, 8) >> 16));
            if (delta != 0) { Interlocked.Add(ref pending, delta); Volatile.Write(ref lastDelta, delta); Volatile.Write(ref lastWheelTick, Environment.TickCount); }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, message, data);
    }
    void OnScrollEvent(IntPtr h, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (hwnd != IntPtr.Zero && (type == 0x12 || (type == 0x800E && (obj == -5 || obj == -6))))
            Interlocked.Exchange(ref fallback, 1);
    }
    public double Drain()
    {
        int delta = Interlocked.Exchange(ref pending, 0), tick = Volatile.Read(ref lastWheelTick), accessibility = Interlocked.Exchange(ref fallback, 0);
        if (delta != 0) return delta / 120.0 * 6;
        // No false double count when the same scroll generated wheel and scrollbar events.
        if (accessibility != 0 && (tick == 0 || unchecked(Environment.TickCount - tick) > 170)) return Volatile.Read(ref lastDelta) < 0 ? -6 : 6;
        return 0;
    }
    public void Dispose()
    {
        if (thread.IsAlive) { Native.PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero); thread.Join(); }
        ready.Dispose();
    }
}

/// The cat on the screen. Runs on its own thread, so a busy settings window never makes it stutter.
sealed class Overlay
{
    readonly Model model; Thread thread; volatile bool stop;
    readonly ConcurrentQueue<Action> todo = new ConcurrentQueue<Action>();
    public Follower follower; public Yarn yarn;
    public volatile bool HasYarn;
    /// Self-test only: replaces the real mouse, and sees every finished frame.
    public Func<double, MouseSample?> script; public Func<Hearing> hearing = Reach.Now; public Action<double, Surface, Follower> watch; public Action done;
    public Exception failed;
    // Self-test hooks: deliberately stall the render worker and count recoveries.
    internal Action<Animator> renderDelayForTest;
    internal Action<Follower> observeForTest;
    internal int renderRecoveries, uiTicks;
    string stage = "starting"; long heartbeat;
    void Mark(string name) { Volatile.Write(ref stage, name); Interlocked.Exchange(ref heartbeat, System.Diagnostics.Stopwatch.GetTimestamp()); }

    public Overlay(Model m) { model = m; }
    public void Start()
    {
        if (thread != null && thread.IsAlive) return;
        stop = false; failed = null; Mark("starting"); thread = new Thread(() => { try { Loop(); } catch (Exception e) { failed = e; SystemPointer.Restore(true); Program.Oops(e); } finally { Native.timeEndPeriod(1); } }) { IsBackground = true, Name = "cat" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
    }
    public void Stop()
    {
        if (thread == null) return;
        stop = true;
        // Never clear the stop flag for an old live window thread.
        if (Thread.CurrentThread != thread && !thread.Join(3000)) { Program.RenderNote("Overlay stop timed out at " + Volatile.Read(ref stage)); return; }
        thread = null; HasYarn = false; SystemPointer.Restore();
    }
    public void ToggleYarn() => todo.Enqueue(() => { if (yarn.Present) yarn.Remove(); else yarn.Toss(); });

    static bool Down(int key) => (Native.GetAsyncKeyState(key) & 0x8000) != 0;

    void Loop()
    {
        Native.timeBeginPeriod(1);
        int warned = 0;
        Mark("creating desktop window");
        using (var watchdog = new System.Threading.Timer(_ =>
        {
            double age = (System.Diagnostics.Stopwatch.GetTimestamp() - Interlocked.Read(ref heartbeat)) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (age > 3)
            {
                if (Interlocked.Exchange(ref warned, 1) == 0) Program.RenderNote("Overlay message thread stalled at [" + Volatile.Read(ref stage) + "] during " + (follower?.anim.act.ToString() ?? "startup") + " for " + age.ToString("0.0") + "s");
            }
            else Interlocked.Exchange(ref warned, 0);
        }, null, 1000, 1000))
        using (var win = new Layer(false)) using (var ears = new Ears()) using (var wheel = new WheelListener()) using (var audio = new DesktopVolume())
        {
            yarn = new Yarn(); follower = new Follower();
            Native.GetCursorPos(out var at); double S = Native.Scale(at), before = 0, slow = 1, raise = 0, fade = 1, scripted = 0;
            follower.jump(new P2(at.x / S + 60, -at.y / S + 30)); win.Canvas(8, 8).Clear(); win.Present(at.x, at.y, 0); win.Show(true);
            float? volume = null, said = null; bool busy = false, menu = false, typing = false, away = false, swapped = false, deaf = false; uint lastInput = 0; double typingLeft = 0; Native.POINT lastMouse = at; string pointer = "";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            DesktopFrames frames = new DesktopFrames(false, renderDelayForTest);
            bool recovered = false, haveFrame = false, softwareWarning = false;
            double retryAfter = 0;
            float displayScale = 1; int displayW = 0, displayH = 0, shownX = int.MinValue, shownY = int.MinValue;
            double shownAlpha = -1;
            try
            {
            while (!stop)
            {
                Mark("pumping window messages"); Interlocked.Increment(ref uiTicks);
                int messages = 0;
                while (messages++ < 128 && Native.PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1)) { Native.TranslateMessage(ref msg); Native.DispatchMessage(ref msg); }
                Mark("queued desktop actions"); while (todo.TryDequeue(out var job)) job();
                double now = clock.Elapsed.TotalSeconds, dt = Math.Max(0.001, Math.Min(0.05, now - before)); before = now; slow += dt; raise += dt;
                if (Native.GetCursorPos(out var spot)) at = spot;       // refused on the permission screen: stay where we were
                var ci = new Native.CURSORINFO { size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.CURSORINFO)) }; bool known = Native.GetCursorInfo(ref ci);

                if (slow > 0.2)     // things that only need checking a few times a second
                {
                    slow = 0; swapped = Native.GetSystemMetrics(23) != 0;
                    double s2 = Native.Scale(at); if (s2 != S) { follower.jump(new P2(follower.pos.x * S / s2, follower.pos.y * S / s2)); S = s2; }     // moved to a screen with another zoom level
                    Mark("checking desktop state"); var v = audio.Read(); if (v is float a && volume is float b && Math.Abs(a - b) > 0.004f) said = a; volume = v;
                    busy = !model.set.hidePointer && known && (ci.cursor == SystemPointer.Starting || ci.cursor == SystemPointer.Wait);
                    var gt = new Native.GUITHREAD { size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.GUITHREAD)) };
                    menu = Native.GetGUIThreadInfo(0, ref gt) && (gt.flags & 0x14) != 0;
                    away = script == null && Native.SHQueryUserNotificationState(out int q) == 0 && q == 3;       // a full-screen game
                    var hears = script == null ? hearing() : Hearing.all; deaf = hears != Hearing.all; away |= hears == Hearing.elsewhere;
                    if (!away && raise > 1) { Mark("raising window"); win.Raise(); raise = 0; }
                }
                // Prefer the wheel-message total when present, avoiding double counting raw input in the same frame.
                double wheelScroll = wheel.Drain();
                double scrollDelta = wheelScroll != 0 ? wheelScroll : ears.scroll;
                // Something was typed if Windows saw input and the mouse did nothing. No key is ever read.
                // Windows hides clicks in administrator programs from us, so there the guess would be wrong.
                var li = new Native.LASTINPUT { size = 8 }; Native.GetLastInputInfo(ref li); bool mouseChanged = at.x != lastMouse.x || at.y != lastMouse.y || ears.events != 0 || scrollDelta != 0;
                bool typed = lastInput != 0 && li.time != lastInput && !mouseChanged;
                lastInput = li.time; lastMouse = at;
                MouseSample m;
                if (script != null) { if (haveFrame) scripted += dt; if (!(script(scripted) is MouseSample x)) { done?.Invoke(); return; } m = x; }
                else
                {
                    m = new MouseSample { p = new P2(at.x / S, -at.y / S), left = Down(swapped ? 2 : 1), right = Down(swapped ? 1 : 2), other = Down(4), leftClicks = swapped ? ears.right : ears.left, rightClicks = swapped ? ears.left : ears.right, otherClicks = ears.other, scroll = scrollDelta, volume = said, busy = busy, small = menu, typed = typed };
                    said = null;
                }
                typingLeft = Math.Max(0, typingLeft - dt);
                if (typed && !deaf && model.set.hideTyping && follower.idle > 0.3) typingLeft = 0.8;
                ears.left = ears.right = ears.other = ears.events = 0; ears.scroll = 0;

                Mark("animation step"); double k = model.set.size / 100; follower.size = k; follower.allowSleep = model.set.naps; follower.toy = Toys.Read(model.set.toy); follower.anim.animal = model.Current.animal;
                var was = follower.pos; follower.step(dt, m); observeForTest?.Invoke(follower);
                if (script == null && follower.cue is Act cue) model.Sound(cue);
                if (mouseChanged || follower.idle < 0.05 || follower.anim.act == Act.roll || deaf || !model.set.hideTyping) typingLeft = 0;
                typing = model.set.hideTyping && typingLeft > 0 && follower.anim.act != Act.roll;

                // Only update the system cursor on a real change. Replacing all Windows
                // cursors every two seconds can block desktop message processing.
                string want = script != null || !model.set.hidePointer || away ? "own" : (model.set.showDot ? "dot" : "none") + S;
                if (want != pointer || win.ThemeChanged) { win.ThemeChanged = false; Mark("changing system cursor"); if (want == "own") SystemPointer.Restore(); else SystemPointer.Replace(want.StartsWith("dot"), S); pointer = want; }

                fade += ((away ? 0 : typing ? 0.55 : 1) - fade) * (1 - Math.Exp(-10 * dt));
                double z = S * k * follower.shrink, x0 = follower.pos.x * S - Rig.OriginX * z, y0 = -follower.pos.y * S + Rig.OriginY * z;
                int left = (int)Math.Floor(x0), bottom = (int)Math.Ceiling(y0), w = (int)Math.Ceiling(Rig.CanvasW * z) + 1, h = (int)Math.Ceiling(Rig.CanvasH * z) + 1;
                Mark("collecting rendered frame");
                var result = frames.Take();
                bool newFrame = result != null && result.error == null && result.pixels != null;
                if (newFrame)
                {
                    var canvas = win.Canvas(result.w, result.h);
                    Native.GdiFlush();
                    System.Runtime.InteropServices.Marshal.Copy(result.pixels, 0, canvas.bits, result.pixels.Length);
                    displayScale = result.scale; displayW = result.w; displayH = result.h; haveFrame = true;
                    softwareWarning = false;
                }
                // The driver may hang inside a native call (not just Map). Do
                // not block the HWND, or join the old worker. One replacement
                // on WARP is enough; never create unbounded abandoned workers.
                double age = frames.BusySeconds;
                if (!recovered && (result?.error != null || age > (haveFrame ? 4 : 12)))
                {
                    Program.RenderNote("Desktop renderer " + (result?.error != null ? "failed: " + result.error.Message : "stalled for " + age.ToString("0.0") + "s") +
                        " during " + follower.anim.act + "; switching independent worker to WARP.");
                    frames.Dispose(); frames = new DesktopFrames(true); recovered = true; Interlocked.Increment(ref renderRecoveries);
                }
                else if (recovered && (result?.error != null || age > 12))
                {
                    if (!softwareWarning)
                    {
                        Program.RenderNote("Desktop WARP renderer unavailable during " + follower.anim.act + ": " +
                            (result?.error?.Message ?? "native render has not returned")); softwareWarning = true;
                    }
                    if (result?.error != null) retryAfter = now + 2;
                }

                double opacity = fade > 0.01 || script != null ? fade * model.set.opacity : 0;
                if (haveFrame)
                {
                    // The last good frame still follows the pointer if rendering
                    // is slow. A completed snapshot replaces it, never a blank.
                    int px = (int)Math.Floor(follower.pos.x * S - Rig.OriginX * displayScale);
                    int py = (int)Math.Ceiling(-follower.pos.y * S + Rig.OriginY * displayScale) - displayH;
                    if (newFrame || px != shownX || py != shownY || Math.Abs(opacity - shownAlpha) > 0.003)
                    {
                        Mark("presenting desktop frame");
                        win.Present(px, py, opacity);
                        shownX = px; shownY = py; shownAlpha = opacity;
                    }
                    if (newFrame) watch?.Invoke(scripted, win.Canvas(displayW, displayH), follower);
                }
                // Submit only after the completed frame has been copied, keeping
                // the worker's reusable buffer owned by exactly one thread.
                if (opacity > 0.01 && now >= retryAfter)
                    frames.Submit(follower.anim, model.Current, w, h, (float)z, (float)((left - x0) / z), (float)((y0 - bottom) / z));
                Mark("yarn update"); yarn.Step(dt, at, m.left, S); HasYarn = yarn.Present;

                // Napping costs next to nothing: drop the frame rate when little is happening.
                bool quiet = follower.idle > 1.5 && M.hypot(follower.pos.x - was.x, follower.pos.y - was.y) < 0.05 && !yarn.Moving && follower.anim.act != Act.play;
                if (script != null) Thread.Sleep(8);
                else if (follower.anim.act == Act.sleep && follower.idle > 45 || fade < 0.01) Thread.Sleep(55);
                else if (quiet) Thread.Sleep(26);
                else Thread.Sleep(15); // never wait for the desktop compositor on the message thread
            }
            }
            finally { frames.Dispose(); yarn.Remove(); }
        }
    }
}

/// A ball of yarn that lives on the screen. Drag it, throw it, or let the cat bump into it. Screen pixels, y down.
sealed class Yarn
{
    sealed class Ball : Layer
    {
        public Action grab, away; public Ball() : base(true) { }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x201) grab(); else if (m.Msg == 0x204) { away(); return; } base.WndProc(ref m); }
    }
    Ball win; double x, y, vx, vy, spin, lx, ly, S = 1; bool grabbed, gone, red;
    const double R = 17;
    public bool Present => win != null;
    public bool Moving => win != null && (grabbed || M.hypot(vx, vy) > 3);

    public void Toss()
    {
        Native.GetCursorPos(out var p); S = Native.Scale(p); gone = false;
        if (win == null) win = new Ball { grab = () => { grabbed = true; vx = vy = 0; }, away = () => gone = true };
        x = lx = p.x; y = ly = p.y; vx = M.random(380, 620) * (M.random(0, 1) < 0.5 ? 1 : -1) * S; vy = M.random(-300, 300) * S;
        Paint(); win.Show(true); win.Raise();
    }
    public void Remove() { win?.Dispose(); win = null; grabbed = false; }

    public void Step(double dt, Native.POINT p, bool held, double scale)
    {
        if (win == null) return;
        if (gone) { Remove(); return; }
        double px = (p.x - lx) / dt, py = (p.y - ly) / dt, r = R * S; lx = p.x; ly = p.y; bool was = Moving;
        if (grabbed)
        {
            if (held) { vx += (px - vx) * 0.35; vy += (py - vy) * 0.35; spin += (p.x - x) / r; x = p.x; y = p.y; }
            else { grabbed = false; double s = M.hypot(vx, vy), top = 1600 * S; if (s > top) { vx *= top / s; vy *= top / s; } }
        }
        else
        {
            double ox = x - p.x, oy = y - p.y, d = M.hypot(ox, oy), sp = M.hypot(px, py);
            if (!held && d < r + 4 && sp > 420 * S) { double n = Math.Max(d, 1), push = Math.Min(700 * S, sp * 0.45); vx = ox / n * push * 0.4 + px / sp * push; vy = oy / n * push * 0.4 + py / sp * push; }
            x += vx * dt; y += vy * dt; spin += vx * dt / r; double f = Math.Exp(-1.5 * dt); vx *= f; vy *= f;
            if (M.hypot(vx, vy) < 3) vx = vy = 0;
            var i = new Native.MONITORINFO { size = 40 }; Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { x = (int)x, y = (int)y }, 2), ref i); var b = i.work;
            if (x < b.l + r) { x = b.l + r; vx = Math.Abs(vx) * 0.7; } if (x > b.r - r) { x = b.r - r; vx = -Math.Abs(vx) * 0.7; }
            if (y < b.t + r) { y = b.t + r; vy = Math.Abs(vy) * 0.7; } if (y > b.b - r) { y = b.b - r; vy = -Math.Abs(vy) * 0.7; }
        }
        if (Moving || was || red != Model.Red) Paint();
    }
    void Paint()
    {
        red = Model.Red; int n = (int)(64 * S); var c = win.Canvas(n, n); c.Clear();
        c.DrawEffects(g => { using (var gold = new SolidBrush(Style.Rgb(red ? "C23A54" : "E5B437"))) using (var ground = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
        using (var white = new Pen(Color.White, 4.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) using (var thread = new Pen(gold, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round }) using (var dark = new Pen(Style.Rgb(red ? "8E2239" : "B98A1E"), 1.1f)) using (var clip = new GraphicsPath())
        {
            Effects.Setup(g, n, (float)S); const float r = 16;
            g.FillEllipse(ground, 20, 11, 34, 11);
            g.DrawBezier(white, 38, 18, 48, 8, 52, 22, 61, 15); g.FillEllipse(Brushes.White, 32 - r - 1.8f, 32 - r - 1.8f, 2 * r + 3.6f, 2 * r + 3.6f); g.DrawBezier(thread, 38, 18, 48, 8, 52, 22, 61, 15);
            g.FillEllipse(gold, 32 - r, 32 - r, 2 * r, 2 * r);
            clip.AddEllipse(32 - r + 0.4f, 32 - r + 0.4f, 2 * r - 0.8f, 2 * r - 0.8f); g.SetClip(clip);
            foreach (var (turn, lines) in new[] { (0.5, 5), (-1.0, 4), (2.2, 4) })
            {
                var st = g.Save(); g.TranslateTransform(32, 32); g.RotateTransform((float)((turn - spin) * 57.29578));
                for (int i = 0; i < lines; i++) { float q = 3 + i * 3.2f; g.DrawBezier(dark, -r, q - 5, -r / 3, q + 3, r * 0.23f, q + 3.7f, r * 0.7f, q - 3); }
                g.Restore(st);
            }
        }
        });
        win.Present((int)(x - n / 2.0), (int)(y - n / 2.0), 1);
    }
}


