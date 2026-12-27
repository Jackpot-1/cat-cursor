using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;

/// The Mac app's checks, plus a few that only make sense on Windows. A scripted mouse is used, so the real pointer never moves.
static class SelfTest
{
    static readonly StringBuilder log = new StringBuilder(); static bool ok = true;
    static void Check(string n, bool b, object note = null) { log.AppendLine((b ? "PASS " : "FAIL ") + n + "  " + note); ok &= b; }
    static MouseSample At(double x, double y) => new MouseSample { p = new P2(x, y) };
    static HashSet<Act> Go(double secs, Follower f, Func<double, int, MouseSample> g) { var s = new HashSet<Act>(); for (int i = 0; i < (int)(secs * 60); i++) { f.step(1 / 60.0, g(i / 60.0, i)); s.Add(f.anim.act); } return s; }
    static Follower Fresh() { var f = new Follower { size = 0.72 }; f.jump(new P2(500, 500)); Go(1.5, f, (t, i) => At(500, 500)); return f; }
    static List<Act> Cues(double secs, Func<double, int, MouseSample> g) { var f = Fresh(); var l = new List<Act>(); for (int i = 0; i < (int)(secs * 60); i++) { f.step(1 / 60.0, g(i / 60.0, i)); if (f.cue is Act a) l.Add(a); } return l; }

