using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WxxyClient
{
    /// <summary>
    /// 关闭界面（设置窗口 / 测速窗口）后归还工作集，降低常驻托盘的常驻内存。
    /// </summary>
    internal static class MemoryTrim
    {
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

        [DllImport("psapi.dll")]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        public static void Run()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
                using (Process p = Process.GetCurrentProcess())
                {
                    try { EmptyWorkingSet(p.Handle); } catch { }
                    try { SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1)); } catch { }
                }
            }
            catch { }
        }
    }
}
