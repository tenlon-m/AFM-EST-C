using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace AfmEst
{
    // 图片解码：先走 GDI+（快、无额外开销），失败再退回 WIC（系统自带解码器，
    // 可解 WebP / HEIC / HEIF / AVIF 等，取决于系统已安装的图像扩展）
    public static class ImageLoader
    {
        public static string LastEngine = "";

        public static Image Load(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            try
            {
                using (var ms = new MemoryStream(data)) { var img = Image.FromStream(ms, true, true); LastEngine = "GDI+"; return img; }
            }
            catch { }
            var wic = LoadWithWic(data);
            LastEngine = "WIC";
            return wic;
        }

        public static bool CanDecode(string path)
        {
            try
            {
                using (var img = Load(path)) return img != null;
            }
            catch { return false; }
        }

        static Image LoadWithWic(byte[] data)
        {
            System.Windows.Media.Imaging.BitmapSource frame;
            using (var ms = new MemoryStream(data))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                    ms,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                if (dec.Frames.Count == 0) throw new InvalidOperationException("图像中没有可显示的帧");
                frame = dec.Frames[0];
            }
            if (frame.Format != System.Windows.Media.PixelFormats.Bgra32 &&
                frame.Format != System.Windows.Media.PixelFormats.Bgr32)
            {
                frame = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                    frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            }
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0) throw new InvalidOperationException("图像尺寸无效");
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, w, h);
            var bd = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                frame.CopyPixels(new System.Windows.Int32Rect(0, 0, w, h), bd.Scan0, bd.Stride * h, bd.Stride);
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }
    }
}
