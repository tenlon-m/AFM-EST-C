using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    // 通过 Windows 重启管理器（Restart Manager）查询“谁占用了这个文件”，并可结束占用进程
    public static class FileLock
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        const int RmRebootReasonNone = 0;
        const int CCH_RM_MAX_APP_NAME = 255;
        const int CCH_RM_MAX_SVC_NAME = 63;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
            public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
            public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);
        [DllImport("rstrtmgr.dll")]
        static extern int RmEndSession(uint pSessionHandle);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
            uint nApplications, [In] RM_UNIQUE_PROCESS[] rgApplications, uint nServices, string[] rgsServiceNames);
        [DllImport("rstrtmgr.dll")]
        static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
            [In, Out] RM_PROCESS_INFO[] rgAffectedApps, ref uint lpdwRebootReasons);

        public class Holder
        {
            public int Pid;
            public string Name;
            public string Path;
            public override string ToString() { return Name + "  (PID " + Pid + ")"; }
        }

        // 返回占用这些路径的进程（去重）
        public static List<Holder> Who(string[] paths)
        {
            var result = new List<Holder>();
            if (paths == null || paths.Length == 0) return result;
            uint session;
            var key = new StringBuilder(512);
            if (RmStartSession(out session, 0, key) != 0) return result;
            try
            {
                var files = paths;
                if (RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null) != 0) return result;
                uint needed = 0, count = 0, reasons = 0;
                int r = RmGetList(session, out needed, ref count, null, ref reasons);
                if (r == 234 || needed > 0)
                {
                    count = needed;
                    var arr = new RM_PROCESS_INFO[count];
                    r = RmGetList(session, out needed, ref count, arr, ref reasons);
                    if (r == 0)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            int pid = arr[i].Process.dwProcessId;
                            if (pid == Process.GetCurrentProcess().Id) continue;
                            if (result.Exists(x => x.Pid == pid)) continue;
                            var h = new Holder { Pid = pid, Name = arr[i].strAppName };
                            try { h.Path = Process.GetProcessById(pid).MainModule.FileName; }
                            catch { h.Path = ""; }
                            result.Add(h);
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("查询文件占用失败: " + ex.Message); }
            finally { RmEndSession(session); }
            return result;
        }

        // 真的被别的进程以写/删方式占着吗（能独占打开就说明没被锁）
        public static bool IsBusy(string path)
        {
            try
            {
                if (Directory.Exists(path)) return false;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return false;
            }
            catch (UnauthorizedAccessException) { return true; }
            catch (IOException) { return IsReallyIOException(path); }
            catch { return false; }
        }

        static bool IsReallyIOException(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
                return false;
            }
            catch (IOException) { return true; }
            catch { return false; }
        }

        // 结束占用进程；返回成功结束的数量
        public static int Kill(List<Holder> holders)
        {
            int n = 0;
            foreach (var h in holders)
            {
                if (h.Pid <= 0) continue;
                try
                {
                    var p = Process.GetProcessById(h.Pid);
                    string name = p.ProcessName.ToLowerInvariant();
                    // 不碰系统关键进程
                    if (name == "explorer" || name == "system" || name == "idle" || name == "winlogon" || name == "csrss") continue;
                    p.Kill();
                    if (!p.WaitForExit(3000)) continue;
                    n++;
                }
                catch (Exception ex) { Log.Warn("结束进程失败 " + h.Pid + ": " + ex.Message); }
            }
            return n;
        }

        // 复制/移动前的自动解锁：返回 true 表示可以继续
        public static bool TryUnlockForWrite(IWin32Window owner, string[] paths, bool silent)
        {
            var busy = new List<string>();
            foreach (var p in paths)
            {
                try { if (File.Exists(p) && IsBusy(p)) busy.Add(p); } catch { }
            }
            if (busy.Count == 0) return true;
            var holders = Who(busy.ToArray());
            if (holders.Count == 0) return silent;
            string list = "";
            foreach (var h in holders) list += "\r\n  · " + h.Name + "  (PID " + h.Pid + ")";
            bool ok = silent || Msg.Confirm("以下文件正被其他程序占用，需要先结束占用它的进程才能继续：\r\n"
                + string.Join("\r\n", busy.ConvertAll(x => "  · " + Path.GetFileName(x)).ToArray())
                + "\r\n\r\n占用进程：" + list + "\r\n\r\n现在结束这些进程并继续吗？");
            if (!ok) return false;
            int n = Kill(holders);
            System.Threading.Thread.Sleep(350);
            Log.Info("自动解除占用，结束进程 " + n + " 个");
            return true;
        }
    }
}
