using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WxxyClient
{
    internal static class Palette
    {
        public static readonly Color Black = Color.FromArgb(0, 0, 0);
        public static readonly Color White = Color.FromArgb(255, 255, 255);
        public static readonly Color Pink = Color.FromArgb(255, 51, 102);
        public static readonly Color Mint = Color.FromArgb(0, 212, 170);
        public static readonly Color Yellow = Color.FromArgb(255, 204, 0);
        public static readonly Color Ochre = Color.FromArgb(180, 87, 0);

        // Apple 官网风格配色
        public static readonly Color Canvas = Color.FromArgb(0xF5, 0xF5, 0xF7);
        public static readonly Color Card = Color.FromArgb(255, 255, 255);
        public static readonly Color Inset = Color.FromArgb(0xFA, 0xFA, 0xFC);
        public static readonly Color Line = Color.FromArgb(0xE8, 0xE8, 0xED);
        public static readonly Color Hairline = Color.FromArgb(0xF0, 0xF0, 0xF5);
        public static readonly Color LineStrong = Color.FromArgb(0xD2, 0xD2, 0xD7);
        public static readonly Color Ink = Color.FromArgb(0x1D, 0x1D, 0x1F);
        public static readonly Color Muted = Color.FromArgb(0x6E, 0x6E, 0x73);
        public static readonly Color Caption = Color.FromArgb(0x86, 0x86, 0x8B);
        public static readonly Color Accent = Color.FromArgb(0x00, 0x71, 0xE3);
        public static readonly Color AccentHover = Color.FromArgb(0x00, 0x77, 0xED);
        public static readonly Color AccentPressed = Color.FromArgb(0x00, 0x62, 0xC4);
        public static readonly Color AccentTint = Color.FromArgb(0xE8, 0xF1, 0xFC);
        public static readonly Color AccentTintHover = Color.FromArgb(0xDC, 0xEA, 0xFB);
        public static readonly Color Fill = Color.FromArgb(0xE8, 0xE8, 0xED);
        public static readonly Color FillHover = Color.FromArgb(0xDE, 0xDE, 0xE3);
        public static readonly Color FillPressed = Color.FromArgb(0xD2, 0xD2, 0xD7);
        public static readonly Color Green = Color.FromArgb(0x34, 0xC7, 0x59);
        public static readonly Color GreenText = Color.FromArgb(0x1E, 0x8E, 0x3E);
        public static readonly Color GreenTint = Color.FromArgb(0xE8, 0xF8, 0xEE);
        public static readonly Color Amber = Color.FromArgb(0xFF, 0x95, 0x00);
        public static readonly Color AmberText = Color.FromArgb(0xB2, 0x5E, 0x00);
        public static readonly Color AmberTint = Color.FromArgb(0xFF, 0xF3, 0xE0);
        public static readonly Color Red = Color.FromArgb(0xFF, 0x3B, 0x30);
        public static readonly Color RedText = Color.FromArgb(0xD7, 0x00, 0x15);
        public static readonly Color RedTint = Color.FromArgb(0xFF, 0xEC, 0xEB);
        public static readonly Color Gray = Color.FromArgb(0x86, 0x86, 0x8B);
        public static readonly Color GrayTint = Color.FromArgb(0xE8, 0xE8, 0xED);
        public static readonly Color SwitchOff = Color.FromArgb(0xD2, 0xD2, 0xD7);
    }

    /// <summary>
    /// 衬线字体：fonts\Newsreader-Regular.ttf / Newsreader-Bold.ttf（Newsreader 衬线，附带 Noto Serif SC 的中文衬线字形，
    /// 因为 Newsreader 本身没有中文）。
    /// GDI+ 通过 PrivateFontCollection 使用；GDI（DrawThemeTextEx 玻璃标题、原生 TextBox）通过 AddFontResourceEx(FR_PRIVATE) 使用。
    /// 字体文件缺失时回退到 Microsoft YaHei UI。
    /// </summary>
    internal static class UiFonts
    {
        private const uint FR_PRIVATE = 0x10;
        private static readonly object _lock = new object();
        private static bool _loaded;
        private static PrivateFontCollection _private;
        private static FontFamily _serif;
        private static FontFamily _serifBold;
        private static readonly System.Collections.Generic.List<string> _gdiFiles = new System.Collections.Generic.List<string>();

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int AddFontResourceEx(string lpszFilename, uint fl, IntPtr pdv);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RemoveFontResourceEx(string lpFileName, uint fl, IntPtr pdv);

        private static bool Has(string name)
        {
            try
            {
                using (FontFamily f = new FontFamily(name)) { return true; }
            }
            catch { return false; }
        }

        private static string FindFontsDir()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "fonts"),
                Path.Combine(baseDir, "..\\fonts")
            };
            foreach (string c in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(c, "Newsreader-Regular.ttf"))) return Path.GetFullPath(c);
                }
                catch { }
            }
            return null;
        }

        private static FontFamily FindFamily(PrivateFontCollection pfc, string name, FontStyle style)
        {
            foreach (FontFamily f in pfc.Families)
            {
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase) && f.IsStyleAvailable(style)) return f;
            }
            return null;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                _loaded = true;
                try
                {
                    string dir = FindFontsDir();
                    if (dir == null) return;
                    string regular = Path.Combine(dir, "Newsreader-Regular.ttf");
                    string bold = Path.Combine(dir, "Newsreader-Bold.ttf");
                    PrivateFontCollection pfc = new PrivateFontCollection();
                    pfc.AddFontFile(regular);
                    bool hasBold = File.Exists(bold);
                    if (hasBold) pfc.AddFontFile(bold);
                    FontFamily reg = FindFamily(pfc, "Newsreader", FontStyle.Regular);
                    if (reg == null && pfc.Families.Length > 0) reg = pfc.Families[0];
                    if (reg == null) return;
                    _private = pfc;
                    _serif = reg;
                    _serifBold = hasBold ? FindFamily(pfc, "Newsreader", FontStyle.Bold) : null;

                    // 让 GDI 也能按字体名找到它（仅本进程可见）。
                    if (AddFontResourceEx(regular, FR_PRIVATE, IntPtr.Zero) > 0) _gdiFiles.Add(regular);
                    if (hasBold && AddFontResourceEx(bold, FR_PRIVATE, IntPtr.Zero) > 0) _gdiFiles.Add(bold);
                    AppDomain.CurrentDomain.ProcessExit += delegate { Unload(); };
                }
                catch
                {
                    _serif = null;
                    _serifBold = null;
                }
            }
        }

        public static void Unload()
        {
            lock (_lock)
            {
                foreach (string f in _gdiFiles)
                {
                    try { RemoveFontResourceEx(f, FR_PRIVATE, IntPtr.Zero); } catch { }
                }
                _gdiFiles.Clear();
            }
        }

        public static bool SerifLoaded
        {
            get { EnsureLoaded(); return _serif != null; }
        }

        private static Font Make(float size, FontStyle style, GraphicsUnit unit)
        {
            EnsureLoaded();
            if (_serif != null)
            {
                try
                {
                    bool bold = (style & FontStyle.Bold) != 0;
                    FontFamily fam = bold && _serifBold != null ? _serifBold : _serif;
                    FontStyle use = style;
                    if (!fam.IsStyleAvailable(use))
                    {
                        // 单独的粗体文件本身是 Regular 样式：去掉 Bold 标志，避免 GDI+ 再描粗一次。
                        if (bold && fam == _serifBold) use &= ~FontStyle.Bold;
                        if (!fam.IsStyleAvailable(use)) use = FontStyle.Regular;
                    }
                    return new Font(fam, size, use, unit);
                }
                catch { }
            }
            string fallback = Has("Microsoft YaHei UI") ? "Microsoft YaHei UI" : FontFamily.GenericSansSerif.Name;
            try { return new Font(fallback, size, style, unit); }
            catch { return new Font(FontFamily.GenericSansSerif, size, style, unit); }
        }

        public static Font Get(float size, FontStyle style)
        {
            return Make(size, style, GraphicsUnit.Point);
        }

        public static Font GetDisplay(float pixelSize, FontStyle style, float scale)
        {
            return Make(pixelSize * scale, style, GraphicsUnit.Pixel);
        }
    }

    /// <summary>
    /// 极简扁平按钮：纯黑描边、直角、零阴影；hover 反色、按下变信号粉，只做 200ms 颜色过渡。
    /// </summary>
    public class FlatButton : Control
    {
        public enum ButtonStyle { Primary, Secondary, Tertiary, OnDark }

        private ButtonStyle _style = ButtonStyle.Primary;
        private bool _hover;
        private bool _pressed;
        private Timer _timer;
        private int _elapsed;
        private const int AnimMs = 200;

        private Color _curBack = Palette.Black;
        private Color _curFore = Palette.White;
        private Color _curBorder = Palette.Black;
        private Color _fromBack, _fromFore, _fromBorder;
        private Color _toBack, _toFore, _toBorder;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            SnapToState();
        }

        public ButtonStyle Style
        {
            get { return _style; }
            set
            {
                if (_style == value) return;
                _style = value;
                SnapToState();
            }
        }

        private void TargetColors(out Color back, out Color fore, out Color border)
        {
            if (!Enabled)
            {
                back = Palette.Fill;
                fore = Palette.Caption;
                border = back;
                return;
            }
            switch (_style)
            {
                case ButtonStyle.Primary:
                    if (_pressed) { back = Palette.AccentPressed; }
                    else if (_hover) { back = Palette.AccentHover; }
                    else { back = Palette.Accent; }
                    fore = Palette.White;
                    border = back;
                    break;
                case ButtonStyle.Secondary:
                    if (_pressed) { back = Color.FromArgb(0xCF, 0xE2, 0xF9); }
                    else if (_hover) { back = Palette.AccentTintHover; }
                    else { back = Palette.AccentTint; }
                    fore = Palette.Accent;
                    border = back;
                    break;
                case ButtonStyle.Tertiary:
                    if (_pressed) { back = Palette.FillPressed; }
                    else if (_hover) { back = Palette.FillHover; }
                    else { back = Palette.Fill; }
                    fore = Palette.Ink;
                    border = back;
                    break;
                default:
                    if (_hover) { back = Palette.White; fore = Palette.Ink; border = Palette.White; }
                    else { back = Palette.Ink; fore = Palette.White; border = Palette.Ink; }
                    break;
            }
        }

        private void SnapToState()
        {
            if (_timer != null) _timer.Stop();
            Color back, fore, border;
            TargetColors(out back, out fore, out border);
            _curBack = back; _curFore = fore; _curBorder = border;
            _toBack = back; _toFore = fore; _toBorder = border;
            Invalidate();
        }

        private void RefreshState(bool animate)
        {
            Color back, fore, border;
            TargetColors(out back, out fore, out border);
            if (_curBack == back && _curFore == fore && _curBorder == border && (_timer == null || !_timer.Enabled))
                return;
            if (!animate)
            {
                SnapToState();
                return;
            }
            _fromBack = _curBack; _fromFore = _curFore; _fromBorder = _curBorder;
            _toBack = back; _toFore = fore; _toBorder = border;
            _elapsed = 0;
            if (_timer == null)
            {
                _timer = new Timer();
                _timer.Interval = 16;
                _timer.Tick += AnimTick;
            }
            _timer.Stop();
            _timer.Start();
        }

        private void AnimTick(object sender, EventArgs e)
        {
            _elapsed += 16;
            float t = _elapsed / (float)AnimMs;
            if (t > 1f) t = 1f;
            _curBack = Lerp(_fromBack, _toBack, t);
            _curFore = Lerp(_fromFore, _toFore, t);
            _curBorder = Lerp(_fromBorder, _toBorder, t);
            Invalidate();
            if (t >= 1f) _timer.Stop();
        }

        private static Color Lerp(Color a, Color b, float t)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(r, g, bl);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            RefreshState(true);
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            RefreshState(true);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                RefreshState(true);
                Focus();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _pressed)
            {
                _pressed = false;
                RefreshState(true);
            }
            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Space || k == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                if (!_pressed) { _pressed = true; RefreshState(true); }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && _pressed)
            {
                _pressed = false;
                RefreshState(true);
                OnClick(EventArgs.Empty);
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { SnapToState(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBack = Parent != null ? Parent.BackColor : Palette.Canvas;
            g.Clear(parentBack);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = StatusPanel.RoundedRect(r, r.Height / 2f))
            {
                using (SolidBrush b = new SolidBrush(_curBack)) g.FillPath(b, path);
                using (Pen p = new Pen(_curBorder, Math.Max(1f, s))) g.DrawPath(p, path);
            }
            int padX = Math.Max(4, (int)Math.Round(6f * s));
            bool glassParent = parentBack.R == 0 && parentBack.G == 0 && parentBack.B == 0;
            TextFormatFlags btnFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            if (!glassParent)
            {
                using (Bitmap bmp = OpaqueText.Create(Width, Height, parentBack))
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    RectangleF rr = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                    using (GraphicsPath path = StatusPanel.RoundedRect(rr, rr.Height / 2f))
                    {
                        using (SolidBrush b = new SolidBrush(_curBack)) bg.FillPath(b, path);
                        using (Pen pen = new Pen(_curBorder, Math.Max(1f, s))) bg.DrawPath(pen, path);
                    }
                    OpaqueText.DrawTextOn(bg, Text, Font, new Rectangle(padX, 0, Math.Max(0, Width - padX * 2), Height), _curFore, btnFlags);
                    OpaqueText.Blit(g, bmp, 0, 0);
                }
            }
            else
            {
                // 玻璃底不能整块贴不透明黑底。只在胶囊内部贴一块按钮底色，避免把圆角盖成直角。
                int radius = Math.Max(2, Height / 2);
                int insetX = Math.Max(padX, radius);
                int insetY = Math.Max(1, (int)Math.Round(2f * s));
                Rectangle textRect = new Rectangle(insetX, insetY, Math.Max(0, Width - insetX * 2), Math.Max(1, Height - insetY * 2));
                OpaqueText.Draw(g, textRect, _curBack, Text, Font, _curFore, btnFlags);
            }

            if (Focused && Enabled && ShowFocusCues)
            {
                RectangleF fr = new RectangleF(3f * s, 3f * s, Width - 6f * s, Height - 6f * s);
                if (fr.Width > 2 && fr.Height > 2)
                {
                    using (GraphicsPath fp = StatusPanel.RoundedRect(fr, fr.Height / 2f))
                    using (Pen pen = new Pen(_style == ButtonStyle.Primary ? Color.FromArgb(170, 255, 255, 255) : Palette.Accent, Math.Max(1f, 1.5f * s)))
                    {
                        g.DrawPath(pen, fp);
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _timer != null)
            {
                try { _timer.Stop(); _timer.Dispose(); } catch { }
                _timer = null;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 直角方形开关：位置表示开/关，颜色遵循黑白结构，hover 反色、按下变信号粉。
    /// </summary>
    public class FlatSwitch : Control
    {
        private bool _checked;
        private bool _hover;
        private bool _pressed;

        public event EventHandler CheckedChanged;

        public FlatSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(44, 24);
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); Focus(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _pressed) { _pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Space || k == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                if (!_pressed) { _pressed = true; Invalidate(); }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && _pressed)
            {
                _pressed = false;
                Invalidate();
                OnClick(EventArgs.Empty);
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Palette.Card);

            Color track, knob;
            if (!Enabled) { track = Palette.Line; knob = Palette.White; }
            else if (_checked) { track = _hover ? Color.FromArgb(0x30, 0xB8, 0x52) : Palette.Green; knob = Palette.White; }
            else { track = _hover ? Color.FromArgb(0xC7, 0xC7, 0xCC) : Palette.SwitchOff; knob = Palette.White; }

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = StatusPanel.RoundedRect(r, r.Height / 2f))
            using (SolidBrush b = new SolidBrush(track))
            {
                g.FillPath(b, path);
            }
            float pad = Math.Max(2f, 3f * s);
            float knobSize = Math.Max(6f, Height - 2f * pad);
            float kx = _checked ? Width - pad - knobSize : pad;
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(28, 0, 0, 0)))
            {
                g.FillEllipse(sh, kx, pad + Math.Max(1f, s), knobSize, knobSize);
            }
            using (SolidBrush b = new SolidBrush(knob))
            {
                g.FillEllipse(b, kx, pad, knobSize, knobSize);
            }
            using (Pen kp = new Pen(Color.FromArgb(30, 0, 0, 0), 1f))
            {
                g.DrawEllipse(kp, kx, pad, knobSize, knobSize);
            }
            if (Focused && Enabled)
            {
                using (Pen p = new Pen(Palette.Gray, 1f))
                using (GraphicsPath path = StatusPanel.RoundedRect(r, r.Height / 2f))
                {
                    g.DrawPath(p, path);
                }
            }
        }
    }

    /// <summary>
    /// Apple 风格状态主卡片：柔和底色的状态胶囊（圆点 + 状态词）+ 大号状态标题 + 说明 + 一行浅色元数据。
    /// </summary>
    public class StatusPanel : Panel
    {
        private string _title = "未接入校园网";
        private string _badge = "未接入";
        private string _detail = "等待启动";
        private string _ip = "-";
        private string _lastCheck = "-";
        private string _lastLogin = "-";
        private Color _dot = Palette.Gray;
        private Color _badgeBack = Palette.GrayTint;
        private Color _badgeFore = Palette.Muted;

        private Font _titleFont, _detailFont, _metaFont, _badgeFont;
        private float _fontScale = -1f;

        public StatusPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            Resize += delegate { ApplyStatusRegion(); };
        }

        private void ApplyStatusRegion()
        {
            if (Width <= 2 || Height <= 2) return;
            float scale = 1f;
            try { using (Graphics gg = CreateGraphics()) scale = gg.DpiX / 96f; } catch { }
            if (scale <= 0f) scale = 1f;
            using (GraphicsPath path = RoundedRect(new RectangleF(0, 0, Width, Height), 18f * scale))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        public void SetStatus(MonitorStatus st, bool paused)
        {
            string title, badge;
            Color dot, badgeBack, badgeFore;
            string state = st == null ? "" : (st.State == null ? "" : st.State);
            string detailRaw = st == null || st.Detail == null ? "" : st.Detail;

            switch (state)
            {
                case "Online":
                    title = "已在线"; badge = "在线";
                    dot = Palette.Green; badgeBack = Palette.GreenTint; badgeFore = Palette.GreenText; break;
                case "NeedLogin":
                    title = "需要登录"; badge = "待登录";
                    dot = Palette.Amber; badgeBack = Palette.AmberTint; badgeFore = Palette.AmberText; break;
                case "LoggingIn":
                    title = "正在登录"; badge = "登录中";
                    dot = Palette.Amber; badgeBack = Palette.AmberTint; badgeFore = Palette.AmberText; break;
                case "Error":
                    title = "异常"; badge = detailRaw.IndexOf("代理", StringComparison.Ordinal) >= 0 ? "代理 / VPN" : "异常";
                    dot = Palette.Red; badgeBack = Palette.RedTint; badgeFore = Palette.RedText; break;
                case "Paused":
                    title = "已暂停"; badge = "已暂停";
                    dot = Palette.Amber; badgeBack = Palette.AmberTint; badgeFore = Palette.AmberText; break;
                case "Idle":
                    title = "未接入校园网"; badge = "未接入";
                    dot = Palette.Gray; badgeBack = Palette.GrayTint; badgeFore = Palette.Muted; break;
                default:
                    title = "未配置"; badge = "未配置";
                    dot = Palette.Gray; badgeBack = Palette.GrayTint; badgeFore = Palette.Muted; break;
            }
            if (paused && state != "LoggingIn")
            {
                title = "已暂停"; badge = "已暂停";
                dot = Palette.Amber; badgeBack = Palette.AmberTint; badgeFore = Palette.AmberText;
            }

            string detail = detailRaw;
            string ip = st == null || string.IsNullOrEmpty(st.Ip) ? "-" : st.Ip;
            string lastCheck = st == null || st.LastCheck == DateTime.MinValue ? "-" : st.LastCheck.ToString("HH:mm:ss");
            string lastLogin = "-";
            if (st != null && st.LastLogin != DateTime.MinValue)
            {
                lastLogin = st.LastLogin.ToString("HH:mm:ss");
                if (st.LastLoginSeconds > 0)
                    lastLogin = lastLogin + "（" + st.LastLoginSeconds.ToString("0.0") + "s）";
            }

            if (title == _title && badge == _badge && detail == _detail &&
                ip == _ip && lastCheck == _lastCheck && lastLogin == _lastLogin &&
                dot.ToArgb() == _dot.ToArgb())
            {
                return;
            }
            _title = title; _badge = badge; _dot = dot;
            _badgeBack = badgeBack; _badgeFore = badgeFore;
            _detail = detail; _ip = ip; _lastCheck = lastCheck; _lastLogin = lastLogin;
            Invalidate();
        }

        private void EnsureFonts(float s)
        {
            if (_titleFont != null && Math.Abs(_fontScale - s) < 0.001f) return;
            DisposeFonts();
            _fontScale = s;
            _titleFont = UiFonts.GetDisplay(28f, FontStyle.Bold, s);
            _detailFont = UiFonts.GetDisplay(13.5f, FontStyle.Regular, s);
            _metaFont = UiFonts.GetDisplay(12.5f, FontStyle.Regular, s);
            _badgeFont = UiFonts.GetDisplay(12f, FontStyle.Bold, s);
        }

        private void DisposeFonts()
        {
            if (_titleFont != null) { _titleFont.Dispose(); _titleFont = null; }
            if (_detailFont != null) { _detailFont.Dispose(); _detailFont = null; }
            if (_metaFont != null) { _metaFont.Dispose(); _metaFont = null; }
            if (_badgeFont != null) { _badgeFont.Dispose(); _badgeFont = null; }
            _fontScale = -1f;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        internal static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float maxR = Math.Min(r.Width, r.Height) / 2f;
            if (radius > maxR) radius = maxR;
            float d = radius * 2f;
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);

            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            EnsureFonts(s);

            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = RoundedRect(card, 18f * s))
            using (SolidBrush b = new SolidBrush(Palette.Card))
            using (Pen p = new Pen(Palette.Line, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }

            float padX = 20f * s;

            // 状态胶囊
            float badgeH = 22f * s;
            float badgeY = 16f * s;
            float dotSize = 7f * s;
            SizeF bs = g.MeasureString(_badge, _badgeFont, 1000, StringFormat.GenericTypographic);
            float badgeW = bs.Width + dotSize + 8f * s + 20f * s;
            RectangleF badge = new RectangleF(padX, badgeY, badgeW, badgeH);
            using (GraphicsPath path = RoundedRect(badge, badgeH / 2f))
            using (SolidBrush b = new SolidBrush(_badgeBack))
            {
                g.FillPath(b, path);
            }
            using (SolidBrush b = new SolidBrush(_dot))
            {
                g.FillEllipse(b, badge.X + 10f * s, badge.Y + (badgeH - dotSize) / 2f, dotSize, dotSize);
            }
            DrawText(g, _badge, _badgeFont, _badgeFore,
                new RectangleF(badge.X + 10f * s + dotSize + 6f * s, badge.Y, bs.Width + 4f * s, badgeH), StringAlignment.Near, _badgeBack);

            // 大标题 + 说明（自上而下排列，避免与元数据重叠）
            float titleY = badgeY + badgeH + 8f * s;
            float titleH = 38f * s;
            float detailY = titleY + titleH;
            float detailH = 20f * s;
            DrawText(g, _title, _titleFont, Palette.Ink,
                new RectangleF(padX, titleY, Math.Max(10f, Width - padX * 2f), titleH), StringAlignment.Near);
            DrawText(g, _detail, _detailFont, Palette.Muted,
                new RectangleF(padX, detailY, Math.Max(10f, Width - padX * 2f), detailH), StringAlignment.Near);

            // 元数据
            float metaY = detailY + detailH + 14f * s;
            using (Pen p = new Pen(Palette.Hairline, 1f))
            {
                g.DrawLine(p, padX, metaY - 4f * s, Width - padX, metaY - 4f * s);
            }
            string meta = "IP " + _ip + "   ·   上次检测 " + _lastCheck + "   ·   上次登录 " + _lastLogin;
            DrawText(g, meta, _metaFont, Palette.Muted,
                new RectangleF(padX, metaY, Math.Max(10f, Width - padX * 2f), 24f * s), StringAlignment.Near);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color,
            RectangleF rect, StringAlignment align)
        {
            DrawText(g, text, font, color, rect, align, Palette.Card);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color,
            RectangleF rect, StringAlignment align, Color back)
        {
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            flags |= align == StringAlignment.Center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
            Rectangle box = Rectangle.Round(rect);
            if (box.Width <= 0 || box.Height <= 0) return;
            if (back.A < 255) back = Palette.Card;
            OpaqueText.Draw(g, box, back, text, font, color, flags);
        }
    }

    internal static class OpaqueText
    {
        public static Bitmap Create(int width, int height, Color back)
        {
            Bitmap bmp = new Bitmap(Math.Max(1, width), Math.Max(1, height), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, back.R, back.G, back.B));
            }
            return bmp;
        }

        public static void Blit(Graphics dest, Bitmap bmp, int x, int y)
        {
            CompositingMode old = dest.CompositingMode;
            dest.CompositingMode = CompositingMode.SourceCopy;
            dest.DrawImageUnscaled(bmp, x, y);
            dest.CompositingMode = old;
        }


        public static void DrawTextOn(Graphics g, string text, Font font, Rectangle bounds, Color fore, TextFormatFlags flags)
        {
            Color ink = Color.FromArgb(255, fore.R, fore.G, fore.B);
            // TextRenderer 在 24bpp 位图上会把中文笔画画粘、画出横线。
            // 24bpp 不透明底上改用 GDI+ ClearTypeGridFit，中英文都清楚，且不会把 alpha 写成 0。
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush b = new SolidBrush(ink))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = (flags & TextFormatFlags.HorizontalCenter) != 0 ? StringAlignment.Center : StringAlignment.Near;
                sf.LineAlignment = (flags & TextFormatFlags.VerticalCenter) != 0 ? StringAlignment.Center : StringAlignment.Near;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", font, b, bounds, sf);
            }
        }

        public static void Draw(Graphics dest, Rectangle bounds, Color back, string text, Font font, Color fore, TextFormatFlags flags)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (Bitmap bmp = Create(bounds.Width, bounds.Height, back))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                DrawTextOn(g, text, font, new Rectangle(0, 0, bounds.Width, bounds.Height), fore, flags);
                Blit(dest, bmp, bounds.X, bounds.Y);
            }
        }
    }
}
