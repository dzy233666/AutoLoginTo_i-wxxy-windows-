using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace WxxyClient
{
    internal static class Program
    {
        private const string MutexName = "Local\\WxxyClient.SingleInstance";
        private const string ShowEventName = "Local\\WxxyClient.ShowSettings";

        [STAThread]
        private static void Main(string[] args)
        {
            bool trayOnly = false;
            bool forceShow = false;
            string mode = "";

            foreach (string a in args)
            {
                if (a == "--tray") trayOnly = true;
                else if (a == "--show") forceShow = true;
                else if (a == "--install-task") mode = "install";
                else if (a == "--uninstall-task") mode = "uninstall";
                else if (a == "--login-once") mode = "login";
            }

            if (mode == "install")
            {
                Environment.Exit(TaskHelper.Install() ? 0 : 1);
                return;
            }
            if (mode == "uninstall")
            {
                Environment.Exit(TaskHelper.Uninstall() ? 0 : 1);
                return;
            }
            if (mode == "login")
            {
                Environment.Exit(LoginOnce());
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                AntdUI.Config.Mode = AntdUI.TMode.Light;
                // 极简扁平风主色为纯黑，输入框聚焦、下拉高亮等跟随黑白结构。
                AntdUI.Config.ThemeConfig = new AntdUI.IThemeConfig().Light(Color.FromArgb(0, 0, 0));
            }
            catch { }
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                TaskHelper.LogSetup("UI exception: " + e.Exception);
            };

            bool created = false;
            using (Mutex mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // 开机时 Run 项和旧的登录计划任务可能各启动一次。
                    // 第二次若仍是 --tray，只是重复自启，不能把设置窗口弹出来。
                    // 用户自己再次双击 exe（没有 --tray）时，才通知已运行的实例打开设置。
                    if (!trayOnly || forceShow) SignalExistingInstance();
                    return;
                }

                using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                {
                    AppConfig cfg = AppConfig.Load();
                    bool show = forceShow || !trayOnly;
                    using (TrayApp app = new TrayApp(cfg, showEvent, show))
                    {
                        Application.Run(app);
                    }
                }

                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        private static void SignalExistingInstance()
        {
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                    {
                        ev.Set();
                        return;
                    }
                }
                catch { Thread.Sleep(200); }
            }
        }

        private static int LoginOnce()
        {
            AppConfig cfg = AppConfig.Load();
            Logger log = new Logger(cfg.LogFile);
            log.Write("APP", "命令行登录测试开始。");
            LoginResult result = new PortalClient(cfg).Login();
            log.Write("LOGIN", "status=" + result.Status + "  ip=" + result.SourceIp + "  http=" + result.Http + "  msg=" + result.Message);
            if (result.Status == "ok" || result.Status == "online") return 0;
            if (result.Status == "unreachable") return 2;
            return 1;
        }
    }
}
