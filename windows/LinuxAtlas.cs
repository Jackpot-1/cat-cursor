using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

// Bake the actual procedural models into portable RGBA sheets. Linux plays
// these through its native desktop compositor, with no Wine or Direct3D.
static class LinuxAtlas
{
    sealed class Clip
    {
        public string key; public Act act; public int frames;
        public float seconds, offset; public bool loop; public Plaything toy = Plaything.yarn;
        public Clip(string k, Act a, int n, float sec, bool l = true, float start = 0, Plaything p = Plaything.yarn)
        { key = k; act = a; frames = n; seconds = sec; loop = l; offset = start; toy = p; }
    }
    static readonly Clip[] Clips = {
        new Clip("idle", Act.idle, 12, 2.4f),
        new Clip("walk", Act.walk, 8, 1/1.6f),
        new Clip("run", Act.run, 8, 1/2.6f),
        new Clip("sit", Act.sit, 12, 2.4f),
        new Clip("sleep", Act.sleep, 12, 2.7f, true, 1.5f),
        new Clip("wake", Act.wake, 8, .9f, false),
        new Clip("stretch", Act.stretch, 10, 1.3f, false),
        new Clip("leftPaw", Act.leftPaw, 10, .72f, false),
        new Clip("rightPaw", Act.rightPaw, 10, .72f, false),
        new Clip("bothPaws", Act.bothPaws, 10, .72f, false),
        new Clip("roll", Act.roll, 10, 2*M.PI/10f),
        new Clip("drag", Act.drag, 8, .8f),
        new Clip("fall", Act.fall, 16, 2.6f, false),
        new Clip("purr", Act.purr, 12, 2f, false),
        new Clip("meow", Act.meow, 10, 1.1f, false),
        new Clip("play_yarn", Act.play, 14, 1.5f, true, 0, Plaything.yarn),
        new Clip("play_mouse", Act.play, 24, 5.6f, true, 0, Plaything.mouse),
        new Clip("play_feather", Act.play, 18, 3.2f, true, 0, Plaything.feather),
        new Clip("play_fish", Act.play, 24, 6.4f, true, 0, Plaything.fish)
    };
    static float Duration(Clip c, Style s)
    {
        bool tap = c.act == Act.leftPaw || c.act == Act.rightPaw || c.act == Act.bothPaws;
        if (s.animal == Animal.godzilla && (tap || c.act == Act.meow)) return 1.18f;
        if (s.animal == Animal.vader && tap) return .72f;
        if (tap) return c.act == Act.bothPaws ? .5f : .42f;
        return c.seconds;
    }
    public static void Export(string dest)
    {
        Directory.CreateDirectory(dest);
        const int w = 120, h = 110, columns = 8;
        int count = Clips.Sum(c => c.frames), rows = (count + columns - 1) / columns;
        var styles = new List<object>();
        foreach (var style in Style.Builtins)
        {
            var animations = new Dictionary<string, object>();
            using (var sheet = new Bitmap(w * columns, h * rows, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(sheet))
            using (var surface = new Surface(w, h))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.Clear(Color.Transparent);
                int index = 0;
                foreach (var c in Clips)
                {
                    float duration = Duration(c, style);
                    animations[c.key] = new { start = index, count = c.frames, duration, loop = c.loop };
                    var a = new Animator { animal = style.animal, heading = -2.35f, toys = c.toy, rollSpeed = 10 };
                    a.gait = c.act == Act.run ? 2.6f : 1.6f; a.play(c.act, true); a.seek(c.offset);
                    // Pose sampling includes the same spring animation and effects
                    // that are used by the desktop renderer.
                    float frameTime = duration / (c.loop ? c.frames : Math.Max(1, c.frames - 1));
                    for (int i = 0; i < c.frames; i++)
                    {
                        if (i > 0)
                        {
                            int steps = Math.Max(1, (int)Math.Ceiling(frameTime * 60));
                            for (int step = 0; step < steps; step++) a.step(frameTime / steps);
                        }
                        Still.Live(surface, a, style, .5f);
                        surface.PrepareForPresentation();
                        g.DrawImageUnscaled(surface.bmp, index % columns * w, index / columns * h);
                        index++;
                    }
                }
                sheet.Save(Path.Combine(dest, style.id + ".png"), ImageFormat.Png);
            }
            styles.Add(new { id = style.id, name = style.name, animal = style.animal.ToString(), file = style.id + ".png", animations });
            Console.WriteLine("Linux atlas exported: " + style.id);
        }
        var manifest = new { version = 1, frame_width = w, frame_height = h, columns, rows, origin_x = 60, origin_y = 81, styles };
        File.WriteAllText(Path.Combine(dest, "manifest.json"), new JavaScriptSerializer().Serialize(manifest));
    }
}
