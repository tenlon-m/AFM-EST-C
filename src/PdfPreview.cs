using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AfmEst
{
    // PDF：不依赖第三方库的基础信息解析（页数 / 页面尺寸 / 标题），
    // 若系统注册了 PDF 缩略图处理器则顺带取首页位图；真正的逐页渲染需要 pdfium 等引擎。
    public static class PdfPreview
    {
        public class Info
        {
            public int Pages;
            public double WidthPt;
            public double HeightPt;
            public string Title = "";
            public string Producer = "";
            public bool Encrypted;
        }

        public static Info Read(string path)
        {
            var info = new Info();
            try
            {
                byte[] data = File.ReadAllBytes(path);
                string text = Encoding.GetEncoding(28591).GetString(data); // Latin1，字节一一对应
                if (text.Contains("/Encrypt")) info.Encrypted = true;
                info.Title = Meta(text, "Title");
                info.Producer = Meta(text, "Producer");

                int pages = 0;
                foreach (Match m in Regex.Matches(text, @"/Type\s*/Page[^s]"))
                    pages++;
                if (pages == 0)
                {
                    var m = Regex.Match(text, @"/Count\s+(\d+)");
                    if (m.Success) int.TryParse(m.Groups[1].Value, out pages);
                }
                info.Pages = pages;

                var mb = Regex.Match(text, @"/MediaBox\s*\[\s*([\d\.\-]+)\s+([\d\.\-]+)\s+([\d\.\-]+)\s+([\d\.\-]+)\s*\]");
                if (mb.Success)
                {
                    double x1, y1, x2, y2;
                    double.TryParse(mb.Groups[1].Value, out x1);
                    double.TryParse(mb.Groups[2].Value, out y1);
                    double.TryParse(mb.Groups[3].Value, out x2);
                    double.TryParse(mb.Groups[4].Value, out y2);
                    info.WidthPt = Math.Abs(x2 - x1);
                    info.HeightPt = Math.Abs(y2 - y1);
                }
            }
            catch (Exception ex) { Log.Warn("解析 PDF 失败: " + ex.Message); }
            return info;
        }

        static string Meta(string text, string key)
        {
            var m = Regex.Match(text, @"/" + key + @"\s*\(([^)]{0,200})\)");
            if (!m.Success) return "";
            return DecodePdfString(m.Groups[1].Value);
        }

        static string DecodePdfString(string raw)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\\' && i + 1 < raw.Length)
                {
                    char n = raw[++i];
                    if (n >= '0' && n <= '7')
                    {
                        int v = n - '0', k = 0;
                        while (k < 2 && i + 1 < raw.Length && raw[i + 1] >= '0' && raw[i + 1] <= '7') { v = v * 8 + (raw[++i] - '0'); k++; }
                        sb.Append((char)v);
                    }
                    else sb.Append(n == 'n' ? '\n' : n == 'r' ? '\r' : n == 't' ? '\t' : n);
                }
                else sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        // 用系统缩略图处理器取 PDF 首页（若系统装了 PDF 处理器，如 Acrobat / 福昕 / 部分 Windows 版本）。
        // 注意：没有处理器时 shell 会退回“文件类型图标”，这里用页面宽高比把它筛掉，避免把图标当成首页。
        public static Image TryShellThumbnail(string path, int width, int height, double expectedRatio = 0)
        {
            IntPtr hbmp = IntPtr.Zero;
            object item = null;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                object o;
                int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out o);
                if (hr != 0 || o == null) return null;
                item = o;
                var f = (IShellItemImageFactory)o;
                SIZE sz;
                sz.cx = width; sz.cy = height;
                hr = f.GetImage(sz, 0x1 /*SIIGBF_BIGGERSIZEOK*/, out hbmp);
                if (hr != 0 || hbmp == IntPtr.Zero) return null;
                using (var bmp = Image.FromHbitmap(hbmp))
                {
                    double ratio = bmp.Height > 0 ? bmp.Width / (double)bmp.Height : 0;
                    double want = expectedRatio > 0.1 ? expectedRatio : 0.707; // 默认按 A4 纵向判断
                    if (Math.Abs(ratio - want) > 0.22) return null;           // 宽高比不符 → 是图标，不是页面
                    if (Math.Abs(ratio - 1.0) < 0.02) return null;            // 正方形基本是图标
                    return new Bitmap(bmp);
                }
            }
            catch { return null; }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }

        // 视频封面（打开时不动播放器、只贴一张系统缩略图当“海报”）：
        // 强制 SIIGBF_THUMBNAILONLY，拿不到真缩略图就返回 null，绝不把文件类型图标当画面
        public static Image TryShellVideoPoster(string path, int max)
        {
            IntPtr hbmp = IntPtr.Zero;
            object item = null;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                object o;
                int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out o);
                if (hr != 0 || o == null) return null;
                item = o;
                var f = (IShellItemImageFactory)o;
                SIZE sz;
                sz.cx = max; sz.cy = max;
                hr = f.GetImage(sz, 0x8 /*SIIGBF_THUMBNAILONLY*/, out hbmp);
                if (hr != 0 || hbmp == IntPtr.Zero) return null;
                using (var bmp = Image.FromHbitmap(hbmp))
                {
                    if (bmp.Width < 128 && bmp.Height < 128) return null;    // 太小，基本是图标
                    return new Bitmap(bmp);
                }
            }
            catch { return null; }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx; public int cy; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object ppv);

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr hObject);
    }
}
