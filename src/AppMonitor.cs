using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WxxyClient
{
    public class MonitorStatus
    {
        public string State = "Idle";
        public string Detail = "等待启动";
        public string Ip = "";
        public DateTime LastCheck = DateTime.MinValue;
        public DateTime LastLogin = DateTime.MinValue;
        public double LastLoginSeconds = 0;

        public MonitorStatus Clone()
        {
            MonitorStatus c = new MonitorStatus();
            c.State = State;
            c.Detail = Detail;
            c.Ip = Ip;
            c.LastCheck = LastCheck;
            c.LastLogin = LastLogin;
            c.LastLoginSeconds = LastLoginSeconds;
            return c;
        }
    }

    public class Notice
    {
        public string Title;
        public string Text;
        public ToolTipIcon Icon;
        public Notice(string title, string text, ToolTipIcon icon)
        {
            Title = title; Text = text; Icon = icon;
        }
    }

    public class AppMonitor : IDisposable
    {
        private readonly AppConfig _cfg;
        private readonly Logger _log;
        private readonly ConcurrentQueue<Notice> _notices;
        private readonly object _statusLock = new object();
        private readonly object _loginLock = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly NetworkAddressChangedEventHandler _addrHandler;
        private readonly NetworkAvailabilityChangedEventHandler _availHandler;

        private Thread _thread;
        private volatile bool _stop;
        private volatile bool _paused;
        private int _manualBusy;

        private MonitorStatus _status = new MonitorStatus();
        private int _failStreak;
        private DateTime _lastAttempt = DateTime.MinValue;
        private DateTime _boostUntil = DateTime.MinValue;
        private DateTime _nextFullProbe = DateTime.MinValue;
        private double _lastBytes = -1;
        private DateTime _lastWifiTry = DateTime.MinValue;
        private string _lastNotify = "";
        private string _lastLoggedState = "";

        // 事件驱动：网络变化 / 睡眠唤醒 / 解锁 / 手动操作时置位，下一次检查强制真正探测。
        private int _forceProbe;
        private long _debounceUntilTicks;
        private int _offlineStreak;
        private int _idleLevel;
        private bool _proxyNoted;
        private readonly PowerModeChangedEventHandler _powerHandler;
        private readonly SessionSwitchEventHandler _sessionHandler;
        private static readonly int[] IdleBackoffSeconds = new int[] { 1, 2, 5, 10, 30 };
        private const int DebounceMs = 500;

        public AppMonitor(AppConfig cfg, Logger log, ConcurrentQueue<Notice> notices)
        {
            _cfg = cfg;
            _log = log;
            _notices = notices;
            _addrHandler = new NetworkAddressChangedEventHandler(OnNetworkChanged);
            _availHandler = new NetworkAvailabilityChangedEventHandler(OnNetworkAvailabilityChanged);
            NetworkChange.NetworkAddressChanged += _addrHandler;
            NetworkChange.NetworkAvailabilityChanged += _availHandler;
            _powerHandler = new PowerModeChangedEventHandler(OnPowerModeChanged);
            _sessionHandler = new SessionSwitchEventHandler(OnSessionSwitch);
            try { SystemEvents.PowerModeChanged += _powerHandler; } catch { }
            try { SystemEvents.SessionSwitch += _sessionHandler; } catch { }
        }

        private void SignalEvent(bool debounce)
        {
            Interlocked.Exchange(ref _forceProbe, 1);
            _failStreak = 0;
            _offlineStreak = 0;
            _idleLevel = 0;
            _lastAttempt = DateTime.MinValue;
            if (debounce)
                Interlocked.Exchange(ref _debounceUntilTicks, DateTime.Now.AddMilliseconds(DebounceMs).Ticks);
            try { _wake.Set(); } catch { }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) SignalEvent(true);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock) SignalEvent(false);
        }

        public bool Paused { get { return _paused; } }

        public void Start()
        {
            _stop = false;
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = "WxxyMonitor";
            _thread.Start();
        }

        public void Stop()
        {
            _stop = true;
            try { _wake.Set(); } catch { }
            if (_thread != null)
            {
                try { _thread.Join(3000); } catch { }
                _thread = null;
            }
        }

        public void Dispose()
        {
            Stop();
            try
            {
                NetworkChange.NetworkAddressChanged -= _addrHandler;
                NetworkChange.NetworkAvailabilityChanged -= _availHandler;
            }
            catch { }
            try { SystemEvents.PowerModeChanged -= _powerHandler; } catch { }
            try { SystemEvents.SessionSwitch -= _sessionHandler; } catch { }
        }

        public MonitorStatus Snapshot()
        {
            lock (_statusLock) { return _status.Clone(); }
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused) SetStatus("Paused", "已暂停自动登录", true);
            else SetStatus("Idle", "已恢复自动登录", true);
            Interlocked.Exchange(ref _forceProbe, 1);
            _idleLevel = 0;
            try { _wake.Set(); } catch { }
        }

        public void RequestLogin()
        {
            if (Interlocked.CompareExchange(ref _manualBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool wasOnline = Snapshot().State == "Online";
                    LoginAndVerify(true, wasOnline);
                }
                catch (Exception ex)
                {
                    _log.Write("MONITOR", "手动登录异常：" + ex.Message);
                    SetStatus("NeedLogin", "手动登录异常：" + ex.Message, true);
                }
                finally
                {
                    Interlocked.Exchange(ref _manualBusy, 0);
                    Interlocked.Exchange(ref _forceProbe, 1);
                    try { _wake.Set(); } catch { }
                }
            });
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            SignalEvent(true);
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            SignalEvent(true);
        }

        private void Run()
        {
            _log.Write("MONITOR", "客户端监视器启动。portal=" + _cfg.PortalHost + ":" + _cfg.PortalPort +
                "  学号=" + AppConfig.MaskAccount(_cfg.AccountId) + _cfg.OperatorSuffix +
                "  轮询=" + _cfg.PollSeconds + "s(在线)/" + _cfg.FastPollSeconds + "s(待接入)" +
                "  在线心跳=流量感知(阈值" + _cfg.TrafficKbThreshold + "KB，兜底" + _cfg.OnlineProbeMaxSeconds + "s)");
            try
            {
                while (!_stop)
                {
                    if (_paused)
                    {
                        _wake.WaitOne(1000);
                        continue;
                    }
                    // 网络变化后稍等片刻，给 DHCP 分配地址留时间
                    long debounceTicks = Interlocked.Read(ref _debounceUntilTicks);
                    if (debounceTicks > 0)
                    {
                        double waitMs = (new DateTime(debounceTicks) - DateTime.Now).TotalMilliseconds;
                        if (waitMs > 0)
                        {
                            _wake.WaitOne((int)Math.Min(waitMs, DebounceMs));
                            continue;
                        }
                        Interlocked.Exchange(ref _debounceUntilTicks, 0);
                    }
                    try
                    {
                        int interval = CheckOnce();
                        WaitSeconds(interval);
                    }
                    catch (Exception ex)
                    {
                        _log.Write("MONITOR", "主循环异常：" + ex.Message);
                        SetStatus("Error", "主循环异常：" + ex.Message, true);
                        WaitSeconds(2);
                    }
                }
            }
            finally
            {
                _log.Write("MONITOR", "监视器已停止。");
            }
        }

        private int CheckOnce()
        {
            double trafficKb = SampleTraffic();
            MonitorStatus snap = Snapshot();
            bool wasOnline = snap.State == "Online";
            bool boosting = DateTime.Now < _boostUntil;
            bool forced = Interlocked.Exchange(ref _forceProbe, 0) == 1;
            bool needProbe = forced || _offlineStreak > 0 || (!wasOnline) || boosting ||
                             (trafficKb >= _cfg.TrafficKbThreshold) ||
                             (DateTime.Now >= _nextFullProbe);

            bool portalUp = false;
            bool online = false;

            if (wasOnline && !needProbe)
            {
                portalUp = true;
                online = true;
                SetStatus("Online", "外网可用，无需登录", true);
                _failStreak = 0;
                return _cfg.PollSeconds;
            }

            _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);
            string portalEndpoint = _cfg.PortalHost + ":" + _cfg.PortalPort;

            if (wasOnline)
            {
                online = Net.AnyTcp(_cfg.OnlineProbes, _cfg.ProbeTimeoutMs);
                if (online)
                {
                    portalUp = true;
                }
                else
                {
                    portalUp = Net.TcpOnce(portalEndpoint, _cfg.PortalTimeoutMs);
                }
            }
            else
            {
                portalUp = Net.TcpOnce(portalEndpoint, _cfg.PortalTimeoutMs);
                if (portalUp) online = Net.AnyTcp(_cfg.OnlineProbes, _cfg.ProbeTimeoutMs);
            }

            IPAddress srcIp = null;
            if (portalUp)
            {
                srcIp = Net.GetSourceIp(_cfg.PortalHost, _cfg.PortalPort, Math.Max(500, _cfg.PortalTimeoutMs));
                if (srcIp != null && Net.IsTunAddress(srcIp))
                {
                    IPAddress physical = Net.FindPhysicalIpv4(_cfg.PortalHost);
                    if (physical != null && physical.GetAddressBytes()[0] == 10) srcIp = physical;
                }
                if (srcIp != null) SetIp(srcIp.ToString());
            }

            // 去抖：在线状态下第一次探测失败不立刻切换状态，1 秒后复核一次，连续两次失败才认定掉线。
            if (wasOnline && !online)
            {
                _offlineStreak++;
                if (_offlineStreak < 2)
                {
                    return 1;
                }
            }
            if (online) _offlineStreak = 0;

            if (!portalUp)
            {
                SetStatus("Idle", "不在校园网，等待接入...", true);
                _failStreak = 0;
                _offlineStreak = 0;
                _lastAttempt = DateTime.MinValue;
                if (_cfg.AutoConnectWifi == true) TryWifi();
                // 不在校园网时逐步放宽检查间隔：1s -> 2s -> 5s -> 10s -> 30s；任何网络/电源/解锁事件都会重置回 1s
                int idleWait = IdleBackoffSeconds[Math.Min(_idleLevel, IdleBackoffSeconds.Length - 1)];
                if (_idleLevel < IdleBackoffSeconds.Length - 1) _idleLevel++;
                if (idleWait < _cfg.FastPollSeconds) idleWait = _cfg.FastPollSeconds;
                return idleWait;
            }

            _idleLevel = 0;

            if (online)
            {
                _proxyNoted = false;
                SetStatus("Online", "外网可用，无需登录", true);
                _failStreak = 0;
                return _cfg.PollSeconds;
            }

            // 代理 / VPN TUN 接管了到认证服务器的路由，且物理网卡上没有校园网地址：跳过登录，避免反复失败
            if (srcIp != null && Net.IsTunAddress(srcIp))
            {
                SetStatus("Error", "检测到代理/VPN 虚拟网卡，已跳过登录", true);
                if (!_proxyNoted)
                {
                    _proxyNoted = true;
                    _log.Write("MONITOR", "检测到代理/VPN 虚拟网卡（源地址 " + srcIp + "），已跳过登录。如需自动登录请暂时关闭代理的 TUN 模式。");
                }
                return Math.Max(_cfg.PollSeconds, 10);
            }

            SetStatus("NeedLogin", "在校园网但外网不通，尝试登录...", true);

            int cooldown = (int)(_cfg.RetryBaseSeconds * Math.Pow(2, Math.Min(_failStreak, 6)));
            if (cooldown > _cfg.RetryMaxSeconds) cooldown = _cfg.RetryMaxSeconds;
            if (cooldown < 1) cooldown = 1;

            if (_lastAttempt == DateTime.MinValue || (DateTime.Now - _lastAttempt).TotalSeconds >= cooldown)
            {
                _lastAttempt = DateTime.Now;
                _log.Write("MONITOR", "第 " + (_failStreak + 1) + " 次尝试登录...");
                LoginAndVerify(false, false);
                return _cfg.FastPollSeconds;
            }

            double remain = cooldown - (DateTime.Now - _lastAttempt).TotalSeconds;
            if (remain < 1) remain = 1;
            if (remain > 15) remain = 15;
            return (int)remain;
        }

        private void LoginAndVerify(bool manual, bool wasOnline)
        {
            lock (_loginLock)
            {
                if (_stop) return;
                DateTime started = DateTime.Now;
                SetStatus("LoggingIn", manual ? "正在手动登录..." : "正在登录...", true);

                LoginResult res;
                try { res = new PortalClient(_cfg).Login(); }
                catch (Exception ex)
                {
                    res = new LoginResult();
                    res.Status = "error";
                    res.Message = "执行出错：" + ex.Message;
                }

                if (!string.IsNullOrEmpty(res.SourceIp)) SetIp(res.SourceIp);
                if (res.Status == "proxy")
                {
                    SetStatus("Error", res.Message, true);
                    if (!_proxyNoted)
                    {
                        _proxyNoted = true;
                        _log.Write("MONITOR", res.Message + "。如需自动登录请暂时关闭代理的 TUN 模式。");
                    }
                    return;
                }
                _log.Write("LOGIN", "status=" + res.Status + "  ip=" + res.SourceIp + "  http=" + res.Http + "  msg=" + res.Message);
                if (res.Status == "fail" || res.Status == "error")
                {
                    if (!string.IsNullOrEmpty(res.Sample)) _log.Write("LOGIN", "响应片段：" + res.Sample);
                }

                bool confirmed = false;
                if (res.Status == "ok" || res.Status == "online")
                {
                    if (res.Status == "online") confirmed = true;
                    else confirmed = WaitOnline(_cfg.VerifyTimeoutSeconds);
                }

                if (confirmed)
                {
                    double cost = Math.Round((DateTime.Now - started).TotalSeconds, 1);
                    SetStatus("Online", "外网可用，无需登录", true);
                    lock (_statusLock)
                    {
                        _status.LastLogin = DateTime.Now;
                        _status.LastLoginSeconds = cost;
                    }
                    _log.Write("MONITOR", "登录已确认，校园网就绪（本次耗时 " + cost + " 秒）。");
                    _failStreak = 0;
                    _boostUntil = DateTime.Now.AddSeconds(_cfg.PostLoginBoostSeconds);
                    _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);
                    if (!wasOnline && _lastNotify != "ok")
                    {
                        Notify("i-wxxy 校园网", "登录成功，校园网已就绪！", ToolTipIcon.Info);
                        _lastNotify = "ok";
                    }
                }
                else
                {
                    _failStreak++;
                    SetStatus("NeedLogin", res.Message, true);
                    if (_lastNotify != "fail")
                    {
                        string text = (res.Status == "error" || res.Status == "fail")
                            ? ("登录失败：" + res.Message)
                            : "已发起登录但暂未连通，请稍候或查看日志。";
                        Notify("i-wxxy 校园网", text, res.Status == "error" || res.Status == "fail" ? ToolTipIcon.Error : ToolTipIcon.Warning);
                        _lastNotify = "fail";
                    }
                }
            }
        }

        private bool WaitOnline(int timeoutSeconds)
        {
            DateTime deadline = DateTime.Now.AddSeconds(timeoutSeconds);
            int probeTimeout = Math.Min(_cfg.ProbeTimeoutMs, 800);
            while (!_stop)
            {
                if (Net.AnyTcp(_cfg.OnlineProbes, probeTimeout)) return true;
                if (DateTime.Now >= deadline) return false;
                Thread.Sleep(350);
            }
            return false;
        }

        private double SampleTraffic()
        {
            double now = Net.BytesTotal();
            double kb = 0;
            if (_lastBytes >= 0 && now >= _lastBytes) kb = (now - _lastBytes) / 1024.0;
            _lastBytes = now;
            return kb;
        }

        private void WaitSeconds(int seconds)
        {
            if (seconds < 1) seconds = 1;
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (!_stop)
            {
                double remain = (end - DateTime.Now).TotalMilliseconds;
                if (remain <= 0) return;
                _wake.WaitOne((int)Math.Min(remain, 250));
            }
        }

        private void SetStatus(string state, string detail, bool updateCheckTime)
        {
            bool changed;
            lock (_statusLock)
            {
                changed = _status.State != state;
                _status.State = state;
                _status.Detail = detail;
                if (updateCheckTime) _status.LastCheck = DateTime.Now;
            }
            if (changed && state != "LoggingIn" && _lastLoggedState != state)
            {
                _lastLoggedState = state;
                _log.Write("MONITOR", "状态 -> " + state + "：" + detail);
            }
        }

        private void SetIp(string ip)
        {
            lock (_statusLock) { _status.Ip = ip; }
        }

        private void Notify(string title, string text, ToolTipIcon icon)
        {
            if (_cfg.Notify != true) return;
            _notices.Enqueue(new Notice(title, text, icon));
        }

        private void TryWifi()
        {
            if (string.IsNullOrEmpty(_cfg.Ssid)) return;
            int wifiGap = Math.Min(120, 30 * (1 + _idleLevel));
            if ((DateTime.Now - _lastWifiTry).TotalSeconds < wifiGap) return;
            _lastWifiTry = DateTime.Now;
            try
            {
                string text = RunHidden("netsh.exe", "wlan show interfaces", 4000);
                if (string.IsNullOrEmpty(text)) return;
                if (!Regex.IsMatch(text, @"(?im)^\s*(State|状态)\s*:\s*(disconnected|已断开连接|断开连接|断开)\s*$"))
                    return;

                string profiles = RunHidden("netsh.exe", "wlan show profiles", 5000);
                if (string.IsNullOrEmpty(profiles)) return;
                if (profiles.IndexOf(_cfg.Ssid, StringComparison.OrdinalIgnoreCase) < 0) return;

                RunHidden("netsh.exe", "wlan connect name=\"" + _cfg.Ssid + "\"", 5000);
                _log.Write("MONITOR", "无线网卡处于断开状态，已请求连接 WiFi：" + _cfg.Ssid);
            }
            catch { }
        }

        private static string RunHidden(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
                catch { }
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    return output;
                }
            }
            catch { return null; }
        }
    }
}
