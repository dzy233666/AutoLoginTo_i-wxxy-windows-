using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WxxyClient
{
    public class LoginResult
    {
        public string Status = "error";
        public string Message = "";
        public string SourceIp = "";
        public int Http = 0;
        public string Sample = "";
    }

    public class PortalClient
    {
        private readonly AppConfig _cfg;

        public PortalClient(AppConfig cfg) { _cfg = cfg; }

        public LoginResult Login()
        {
            LoginResult result = new LoginResult();
            string password = null;
            try { password = _cfg.GetPassword(); } catch { password = null; }

            if (string.IsNullOrEmpty(_cfg.AccountId))
            {
                result.Message = "缺少学号：请在设置里填写。";
                return result;
            }
            if (string.IsNullOrEmpty(password))
            {
                result.Message = "缺少密码：请在设置里填写。";
                return result;
            }

            IPAddress src = Net.GetSourceIp(_cfg.PortalHost, _cfg.PortalPort, 2000);
            if (src == null)
            {
                result.Status = "unreachable";
                result.Message = "无法连接认证服务器 " + _cfg.PortalHost + ":" + _cfg.PortalPort + "（当前可能不在校园网内，或地址未就绪）。";
                return result;
            }
            result.SourceIp = src.ToString();

            // 代理 / VPN 的 TUN 虚拟网卡（常见 198.18.0.0/15）接管了到认证服务器的路由：
            // 此时登录请求不会真正到达校园网，反复尝试只会失败。
            if (Net.IsTunAddress(src))
            {
                IPAddress physical = Net.FindPhysicalIpv4(_cfg.PortalHost);
                if (physical == null || physical.GetAddressBytes()[0] != 10)
                {
                    result.Status = "proxy";
                    result.Message = "检测到代理/VPN 虚拟网卡（" + src + "），已跳过登录";
                    return result;
                }
                // 找到物理网卡上的校园网地址，改用它作为 wlan_user_ip
                result.SourceIp = physical.ToString();
            }

            string account = ",0," + _cfg.AccountId + _cfg.OperatorSuffix;
            string url = "http://" + _cfg.PortalHost + ":" + _cfg.PortalPort + "/eportal/portal/login" +
                         "?callback=dr1003&login_method=1" +
                         "&user_account=" + Uri.EscapeDataString(account) +
                         "&user_password=" + Uri.EscapeDataString(password) +
                         "&wlan_user_ip=" + Uri.EscapeDataString(result.SourceIp) +
                         "&wlan_user_ipv6=&wlan_user_mac=000000000000&wlan_ac_ip=&wlan_ac_name=" +
                         "&jsVersion=4.1.3&terminal_type=1&lang=zh-cn&v=" +
                         DateTimeOffset.Now.ToUnixTimeSeconds() + "&lang=zh";

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";
                req.Proxy = null;
                req.AllowAutoRedirect = true;

                HttpWebResponse resp = null;
                try
                {
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (WebException we)
                {
                    resp = we.Response as HttpWebResponse;
                    if (resp == null) throw;
                }

                string body = "";
                using (resp)
                {
                    result.Http = (int)resp.StatusCode;
                    using (Stream stream = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(stream, Encoding.UTF8))
                    {
                        body = sr.ReadToEnd();
                    }
                }

                result.Sample = body.Length > 200 ? body.Substring(0, 200) : body;
                string kind = Classify(body);
                if (kind == "fail")
                {
                    result.Status = "fail";
                    result.Message = "登录被拒绝，请核对账号/密码/运营商。";
                }
                else if (kind == "online")
                {
                    result.Status = "online";
                    result.Message = "服务器提示该账号已在线（视为成功）。";
                }
                else
                {
                    result.Status = "ok";
                    result.Message = "登录成功。";
                }
            }
            catch (Exception ex)
            {
                result.Status = "error";
                result.Message = "执行出错：" + ex.Message;
            }
            return result;
        }

        private static string Classify(string body)
        {
            if (body == null) return "ok";
            if (Regex.IsMatch(body, "fail|wrong|invalid|错误|密码错误|账号或密码|不存在|未开通|欠费|到期|余额不足|限制", RegexOptions.IgnoreCase))
                return "fail";
            if (Regex.IsMatch(body, "在线|重复|already", RegexOptions.IgnoreCase))
                return "online";
            return "ok";
        }
    }
}
