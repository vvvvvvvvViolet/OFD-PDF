using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OfdToPdf
{
    /// <summary>
    /// The drop target and the progress display in one: feed files to the orb, and while they
    /// convert it runs along as the progress bar. Large when the list is empty, a strip afterwards.
    /// </summary>
    internal sealed class OrbZone : Control
    {
        public readonly ModernButton BtnFiles = new ModernButton { Text = "เลือกไฟล์", IconGlyph = Theme.GlyphAdd };
        public readonly ModernButton BtnFolder = new ModernButton { Text = "เลือกโฟลเดอร์", IconGlyph = Theme.GlyphFolder };
        public event Action<string[]> FilesDropped;
        public Func<bool> CanDrop = () => true;

        private readonly OrbScene scene = new OrbScene();
        private readonly Timer timer = new Timer { Interval = 15 };
        private readonly Stopwatch watch = Stopwatch.StartNew();
        private double lastTick, fileStarted;
        private bool compact, converting, ending;
        private int done, total;
        private string fileName = "";

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(int action, int param, out bool value, int flags);

        public OrbZone()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            AllowDrop = true;
            BackColor = Theme.Window;
            Font = Theme.Body;
            AccessibleName = "พื้นที่วางไฟล์ OFD";
            BtnFiles.Kind = ButtonKind.Accent;
            Controls.Add(BtnFiles);
            Controls.Add(BtnFolder);
            scene.Reduced = !AnimationsEnabled();
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        /// <summary>Off when the user disabled Windows animations, or over Remote Desktop where they stutter.</summary>
        private static bool AnimationsEnabled()
        {
            if (SystemInformation.TerminalServerSession) return false;
            try
            {
                bool on;
                return !SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out on, 0) || on;
            }
            catch (EntryPointNotFoundException) { return true; }
            catch (DllNotFoundException) { return true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>CI snapshots: animate even though build servers have Windows animations turned off.</summary>
        public void ForceMotion() { scene.Reduced = false; }

        // ---- what the window tells the orb ---------------------------------------------------

        public bool Compact
        {
            get { return compact; }
            set { if (compact != value) { compact = value; PerformLayout(); Invalidate(); } }
        }

        /// <summary>Files were added: swallow them.</summary>
        public void Eat(int count)
        {
            if (!converting) scene.Eat(count);
            Invalidate();
        }

        public void Begin(int count)
        {
            converting = true;
            ending = false;
            done = 0;
            total = Math.Max(1, count);
            fileName = "";
            fileStarted = watch.Elapsed.TotalSeconds;
            scene.Begin();
            PerformLayout();
            Invalidate();
        }

        public void StartFile(int finished, string name)
        {
            done = finished;
            fileName = name;
            fileStarted = watch.Elapsed.TotalSeconds;
            Invalidate();
        }

        /// <summary>Completes once the orb has rolled back up, so a summary does not cover the ending.</summary>
        public async Task FinishAsync(int finished, OrbMood mood)
        {
            done = finished;
            ending = true;
            scene.Finish(mood, finished >= total);
            // Capped, so a hidden or minimized window cannot hold up the program.
            for (int i = 0; i < 120 && scene.State != OrbScene.Phase.Result && !IsDisposed; i++) await Task.Delay(25);
            converting = false;
            if (IsDisposed) return;
            PerformLayout();
            Invalidate();
        }

        /// <summary>CI snapshots: wait for a stage of the animation (at most three seconds).</summary>
        public async Task WhenAsync(OrbScene.Phase phase)
        {
            for (int i = 0; i < 120 && scene.State != phase; i++) await Task.Delay(25);
        }

        // ---- animation -----------------------------------------------------------------------

        private void Tick()
        {
            double now = watch.Elapsed.TotalSeconds;
            var form = FindForm();
            bool resting = scene.Resting;
            // Idle breathing and blinking only while the window is in use, and at half the frame rate.
            if (!Visible || form == null || form.WindowState == FormWindowState.Minimized ||
                resting && (form != Form.ActiveForm || scene.Reduced))
            {
                lastTick = now;
                return;
            }
            if (resting && now - lastTick < 0.032) return;
            float dt = (float)Math.Min(0.05, now - lastTick);
            lastTick = now;

            if (converting && !ending)
            {
                // The engine reports whole files only; creep within a file so the bar never looks stuck.
                double creep = done >= total ? 0 : 0.85 * (1 - Math.Exp(-(now - fileStarted) / 1.5));
                scene.Target = Math.Max(scene.Target, (float)((done + (fileName.Length > 0 ? creep : 0)) / total));
            }
            var p = PointToClient(Cursor.Position);
            float reach = Math.Max(120, Width * 0.5f);
            scene.LookAt = new PointF(Limit((p.X - scene.Home.X) / reach), Limit((p.Y - scene.Home.Y) / reach));
            scene.Advance(dt);
            if (resting)
            {
                int r = (int)(scene.Radius * 1.6f);
                Invalidate(new Rectangle((int)scene.Home.X - r, (int)scene.Home.Y - r, r * 2, r * 2));
            }
            else Invalidate();
        }

        private static float Limit(float v) { return v < -1 ? -1 : v > 1 ? 1 : v; }

        // ---- input ---------------------------------------------------------------------------

        private bool OverOrb(Point p)
        {
            float dx = p.X - scene.Home.X, dy = p.Y - scene.Home.Y;
            return !converting && dx * dx + dy * dy <= scene.Radius * scene.Radius;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = OverOrb(e.Location) && CanDrop() ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && OverOrb(e.Location) && CanDrop()) BtnFiles.PerformClick();
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            bool ok = CanDrop() && e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None;
            scene.DragOver = ok;
            Invalidate();
            base.OnDragEnter(e);
        }

        protected override void OnDragLeave(EventArgs e) { scene.DragOver = false; Invalidate(); base.OnDragLeave(e); }

        protected override void OnDragDrop(DragEventArgs e)
        {
            scene.DragOver = false;
            Invalidate();
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && CanDrop() && FilesDropped != null) FilesDropped(files);
            base.OnDragDrop(e);
        }

        // ---- layout and painting ---------------------------------------------------------------

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            float k = Theme.Scale(this);
            var a = BtnFiles.PreferredSize;
            var b = BtnFolder.PreferredSize;
            BtnFiles.Size = a;
            BtnFolder.Size = b;
            BtnFiles.Visible = BtnFolder.Visible = !converting;
            int gap = (int)(8 * k);
            if (compact)
            {
                scene.Radius = 38 * k;
                scene.Home = new PointF(62 * k, Height * 0.46f);
                BtnFiles.Location = new Point((int)(124 * k), (int)(Height * 0.5f));
                BtnFolder.Location = new Point(BtnFiles.Right + gap, BtnFiles.Top);
            }
            else
            {
                scene.Radius = 62 * k;
                scene.Home = new PointF(Width / 2f, Height / 2f - 70 * k);
                int y = Height / 2 + (int)(76 * k);
                BtnFiles.Location = new Point((Width - a.Width - gap - b.Width) / 2, y);
                BtnFolder.Location = new Point(BtnFiles.Right + gap, y);
            }
            scene.Track = new RectangleF(20 * k, Height * 0.4f - 9 * k, Math.Max(1, Width - 40 * k), 18 * k);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.ParentBack(this));
            scene.Draw(g);

            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (converting)
            {
                int y = (int)(Height * 0.4f + 26 * k), side = (int)(22 * k), countW = (int)(110 * k), h = (int)(24 * k);
                // Beside the orb until it is out of the way on the track.
                int left = scene.State == OrbScene.Phase.Running ? side : (int)(124 * k);
                TextRenderer.DrawText(g, fileName.Length == 0 ? "กำลังเตรียม…" : fileName, Theme.BodyStrong,
                    new Rectangle(left, y, Math.Max(0, Width - left - side - countW), h), Theme.Text, flags | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, done + " / " + total + " ไฟล์", Theme.BodyStrong,
                    new Rectangle(Width - side - countW, y, countW, h), Theme.TextSecondary, flags | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                return;
            }
            string prompt = scene.DragOver ? "ปล่อยได้เลย กำลังรออยู่" : compact ? "ป้อนไฟล์ .ofd เพิ่มได้อีก" : "ลากไฟล์ .ofd หรือโฟลเดอร์มาป้อนที่นี่";
            if (compact)
            {
                int x = (int)(124 * k);
                TextRenderer.DrawText(g, prompt, Theme.Subheading, new Rectangle(x, (int)(Height * 0.5f - 34 * k), Math.Max(0, Width - x), (int)(28 * k)),
                    Theme.Text, flags | TextFormatFlags.VerticalCenter);
                return;
            }
            int mid = Height / 2;
            TextRenderer.DrawText(g, prompt, Theme.Subheading, new Rectangle(0, mid + (int)(14 * k), Width, (int)(28 * k)), Theme.Text, flags | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, "หรือคลิกที่ลูกกลมเพื่อเลือกไฟล์ · โฟลเดอร์จะรวมโฟลเดอร์ย่อยด้วย", Theme.Caption,
                new Rectangle(0, mid + (int)(43 * k), Width, (int)(24 * k)), Theme.TextSecondary, flags | TextFormatFlags.HorizontalCenter);
        }
    }
}
