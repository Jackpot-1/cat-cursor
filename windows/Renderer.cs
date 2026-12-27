using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

/// A premultiplied top-down DIB for the GPU readback and Windows layered-window presentation.
sealed class Surface : IDisposable
{
    public readonly int w, h; public readonly IntPtr bits, dc; public readonly Bitmap bmp;
    readonly IntPtr dib, old;
    Bitmap effectLayer;
    public bool RecoveredOpaqueBackdrop { get; private set; }
    public Surface(int w, int h)
    {
        this.w = w; this.h = h; dc = Native.CreateCompatibleDC(IntPtr.Zero);
        var bi = new Native.BITMAPINFO { size = 40, w = w, h = -h, planes = 1, bpp = 32 };
        dib = Native.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException("Windows could not make a picture of " + w + " x " + h);
        old = Native.SelectObject(dc, dib); bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
    }
    public unsafe void Clear() { Native.GdiFlush(); var p = (uint*)bits; for (int i = 0; i < w * h; i++) p[i] = 0; }

    // GDI+ must never draw directly over the D3D readback DIB. Some driver/GDI paths
    // treat its untouched pixels as opaque black when a toy, text or clip is drawn.
    // Draw to an independent, explicitly cleared PArgb bitmap, then composite in software.
    public unsafe void DrawEffects(Action<Graphics> draw)
    {
        if (effectLayer == null) effectLayer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(effectLayer))
        {
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.Clear(Color.FromArgb(0, 0, 0, 0));
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
            draw(g);
            g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        }
        var data = effectLayer.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            Native.GdiFlush();
            for (int y = 0; y < h; y++)
            {
                byte* src = (byte*)data.Scan0 + y * data.Stride;
                byte* dst = (byte*)bits + y * w * 4;
                for (int x = 0; x < w; x++, src += 4, dst += 4)
                {
                    int a = src[3];
                    if (a == 0) continue; // untouched effect pixels cannot change the underlying alpha
                    if (a == 255) { *(uint*)dst = *(uint*)src; continue; }
                    int inv = 255 - a;
                    int outA = a + (dst[3] * inv + 127) / 255;
                    for (int c = 0; c < 3; c++)
                        dst[c] = (byte)Math.Min(outA, Math.Min(a, src[c]) + (dst[c] * inv + 127) / 255);
                    dst[3] = (byte)outA;
                }
            }
        }
        finally { effectLayer.UnlockBits(data); }
    }

    // ULW_ALPHA consumes premultiplied BGRA, so zero-alpha pixels must also have zero RGB.
    // This also catches malformed pixels from a graphics driver without flattening the scene.
    public unsafe void PrepareForPresentation()
    {
        Native.GdiFlush();
        RemoveOpaqueBackdrop();
        byte* p = (byte*)bits;
        for (int i = 0; i < w * h; i++, p += 4)
        {
            int a = p[3];
            if (a == 0) { *(uint*)p = 0; }
            else if (a < 255) for (int c = 0; c < 3; c++) if (p[c] > a) p[c] = (byte)a;
        }
    }
    // Only recover a clearly corrupt frame: all four outer corners must be
    // substantially opaque and near-black. Clear the connected black canvas, never ordinary dark body pixels
    // enclosed by the outline, and never touch normal soft shadows.
    unsafe void RemoveOpaqueBackdrop()
    {
        RecoveredOpaqueBackdrop = false;
        var p = (uint*)bits;
        if (w < 12 || h < 12 || !BackdropPixel(p[0]) || !BackdropPixel(p[w - 1]) ||
            !BackdropPixel(p[(h - 1) * w]) || !BackdropPixel(p[w * h - 1])) return;
        RecoveredOpaqueBackdrop = true;
        var queue = new Queue<int>();
        for (int x = 0; x < w; x++) { VisitBlack(p, queue, x); VisitBlack(p, queue, (h - 1) * w + x); }
        for (int y = 1; y < h - 1; y++) { VisitBlack(p, queue, y * w); VisitBlack(p, queue, y * w + w - 1); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue(), x = i % w;
            if (x > 0) VisitBlack(p, queue, i - 1); if (x < w - 1) VisitBlack(p, queue, i + 1);
            if (i >= w) VisitBlack(p, queue, i - w); if (i < (h - 1) * w) VisitBlack(p, queue, i + w);
        }
    }

    static bool BackdropPixel(uint p) => (p >> 24) >= 128 &&
        (p & 255) <= 12 && ((p >> 8) & 255) <= 12 && ((p >> 16) & 255) <= 12;

    static unsafe void VisitBlack(uint* p, Queue<int> queue, int i)
    {
        if (!BackdropPixel(p[i])) return;
        p[i] = 0; queue.Enqueue(i);
    }

    // A separate opaque RGB DIB for Windows' color-key compositor. It must not
    // share memory with the GPU or GDI+ image; the original premultiplied frame
    // remains available for studio previews and tests.
    public const int DesktopKey = 0x00ff00ff;
    public const int DesktopAlphaCutoff = 128;
    public unsafe void CopyDesktopKeyTo(Surface dest)
    {
        if (dest.w != w || dest.h != h) throw new ArgumentException("Desktop surface size");
        Native.GdiFlush();
        byte* src = (byte*)bits;
        uint* dst = (uint*)dest.bits;
        for (int i = 0; i < w * h; i++, src += 4)
        {
            int a = src[3];
            if (a < DesktopAlphaCutoff) { dst[i] = 0x00ff00ffu; continue; }
            uint rgb = (uint)(Math.Min(255, (src[0] * 255 + a / 2) / a) |
                (Math.Min(255, (src[1] * 255 + a / 2) / a) << 8) |
                (Math.Min(255, (src[2] * 255 + a / 2) / a) << 16));
            // A real magenta detail must never become a transparent hole.
            dst[i] = rgb == DesktopKey ? 0x00fe00ffu : rgb;
        }
    }

    // Generate RGNDATA from visible alpha. Its scanline rectangles are sorted by
    // row, then column. Windows owns the region after successful SetWindowRgn.
    public unsafe int[] VisibleRegion(int cutoff = 1)
    {
        var d = new List<int>(8 + 8 * h) { 32, 1, 0, 0, w, h, 0, 0 };
        byte* p = (byte*)bits;
        for (int y = 0; y < h; y++)
        {
            int x = 0;
            while (x < w)
            {
                while (x < w && p[(y * w + x) * 4 + 3] < cutoff) x++;
                int left = x;
                while (x < w && p[(y * w + x) * 4 + 3] >= cutoff) x++;
                if (left == x) continue;
                d.Add(left); d.Add(y); d.Add(x); d.Add(y + 1);
                d[4] = Math.Min(d[4], left); d[5] = Math.Min(d[5], y);
                d[6] = Math.Max(d[6], x); d[7] = y + 1;
            }
        }
        d[2] = (d.Count - 8) / 4; d[3] = (d.Count - 8) * 4;
        if (d[2] == 0) d[4] = d[5] = d[6] = d[7] = 0;
        return d.ToArray();
    }
    public void Dispose() { effectLayer?.Dispose(); bmp.Dispose(); Native.SelectObject(dc, old); Native.DeleteObject(dib); Native.DeleteDC(dc); }
}

