using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AfmEst
{
    // 回收站 / 网络 / 控制面板：没有普通文件系统路径，用 Shell.Application 命名空间做只读浏览
    public static class ShellNamespace
    {
        public const string Recycle = "::recycle";
        public const string Network = "::network";
        public const string ControlPanel = "::controlpanel";

        public static bool IsShellPath(string path)
        {
            return string.Equals(path, Recycle, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, Network, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, ControlPanel, StringComparison.OrdinalIgnoreCase);
        }

        public static string TitleOf(string path)
        {
            if (string.Equals(path, Recycle, StringComparison.OrdinalIgnoreCase)) return "回收站";
            if (string.Equals(path, Network, StringComparison.OrdinalIgnoreCase)) return "网络";
            if (string.Equals(path, ControlPanel, StringComparison.OrdinalIgnoreCase)) return "控制面板";
            return path;
        }

        public static int SsfOf(string path)
        {
            if (string.Equals(path, Recycle, StringComparison.OrdinalIgnoreCase)) return 10;          // SSF_BITBUCKET
            if (string.Equals(path, Network, StringComparison.OrdinalIgnoreCase)) return 18;         // SSF_NETWORK
            if (string.Equals(path, ControlPanel, StringComparison.OrdinalIgnoreCase)) return 3;     // SSF_CONTROLPANEL
            return 0;
        }

        static object CreateShell()
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return null;
            return Activator.CreateInstance(t);
        }

        static object Invoke(object o, string name, object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }
            catch { return null; }
        }

        static object Prop(object o, string name)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
            catch { return null; }
        }

        static string Str(object o, string name)
        {
            object v = Prop(o, name);
            return v == null ? "" : Convert.ToString(v, CultureInfo.CurrentCulture);
        }

        static bool Bool(object o, string name)
        {
            object v = Prop(o, name);
            if (v == null) return false;
            try { return Convert.ToBoolean(v); } catch { return false; }
        }

        static long Long(object o, string name)
        {
            object v = Prop(o, name);
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.CurrentCulture); } catch { return 0; }
        }

        static object FolderOf(object shell, string path)
        {
            if (shell == null) return null;
            return Invoke(shell, "Namespace", new object[] { SsfOf(path) });
        }

        public static List<FileItem> List(string path)
        {
            var list = new List<FileItem>();
            object shell = null;
            try
            {
                shell = CreateShell();
                object folder = FolderOf(shell, path);
                if (folder == null) return list;
                object items = Invoke(folder, "Items", null);
                if (items == null) return list;
                int count = 0;
                try { count = Convert.ToInt32(Prop(items, "Count")); } catch { }
                if (count > 20000) count = 20000;
                for (int i = 0; i < count; i++)
                {
                    object item = Invoke(items, "Item", new object[] { i });
                    if (item == null) continue;
                    var f = new FileItem();
                    f.Name = Str(item, "Name");
                    f.FullPath = Str(item, "Path");
                    f.IsDir = Bool(item, "IsFolder");
                    f.Size = f.IsDir ? 0 : Long(item, "Size");
                    f.TypeName = Str(item, "Type");
                    if (string.IsNullOrEmpty(f.TypeName)) f.TypeName = f.IsDir ? "文件夹" : "文件";
                    string mod = Str(item, "ModifyDate");
                    DateTime dt;
                    if (!string.IsNullOrEmpty(mod) && DateTime.TryParse(mod, out dt)) f.Modified = dt;
                    else f.Modified = DateTime.MinValue;
                    // 回收站里的项 Path 常为空或指向 $Recycle.Bin，图标统一用“已删除”风格
                    if (string.IsNullOrEmpty(f.TypeName)) f.TypeName = "项目";
                    list.Add(f);
                }
            }
            catch (Exception ex) { Log.Warn("枚举 shell 位置失败 " + path + ": " + ex.Message); }
            return list;
        }

        // 诊断用：某条目在命名空间里能找到几个动词（-1 = 没找到）
        public static int VerbCount(string shellPath, string itemPath, string itemName)
        {
            try
            {
                object shell = CreateShell();
                object folder = FolderOf(shell, shellPath);
                if (folder == null) return -1;
                object items = Invoke(folder, "Items", null);
                int count = 0;
                try { count = Convert.ToInt32(Prop(items, "Count")); } catch { }
                for (int i = 0; i < count; i++)
                {
                    object it = Invoke(items, "Item", new object[] { i });
                    if (it == null) continue;
                    string ip = Str(it, "Path");
                    string nm = Str(it, "Name");
                    bool byPath = !string.IsNullOrEmpty(itemPath) && string.Equals(ip, itemPath, StringComparison.OrdinalIgnoreCase);
                    if (!byPath && !(string.IsNullOrEmpty(itemPath) && string.Equals(nm, itemName, StringComparison.Ordinal))) continue;
                    object verbs = Invoke(it, "Verbs", null);
                    if (verbs == null) return 0;
                    try { return Convert.ToInt32(Prop(verbs, "Count")); } catch { return 0; }
                }
                return -1;
            }
            catch { return -1; }
        }

        // 打开某个条目的默认动词（回收站还原、网络位置、控制面板小程序都适用）
        // 直接在命名空间里找到该 FolderItem，再执行它的第一个动词（等价于资源管理器里双击）
        public static bool OpenItem(string shellPath, string itemPath, string itemName)
        {
            object shell = null;
            try
            {
                shell = CreateShell();
                object folder = FolderOf(shell, shellPath);
                if (folder == null) return false;
                object items = Invoke(folder, "Items", null);
                if (items == null) return false;
                int count = 0;
                try { count = Convert.ToInt32(Prop(items, "Count")); } catch { }
                object hit = null;
                for (int i = 0; i < count; i++)
                {
                    object it = Invoke(items, "Item", new object[] { i });
                    if (it == null) continue;
                    string ip = Str(it, "Path");
                    string nm = Str(it, "Name");
                    bool byPath = !string.IsNullOrEmpty(itemPath) && string.Equals(ip, itemPath, StringComparison.OrdinalIgnoreCase);
                    bool byName = string.IsNullOrEmpty(itemPath) && string.Equals(nm, itemName, StringComparison.Ordinal);
                    if (byPath || byName) { hit = it; break; }
                }
                if (hit == null && !string.IsNullOrEmpty(itemPath))
                {
                    hit = Invoke(folder, "ParseName", new object[] { itemPath.TrimStart('\\') });
                }
                if (hit == null) return false;

                object verbs = Invoke(hit, "Verbs", null);
                object v0 = verbs == null ? null : Invoke(verbs, "Item", new object[] { 0 });
                if (v0 != null)
                {
                    Invoke(v0, "DoIt", null);
                    return true;
                }
                Invoke(hit, "InvokeVerb", new object[] { "Open" });
                return true;
            }
            catch (Exception ex) { Log.Warn("打开 shell 项失败 " + itemName + ": " + ex.Message); return false; }
        }

        public static bool OpenByName(string shellPath, string itemName)
        {
            try
            {
                object shell = CreateShell();
                object folder = FolderOf(shell, shellPath);
                if (folder == null) return false;
                object item = Invoke(folder, "ParseName", new object[] { itemName });
                if (item == null) return false;
                Invoke(item, "InvokeVerb", new object[] { "" });   // "" = 默认动词
                return true;
            }
            catch (Exception ex) { Log.Warn("打开 shell 项失败: " + ex.Message); return false; }
        }

        // 清空回收站（系统 API，不弹系统确认框，确认由界面负责）
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        public static bool EmptyRecycleBin(IntPtr owner)
        {
            try
            {
                const uint NOCONFIRMATION = 0x1, NOPROGRESSUI = 0x2, NOSOUND = 0x4;
                int hr = SHEmptyRecycleBin(owner, null, NOCONFIRMATION | NOPROGRESSUI | NOSOUND);
                return hr == 0;
            }
            catch (Exception ex) { Log.Warn("清空回收站失败: " + ex.Message); return false; }
        }

        // 回收站条目数量（菜单上显示用；取不到返回 -1）
        public static int RecycleCount()
        {
            try { return List(Recycle).Count; }
            catch { return -1; }
        }
    }
}
