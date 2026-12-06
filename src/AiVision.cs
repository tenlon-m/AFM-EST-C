using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace AfmEst
{
    /// <summary>图片附件：把本地图片压成可放进 chat 请求的 data URI，并判断模型是不是视觉模型。</summary>
    public static class AiImage
    {
        public const int MaxImages = 4;              // 一次提问最多带几张图
        const long MaxPayload = 3L * 1024 * 1024;    // 单张编码后的上限（base64 前）
        static readonly string[] Exts = new string[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".tif", ".tiff" };

        public static bool IsImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(Exts, ext) >= 0;
        }

        // 名字里带这些标记的一般是多模态（能读图）模型；只是提示用，不影响发送
        static readonly string[] VisionMarks = new string[]
        {
            "vl", "vision", "llava", "bakllava", "moondream", "pixtral", "internvl", "minicpm-v",
            "gemma3", "gemma4", "gemma-3", "gemma-4", "glm-4v", "glm4v", "llama3.2-vision", "llama-3.2-vision",
            "qwen2-vl", "qwen2.5-vl", "qwen3-vl", "phi-3-vision", "phi3-vision", "mistral-small3"
        };

        public static bool IsVisionModel(string model)
        {
            if (string.IsNullOrEmpty(model)) return false;
            string m = model.ToLowerInvariant();
            foreach (string k in VisionMarks) if (m.Contains(k)) return true;
            return false;
        }

        // ---------- 按本机实际能力判断（Ollama /api/show 的 capabilities），判断不了才退回名字 ----------
        static readonly Dictionary<string, bool> _capCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        static readonly object _capLock = new object();

        /// <summary>问本机服务这个模型到底带不带 vision。返回 null 表示问不出来（不是 Ollama，或服务不可达）。</summary>
        public static bool? QueryVision(AiConfig cfg, string model)
        {
            if (cfg == null || string.IsNullOrEmpty(model)) return null;
            lock (_capLock) { bool hit; if (_capCache.TryGetValue(model, out hit)) return hit; }
            string root = ServiceRoot(cfg.BaseUrl);
            if (root == null) return null;
            try
            {
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(root + "/api/show");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                byte[] body = System.Text.Encoding.UTF8.GetBytes("{\"name\":\"" + model.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}");
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                string json;
                using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                    json = sr.ReadToEnd();
                // 老版本 Ollama 没有 capabilities，用 projector/model_info 兜底
                bool has = json.IndexOf("\"vision\"", StringComparison.OrdinalIgnoreCase) >= 0
                           || json.IndexOf("projector", StringComparison.OrdinalIgnoreCase) >= 0;
                lock (_capLock) { _capCache[model] = has; }
                return has;
            }
            catch { return null; }
        }

        /// <summary>这个模型能不能读图：优先按服务返回的真实能力，其次按名字猜。</summary>
        public static bool SupportsVision(AiConfig cfg, string model)
        {
            bool? cap = QueryVision(cfg, model);
            if (cap.HasValue) return cap.Value;
            return IsVisionModel(model);
        }

        /// <summary>本机已装模型里，真正能读图的那些（排除当前模型）。</summary>
        public static List<string> InstalledVisionModels(AiConfig cfg, IEnumerable<string> installed, string except, int max)
        {
            var res = new List<string>();
            if (installed == null) return res;
            foreach (string m in installed)
            {
                if (string.IsNullOrEmpty(m)) continue;
                if (string.Equals(m, except, StringComparison.OrdinalIgnoreCase)) continue;
                if (res.Contains(m)) continue;
                if (!SupportsVision(cfg, m)) continue;
                res.Add(m);
                if (res.Count >= max) break;
            }
            return res;
        }

        // Ollama 原生接口根（http://host:port），不是 Ollama 就返回 null
        static string ServiceRoot(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return null;
            string u = baseUrl.Trim();
            int i = u.IndexOf("/v1", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            string root = u.Substring(0, i).TrimEnd('/');
            if (root.Length == 0) return null;
            return root;
        }

        /// <summary>把图片读成 data URI（必要时缩小、转码），失败抛异常。</summary>
        public static string Encode(string path, out long bytesOut, out string note)
        {
            bytesOut = 0;
            note = "";
            byte[] raw = File.ReadAllBytes(path);
            Image src;
            try { src = Image.FromStream(new MemoryStream(raw), true, true); }
            catch (Exception ex) { throw new Exception("这张图片打不开（可能是格式损坏或扩展名不符）：" + ex.Message); }

            long orig = raw.Length;
            int w0 = src.Width, h0 = src.Height;
            int side = 1408;
            int quality = 88;
            byte[] outBytes = null;
            string mime = "image/jpeg";

            bool alpha = (src.PixelFormat & PixelFormat.Alpha) == PixelFormat.Alpha || src.PixelFormat == PixelFormat.Format32bppArgb;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                using (var bmp = Scale(src, side))
                {
                    outBytes = Save(bmp, alpha, quality, out mime);
                }
                if (outBytes.LongLength <= MaxPayload) break;
                if (quality > 70) { quality -= 10; continue; }
                if (side > 640) { side = side * 3 / 4; continue; }
                break;
            }
            int w1 = side, h1 = side;
            try { using (var b2 = Scale(src, side)) { w1 = b2.Width; h1 = b2.Height; } } catch { }
            int ow = w0, oh = h0;
            src.Dispose();

            bytesOut = outBytes.LongLength;
            string kind = mime == "image/png" ? "PNG" : "JPEG";
            note = ow + "×" + oh + " → " + w1 + "×" + h1 + "，原图 " + Fmt.Size(orig) + " → 发送 " + Fmt.Size(outBytes.LongLength) + "（" + kind + "）";
            return "data:" + mime + ";base64," + Convert.ToBase64String(outBytes);
        }

        static Bitmap Scale(Image src, int maxSide)
        {
            double k = Math.Min(1.0, (double)maxSide / Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)Math.Round(src.Width * k));
            int h = Math.Max(1, (int)Math.Round(src.Height * k));
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.Clear(Color.White);       // 透明底转白，避免 JPEG 变黑
                g.DrawImage(src, 0, 0, w, h);
            }
            return bmp;
        }

        static byte[] Save(Bitmap bmp, bool alpha, int quality, out string mime)
        {
            using (var ms = new MemoryStream())
            {
                if (alpha)
                {
                    mime = "image/png";
                    bmp.Save(ms, ImageFormat.Png);
                }
                else
                {
                    mime = "image/jpeg";
                    var pars = new EncoderParameters(1);
                    pars.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                    ImageCodecInfo jpg = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    if (jpg != null) bmp.Save(ms, jpg, pars); else bmp.Save(ms, ImageFormat.Jpeg);
                }
                return ms.ToArray();
            }
        }
    }
}