/// Draws the cat with Direct3D 11, which every Windows 10 and 11 has. Without a graphics card it falls back to the processor.
sealed unsafe class Renderer : IDisposable
{
    static Renderer shared; static readonly object gate = new object();
    // Bytecode is device-independent. Cache it across studio, overlay and WARP recovery.
    static byte[] vertexBytecode, pixelBytecode;
    public static Renderer Shared { get { lock (gate) return shared ?? (shared = new Renderer()); } }
    // The desktop worker owns its own device and never waits on the studio renderer's lock.
    public static Renderer Dedicated(bool forceSoftware) => new Renderer(forceSoftware);
    public bool Software { get; private set; }
    bool failNextDrawForTest;
    const int StillDrawing = unchecked((int)0x887A000A);
    sealed class GraphicsDeviceException : InvalidOperationException
    {
        public GraphicsDeviceException(int hr, string what) : base(what + " failed (0x" + hr.ToString("X8") + ")") { HResult = hr; }
    }

    IntPtr dev, ctx, vs, ps, cbU, cbP;
    sealed class Target { public int w, h; public IntPtr tex, rtv, staging; public long used; }
    readonly List<Target> targets = new List<Target>(); long clock;

    [StructLayout(LayoutKind.Sequential)] struct Tex2D { public int w, h, mips, array, format, sampleCount, sampleQuality, usage, bind, cpu, misc; }
    [StructLayout(LayoutKind.Sequential)] struct Buf { public int size, usage, bind, cpu, misc, stride; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr data; public int row, depth; }
    [StructLayout(LayoutKind.Sequential)] struct Viewport { public float x, y, w, h, min, max; }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, IntPtr n, string name, IntPtr defines, IntPtr include, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);

    static void* Fn(IntPtr o, int i) => (*(void***)o)[i];
    static void Ok(int hr, string what) { if (hr < 0) throw new GraphicsDeviceException(hr, what); }
    static void Release(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }

    Renderer(bool forceSoftware = false)
    {
        bool warp = forceSoftware || Environment.GetEnvironmentVariable("CATCURSOR_FORCE_WARP") == "1";
        try { Create(warp); }
        catch (GraphicsDeviceException e) when (!warp)
        {
            Program.RenderNote("Hardware Direct3D initialization failed; using WARP. " + e.Message);
            Create(true);
        }
    }

    void Create(bool warp)
    {
        // Do not probe a failed hardware device again when recovering.
        Software = warp;
        IntPtr shader;
        try
        {
            Ok(D3D11CreateDevice(IntPtr.Zero, warp ? 5 : 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out _, out ctx),
                warp ? "Starting WARP Direct3D 11" : "Starting hardware Direct3D 11");
            var a = CachedShader(ref vertexBytecode, "vs", "vs_4_0");
            var b = CachedShader(ref pixelBytecode, "fs", "ps_4_0");
            fixed (byte* pa = a, pb = b)
            {
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr*, int>)Fn(dev, 12))(dev, (IntPtr)pa, (IntPtr)a.Length, IntPtr.Zero, &shader), "Vertex shader"); vs = shader;
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr*, int>)Fn(dev, 15))(dev, (IntPtr)pb, (IntPtr)b.Length, IntPtr.Zero, &shader), "Pixel shader"); ps = shader;
            }
            cbU = Buffer(sizeof(Uniforms)); cbP = Buffer(sizeof(Prim) * 100);
        }
        catch { DisposeDevice(); throw; }
    }

    static byte[] CachedShader(ref byte[] cached, string entry, string target)
    {
        var existing = System.Threading.Volatile.Read(ref cached);
        if (existing != null) return existing;
        // Never hold a shared lock in the compiler; a stuck first compile must
        // not block a recovery worker. Concurrent startup may compile twice.
        var blob = Compile(entry, target);
        try
        {
            var bytes = new byte[checked((int)Size(blob).ToInt64())];
            Marshal.Copy(Ptr(blob), bytes, 0, bytes.Length);
            return System.Threading.Interlocked.CompareExchange(ref cached, bytes, null) ?? bytes;
        }
        finally { Release(ref blob); }
    }

    void DisposeDevice()
    {
        foreach (var t in targets) Free(t);
        targets.Clear(); Release(ref cbU); Release(ref cbP); Release(ref vs); Release(ref ps); Release(ref ctx); Release(ref dev);
    }
    public void Dispose() { lock (this) DisposeDevice(); }

    int DeviceReason() => dev == IntPtr.Zero ? 0 : ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(dev, 39))(dev);
    void Recover(GraphicsDeviceException failure)
    {
        int reason = DeviceReason();
        Program.RenderNote((Software ? "WARP render failed; recreating WARP. " : "Hardware render failed; switching to WARP. ") +
            failure.Message + "; device removal reason 0x" + reason.ToString("X8"));
        DisposeDevice();
        Create(true);
    }
    static IntPtr Ptr(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Fn(blob, 3))(blob);
    static IntPtr Size(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Fn(blob, 4))(blob);
    static IntPtr Compile(string entry, string target)
    {
        byte[] src; using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("cat.hlsl")) using (var m = new MemoryStream()) { r.CopyTo(m); src = m.ToArray(); }
        int hr = D3DCompile(src, (IntPtr)src.Length, "cat.hlsl", IntPtr.Zero, IntPtr.Zero, entry, target, 1 << 15, 0, out var code, out var err);
        if (hr < 0)
        {
            string message = "Shader: " + (err == IntPtr.Zero ? hr.ToString("X8") : Marshal.PtrToStringAnsi(Ptr(err)));
            Release(ref err); Release(ref code);
            throw new InvalidOperationException(message); // real shader compilation errors remain visible
        }
        Release(ref err); return code;
    }
    IntPtr Buffer(int size)
    {
        var d = new Buf { size = (size + 15) / 16 * 16, bind = 4 }; IntPtr p;
        Ok(((delegate* unmanaged[Stdcall]<IntPtr, Buf*, IntPtr, IntPtr*, int>)Fn(dev, 3))(dev, &d, IntPtr.Zero, &p), "Buffer"); return p;
    }
    static void Free(Target t) { Release(ref t.rtv); Release(ref t.tex); Release(ref t.staging); }
    Target For(int w, int h)
    {
        var t = targets.Find(x => x.w == w && x.h == h);
        if (t == null)
        {
            if (targets.Count >= 6) { targets.Sort((a, b) => a.used.CompareTo(b.used)); Free(targets[0]); targets.RemoveAt(0); }
            t = new Target { w = w, h = h }; IntPtr p;
            var make = (delegate* unmanaged[Stdcall]<IntPtr, Tex2D*, IntPtr, IntPtr*, int>)Fn(dev, 5);
            var d = new Tex2D { w = w, h = h, mips = 1, array = 1, format = 87, sampleCount = 1, bind = 0x20 };       // BGRA, render target
            try
            {
                Ok(make(dev, &d, IntPtr.Zero, &p), "Texture"); t.tex = p;
                d.usage = 3; d.bind = 0; d.cpu = 0x20000; // staging, readable
                Ok(make(dev, &d, IntPtr.Zero, &p), "Readback texture"); t.staging = p;
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Fn(dev, 9))(dev, t.tex, IntPtr.Zero, &p), "Render target"); t.rtv = p;
                targets.Add(t);
            }
            catch { Free(t); throw; }
        }
        t.used = ++clock; return t;
    }

    /// Fills the surface with one frame. `ox`, `oy` is the canvas point at the bottom left corner.
    public void Draw(RigFrame f, Surface to, float scale, float ox = 0, float oy = 0)
    {
        lock (this)
        {
            try { RenderFrame(f, to, scale, ox, oy); }
            catch (GraphicsDeviceException e)
            {
                Recover(e);
                // One bounded retry. Do not mask a persistent failure or loop forever.
                try { RenderFrame(f, to, scale, ox, oy); }
                catch (GraphicsDeviceException retry)
                {
                    throw new InvalidOperationException("WARP rendering failed after device recovery: " + retry.Message, retry);
                }
            }
        }
    }
    // Real WARP startup and a simulated device failure exercise the production recovery path.
    internal static bool TestRecovery(RigFrame f)
    {
        using (var renderer = new Renderer())
        using (var surface = new Surface(96, 88))
        {
            renderer.failNextDrawForTest = true;
            renderer.Draw(f, surface, 0.4f);
            if (!renderer.Software) return false;
            int visible = 0;
            for (int y = 0; y < surface.h; y++) for (int x = 0; x < surface.w; x++)
                if (surface.bmp.GetPixel(x, y).A > 100) visible++;
            // A second frame uses the same WARP device instead of recreating hardware.
            renderer.Draw(f, surface, 0.4f);
            return visible > 10 && renderer.Software && surface.bmp.GetPixel(0, 0).A == 0;
        }
    }

    void RenderFrame(RigFrame f, Surface to, float scale, float ox, float oy)
    {
        if (failNextDrawForTest)
        {
            failNextDrawForTest = false;
            throw new GraphicsDeviceException(unchecked((int)0x887A0005), "Simulated device removal (test)");
        }
        var u = f.u; int n = Math.Min(100, f.prims.Count);
        u.view.x = scale; u.view.y = to.h; u.view.z = n; u.headC.x -= ox; u.headC.y -= oy;
        Prim* pr = stackalloc Prim[100];
        for (int i = 0; i < 100; i++) pr[i] = default; // UpdateSubresource copies the complete constant buffer
        for (int i = 0; i < n; i++)
        {
            var q = f.prims[i];
            q.a.x -= ox; q.a.y -= oy; q.b.x -= ox; q.b.y -= oy; q.sh.x -= ox; q.sh.y -= oy; q.sh.z -= ox; q.sh.w -= oy; pr[i] = q;
        }
        Target t = For(to.w, to.h);
        var update = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, void*, uint, uint, void>)Fn(ctx, 48);
        update(ctx, cbU, 0, IntPtr.Zero, &u, 0, 0); update(ctx, cbP, 0, IntPtr.Zero, pr, 0, 0);
        IntPtr rtv = t.rtv; IntPtr* cbs = stackalloc IntPtr[2]; cbs[0] = cbU; cbs[1] = cbP;
        var v = new Viewport { w = to.w, h = to.h, max = 1 };
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, void>)Fn(ctx, 33))(ctx, 1, &rtv, IntPtr.Zero);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, Viewport*, void>)Fn(ctx, 44))(ctx, 1, &v);
        ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)Fn(ctx, 24))(ctx, 4);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 11))(ctx, vs, IntPtr.Zero, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 9))(ctx, ps, IntPtr.Zero, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Fn(ctx, 16))(ctx, 0, 2, cbs);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void>)Fn(ctx, 13))(ctx, 3, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Fn(ctx, 47))(ctx, t.staging, t.tex);
        // Submit once, then poll a nonblocking staging Map instead of letting the
        // studio dispatcher wait indefinitely on a stalled GPU.
        ((delegate* unmanaged[Stdcall]<IntPtr, void>)Fn(ctx, 111))(ctx); // ID3D11DeviceContext::Flush
        var map = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Fn(ctx, 14);
        var wait = System.Diagnostics.Stopwatch.StartNew();
        Mapped m;
        while (true)
        {
            int hr = map(ctx, t.staging, 0, 1, 0x100000, &m); // D3D11_MAP_FLAG_DO_NOT_WAIT
            if (hr != StillDrawing) { Ok(hr, "Readback map"); break; }
            int reason = DeviceReason(); Ok(reason, "Direct3D device");
            if (wait.ElapsedMilliseconds > (Software ? 8000 : 3000))
                throw new GraphicsDeviceException(hr, "Readback timed out");
            System.Threading.Thread.Sleep(1);
        }
        try
        {
            Native.GdiFlush();
            for (int y = 0; y < to.h; y++) System.Buffer.MemoryCopy((byte*)m.data + y * m.row, (byte*)to.bits + y * to.w * 4, to.w * 4, to.w * 4);
        }
        finally { ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Fn(ctx, 15))(ctx, t.staging, 0); }
    }
}

