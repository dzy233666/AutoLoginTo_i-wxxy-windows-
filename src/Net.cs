using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace WxxyClient
{
    public static class Net
    {
        private class Probe
        {
            public TcpClient Client;
            public IAsyncResult Ar;
        }

        private static readonly object _statLock = new object();
        private static List<NetworkInterface> _ifaces = new List<NetworkInterface>();
        private static DateTime _ifacesAt = DateTime.MinValue;

        public static bool TcpOnce(string endpoint, int timeoutMs)
        {
            string host; int port;
            if (!ParseEndpoint(endpoint, out host, out port)) return false;
            return TcpOnce(host, port, timeoutMs);
        }

        public static bool TcpOnce(string host, int port, int timeoutMs)
        {
            TcpClient c = new TcpClient();
            try
            {
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return false;
                c.EndConnect(ar);
                return c.Connected;
            }
            catch { return false; }
            finally { try { c.Close(); } catch { } }
        }

        // 多个目标并发探测，任意一个连通立即返回 true。
        public static bool AnyTcp(IEnumerable<string> endpoints, int timeoutMs)
        {
            List<Probe> probes = new List<Probe>();
            foreach (string ep in endpoints)
            {
                string host; int port;
                if (!ParseEndpoint(ep, out host, out port)) continue;
                TcpClient c = new TcpClient();
                try
                {
                    IAsyncResult ar = c.BeginConnect(host, port, null, null);
                    Probe p = new Probe();
                    p.Client = c;
                    p.Ar = ar;
                    probes.Add(p);
                }
                catch { try { c.Close(); } catch { } }
            }

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            try
            {
                while (probes.Count > 0)
                {
                    int remain = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    if (remain <= 0) return false;

                    WaitHandle[] handles = new WaitHandle[probes.Count];
                    for (int i = 0; i < probes.Count; i++) handles[i] = probes[i].Ar.AsyncWaitHandle;

                    int idx = WaitHandle.WaitAny(handles, Math.Min(remain, 200));
                    if (idx == WaitHandle.WaitTimeout) continue;

                    Probe p = probes[idx];
                    probes.RemoveAt(idx);
                    try
                    {
                        p.Client.EndConnect(p.Ar);
                        if (p.Client.Connected) return true;
                    }
                    catch { }
                    finally { try { p.Client.Close(); } catch { } }
                }
            }
            finally
            {
                foreach (Probe p in probes) { try { p.Client.Close(); } catch { } }
            }
            return false;
        }

        public static IPAddress GetSourceIp(string host, int port, int timeoutMs)
        {
            TcpClient c = new TcpClient();
            try
            {
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return null;
                c.EndConnect(ar);
                if (!c.Connected) return null;
                IPEndPoint lep = c.Client.LocalEndPoint as IPEndPoint;
                if (lep == null) return null;
                if (lep.AddressFamily != AddressFamily.InterNetwork) return null;
                return lep.Address;
            }
            catch { return null; }
            finally { try { c.Close(); } catch { } }
        }

        // 198.18.0.0/15（RFC 2544 基准测试网段）常被 Clash / sing-box 等代理的 TUN 虚拟网卡占用。
        public static bool IsTunAddress(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 198 && (b[1] == 18 || b[1] == 19);
        }

        public static bool IsVirtualAdapter(NetworkInterface ni)
        {
            if (ni == null) return true;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) return true;
            string text = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            string[] keys = new string[] { "tun", "tap-", "tap ", "wintun", "wireguard", "clash", "mihomo", "sing-box", "singbox", "tailscale", "zerotier", "vpn", "virtual", "hyper-v", "vmware", "virtualbox", "loopback" };
            foreach (string k in keys)
            {
                if (text.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // 在物理网卡（有线/无线）上找一个可用的 IPv4 地址，优先返回与认证服务器同网段的地址。
        public static IPAddress FindPhysicalIpv4(string portalHost)
        {
            IPAddress portal = null;
            IPAddress.TryParse(portalHost ?? "", out portal);
            byte[] pb = portal != null && portal.AddressFamily == AddressFamily.InterNetwork ? portal.GetAddressBytes() : null;
            IPAddress fallback = null;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (IsVirtualAdapter(ni)) continue;
                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); } catch { continue; }
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        IPAddress a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = a.GetAddressBytes();
                        if (b[0] == 127 || (b[0] == 169 && b[1] == 254)) continue;
                        if (IsTunAddress(a)) continue;
                        if (pb != null)
                        {
                            int prefix = 24;
                            try { if (ua.PrefixLength > 0 && ua.PrefixLength <= 32) prefix = ua.PrefixLength; } catch { }
                            if (SameSubnet(b, pb, prefix)) return a;
                        }
                        if (fallback == null) fallback = a;
                    }
                }
            }
            catch { }
            return fallback;
        }

        private static bool SameSubnet(byte[] a, byte[] b, int prefix)
        {
            for (int i = 0; i < 4; i++)
            {
                int bits = Math.Max(0, Math.Min(8, prefix - i * 8));
                if (bits == 0) return true;
                int mask = (0xFF << (8 - bits)) & 0xFF;
                if ((a[i] & mask) != (b[i] & mask)) return false;
            }
            return true;
        }

        // 本机累计收发字节数；接口列表缓存 60 秒，读取计数器本身很快。
        public static void TrafficTotals(out long received, out long sent)
        {
            received = 0;
            sent = 0;
            DateTime now = DateTime.Now;
            lock (_statLock)
            {
                if (_ifaces.Count == 0 || (now - _ifacesAt).TotalSeconds >= 60)
                {
                    try
                    {
                        _ifaces = new List<NetworkInterface>();
                        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (ni.OperationalStatus != OperationalStatus.Up) continue;
                            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                            _ifaces.Add(ni);
                        }
                    }
                    catch { _ifaces = new List<NetworkInterface>(); }
                    _ifacesAt = now;
                }
            }

            long rx = 0;
            long tx = 0;
            List<NetworkInterface> list;
            lock (_statLock) { list = new List<NetworkInterface>(_ifaces); }
            foreach (NetworkInterface ni in list)
            {
                try
                {
                    IPv4InterfaceStatistics v4 = ni.GetIPv4Statistics();
                    rx += v4.BytesReceived;
                    tx += v4.BytesSent;
                }
                catch { }
            }
            received = rx;
            sent = tx;
        }

        public static double BytesTotal()
        {
            long rx, tx;
            TrafficTotals(out rx, out tx);
            return (double)rx + (double)tx;
        }

        public static bool ParseEndpoint(string endpoint, out string host, out int port)
        {
            host = ""; port = 0;
            if (string.IsNullOrEmpty(endpoint)) return false;
            endpoint = endpoint.Trim();
            int idx = endpoint.LastIndexOf(':');
            if (idx <= 0 || idx >= endpoint.Length - 1) return false;
            host = endpoint.Substring(0, idx).Trim();
            if (host.StartsWith("[") && host.EndsWith("]")) host = host.Substring(1, host.Length - 2);
            return int.TryParse(endpoint.Substring(idx + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;
        }
    }
}
