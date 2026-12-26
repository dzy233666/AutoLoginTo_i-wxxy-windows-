using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace WxxyClient
{
    [DataContract]
    public class AppConfig
    {
        [DataMember(Name = "portalHost")] public string PortalHost = "10.1.99.100";
        [DataMember(Name = "portalPort")] public int PortalPort = 801;
        [DataMember(Name = "accountId")] public string AccountId = "";
        [DataMember(Name = "operatorSuffix")] public string OperatorSuffix = "@telecom";
        [DataMember(Name = "passwordPlain")] public string PasswordPlain = "";
        [DataMember(Name = "passwordEncrypted")] public string PasswordEncrypted = "";
        [DataMember(Name = "onlineProbes")] public List<string> OnlineProbes = new List<string>();
        [DataMember(Name = "pollSeconds")] public int PollSeconds = 6;
        [DataMember(Name = "fastPollSeconds")] public int FastPollSeconds = 1;
        [DataMember(Name = "trafficKbThreshold")] public int TrafficKbThreshold = 32;
        [DataMember(Name = "onlineProbeMaxSeconds")] public int OnlineProbeMaxSeconds = 60;
        [DataMember(Name = "postLoginBoostSeconds")] public int PostLoginBoostSeconds = 120;
        [DataMember(Name = "retryBaseSeconds")] public int RetryBaseSeconds = 5;
        [DataMember(Name = "retryMaxSeconds")] public int RetryMaxSeconds = 60;
        [DataMember(Name = "portalTimeoutMs")] public int PortalTimeoutMs = 600;
        [DataMember(Name = "probeTimeoutMs")] public int ProbeTimeoutMs = 800;
        [DataMember(Name = "verifyTimeoutSeconds")] public int VerifyTimeoutSeconds = 8;
        [DataMember(Name = "autoConnectWifi")] public bool? AutoConnectWifi = true;
        [DataMember(Name = "notify")] public bool? Notify = true;
        [DataMember(Name = "logFile")] public string LogFile = "";
        [DataMember(Name = "ssid")] public string Ssid = "i-wxxy";

        [IgnoreDataMember] public string ConfigPath = "";

        public static AppConfig Load()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string path = Path.Combine(dir, "config.json");
            AppConfig cfg = null;
            try
            {
                if (File.Exists(path))
                {
                    // 先按 UTF-8 读成字符串：PowerShell 生成的 config.json 带 BOM，
                    // 直接交给 DataContractJsonSerializer 可能解析失败。
                    string json = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
                    using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppConfig));
                        cfg = (AppConfig)ser.ReadObject(ms);
                    }
                }
            }
            catch (Exception ex)
            {
                cfg = null;
                TaskHelper.LogSetup("config.json 解析失败，已使用默认配置：" + ex.Message);
            }

            if (cfg == null) cfg = new AppConfig();
            cfg.ConfigPath = path;
            cfg.Normalize(dir);
            cfg.MigratePlainPassword();
            return cfg;
        }

        // 旧配置里若残留明文密码：转成 DPAPI 加密保存，并清空明文。
        private void MigratePlainPassword()
        {
            if (string.IsNullOrEmpty(PasswordPlain)) return;
            try
            {
                if (string.IsNullOrEmpty(PasswordEncrypted))
                {
                    string enc = Dpapi.Protect(PasswordPlain);
                    if (string.IsNullOrEmpty(enc)) return;
                    PasswordEncrypted = enc;
                }
                PasswordPlain = "";
                Save();
                TaskHelper.LogSetup("已将 config.json 中的明文密码迁移为 DPAPI 加密存储。");
            }
            catch (Exception ex)
            {
                TaskHelper.LogSetup("明文密码迁移失败：" + ex.Message);
            }
        }

        // 日志中展示学号时脱敏：保留前 3 位和后 2 位，中间用 **** 代替。
        public static string MaskAccount(string account)
        {
            if (string.IsNullOrEmpty(account)) return "";
            account = account.Trim();
            if (account.Length <= 5) return new string('*', account.Length);
            return account.Substring(0, 3) + "****" + account.Substring(account.Length - 2);
        }

        public void Normalize(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrEmpty(PortalHost)) PortalHost = "10.1.99.100";
            if (PortalPort <= 0) PortalPort = 801;
            if (string.IsNullOrEmpty(AccountId)) AccountId = "";
            if (OperatorSuffix == null) OperatorSuffix = "";
            if (PasswordPlain == null) PasswordPlain = "";
            if (PasswordEncrypted == null) PasswordEncrypted = "";
            if (OnlineProbes == null || OnlineProbes.Count == 0)
            {
                OnlineProbes = new List<string>();
                OnlineProbes.Add("223.5.5.5:443");
                OnlineProbes.Add("119.29.29.29:443");
            }
            if (PollSeconds < 3) PollSeconds = 3;
            if (FastPollSeconds < 1) FastPollSeconds = 1;
            if (TrafficKbThreshold < 0) TrafficKbThreshold = 0;
            if (OnlineProbeMaxSeconds < 10) OnlineProbeMaxSeconds = 10;
            if (PostLoginBoostSeconds < 0) PostLoginBoostSeconds = 0;
            if (RetryBaseSeconds < 1) RetryBaseSeconds = 1;
            if (RetryMaxSeconds < RetryBaseSeconds) RetryMaxSeconds = RetryBaseSeconds;
            if (PortalTimeoutMs < 200) PortalTimeoutMs = 200;
            if (PortalTimeoutMs > 5000) PortalTimeoutMs = 5000;
            if (ProbeTimeoutMs < 300) ProbeTimeoutMs = 300;
            if (ProbeTimeoutMs > 5000) ProbeTimeoutMs = 5000;
            if (VerifyTimeoutSeconds < 2) VerifyTimeoutSeconds = 2;
            if (!AutoConnectWifi.HasValue) AutoConnectWifi = true;
            if (!Notify.HasValue) Notify = true;
            if (string.IsNullOrEmpty(LogFile)) LogFile = Path.Combine(baseDir, "wxxy-login.log");
            if (string.IsNullOrEmpty(Ssid)) Ssid = "i-wxxy";
            if (string.IsNullOrEmpty(ConfigPath)) ConfigPath = Path.Combine(baseDir, "config.json");
        }

        public void Save()
        {
            Normalize(null);
            string dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppConfig));
            using (FileStream fs = new FileStream(ConfigPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ser.WriteObject(fs, this);
            }
        }

        public AppConfig Copy()
        {
            AppConfig c = new AppConfig();
            c.PortalHost = PortalHost;
            c.PortalPort = PortalPort;
            c.AccountId = AccountId;
            c.OperatorSuffix = OperatorSuffix;
            c.PasswordPlain = PasswordPlain;
            c.PasswordEncrypted = PasswordEncrypted;
            c.OnlineProbes = new List<string>(OnlineProbes);
            c.PollSeconds = PollSeconds;
            c.FastPollSeconds = FastPollSeconds;
            c.TrafficKbThreshold = TrafficKbThreshold;
            c.OnlineProbeMaxSeconds = OnlineProbeMaxSeconds;
            c.PostLoginBoostSeconds = PostLoginBoostSeconds;
            c.RetryBaseSeconds = RetryBaseSeconds;
            c.RetryMaxSeconds = RetryMaxSeconds;
            c.PortalTimeoutMs = PortalTimeoutMs;
            c.ProbeTimeoutMs = ProbeTimeoutMs;
            c.VerifyTimeoutSeconds = VerifyTimeoutSeconds;
            c.AutoConnectWifi = AutoConnectWifi;
            c.Notify = Notify;
            c.LogFile = LogFile;
            c.Ssid = Ssid;
            c.ConfigPath = ConfigPath;
            return c;
        }

        // 返回明文密码；失败返回 null。兼容 PowerShell ConvertFrom-SecureString 生成的 DPAPI 串。
        public string GetPassword()
        {
            if (!string.IsNullOrEmpty(PasswordPlain)) return PasswordPlain;
            if (!string.IsNullOrEmpty(PasswordEncrypted)) return Dpapi.Unprotect(PasswordEncrypted);
            return null;
        }

        public void SetPassword(string password)
        {
            PasswordPlain = "";
            PasswordEncrypted = Dpapi.Protect(password);
        }

        [IgnoreDataMember]
        public bool HasUsableCredentials
        {
            get
            {
                if (string.IsNullOrEmpty(AccountId)) return false;
                return !string.IsNullOrEmpty(GetPassword());
            }
        }
    }

    public static class Dpapi
    {
        public static string Protect(string plain)
        {
            byte[] data = Encoding.Unicode.GetBytes(plain);
            byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            return ToHex(enc);
        }

        public static string Unprotect(string hex)
        {
            try
            {
                byte[] enc = FromHex(hex);
                byte[] data = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.Unicode.GetString(data);
            }
            catch { return null; }
        }

        private static string ToHex(byte[] data)
        {
            StringBuilder sb = new StringBuilder(data.Length * 2);
            for (int i = 0; i < data.Length; i++) sb.Append(data[i].ToString("x2"));
            return sb.ToString();
        }

        private static byte[] FromHex(string hex)
        {
            if (string.IsNullOrEmpty(hex) || (hex.Length % 2) != 0) throw new FormatException("bad hex");
            byte[] data = new byte[hex.Length / 2];
            for (int i = 0; i < data.Length; i++)
                data[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return data;
        }
    }
}
