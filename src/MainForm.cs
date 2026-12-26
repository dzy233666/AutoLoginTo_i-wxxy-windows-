using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AInput = AntdUI.Input;
using ASelect = AntdUI.Select;
using ASelectItem = AntdUI.SelectItem;

namespace WxxyClient
{
    /// <summary>
    /// 设置窗口：紧凑、可缩放；使用 TableLayoutPanel / Dock 布局，缩放时不会重叠或裁切。
    /// </summary>
    public class MainForm : Form
    {
        private readonly TrayApp _app;
        private float _scale = 1f;
        private bool _uiReady;

        private TableLayoutPanel _root;
        private Label _lblHeaderTitle;
        private Label _lblHeaderHint;
        private StatusPanel _statusPanel;

        private Panel _cardAccount;
        private TableLayoutPanel _accountGrid;
        private Label _lblAccountTitle;
        private Label _lblOperator;
        private Label _lblAccount;
        private Label _lblPassword;
        private Label _lblAutoStart;
        private Label _lblNotify;
        private Label _lblSaved;

        private ASelect _cmbOperator;
        private AInput _txtAccount;
        private AInput _txtPassword;
        private FlatButton _btnShowPassword;
        private FlatButton _btnSave;
        private FlatButton _btnLogin;
        private FlatButton _btnPause;
        private FlatButton _btnSpeed;
        private FlatSwitch _swAutoStart;
        private FlatSwitch _swNotify;

        private Panel _cardLog;
        private Label _lblLogTitle;
        private LinkLabel _lnkCopy;
        private LinkLabel _lnkClear;
        private LinkLabel _lnkOpenLog;
        private RichTextBox _txtLog;
        private Panel _logHost;
        private Panel _logPaint;
        private TableLayoutPanel _header;
        private string[] _logLines = new string[0];
        private int _logScrollLine;
        private bool _fittingLog;

        private Timer _savedTimer;
        private long _lastLogVersion = -1;
        private bool _suppressAutoStart;
        private bool _suppressNotify;
        private bool _logPinnedBottom = true;

        private static readonly string[] OperatorSuffixes = new string[] { "@telecom", "@cmcc", "@unicom", "" };

        public MainForm(TrayApp app)
        {
            _app = app;
            _scale = GetDpiScale();
            InitializeUi();
            LoadFromConfig();
            UpdateStatus(app.Status, app.Paused);
            RefreshLog(true);
            _uiReady = true;
        }