    public static bool Logic(string path)
    {
        var f = Fresh(); Check("settles to idle", f.anim.act == Act.idle, f.anim.act);
        var paw = Rig.ProjectGround(M.cos(f.anim.heading) * 33, M.sin(f.anim.heading) * 33);
        Check("paws rest on the pointer", M.hypot(f.pos.x + paw.x * 0.72 - 500, f.pos.y + paw.y * 0.72 - 501) < 2);
        foreach (var (n, x, y) in new[] { ("right", 900.0, 500.0), ("left", 100, 500), ("up", 500, 900), ("down", 500, 100) }) { f = Fresh(); var r = Go(0.6, f, (t, i) => At(x, y)); Check("runs " + n, r.Contains(Act.run)); Check("catches up " + n, M.hypot(f.pos.x - x, f.pos.y - y) < 45, f.gap); }
        foreach (var (n, a) in new[] { ("right", 0f), ("left", M.PI), ("up", M.PI / 2), ("down", -M.PI / 2) }) foreach (var v in new[] { 60.0, 150, 400 })
            { f = Fresh(); Go(1, f, (t, i) => At(500 + Math.Cos(a) * v * t, 500 + Math.Sin(a) * v * t)); Check($"faces {n} when going {n} at {v}", M.abs(M.wrapAngle(f.anim.heading - a)) < 0.3f, f.anim.heading); }
        f = Fresh(); float worst = 0; Go(20, f, (t, i) =>
        {
            var m = At(500 + 380 * Math.Sin(t * 3.1) * Math.Cos(t * 1.7), 500 + 300 * Math.Sin(t * 2.3)); m.leftClicks = i % 47 == 0 ? 1 : 0; m.scroll = i % 200 < 30 ? 6 : 0;
            var p = f.anim.pose; worst = new[] { worst, p.head.Length, p.hip.Length, p.chest.Length, p.fl.Length }.Max(); if (float.IsNaN(worst)) worst = 999; return m;
        }); Check("body holds together", worst < 95, worst);
        f = Fresh(); for (int i = 0; i < 40; i++) { var m = At(900, 500); m.leftClicks = 1; f.step(0.5, m); } Check("survives a slow computer", f.anim.pose.head.Length < 95);
        f = Fresh(); Check("slow move walks", Go(1, f, (t, i) => At(500 + 90 * t, 500)).Contains(Act.walk));
        MouseSample Still500(Action<int, Box> c, int i) { var b = new Box { m = At(500, 500) }; c(i, b); return b.m; }
        bool Does(double secs, Act a, Action<int, Box> c) { f = Fresh(); return Go(secs, f, (t, i) => Still500(c, i)).Contains(a); }
        Check("left click", Does(0.1, Act.leftPaw, (i, b) => b.m.leftClicks = i == 2 ? 1 : 0)); Check("right click", Does(0.1, Act.rightPaw, (i, b) => b.m.rightClicks = i == 2 ? 1 : 0)); Check("middle click", Does(0.1, Act.bothPaws, (i, b) => b.m.otherClicks = i == 2 ? 1 : 0));
        f = Fresh(); Check("drag", Go(0.5, f, (t, i) => { var m = At(500 + 100 * t, 500); m.left = true; m.leftClicks = i == 0 ? 1 : 0; return m; }).Contains(Act.drag));
        Go(1, f, (t, i) => At(550, 500)); Check("drag ends", f.anim.act == Act.idle, f.anim.act);
        Check("scroll rolls", Does(0.4, Act.roll, (i, b) => b.m.scroll = 4)); Go(1, f, (t, i) => At(500, 500)); Check("roll ends", f.anim.act == Act.idle, f.anim.act);
        Check("volume talks", Does(0.1, Act.meow, (i, b) => b.m.volume = i == 1 ? 0.5f : (float?)null)); Check("busy waits", Does(0.2, Act.loading, (i, b) => b.m.busy = true));
        f = Fresh(); var s = Go(1.6, f, (t, i) => At(500 + 35 * Math.Sin(t * 2 * Math.PI * 3), 500)); Check("gentle shake purrs", s.Contains(Act.purr) && !s.Contains(Act.fall));
        f = Fresh(); s = Go(1.6, f, (t, i) => At(500 + 150 * Math.Sin(t * 2 * Math.PI * 4), 500)); Check("hard shake falls", s.Contains(Act.fall) && !s.Contains(Act.purr));
        foreach (var (n, wide, fast, a) in new[] { ("spinning", 150.0, 4.0, Act.fall), ("purring", 35.0, 3.0, Act.purr) })
        {
            f = Fresh(); for (int i = 0; i < 200 && f.anim.act != a; i++) f.step(1 / 60.0, At(500 + wide * Math.Sin(i / 60.0 * 2 * Math.PI * fast), 500));
            int stalls = 0, busy = 0; double far = 0; for (int i = 0; i < 100; i++) { double q = i / 60.0 * 2.2; var p = f.pos; f.step(1 / 60.0, At(500 + 400 * Math.Sin(q), 900 - 400 * Math.Cos(q))); if (f.anim.act == a) busy++; if (i > 30) { far = Math.Max(far, f.gap); if (M.hypot(f.pos.x - p.x, f.pos.y - p.y) < 2) stalls++; } }
            Check("glides along while " + n, stalls == 0 && busy == 100 && far < 260, $"{stalls} stalls, {busy} frames, {far:0} away");
        }
        f = Fresh(); s = Go(60, f, (t, i) => At(500, 500)); Check("sits, then sleeps", s.Contains(Act.sit) && f.anim.act == Act.sleep); Check("wakes", Go(0.3, f, (t, i) => At(530, 500)).Contains(Act.wake));
        // Use the real follower rather than fixed snapshots: an animation ending
        // must not stop the idle clock, breathing, or future transitions.
        var quietFollower = Fresh(); quietFollower.anim.animal = Animal.hedgehog; quietFollower.toy = Plaything.yarn;
        var quietMoves = Go(100, quietFollower, (time, i) => At(500, 500));
        float sleepClock = quietFollower.anim.time, sleepHead = quietFollower.anim.pose.head.z;
        Go(0.7, quietFollower, (time, i) => At(500, 500));
        Check("hedgehog loops through quiet moves and continues breathing after sleep", quietMoves.Contains(Act.play) &&
            quietFollower.anim.act == Act.sleep &&
            quietFollower.anim.time > sleepClock + 0.5f && Math.Abs(quietFollower.anim.pose.head.z - sleepHead) > 0.001f);
        var wakeMoves = Go(1.3, quietFollower, (time, i) => At(530, 500));
        Check("hedgehog leaves sleep and resumes after one-shot wake", wakeMoves.Contains(Act.wake) && quietFollower.anim.act != Act.wake);
        f = Fresh(); f.allowSleep = false; Check("no nap when off", !Go(60, f, (t, i) => At(500, 500)).Contains(Act.sleep));
        // All resting states should still move the visible body over every
        // quarter second, not only the tail, which hedgehogs barely have.
        foreach (var animal in new[] { Animal.hedgehog, Animal.cat })
        foreach (var act in new[] { Act.idle, Act.sit, Act.sleep, Act.play })
        {
            var a = new Animator { animal = animal, toys = Plaything.yarn };
            a.play(act, true); a.seek(2);
            bool movingEachWindow = true;
            for (int interval = 0; interval < 100; interval++)
            {
                var old = a.pose;
                for (int i = 0; i < 15; i++) a.step(1 / 60f);
                var now = a.pose;
                movingEachWindow &= (now.head - old.head).Length + (now.chest - old.chest).Length +
                    (now.hip - old.hip).Length + (now.fl - old.fl).Length + (now.fr - old.fr).Length +
                    Math.Abs(now.headRoll - old.headRoll) * 20 > 0.02f;
            }
            Check(animal + " " + act + " continuously animates the visible body", movingEachWindow);
        }

        Follower Left(Plaything toy) { var q = Fresh(); q.toy = toy; return q; }
        f = Left(Plaything.yarn); Check("starts looping play promptly", Go(2, f, (t, i) => At(500, 500)).Contains(Act.play)); s = Go(45, f, (t, i) => At(500, 500));
        Check("plays continuously without scheduled sitting gaps", s.SetEquals(new[] { Act.play })); Go(40, f, (t, i) => At(500, 500)); Check("sleeps after playing", f.anim.act == Act.sleep);
        f = Left(Plaything.fish); Check("plays nothing while you type", !Go(60, f, (t, i) => { var m = At(500, 500); m.typed = i % 60 == 0; return m; }).Contains(Act.play));
        foreach (var toy in Toys.Real)
        {
            f = Left(toy); Go(18, f, (t, i) => At(500, 500)); Check("plays with " + toy, f.anim.act == Act.play && f.anim.toy == toy && f.anim.toyShow > 0.95f);
            float jump = 0, body = 0; var old = toy.At(0).p; for (int i = 1; i < 3000; i++) { var here = toy.At(i / 120f).p; jump = Math.Max(jump, (here - old).Length); old = here; }
            var a = new Animator { toys = toy }; a.play(Act.play); for (int i = 0; i < 1500; i++) { a.step(1 / 60f); body = new[] { body, a.pose.head.Length, a.pose.fl.Length, a.pose.hl.Length }.Max(); }
            Check(toy + " moves smoothly", jump < 5 && body < 95, jump + " " + body);
            Go(0.1, f, (t, i) => At(560, 500)); Check("drops the " + toy + " when the mouse moves", f.anim.act != Act.play); Go(0.4, f, (t, i) => At(560, 500)); Check("and it is gone", f.anim.toyShow < 0.02f);
        }
        f = Left(Plaything.none); Check("no toy, no play", !Go(39, f, (t, i) => At(500, 500)).Contains(Act.play)); f = Left(Plaything.any); Go(18, f, (t, i) => At(500, 500)); Check("surprise picks a real toy", Toys.Real.Contains(f.anim.toy) && f.anim.act == Act.play);
        Check("one sound per click", Cues(1, (t, i) => Still500((n, b) => b.m.leftClicks = n == 2 ? 1 : 0, i)).SequenceEqual(new[] { Act.leftPaw })); Check("one sound per scroll", Cues(1, (t, i) => Still500((n, b) => b.m.scroll = 4, i)).SequenceEqual(new[] { Act.roll }));
        Check("one sound per volume change", Cues(1, (t, i) => Still500((n, b) => b.m.volume = n == 1 ? 0.5f : (float?)null, i)).SequenceEqual(new[] { Act.meow }));
        Check("hard shake sounds once", Cues(1.6, (t, i) => At(500 + 150 * Math.Sin(t * 2 * Math.PI * 4), 500)).SequenceEqual(new[] { Act.fall })); Check("moving and resting are silent", Cues(60, (t, i) => At(500 + Math.Min(400, 300 * t), 500)).Count == 0);
        var broken = Sounds.Broken(); Check("every sound is there", broken.Length == 0, string.Join(" ", broken));
        f = Fresh(); Go(0.6, f, (t, i) => At(900, 500)); Go(1.5, f, (t, i) => At(900, 500)); Check("turns back to face you", M.abs(M.wrapAngle(f.anim.heading + 0.8f)) < 0.1f, f.anim.heading);
        var hedgehog = Style.Builtins.First(x => x.id == "hedgehog");
        foreach (Act act in Enum.GetValues(typeof(Act)))
        {
            var anim = new Animator(); anim.play(act); anim.seek(0.4f);
            var rig = Rig.Build(anim.pose, hedgehog, -1.7f, anim.eyes, -1, 0.4f);
            Check("hedgehog " + act + ": quill geometry", rig.prims.Count(p => p.info.x == (int)Part.quill) == 35 && rig.prims.Count < 100 && rig.prims.All(p => !float.IsNaN(p.a.x) && !float.IsInfinity(p.a.x) && !float.IsNaN(p.b.y) && !float.IsInfinity(p.b.y)));
        }
        var clam = Style.Builtins.First(x => x.id == "clam");
        var clamAnim = new Animator { animal = Animal.clam };
        foreach (float angle in new[] { -2.35f, -1.57f, 0, 1.57f })
        foreach (float age in new[] { -1f, 0.16f, 0.42f }) {
            var r = Rig.Build(clamAnim.pose, clam, angle, EyeMode.open, -1, 0.4f, attackAge: age);
            Check("clam shell geometry", r.prims.Count(p => p.info.x == (int)Part.shell) == 44 && r.prims.Count < 100 && r.prims.All(p => !float.IsNaN(p.a.x) && !float.IsInfinity(p.a.x) && !float.IsNaN(p.b.z) && !float.IsInfinity(p.b.z)));
            Check("clam hides pearl only when shut", r.prims.Count(p => p.info.x == (int)Part.pearl) == (age == 0.16f ? 0 : 1));
        }
        clamAnim.play(Act.roll); clamAnim.seek(0.4f);
        Check("clam closes during roll", !Rig.Build(clamAnim.pose, clam, -1.7f, clamAnim.eyes, -1, 0.4f).prims.Any(p => p.info.x == (int)Part.pearl));
        foreach (var character in Style.Builtins.Where(x => x.animal == Animal.godzilla || x.animal == Animal.vader))
        foreach (Act act in Enum.GetValues(typeof(Act)))
        {
            var anim = new Animator { animal = character.animal }; anim.play(act); anim.seek(0.4f);
            var rig = Rig.Build(anim.pose, character, -1.7f, anim.eyes, -1, 0.4f, attackAge: anim.AttackAge);
            Check(character.id + " " + act + ": figure and attack anchor", rig.prims.Count > 10 && rig.prims.Count < 100 && rig.prims.All(p => !float.IsNaN(p.a.x) && !float.IsInfinity(p.a.x) && !float.IsNaN(p.b.y) && !float.IsInfinity(p.b.y)) && !float.IsNaN(rig.attackBase.x) && !float.IsInfinity(rig.attackBase.x) && !float.IsNaN(rig.attackBase.y) && !float.IsInfinity(rig.attackBase.y));
        }
        foreach (var character in Style.Builtins.Where(x => x.animal == Animal.godzilla || x.animal == Animal.vader))
        {
            var anim = new Animator { animal = character.animal }; anim.play(Act.leftPaw); anim.held = true;
            for (int i = 0; i < 36; i++) anim.step(1 / 60f);
            Check(character.id + " attack progresses with button held", anim.t > 0.50f && !anim.finished);
            foreach (float age in new[] { -1f, 0f, 0.2f, 0.6f, 1.18f })
            foreach (float heading in new[] { -2.4f, -1.57f, 0, 1.57f })
            {
                var rig = Rig.Build(anim.pose, character, heading, EyeMode.open, -1, 0.6f, attackAge: age);
                var weapons = rig.prims.Where(p => p.info.x == (int)Part.weapon).ToArray();
                bool expected = character.animal == Animal.vader || (age >= 0 && age <= 0.76f);
                Check(character.id + " " + age + " " + heading + " weapon phase", weapons.Length == (expected ? 1 : 0) && rig.prims.Count < 100 && weapons.All(p => !float.IsNaN(p.a.z) && !float.IsInfinity(p.a.z) && !float.IsNaN(p.b.z) && !float.IsInfinity(p.b.z)));
            }
        }
        // Single scroll pulses interrupt held taps and give a complete visible turn.
        f = Fresh(); var hit = At(500, 500); hit.left = true; hit.leftClicks = 1; f.step(1 / 60.0, hit);
        var scroll = At(500, 500); scroll.scroll = 0.15; f.step(1 / 60.0, scroll);
        Go(0.65, f, (t, i) => At(500, 500));
        Check("single scroll overrides a tap and completes a flip", f.anim.act == Act.roll && Math.Abs(f.anim.rollAngle) >= 2 * Math.PI);
        var vader = Style.Builtins.First(x => x.animal == Animal.vader); var va = new Animator { animal = Animal.vader };
        var leftBlade = Rig.Build(va.pose, vader, -1.57f, EyeMode.open, -1, 0.09f, attackAge: 0.09f, attackDirection: 1);
        var rightBlade = Rig.Build(va.pose, vader, -1.57f, EyeMode.open, -1, 0.09f, attackAge: 0.09f, attackDirection: -1);
        Check("Vader swipes in both directions", leftBlade.attackDir.x * rightBlade.attackDir.x < 0);
        // A toy uses GDI+ clipping; historically that could blacken the whole layered window.
        // Test the very same live frame buffer through toy, sleep and idle transitions.
        using (var canvas = new Surface(240, 220))
        {
            bool clean = true, visible = true;
            foreach (var pet in new[] { hedgehog, vader, Style.Builtins.First(x => x.animal == Animal.cat) })
            {
                var idleAnim = new Animator { animal = pet.animal, heading = -2.35f, toys = Plaything.yarn };
                foreach (var act in new[] { Act.idle, Act.play, Act.sleep, Act.idle, Act.leftPaw, Act.play })
                {
                    idleAnim.play(act, true);
                    foreach (float age in new[] { 0.25f, 1.5f, 3.2f })
                    {
                        idleAnim.seek(age);
                        Still.Live(canvas, idleAnim, pet, 1);
                        canvas.PrepareForPresentation();
                        clean &= canvas.bmp.GetPixel(0, 0).A == 0 && canvas.bmp.GetPixel(239, 0).A == 0 &&
                                 canvas.bmp.GetPixel(0, 219).A == 0 && canvas.bmp.GetPixel(239, 219).A == 0;
                        // A wide unobstructed outer strip must remain transparent, not a dark rectangle.
                        for (int x = 0; x < 240; x += 4) clean &= canvas.bmp.GetPixel(x, 0).A == 0;
                        int count = 0;
                        for (int y = 0; y < 220; y += 10) for (int x = 0; x < 240; x += 10)
                            if (canvas.bmp.GetPixel(x, y).A > 100) count++;
                        visible &= count > 5 && count < 300;
                    }
                }
            }
            Check("idle, play and sleep retain transparent overlay background", clean && visible);
            canvas.Clear();
            canvas.DrawEffects(g => { using (var b = new SolidBrush(Color.FromArgb(128, 200, 100, 50))) g.FillRectangle(b, 20, 20, 10, 10); });
            Color c = canvas.bmp.GetPixel(24, 24);
            Check("effect-only alpha remains transparent outside its shape", canvas.bmp.GetPixel(0, 0).A == 0 && Math.Abs(c.A - 128) <= 1);
            canvas.Clear(); canvas.DrawEffects(g => { });
            Check("cached effect layer clears on the next frame", canvas.bmp.GetPixel(24, 24).A == 0);
        }
        using (var canvas = new Surface(40, 40))
        {
            canvas.Clear();
            canvas.DrawEffects(g => { g.Clear(Color.Black); g.FillRectangle(Brushes.White, 10, 10, 20, 20); g.FillRectangle(Brushes.Black, 14, 14, 12, 12); });
            canvas.PrepareForPresentation();
            Check("opaque-black canvas recovery preserves enclosed black pixels",
                canvas.RecoveredOpaqueBackdrop && canvas.bmp.GetPixel(0, 0).A == 0 &&
                canvas.bmp.GetPixel(20, 20).A == 255 && canvas.bmp.GetPixel(20, 20).R == 0);
            var data = canvas.VisibleRegion();
            var region = Native.ExtCreateRegion(IntPtr.Zero, (uint)(data.Length * sizeof(int)), data);
            try { Check("visible region omits canvas corners and keeps opaque body",
                region != IntPtr.Zero && !Native.PtInRegion(region, 0, 0) && Native.PtInRegion(region, 20, 20)); }
            finally { if (region != IntPtr.Zero) Native.DeleteObject(region); }
            canvas.Clear(); canvas.DrawEffects(g => g.FillRectangle(Brushes.Red, 5, 5, 5, 5));
            canvas.PrepareForPresentation();
            Check("normal transparency is not treated as corrupt", !canvas.RecoveredOpaqueBackdrop && canvas.bmp.GetPixel(6, 6).A == 255);
        }
        using (var canvas = new Surface(40, 40))
        using (var rgb = new Surface(40, 40))
        {
            canvas.Clear();
            canvas.DrawEffects(g => { g.Clear(Color.FromArgb(230, 6, 8, 10)); g.FillRectangle(Brushes.White, 10, 10, 20, 20); g.FillRectangle(Brushes.Black, 14, 14, 8, 8); g.FillRectangle(Brushes.Magenta, 24, 24, 4, 4); });
            canvas.PrepareForPresentation();
            canvas.CopyDesktopKeyTo(rgb);
            int Pixel(Surface a, int x, int y) => System.Runtime.InteropServices.Marshal.ReadInt32(a.bits, (y * a.w + x) * 4) & 0x00ffffff;
            Check("near-black backdrop is removed without deleting black or magenta character pixels",
                canvas.RecoveredOpaqueBackdrop && Pixel(rgb, 0, 0) == Surface.DesktopKey &&
                Pixel(rgb, 16, 16) == 0 && Pixel(rgb, 25, 25) != Surface.DesktopKey);
            canvas.Clear();
            canvas.DrawEffects(g => { using (var b = new SolidBrush(Color.FromArgb(64, 255, 255, 255))) g.FillRectangle(b, 5, 5, 8, 8); });
            canvas.PrepareForPresentation(); canvas.CopyDesktopKeyTo(rgb);
            Check("desktop RGB key excludes low-alpha pixels without changing source", Pixel(rgb, 6, 6) == Surface.DesktopKey && canvas.bmp.GetPixel(6, 6).A == 64);
        }
        var recoveryStyle = Style.Builtins.First(x => x.animal == Animal.hedgehog);
        var recoveryAnim = new Animator { animal = recoveryStyle.animal };
        var recoveryRig = Rig.Build(recoveryAnim.pose, recoveryStyle, -2.35f, EyeMode.open, -1, 0);
        Check("device loss retries on WARP and retains visible transparent pixels", Renderer.TestRecovery(recoveryRig));
        var js = new System.Web.Script.Serialization.JavaScriptSerializer(); int lost = 0;
        for (int i = 0; i < 200; i++) { var r = Style.Surprise(); if (Style.FromJson(js.Deserialize<Dictionary<string, object>>(js.Serialize(r.ToJson()))).Key != r.Key) lost++; } Check("styles survive saving", lost == 0, lost);
        var mac = Style.FromJson(js.Deserialize<Dictionary<string, object>>("{\"id\":\"X\",\"name\":\"From a Mac\",\"animal\":\"fox\",\"pattern\":2,\"accessory\":\"bow\",\"fluff\":2.4000000953674316,\"nose\":true,\"emoji\":\"\U0001F438\"}")); Check("opens a style made on a Mac", mac.animal == Animal.fox && mac.pattern == Pattern.tuxedo && mac.accessory == Accessory.bow && mac.nose);
        var a1 = new Model(); a1.set.sounds = false; a1.set.soundVolume = 0.3; a1.Select("marmalade"); a1.Edit(x => x.fur = "3366FF"); a1.Edit(x => x.name = "Blue"); Check("editing a built-in makes one copy", a1.custom.Count == 1 && a1.Current.name == "Blue" && Style.Builtins[1].fur == "F08C2E");
        a1.Save(); var b1 = new Model(); Check("settings and styles survive a restart", b1.custom.Count == 1 && b1.Current.Key == a1.Current.Key && !b1.set.sounds && b1.set.soundVolume == 0.3); b1.Remove(b1.Current); Check("delete falls back to Midnight", b1.custom.Count == 0 && b1.Current.id == "midnight"); b1.Save();
        var en = Lang.English.texts; var ids = Lang.All.Where(l => l.file == null).Select(l => l.id).ToArray(); Check("ships five languages", new[] { "en", "zh-Hans", "fr", "ja", "es" }.All(ids.Contains), string.Join(" ", ids));
        foreach (var l in Lang.All.Where(l => l.file == null && l.id != "en")) { var gone = en.Keys.Where(k => Language.Base(k) == k && !l.texts.ContainsKey(k)).ToArray(); Check(l.code + " is complete", gone.Length == 0, string.Join(" ", gone)); }
        var need = Enum.GetNames(typeof(Act)).Select(x => "move." + x).Concat(Enum.GetNames(typeof(Plaything)).Select(x => "toy." + x)).Concat(Enum.GetNames(typeof(Animal)).Select(x => "animal." + x)).Concat(Enum.GetNames(typeof(Pattern)).Select(x => "pattern." + x)).Concat(Enum.GetNames(typeof(Accessory)).Select(x => "wear." + x)).Concat(Style.Builtins.Select(x => "style." + x.id)).Where(k => !en.ContainsKey(k)).ToArray(); Check("every move and style has a text", need.Length == 0, string.Join(" ", need));
        Lang.Use("en"); Check("English stays as it was", Style.Builtins.All(x => x.Title == x.name && x.Says == x.word) && Lang.L("menu.off") == "Turn off" && Lang.L("cursor.login") == "Open when I sign in");
        string Finds(params string[] w) => Lang.Match(w)?.id;
        Check("follows the computer", Finds("fr-CA") == "fr" && Finds("zh-CN") == "zh-Hans" && Finds("es-MX") == "es" && Finds("ja") == "ja" && Finds("xx", "ja-JP") == "ja" && Finds("en-GB", "fr") == "en" && Finds("") == null); Check("Traditional Chinese readers don't get Simplified", Finds("zh-Hant-TW") == null && Finds("zh-HK") == null);
        Lang.Use("fr"); var own = Style.Builtins[8].Copy(); string was = own.Title; own.id = "X"; own.word = "Hello"; Check("built-in styles are translated, own names and words are not", was == "Ours" && own.Title == "Bear" && own.Says == "Hello" && Style.Builtins[8].Says == "GROAR !");
        Check("a copy of a copy keeps its name", Model.CopyName("Ours") == "Ours à moi" && Model.CopyName("Ours à moi") == "Ours à moi"); Check("fills in words", Lang.L("delete.ask", "name", "{name} $1") == "Supprimer « {name} $1 » ?");
        Language Read(string t) { try { return new Language(t, "t", null, en); } catch (Language.Problem) { return null; } }
        var bits = Read("{\"language\":\"Test\",\"code\":\"xx\",\"texts\":{\"tab.style\":\"Look\",\"delete.ask\":\"Gone?\",\"nonsense\":\"x\",\"tab.cursor\":5,\"edit.nose\":\" \"}}"); Check("keeps only the good lines of a file", bits != null && bits.texts.Count == 1 && bits.texts["tab.style"] == "Look");
        Check("refuses broken files", Read("{") == null && Read("[]") == null && Read("{\"texts\":{\"tab.style\":\"x\"}}") == null && Read("{\"language\":\"A\",\"texts\":{}}") == null); Check("the file to translate opens again", Read(Lang.Template())?.texts.Count == en.Count && Lang.Template().Contains("My language"));
        string mineFile = Path.Combine(Store.Folder, "in.txt"); File.WriteAllText(mineFile, "{\"language\":\"Nederlands\",\"code\":\"nl\",\"author\":\"../../An na\",\"texts\":{\"tab.style\":\"Stijl\"}}"); var nl = Lang.Add(mineFile); int had = Lang.All.Count; Lang.Add(mineFile);
        b1.Speak(nl.id); Check("somebody's own language works", Lang.L("tab.style") == "Stijl" && Lang.L("tab.cursor") == "Cursor" && Finds("nl-BE") == nl.id, nl.id); Check("its file stays in its folder", Path.GetFullPath(Path.GetDirectoryName(nl.file)) == Path.GetFullPath(Lang.Folder)); Check("adding it again replaces it", Lang.All.Count == had);
        b1.Save(); Lang.Use("en"); var again = new Model(); Check("the language is remembered", again.set.language == nl.id && Lang.Now.id == nl.id); Lang.Remove(nl); again.Speak(""); Check("a language can be removed", Lang.All.Count == had - 1 && Lang.Now.file == null); again.Speak("en"); again.Save();
        b1.AtLogin = true; bool on = b1.AtLogin; b1.AtLogin = false; Check("opens at sign-in, and can be turned off", on && !b1.AtLogin);
        File.WriteAllText(path, log.ToString()); return ok;
    }
    sealed class Box { public MouseSample m; }

