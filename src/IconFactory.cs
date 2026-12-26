using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WxxyClient
{
    /// <summary>
    /// 内嵌应用图标与头像资源：app.ico 用于窗口/exe 图标，avatar.png 用于托盘状态图标合成。
    /// </summary>
    internal static class AppIcon
    {
        private static Icon _appIcon;
        private static Bitmap _avatar;

        public static Icon GetAppIcon()
        {
            if (_appIcon == null)
            {
                try
                {
                    // exe 已嵌入 /win32icon 多尺寸 app.ico，这里直接取关联图标，避免把 ico 再作为资源嵌一份
                    string exe = Application.ExecutablePath;
                    if (!string.IsNullOrEmpty(exe)) _appIcon = Icon.ExtractAssociatedIcon(exe);
                }
                catch { }
                if (_appIcon == null) _appIcon = SystemIcons.Application;
            }
            return _appIcon;
        }

        public static Bitmap GetAvatar()
        {
            if (_avatar == null)
            {
                try
                {
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("WxxyClient.avatar.png"))
                    {
                        if (s != null)
                        {
                            using (Image img = Image.FromStream(s))
                            {
                                _avatar = new Bitmap(img);
                            }
                        }
                    }
                }
                catch { }
            }
            return _avatar;
        }
    }

    public static class IconFactory
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon Create(Color color)
        {
            const int size = 48;
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                Bitmap avatar = AppIcon.GetAvatar();
                if (avatar != null)
                {
                    g.DrawImage(avatar, new Rectangle(0, 0, size, size));
                }
                else
                {
                    // 资源缺失时退回旧的 W 圆标，保证托盘仍可用
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, 2, 2, size - 4, size - 4);
                    using (Pen p = new Pen(Color.White, 3.0f)) g.DrawEllipse(p, 4, 4, size - 8, size - 8);
                    using (Font f = new Font("Segoe UI", 20.0f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString("W", f, Brushes.White, new RectangleF(0, 2, size, size - 4), sf);
                    }
                }

                // 右下角状态角标：白色外框 + 状态色内块，保留在线/需登录/异常/暂停的辨识度
                using (SolidBrush wb = new SolidBrush(Color.White))
                using (SolidBrush cb = new SolidBrush(color))
                {
                    g.FillRectangle(wb, size - 26, size - 26, 24, 24);
                    g.FillRectangle(cb, size - 23, size - 23, 18, 18);
                }
            }
            IntPtr h = bmp.GetHicon();
            bmp.Dispose();
            try
            {
                // Icon.FromHandle 不拥有句柄；克隆一份独立副本后立即释放原始句柄，避免 GDI 句柄泄漏
                using (Icon tmp = Icon.FromHandle(h))
                {
                    return (Icon)tmp.Clone();
                }
            }
            finally
            {
                DestroyIcon(h);
            }
        }
    }
}