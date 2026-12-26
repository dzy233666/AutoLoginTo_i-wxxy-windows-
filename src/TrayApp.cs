using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WxxyClient
{
    public class TrayApp : ApplicationContext
    {
        private AppConfig _cfg;
        private Logger _log;
        private AppMonitor _monitor;
        private readonly ConcurrentQueue<Notice> _notices = new ConcurrentQueue<Notice>();
        private readonly EventWaitHandle _showEvent;

        private NotifyIcon _tray;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _statusItem;
        private ToolStripMenuItem _pauseItem;
        private ToolStripMenuItem _autoStartItem;
        private MainForm _form;
        private SpeedTestForm _speedForm;
        private System.Windows.Forms.Timer _uiTimer;

        // 托盘悬停实时网速：只在鼠标停在托盘图标上时按秒采样，移开后定时器立即停止。
        private System.Windows.Forms.Timer _speedTimer;
        private long _speedLastRx;
        private long _speedLastTx;
        private long _speedSampleTicks;
        private int _lastTrayMoveTick;
        private string _hoverSpeedLine;
        private string _tipFull = "校园网助手";
        private string _tipCompact = "校园网助手";
        private IntPtr _trayHwnd;
        private int _trayId;

        private Icon _iconOnline;
        private Icon _iconIdle;
        private Icon _iconBusy;
        private Icon _iconError;
        private Icon _iconPaused;

        private bool _autoStart;
        private bool _exiting;
        private string _lastTip = "";
        private string _lastStatusText = "";

        public TrayApp(AppConfig cfg, EventWaitHandle showEvent, bool showSettings)
        {
            _cfg = cfg;
            _showEvent = showEvent;
            _log = new Logger(cfg.LogFile);
            _log.Write("APP", "客户端启动，账号=" + AppConfig.MaskAccount(cfg.AccountId) + cfg.OperatorSuffix);

            TaskHelper.RemoveLegacy();
            TaskHelper.MigrateTaskToRun();

            _iconOnline = IconFactory.Create(Palette.Mint);
            _iconIdle = IconFactory.Create(Color.FromArgb(142, 142, 147));
            _iconBusy = IconFactory.Create(Palette.Yellow);
            _iconError = IconFactory.Create(Palette.Pink);
            _iconPaused = IconFactory.Create(Palette.Ochre);

            _autoStart = TaskHelper.IsInstalled();

            BuildMenu();
            _tray = new NotifyIcon();
            _tray.Icon = _iconIdle;
            _tray.Text = "校园网助手";
            _tray.ContextMenuStrip = _menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { ShowSettings(); };
            _tray.MouseMove += Tray_MouseMove;

            _speedTimer = new System.Windows.Forms.Timer();
            _speedTimer.Interval = 1000;
            _speedTimer.Tick += SpeedTimer_Tick;

            if (cfg.HasUsableCredentials) StartMonitor();

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 500;
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            if (showSettings || !cfg.HasUsableCredentials) ShowSettings();
            UpdateUi();
        }

        public bool Exiting { get { return _exiting; } }
        public bool Paused { get { return _monitor != null && _monitor.Paused; } }
        public bool AutoStartEnabled { get { return _autoStart; } }
        public AppConfig Config { get { return _cfg; } }
        public long LogVersion { get { return _log.Version; } }

        public MonitorStatus Status
        {
            get
            {
                if (_monitor != null) return _monitor.Snapshot();
                MonitorStatus s = new MonitorStatus();
                if (!_cfg.HasUsableCredentials)
                {
                    s.State = "NoConfig";
                    s.Detail = "请在设置中填写学号和密码";
                }
                else
                {
                    s.State = "Idle";
                    s.Detail = "监视器未运行";
                }
                return s;
            }
        }

        public string[] LogTail(int count)
        {
            return _log.Tail(count);
        }

        private System.Windows.Forms.Timer _trimTimer;

        private void ScheduleTrayTrim()
        {
            if (_trimTimer == null)
            {
                _trimTimer = new System.Windows.Forms.Timer();
                _trimTimer.Interval = 200;
                _trimTimer.Tick += delegate
                {
                    _trimTimer.Stop();
                    bool mainOpen = _form != null && !_form.IsDisposed;
                    bool speedOpen = _speedForm != null && !_speedForm.IsDisposed;
                    if (!mainOpen && !speedOpen)
                    {
                        OpaqueText.ReleaseScratch();
                        UiFonts.ReleaseAll();
                    }
                    MemoryTrim.Run();
                };
            }
            _trimTimer.Stop();
            _trimTimer.Start();
        }

        public void ShowSettings()
        {
            if (_trimTimer != null) _trimTimer.Stop();
            if (_form == null || _form.IsDisposed)
            {
                MainForm mf = new MainForm(this);
                _form = mf;
                mf.FormClosed += delegate
                {
                    if (object.ReferenceEquals(_form, mf)) _form = null;
                    ScheduleTrayTrim();
                };
            }
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.Show();
            _form.Activate();
            _form.BringToFront();
            _form.UpdateStatus(Status, Paused);
            _form.RefreshLog(true);
        }

        public void ShowSpeedTest()
        {
            if (_speedForm != null && !_speedForm.IsDisposed)
            {
                if (_speedForm.WindowState == FormWindowState.Minimized) _speedForm.WindowState = FormWindowState.Normal;
                _speedForm.Activate();
                _speedForm.BringToFront();
                return;
            }

            SpeedTestForm f = new SpeedTestForm(_log);
            _speedForm = f;
            bool ownerVisible = _form != null && !_form.IsDisposed && _form.Visible;
            if (ownerVisible)
            {
                f.Show(_form);
            }
            else
            {
                // 从托盘菜单直接打开时设置窗口是关闭的：独立显示在任务栏，避免找不到窗口
                f.StartPosition = FormStartPosition.CenterScreen;
                f.ShowInTaskbar = true;
                f.Show();
            }
            f.FormClosed += delegate
            {
                if (object.ReferenceEquals(_speedForm, f)) _speedForm = null;
                ScheduleTrayTrim();
            };
            f.Activate();
            f.BringToFront();
        }

        public void RequestLogin()
        {
            if (_monitor == null)
            {
                ShowSettings();
                return;
            }
            _monitor.RequestLogin();
        }

        public void SetPaused(bool paused)
        {
            if (_monitor == null) return;
            _monitor.SetPaused(paused);
            UpdateUi();
        }

        public bool ApplyConfig(AppConfig cfg, out string error)
        {
            error = "";
            try { cfg.Save(); }
            catch (Exception ex) { error = ex.Message; return false; }

            _cfg = cfg;
            if (_log.Path != cfg.LogFile) _log = new Logger(cfg.LogFile);

            StopMonitor();
            if (cfg.HasUsableCredentials) StartMonitor();
            UpdateUi();
            return true;
        }

        private int _autoStartBusy;

        // 开机自启设置放到后台线程执行（删除旧计划任务时可能需要等待），完成后回到界面线程更新开关，不阻塞界面。
        public void SetAutoStart(bool enable, Action<bool> completed)
        {
            if (Interlocked.CompareExchange(ref _autoStartBusy, 1, 0) != 0)
            {
                if (completed != null) completed(_autoStart);
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                try { ok = TaskHelper.SetAutoStart(enable); }
                catch (Exception ex) { TaskHelper.LogSetup("set autostart failed: " + ex.Message); }
                bool now = TaskHelper.IsInstalled();
                _autoStart = now;
                Interlocked.Exchange(ref _autoStartBusy, 0);
                PostToUi(delegate
                {
                    if (_form != null && !_form.IsDisposed) _form.OnAutoStartChanged(now, ok);
                    if (!ok)
                    {
                        MessageBox.Show("未能完成开机自启设置。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    if (completed != null) completed(ok);
                });
            });
        }

        private void PostToUi(MethodInvoker action)
        {
            try
            {
                Control c = null;
                if (_form != null && !_form.IsDisposed && _form.IsHandleCreated) c = _form;
                if (c != null && c.InvokeRequired) { c.BeginInvoke(action); return; }
                action();
            }
            catch { }
        }

        public bool SetNotify(bool notify)
        {
            try
            {
                AppConfig cfg = _cfg.Copy();
                cfg.Notify = notify;
                cfg.Save();
                _cfg.Notify = notify;
                return true;
            }
            catch (Exception ex)
            {
                _log.Write("APP", "保存通知设置失败：" + ex.Message);
                return false;
            }
        }

        public void ClearLogView()
        {
            _log.ClearView();
        }

        public void OpenLog()
        {
            try
            {
                Process.Start("notepad.exe", "\"" + _log.Path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开日志失败：" + ex.Message, "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            try { _uiTimer.Stop(); } catch { }
            try { if (_speedTimer != null) _speedTimer.Stop(); } catch { }
            StopMonitor();
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { if (_speedForm != null && !_speedForm.IsDisposed) _speedForm.Dispose(); } catch { }
            try { if (_form != null) _form.Dispose(); } catch { }
            ExitThread();
        }

        private void StartMonitor()
        {
            StopMonitor();
            _monitor = new AppMonitor(_cfg, _log, _notices);
            _monitor.Start();
        }

        private void StopMonitor()
        {
            if (_monitor == null) return;
            try { _monitor.Dispose(); } catch { }
            _monitor = null;
        }

        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _statusItem = new ToolStripMenuItem("● 未接入");
            _statusItem.Enabled = false;

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开设置");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { ShowSettings(); };

            ToolStripMenuItem loginItem = new ToolStripMenuItem("立即登录");
            loginItem.Click += delegate { RequestLogin(); };

            ToolStripMenuItem speedItem = new ToolStripMenuItem("一键测速");
            speedItem.Click += delegate { ShowSpeedTest(); };

            _pauseItem = new ToolStripMenuItem("暂停自动登录");
            _pauseItem.CheckOnClick = false;
            _pauseItem.Click += delegate { SetPaused(!Paused); };

            _autoStartItem = new ToolStripMenuItem("开机自启（登录时）");
            _autoStartItem.CheckOnClick = false;
            _autoStartItem.Click += delegate { SetAutoStart(!_autoStart, null); };

            ToolStripMenuItem logItem = new ToolStripMenuItem("打开日志");
            logItem.Click += delegate { OpenLog(); };

            ToolStripMenuItem aboutItem = new ToolStripMenuItem("关于");
            aboutItem.Click += delegate
            {
                MessageBox.Show("校园网助手 1.0\r\n\r\n配置：" + _cfg.ConfigPath + "\r\n日志：" + _log.Path,
                    "关于", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApp(); };

            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(openItem);
            _menu.Items.Add(loginItem);
            _menu.Items.Add(speedItem);
            _menu.Items.Add(_pauseItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_autoStartItem);
            _menu.Items.Add(logItem);
            _menu.Items.Add(aboutItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exitItem);

            _menu.Opening += delegate
            {
                MonitorStatus st = Status;
                _statusItem.Text = "● " + StateText(st.State) + (string.IsNullOrEmpty(st.Detail) ? "" : "：" + st.Detail);
                _pauseItem.Checked = Paused;
                _pauseItem.Text = Paused ? "恢复自动登录" : "暂停自动登录";
                _autoStartItem.Checked = _autoStart;
            };
        }

        private static string StateText(string state)
        {
            switch (state)
            {
                case "Online": return "已在线";
                case "Idle": return "未接入校园网";
                case "NeedLogin": return "需要登录";
                case "LoggingIn": return "登录中";
                case "Paused": return "已暂停";
                case "Error": return "异常";
                case "NoConfig": return "未配置";
                default: return "未知";
            }
        }

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (_showEvent.WaitOne(0)) ShowSettings();
            }
            catch { }

            MonitorStatus st = Status;

            bool pausedNow = Paused;
            Icon icon = _iconIdle;
            if (pausedNow)
            {
                icon = _iconPaused;
            }
            else
            {
                switch (st.State)
                {
                    case "Online": icon = _iconOnline; break;
                    case "NeedLogin":
                    case "LoggingIn": icon = _iconBusy; break;
                    case "Paused": icon = _iconPaused; break;
                    case "Error": icon = _iconError; break;
                    default: icon = _iconIdle; break;
                }
            }
            if (_tray != null && !object.ReferenceEquals(_tray.Icon, icon)) _tray.Icon = icon;

            string tip = "校园网助手 - " + (pausedNow ? "已暂停自动登录" : StateText(st.State));
            if (!pausedNow && !string.IsNullOrEmpty(st.Detail)) tip = tip + "：" + st.Detail;
            _tipFull = tip;
            _tipCompact = "校园网助手 · " + (pausedNow ? "已暂停自动登录" : StateText(st.State));
            UpdateTrayText();

            string statusText = "● " + (pausedNow ? "已暂停自动登录" : StateText(st.State)) +
                ((!pausedNow && !string.IsNullOrEmpty(st.Detail)) ? "：" + st.Detail : "");
            if (_statusItem != null && _lastStatusText != statusText)
            {
                _lastStatusText = statusText;
                _statusItem.Text = statusText;
            }
            if (_pauseItem != null)
            {
                _pauseItem.Checked = Paused;
                _pauseItem.Text = Paused ? "恢复自动登录" : "暂停自动登录";
            }
            if (_autoStartItem != null) _autoStartItem.Checked = _autoStart;

            if (_form != null && !_form.IsDisposed && _form.Visible && !_form.IsInSizeMove)
            {
                _form.UpdateStatus(st, Paused);
                _form.RefreshLog(false);
            }

            Notice n;
            int drained = 0;
            while (drained < 3 && _notices.TryDequeue(out n))
            {
                try { _tray.ShowBalloonTip(4000, n.Title, n.Text, n.Icon); } catch { }
                drained++;
            }
        }

        private void UpdateUi()
        {
            UiTimer_Tick(null, EventArgs.Empty);
        }

        private void UpdateTrayText()
        {
            if (_tray == null) return;
            string tip;
            if (_speedTimer != null && _speedTimer.Enabled)
                tip = _tipCompact + "\r\n" + (_hoverSpeedLine ?? "实时网速采样中…");
            else
                tip = _tipFull;
            if (string.IsNullOrEmpty(tip)) tip = "校园网助手";
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (_lastTip == tip) return;
            _lastTip = tip;
            try { _tray.Text = tip; } catch { }
        }

        private void Tray_MouseMove(object sender, MouseEventArgs e)
        {
            _lastTrayMoveTick = Environment.TickCount;
            if (_speedTimer == null || _speedTimer.Enabled) return;
            long rx, tx;
            Net.TrafficTotals(out rx, out tx);
            _speedLastRx = rx;
            _speedLastTx = tx;
            _speedSampleTicks = Stopwatch.GetTimestamp();
            _hoverSpeedLine = "↓ 下载 采样中…  ↑ 上传 采样中…";
            _speedTimer.Start();
            UpdateTrayText();
        }

        private void SpeedTimer_Tick(object sender, EventArgs e)
        {
            if (_tray == null || _speedTimer == null)
            {
                StopSpeedHover();
                return;
            }
            bool known;
            bool over = IsCursorOverTrayIcon(out known);
            if (!known)
                over = unchecked(Environment.TickCount - _lastTrayMoveTick) < 5000;
            if (!over)
            {
                StopSpeedHover();
                return;
            }

            long rx, tx;
            Net.TrafficTotals(out rx, out tx);
            long now = Stopwatch.GetTimestamp();
            double sec = (now - _speedSampleTicks) / (double)Stopwatch.Frequency;
            if (sec < 0.15) return;
            double down = rx >= _speedLastRx ? (rx - _speedLastRx) / sec : 0;
            double up = tx >= _speedLastTx ? (tx - _speedLastTx) / sec : 0;
            _speedLastRx = rx;
            _speedLastTx = tx;
            _speedSampleTicks = now;
            _hoverSpeedLine = "↓ 下载 " + FormatRate(down) + "  ↑ 上传 " + FormatRate(up);
            UpdateTrayText();
        }

        private void StopSpeedHover()
        {
            if (_speedTimer != null) _speedTimer.Stop();
            _hoverSpeedLine = null;
            UpdateTrayText();
        }

        private static string FormatRate(double bytesPerSecond)
        {
            if (bytesPerSecond < 0) bytesPerSecond = 0;
            if (bytesPerSecond >= 1024 * 1024)
                return (bytesPerSecond / (1024 * 1024)).ToString("0.0") + " MB/s";
            if (bytesPerSecond >= 1024)
                return (bytesPerSecond / 1024).ToString("0.0") + " KB/s";
            return bytesPerSecond.ToString("0") + " B/s";
        }

        private bool IsCursorOverTrayIcon(out bool known)
        {
            known = false;
            try
            {
                if (_trayHwnd == IntPtr.Zero)
                {
                    FieldInfo fw = typeof(NotifyIcon).GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
                    NativeWindow nw = fw == null ? null : fw.GetValue(_tray) as NativeWindow;
                    FieldInfo fi = typeof(NotifyIcon).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic);
                    int id = fi == null ? 0 : (int)fi.GetValue(_tray);
                    if (nw != null && nw.Handle != IntPtr.Zero && id > 0)
                    {
                        _trayHwnd = nw.Handle;
                        _trayId = id;
                    }
                }
                if (_trayHwnd == IntPtr.Zero) return false;

                NOTIFYICONIDENTIFIER ni = new NOTIFYICONIDENTIFIER();
                ni.cbSize = Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER));
                ni.hWnd = _trayHwnd;
                ni.uID = _trayId;
                ni.guidItem = Guid.Empty;
                RECT r;
                int hr = Shell_NotifyIconGetRect(ref ni, out r);
                if (hr != 0) return false;
                known = true;
                Point p = Cursor.Position;
                const int pad = 4;
                return p.X >= r.Left - pad && p.X <= r.Right + pad &&
                       p.Y >= r.Top - pad && p.Y <= r.Bottom + pad;
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NOTIFYICONIDENTIFIER
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public Guid guidItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_speedTimer != null) { _speedTimer.Stop(); _speedTimer.Dispose(); } } catch { }
                try { _uiTimer.Stop(); _uiTimer.Dispose(); } catch { }
                try { if (_trimTimer != null) { _trimTimer.Stop(); _trimTimer.Dispose(); } } catch { }
                StopMonitor();
                try { if (_speedForm != null && !_speedForm.IsDisposed) _speedForm.Dispose(); } catch { }
                try { _tray.Visible = false; _tray.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