        private static float GetDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float s = g.DpiX / 96f;
                    return s > 0f ? s : 1f;
                }
            }
            catch { return 1f; }
        }

        private int S(float logical)
        {
            return (int)Math.Round(logical * _scale);
        }

        private static Font UIFont(float size, FontStyle style)
        {
            return UiFonts.Get(size, style);
        }

        private void InitializeUi()
        {
            SuspendLayout();
            Text = "校园网助手";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            ClientSize = new Size(S(520), S(680));
            BackColor = Color.Black;
            Font = UIFont(9.5F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            try { Icon = AppIcon.GetAppIcon(); } catch { }

            _root = new TableLayoutPanel();
            _root.Dock = DockStyle.Fill;
            _root.BackColor = Color.Black;
            _root.ColumnCount = 1;
            _root.RowCount = 4;
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 标题
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, S(156))); // 状态主卡片
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 账号配置
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // 日志
            Controls.Add(_root);

            // ---------- 标题行 ----------
            TableLayoutPanel header = new TableLayoutPanel();
            header.Dock = DockStyle.Fill;
            header.AutoSize = true;
            header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            header.ColumnCount = 3;
            header.RowCount = 1;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.BackColor = Color.Black;
            _header = header;
            header.Paint += Header_Paint;
            header.Margin = new Padding(S(4), 0, S(4), S(14));

            _lblHeaderTitle = CreateLabel("校园网助手", 17F, FontStyle.Bold, Palette.Ink);
            _lblHeaderTitle.Visible = false;
            _lblHeaderTitle.Anchor = AnchorStyles.Left;
            _lblHeaderTitle.Margin = new Padding(0, 0, S(10), 0);
            header.Controls.Add(_lblHeaderTitle, 0, 0);

            _lblHeaderHint = CreateLabel("关闭窗口会隐藏到托盘", 9F, FontStyle.Regular, Palette.Caption);
            _lblHeaderHint.Visible = false;
            _lblHeaderHint.Anchor = AnchorStyles.Left;
            _lblHeaderHint.AutoEllipsis = true;
            _lblHeaderHint.Margin = new Padding(0, S(4), S(8), 0);
            header.Controls.Add(_lblHeaderHint, 1, 0);

            _btnSpeed = CreateButton("一键测速", FlatButton.ButtonStyle.Secondary, 9F);
            _btnSpeed.Size = new Size(S(88), S(30));
            _btnSpeed.Anchor = AnchorStyles.Right;
            _btnSpeed.Margin = new Padding(0);
            _btnSpeed.TabIndex = 11;
            _btnSpeed.Click += delegate { _app.ShowSpeedTest(); };
            _btnSpeed.Resize += delegate { CardPanel.ApplyRoundRegion(_btnSpeed, Math.Max(1f, _btnSpeed.Height / 2f / Math.Max(0.1f, _scale))); };
            header.Controls.Add(_btnSpeed, 2, 0);
            _root.Controls.Add(header, 0, 0);

            // ---------- 状态卡片 ----------
            _statusPanel = new StatusPanel();
            _statusPanel.TabStop = false;
            _statusPanel.Dock = DockStyle.Fill;
            _statusPanel.Margin = new Padding(0, 0, 0, S(14));
            _root.Controls.Add(_statusPanel, 0, 1);

            // ---------- 账号配置卡片 ----------
            _cardAccount = new CardPanel();
            _cardAccount.Dock = DockStyle.Top;
            
            _cardAccount.Padding = new Padding(S(20), S(16), S(20), S(16));
            _cardAccount.Margin = new Padding(0, 0, 0, S(14));

            _accountGrid = new TableLayoutPanel();
            _accountGrid.Dock = DockStyle.Top;
            _accountGrid.AutoSize = true;
            _accountGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _accountGrid.BackColor = Palette.Card;
            _accountGrid.ColumnCount = 4;
            _accountGrid.RowCount = 6;
            _accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(10)));
            _accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
            for (int i = 0; i < 6; i++) _accountGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblAccountTitle = CreateLabel("账号配置", 12F, FontStyle.Bold, Palette.Ink);
            _lblAccountTitle.Margin = new Padding(0, 0, 0, S(8));
            _accountGrid.Controls.Add(_lblAccountTitle, 0, 0);
            _accountGrid.SetColumnSpan(_lblAccountTitle, 4);

            _lblOperator = CreateLabel("运营商", 9F, FontStyle.Regular, Palette.Muted);
            _lblOperator.Margin = new Padding(0, 0, 0, S(4));
            _accountGrid.Controls.Add(_lblOperator, 0, 1);

            _lblAccount = CreateLabel("学号", 9F, FontStyle.Regular, Palette.Muted);
            _lblAccount.Margin = new Padding(0, 0, 0, S(4));
            _accountGrid.Controls.Add(_lblAccount, 2, 1);
            _accountGrid.SetColumnSpan(_lblAccount, 2);

            _cmbOperator = new ASelect();
            StyleSelect(_cmbOperator);
            _cmbOperator.Items.Add(CreateOperatorItem("电信 @telecom", "@telecom"));
            _cmbOperator.Items.Add(CreateOperatorItem("移动 @cmcc", "@cmcc"));
            _cmbOperator.Items.Add(CreateOperatorItem("联通 @unicom", "@unicom"));
            _cmbOperator.Items.Add(CreateOperatorItem("校内（无后缀）", ""));
            _cmbOperator.SelectedIndex = 0;
            _cmbOperator.TabIndex = 0;
            _cmbOperator.Dock = DockStyle.Fill;
            _cmbOperator.Height = S(36);
            _cmbOperator.Margin = new Padding(0, 0, 0, S(8));
            _accountGrid.Controls.Add(_cmbOperator, 0, 2);

            _txtAccount = CreateInput();
            _txtAccount.PlaceholderText = "请输入学号";
            _txtAccount.TabIndex = 1;
            _txtAccount.Dock = DockStyle.Fill;
            _txtAccount.Margin = new Padding(0, 0, 0, S(8));
            _accountGrid.Controls.Add(_txtAccount, 2, 2);
            _accountGrid.SetColumnSpan(_txtAccount, 2);

            _lblPassword = CreateLabel("密码", 9F, FontStyle.Regular, Palette.Muted);
            _lblPassword.Margin = new Padding(0, 0, 0, S(4));
            _accountGrid.Controls.Add(_lblPassword, 0, 3);
            _accountGrid.SetColumnSpan(_lblPassword, 4);

            _txtPassword = CreateInput();
            _txtPassword.UseSystemPasswordChar = true;
            _txtPassword.PlaceholderText = "请输入密码";
            _txtPassword.TabIndex = 2;
            _txtPassword.Dock = DockStyle.Fill;
            _txtPassword.Margin = new Padding(0, 0, S(8), S(10));
            _accountGrid.Controls.Add(_txtPassword, 0, 4);
            _accountGrid.SetColumnSpan(_txtPassword, 3);

            _btnShowPassword = CreateButton("显示", FlatButton.ButtonStyle.Tertiary, 9F);
            _btnShowPassword.Dock = DockStyle.Fill;
            _btnShowPassword.Margin = new Padding(0, 0, 0, S(10));
            _btnShowPassword.TabIndex = 3;
            _btnShowPassword.Click += BtnShowPassword_Click;
            _accountGrid.Controls.Add(_btnShowPassword, 3, 4);

            // 操作按钮：保存（主）/ 立即登录 / 暂停；退出只放在托盘菜单，避免误点
            TableLayoutPanel buttons = new TableLayoutPanel();
            buttons.Dock = DockStyle.Top;
            buttons.AutoSize = true;
            buttons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            buttons.BackColor = Palette.Card;
            buttons.ColumnCount = 4;
            buttons.RowCount = 1;
            buttons.Margin = new Padding(0, 0, 0, S(10));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28f));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32f));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _btnSave = CreateButton("保存并应用", FlatButton.ButtonStyle.Primary, 9.5F);
            _btnSave.Dock = DockStyle.Fill;
            _btnSave.Height = S(34);
            _btnSave.Margin = new Padding(0, 0, S(8), 0);
            _btnSave.TabIndex = 4;
            _btnSave.Click += BtnSave_Click;
            buttons.Controls.Add(_btnSave, 0, 0);

            _btnLogin = CreateButton("立即登录", FlatButton.ButtonStyle.Secondary, 9.5F);
            _btnLogin.Dock = DockStyle.Fill;
            _btnLogin.Margin = new Padding(0, 0, S(8), 0);
            _btnLogin.TabIndex = 5;
            _btnLogin.Click += delegate { _app.RequestLogin(); };
            buttons.Controls.Add(_btnLogin, 1, 0);

            _btnPause = CreateButton("暂停自动登录", FlatButton.ButtonStyle.Tertiary, 9.5F);
            _btnPause.Dock = DockStyle.Fill;
            _btnPause.Margin = new Padding(0);
            _btnPause.TabIndex = 6;
            _btnPause.Click += delegate
            {
                _app.SetPaused(!_app.Paused);
                UpdateStatus(_app.Status, _app.Paused);
            };
            buttons.Controls.Add(_btnPause, 2, 0);

            _lblSaved = CreateLabel("已保存", 9F, FontStyle.Bold, Palette.GreenText);
            _lblSaved.Anchor = AnchorStyles.Left;
            _lblSaved.Margin = new Padding(S(8), 0, 0, 0);
            _lblSaved.Visible = false;
            buttons.Controls.Add(_lblSaved, 3, 0);

            _accountGrid.Controls.Add(buttons, 0, 5);
            _accountGrid.SetColumnSpan(buttons, 4);

            // 开关行
            FlowLayoutPanel switches = new FlowLayoutPanel();
            switches.Dock = DockStyle.Top;
            switches.AutoSize = true;
            switches.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            switches.BackColor = Palette.Card;
            switches.WrapContents = true;
            switches.Margin = new Padding(0);

            _swAutoStart = new FlatSwitch();
            _swAutoStart.Size = new Size(S(42), S(24));
            _swAutoStart.Margin = new Padding(0, S(2), S(6), S(2));
            _swAutoStart.TabIndex = 7;
            _swAutoStart.CheckedChanged += SwAutoStart_CheckedChanged;
            switches.Controls.Add(_swAutoStart);

            _lblAutoStart = CreateLabel("开机自启", 9.5F, FontStyle.Regular, Palette.Ink);
            _lblAutoStart.Margin = new Padding(0, S(4), S(22), S(2));
            switches.Controls.Add(_lblAutoStart);

            _swNotify = new FlatSwitch();
            _swNotify.Size = new Size(S(42), S(24));
            _swNotify.Margin = new Padding(0, S(2), S(6), S(2));
            _swNotify.TabIndex = 8;
            _swNotify.CheckedChanged += SwNotify_CheckedChanged;
            switches.Controls.Add(_swNotify);

            _lblNotify = CreateLabel("登录通知", 9.5F, FontStyle.Regular, Palette.Ink);
            _lblNotify.Margin = new Padding(0, S(4), 0, S(2));
            switches.Controls.Add(_lblNotify);

            Panel divider = new Panel();
            divider.Height = Math.Max(1, S(1));
            divider.Dock = DockStyle.Top;
            divider.BackColor = Palette.Hairline;
            divider.Margin = new Padding(0, S(2), 0, S(12));
            divider.TabStop = false;
            _accountGrid.RowCount = 8;
            _accountGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _accountGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _accountGrid.Controls.Add(divider, 0, 6);
            _accountGrid.SetColumnSpan(divider, 4);
            _accountGrid.Controls.Add(switches, 0, 7);
            _accountGrid.SetColumnSpan(switches, 4);

            _cardAccount.Controls.Add(_accountGrid);
            _root.Controls.Add(_cardAccount, 0, 2);

            _savedTimer = new Timer();
            _savedTimer.Interval = 2000;
            _savedTimer.Tick += delegate
            {
                _savedTimer.Stop();
                _lblSaved.Visible = false;
            };

            // ---------- 运行日志卡片 ----------
            _cardLog = new CardPanel();
            _cardLog.Dock = DockStyle.Fill;
            _cardLog.Padding = new Padding(S(20), S(14), S(16), S(16));
            _cardLog.Margin = new Padding(0);
            _cardLog.MinimumSize = new Size(0, S(120));

            TableLayoutPanel logLayout = new TableLayoutPanel();
            logLayout.Dock = DockStyle.Fill;
            logLayout.BackColor = Palette.Card;
            logLayout.ColumnCount = 1;
            logLayout.RowCount = 2;
            logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            TableLayoutPanel logHeader = new TableLayoutPanel();
            logHeader.Dock = DockStyle.Fill;
            logHeader.AutoSize = true;
            logHeader.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            logHeader.BackColor = Palette.Card;
            logHeader.ColumnCount = 4;
            logHeader.RowCount = 1;
            logHeader.Margin = new Padding(0, 0, 0, S(6));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblLogTitle = CreateLabel("运行日志", 12F, FontStyle.Bold, Palette.Ink);
            _lblLogTitle.Anchor = AnchorStyles.Left;
            _lblLogTitle.Margin = new Padding(0, S(2), 0, 0);
            logHeader.Controls.Add(_lblLogTitle, 0, 0);

            _lnkCopy = CreateLink("复制");
            _lnkCopy.Click += delegate
            {
                try
                {
                    if (!string.IsNullOrEmpty(_txtLog.Text)) Clipboard.SetText(_txtLog.Text);
                    ShowSavedFeedback("已复制");
                }
                catch { }
            };
            logHeader.Controls.Add(_lnkCopy, 1, 0);

            _lnkClear = CreateLink("清空");
            _lnkClear.Click += delegate
            {
                _app.ClearLogView();
                RefreshLog(true);
            };
            logHeader.Controls.Add(_lnkClear, 2, 0);

            _lnkOpenLog = CreateLink("打开日志");
            _lnkOpenLog.Margin = new Padding(S(10), S(2), S(4), 0);
            _lnkOpenLog.Click += delegate { _app.OpenLog(); };
            logHeader.Controls.Add(_lnkOpenLog, 3, 0);

            logLayout.Controls.Add(logHeader, 0, 0);

            _logHost = new Panel();
            _logHost.Dock = DockStyle.Fill;
            _logHost.BackColor = Palette.Inset;
            _logHost.Margin = new Padding(0);
            _logHost.Padding = new Padding(0);
            _logHost.Resize += delegate { LayoutLogViewport(); };

            _txtLog = new RichTextBox();
            _txtLog.Dock = DockStyle.None;
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtLog.ReadOnly = true;
            _txtLog.WordWrap = true;
            _txtLog.ScrollBars = RichTextBoxScrollBars.Vertical;
            _txtLog.BorderStyle = BorderStyle.None;
            _txtLog.BackColor = Palette.Inset;
            _txtLog.ForeColor = Palette.Ink;
            _txtLog.Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            _txtLog.TabStop = false;
            _txtLog.DetectUrls = false;
            _txtLog.Margin = new Padding(0);
            _txtLog.VScroll += delegate { _logPinnedBottom = IsScrolledToBottom(); };
            _txtLog.Visible = false;
            _logHost.Controls.Add(_txtLog);
            _logPaint = new Panel();
            _logPaint.BackColor = Palette.Inset;
            _logPaint.Location = new Point(0, 0);
            _logPaint.Dock = DockStyle.Fill;
            _logPaint.Paint += LogPaint_Paint;
            _logPaint.MouseWheel += LogPaint_MouseWheel;
            _logHost.Controls.Add(_logPaint);
            _logPaint.BringToFront();
            logLayout.Controls.Add(_logHost, 0, 1);

            _cardLog.Controls.Add(logLayout);
            _root.Controls.Add(_cardLog, 0, 3);

            _root.Padding = new Padding(S(20), S(18), S(20), S(20));
            ResumeLayout(true);
        }

        private Label CreateLabel(string text, float size, FontStyle style, Color fore)
        {
            Label l = new GlassLabel();
            l.AutoSize = true;
            l.Text = text;
            l.UseMnemonic = false;
            l.Font = UIFont(size, style);
            l.ForeColor = fore;
            l.BackColor = Color.Transparent;
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        private LinkLabel CreateLink(string text)
        {
            LinkLabel l = new GlassLinkLabel();
            l.AutoSize = true;
            l.Text = text;
            l.Font = UIFont(9F, FontStyle.Regular);
            l.LinkColor = Palette.Accent;
            l.ActiveLinkColor = Palette.AccentPressed;
            l.VisitedLinkColor = Palette.Accent;
            l.LinkBehavior = LinkBehavior.HoverUnderline;
            l.BackColor = Color.Transparent;
            l.Margin = new Padding(S(10), S(2), 0, 0);
            l.TabStop = false;
            return l;
        }

        private FlatButton CreateButton(string text, FlatButton.ButtonStyle style, float fontSize)
        {
            FlatButton b = new FlatButton();
            b.Style = style;
            b.Text = text;
            b.Font = UIFont(fontSize, FontStyle.Regular);
            return b;
        }

        private void StyleSelect(ASelect sel)
        {
            sel.Radius = 10;
            sel.DropDownRadius = 10;
            sel.BorderWidth = 1f;
            sel.BorderColor = Palette.LineStrong;
            sel.BorderHover = Palette.Muted;
            sel.BorderActive = Palette.Ink;
            sel.BackColor = Palette.White;
            sel.ForeColor = Palette.Ink;
            sel.Font = UIFont(10F, FontStyle.Regular);
        }

        private AInput CreateInput()
        {
            AInput input = new AInput();
            input.Radius = 10;
            input.BorderWidth = 1f;
            input.BorderColor = Palette.LineStrong;
            input.BorderHover = Palette.Muted;
            input.BorderActive = Palette.Ink;
            input.BackColor = Palette.White;
            input.ForeColor = Palette.Ink;
            input.PlaceholderColor = Palette.Gray;
            input.Font = UIFont(10F, FontStyle.Regular);
            input.Height = S(36);
            return input;
        }

        private static ASelectItem CreateOperatorItem(string text, string value)
        {
            ASelectItem item = new ASelectItem(text, value);
            item.Fore = Palette.Ink;
            item.BackActive = Palette.AccentTint;
            return item;
        }

        private void TrimMemory()
        {
            MemoryTrim.Run();
        }

        private void ScheduleTrimMemory()
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new MethodInvoker(TrimMemory));
            }
            catch { }
        }


        private bool _glassApplied;

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int cxLeftWidth;
            public int cxRightWidth;
            public int cyTopHeight;
            public int cyBottomHeight;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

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
                MARGINS margins = new MARGINS();
                margins.cxLeftWidth = -1;
                margins.cxRightWidth = -1;
                margins.cyTopHeight = -1;
                margins.cyBottomHeight = -1;
                DwmExtendFrameIntoClientArea(Handle, ref margins);
                _glassApplied = true;
            }
            catch
            {
                _glassApplied = false;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyGlassBackdrop();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (_glassApplied)
            {
                e.Graphics.Clear(Color.Black);
                return;
            }
            base.OnPaintBackground(e);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try
            {
                int dpi = GetDpiForWindowSafe(Handle);
                if (dpi > 0 && Math.Abs(dpi / 96f - _scale) > 0.01f)
                {
                    ApplyScale(dpi / 96f);
                }
            }
            catch { }
            ApplyMinimumSize();
        }

        private void ApplyMinimumSize()
        {
            int frameW = Width - ClientSize.Width;
            int frameH = Height - ClientSize.Height;
            MinimumSize = new Size(S(460) + frameW, S(560) + frameH);
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        private static int GetDpiForWindowSafe(IntPtr hwnd)
        {
            try { return (int)GetDpiForWindow(hwnd); }
            catch { return 0; }
        }

        private const int WM_DPICHANGED = 0x02E0;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                base.WndProc(ref m);
                if (dpi > 0 && _uiReady) ApplyScale(dpi / 96f);
                return;
            }
            base.WndProc(ref m);
        }

        // 窗口移动到不同缩放比例的显示器时，按新 DPI 调整固定尺寸（字体以 Point 为单位会自动跟随 DPI）
        private void ApplyScale(float newScale)
        {
            if (newScale <= 0f) return;
            float ratio = newScale / _scale;
            _scale = newScale;
            SuspendLayout();
            MinimumSize = Size.Empty;
            ClientSize = new Size((int)Math.Round(ClientSize.Width * ratio), (int)Math.Round(ClientSize.Height * ratio));
            _root.Padding = new Padding(S(20), S(18), S(20), S(20));
            _root.RowStyles[1].Height = S(156);
            _statusPanel.Height = S(156);
            _btnSpeed.Size = new Size(S(88), S(30));
            _cmbOperator.Height = S(36);
            _txtAccount.Height = S(36);
            _txtPassword.Height = S(36);
            _btnSave.Height = S(34);
            _swAutoStart.Size = new Size(S(42), S(24));
            _swNotify.Size = new Size(S(42), S(24));
            _accountGrid.ColumnStyles[1].Width = S(10);
            _accountGrid.ColumnStyles[3].Width = S(84);
            ApplyMinimumSize();
            ResumeLayout(true);
            _statusPanel.Invalidate();
        }


        private void FitWindowToWorkingArea()
        {
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int maxH = Math.Max(S(420), wa.Height - S(12));
                if (Height > maxH) Height = maxH;
                if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
                if (Top < wa.Top) Top = wa.Top;
                if (Right > wa.Right) Left = Math.Max(wa.Left, wa.Right - Width);
                if (Left < wa.Left) Left = wa.Left;
            }
            catch { }
        }

        private int MeasureLogLineHeight()
        {
            try
            {
                int lines = _txtLog.GetLineFromCharIndex(Math.Max(0, _txtLog.TextLength));
                if (lines >= 1)
                {
                    int a = _txtLog.GetFirstCharIndexFromLine(0);
                    int b = _txtLog.GetFirstCharIndexFromLine(1);
                    if (a >= 0 && b >= 0)
                    {
                        int d = _txtLog.GetPositionFromCharIndex(b).Y - _txtLog.GetPositionFromCharIndex(a).Y;
                        if (d > 4) return d;
                    }
                }
            }
            catch { }
            return Math.Max(1, _txtLog.Font.Height);
        }

        private void LayoutLogViewport()
        {
            if (_fittingLog || _logHost == null || _txtLog == null) return;
            if (_logHost.ClientSize.Width <= 0 || _logHost.ClientSize.Height <= 0) return;
            _fittingLog = true;
            try
            {
                int lineH = MeasureLogLineHeight();
                int topPad = S(4);
                int avail = _logHost.ClientSize.Height - topPad;
                int n = Math.Max(1, avail / lineH);
                int h = n * lineH;
                if (h > avail) h = Math.Max(lineH, avail);
                _txtLog.Location = new Point(0, topPad);
                _txtLog.Size = new Size(_logHost.ClientSize.Width, h);
                SnapLogScroll();
            }
            finally { _fittingLog = false; }
        }

        private void SnapLogScroll()
        {
            if (_txtLog == null || !_txtLog.IsHandleCreated) return;
            try
            {
                if (_logPinnedBottom)
                {
                    _txtLog.SelectionStart = _txtLog.TextLength;
                    _txtLog.ScrollToCaret();
                }
                int first = SendMessage(_txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();
                if (first < 0) return;
                int idx = _txtLog.GetFirstCharIndexFromLine(first);
                if (idx < 0) return;
                int y = _txtLog.GetPositionFromCharIndex(idx).Y;
                if (y < -1)
                {
                    // 第一可见行被顶边裁掉：向下滚一行，让完整行从顶部开始
                    SendMessage(_txtLog.Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(1));
                }
            }
            catch { }
        }

        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_LINESCROLL = 0x00B6;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private void FitAccountCard()
        {
            if (_cardAccount == null || _accountGrid == null) return;
            int bottom = 0;
            foreach (Control c in _accountGrid.Controls)
            {
                if (c.Visible) bottom = Math.Max(bottom, c.Top + c.Margin.Top + c.GetPreferredSize(new Size(c.Width, 0)).Height + c.Margin.Bottom);
            }
            if (bottom <= 0) return;
            _accountGrid.Height = bottom;
            int h = _accountGrid.Top + bottom + _cardAccount.Padding.Bottom;
            if (_cardAccount.Height != h) _cardAccount.Height = h;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FitAccountCard();
            FitWindowToWorkingArea();
            LayoutLogViewport();
            CardPanel.ApplyRoundRegion(_btnSpeed, Math.Max(8f, _btnSpeed.Height / (2f * Math.Max(0.1f, _scale))));
            if (_header != null) _header.Invalidate();
            if (_logPaint != null) _logPaint.Invalidate();
        }

        private void Header_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.Black);
            float x = 0;
            if (_lblHeaderTitle != null)
            {
                SizeF sz = g.MeasureString(_lblHeaderTitle.Text, _lblHeaderTitle.Font);
                int w = Math.Max(8, (int)Math.Ceiling(sz.Width) + S(8));
                DrawGlassText(g, _lblHeaderTitle.Text, _lblHeaderTitle.Font, Palette.Ink, new Rectangle(0, 0, w, _header.Height),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                x = sz.Width + S(12);
            }
            if (_lblHeaderHint != null)
            {
                float right = _btnSpeed != null ? _btnSpeed.Left - S(10) : _header.Width;
                int w = Math.Max(10, (int)Math.Floor(right - x));
                DrawGlassText(g, _lblHeaderHint.Text, _lblHeaderHint.Font, Palette.Muted, new Rectangle((int)Math.Round(x), 0, w, _header.Height),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT32
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT32
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DTTOPTS
        {
            public int dwSize;
            public int dwFlags;
            public int crText;
            public int crBorder;
            public int crShadow;
            public int iTextShadowType;
            public POINT32 ptShadowOffset;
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
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int DrawThemeTextEx(IntPtr hTheme, IntPtr hdc, int iPartId, int iStateId, string pszText, int iCharCount, uint dwFlags, ref RECT32 pRect, ref DTTOPTS pOptions);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenThemeData(IntPtr hwnd, string pszClassList);

        [DllImport("uxtheme.dll")]
        private static extern int CloseThemeData(IntPtr hTheme);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("msimg32.dll")]
        private static extern bool AlphaBlend(IntPtr hdcDest, int xoriginDest, int yoriginDest, int wDest, int hDest, IntPtr hdcSrc, int xoriginSrc, int yoriginSrc, int wSrc, int hSrc, BLENDFUNCTION ftn);

        private const int DTT_TEXTCOLOR = 0x00000001;
        private const int DTT_COMPOSITED = 0x00002000;
        private const uint DT_FLAGS_BASE = 0;

        private void DrawGlassText(Graphics target, string text, Font font, Color color, Rectangle rect, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0) return;
            IntPtr hdcTarget = IntPtr.Zero;
            IntPtr hdcMem = IntPtr.Zero;
            IntPtr dib = IntPtr.Zero;
            IntPtr oldBmp = IntPtr.Zero;
            IntPtr hFont = IntPtr.Zero;
            IntPtr oldFont = IntPtr.Zero;
            IntPtr theme = IntPtr.Zero;
            try
            {
                hdcTarget = target.GetHdc();
                hdcMem = CreateCompatibleDC(hdcTarget);
                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bi.biWidth = rect.Width;
                bi.biHeight = -rect.Height;
                bi.biPlanes = 1;
                bi.biBitCount = 32;
                bi.biCompression = 0;
                IntPtr bits;
                dib = CreateDIBSection(hdcMem, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || hdcMem == IntPtr.Zero) return;
                oldBmp = SelectObject(hdcMem, dib);
                hFont = font.ToHfont();
                oldFont = SelectObject(hdcMem, hFont);
                theme = OpenThemeData(_header.Handle, "WINDOW");
                RECT32 rc = new RECT32();
                rc.Left = 0;
                rc.Top = 0;
                rc.Right = rect.Width;
                rc.Bottom = rect.Height;
                DTTOPTS opt = new DTTOPTS();
                opt.dwSize = Marshal.SizeOf(typeof(DTTOPTS));
                opt.dwFlags = DTT_TEXTCOLOR | DTT_COMPOSITED;
                opt.crText = color.R | (color.G << 8) | (color.B << 16);
                uint dt = (uint)flags;
                DrawThemeTextEx(theme, hdcMem, 0, 0, text, text.Length, dt, ref rc, ref opt);
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.BlendOp = 0;
                bf.SourceConstantAlpha = 255;
                bf.AlphaFormat = 1;
                AlphaBlend(hdcTarget, rect.X, rect.Y, rect.Width, rect.Height, hdcMem, 0, 0, rect.Width, rect.Height, bf);
            }
            catch
            {
            }
            finally
            {
                if (hdcMem != IntPtr.Zero && oldFont != IntPtr.Zero) SelectObject(hdcMem, oldFont);
                if (hFont != IntPtr.Zero) DeleteObject(hFont);
                if (hdcMem != IntPtr.Zero && oldBmp != IntPtr.Zero) SelectObject(hdcMem, oldBmp);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (hdcMem != IntPtr.Zero) DeleteDC(hdcMem);
                if (theme != IntPtr.Zero) CloseThemeData(theme);
                if (hdcTarget != IntPtr.Zero) target.ReleaseHdc(hdcTarget);
            }
        }

        private void LogPaint_MouseWheel(object sender, MouseEventArgs e)
        {
            int step = e.Delta > 0 ? -3 : 3;
            _logScrollLine = Math.Max(0, _logScrollLine + step);
            _logPinnedBottom = false;
            if (_logPaint != null) _logPaint.Invalidate();
        }

        private void LogPaint_Paint(object sender, PaintEventArgs e)
        {
            Graphics screen = e.Graphics;
            if (_logPaint.ClientSize.Width <= 0 || _logPaint.ClientSize.Height <= 0) return;
            Bitmap buffer = OpaqueText.Create(_logPaint.ClientSize.Width, _logPaint.ClientSize.Height, Palette.Inset);
            Graphics g = Graphics.FromImage(buffer);
            if (_logLines == null || _logLines.Length == 0 || _txtLog == null)
            {
                OpaqueText.Blit(screen, buffer, 0, 0);
                g.Dispose();
                buffer.Dispose();
                return;
            }
            Font font = _txtLog.Font;
            int lineH = Math.Max(1, (int)Math.Ceiling(font.GetHeight(g)) + S(2));
            int width = Math.Max(10, _logPaint.ClientSize.Width - S(8));
            System.Collections.Generic.List<string> visual = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<Color> colors = new System.Collections.Generic.List<Color>();
            foreach (string line in _logLines)
            {
                Color col = ColorForLine(line);
                string rest = line ?? "";
                if (rest.Length == 0) { visual.Add(""); colors.Add(col); continue; }
                while (rest.Length > 0)
                {
                    int fit = rest.Length;
                    while (fit > 1 && TextRenderer.MeasureText(rest.Substring(0, fit), font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width > width) fit--;
                    visual.Add(rest.Substring(0, fit));
                    colors.Add(col);
                    rest = rest.Substring(fit);
                }
            }
            int visible = Math.Max(1, _logPaint.ClientSize.Height / lineH);
            int maxScroll = Math.Max(0, visual.Count - visible);
            if (_logPinnedBottom) _logScrollLine = maxScroll;
            if (_logScrollLine > maxScroll) _logScrollLine = maxScroll;
            int y = S(2);
            for (int i = _logScrollLine; i < visual.Count; i++)
            {
                if (y >= _logPaint.ClientSize.Height) break;
                OpaqueText.DrawTextOn(g, visual[i], font, new Rectangle(S(4), y, width, lineH), colors[i],
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping);
                y += lineH;
            }
            OpaqueText.Blit(screen, buffer, 0, 0);
            g.Dispose();
            buffer.Dispose();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_uiReady) FitAccountCard();
            if (_uiReady) LayoutLogViewport();
            if (WindowState == FormWindowState.Minimized) ScheduleTrimMemory();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) ScheduleTrimMemory();
        }

        private void BtnShowPassword_Click(object sender, EventArgs e)
        {
            _txtPassword.UseSystemPasswordChar = !_txtPassword.UseSystemPasswordChar;
            _btnShowPassword.Text = _txtPassword.UseSystemPasswordChar ? "显示" : "隐藏";
        }

        private void LoadFromConfig()
        {
            AppConfig cfg = _app.Config;
            _txtAccount.Text = cfg.AccountId;
            int idx = Array.IndexOf(OperatorSuffixes, cfg.OperatorSuffix);
            if (idx < 0) idx = 0;
            _cmbOperator.SelectedIndex = idx;

            _suppressNotify = true;
            _swNotify.Checked = cfg.Notify == true;
            _suppressNotify = false;
            _suppressAutoStart = true;
            _swAutoStart.Checked = _app.AutoStartEnabled;
            _suppressAutoStart = false;
            UpdatePasswordHint();
        }

        private void UpdatePasswordHint()
        {
            string pwd = null;
            try { pwd = _app.Config.GetPassword(); } catch { }
            _txtPassword.PlaceholderText = string.IsNullOrEmpty(pwd) ? "请输入密码" : "留空表示不修改";
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            string account = _txtAccount.Text == null ? "" : _txtAccount.Text.Trim();
            if (string.IsNullOrEmpty(account))
            {
                MessageBox.Show(this, "请填写学号。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int idx = _cmbOperator.SelectedIndex;
            if (idx < 0 || idx >= OperatorSuffixes.Length) idx = 0;

            AppConfig cfg = _app.Config.Copy();
            cfg.AccountId = account;
            cfg.OperatorSuffix = OperatorSuffixes[idx];
            cfg.Notify = _swNotify.Checked;

            string typed = _txtPassword.Text;
            if (!string.IsNullOrEmpty(typed))
            {
                cfg.SetPassword(typed);
            }
            else if (string.IsNullOrEmpty(cfg.GetPassword()))
            {
                MessageBox.Show(this, "请填写校园网密码。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string error;
            if (!_app.ApplyConfig(cfg, out error))
            {
                MessageBox.Show(this, "保存失败：" + error, "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _txtPassword.Text = "";
            UpdatePasswordHint();
            UpdateStatus(_app.Status, _app.Paused);
            ShowSavedFeedback("已保存");
        }

        private void ShowSavedFeedback(string text)
        {
            _lblSaved.Text = text;
            _lblSaved.Visible = true;
            _savedTimer.Stop();
            _savedTimer.Start();
        }

        private void SwAutoStart_CheckedChanged(object sender, EventArgs e)
        {
            if (_suppressAutoStart) return;
            bool enable = _swAutoStart.Checked;
            _swAutoStart.Enabled = false;
            _app.SetAutoStart(enable, delegate
            {
                if (IsDisposed) return;
                _swAutoStart.Enabled = true;
            });
        }

        private void SwNotify_CheckedChanged(object sender, EventArgs e)
        {
            if (_suppressNotify) return;
            if (_app.SetNotify(_swNotify.Checked))
            {
                ShowSavedFeedback(_swNotify.Checked ? "通知已开启" : "通知已关闭");
            }
            else
            {
                _suppressNotify = true;
                _swNotify.Checked = !_swNotify.Checked;
                _suppressNotify = false;
            }
        }

        public void UpdateStatus(MonitorStatus st, bool paused)
        {
            _statusPanel.SetStatus(st, paused);
            string pauseText = paused ? "恢复自动登录" : "暂停自动登录";
            if (_btnPause.Text != pauseText) _btnPause.Text = pauseText;
        }

        public void SetAutoStartChecked(bool value)
        {
            _suppressAutoStart = true;
            _swAutoStart.Checked = value;
            _suppressAutoStart = false;
        }

        public void OnAutoStartChanged(bool value, bool ok)
        {
            SetAutoStartChecked(value);
            _swAutoStart.Enabled = true;
            if (ok) ShowSavedFeedback(value ? "自启已开启" : "自启已关闭");
        }

        private bool IsScrolledToBottom()
        {
            try
            {
                int visible = _txtLog.ClientSize.Height;
                Point bottom = new Point(1, Math.Max(0, visible - 2));
                int idx = _txtLog.GetCharIndexFromPosition(bottom);
                return idx >= _txtLog.TextLength - 2;
            }
            catch { return true; }
        }

        public void RefreshLog(bool force)
        {
            long version = _app.LogVersion;
            if (!force && version == _lastLogVersion) return;
            _lastLogVersion = version;

            string[] all = _app.LogTail(300);
            _logLines = all ?? new string[0];
            if (_logPaint != null) _logPaint.Invalidate();
            bool follow = force || _logPinnedBottom;
            int firstVisible = 0;
            try { firstVisible = _txtLog.GetCharIndexFromPosition(new Point(1, 1)); } catch { }

            _txtLog.SuspendLayout();
            _txtLog.Clear();
            if (all != null)
            {
                foreach (string line in all)
                {
                    _txtLog.SelectionStart = _txtLog.TextLength;
                    _txtLog.SelectionLength = 0;
                    _txtLog.SelectionColor = ColorForLine(line);
                    _txtLog.AppendText(line + "\n");
                }
            }
            _txtLog.ResumeLayout();

            if (follow)
            {
                _txtLog.SelectionStart = _txtLog.TextLength;
                _txtLog.ScrollToCaret();
                _logPinnedBottom = true;
                LayoutLogViewport();
            }
            else
            {
                try
                {
                    _txtLog.SelectionStart = Math.Min(firstVisible, _txtLog.TextLength);
                    _txtLog.ScrollToCaret();
                }
                catch { }
            }
        }

        private static Color ColorForLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return Palette.Ink;
            string l = line.ToLowerInvariant();
            if (l.IndexOf("error", StringComparison.Ordinal) >= 0 || l.IndexOf("fail", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("失败", StringComparison.Ordinal) >= 0 || line.IndexOf("异常", StringComparison.Ordinal) >= 0)
                return Palette.RedText;
            if (line.IndexOf("NeedLogin", StringComparison.Ordinal) >= 0 || line.IndexOf("Idle", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("代理", StringComparison.Ordinal) >= 0)
                return Palette.AmberText;
            if (line.IndexOf("[LOGIN]", StringComparison.Ordinal) >= 0 || line.IndexOf("Online", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("成功", StringComparison.Ordinal) >= 0)
                return Palette.GreenText;
            if (line.IndexOf("[SPEED]", StringComparison.Ordinal) >= 0) return Palette.Accent;
            if (line.IndexOf("[APP]", StringComparison.Ordinal) >= 0) return Color.FromArgb(0x48, 0x48, 0x4A);
            return Palette.Ink;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            // 关闭窗口即销毁窗体（托盘仍在），下次打开按需重建；随后收缩工作集，降低常驻托盘时的内存占用
            TrimMemory();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _savedTimer != null)
            {
                try { _savedTimer.Stop(); _savedTimer.Dispose(); } catch { }
                _savedTimer = null;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 白色圆角卡片容器，浅灰描边。
    /// </summary>

    internal class GlassLabel : Label
    {
        public GlassLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintGlassText(this, e);
        }

        internal static void PaintGlassText(Control c, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color back = c.BackColor;
            if (back.A < 255 || back == Color.Transparent)
                back = c.Parent != null ? c.Parent.BackColor : Color.White;
            if (back.A < 255) back = Color.White;
            Color fore = c.ForeColor;
            LinkLabel link = c as LinkLabel;
            if (link != null) fore = link.LinkColor;
            if (fore.R == 0 && fore.G == 0 && fore.B == 0) fore = Color.FromArgb(29, 29, 31);
            bool glass = back.R == 0 && back.G == 0 && back.B == 0;
            if (glass)
            {
                g.Clear(Color.Black);
                return;
            }
            OpaqueText.Draw(g, c.ClientRectangle, back, c.Text, c.Font, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    internal class GlassLinkLabel : LinkLabel
    {
        public GlassLinkLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            GlassLabel.PaintGlassText(this, e);
        }
    }

    internal class CardPanel : Panel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            Resize += delegate { ApplyRoundRegion(this, 18f); };
        }

        internal static void ApplyRoundRegion(Control c, float radiusLogical)
        {
            if (c.Width <= 2 || c.Height <= 2) return;
            float scale = 1f;
            try { using (Graphics g = c.CreateGraphics()) scale = g.DpiX / 96f; } catch { }
            if (scale <= 0f) scale = 1f;
            float radius = radiusLogical * scale;
            using (System.Drawing.Drawing2D.GraphicsPath path = StatusPanel.RoundedRect(new RectangleF(0, 0, c.Width, c.Height), radius))
            {
                Region old = c.Region;
                c.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Black);
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (System.Drawing.Drawing2D.GraphicsPath path = StatusPanel.RoundedRect(r, 18f * s))
            using (SolidBrush b = new SolidBrush(Palette.Card))
            using (Pen p = new Pen(Palette.Line, Math.Max(1f, s)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            base.OnPaint(e);
        }
    }
}
