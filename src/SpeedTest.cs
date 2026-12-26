using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace WxxyClient
{
    internal class MirrorInfo
    {
        public string Name;
        public string Url;
        public MirrorInfo(string name, string url) { Name = name; Url = url; }
    }

    /// <summary>
    /// 一键测速共享状态：后台线程写入，测速窗口定时读取，避免跨线程操作控件。
    /// </summary>
    public class SpeedTestState
    {
        public const int DurationMs = 5000;
        public const long MaxBytes = 80L * 1024 * 1024;
        public const int Connections = 4;

        public volatile bool CancelRequested;
        public volatile string Stage = "probing";
        public string MirrorName = "";
        public string MirrorUrl = "";
        public string Error = "";
        public double LatencyMs = 0;
        public double Mbps = 0;
        public double MBps = 0;
        public double UsedMB = 0;
        public double Seconds = 0;
        public DateTime StartedAt = DateTime.MinValue;
        public long Bytes = 0;

        private readonly List<HttpWebRequest> _active = new List<HttpWebRequest>();

        internal void Register(HttpWebRequest req)
        {
            bool abort;
            lock (_active)
            {
                abort = CancelRequested;
                if (!abort) _active.Add(req);
            }
            if (abort) { try { req.Abort(); } catch { } }
        }

        internal void Unregister(HttpWebRequest req)
        {
            lock (_active) { _active.Remove(req); }
        }

        public void Cancel()
        {
            CancelRequested = true;
            AbortActive();
        }

        internal void AbortActive()
        {
            HttpWebRequest[] list;
            lock (_active)
            {
                list = _active.ToArray();
                _active.Clear();
            }
            foreach (HttpWebRequest r in list)
            {
                try { r.Abort(); } catch { }
            }
        }
    }

    internal static class SpeedTester
    {
        private static readonly MirrorInfo[] Mirrors = new MirrorInfo[]
        {
            new MirrorInfo("南京大学镜像", "https://mirrors.nju.edu.cn/ubuntu-releases/22.04/ubuntu-22.04.5-desktop-amd64.iso"),
            new MirrorInfo("华为云镜像", "https://repo.huaweicloud.com/ubuntu-releases/22.04/ubuntu-22.04.5-desktop-amd64.iso"),
            new MirrorInfo("清华大学镜像", "https://mirrors.tuna.tsinghua.edu.cn/ubuntu-releases/22.04/ubuntu-22.04.5-desktop-amd64.iso")
        };

        private class ProbeResult
        {
            public MirrorInfo Mirror;
            public double Speed;
            public double LatencyMs;
            public bool Ok;
        }

        public static void Run(SpeedTestState state)
        {
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                state.Stage = "probing";

                // 并行探测三个镜像（各 512 KB），选速度最快的作为测速节点
                ProbeResult[] results = new ProbeResult[Mirrors.Length];
                Thread[] probes = new Thread[Mirrors.Length];
                for (int i = 0; i < Mirrors.Length; i++)
                {
                    int idx = i;
                    probes[i] = new Thread(delegate() { results[idx] = Probe(Mirrors[idx], state); });
                    probes[i].IsBackground = true;
                    probes[i].Start();
                }
                for (int i = 0; i < probes.Length; i++) probes[i].Join(4500);
                // 只中止仍在超时等待的探测连接，已完成的结果保留；避免探测流量混入随后的测速
                state.AbortActive();
                for (int i = 0; i < probes.Length; i++)
                {
                    if (probes[i].IsAlive) probes[i].Join(300);
                }

                if (state.CancelRequested)
                {
                    state.Error = "已取消测速";
                    state.Stage = "failed";
                    return;
                }

                ProbeResult best = null;
                for (int i = 0; i < results.Length; i++)
                {
                    if (results[i] != null && results[i].Ok && (best == null || results[i].Speed > best.Speed))
                        best = results[i];
                }
                if (best == null)
                {
                    state.Error = "无法连接测速节点，请检查网络是否可用";
                    state.Stage = "failed";
                    return;
                }

                state.MirrorName = best.Mirror.Name;
                state.MirrorUrl = best.Mirror.Url;
                state.LatencyMs = best.LatencyMs;
                state.Stage = "testing";
                // HttpWebRequest 默认每主机只并发 2 条连接，需放开到 4 条才能跑满带宽
                try
                {
                    ServicePoint sp = ServicePointManager.FindServicePoint(new Uri(best.Mirror.Url));
                    if (sp.ConnectionLimit < SpeedTestState.Connections) sp.ConnectionLimit = SpeedTestState.Connections;
                }
                catch { }
                Interlocked.Exchange(ref state.Bytes, 0);
                Stopwatch sw = Stopwatch.StartNew();
                state.StartedAt = DateTime.Now;

                // 4 条并发连接下载不同区间，尽量跑满带宽
                Thread[] workers = new Thread[SpeedTestState.Connections];
                for (int i = 0; i < workers.Length; i++)
                {
                    int idx = i;
                    long start = (long)idx * 100L * 1024 * 1024;
                    long end = start + 200L * 1024 * 1024 - 1;
                    workers[i] = new Thread(delegate() { DownloadRange(best.Mirror.Url, start, end, state, sw); });
                    workers[i].IsBackground = true;
                    workers[i].Start();
                }

                // 到达时长后中止仍在阻塞的读取
                using (new System.Threading.Timer(delegate(object o) { state.AbortActive(); }, null,
                    SpeedTestState.DurationMs + 50, Timeout.Infinite))
                {
                    DateTime joinDeadline = DateTime.UtcNow.AddMilliseconds(7500);
                    for (int i = 0; i < workers.Length; i++)
                    {
                        int remain = (int)(joinDeadline - DateTime.UtcNow).TotalMilliseconds;
                        if (remain > 0) workers[i].Join(remain);
                    }
                }
                state.AbortActive();

                if (state.CancelRequested)
                {
                    state.Error = "已取消测速";
                    state.Stage = "failed";
                    return;
                }

                long bytes = Interlocked.Read(ref state.Bytes);
                double sec = Math.Min(sw.Elapsed.TotalSeconds, SpeedTestState.DurationMs / 1000.0);
                if (sec < 0.15) sec = 0.15;
                if (bytes < 200 * 1024)
                {
                    state.Error = "下载数据过少，网络可能不稳定";
                    state.Stage = "failed";
                    return;
                }
                state.Seconds = sec;
                state.MBps = bytes / sec / 1048576.0;
                state.Mbps = bytes * 8.0 / sec / 1000000.0;
                state.UsedMB = bytes / 1048576.0;
                state.Stage = "done";
            }
            catch (Exception ex)
            {
                state.Error = "测速异常：" + ex.Message;
                state.Stage = "failed";
            }
        }

        private static ProbeResult Probe(MirrorInfo m, SpeedTestState state)
        {
            ProbeResult r = new ProbeResult();
            r.Mirror = m;
            HttpWebRequest req = null;
            HttpWebResponse resp = null;
            Stream s = null;
            try
            {
                if (state.CancelRequested) return r;
                req = (HttpWebRequest)WebRequest.Create(m.Url);
                req.UserAgent = "WxxyClient/1.0";
                req.Proxy = null;
                req.Timeout = 3500;
                req.ReadWriteTimeout = 2500;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                req.AutomaticDecompression = DecompressionMethods.None;
                // Range 是受限标头，必须用 AddRange，直接写 Headers 会抛 ArgumentException
                req.AddRange(0L, 524287L);
                state.Register(req);
                if (state.CancelRequested) return r;

                Stopwatch sw = Stopwatch.StartNew();
                resp = (HttpWebResponse)req.GetResponse();
                double ttfb = sw.Elapsed.TotalMilliseconds;
                int code = (int)resp.StatusCode;
                if (code != 200 && code != 206) return r;
                s = resp.GetResponseStream();
                if (s == null) return r;

                byte[] buf = new byte[32768];
                long total = 0;
                while (sw.ElapsedMilliseconds < 2200 && total < 524288)
                {
                    if (state.CancelRequested) return r;
                    int n;
                    try { n = s.Read(buf, 0, buf.Length); }
                    catch { break; }
                    if (n <= 0) break;
                    total += n;
                }
                if (total >= 64 * 1024)
                {
                    double sec = Math.Max(sw.Elapsed.TotalSeconds, 0.01);
                    r.Speed = total / sec;
                    r.LatencyMs = ttfb;
                    r.Ok = true;
                }
                return r;
            }
            catch { return r; }
            finally
            {
                if (s != null) { try { s.Dispose(); } catch { } }
                if (resp != null) { try { resp.Close(); } catch { } }
                if (req != null) state.Unregister(req);
            }
        }

        private static void DownloadRange(string url, long start, long end, SpeedTestState state, Stopwatch sw)
        {
            HttpWebRequest req = null;
            HttpWebResponse resp = null;
            Stream s = null;
            try
            {
                req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "WxxyClient/1.0";
                req.Proxy = null;
                req.Timeout = 6000;
                req.ReadWriteTimeout = 3000;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                req.AutomaticDecompression = DecompressionMethods.None;
                req.AddRange(start, end);
                state.Register(req);
                if (state.CancelRequested) return;

                resp = (HttpWebResponse)req.GetResponse();
                int code = (int)resp.StatusCode;
                if (code != 200 && code != 206) return;
                s = resp.GetResponseStream();
                if (s == null) return;

                byte[] buf = new byte[64 * 1024];
                while (true)
                {
                    if (state.CancelRequested) break;
                    if (sw.ElapsedMilliseconds >= SpeedTestState.DurationMs) break;
                    if (Interlocked.Read(ref state.Bytes) >= SpeedTestState.MaxBytes) break;
                    int n;
                    try { n = s.Read(buf, 0, buf.Length); }
                    catch { break; }
                    if (n <= 0) break;
                    Interlocked.Add(ref state.Bytes, n);
                }
            }
            catch { }
            finally
            {
                if (s != null) { try { s.Dispose(); } catch { } }
                if (resp != null) { try { resp.Close(); } catch { } }
                if (req != null) state.Unregister(req);
            }
        }
    }

    /// <summary>
    /// 直角进度条：2px 黑描边、薄荷青填充。
    /// </summary>
    public class FlatProgressBar : Control
    {
        private double _value;

        public FlatProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double v = value;
                if (v < 0) v = 0;
                if (v > 1) v = 1;
                if (Math.Abs(v - _value) < 0.0005) return;
                _value = v;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            int bw = Math.Max(2, (int)Math.Round(2f * s));
            using (SolidBrush b = new SolidBrush(Palette.Black)) g.FillRectangle(b, ClientRectangle);
            if (Width > bw * 2 && Height > bw * 2)
            {
                using (SolidBrush b = new SolidBrush(Palette.White))
                    g.FillRectangle(b, bw, bw, Width - bw * 2, Height - bw * 2);
                int innerW = Width - bw * 2;
                int fillW = (int)Math.Round(innerW * _value);
                if (fillW > 0)
                {
                    using (SolidBrush b = new SolidBrush(Palette.Mint))
                        g.FillRectangle(b, bw, bw, fillW, Height - bw * 2);
                }
            }
        }
    }
}