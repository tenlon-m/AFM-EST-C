using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace AfmEst
{
    public static class IconCache
    {
        public static ImageList Small;
        public static ImageList Large;
        static readonly Dictionary<string, int> _smallKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> _largeKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Image> _thumbs = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        static readonly object _lock = new object();

        public static void Init()
        {
            Small = new ImageList();
            Small.ColorDepth = ColorDepth.Depth32Bit;
            Small.ImageSize = new Size(16, 16);
            Small.TransparentColor = Color.Transparent;

            Large = new ImageList();
            Large.ColorDepth = ColorDepth.Depth32Bit;
            Large.ImageSize = new Size(32, 32);
            Large.TransparentColor = Color.Transparent;
        }

        static string KeyOf(string path)
        {
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return "<file>";
            ext = ext.ToLowerInvariant();
            if (PerPathExtensions.Contains(ext)) return "@" + path.ToLowerInvariant();
            return ext;
        }

        static readonly HashSet<string> PerPathExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".lnk", ".url", ".ico", ".msi", ".scr", ".cpl", ".msc", ".pif", ".appref-ms"
        };

        public static int SmallIndex(string path, bool isDir)
        {
            return Index(path, isDir, false);
        }

        public static int LargeIndex(string path, bool isDir)
        {
            return Index(path, isDir, true);
        }

        // 按具体路径缓存（文件夹/驱动器/快捷方式用）
        public static int PathIndex(string path, bool large)
        {
            string key = "@" + (path ?? "").ToLowerInvariant();
            var cache = large ? _largeKeys : _smallKeys;
            var list = large ? Large : Small;
            lock (_lock)
            {
                int idx;
                if (cache.TryGetValue(key, out idx) && idx < list.Images.Count) return idx;
                Icon icon = Shell.GetPathIcon(path, large);
                if (icon == null) icon = Shell.GetIconForExtension("", large);
                if (icon == null) icon = SystemIcons.Application;
                idx = AddTo(list, icon, cache, key);
                return idx;
            }
        }

        static int AddTo(ImageList list, Icon icon, Dictionary<string, int> cache, string key)
        {
            Image bmp = Render(icon, list.ImageSize.Width);
            list.Images.Add(bmp);
            int idx = list.Images.Count - 1;
            cache[key] = idx;
            return idx;
        }

        // GDI+ 的 DrawIcon 会丢掉 alpha，边缘发黑；用 ToBitmap + 高质量缩放保留透明通道
        public static Bitmap Render(Icon icon, int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var src = icon.ToBitmap())
                {
                    g.DrawImage(src, new Rectangle(0, 0, size, size));
                }
            }
            return bmp;
        }

        // shell 命名空间路径（此类项没有文件系统路径，如控制面板里的小程序）
        public static int NamespaceIndex(string parsingName, bool large, bool isDir)
        {
            string key = "ns:" + (parsingName ?? "").ToLowerInvariant();
            var cache = large ? _largeKeys : _smallKeys;
            var list = large ? Large : Small;
            lock (_lock)
            {
                int idx;
                if (cache.TryGetValue(key, out idx) && idx < list.Images.Count) return idx;
                Icon icon = Shell.GetNamespaceIcon(parsingName, large);
                if (icon == null) icon = isDir ? Shell.GetFolderIcon(large) : Shell.GetIconForExtension("", large);
                if (icon == null) icon = SystemIcons.Application;
                return AddTo(list, icon, cache, key);
            }
        }

        public static int Index(string path, bool isDir, bool large)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { return IndexCore(path, isDir, large); }
            finally
            {
                Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                Calls++;
            }
        }

        // 诊断用：累计取图标耗时/次数（读差值即可知道“建行”里有多少花在图标上）
        public static long Ticks;
        public static long Calls;

        static int IndexCore(string path, bool isDir, bool large)
        {
            var cache = large ? _largeKeys : _smallKeys;
            var list = large ? Large : Small;
            // 文件夹的图标缓存键：
            // 以前一律按路径缓存（每个文件夹一次 SHGetFileInfo），实测 65 项的用户目录光“建行”就要 221 ms，
            // 而系统对普通文件夹返回的都是同一个图标。现在只有系统特殊文件夹（桌面/下载/文档/图片/音乐/视频/
            // 用户目录…）和带 desktop.ini 自定义图标的文件夹才走专属图标，其余共用 "<dir>"。
            string key;
            bool perPath;
            if (isDir)
            {
                string special = SpecialDirKey(path);
                if (special != null) { key = "@" + special; perPath = true; }
                else { key = "<dir>"; perPath = false; }
            }
            else
            {
                key = KeyOf(path);
                perPath = key.StartsWith("@");
            }
            lock (_lock)
            {
                int idx;
                if (cache.TryGetValue(key, out idx) && idx < list.Images.Count) return idx;

                // 图标数量有上限保护，超出后同类文件夹/文件退回共享图标
                if (perPath && list.Images.Count > 3000)
                {
                    string generic = isDir ? "<dir>" : Path.GetExtension(path).ToLowerInvariant();
                    if (!string.IsNullOrEmpty(generic) && cache.TryGetValue(generic, out idx) && idx < list.Images.Count) return idx;
                    Icon gico = isDir ? Shell.GetFolderIcon(large) : Shell.GetIconForExtension(Path.GetExtension(path), large);
                    if (gico == null) gico = SystemIcons.Application;
                    return AddTo(list, gico, cache, generic);
                }

                Icon icon = null;
                if (isDir && Directory.Exists(path) && perPath) icon = Shell.GetPathIcon(path, large);
                else if (!isDir && File.Exists(path) && perPath)
                {
                    // 快捷方式/可执行文件等：取真实文件图标（.lnk 会带回目标图标）
                    icon = Shell.GetPathIcon(path, large);
                    if (icon == null) { try { icon = Icon.ExtractAssociatedIcon(path); } catch { } }
                }
                if (icon == null && isDir) icon = Shell.GetFolderIcon(large);
                if (icon == null && !isDir && File.Exists(path)) icon = Shell.GetPathIcon(path, large);
                if (icon == null) icon = Shell.GetIconForExtension(isDir ? "" : Path.GetExtension(path), large);
                if (icon == null) icon = SystemIcons.Application;
                return AddTo(list, icon, cache, key);
            }
        }

        // 系统特殊文件夹才需要专属图标：命中返回规范化路径，否则 null
        static readonly string[] _specialDirs = BuildSpecialDirs();

        static string[] BuildSpecialDirs()
        {
            var list = new List<string>();
            var kinds = new[]
            {
                Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Desktop,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
                Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Favorites,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
                Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonDocuments,
                Environment.SpecialFolder.CommonPictures, Environment.SpecialFolder.CommonMusic,
                Environment.SpecialFolder.CommonVideos,
            };
            foreach (var k in kinds)
            {
                try
                {
                    string p = Environment.GetFolderPath(k);
                    if (!string.IsNullOrEmpty(p)) list.Add(p.TrimEnd('\\').ToLowerInvariant());
                }
                catch { }
            }
            // 中文系统的“下载”目录：SpecialFolder 里没有稳定枚举值，直接按路径补
            try
            {
                string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(up))
                {
                    list.Add(Path.Combine(up, "Downloads").ToLowerInvariant());
                    list.Add(Path.Combine(up, "下载").ToLowerInvariant());
                }
            }
            catch { }
            return list.ToArray();
        }

        static string SpecialDirKey(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            string p;
            try { p = dir.TrimEnd('\\').ToLowerInvariant(); } catch { return null; }
            if (p.Length == 2 && p[1] == ':') return p;      // 盘符根要有磁盘图标，不能退回文件夹图标
            foreach (var s in _specialDirs)
                if (string.Equals(s, p, StringComparison.Ordinal)) return p;
            // 自带 desktop.ini 的文件夹会被系统显示成自定义图标，这种也走专属
            try
            {
                if (File.Exists(Path.Combine(dir, "desktop.ini"))) return p;
            }
            catch { }
            return null;
        }

        public static Image GetThumbnail(string path, int size)
        {
            lock (_lock)
            {
                Image cached;
                if (_thumbs.TryGetValue(path, out cached)) return cached;
            }
            Image result = null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(fs, false, false))
                {
                    int w = img.Width, h = img.Height;
                    double scale = Math.Min((double)size / w, (double)size / h);
                    int tw = Math.Max(1, (int)(w * scale)), th = Math.Max(1, (int)(h * scale));
                    var bmp = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(img, 0, 0, tw, th);
                    }
                    result = bmp;
                }
            }
            catch { result = null; }
            lock (_lock)
            {
                if (_thumbs.Count > 400) { foreach (var im in _thumbs.Values) im.Dispose(); _thumbs.Clear(); }
                _thumbs[path] = result;
            }
            return result;
        }

        public static void ClearThumbnails()
        {
            lock (_lock)
            {
                foreach (var im in _thumbs.Values) if (im != null) im.Dispose();
                _thumbs.Clear();
            }
        }
    }
}
