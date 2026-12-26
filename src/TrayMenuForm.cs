using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WxxyClient
{
    /// <summary>
    /// 托盘右键菜单：无边框 Acrylic 磨砂玻璃弹窗，文字用 DrawThemeTextEx 绘制衬线字体（与主窗口标题一致）。
    /// 按需创建，关闭即销毁。
    /// </summary>
    internal sealed class TrayMenuForm : Form
    {
        private sealed class Entry
        {
            public string Text;
            public bool IsStatus;
            public bool IsSeparator;
            public bool Bold;
            public bool Check;
            public bool Danger;
            public Color Dot;
            public Action Action;
            public Rectangle Bounds;
            public bool Clickable { get { return !IsStatus && !IsSeparator; } }
        }

        private readonly TrayApp _app;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly float _scale;
        private int _hover = -1;
        private int _keySel = -1;
        private bool _glassApplied;
        private bool _closing;
        private IntPtr _theme = IntPtr.Zero;
        private Font _font;
        private Font _fontBold;
        private Font _fontStatus;
        private byte[] _baseTint;
        private int _baseTintW;
        private int _baseTintH;

        public TrayMenuForm(TrayApp app)
        {
            _app = app;
            _scale = DetectScale();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            KeyPreview = true;
            Text = "校园网助手菜单";

            _font = UiFonts.Get(10.5f, FontStyle.Regular);
            _fontBold = UiFonts.Get(10.5f, FontStyle.Bold);
            _fontStatus = UiFonts.Get(10f, FontStyle.Regular);

            BuildEntries();
            Size = MeasureMenu();
            PlaceNearCursor();
        }

        private static float DetectScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    if (g.DpiX > 0) return g.DpiX / 96f;
                }
            }
            catch { }
            return 1f;
        }

        private int S(float logical)
        {
            return (int)Math.Round(logical * _scale);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        private void BuildEntries()
        {
            MonitorStatus st = _app.Status;
            bool paused = _app.Paused;
            string state = st == null || st.State == null ? "" : st.State;
            string detail = st == null || st.Detail == null ? "" : st.Detail;
            string label = paused ? "已暂停自动登录" : TrayApp.StateText(state);
            if (!paused && detail.Length > 0) label = label + "：" + detail;

            Color dot;
            if (paused) dot = Palette.Gray;
            else if (state == "Online") dot = Palette.Green;
            else if (state == "NeedLogin" || state == "LoggingIn") dot = Palette.Amber;
            else if (state == "Error") dot = Palette.Red;
            else dot = Palette.Gray;

            _entries.Add(new Entry { Text = label, IsStatus = true, Dot = dot });
            _entries.Add(new Entry { IsSeparator = true });
            _entries.Add(new Entry { Text = "打开设置", Bold = true, Action = delegate { _app.ShowSettings(); } });
            _entries.Add(new Entry { Text = "立即登录", Action = delegate { _app.RequestLogin(); } });
            _entries.Add(new Entry { Text = "一键测速", Action = delegate { _app.ShowSpeedTest(); } });
            _entries.Add(new Entry { Text = paused ? "恢复自动登录" : "暂停自动登录", Action = delegate { _app.SetPaused(!_app.Paused); } });
            _entries.Add(new Entry { IsSeparator = true });
            _entries.Add(new Entry { Text = "开机自启（登录时）", Check = _app.AutoStartEnabled, Action = delegate { _app.SetAutoStart(!_app.AutoStartEnabled, null); } });
            _entries.Add(new Entry { Text = "打开日志", Action = delegate { _app.OpenLog(); } });
            _entries.Add(new Entry { Text = "关于", Action = delegate { _app.ShowAbout(); } });
            _entries.Add(new Entry { IsSeparator = true });
            _entries.Add(new Entry { Text = "退出", Danger = true, Action = delegate { _app.ExitApp(); } });
        }

        private Size MeasureMenu()
        {
            int width = S(236);
            int y = S(6);
            foreach (Entry e in _entries)
            {
                int h = e.IsSeparator ? S(9) : (e.IsStatus ? S(32) : S(32));
                e.Bounds = new Rectangle(0, y, width, h);
                y += h;
            }
            y += S(6);
            foreach (Entry e in _entries) e.Bounds = new Rectangle(0, e.Bounds.Y, width, e.Bounds.Height);
            return new Size(width, y);
        }

        private void PlaceNearCursor()
        {
            Point p = Cursor.Position;
            Rectangle wa = Screen.FromPoint(p).WorkingArea;
            int x = p.X;
            int y = p.Y - Height; // 托盘在底部：优先向上展开
            if (x + Width > wa.Right) x = p.X - Width;
            if (x + Width > wa.Right) x = wa.Right - Width;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = p.Y;
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            if (y < wa.Top) y = wa.Top;
            Location = new Point(x, y);
        }

        // ---------------- glass ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private void ApplyGlassBackdrop()
        {
            if (!IsHandleCreated) return;
            try
            {
                int build = Environment.OSVersion.Version.Build;
                if (build >= 22621)
                {
                    int dark = 0;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    int corner = 2;
                    DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
                    int backdrop = 3; // DWMSBT_TRANSIENTWINDOW acrylic
                    DwmSetWindowAttribute(Handle, 38, ref backdrop, sizeof(int));
                }
                MARGINS m = new MARGINS();
                m.cxLeftWidth = -1; m.cxRightWidth = -1; m.cyTopHeight = -1; m.cyBottomHeight = -1;
                DwmExtendFrameIntoClientArea(Handle, ref m);
                _glassApplied = true;
            }
            catch { _glassApplied = false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyGlassBackdrop();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyGlassBackdrop();
            Invalidate();
            try { SetForegroundWindow(Handle); } catch { }
            Activate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 玻璃窗口不要先擦成黑色，否则悬停重绘时会闪一下未合成的底。
            if (_glassApplied) return;
            e.Graphics.Clear(Color.FromArgb(246, 246, 248));
        }

        private const int WM_ERASEBKGND = 0x0014;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND && _glassApplied)
            {
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        // ---------------- painting ----------------

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>把带 alpha 的 32bpp 预乘位图合成到玻璃窗口上（保留透明）。</summary>
        /// <summary>把 32bpp 预乘位图像素复制到 DIB，再用 AlphaBlend 合成到玻璃窗口，保留每像素 alpha。</summary>
        private static void BlendOverlay(Graphics target, Bitmap overlay, int x, int y)
        {
            int w = overlay.Width;
            int h = overlay.Height;
            if (w <= 0 || h <= 0) return;
            IntPtr hdcDst = IntPtr.Zero;
            IntPtr hdcSrc = IntPtr.Zero;
            IntPtr dib = IntPtr.Zero;
            IntPtr oldBmp = IntPtr.Zero;
            try
            {
                hdcDst = target.GetHdc();
                hdcSrc = CreateCompatibleDC(hdcDst);
                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bi.biWidth = w;
                bi.biHeight = -h;
                bi.biPlanes = 1;
                bi.biBitCount = 32;
                IntPtr bits;
                dib = CreateDIBSection(hdcSrc, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || hdcSrc == IntPtr.Zero || bits == IntPtr.Zero) return;
                oldBmp = SelectObject(hdcSrc, dib);

                BitmapData data = overlay.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    for (int yy = 0; yy < h; yy++)
                    {
                        IntPtr srcRow = new IntPtr(data.Scan0.ToInt64() + (long)yy * data.Stride);
                        IntPtr dstRow = new IntPtr(bits.ToInt64() + (long)yy * w * 4);
                        byte[] row = new byte[w * 4];
                        Marshal.Copy(srcRow, row, 0, row.Length);
                        Marshal.Copy(row, 0, dstRow, row.Length);
                    }
                }
                finally
                {
                    overlay.UnlockBits(data);
                }

                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.SourceConstantAlpha = 255;
                bf.AlphaFormat = 1;
                AlphaBlend(hdcDst, x, y, w, h, hdcSrc, 0, 0, w, h, bf);
            }
            finally
            {
                if (hdcSrc != IntPtr.Zero && oldBmp != IntPtr.Zero) SelectObject(hdcSrc, oldBmp);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (hdcSrc != IntPtr.Zero) DeleteDC(hdcSrc);
                if (hdcDst != IntPtr.Zero) target.ReleaseHdc(hdcDst);
            }
        }

        private void DrawPill(Graphics g, Rectangle row, Color tint)
        {
            int insetX = S(5);
            Rectangle r = new Rectangle(insetX, row.Y + S(1), row.Width - insetX * 2, row.Height - S(2));
            if (r.Width <= 0 || r.Height <= 0) return;
            using (Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    bg.Clear(Color.Transparent);
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = RoundedRect(new RectangleF(0.5f, 0.5f, r.Width - 1f, r.Height - 1f), S(7)))
                    using (SolidBrush b = new SolidBrush(tint))
                    {
                        bg.FillPath(b, path);
                    }
                }
                BlendOverlay(g, bmp, r.X, r.Y);
            }
        }

        private void DrawDot(Graphics g, Rectangle row, Color color)
        {
            // 用 DrawThemeTextEx 绘制圆点，保证在玻璃上清晰且颜色正确。
            Rectangle d = new Rectangle(S(12), row.Y, S(20), row.Height);
            DrawGlassText(g, "●", _fontStatus, color, d,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void DrawSeparator(Graphics g, Rectangle row)
        {
            int y = row.Y + row.Height / 2;
            int x1 = S(14);
            int x2 = row.Width - S(14);
            int h = Math.Max(1, (int)Math.Round(_scale));
            using (Bitmap bmp = new Bitmap(Math.Max(1, x2 - x1), h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    bg.Clear(Color.FromArgb(46, 0, 0, 0));
                }
                BlendOverlay(g, bmp, x1, y);
            }
        }

        private void PaintSurface(Graphics g, int active)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry en = _entries[i];
                if (en.IsSeparator)
                {
                    DrawSeparator(g, en.Bounds);
                    continue;
                }
                if (en.IsStatus)
                {
                    DrawDot(g, en.Bounds, en.Dot);
                    Rectangle tr = new Rectangle(S(34), en.Bounds.Y, en.Bounds.Width - S(34) - S(14), en.Bounds.Height);
                    DrawGlassText(g, en.Text, _fontStatus, Palette.Muted, tr,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    continue;
                }
                if (i == active)
                {
                    DrawPill(g, en.Bounds, en.Danger ? Color.FromArgb(46, 255, 59, 48) : Color.FromArgb(34, 40, 80, 140));
                }
                Color fore = en.Danger && i == active ? Palette.RedText : Palette.Ink;
                Rectangle textRect = new Rectangle(S(18), en.Bounds.Y, en.Bounds.Width - S(18) - S(36), en.Bounds.Height);
                DrawGlassText(g, en.Text, en.Bold ? _fontBold : _font, fore, textRect,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (en.Check)
                {
                    Rectangle ck = new Rectangle(en.Bounds.Width - S(36), en.Bounds.Y, S(22), en.Bounds.Height);
                    DrawGlassText(g, "✓", _fontBold, Palette.Accent, ck,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
            }
        }

        /// <summary>
        /// 明亮的渐变磨砂玻璃：在 DWM Acrylic 之上叠加一层半透明的对角渐变
        /// （左上亮白 -> 右下偏冷的珍珠白），并加一条 1px 的白色内高光。
        /// 渐变、分隔线、悬停高亮都画在 32bpp 预乘位图上，再用 AlphaBlend 合成，保留玻璃透明。
        /// </summary>
        private static void FillDiagonalGradient(Bitmap bmp, int w, int h)
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int stride = data.Stride;
                byte[] row = new byte[stride];
                float denom = Math.Max(1, (w - 1) + (h - 1));
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        float t = (x + y) / denom;
                        if (t < 0f) t = 0f;
                        if (t > 1f) t = 1f;
                        // 左上亮白 (alpha 205) -> 右下偏冷珍珠白 (alpha 112)
                        int a = (int)Math.Round(205 + (112 - 205) * t);
                        int r = (int)Math.Round(255 + (236 - 255) * t);
                        int gg = (int)Math.Round(255 + (242 - 255) * t);
                        int b = 255;
                        int o = x * 4;
                        row[o] = (byte)((b * a + 127) / 255);
                        row[o + 1] = (byte)((gg * a + 127) / 255);
                        row[o + 2] = (byte)((r * a + 127) / 255);
                        row[o + 3] = (byte)a;
                    }
                    Marshal.Copy(row, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * stride), stride);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private void DrawHoverPill(Graphics g, int active)
        {
            if (active < 0 || active >= _entries.Count || !_entries[active].Clickable) return;
            Entry en = _entries[active];
            int insetX = S(5);
            RectangleF r = new RectangleF(insetX, en.Bounds.Y + S(1), en.Bounds.Width - insetX * 2, en.Bounds.Height - S(2));
            if (r.Width <= 0 || r.Height <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color tint = en.Danger ? Color.FromArgb(52, 255, 69, 58) : Color.FromArgb(40, 0, 96, 200);
            using (GraphicsPath path = RoundedRect(r, S(7)))
            using (SolidBrush b = new SolidBrush(tint))
            {
                g.FillPath(b, path);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        private Bitmap BuildGlassTint(int w, int h, int active)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            FillDiagonalGradient(bmp, w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {

                DrawHoverPill(g, active);

                // 分隔线
                int lineH = Math.Max(1, (int)Math.Round(_scale));
                foreach (Entry en in _entries)
                {
                    if (!en.IsSeparator) continue;
                    int y = en.Bounds.Y + en.Bounds.Height / 2;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(38, 40, 50, 70)))
                    {
                        g.FillRectangle(b, S(14), y, Math.Max(1, w - S(28)), lineH);
                    }
                }

                // 1px 白色内高光：顶部与左右边缘
                int px = Math.Max(1, (int)Math.Round(_scale));
                using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), px))
                {
                    g.DrawLine(pen, 0, px / 2f, w, px / 2f);
                }
                using (Pen pen = new Pen(Color.FromArgb(80, 255, 255, 255), px))
                {
                    g.DrawLine(pen, px / 2f, 0, px / 2f, h);
                    g.DrawLine(pen, w - px / 2f - 0.5f, 0, w - px / 2f - 0.5f, h);
                }
            }
            return bmp;
        }

        private byte[] EnsureBaseTint(int w, int h)
        {
            if (_baseTint != null && _baseTintW == w && _baseTintH == h) return _baseTint;
            using (Bitmap bmp = BuildGlassTint(w, h, -1))
            {
                BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    byte[] bytes = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                    {
                        IntPtr src = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                        Marshal.Copy(src, bytes, y * w * 4, w * 4);
                    }
                    _baseTint = bytes;
                    _baseTintW = w;
                    _baseTintH = h;
                    return _baseTint;
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }
        }

        private void PaintGlassFrame(Graphics target, int active)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            IntPtr hdcDst = IntPtr.Zero;
            IntPtr hdcMem = IntPtr.Zero;
            IntPtr dib = IntPtr.Zero;
            IntPtr oldBmp = IntPtr.Zero;
            Bitmap frame = null;
            try
            {
                hdcDst = target.GetHdc();
                hdcMem = CreateCompatibleDC(hdcDst);
                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bi.biWidth = w;
                bi.biHeight = -h;
                bi.biPlanes = 1;
                bi.biBitCount = 32;
                IntPtr bits;
                dib = CreateDIBSection(hdcMem, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || hdcMem == IntPtr.Zero || bits == IntPtr.Zero) return;
                oldBmp = SelectObject(hdcMem, dib);

                byte[] baseTint = EnsureBaseTint(w, h);
                Marshal.Copy(baseTint, 0, bits, baseTint.Length);

                if (active >= 0)
                {
                    frame = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
                    using (Graphics fg = Graphics.FromImage(frame))
                    {
                        DrawHoverPill(fg, active);
                    }
                    frame.Dispose();
                    frame = null;
                }

                DrawGlassContents(hdcMem, active);

                BitBlt(hdcDst, 0, 0, w, h, hdcMem, 0, 0, 0x00CC0020); // SRCCOPY：整帧一次提交，保留每像素 alpha
            }
            finally
            {
                if (frame != null) frame.Dispose();
                if (hdcMem != IntPtr.Zero && oldBmp != IntPtr.Zero) SelectObject(hdcMem, oldBmp);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (hdcMem != IntPtr.Zero) DeleteDC(hdcMem);
                if (hdcDst != IntPtr.Zero) target.ReleaseHdc(hdcDst);
            }
        }

        private void DrawGlassContents(IntPtr hdc, int active)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry en = _entries[i];
                if (en.IsSeparator) continue;
                if (en.IsStatus)
                {
                    Rectangle d = new Rectangle(S(12), en.Bounds.Y, S(20), en.Bounds.Height);
                    DrawGlassTextHdc(hdc, "●", _fontStatus, en.Dot, d,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    Rectangle tr = new Rectangle(S(34), en.Bounds.Y, en.Bounds.Width - S(34) - S(14), en.Bounds.Height);
                    DrawGlassTextHdc(hdc, en.Text, _fontStatus, Palette.Muted, tr,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    continue;
                }
                Color fore = en.Danger && i == active ? Palette.RedText : Palette.Ink;
                Rectangle textRect = new Rectangle(S(18), en.Bounds.Y, en.Bounds.Width - S(18) - S(36), en.Bounds.Height);
                DrawGlassTextHdc(hdc, en.Text, en.Bold ? _fontBold : _font, fore, textRect,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (en.Check)
                {
                    Rectangle ck = new Rectangle(en.Bounds.Width - S(36), en.Bounds.Y, S(22), en.Bounds.Height);
                    DrawGlassTextHdc(hdc, "✓", _fontBold, Palette.Accent, ck,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int active = _hover >= 0 ? _hover : _keySel;
            if (_glassApplied && ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                PaintGlassFrame(g, active);
                return;
            }
            PaintSurface(g, active);
        }

        // ---------------- input ----------------

        private int HitTest(Point p)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Clickable && _entries[i].Bounds.Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h != _hover)
            {
                _hover = h;
                if (h >= 0) _keySel = -1;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int i = HitTest(e.Location);
            if (i >= 0) InvokeEntry(i);
        }

        private void InvokeEntry(int i)
        {
            if (i < 0 || i >= _entries.Count || !_entries[i].Clickable) return;
            Action a = _entries[i].Action;
            CloseMenu();
            if (a != null)
            {
                try { a(); } catch { }
            }
        }

        private void MoveSelection(int dir)
        {
            int n = _entries.Count;
            int cur = _keySel;
            for (int k = 0; k < n; k++)
            {
                cur = cur < 0 ? (dir > 0 ? 0 : n - 1) : (cur + dir + n) % n;
                if (_entries[cur].Clickable) { _keySel = cur; break; }
            }
            _hover = -1;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { CloseMenu(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { MoveSelection(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { MoveSelection(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (_keySel >= 0) InvokeEntry(_keySel);
                e.Handled = true;
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            CloseMenu();
        }

        public void CloseMenu()
        {
            if (_closing) return;
            _closing = true;
            try { Close(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_theme != IntPtr.Zero)
                {
                    try { CloseThemeData(_theme); } catch { }
                    _theme = IntPtr.Zero;
                }
                // 字体由 UiFonts 缓存统一管理，这里不释放。
                _font = null; _fontBold = null; _fontStatus = null;
                _baseTint = null;
                _baseTintW = 0;
                _baseTintH = 0;
            }
            base.Dispose(disposing);
        }

        // ---------------- DrawThemeTextEx ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT32 { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DTTOPTS
        {
            public int dwSize;
            public int dwFlags;
            public int crText;
            public int crBorder;
            public int crShadow;
            public int iTextShadowType;
            public int ptShadowOffsetX;
            public int ptShadowOffsetY;
            public int iBorderSize;
            public int iFontPropId;
            public int iColorPropId;
            public int iStateId;
            public int fApplyOverlay;
            public int iGlowSize;
            public IntPtr pfnDrawTextCallback;
            public IntPtr lParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
        [DllImport("msimg32.dll")] private static extern bool AlphaBlend(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, BLENDFUNCTION blend);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern IntPtr OpenThemeData(IntPtr hwnd, string pszClassList);
        [DllImport("uxtheme.dll")] private static extern int CloseThemeData(IntPtr hTheme);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int DrawThemeTextEx(IntPtr hTheme, IntPtr hdc, int iPartId, int iStateId, string pszText, int iCharCount, uint dwFlags, ref RECT32 pRect, ref DTTOPTS pOptions);

        private const int DTT_TEXTCOLOR = 0x00000001;
        private const int DTT_COMPOSITED = 0x00002000;

        private void DrawGlassTextHdc(IntPtr hdc, string text, Font font, Color color, Rectangle rect, TextFormatFlags flags)
        {
            if (hdc == IntPtr.Zero || string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0 || font == null) return;
            IntPtr hFont = IntPtr.Zero;
            IntPtr oldFont = IntPtr.Zero;
            try
            {
                if (_theme == IntPtr.Zero && IsHandleCreated) _theme = OpenThemeData(Handle, "WINDOW");
                if (_theme == IntPtr.Zero) return;
                hFont = font.ToHfont();
                oldFont = SelectObject(hdc, hFont);
                RECT32 rc = new RECT32();
                rc.Left = rect.X;
                rc.Top = rect.Y;
                rc.Right = rect.Right;
                rc.Bottom = rect.Bottom;
                DTTOPTS opt = new DTTOPTS();
                opt.dwSize = Marshal.SizeOf(typeof(DTTOPTS));
                opt.dwFlags = DTT_TEXTCOLOR | DTT_COMPOSITED;
                opt.crText = color.R | (color.G << 8) | (color.B << 16);
                DrawThemeTextEx(_theme, hdc, 0, 0, text, text.Length, (uint)flags, ref rc, ref opt);
            }
            catch { }
            finally
            {
                if (oldFont != IntPtr.Zero) SelectObject(hdc, oldFont);
                if (hFont != IntPtr.Zero) DeleteObject(hFont);
            }
        }

        private void DrawGlassText(Graphics target, string text, Font font, Color color, Rectangle rect, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0 || font == null) return;
            IntPtr hdcTarget = IntPtr.Zero;
            IntPtr hdcMem = IntPtr.Zero;
            IntPtr dib = IntPtr.Zero;
            IntPtr oldBmp = IntPtr.Zero;
            IntPtr hFont = IntPtr.Zero;
            IntPtr oldFont = IntPtr.Zero;
            try
            {
                if (_theme == IntPtr.Zero && IsHandleCreated) _theme = OpenThemeData(Handle, "WINDOW");
                if (_theme == IntPtr.Zero) return;

                hdcTarget = target.GetHdc();
                hdcMem = CreateCompatibleDC(hdcTarget);
                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bi.biWidth = rect.Width;
                bi.biHeight = -rect.Height;
                bi.biPlanes = 1;
                bi.biBitCount = 32;
                IntPtr bits;
                dib = CreateDIBSection(hdcMem, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || hdcMem == IntPtr.Zero) return;
                oldBmp = SelectObject(hdcMem, dib);
                hFont = font.ToHfont();
                oldFont = SelectObject(hdcMem, hFont);
                RECT32 rc = new RECT32();
                rc.Right = rect.Width;
                rc.Bottom = rect.Height;
                DTTOPTS opt = new DTTOPTS();
                opt.dwSize = Marshal.SizeOf(typeof(DTTOPTS));
                opt.dwFlags = DTT_TEXTCOLOR | DTT_COMPOSITED;
                opt.crText = color.R | (color.G << 8) | (color.B << 16);
                DrawThemeTextEx(_theme, hdcMem, 0, 0, text, text.Length, (uint)flags, ref rc, ref opt);
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.SourceConstantAlpha = 255;
                bf.AlphaFormat = 1;
                AlphaBlend(hdcTarget, rect.X, rect.Y, rect.Width, rect.Height, hdcMem, 0, 0, rect.Width, rect.Height, bf);
            }
            catch { }
            finally
            {
                if (hdcMem != IntPtr.Zero && oldFont != IntPtr.Zero) SelectObject(hdcMem, oldFont);
                if (hFont != IntPtr.Zero) DeleteObject(hFont);
                if (hdcMem != IntPtr.Zero && oldBmp != IntPtr.Zero) SelectObject(hdcMem, oldBmp);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (hdcMem != IntPtr.Zero) DeleteDC(hdcMem);
                if (hdcTarget != IntPtr.Zero) target.ReleaseHdc(hdcTarget);
            }
        }
    }
}
