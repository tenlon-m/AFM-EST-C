using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    // ---------------------------------------------------------------- JSON
    public static class Json
    {
        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            object v = ParseValue(s, ref i);
            return v;
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && i + 3 < s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (c == 'f' && i + 4 < s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (c == 'n' && i + 3 < s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++; // {
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                string k = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                object v = ParseValue(s, ref i);
                d[k] = v;
            }
            return d;
        }

        static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // [
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == ']') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                list.Add(ParseValue(s, ref i));
            }
            return list;
        }

        static string ParseString(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return "";
            if (s[i] != '"') { // tolerate bare
                int st = i;
                while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
                return s.Substring(st, i - st).Trim();
            }
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 <= s.Length)
                            {
                                sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16));
                                i += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static object ParseNumber(string s, ref int i)
        {
            int st = i;
            while (i < s.Length && ("+-0123456789.eE".IndexOf(s[i]) >= 0)) i++;
            string t = s.Substring(st, i - st);
            double d;
            if (double.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }

        public static string Serialize(object o)
        {
            var sb = new StringBuilder();
            Write(sb, o);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object o)
        {
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { WriteString(sb, (string)o); return; }
            if (o is bool) { sb.Append(((bool)o) ? "true" : "false"); return; }
            if (o is int || o is long || o is double || o is float || o is decimal)
            {
                sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
                return;
            }
            var dict = o as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(e.Key));
                    sb.Append(':');
                    Write(sb, e.Value);
                }
                sb.Append('}');
                return;
            }
            var list = o as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object e in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, e);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, o.ToString());
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // helpers
        public static Dictionary<string, object> Obj(object o)
        {
            var d = o as Dictionary<string, object>;
            return d ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        public static List<object> Arr(object o)
        {
            var l = o as List<object>;
            return l ?? new List<object>();
        }

        public static string Str(object o, string def)
        {
            if (o == null) return def;
            if (o is string) return (string)o;
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        public static int Int(object o, int def)
        {
            if (o == null) return def;
            try { return Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { return def; }
        }

        public static double Dbl(object o, double def)
        {
            if (o == null) return def;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return def; }
        }

        public static bool Bool(object o, bool def)
        {
            if (o == null) return def;
            if (o is bool) return (bool)o;
            string s = Convert.ToString(o);
            return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        public static string Get(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return Str(v, def);
            return def;
        }
    }

    // ---------------------------------------------------------------- paths & config
    public static class AppPaths
    {
        public static string ExeDir;
        public static string DataDir;
        public static string ConfigFile;
        public static string LogFile;
        public static bool Portable;

        public static void Init()
        {
            ExeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string portable = Path.Combine(ExeDir, "AFM-EST-data");
            try
            {
                Directory.CreateDirectory(portable);
                string probe = Path.Combine(portable, ".probe");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                DataDir = portable;
                Portable = true;
            }
            catch
            {
                DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AFM-EST");
                Directory.CreateDirectory(DataDir);
            }
            ConfigFile = Path.Combine(DataDir, "config.json");
            LogFile = Path.Combine(DataDir, "afm-est.log");
        }
    }

    public class AiConfig
    {
        public string Provider = "ollama";
        public string BaseUrl = "http://127.0.0.1:11434/v1";
        public string ApiKey = "";
        public string Model = "";
        public double Temperature = 0.3;
        public int MaxTokens = 2048;
        public int MaxFileKB = 512;
        public int MaxTotalKB = 2048;
        public int TimeoutSec = 300;
        public bool Stream = true;
        public string SystemPrompt = "你是运行在本机的文件分析与编程助手。回答要准确、简洁，先给结论再给要点；涉及代码时使用代码块；不要编造文件中不存在的内容。";

        public AiConfig Clone()
        {
            return (AiConfig)MemberwiseClone();
        }
    }

    public static class AppConfig
    {
        public static string LeftPath = "";
        public static string RightPath = "";
        public static string Theme = "light";          // light | dark
        public static string ViewMode = "details";      // details | large | list | tile | thumb
        public static string GroupMode = "none";        // none | type | date | size
        public static bool ShowHidden = false;
        public static bool ShowFunctionPanel = true;
        public static bool ShowSecondPane = true;
        public static double SplitRatio = 0.5;
        public static double FunctionWidth = 420;
        public static float FontSize = 9f;
        public static bool ConfirmDelete = true;
        public static bool RememberPath = true;
        public static bool ShowSystemPanel = false;
        public static bool NavVisible = true;
        public static bool PreviewWrap = false;   // 预览文本/文档时是否自动换行（预览工具栏按钮记住这个选择）
        public static string LastTab = "preview";
        public static int SortColumn = 0;
        public static bool SortAsc = true;
        public static string ColumnWidths = "";
        public static string ColumnVisible = "111";   // 修改日期 / 类型 / 大小的显隐（名称列始终显示）
        // 下面几项按窗格分开保存，左右窗格互不影响
        public static string SortLeft = "0,1";        // "列,状态"：0=原序 1=正序 2=倒序
        public static string SortRight = "0,1";
        public static string ColumnsLeft = "";
        public static string ColumnsRight = "";
        public static string VisibleLeft = "111";
        public static string VisibleRight = "111";
        public static int WinX = -1, WinY = -1, WinW = 1360, WinH = 820;
        public static bool WinMaximized = false;
        public static List<string> Favorites = new List<string>();
        public static List<string> Recent = new List<string>();
        public static AiConfig Ai = new AiConfig();

        public static void ResetDefaults()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            LeftPath = home;
            RightPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Favorites.Clear();
            Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads");
        }

        public static void Load()
        {
            ResetDefaults();
            try
            {
                if (!File.Exists(AppPaths.ConfigFile)) return;
                var root = Json.Obj(Json.Parse(File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8)));
                var ui = Json.Obj(Get(root, "ui"));
                LeftPath = Json.Get(ui, "leftPath", LeftPath);
                RightPath = Json.Get(ui, "rightPath", RightPath);
                Theme = Json.Get(ui, "theme", Theme);
                ViewMode = Json.Get(ui, "viewMode", ViewMode);
                GroupMode = Json.Get(ui, "groupMode", GroupMode);
                ShowHidden = Json.Bool(Get(ui, "showHidden"), ShowHidden);
                ShowFunctionPanel = Json.Bool(Get(ui, "showFunctionPanel"), ShowFunctionPanel);
                ShowSecondPane = Json.Bool(Get(ui, "showSecondPane"), ShowSecondPane);
                SplitRatio = Json.Dbl(Get(ui, "splitRatio"), SplitRatio);
                FunctionWidth = Json.Dbl(Get(ui, "functionWidth"), FunctionWidth);
                FontSize = (float)Json.Dbl(Get(ui, "fontSize"), FontSize);
                ConfirmDelete = Json.Bool(Get(ui, "confirmDelete"), ConfirmDelete);
                RememberPath = Json.Bool(Get(ui, "rememberPath"), RememberPath);
                ShowSystemPanel = Json.Bool(Get(ui, "showSystemPanel"), ShowSystemPanel);
                NavVisible = Json.Bool(Get(ui, "navVisible"), NavVisible);
                PreviewWrap = Json.Bool(Get(ui, "previewWrap"), PreviewWrap);
                LastTab = Json.Get(ui, "lastTab", LastTab);
                SortColumn = Json.Int(Get(ui, "sortColumn"), SortColumn);
                SortAsc = Json.Bool(Get(ui, "sortAsc"), SortAsc);
                ColumnWidths = Json.Get(ui, "columnWidths", ColumnWidths);
                ColumnVisible = Json.Get(ui, "columnVisible", ColumnVisible);
                SortLeft = Json.Get(ui, "sortLeft", SortLeft);
                SortRight = Json.Get(ui, "sortRight", SortRight);
                ColumnsLeft = Json.Get(ui, "columnsLeft", ColumnsLeft);
                ColumnsRight = Json.Get(ui, "columnsRight", ColumnsRight);
                VisibleLeft = Json.Get(ui, "visibleLeft", VisibleLeft);
                VisibleRight = Json.Get(ui, "visibleRight", VisibleRight);
                if (string.IsNullOrEmpty(ColumnsLeft)) ColumnsLeft = ColumnWidths;
                if (string.IsNullOrEmpty(ColumnsRight)) ColumnsRight = ColumnWidths;
                if (string.IsNullOrEmpty(VisibleLeft) || VisibleLeft.Length < 3) VisibleLeft = ColumnVisible;
                if (string.IsNullOrEmpty(VisibleRight) || VisibleRight.Length < 3) VisibleRight = ColumnVisible;
                WinX = Json.Int(Get(ui, "winX"), WinX);
                WinY = Json.Int(Get(ui, "winY"), WinY);
                WinW = Json.Int(Get(ui, "winW"), WinW);
                WinH = Json.Int(Get(ui, "winH"), WinH);
                WinMaximized = Json.Bool(Get(ui, "winMaximized"), WinMaximized);

                var favs = Json.Arr(Get(ui, "favorites"));
                if (favs.Count > 0)
                {
                    Favorites.Clear();
                    foreach (var f in favs) Favorites.Add(Json.Str(f, ""));
                    Favorites.RemoveAll(x => string.IsNullOrEmpty(x));
                }
                var rec = Json.Arr(Get(ui, "recent"));
                Recent.Clear();
                foreach (var f in rec) Recent.Add(Json.Str(f, ""));

                var ai = Json.Obj(Get(root, "ai"));
                Ai.Provider = Json.Get(ai, "provider", Ai.Provider);
                Ai.BaseUrl = Json.Get(ai, "baseUrl", Ai.BaseUrl);
                Ai.ApiKey = Json.Get(ai, "apiKey", Ai.ApiKey);
                Ai.Model = Json.Get(ai, "model", Ai.Model);
                Ai.Temperature = Json.Dbl(Get(ai, "temperature"), Ai.Temperature);
                Ai.MaxTokens = Json.Int(Get(ai, "maxTokens"), Ai.MaxTokens);
                Ai.MaxFileKB = Json.Int(Get(ai, "maxFileKB"), Ai.MaxFileKB);
                Ai.MaxTotalKB = Json.Int(Get(ai, "maxTotalKB"), Ai.MaxTotalKB);
                Ai.TimeoutSec = Json.Int(Get(ai, "timeoutSec"), Ai.TimeoutSec);
                Ai.Stream = Json.Bool(Get(ai, "stream"), Ai.Stream);
                Ai.SystemPrompt = Json.Get(ai, "systemPrompt", Ai.SystemPrompt);
            }
            catch (Exception ex) { Log.Warn("读取配置失败: " + ex.Message); }
        }

        static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v)) return v;
            return null;
        }

        public static void Save()
        {
            try
            {
                var ui = new Dictionary<string, object>();
                ui["leftPath"] = LeftPath;
                ui["rightPath"] = RightPath;
                ui["theme"] = Theme;
                ui["viewMode"] = ViewMode;
                ui["groupMode"] = GroupMode;
                ui["showHidden"] = ShowHidden;
                ui["showFunctionPanel"] = ShowFunctionPanel;
                ui["showSecondPane"] = ShowSecondPane;
                ui["splitRatio"] = SplitRatio;
                ui["functionWidth"] = FunctionWidth;
                ui["fontSize"] = FontSize;
                ui["confirmDelete"] = ConfirmDelete;
                ui["rememberPath"] = RememberPath;
                ui["showSystemPanel"] = ShowSystemPanel;
                ui["navVisible"] = NavVisible;
                ui["previewWrap"] = PreviewWrap;
                ui["lastTab"] = LastTab;
                ui["sortColumn"] = SortColumn;
                ui["sortAsc"] = SortAsc;
                ui["columnWidths"] = ColumnWidths;
                ui["columnVisible"] = ColumnVisible;
                ui["sortLeft"] = SortLeft;
                ui["sortRight"] = SortRight;
                ui["columnsLeft"] = ColumnsLeft;
                ui["columnsRight"] = ColumnsRight;
                ui["visibleLeft"] = VisibleLeft;
                ui["visibleRight"] = VisibleRight;
                ui["winX"] = WinX;
                ui["winY"] = WinY;
                ui["winW"] = WinW;
                ui["winH"] = WinH;
                ui["winMaximized"] = WinMaximized;
                ui["favorites"] = Favorites;
                ui["recent"] = Recent.Take(20).ToList();

                var ai = new Dictionary<string, object>();
                ai["provider"] = Ai.Provider;
                ai["baseUrl"] = Ai.BaseUrl;
                ai["apiKey"] = Ai.ApiKey;
                ai["model"] = Ai.Model;
                ai["temperature"] = Ai.Temperature;
                ai["maxTokens"] = Ai.MaxTokens;
                ai["maxFileKB"] = Ai.MaxFileKB;
                ai["maxTotalKB"] = Ai.MaxTotalKB;
                ai["timeoutSec"] = Ai.TimeoutSec;
                ai["stream"] = Ai.Stream;
                ai["systemPrompt"] = Ai.SystemPrompt;

                var root = new Dictionary<string, object>();
                root["ui"] = ui;
                root["ai"] = ai;
                root["version"] = 1;
                File.WriteAllText(AppPaths.ConfigFile, Json.Serialize(root), new UTF8Encoding(true));
                Log.Info("配置已保存");
            }
            catch (Exception ex) { Log.Warn("保存配置失败: " + ex.Message); }
        }
    }

    public static class Log
    {
        static readonly object _lock = new object();
        public static void Info(string msg) { Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Error(string msg) { Write("ERR ", msg); }

        static void Write(string level, string msg)
        {
            try
            {
                lock (_lock)
                {
                    if (AppPaths.LogFile == null) return;
                    var fi = new FileInfo(AppPaths.LogFile);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) fi.Delete();
                    File.AppendAllText(AppPaths.LogFile,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- native interop
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHSTOCKICONINFO
        {
            public uint cbSize;
            public IntPtr hIcon;
            public int iSysIconIndex;
            public int iIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath;
        }

        public const uint SHGSI_ICON = 0x000000100;
        public const uint SHGSI_LARGEICON = 0x000000000;
        public const uint SHGSI_SMALLICON = 0x000000001;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHGetStockIconInfo(int siid, uint uFlags, ref SHSTOCKICONINFO psii);

        [StructLayout(LayoutKind.Sequential)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        public const uint FO_DELETE = 3;
        public const ushort FOF_ALLOWUNDO = 0x0040;
        public const ushort FOF_NOCONFIRMATION = 0x0010;
        public const ushort FOF_SILENT = 0x0004;
        public const ushort FOF_NOERRORUI = 0x0400;
        public const uint SHGFI_ICON = 0x100;
        public const uint SHGFI_LARGEICON = 0x0;
        public const uint SHGFI_SMALLICON = 0x1;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x10;
        public const uint SHGFI_PIDL = 0x8;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

        [DllImport("shell32.dll")]
        public static extern IntPtr SHGetFileInfo(IntPtr pidl, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("ole32.dll")]
        public static extern void CoTaskMemFree(IntPtr pv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [StructLayout(LayoutKind.Sequential)]
        public struct FILETIME { public uint Low; public uint High; }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        public static extern int StrCmpLogicalW(string x, string y);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        public static long FileTimeToLong(FILETIME ft)
        {
            return ((long)ft.High << 32) | ft.Low;
        }

        public static bool Recycle(string[] paths)
        {
            if (paths == null || paths.Length == 0) return true;
            string from = "";
            foreach (string p in paths)
            {
                string full = p;
                if (Directory.Exists(p)) full = p.TrimEnd('\\') + "\\";
                from += full + "\0";
            }
            from += "\0";
            var op = new SHFILEOPSTRUCT();
            op.wFunc = FO_DELETE;
            op.pFrom = from;
            op.fFlags = FOF_ALLOWUNDO;
            int r = 0;
            try { r = SHFileOperation(ref op); }
            catch (Exception ex) { Log.Error("回收站删除失败: " + ex.Message); return false; }
            return r == 0 && op.fAnyOperationsAborted == 0;
        }
    }

    // ---------------------------------------------------------------- shell helpers
    public static class Shell
    {
        public static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                try { Process.Start("explorer.exe", "\"" + path + "\""); }
                catch { Msg.Error(Msg.Friendly(ex, "打开") + "\n\n" + path); }
            }
        }

        public static void OpenWith(string path)
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL \"" + path + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开“打开方式”窗口")); }
        }

        public static void ShowProperties(string path)
        {
            try
            {
                var psi = new ProcessStartInfo("rundll32.exe", "shell32.dll,ShellExec_RunDLL \"" + path + "\"");
                Process.Start(psi);
            }
            catch { Shell.Open(path); }
        }

        public static void RevealInExplorer(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Process.Start("explorer.exe", "\"" + path + "\"");
                else
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex) { Log.Warn("定位失败: " + ex.Message); }
        }

        public static void Notepad(string path)
        {
            try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = false }); }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "用记事本打开")); }
        }

        public static void OpenCmd(string dir)
        {
            try { Process.Start(new ProcessStartInfo("cmd.exe", "/k cd /d \"" + dir + "\"") { WorkingDirectory = dir }); }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开命令提示符")); }
        }

        public static void OpenPowerShell(string dir)
        {
            try
            {
                var psi = new ProcessStartInfo("pwsh.exe", "-NoExit -Command \"Set-Location -LiteralPath '" + dir.Replace("'", "''") + "'\"")
                {
                    UseShellExecute = true,
                    WorkingDirectory = dir
                };
                Process.Start(psi);
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo("powershell.exe", "-NoExit -Command \"Set-Location -LiteralPath '" + dir.Replace("'", "''") + "'\"")
                    { UseShellExecute = true, WorkingDirectory = dir });
                }
                catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开 PowerShell")); }
            }
        }

        public static void OpenRecycleBin()
        {
            try { Process.Start(new ProcessStartInfo("shell:RecycleBinFolder") { UseShellExecute = true }); }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开回收站")); }
        }

        // 原生属性对话框（等同 Alt+Enter）
        public static void NativeProperties(IWin32Window owner, string path)
        {
            try
            {
                var info = new ShellExecuteInfo();
                info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(ShellExecuteInfo));
                info.lpVerb = "properties";
                info.lpFile = path;
                info.nShow = 1;
                info.fMask = 0x0000000C; // INVOKEIDLIST | FLAG_NOUI
                if (!ShellExecuteEx(ref info))
                {
                    // 退路：走 Shell.Application 的“属性”动词，别退化成“打开文件”
                    if (!InvokeShellVerb(path, "属性")) InvokeShellVerb(path, "properties");
                }
            }
            catch
            {
                if (!InvokeShellVerb(path, "属性")) InvokeShellVerb(path, "properties");
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct ShellExecuteInfo
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPTStr)]
            public string lpVerb;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPTStr)]
            public string lpFile;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPTStr)]
            public string lpParameters;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPTStr)]
            public string lpDirectory;
            public int nShow;
            public IntPtr hInstApp;
            public IntPtr lpIDList;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPTStr)]
            public string lpClass;
            public IntPtr hkeyClass;
            public uint dwHotKey;
            public IntPtr hIconOrMonitor;
            public IntPtr hProcess;
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool ShellExecuteEx(ref ShellExecuteInfo lpExecInfo);

        // 调用 Shell 动词（如 pintostartscreen），走 Shell.Application 的 InvokeVerb，可靠支持隐藏动词
        public static bool InvokeShellVerb(string path, string verb)
        {
            object shell = null, folder = null, item = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) return false;
                shell = Activator.CreateInstance(t);
                string dir = Directory.Exists(path) ? Path.GetDirectoryName(path.TrimEnd('\\')) : Path.GetDirectoryName(path);
                string name = Directory.Exists(path) ? Path.GetFileName(path.TrimEnd('\\')) : Path.GetFileName(path);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name)) return false;
                folder = t.InvokeMember("Namespace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { dir });
                if (folder == null) return false;
                item = folder.GetType().InvokeMember("ParseName", System.Reflection.BindingFlags.InvokeMethod, null, folder, new object[] { name });
                if (item == null) return false;
                item.GetType().InvokeMember("InvokeVerb", System.Reflection.BindingFlags.InvokeMethod, null, item, new object[] { verb });
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("调用系统动词失败(" + verb + "): " + ex.Message);
                return false;
            }
            finally
            {
                if (item != null) { try { Marshal.ReleaseComObject(item); } catch { } }
                if (folder != null) { try { Marshal.ReleaseComObject(folder); } catch { } }
                if (shell != null) { try { Marshal.ReleaseComObject(shell); } catch { } }
            }
        }

        // 右键“固定到“开始””：Win11 已删掉 pintostartscreen 动词（调用不报错但毫无效果），
        // 所以这里始终在开始菜单 Programs 下放一个快捷方式（开始菜单“所有应用”里立刻能看到），
        // Win10 再额外试一次系统动词，能真正进磁贴就更好。
        public static bool PinToStart(IWin32Window owner, string path)
        {
            string name = Path.GetFileName(path.TrimEnd('\\'));
            string lnk;
            try { lnk = StartMenuShortcut(path); }
            catch (Exception ex)
            {
                Msg.Warn("没能把“" + name + "”放进开始菜单。\n\n" + ex.Message);
                return false;
            }

            bool win11 = Environment.OSVersion.Version.Build >= 22000;
            if (!win11)
            {
                if (InvokeShellVerb(lnk, "pintostartscreen") || InvokeShellVerb(lnk, "PinToStartScreen"))
                {
                    Msg.Info("已把“" + name + "”固定到“开始”屏幕。");
                    return true;
                }
            }

            Msg.Info("已把“" + name + "”放进开始菜单的“所有应用”。\n\n"
                     + "下一步：打开开始菜单 → 点右上角「所有应用」→ 找到“" + Path.GetFileNameWithoutExtension(lnk) + "”"
                     + " → 右键 → 固定到“开始”。\n\n"
                     + "（Windows 11 不再提供“一键固定到开始”的程序接口，资源管理器的这个右键项也已经被系统移除；"
                     + "快捷方式已放好，所以只用做一次右键。）\n\n位置：" + lnk);
            return true;
        }

        /// <summary>在开始菜单 Programs 下创建指向目标的快捷方式（同名已存在则复用），返回 lnk 路径。</summary>
        public static string StartMenuShortcut(string target)
        {
            string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                           @"Microsoft\Windows\Start Menu\Programs");
            Directory.CreateDirectory(programs);
            string baseName = Path.GetFileNameWithoutExtension(target.TrimEnd('\\'));
            if (string.IsNullOrEmpty(baseName)) baseName = "快捷方式";
            string lnk = Path.Combine(programs, baseName + ".lnk");
            // 已经有一个指向同一目标的快捷方式就复用，避免每次点都多一个 (2)
            if (File.Exists(lnk))
            {
                string exist = ReadLnkTarget(lnk);
                if (string.Equals(exist, target, StringComparison.OrdinalIgnoreCase)) return lnk;
            }
            int n = 2;
            while (File.Exists(lnk) && n < 1000)
            {
                lnk = Path.Combine(programs, baseName + " (" + n + ").lnk");
                n++;
            }
            CreateShortcut(lnk, target);
            return lnk;
        }

        static string ReadLnkTarget(string lnk)
        {
            object shell = null, sc = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return null;
                shell = Activator.CreateInstance(t);
                sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                object v = sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
                return Convert.ToString(v);
            }
            catch { return null; }
            finally
            {
                if (sc != null) { try { Marshal.ReleaseComObject(sc); } catch { } }
                if (shell != null) { try { Marshal.ReleaseComObject(shell); } catch { } }
            }
        }

        static void CreateShortcut(string lnkPath, string target)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new InvalidOperationException("系统缺少 WScript.Shell 组件，无法创建快捷方式。");
            object shell = Activator.CreateInstance(t);
            object sc = null;
            try
            {
                sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                if (sc == null) throw new InvalidOperationException("创建快捷方式对象失败。");
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
                string work = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(work)) st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { work });
                st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetFileName(target.TrimEnd('\\')) });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            }
            finally
            {
                if (sc != null) { try { Marshal.ReleaseComObject(sc); } catch { } }
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }

        // 右键“发送到 → 桌面快捷方式”：在桌面生成 .lnk，重名自动加序号
        public static string DesktopShortcut(string target)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string baseName = Path.GetFileNameWithoutExtension(target.TrimEnd('\\'));
            if (string.IsNullOrEmpty(baseName)) baseName = "快捷方式";
            string lnk = Path.Combine(desktop, baseName + " - 快捷方式.lnk");
            int n = 2;
            while (File.Exists(lnk))
            {
                lnk = Path.Combine(desktop, baseName + " - 快捷方式 (" + n + ").lnk");
                n++;
                if (n > 999) break;
            }

            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new InvalidOperationException("系统缺少 WScript.Shell 组件，无法创建快捷方式。");
            object shell = Activator.CreateInstance(t);
            object sc = null;
            try
            {
                sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                if (sc == null) throw new InvalidOperationException("创建快捷方式对象失败。");
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
                string work = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(work)) st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { work });
                st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetFileName(target.TrimEnd('\\')) });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            }
            finally
            {
                if (sc != null) { try { Marshal.ReleaseComObject(sc); } catch { } }
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
            return lnk;
        }

        public static void CopyText(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return;
                Clipboard.SetText(text);
            }
            catch (Exception ex) { Log.Warn("复制到剪贴板失败: " + ex.Message); }
        }

        public static Icon GetIconForPath(string path, bool large)
        {
            Native.SHFILEINFO info = new Native.SHFILEINFO();
            uint flags = Native.SHGFI_ICON | (large ? Native.SHGFI_LARGEICON : Native.SHGFI_SMALLICON);
            uint attr = Native.FILE_ATTRIBUTE_NORMAL;
            if (Directory.Exists(path))
            {
                attr = Native.FILE_ATTRIBUTE_DIRECTORY;
                flags |= Native.SHGFI_USEFILEATTRIBUTES;
            }
            else
            {
                flagFile(ref flags, ref attr, path);
            }
            IntPtr r = Native.SHGetFileInfo(path, attr, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
            if (info.hIcon == IntPtr.Zero) return null;
            try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
            finally { Native.DestroyIcon(info.hIcon); }
        }

        static void flagFile(ref uint flags, ref uint attr, string path)
        {
            flags |= Native.SHGFI_USEFILEATTRIBUTES;
        }

        public static Icon GetIconForExtension(string ext, bool large)
        {
            Native.SHFILEINFO info = new Native.SHFILEINFO();
            uint flags = Native.SHGFI_ICON | Native.SHGFI_USEFILEATTRIBUTES | (large ? Native.SHGFI_LARGEICON : Native.SHGFI_SMALLICON);
            string fake = "file" + (string.IsNullOrEmpty(ext) ? "" : ext);
            IntPtr r = Native.SHGetFileInfo(fake, Native.FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
            if (info.hIcon == IntPtr.Zero) return null;
            try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
            finally { Native.DestroyIcon(info.hIcon); }
        }

        // 按真实路径取图标（文件夹、驱动器、快捷方式等都能拿到系统真实图标）
        public static Icon GetPathIcon(string path, bool large)
        {
            if (string.IsNullOrEmpty(path)) return null;
            uint flags = Native.SHGFI_ICON | (large ? Native.SHGFI_LARGEICON : Native.SHGFI_SMALLICON);
            Native.SHFILEINFO info = new Native.SHFILEINFO();
            IntPtr r = Native.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
            if (info.hIcon == IntPtr.Zero)
            {
                // 路径不存在时退化为按扩展名取
                uint f2 = flags | Native.SHGFI_USEFILEATTRIBUTES;
                uint attr = path.EndsWith("\\") ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL;
                string fake = path.EndsWith("\\") ? "folder" : "file" + Path.GetExtension(path);
                Native.SHGetFileInfo(fake, attr, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), f2);
            }
            if (info.hIcon == IntPtr.Zero) return null;
            try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
            finally { Native.DestroyIcon(info.hIcon); }
        }

        // 通用文件夹图标（不能走 GetPathIcon("folder")：那条路会退化成“文件”图标）
        public static Icon GetFolderIcon(bool large)
        {
            var info = new Native.SHFILEINFO();
            uint flags = Native.SHGFI_ICON | Native.SHGFI_USEFILEATTRIBUTES | (large ? Native.SHGFI_LARGEICON : Native.SHGFI_SMALLICON);
            Native.SHGetFileInfo("folder", Native.FILE_ATTRIBUTE_DIRECTORY, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
            if (info.hIcon == IntPtr.Zero) return null;
            try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
            finally { Native.DestroyIcon(info.hIcon); }
        }

        // 取“此电脑 / 网络 / 控制面板 / 回收站”这类 shell 命名空间的图标
        public static Icon GetNamespaceIcon(string parsingName, bool large)
        {
            IntPtr pidl = IntPtr.Zero;
            try
            {
                uint attrs;
                int hr = Native.SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out attrs);
                if (hr != 0 || pidl == IntPtr.Zero) return null;
                var info = new Native.SHFILEINFO();
                uint flags = Native.SHGFI_ICON | Native.SHGFI_PIDL | (large ? Native.SHGFI_LARGEICON : Native.SHGFI_SMALLICON);
                Native.SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
                if (info.hIcon == IntPtr.Zero) return null;
                try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
                finally { Native.DestroyIcon(info.hIcon); }
            }
            catch { return null; }
            finally { if (pidl != IntPtr.Zero) Native.CoTaskMemFree(pidl); }
        }

        // 系统内置图标（SHGetStockIconInfo）：用于“此电脑/回收站”这类没有真实路径的项
        public static Icon GetStockIcon(int siid, bool large)
        {
            try
            {
                var info = new Native.SHSTOCKICONINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(Native.SHSTOCKICONINFO));
                uint flags = Native.SHGSI_ICON | (large ? Native.SHGSI_LARGEICON : Native.SHGSI_SMALLICON);
                int hr = Native.SHGetStockIconInfo(siid, flags, ref info);
                if (hr != 0 || info.hIcon == IntPtr.Zero) return null;
                try { return (Icon)Icon.FromHandle(info.hIcon).Clone(); }
                finally { Native.DestroyIcon(info.hIcon); }
            }
            catch { return null; }
        }

        public static string GetTypeName(string path)
        {
            Native.SHFILEINFO info = new Native.SHFILEINFO();
            uint flags = Native.SHGFI_USEFILEATTRIBUTES;
            uint attr = Directory.Exists(path) ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL;
            Native.SHGetFileInfo(path, attr, ref info, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), flags);
            if (info.szTypeName != null && info.szTypeName.Length > 0) return info.szTypeName;
            if (Directory.Exists(path)) return "文件夹";
            string ext = Path.GetExtension(path);
            return string.IsNullOrEmpty(ext) ? "文件" : ext.TrimStart('.').ToUpperInvariant() + " 文件";
        }
    }

    public static class Msg
    {
        // 自检/自动化时置 true：不弹窗，把要说的话记到 SilentLog，便于断言“有没有给出说明”
        public static bool Silent;
        // 自检时连带把“是/否”“覆盖询问”自动答成“是”，才能把整条流程跑完
        public static bool AutoYes;
        public static readonly List<string> SilentLog = new List<string>();
        static void Note(string kind, string text)
        {
            lock (SilentLog) { if (SilentLog.Count < 200) SilentLog.Add("[" + kind + "] " + text); }
        }

        public static void Info(string text)
        {
            if (Silent) { Note("信息", text); return; }
            MessageBox.Show(text, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        public static void Error(string text)
        {
            if (Silent) { Note("错误", text); return; }
            MessageBox.Show(text, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        public static void Warn(string text)
        {
            if (Silent) { Note("提示", text); return; }
            MessageBox.Show(text, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public static bool Confirm(string text)
        {
            return MessageBox.Show(text, "AFM-EST", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }
        public static bool YesNo(string text)
        {
            if (Silent) { Note("询问", text); return AutoYes; }
            return MessageBox.Show(text, "AFM-EST", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }
        // 覆盖询问：是=覆盖，否=跳过，取消=不做
        public static DialogResult AskOverwrite(string text)
        {
            if (Silent) { Note("覆盖询问", text); return AutoYes ? DialogResult.Yes : DialogResult.Cancel; }
            return MessageBox.Show(text, "AFM-EST", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        }

        // 把原始异常翻译成用户看得懂、能照着做的一句话；技术细节留在日志里
        public static string Friendly(Exception ex, string action)
        {
            string head = string.IsNullOrEmpty(action) ? "操作失败" : action + "失败";
            if (ex == null) return head + "：原因不明，详情见日志。";
            if (ex is OperationCanceledException) return "操作已取消。";
            int hr = ex.HResult;
            string m = ex.Message ?? "";

            if (ex is UnauthorizedAccessException || hr == unchecked((int)0x80070005))
                return head + "：没有权限访问或修改该项目。它可能是只读文件、系统文件，或位于受保护的位置；可去掉“只读”属性，或以管理员身份运行本程序后重试。";
            if (hr == unchecked((int)0x80070020) || hr == unchecked((int)0x80070021) ||
                m.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0)
                return head + "：文件正被其他程序占用。请先关闭占用它的程序，或在右键菜单里选“解除文件占用…”。";
            if (ex is FileNotFoundException || hr == unchecked((int)0x80070002))
                return head + "：该项目已经不存在，可能刚被移动或删除。按 F5 刷新后重试。";
            if (ex is DirectoryNotFoundException || hr == unchecked((int)0x80070003))
                return head + "：目标文件夹不存在或已被移除。刷新后重新选择目标。";
            if (ex is PathTooLongException || hr == unchecked((int)0x800700CE))
                return head + "：路径太长（超过系统 260 字符限制）。请缩短文件夹名，或把项目移动到层级更浅的目录后再试。";
            if (hr == unchecked((int)0x80070070) || m.IndexOf("disk is full", StringComparison.OrdinalIgnoreCase) >= 0)
                return head + "：磁盘空间不足。请清理目标磁盘后重试。";
            if (ex is TimeoutException)
                return head + "：操作超时。请检查目标是否可访问（例如网络位置是否已断开），然后重试。";
            var wex = ex as System.Net.WebException;
            if (wex != null)
            {
                if (wex.Status == System.Net.WebExceptionStatus.ConnectFailure || wex.Status == System.Net.WebExceptionStatus.NameResolutionFailure)
                    return head + "：连不上服务。请确认本地模型服务正在运行（例如命令行执行 ollama serve），并检查“AI 配置”里的地址。";
                if (wex.Status == System.Net.WebExceptionStatus.Timeout)
                    return head + "：服务响应超时。模型可能太大或正忙，可换更小的模型，或调大“AI 配置”里的超时时间。";
                return head + "：服务返回错误（" + Convert.ToInt32(wex.Status) + "）。请确认模型名称正确、服务已启动。";
            }
            if (hr == unchecked((int)0x80070483) ||
                m.IndexOf("No application is associated", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.IndexOf("没有应用程序与此操作的指定文件有关联", StringComparison.Ordinal) >= 0 ||
                m.IndexOf("没有关联的应用程序", StringComparison.Ordinal) >= 0)
                return head + "：这个文件类型还没有关联的程序。可以右键选“打开方式…”指定一个程序，或用“用记事本打开”查看文本内容。";
            if (hr == unchecked((int)0x8007007B))
                return head + "：路径无效（文件名、目录名或卷标语法不正确）。请检查路径里是否有非法字符。";
            if (hr == unchecked((int)0x80070570))
                return head + "：文件或目录已损坏，无法读取。可尝试用磁盘检查工具修复后再试。";

            string clean = Clean(m);
            if (string.IsNullOrEmpty(clean)) clean = "原因不明，详情见日志。";
            return head + "：" + clean;
        }

        // 去掉异常文本里对普通用户没意义的技术尾巴
        static string Clean(string m)
        {
            if (string.IsNullOrEmpty(m)) return m;
            m = m.Replace("\r\n", " ").Replace("\n", " ");
            int cut = m.IndexOf(" at System.", StringComparison.Ordinal);
            if (cut > 0) m = m.Substring(0, cut);
            cut = m.IndexOf("   在 System.", StringComparison.Ordinal);
            if (cut > 0) m = m.Substring(0, cut);
            m = m.Trim();
            return m.Length > 300 ? m.Substring(0, 300) + "…" : m;
        }
    }

    // ---------------------------------------------------------------- formatting & files
    public static class Fmt
    {
        public static string Size(long bytes)
        {
            if (bytes < 0) return "";
            if (bytes < 1024) return bytes + " B";
            double b = bytes;
            string[] units = { "KB", "MB", "GB", "TB", "PB" };
            int i = -1;
            do { b /= 1024.0; i++; } while (b >= 1024 && i < units.Length - 1);
            return (b >= 100 ? b.ToString("0") : b >= 10 ? b.ToString("0.0") : b.ToString("0.00")) + " " + units[i];
        }

        public static string Size(double bytes) { return Size((long)bytes); }

        public static string DateTime2(DateTime t)
        {
            if (t.Year < 1900) return "";
            return t.ToString("yyyy/MM/dd HH:mm");
        }

        public static string Span(long seconds)
        {
            if (seconds < 60) return seconds + " 秒";
            if (seconds < 3600) return (seconds / 60) + " 分钟";
            if (seconds < 86400) return (seconds / 3600) + " 小时 " + (seconds % 3600 / 60) + " 分";
            return (seconds / 86400) + " 天 " + (seconds % 86400 / 3600) + " 小时";
        }

        public static string Count(int n) { return n == 0 ? "0 项" : n + " 项"; }
    }

    public class NaturalComparer : IComparer<string>
    {
        public int Compare(string x, string y)
        {
            return Native.StrCmpLogicalW(x ?? "", y ?? "");
        }
        public static readonly NaturalComparer Instance = new NaturalComparer();
    }

    public static class HashUtil
    {
        public static string Compute(string path, string algo, Action<long, int> progress, CancellationToken token)
        {
            HashAlgorithm h;
            switch ((algo ?? "MD5").ToUpperInvariant())
            {
                case "SHA1":
                case "SHA-1": h = SHA1.Create(); break;
                case "SHA256":
                case "SHA-256": h = SHA256.Create(); break;
                case "SHA512": h = SHA512.Create(); break;
                default: h = MD5.Create(); break;
            }
            using (h)
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
                {
                    long total = fs.Length;
                    byte[] buf = new byte[1 << 20];
                    long done = 0;
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException();
                        h.TransformBlock(buf, 0, n, buf, 0);
                        done += n;
                        if (progress != null && total > 0) progress(done, (int)(done * 100 / total));
                    }
                    h.TransformFinalBlock(new byte[0], 0, 0);
                }
                var sb = new StringBuilder();
                foreach (byte b in h.Hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public static class TextFile
    {
        public static readonly HashSet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt",".log",".md",".markdown",".json",".xml",".yml",".yaml",".ini",".cfg",".conf",".csv",".tsv",
            ".cs",".py",".js",".ts",".jsx",".tsx",".java",".c",".h",".cpp",".hpp",".cc",".go",".rs",".rb",".php",".sql",
            ".html",".htm",".css",".scss",".less",".vue",".sh",".bat",".cmd",".ps1",".psm1",".jsonc",".toml",".properties",
            ".sln",".csproj",".vcxproj",".gradle",".kt",".swift",".m",".mm",".lua",".r",".pl",".asm",".vbs",".reg",".gitignore",".env"
        };

        public static bool IsText(string path)
        {
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return true;
            if (TextExtensions.Contains(ext)) return true;
            return false;
        }

        // 编码探测：先看 BOM，再看无 BOM 的 UTF-16 零字节分布，最后用“整段严格校验 UTF-8，
        // 失败才按 GB18030 解释”。校验必须覆盖全部读入的字节（原来是 4 KB 头，
        // 前面全是英文、中文在后面的 GBK 文件会被误判成 UTF-8，整篇乱码）。
        public static Encoding Detect(byte[] head, int len)
        {
            int n = Math.Max(0, Math.Min(len, head == null ? 0 : head.Length));
            if (n == 0) return new UTF8Encoding(false);
            if (n >= 4 && head[0] == 0xFF && head[1] == 0xFE && head[2] == 0x00 && head[3] == 0x00) return new UTF32Encoding(false, true);
            if (n >= 4 && head[0] == 0x00 && head[1] == 0x00 && head[2] == 0xFE && head[3] == 0xFF) return new UTF32Encoding(true, true);
            if (n >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return new UTF8Encoding(true);
            if (n >= 2 && head[0] == 0xFF && head[1] == 0xFE) return Encoding.Unicode;
            if (n >= 2 && head[0] == 0xFE && head[1] == 0xFF) return Encoding.BigEndianUnicode;

            Encoding wide = GuessNoBomUtf16(head, n);
            if (wide != null) return wide;

            bool highByte = false;
            for (int i = 0; i < n; i++) if (head[i] >= 0x80) { highByte = true; break; }
            if (!highByte) return new UTF8Encoding(false);

            if (IsValidUtf8(head, n)) return new UTF8Encoding(false);

            try
            {
                var gb = Encoding.GetEncoding(54936);       // GB18030，兼容 GBK / GB2312
                gb.GetString(head, 0, n);
                return gb;
            }
            catch { }
            try { return Encoding.GetEncoding(936); } catch { }
            try { return Encoding.GetEncoding(28591); } catch { }
            return Encoding.Default;
        }

        // 无 BOM 的 UTF-16：靠每隔一个字节的 0 判断（记事本、部分导出工具会这样写）
        static Encoding GuessNoBomUtf16(byte[] b, int n)
        {
            int m = Math.Min(n, 8192);
            int zEven = 0, zOdd = 0, bad = 0;
            for (int i = 0; i < m; i++)
            {
                byte v = b[i];
                if (v == 0) { if ((i & 1) == 0) zEven++; else zOdd++; }
                else if (v < 0x20 && v != 9 && v != 10 && v != 13) bad++;
            }
            int evenSlots = (m + 1) / 2, oddSlots = m / 2;
            if (oddSlots < 16) return null;
            if (bad > m * 0.01) return null;                    // 控制字符太多，不像文本
            if (zOdd >= oddSlots * 0.6 && zEven <= evenSlots * 0.1) return Encoding.Unicode;
            if (zEven >= evenSlots * 0.6 && zOdd <= oddSlots * 0.1) return Encoding.BigEndianUnicode;
            return null;
        }

        static bool IsValidUtf8(byte[] b, int n)
        {
            try
            {
                // flush=false：末尾被读取上限截断的半个字符不算错误
                new UTF8Encoding(false, true).GetDecoder().GetCharCount(b, 0, n, false);
                return true;
            }
            catch { return false; }
        }

        static byte[] ReadRaw(string path, int maxBytes, out bool truncated, out long fileSize)
        {
            truncated = false;
            fileSize = 0;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fileSize = fs.Length;
                long want = maxBytes > 0 ? Math.Min(fileSize, (long)maxBytes) : fileSize;
                if (want > int.MaxValue - 16) want = int.MaxValue - 16;
                byte[] buf = new byte[want];
                int read = 0;
                while (read < buf.Length)
                {
                    int k = fs.Read(buf, read, buf.Length - read);
                    if (k <= 0) break;
                    read += k;
                }
                if (read < fileSize) truncated = true;
                if (read != buf.Length) Array.Resize(ref buf, read);
                return buf;
            }
        }

        static string Decode(byte[] buf, Encoding enc, bool truncated)
        {
            if (buf == null || buf.Length == 0) return "";
            string text = enc.GetString(buf, 0, buf.Length);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (truncated)
            {
                int cut = 0;                                     // 去掉截断处的半个字符
                while (cut < 4 && text.Length > 0 && text[text.Length - 1] == '\uFFFD')
                {
                    text = text.Substring(0, text.Length - 1);
                    cut++;
                }
            }
            return text;
        }

        public static string ReadText(string path, int maxBytes, out Encoding enc, out bool truncated, out long fileSize)
        {
            byte[] buf = ReadRaw(path, maxBytes, out truncated, out fileSize);
            enc = Detect(buf, buf.Length);
            return Decode(buf, enc, truncated);
        }

        // 指定编码读取（预览面板里可手动切换编码）
        public static string ReadTextWith(string path, int maxBytes, Encoding enc, out Encoding used, out bool truncated, out long fileSize)
        {
            byte[] buf = ReadRaw(path, maxBytes, out truncated, out fileSize);
            used = enc ?? Detect(buf, buf.Length);
            return Decode(buf, used, truncated);
        }

        public static string ReadAll(string path, int maxBytes)
        {
            Encoding enc; bool tr; long size;
            return ReadText(path, maxBytes, out enc, out tr, out size);
        }

        public static void WriteText(string path, string content, Encoding enc)
        {
            File.WriteAllText(path, content, enc ?? new UTF8Encoding(false));
        }
    }

    public static class FsUtil
    {
        public static bool IsHidden(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    var di = new DirectoryInfo(path);
                    if (!di.Exists) return false;
                    return (di.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                }
                return (fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
            }
            catch { return false; }
        }

        public static void DeletePermanent(string[] paths)
        {
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) Directory.Delete(p, true);
                    else if (File.Exists(p))
                    {
                        File.SetAttributes(p, FileAttributes.Normal);
                        File.Delete(p);
                    }
                }
                catch (Exception ex) { Log.Warn("永久删除失败 " + p + " : " + ex.Message); throw; }
            }
        }

        public static string UniquePath(string dir, string name, bool isDir)
        {
            string target = Path.Combine(dir, name);
            if (!File.Exists(target) && !Directory.Exists(target)) return target;
            string baseName = isDir ? name : Path.GetFileNameWithoutExtension(name);
            string ext = isDir ? "" : Path.GetExtension(name);
            for (int i = 2; i < 10000; i++)
            {
                string cand = Path.Combine(dir, baseName + " (" + i + ")" + ext);
                if (!File.Exists(cand) && !Directory.Exists(cand)) return cand;
            }
            return Path.Combine(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        public static void CopyDirectory(string src, string dst, Action<string> notify, CancellationToken token)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                if (token.IsCancellationRequested) return;
                string target = Path.Combine(dst, Path.GetFileName(f));
                if (File.Exists(target))
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                    File.Delete(target);
                }
                File.Copy(f, target, true);
                if (notify != null) notify(target);
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                if (token.IsCancellationRequested) return;
                CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)), notify, token);
            }
        }

        public static long DirectorySize(string path, CancellationToken token)
        {
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(path))
                {
                    if (token.IsCancellationRequested) return total;
                    try { total += new FileInfo(f).Length; } catch { }
                }
                foreach (string d in Directory.GetDirectories(path))
                {
                    if (token.IsCancellationRequested) return total;
                    total += DirectorySize(d, token);
                }
            }
            catch { }
            return total;
        }

        public static int DirectoryCount(string path, int limit)
        {
            int n = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(path);
                while (stack.Count > 0 && n < limit)
                {
                    string cur = stack.Pop();
                    string[] files;
                    string[] dirs;
                    try { files = Directory.GetFiles(cur); dirs = Directory.GetDirectories(cur); }
                    catch { continue; }
                    n += files.Length;
                    foreach (string d in dirs) stack.Push(d);
                }
            }
            catch { }
            return n;
        }

        public static bool IsDriveRoot(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.TrimEnd('\\');
            return p.Length == 2 && p[1] == ':';
        }

        public static string Parent(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (IsDriveRoot(path)) return null;
            try
            {
                var di = new DirectoryInfo(path);
                if (di.Parent != null) return di.Parent.FullName;
            }
            catch { }
            return null;
        }

        public static string ShortenPath(string path, int max)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= max) return path;
            string[] parts = path.Split('\\');
            if (parts.Length <= 2) return path;
            return parts[0] + "\\...\\" + parts[parts.Length - 2] + "\\" + parts[parts.Length - 1];
        }

        public static string SafeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        public static string GetDriveLabel(string root)
        {
            try
            {
                var di = new DriveInfo(root);
                string label = di.IsReady ? di.VolumeLabel : "";
                return string.IsNullOrEmpty(label) ? "本地磁盘" : label;
            }
            catch { return "本地磁盘"; }
        }
    }

    public static class Html
    {
        public static string E(string s)
        {
            if (s == null) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static string Csv(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new char[] { ',', '"', '\n', '\r' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
