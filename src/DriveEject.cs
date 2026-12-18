using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AfmEst
{
    /// <summary>
    /// U 盘 / 移动硬盘的“弹出”。走系统的卷控制通道：
    /// 锁定卷 → 允许介质移除 → 弹出介质，和资源管理器的“弹出”是同一套机制。
    /// 盘上还有文件被占用时系统会拒绝锁定，这里把原因说清楚，而不是只弹一句失败。
    /// </summary>
    public static class DriveEject
    {
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 0x00000001;
        const uint FILE_SHARE_WRITE = 0x00000002;
        const uint OPEN_EXISTING = 3;
        const uint FSCTL_LOCK_VOLUME = 0x00090018;
        const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
        const uint IOCTL_STORAGE_MEDIA_REMOVAL = 0x002D4804;
        const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;
        const int ERROR_ACCESS_DENIED = 5;
        const int ERROR_SHARING_VIOLATION = 32;
        const int ERROR_LOCK_VIOLATION = 33;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFileW(string fileName, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr handle, uint code, byte[] inBuffer, uint inSize,
            byte[] outBuffer, uint outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        static readonly IntPtr Invalid = new IntPtr(-1);

        /// <summary>该盘是不是可移动介质（U 盘、存储卡、数码设备）。</summary>
        public static bool IsRemovable(string root)
        {
            try
            {
                string r = Normalize(root);
                if (r == null) return false;
                return new DriveInfo(r).DriveType == DriveType.Removable
                    || new DriveInfo(r).DriveType == DriveType.CDRom;
            }
            catch { return false; }
        }

        /// <summary>当前插着、可弹出的盘符（用于菜单显示哪几个盘可以弹出）。</summary>
        public static List<string> RemovableRoots()
        {
            var list = new List<string>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Removable) continue;
                        if (!d.IsReady) continue;
                        list.Add(d.Name);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        /// <summary>“E:\” → “E:”，只认盘符根；其它路径返回 null。</summary>
        static string Normalize(string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            try
            {
                string full = Path.GetFullPath(root);
                string r = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(r)) return null;
                if (!string.Equals(full.TrimEnd('\\'), r.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
                if (r.Length < 2) return null;
                return r.TrimEnd('\\');
            }
            catch { return null; }
        }

        /// <summary>弹出指定磁盘。成功返回 true；失败时 message 里写明原因与建议。</summary>
        public static bool Eject(string root, out string message)
        {
            message = "";
            string letter = Normalize(root);
            if (letter == null) { message = "只有磁盘根（例如 E:）可以弹出。"; return false; }

            // 固定磁盘（本地盘、被识别成固定盘的移动硬盘）一律不强行卸下：
            // 卸下系统盘会让正在运行的系统直接不可用，代价远大于“没弹出来”。
            DriveType type;
            try { type = new DriveInfo(letter + "\\").DriveType; }
            catch { type = DriveType.Unknown; }
            if (type == DriveType.Fixed || type == DriveType.Network)
            {
                message = letter + " 被系统识别为" + (type == DriveType.Fixed ? "固定磁盘" : "网络驱动器") + "，"
                          + "强行卸下风险太大（系统盘会被直接拔掉），所以本程序不对它执行弹出。\n\n"
                          + "如果这其实是移动硬盘，请先关掉占用它的程序，再用任务栏的「安全删除硬件」或资源管理器里的「弹出」。";
                return false;
            }

            string volume = @"\\.\" + letter;
            IntPtr h = CreateFileW(volume, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

            if (h == Invalid || h == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                message = ExplainOpenError(err, letter);
                return false;
            }

            try
            {
                // 1) 锁定卷：盘上还有程序/文件占着时这一步会被系统拒绝，这是最常见的失败点
                bool locked = false;
                uint ret;
                for (int i = 0; i < 3 && !locked; i++)
                {
                    locked = DeviceIoControl(h, FSCTL_LOCK_VOLUME, null, 0, null, 0, out ret, IntPtr.Zero);
                    if (!locked) Thread.Sleep(300);
                }
                if (!locked)
                {
                    int err = Marshal.GetLastWin32Error();
                    message = "这个盘上还有文件被占用，系统不让锁定，所以没弹出来。\n\n"
                              + "请先关掉正在读取它的程序（播放器、预览、编辑器、资源管理器窗口），"
                              + "并确认两侧窗格都没有停在这个盘里，再试一次。"
                              + (err != 0 ? "\n（系统返回：" + err + "）" : "");
                    return false;
                }

                // 2) 允许移除介质（PREVENT_MEDIA_REMOVAL = 0）
                byte[] allow = new byte[] { 0 };
                DeviceIoControl(h, IOCTL_STORAGE_MEDIA_REMOVAL, allow, 1, null, 0, out ret, IntPtr.Zero);

                // 3) 让卷卸下并弹出介质
                DeviceIoControl(h, FSCTL_DISMOUNT_VOLUME, null, 0, null, 0, out ret, IntPtr.Zero);
                bool ejected = DeviceIoControl(h, IOCTL_STORAGE_EJECT_MEDIA, null, 0, null, 0, out ret, IntPtr.Zero);
                if (!ejected)
                {
                    int err = Marshal.GetLastWin32Error();
                    message = "卷已卸下，但这个设备不支持电动弹出（常见于读卡器、部分移动硬盘）。\n"
                              + "现在可以安全拔线了。" + (err != 0 ? "\n（系统返回：" + err + "）" : "");
                    return true;   // 已卸载，物理上可安全拔出，按成功处理
                }

                message = "已弹出 " + letter + "，现在可以安全拔出。";
                return true;
            }
            catch (Exception ex)
            {
                message = "弹出失败：" + ex.Message;
                return false;
            }
            finally
            {
                try { CloseHandle(h); } catch { }
            }
        }

        static string ExplainOpenError(int err, string letter)
        {
            if (err == ERROR_ACCESS_DENIED || err == ERROR_SHARING_VIOLATION || err == ERROR_LOCK_VIOLATION)
                return "打不开 " + letter + " 这个卷：盘上还有文件正在被使用。\n\n"
                       + "请先关闭占用它的程序，并让两侧窗格离开这个盘，然后再弹出。";
            return "打不开 " + letter + " 这个卷（系统返回：" + err + "）。\n"
                   + "可能它不是可移动磁盘，或已经被拔掉了。";
        }
    }
}
