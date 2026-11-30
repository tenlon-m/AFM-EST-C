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

        public static int Index(string path, bool isDir, bool large)        {
            var cache = large ? _largeKeys : _smallKeys;
            var list = large ? Large : Small;
            // 文件夹一律按路径缓存：系统对用户目录、下载、桌面等给出的图标各不相同，
            // 以前共用一个 "<dir>" 键会让所有文件夹都显示成第一个文件夹的图标。
            string key = isDir ? "@" + (path ?? "").ToLowerInvariant() : KeyOf(path);
            bool perPath = key.StartsWith("@");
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
                if (isDir && Directory.Exists(path)) icon = Shell.GetPathIcon(path, large);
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
