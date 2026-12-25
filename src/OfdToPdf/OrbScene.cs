using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace OfdToPdf
{
    internal enum OrbMood { Good, Warn, Bad }

    /// <summary>
    /// The mascot: an orb that eats the files dropped on it, runs along as the progress bar while
    /// they convert, then rolls back up and shows the result. Pure drawing and timing with no
    /// window behind it, so every frame can be rendered (and checked) by calling Advance/Draw.
    /// </summary>
    internal sealed class OrbScene
    {
        public enum Phase { Idle, Eating, Launching, Running, Returning, Result }

        private const float EatTime = 1.5f, FlyTime = 0.5f, LaunchTime = 0.45f, ReturnTime = 0.45f, ResultTime = 2.6f;
        private static readonly float[] Bites = { 0.62f, 0.82f, 1.02f };

        private struct Crumb { public float X, Y, Vx, Vy, Life, Size; }

        private readonly List<Crumb> crumbs = new List<Crumb>();
        private readonly Random random = new Random(7);
        private float t, clock, mouth, gazeX, gazeY, shown, speed;
        private int docs = 1, bitten;
        private bool launchAfterEating, finishing;
        private OrbMood mood;

        // Set by the owner whenever its size changes.
        public PointF Home;
        public float Radius = 40;
        public RectangleF Track;

        public Phase State { get; private set; }
        public float Clock { get { return clock; } }
        /// <summary>0..1; the bar glides towards it.</summary>
        public float Target;
        public bool DragOver;
        /// <summary>Where the orb looks, -1..1 on each axis.</summary>
        public PointF LookAt;
        /// <summary>No movement: jump straight to the end of every animation.</summary>
        public bool Reduced;

        /// <summary>Nothing is moving except idle breathing and blinking.</summary>
        public bool Resting { get { return State == Phase.Idle && !DragOver && mouth < 0.01f && crumbs.Count == 0; } }

        public bool OnTrack { get { return State == Phase.Launching || State == Phase.Running || State == Phase.Returning; } }

        public void Eat(int count)
        {
            if (Reduced || OnTrack) return;
            docs = Math.Max(1, Math.Min(3, count));
            bitten = 0;
            Go(Phase.Eating);
        }

        public void Begin()
        {
            shown = Target = 0;
            finishing = false;
            crumbs.Clear();
            if (Reduced) Go(Phase.Running);
            else if (State == Phase.Eating) launchAfterEating = true; // let it swallow first
            else Go(Phase.Launching);
        }

        public void Finish(OrbMood result, bool complete)
        {
            mood = result;
            finishing = true;
            if (complete) Target = 1;
            // Still swallowing: the run (and its ending) follows by itself.
            if (Reduced || !OnTrack && !launchAfterEating) Go(Phase.Result);
        }

        private void Go(Phase p) { State = p; t = 0; }

        public void Advance(float dt)
        {
            t += dt;
            clock += dt;
            float ease = Reduced ? 1 : 1 - (float)Math.Exp(-dt * 12);
            gazeX += (LookAt.X - gazeX) * ease;
            gazeY += (LookAt.Y - gazeY) * ease;
            float open = DragOver && State != Phase.Running ? 1 : State == Phase.Eating ? ChewMouth() : 0;
            mouth += (open - mouth) * (Reduced ? 1 : 1 - (float)Math.Exp(-dt * 26));

            float before = shown;
            if (State == Phase.Running)
            {
                shown += (Target - shown) * (Reduced ? 1 : 1 - (float)Math.Exp(-dt * (finishing ? 14 : 7)));
                if (Math.Abs(Target - shown) < 0.004f) shown = Target;
            }
            speed += (Math.Min(1, (shown - before) / Math.Max(dt, 0.001f)) - speed) * ease;

            switch (State)
            {
                case Phase.Eating:
                    while (bitten < Bites.Length && t >= Bites[bitten]) { bitten++; Spill(); }
                    if (t >= EatTime) { if (launchAfterEating) { launchAfterEating = false; Go(Phase.Launching); } else Go(Phase.Idle); }
                    break;
                case Phase.Launching: if (t >= LaunchTime) Go(Phase.Running); break;
                case Phase.Running: if (finishing && shown >= Target) Go(Phase.Returning); break;
                case Phase.Returning: if (t >= ReturnTime) Go(Phase.Result); break;
                case Phase.Result: if (t >= ResultTime) Go(Phase.Idle); break;
            }

            for (int i = crumbs.Count - 1; i >= 0; i--)
            {
                var c = crumbs[i];
                c.Life -= dt;
                c.Vy += Radius * 16 * dt;
                c.X += c.Vx * dt;
                c.Y += c.Vy * dt;
                if (c.Life <= 0) crumbs.RemoveAt(i); else crumbs[i] = c;
            }
        }

        private float ChewMouth()
        {
            if (t < 0.12f) return 0;
            if (t < Bites[0]) return 1;
            foreach (float b in Bites) if (t >= b && t < b + 0.09f) return 0.12f;
            return t < Bites[2] ? 0.75f : 0;
        }

        private void Spill()
        {
            for (int i = 0; i < 7; i++)
            {
                float side = i % 2 == 0 ? -1 : 1;
                crumbs.Add(new Crumb
                {
                    X = Home.X + side * Radius * (0.25f + 0.2f * R()), Y = Home.Y + Radius * 0.3f,
                    Vx = side * Radius * (0.8f + 2.2f * R()), Vy = -Radius * (1f + 2f * R()),
                    Life = 0.45f + 0.35f * R(), Size = Radius * (0.05f + 0.06f * R()),
                });
            }
        }

        private float R() { return (float)random.NextDouble(); }

        // ---- drawing -----------------------------------------------------------------------

        public void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (OnTrack) DrawRunning(g); else DrawAtHome(g);
        }

        private void DrawAtHome(Graphics g)
        {
            float breathe = Reduced ? 0 : (float)Math.Sin(clock * 2.1f) * 0.018f;
            float sx = 1 - breathe - mouth * 0.09f, sy = 1 + breathe + mouth * 0.09f;
            if (State == Phase.Eating)
                foreach (float b in Bites)
                {
                    float d = t - b;
                    if (d >= 0 && d < 0.2f) { float s = (float)Math.Sin(d / 0.2f * Math.PI) * 0.1f; sx += s; sy -= s; }
                }
            float pop = State == Phase.Result && !Reduced ? Spring(t) : 1;
            Color tint = State == Phase.Result ? Tint(mood) : Violet;
            DrawBody(g, Home.X, Home.Y, Radius * sx * pop, Radius * sy * pop, tint, 1);

            bool showMark = State == Phase.Result && t < ResultTime - 0.5f;
            if (showMark) DrawMark(g, Home.X, Home.Y, Radius * 0.5f, Reduced ? 1 : Clamp((t - 0.08f) / 0.3f));
            else DrawFace(g, Home.X, Home.Y, Radius * sx, Radius * sy,
                State == Phase.Eating && t > Bites[2] || State == Phase.Result && mood == OrbMood.Good);

            if (State == Phase.Eating && t < Bites[2]) DrawMeal(g);
            foreach (var c in crumbs)
                using (var b = new SolidBrush(Color.FromArgb((int)(230 * Clamp(c.Life * 4)), 205, 196, 250)))
                    g.FillEllipse(b, c.X - c.Size, c.Y - c.Size, c.Size * 2, c.Size * 2);
        }

        /// <summary>The documents on their way in, then shrinking bite by bite.</summary>
        private void DrawMeal(Graphics g)
        {
            float mouthY = Home.Y + Radius * 0.3f, left = 1 - bitten / 3f;
            for (int i = docs - 1; i >= 0; i--)
            {
                float f = EaseInOut(Clamp((t - 0.05f * i) / FlyTime));
                float x = Lerp(Home.X + Radius * (1.9f + 0.35f * i), Home.X, f);
                float y = Lerp(Home.Y - Radius * 0.7f, mouthY, f) - (float)Math.Sin(f * Math.PI) * Radius * 0.45f;
                DrawDocument(g, x + i * Radius * 0.1f * (1 - f), y + Radius * 0.3f * (1 - left), Radius * 0.54f, Lerp(14 + 6 * i, -4 + 5 * i, f), left);
            }
        }

        private void DrawRunning(Graphics g)
        {
            float cy = Track.Y + Track.Height / 2, r = Track.Height / 2;
            float head = r * 1.9f;
            float grow = State == Phase.Launching ? EaseInOut(Clamp(t / LaunchTime))
                : State == Phase.Returning ? 1 - EaseInOut(Clamp(t / ReturnTime)) : 1;
            float start = Track.X + head;
            float x = start + (Track.Width - head * 2) * shown;

            // Track and body unroll from the orb's resting place and roll back into it.
            float left = Lerp(Home.X, Track.X, grow), right = Lerp(Home.X, Track.Right, grow);
            float hx = Lerp(Home.X, x, grow), hy = Lerp(Home.Y, cy, grow);
            float ty = Lerp(Home.Y, cy, grow);
            if (right - left > r * 2)
                using (var p = Theme.Round(new RectangleF(left, ty - r, right - left, r * 2), r))
                using (var b = new SolidBrush(Color.FromArgb((int)(255 * grow), 235, 231, 252)))
                    g.FillPath(b, p);
            if (hx - left > r * 2)
            {
                var body = new RectangleF(left, ty - r, hx - left, r * 2);
                using (var p = Theme.Round(body, r))
                using (var b = new LinearGradientBrush(RectangleF.Inflate(body, 1, 1), Color.FromArgb(150, 128, 255), Violet, 0f))
                    g.FillPath(b, p);
                // Ripples travelling along the body.
                if (!Reduced && State == Phase.Running)
                {
                    var state = g.Save();
                    using (var p = Theme.Round(body, r)) g.SetClip(p, CombineMode.Intersect);
                    float w = r * 7;
                    for (float s = body.X - w + clock * r * 14 % (w * 2); s < body.Right; s += w * 2)
                        using (var b = new LinearGradientBrush(new RectangleF(s - 1, body.Y, w + 2, body.Height), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), 0f))
                        {
                            b.SetBlendTriangularShape(0.5f);
                            g.FillRectangle(b, s, body.Y, w, body.Height);
                        }
                    g.Restore(state);
                }
            }

            float rush = State == Phase.Running && !Reduced ? Clamp(speed * 2.2f) : 0;
            float bob = Reduced ? 0 : (float)Math.Sin(clock * 16) * r * 0.1f;
            float hr = Lerp(Radius, head, grow);
            if (rush > 0.05f)
                for (int i = 0; i < 4; i++)
                {
                    float len = r * (1.5f + i % 2 * 1.4f) * rush, lx = hx - hr * 1.5f - i * r * 1.1f, ly = cy + (i % 2 == 0 ? -1 : 1) * r * (1.55f + 0.25f * i);
                    using (var pen = new Pen(Color.FromArgb((int)(150 * rush), 165, 148, 250), Math.Max(1, r * 0.16f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, lx - len, ly, lx, ly);
                }
            float bx = hr * (1 + 0.22f * rush), by = hr * (1 - 0.1f * rush);
            DrawBody(g, hx, hy + bob, bx, by, Violet, 0.6f);
            gazeXOverride = 0.75f * grow;
            DrawFace(g, hx, hy + bob, bx, by, finishing && Target >= 1);
            gazeXOverride = null;
        }

        private float? gazeXOverride;

        private static readonly Color Violet = Color.FromArgb(91, 61, 245);

        private static Color Tint(OrbMood m)
        {
            return m == OrbMood.Good ? Violet : m == OrbMood.Warn ? Color.FromArgb(226, 122, 10) : Color.FromArgb(208, 52, 60);
        }

        /// <summary>Deep centre fading to a pale rim, lit from below: lavender on top, cyan underneath.</summary>
        private static void DrawBody(Graphics g, float cx, float cy, float rx, float ry, Color core, float glow)
        {
            if (rx < 1 || ry < 1) return;
            var shade = new RectangleF(cx - rx * 1.1f, cy + ry * 0.35f, rx * 2.2f, ry * 1.1f);
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(shade);
                using (var b = new PathGradientBrush(p) { CenterColor = Color.FromArgb((int)(105 * glow), core), SurroundColors = new[] { Color.FromArgb(0, core) }, FocusScales = new PointF(0.45f, 0.1f) })
                    g.FillPath(b, p);
            }

            const int n = 60;
            var pts = new PointF[n];
            var rim = new Color[n];
            bool violet = core.ToArgb() == Violet.ToArgb();
            Color top = Mix(core, Color.White, 0.72f), bottom = violet ? Color.FromArgb(122, 208, 255) : Mix(core, Color.FromArgb(255, 214, 120), 0.75f);
            for (int i = 0; i < n; i++)
            {
                double a = i * 2 * Math.PI / n;
                pts[i] = new PointF(cx + rx * (float)Math.Cos(a), cy + ry * (float)Math.Sin(a));
                rim[i] = Mix(top, bottom, Clamp((float)Math.Sin(a) * 0.9f + 0.35f));
            }
            using (var p = new GraphicsPath())
            {
                p.AddClosedCurve(pts, 0.5f);
                // Solid base so no background shows between the gradient's polygon and the curve.
                using (var b = new LinearGradientBrush(new RectangleF(cx - rx - 1, cy - ry - 1, rx * 2 + 2, ry * 2 + 2), top, bottom, 90f)) g.FillPath(b, p);
            }
            using (var b = new PathGradientBrush(pts))
            {
                b.CenterPoint = new PointF(cx, cy - ry * 0.12f);
                b.CenterColor = core;
                b.SurroundColors = rim;
                b.Blend = new Blend { Positions = new[] { 0f, 0.35f, 0.75f, 1f }, Factors = new[] { 0f, 0.55f, 0.97f, 1f } };
                g.FillPolygon(b, pts);
            }
        }

        private void DrawFace(Graphics g, float cx, float cy, float rx, float ry, bool happy)
        {
            float gx = gazeXOverride ?? gazeX;
            float fx = cx + gx * rx * 0.2f, fy = cy - ry * 0.12f + (gazeXOverride.HasValue ? 0 : gazeY) * ry * 0.13f - mouth * ry * 0.2f;
            float gap = rx * 0.27f, w = rx * 0.15f, h = ry * 0.36f;
            float blink = Reduced ? 1 : Blink();
            using (var white = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, Math.Max(1.2f, rx * 0.085f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                foreach (int s in new[] { -1, 1 })
                {
                    float ex = fx + s * gap;
                    if (happy) g.DrawArc(pen, ex - w, fy - h * 0.3f, w * 2, h * 0.75f, 200, 140);
                    else
                    {
                        float eh = Math.Max(w * 0.4f, h * blink);
                        using (var eye = Theme.Round(new RectangleF(ex - w / 2, fy - eh / 2, w, eh), w / 2)) g.FillPath(white, eye);
                    }
                }
                float my = fy + ry * 0.36f;
                if (mouth < 0.06f)
                {
                    g.DrawArc(pen, fx - rx * 0.11f, my - ry * 0.13f, rx * 0.22f, ry * 0.18f, 20, 140);
                    return;
                }
                float mw = rx * (0.2f + 0.24f * mouth), mh = ry * (0.06f + 0.46f * mouth);
                var m = new RectangleF(fx - mw, my - mh * 0.45f, mw * 2, mh * 2);
                using (var p = new GraphicsPath())
                using (var dark = new SolidBrush(Color.FromArgb(34, 12, 92)))
                using (var tongue = new SolidBrush(Color.FromArgb(178, 112, 232)))
                {
                    p.AddEllipse(m);
                    g.FillPath(dark, p);
                    var state = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.FillEllipse(tongue, fx - mw * 0.75f, m.Bottom - mh * 0.75f, mw * 1.5f, mh * 1.3f);
                    g.Restore(state);
                }
            }
        }

        private float Blink()
        {
            float c = clock % 3.7f;
            return c < 0.16f ? Math.Abs(c - 0.08f) / 0.08f : 1;
        }

        private void DrawMark(Graphics g, float cx, float cy, float s, float amount)
        {
            using (var pen = new Pen(Color.White, s * 0.28f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (mood == OrbMood.Good)
                {
                    var a = new PointF(cx - s * 0.75f, cy + s * 0.02f);
                    var b = new PointF(cx - s * 0.2f, cy + s * 0.55f);
                    var c = new PointF(cx + s * 0.8f, cy - s * 0.5f);
                    if (amount <= 0.02f) return;
                    if (amount < 0.35f) g.DrawLine(pen, a, Lerp(a, b, amount / 0.35f));
                    else g.DrawLines(pen, new[] { a, b, Lerp(b, c, (amount - 0.35f) / 0.65f) });
                    return;
                }
                if (amount <= 0.02f) return;
                g.DrawLine(pen, cx, cy - s * 0.8f, cx, cy - s * 0.8f + s * 0.95f * amount);
                using (var dot = new SolidBrush(Color.White)) g.FillEllipse(dot, cx - s * 0.17f, cy + s * 0.58f, s * 0.34f, s * 0.34f);
            }
        }

        /// <summary>A page with a folded corner; <paramref name="left"/> is how much of it is uneaten.</summary>
        private static void DrawDocument(Graphics g, float cx, float cy, float w, float angle, float left)
        {
            float h = w * 1.28f, fold = w * 0.28f;
            var state = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(angle);
            g.TranslateTransform(-w / 2, -h / 2);
            if (left < 1)
            {
                // Bite marks: the page ends in scallops that move up with every bite.
                float edge = h * left;
                using (var keep = new Region(new RectangleF(-2, -2, w + 4, edge + 2)))
                {
                    for (int i = 0; i < 4; i++)
                        using (var bite = new GraphicsPath()) { bite.AddEllipse(w * (i - 0.1f) / 3.6f, edge - w * 0.15f, w * 0.32f, w * 0.32f); keep.Exclude(bite); }
                    g.IntersectClip(keep);
                }
            }
            var page = new[] { new PointF(0, 0), new PointF(w - fold, 0), new PointF(w, fold), new PointF(w, h), new PointF(0, h) };
            using (var shadow = new SolidBrush(Color.FromArgb(38, 60, 40, 160)))
                g.FillPolygon(shadow, page.Select(p => new PointF(p.X + w * 0.04f, p.Y + w * 0.08f)).ToArray());
            using (var white = new SolidBrush(Color.White)) g.FillPolygon(white, page);
            using (var corner = new SolidBrush(Color.FromArgb(205, 196, 250)))
                g.FillPolygon(corner, new[] { new PointF(w - fold, 0), new PointF(w, fold), new PointF(w - fold, fold) });
            using (var line = new SolidBrush(Color.FromArgb(222, 216, 252)))
                for (int i = 0; i < 3; i++) g.FillRectangle(line, w * 0.16f, h * (0.24f + 0.13f * i), w * (i == 0 ? 0.4f : 0.62f), h * 0.05f);
            using (var font = new Font(Theme.UiFamily, Math.Max(4, w * 0.24f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Violet))
                g.DrawString("OFD", font, ink, w * 0.1f, h * 0.66f);
            g.Restore(state);
        }

        // ---- maths -------------------------------------------------------------------------

        private static float Clamp(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        private static float Lerp(float a, float b, float f) { return a + (b - a) * f; }
        private static PointF Lerp(PointF a, PointF b, float f) { return new PointF(Lerp(a.X, b.X, f), Lerp(a.Y, b.Y, f)); }
        private static float EaseInOut(float f) { return f * f * (3 - 2 * f); }
        private static float Spring(float s) { return 1 + 0.16f * (float)(Math.Exp(-s * 7) * Math.Sin(s * 18)); }

        private static Color Mix(Color a, Color b, float f)
        {
            return Color.FromArgb((int)Lerp(a.R, b.R, f), (int)Lerp(a.G, b.G, f), (int)Lerp(a.B, b.B, f));
        }
    }
}
