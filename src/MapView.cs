using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AoeUnitTool
{
    /// <summary>A placed or planned unit to draw: list index 0..7 = player 1..8.</summary>
    struct DrawUnit
    {
        public int List;
        public float X, Y;
        public DrawUnit(int list, float x, float y) { List = list; X = x; Y = y; }
    }

    /// <summary>
    /// Map of the scenario. Diamond view like in game (or straight top-down), can be rotated / mirrored to match the
    /// in-game minimap. Left-drag = select an area, left-click = select a point, right/middle-drag = pan, wheel = zoom.
    /// </summary>
    class MapView : Control
    {
        public static readonly Color[] PlayerColors =
        {
            Color.FromArgb(40, 90, 255), Color.FromArgb(230, 30, 30), Color.FromArgb(240, 230, 40), Color.FromArgb(150, 95, 45),
            Color.FromArgb(255, 150, 20), Color.FromArgb(40, 200, 60), Color.FromArgb(190, 190, 190), Color.FromArgb(40, 220, 230)
        };

        public ScenarioFile Scn;
        public List<DrawUnit> Units = new List<DrawUnit>();     // existing (minus pending removals) + committed additions
        public List<DrawUnit> Preview = new List<DrawUnit>();   // not yet committed
        public bool Iso = true;
        public int Rot;
        public bool Flip;
        public float Zoom = 1f;
        public PointF Pan = new PointF(0, 0);

        public RectangleF SelBmp { get; set; }                   // selected area in bitmap coordinates
        public bool HasPoint;
        public PointF PointTile { get; set; }                    // selected point in tile coordinates
        public bool HasCenter;
        public PointF CenterTile { get; set; }                   // "densest" marker

        public event EventHandler SelectionChanged;
        public event Action<float, float, bool> HoverTile;

        const float T = 4f;
        Bitmap terr;
        Point downPt;
        MouseButtons dragBtn = MouseButtons.None;
        PointF panStart;
        Rectangle dragRect = Rectangle.Empty;

        public MapView()
        {
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(25, 25, 25);
        }

        int N { get { return Scn == null ? 250 : Math.Max(Scn.W, Scn.H); } }

        void Orient(float x, float y, out float u, out float v)
        {
            if (Flip) { float t = x; x = y; y = t; }
            int n = N;
            for (int i = 0; i < Rot; i++) { float nu = n - y, nv = x; x = nu; y = nv; }
            u = x; v = y;
        }

        void Unorient(float u, float v, out float x, out float y)
        {
            int n = N;
            for (int i = 0; i < Rot; i++) { float px = v, py = n - u; u = px; v = py; }
            if (Flip) { float t = u; u = v; v = t; }
            x = u; y = v;
        }

        public PointF TileToBmp(float x, float y)
        {
            float u, v;
            Orient(x, y, out u, out v);
            if (Iso) return new PointF((u - v + N) * T, (u + v) * T / 2);
            return new PointF(u * T, v * T);
        }

        public bool BmpToTile(PointF b, out float x, out float y)
        {
            float u, v;
            if (Iso)
            {
                float a = b.X / T - N, s = 2 * b.Y / T;
                u = (a + s) / 2; v = (s - a) / 2;
            }
            else { u = b.X / T; v = b.Y / T; }
            Unorient(u, v, out x, out y);
            return Scn != null && x >= 0 && y >= 0 && x < Scn.W && y < Scn.H;
        }

        SizeF BmpSize { get { return Iso ? new SizeF(2 * N * T, N * T) : new SizeF(N * T, N * T); } }
        PointF ToScreen(PointF b) { return new PointF(b.X * Zoom + Pan.X, b.Y * Zoom + Pan.Y); }
        PointF ToBmp(Point s) { return new PointF((s.X - Pan.X) / Zoom, (s.Y - Pan.Y) / Zoom); }

        public bool InSelection(float x, float y) { return SelBmp.Contains(TileToBmp(x, y)); }

        public bool SelectionCenter(out PointF tile)
        {
            float x, y;
            bool ok = BmpToTile(new PointF(SelBmp.X + SelBmp.Width / 2, SelBmp.Y + SelBmp.Height / 2), out x, out y);
            tile = new PointF(x, y);
            return ok;
        }

        /// <summary>Call after loading a scenario or changing the view mode.</summary>
        public void RebuildTerrain(bool fit)
        {
            if (terr != null) { terr.Dispose(); terr = null; }
            SelBmp = RectangleF.Empty;
            if (Scn == null) { Invalidate(); return; }
            var sz = BmpSize;
            int bw = (int)Math.Ceiling(sz.Width), bh = (int)Math.Ceiling(sz.Height);
            var px = new int[bw * bh];
            int bg = BackColor.ToArgb();
            for (int py = 0; py < bh; py++)
                for (int pxx = 0; pxx < bw; pxx++)
                {
                    float x, y;
                    if (!BmpToTile(new PointF(pxx + 0.5f, py + 0.5f), out x, out y)) { px[py * bw + pxx] = bg; continue; }
                    int tx = (int)x, ty = (int)y;
                    int t = Scn.Terrain(tx, ty), e = Scn.Elev(tx, ty);
                    var c = Terrain.Rgb(t);
                    int k = e * 7;
                    px[py * bw + pxx] = (255 << 24) | (Math.Min(255, c[0] + k) << 16) | (Math.Min(255, c[1] + k) << 8) | Math.Min(255, c[2] + k);
                }
            terr = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            var bd = terr.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (int row = 0; row < bh; row++)
                Marshal.Copy(px, row * bw, bd.Scan0 + row * bd.Stride, bw);
            terr.UnlockBits(bd);
            if (fit) FitToView();
            Invalidate();
        }

        public void FitToView()
        {
            var sz = BmpSize;
            if (Width < 10 || Height < 10) return;
            Zoom = Math.Min(Width / sz.Width, Height / sz.Height) * 0.96f;
            Pan = new PointF((Width - sz.Width * Zoom) / 2, (Height - sz.Height * Zoom) / 2);
            Invalidate();
        }

        public void CenterOn(PointF tile)
        {
            var b = TileToBmp(tile.X, tile.Y);
            Pan = new PointF(Width / 2f - b.X * Zoom, Height / 2f - b.Y * Zoom);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (terr == null)
            {
                TextRenderer.DrawText(g, "Bấm \"Mở scenario...\" để bắt đầu", Font, ClientRectangle, Color.Gainsboro,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(terr, new RectangleF(Pan.X, Pan.Y, terr.Width * Zoom, terr.Height * Zoom));
            g.PixelOffsetMode = PixelOffsetMode.Default;

            float ds = Math.Max(2f, Zoom * T * 0.5f);
            var brushes = new SolidBrush[8];
            for (int i = 0; i < 8; i++) brushes[i] = new SolidBrush(PlayerColors[i]);
            var clip = new RectangleF(-ds, -ds, Width + 2 * ds, Height + 2 * ds);
            foreach (var u in Units)
            {
                var p = ToScreen(TileToBmp(u.X, u.Y));
                if (!clip.Contains(p)) continue;
                g.FillRectangle(brushes[u.List & 7], p.X - ds / 2, p.Y - ds / 2, ds, ds);
            }
            using (var white = new Pen(Color.White))
                foreach (var u in Preview)
                {
                    var p = ToScreen(TileToBmp(u.X, u.Y));
                    if (!clip.Contains(p)) continue;
                    g.FillRectangle(brushes[u.List & 7], p.X - ds / 2, p.Y - ds / 2, ds, ds);
                    g.DrawRectangle(white, p.X - ds / 2 - 1, p.Y - ds / 2 - 1, ds + 1, ds + 1);
                }
            foreach (var b in brushes) b.Dispose();

            using (var pen = new Pen(Color.Yellow, 2) { DashStyle = DashStyle.Dash })
            {
                if (!SelBmp.IsEmpty)
                {
                    var a = ToScreen(SelBmp.Location);
                    g.DrawRectangle(pen, a.X, a.Y, SelBmp.Width * Zoom, SelBmp.Height * Zoom);
                }
                if (!dragRect.IsEmpty) g.DrawRectangle(pen, dragRect);
            }
            if (HasPoint) DrawCross(g, PointTile, Color.Red);
            if (HasCenter) DrawCross(g, CenterTile, Color.Magenta);
        }

        void DrawCross(Graphics g, PointF tile, Color c)
        {
            var p = ToScreen(TileToBmp(tile.X, tile.Y));
            using (var pen = new Pen(c, 2))
            {
                g.DrawLine(pen, p.X - 8, p.Y, p.X + 8, p.Y);
                g.DrawLine(pen, p.X, p.Y - 8, p.X, p.Y + 8);
                g.DrawEllipse(pen, p.X - 6, p.Y - 6, 12, 12);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            downPt = e.Location;
            dragBtn = e.Button;
            panStart = Pan;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragBtn == MouseButtons.Right || dragBtn == MouseButtons.Middle)
            {
                Pan = new PointF(panStart.X + e.X - downPt.X, panStart.Y + e.Y - downPt.Y);
                Invalidate();
            }
            else if (dragBtn == MouseButtons.Left)
            {
                dragRect = Rectangle.FromLTRB(Math.Min(downPt.X, e.X), Math.Min(downPt.Y, e.Y), Math.Max(downPt.X, e.X), Math.Max(downPt.Y, e.Y));
                Invalidate();
            }
            if (HoverTile != null && Scn != null)
            {
                float x, y;
                bool inside = BmpToTile(ToBmp(e.Location), out x, out y);
                HoverTile(x, y, inside);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragBtn == MouseButtons.Left && Scn != null)
            {
                if (Math.Abs(e.X - downPt.X) < 4 && Math.Abs(e.Y - downPt.Y) < 4)
                {
                    float x, y;
                    if (BmpToTile(ToBmp(e.Location), out x, out y))
                    {
                        HasPoint = true;
                        PointTile = new PointF(x, y);
                        SelBmp = RectangleF.Empty;
                    }
                }
                else
                {
                    var a = ToBmp(dragRect.Location);
                    SelBmp = new RectangleF(a.X, a.Y, dragRect.Width / Zoom, dragRect.Height / Zoom);
                    HasPoint = false;
                }
                dragRect = Rectangle.Empty;
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                Invalidate();
            }
            dragBtn = MouseButtons.None;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var b = ToBmp(e.Location);
            float f = e.Delta > 0 ? 1.25f : 0.8f;
            Zoom = Math.Max(0.2f, Math.Min(20f, Zoom * f));
            Pan = new PointF(e.X - b.X * Zoom, e.Y - b.Y * Zoom);
            Invalidate();
        }
    }
}