    static void Shot(string path) { var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; using (var i = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(i)) g.CopyFromScreen(b.X, b.Y, 0, 0, b.Size); i.Save(path, ImageFormat.Png); } }

    /// Puts the real overlay on the real screen, first with a scripted pointer, then with simulated mouse input.
    public static bool Screen(string dir)
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen.Bounds; double cx = area.Width / 2.0, cy = -area.Height / 2.0; var seen = new HashSet<Act>(); int n = 0, frames = 0; double next = 0; var end = new ManualResetEvent(false);
        var model = new Model(); model.set.sounds = false; model.Select("marmalade");
        var o = new Overlay(model) { done = () => end.Set() };
        o.script = t =>
        {
            var m = At(cx, cy);
            if (t < 1.5) m.p = new P2(cx + 300 * Math.Cos(t * 3), cy + 160 * Math.Sin(t * 3));
            else if (t < 3) m.leftClicks = t > 2.2 && !seen.Contains(Act.leftPaw) ? 1 : 0;
            else if (t < 4) m.scroll = 5;
            else if (t < 5.5) m.volume = t > 4.4 && !seen.Contains(Act.meow) ? 0.8f : (float?)null;
            else if (t < 7) m.p = new P2(cx + 160 * Math.Sin(t * 25), cy);
            else if (t > 10) return null;
            return m;
        };
        o.watch = (t, s, f) => { frames++; seen.Add(f.anim.act); if (t > next) { next = t + 0.5; s.bmp.Save(Path.Combine(dir, $"frame{++n:00}.png"), ImageFormat.Png); } };
        var w = System.Diagnostics.Stopwatch.StartNew(); o.Start(); Thread.Sleep(4800); Shot(Path.Combine(dir, "screen.png")); end.WaitOne(20000); double secs = w.Elapsed.TotalSeconds; o.Stop();
        Check("the cat runs on screen", o.failed == null && frames > 50, $"{frames} frames in {secs:0.0} s, render recoveries: {o.renderRecoveries} {o.failed}");
        foreach (var a in new[] { Act.run, Act.leftPaw, Act.roll, Act.meow, Act.fall }) Check("shows " + a, seen.Contains(a));

        // Exercise the same HWND through the reported quiet poses, not just one
        // static frame. Check both the actual compositor mode and its physical region.
        using (var layer = new Layer(false))
        {
            var pet = Style.Builtins.First(x => x.animal == Animal.hedgehog);
            var idle = new Animator { animal = pet.animal, heading = -2.35f, toys = Plaything.yarn };
            bool exact = true, keyed = true;
            foreach (var (act, age) in new[] { (Act.idle, 0.5f), (Act.sit, 2.4f), (Act.play, 1.5f), (Act.sleep, 4f), (Act.wake, 0.4f), (Act.sit, 1.5f) })
            {
                idle.play(act); idle.seek(age);
                var surface = layer.Canvas(240, 220); Still.Live(surface, idle, pet, 1);
                int x0 = (int)cx - 120, y0 = (int)-cy - 110;
                layer.Present(x0, y0, 1); layer.Show(true);
                if (act == Act.sleep) { layer.Present(x0, y0, 0); layer.Present(x0, y0, 1); }
                keyed &= Native.GetLayeredWindowAttributes(layer.Handle, out int key, out byte opacity, out uint flags) &&
                    key == Surface.DesktopKey && opacity == 255 && (flags & 3) == 3;
                var region = Native.CreateRectRgn(0, 0, 0, 0);
                try
                {
                    int type = Native.GetWindowRgn(layer.Handle, region);
                    exact &= type >= 2 && !Native.PtInRegion(region, 0, 0);
                    for (int y = 0; y < 220; y += 4) for (int x = 0; x < 240; x += 4)
                        exact &= Native.PtInRegion(region, x, y) == (surface.bmp.GetPixel(x, y).A >= Surface.DesktopAlphaCutoff);
                }
                finally { Native.DeleteObject(region); }
            }
            Check("hedgehog idle, sit, play, sleep and wake use desktop color key", keyed);
            Check("hedgehog quiet pose changes always clip the transparent background", exact);
            Shot(Path.Combine(dir, "idle-yarn-region.png"));
        }

        // Exercise the new, actually used WPF backend: independently owned
        // HWND, tight alpha crop, and rejection of a corrupt rectangular frame.
        using (var companion = new CompanionWindow())
        {
            var surface = companion.Canvas(100, 100);
            surface.Clear(); surface.DrawEffects(g => g.FillRectangle(Brushes.Orange, 20, 25, 30, 40));
            int x = (int)cx - 50, y = (int)-cy - 50;
            companion.Present(x, y, 1); companion.Show(true);
            bool ready = SpinWait.SpinUntil(() => { companion.Touch(); return companion.FramesPresented > 0 && Native.IsWindowVisible(companion.Handle); }, 8000);
            bool crop = ready && Native.GetWindowRect(companion.Handle, out var r) && r.r - r.l == 32 && r.b - r.t == 42 &&
                r.l == x + 19 && r.t == y + 24;
            Check("WPF desktop companion presents a tightly cropped transparent sprite", crop);
            surface.Clear(); surface.DrawEffects(g => g.Clear(Color.FromArgb(255, 25, 25, 25)));
            companion.Present(x + 10, y + 10, 1);
            bool kept = SpinWait.SpinUntil(() => { companion.Touch(); return Native.GetWindowRect(companion.Handle, out var q) &&
                q.r - q.l == 32 && q.b - q.t == 42 && q.l == x + 29 && q.t == y + 34; }, 2500);
            Check("WPF rejects an opaque corrupt canvas and moves the previous clean sprite", kept);
            companion.Show(false);
            Check("WPF companion can hide without a rectangular ghost", SpinWait.SpinUntil(() => !Native.IsWindowVisible(companion.Handle), 2000));
        }

        // Real input, sent through Windows itself
        long arrow = SystemPointer.Fingerprint(); seen.Clear(); o = new Overlay(model);
        int liveFrames = 0;
        o.observeForTest = f => { lock (seen) seen.Add(f.anim.act); };
        o.watch = (t, s, f) => Interlocked.Increment(ref liveFrames);
        o.Start();
        Check("real desktop renderer produces its first frame", SpinWait.SpinUntil(() => Volatile.Read(ref liveFrames) > 0, 15000));
        Thread.Sleep(300); long dot = SystemPointer.Fingerprint(); Check("the arrow turns into a dot", dot != arrow);
        void Send(int x, int y, int data, int flags) => Native.SendInput(1, new[] { new Native.MOUSEINPUT { dx = x, dy = y, data = data, flags = flags } }, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MOUSEINPUT)));
        void Move(double x, double y) => Send((int)(x * 65535), (int)(y * 65535), 0, 0x8001);
        bool Saw(Act a) { lock (seen) return seen.Contains(a); }
        for (int i = 0; i < 40; i++) { Move(0.3 + i * 0.01, 0.5); Thread.Sleep(15); } Thread.Sleep(900); Native.GetCursorPos(out var at); Check("simulated mouse moves the pointer", Math.Abs(at.x - 0.69 * area.Width) < 5, at.x); Check("follows the real pointer", Saw(Act.run) || Saw(Act.walk)); double S = Native.Scale(at);
        Check("stands at the real pointer", M.hypot(o.follower.pos.x - at.x / S, o.follower.pos.y + at.y / S) < 45, $"{o.follower.pos.x:0},{o.follower.pos.y:0} pointer {at.x},{at.y}"); Shot(Path.Combine(dir, "live.png"));
        Send(0, 0, 0, 0x8); Send(0, 0, 0, 0x10); Thread.Sleep(600); Check("hears a right click", Saw(Act.rightPaw));
        // Exercise the new wheel path independently of Raw Input, without a focused studio window.
        using (var wheel = new WheelListener())
        {
            Send(0, 0, -120, 0x800); Thread.Sleep(250);
            Check("global wheel listener hears vertical scrolling", wheel.Drain() < 0);
            Send(0, 0, 120, 0x1000); Thread.Sleep(250);
            Check("global wheel listener hears horizontal scrolling", wheel.Drain() > 0);
        }
        lock (seen) seen.Remove(Act.roll);
        for (int i = 0; i < 6; i++) { Send(0, 0, -120, 0x800); Thread.Sleep(60); } Thread.Sleep(300); Check("hears scrolling", Saw(Act.roll));
        o.ToggleYarn(); Thread.Sleep(500); Check("throws the yarn", o.HasYarn && o.failed == null); Shot(Path.Combine(dir, "yarn.png")); o.ToggleYarn(); Thread.Sleep(300); Check("puts the yarn away", !o.HasYarn);
        model.set.hidePointer = false; Thread.Sleep(500); Check("shows the arrow when asked", SystemPointer.Fingerprint() == arrow); model.set.hidePointer = true; Thread.Sleep(500);
        // Typing only dims the companion; the pointer remains visible.
        void Key() { foreach (int up in new[] { 0, 2 }) Native.SendInput(1, new[] { new Native.MOUSEINPUT { type = (IntPtr)1, dx = 0x10, dy = up } }, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MOUSEINPUT))); }
        bool Soon(Func<bool> f) => SpinWait.SpinUntil(() => { Thread.Sleep(30); return f(); }, 3000);
        Check("asks Windows what it may hear", Reach.Now() == Hearing.all, Reach.Now());
        model.set.hideTyping = true; Key(); Thread.Sleep(350); Check("typing keeps the dot visible", SystemPointer.Fingerprint() == dot);
        Thread.Sleep(900); Check("typing dimming has recovered", SystemPointer.Fingerprint() == dot);
        o.hearing = () => Hearing.administrator; Check("the dot stays visible in an administrator program", Soon(() => SystemPointer.Fingerprint() == dot));
        Key(); Thread.Sleep(700); Check("and stays there", SystemPointer.Fingerprint() == dot);
        o.hearing = () => Hearing.elsewhere; Check("the permission screen gets the normal arrow", Soon(() => SystemPointer.Fingerprint() == arrow));
        o.hearing = () => Hearing.all; Check("and the dot returns after it", Soon(() => SystemPointer.Fingerprint() == dot));
        o.Stop(); Check("real desktop keeps publishing frames during input", liveFrames > 5, liveFrames); Check("gives the arrow back", SystemPointer.Fingerprint() == arrow); Check("no errors", o.failed == null, o.failed);
        File.WriteAllText(Path.Combine(dir, "screen.txt"), log.ToString()); return ok;
    }

    /// Separate regression with a bounded wait for *actual* recovery, including
    /// on slow CI software devices. No fixed 13-second animation cutoff.
    public static bool Freeze(string path)
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        double cx = area.Width / 2.0, cy = -area.Height / 2.0;
        var model = new Model(); model.set.sounds = false;
        model.Select(Style.Builtins.First(x => x.animal == Animal.hedgehog).id);
        var stalled = new Overlay(model);
        int injected = 0, ticksAtStall = 0, afterRecovery = 0;
        bool tapped = false;
        stalled.script = time =>
        {
            var m = At(cx, cy);
            if (time > 0.4 && !tapped) { m.leftClicks = 1; tapped = true; }
            return m;
        };
        stalled.renderDelayForTest = anim =>
        {
            if (tapped && anim.time > 1.4f && (anim.act == Act.idle || anim.act == Act.play) && Interlocked.CompareExchange(ref injected, 1, 0) == 0)
            {
                Volatile.Write(ref ticksAtStall, Volatile.Read(ref stalled.uiTicks));
                Thread.Sleep(6500);
            }
        };
        stalled.watch = (time, surface, actor) =>
        {
            if (Volatile.Read(ref stalled.renderRecoveries) > 0) Interlocked.Increment(ref afterRecovery);
        };
        stalled.Start();
        bool reachedStall = SpinWait.SpinUntil(() => Volatile.Read(ref injected) == 1, 18000);
        bool messagePump = reachedStall && SpinWait.SpinUntil(() =>
            Volatile.Read(ref stalled.uiTicks) - Volatile.Read(ref ticksAtStall) > 100, 4000);
        bool resumed = reachedStall && SpinWait.SpinUntil(() => Volatile.Read(ref afterRecovery) > 2, 20000);
        stalled.Stop();
        Check("desktop message loop stays alive through an injected idle render hang", reachedStall && messagePump && stalled.failed == null);
        Check("new frames resume from the fallback renderer after idle hang", resumed && stalled.renderRecoveries == 1, afterRecovery);
        File.WriteAllText(path, log.ToString()); return ok;
    }

    /// If a test gets stuck, writes down what every step was doing instead of just timing out.
    static string step = "start";
    static void Watch(string file, int seconds)
    {
        var main = Thread.CurrentThread;
        new Thread(() =>
        {
            Thread.Sleep(seconds * 1000);
#pragma warning disable 618
            string where; try { main.Suspend(); where = new System.Diagnostics.StackTrace(main, false).ToString(); } catch (Exception e) { where = e.Message; } finally { try { main.Resume(); } catch (ThreadStateException) { } }
#pragma warning restore 618
            File.WriteAllText(file, log + "FAIL stuck at " + step + "\n" + where); Environment.Exit(4);
        }) { IsBackground = true }.Start();
    }

    public static bool StudioTest(string dir)
    {
        Directory.CreateDirectory(dir); step = "creating studio"; Watch(Path.Combine(dir, "studio.txt"), 180);
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown }; var model = new Model(); model.set.sounds = false; model.Select("tuxedo");
        var s = new Studio(model); s.Show(); Exception bad = null; app.DispatcherUnhandledException += (o, e) => { bad = e.Exception; e.Handled = true; };
        void Wait(double secs) { var f = new DispatcherFrame(); var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(secs) }; t.Tick += (o, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        step = "first live preview frame";
        var startup = System.Diagnostics.Stopwatch.StartNew();
        while (s.PreviewFrames == 0 && s.PreviewError == null && bad == null && startup.Elapsed.TotalSeconds < 20) Wait(0.1);
        Check("studio presents a live frame within 20 seconds", s.PreviewFrames > 0 && s.PreviewError == null && bad == null, s.PreviewError ?? bad);
        if (s.PreviewFrames == 0 || s.PreviewError != null || bad != null)
        {
            File.WriteAllText(Path.Combine(dir, "studio.txt"), log.ToString());
            s.Close(); return false;
        }
        step = "initial screenshots"; s.Snap(Path.Combine(dir, "studio-style.png")); Shot(Path.Combine(dir, "studio-screen.png")); int steps = 0;
        foreach (var now in s.ClickEverything()) { step = now; Wait(0.06); steps++; if (now == "cursor tab") { Wait(0.4); s.Snap(Path.Combine(dir, "studio-cursor.png")); } if (now == "style Emoji") { Wait(0.4); s.Snap(Path.Combine(dir, "studio-emoji.png")); } if (bad != null || s.PreviewError != null) { bad = bad ?? s.PreviewError; Check(now, false, bad); break; } }
        Check("every button works", bad == null, steps + " presses");
        if (bad != null)
        {
            // Report the original renderer or UI exception rather than continuing
            // an already failed studio until the watchdog obscures that exception.
            File.WriteAllText(Path.Combine(dir, "studio.txt"), log.ToString());
            s.Close(); return false;
        }
        foreach (var l in Lang.All)
        {
            step = "language " + l.id; model.Speak(l.id); var on = new[] { "bear", "fox", "marmalade", "santa", "midnight", "smoke" };
            foreach (var look in new[] { "yarn", "parts" })
            {
                s.Dress(look); for (int i = 0; i < 6; i++) { if (l.id != "en" && i != 5 && (look == "yarn") != (i % 2 == 0)) continue; model.Select(on[i]); s.OpenTab(i); Wait(0.2); s.Snap(Path.Combine(dir, l.id + "-" + look + "-" + i + ".png")); }
                Studio.Snap(s.Languages(), Path.Combine(dir, l.id + "-picker-" + look + ".png"));
            }
            s.Dress("yarn"); model.Select("frog"); s.OpenTab(0); Wait(0.2); s.Snap(Path.Combine(dir, l.id + "-emoji.png"));
            foreach (var id in new[] { "midnight", "bunny" }) using (var i = Still.Image(Style.Builtins.First(x => x.id == id), Act.meow, 0.5f)) i.Save(Path.Combine(dir, l.id + "-says-" + id + ".png"), ImageFormat.Png);
        }
        bad = bad ?? s.PreviewError; Check("switches languages while open", bad == null && model.custom.Count == 0, bad); step = "language menu"; var menu = s.Languages(); Check("the picker lists every language", Studio.Count(menu, "language") == Lang.All.Count + 1, Studio.Count(menu, "language")); s.OpenLanguages(true); Wait(0.3); Check("the picker opens", s.LanguagesOpen); Shot(Path.Combine(dir, "picker-screen.png")); s.OpenLanguages(false); Wait(0.3); Check("the picker closes", !s.LanguagesOpen && bad == null, bad); model.Speak("en");
        step = "own styles"; model.Select("fox"); model.Edit(x => x.fur = "3366FF"); model.Add(Style.Surprise()); Wait(0.6); s.Snap(Path.Combine(dir, "studio-own.png"));
        foreach (bool red in new[] { true, false }) { Model.Red = red; Still.AppIcon(Style.Builtins[1], 256).Save(Path.Combine(dir, red ? "icon-yarn.png" : "icon-parts.png")); }
        step = "every setting"; int pressed = 0; foreach (var look in new[] { "parts", "yarn" }) { s.Dress(look); for (int i = 0; i < 6; i++) { pressed += s.ClickForm(i); Wait(0.05); } } Check("every setting moves", pressed > 100 && bad == null, pressed + " " + bad); Check("the design is remembered", model.set.look == "yarn"); s.Snap(Path.Combine(dir, "studio-after.png")); Check("own styles appear", model.custom.Count == 2 && bad == null, bad);
        step = "closing"; bad = bad ?? s.PreviewError; Check("studio continued presenting frames", s.PreviewFrames > 1, s.PreviewFrames); s.Close(); Wait(0.2); Check("closes", bad == null, bad); File.WriteAllText(Path.Combine(dir, "studio.txt"), log.ToString()); return ok;
    }
}


