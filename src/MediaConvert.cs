using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AfmEst
{
    /// <summary>音视频转换：调用本机 ffmpeg / ffprobe（不打包进 exe）。找不到时明确提示去哪儿装。</summary>
    public static class Media
    {
        static string _ffmpeg, _ffprobe;
        static bool _probed;

        public static string FfmpegPath { get { Ensure(); return _ffmpeg; } }
        public static string FfprobePath { get { Ensure(); return _ffprobe; } }
        public static bool Available { get { return FfmpegPath != null; } }

        static void Ensure()
        {
            if (_probed) return;
            _probed = true;
            _ffmpeg = FindExe("ffmpeg.exe");
            _ffprobe = FindExe("ffprobe.exe");
        }

        static string FindExe(string name)
        {
            var cands = new List<string>();
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                cands.Add(Path.Combine(baseDir, "ffmpeg", name));
                cands.Add(Path.Combine(baseDir, name));
            }
            catch { }
            cands.Add(Path.Combine(@"C:\ffmpeg\bin", name));
            cands.Add(Path.Combine(@"C:\ffmpeg", name));
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg\\bin\\" + name));
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ffmpeg\\bin\\" + name));
            foreach (string c in cands)
            {
                try { if (File.Exists(c)) return c; } catch { }
            }
            // PATH 里找
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in path.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    try
                    {
                        string p = Path.Combine(dir.Trim('"'), name);
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        /// <summary>ffmpeg -version 第一行，作为“已就绪”证据</summary>
        public static string Version()
        {
            if (!Available) return null;
            try
            {
                string o, e;
                Exec(_ffmpeg, "-hide_banner -version", 5000, out o, out e);
                foreach (string line in (o + "\n" + e).Split('\n'))
                {
                    string t = line.Trim();
                    if (t.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase)) return t;
                }
                return "ffmpeg 已找到";
            }
            catch { return "ffmpeg 已找到（版本读取失败）"; }
        }

        public class MediaInfo
        {
            public double Seconds;
            public bool HasVideo, HasAudio;
            public int Width, Height;
            public string VideoCodec, AudioCodec, FormatName;
            public string Summary()
            {
                var sb = new StringBuilder();
                if (HasVideo) sb.Append(Width + "×" + Height + " " + (VideoCodec ?? "").ToUpperInvariant());
                if (HasAudio) sb.Append((sb.Length > 0 ? " + " : "") + (AudioCodec ?? "").ToUpperInvariant() + " 音频");
                if (sb.Length == 0) sb.Append("未知流");
                sb.Append(" · 时长 ").Append(Seconds > 0 ? Time(Seconds) : "未知");
                return sb.ToString();
            }
        }

        public static string Time(double sec)
        {
            if (sec <= 0) return "--:--";
            var t = TimeSpan.FromSeconds(sec);
            return t.TotalHours >= 1
                ? ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00")
                : t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        /// <summary>读时长 / 是否含画面与声音</summary>
        public static MediaInfo Probe(string file)
        {
            var info = new MediaInfo();
            try
            {
                info.Seconds = ProbeDuration(file);
                if (FfprobePath == null) return info;
                string o, e;
                // 视频流：codec_name,width,height
                Exec(FfprobePath, "-v error -select_streams v:0 -show_entries stream=codec_name,width,height -of csv=p=0 \"" + file + "\"", 15000, out o, out e);
                string vline = FirstLine(o);
                if (vline != null)
                {
                    string[] parts = vline.Split(',');
                    info.HasVideo = true;
                    if (parts.Length > 0) info.VideoCodec = parts[0].Trim();
                    int w, h;
                    if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out w)) info.Width = w;
                    if (parts.Length > 2 && int.TryParse(parts[2].Trim(), out h)) info.Height = h;
                }
                // 音频流
                Exec(FfprobePath, "-v error -select_streams a:0 -show_entries stream=codec_name -of csv=p=0 \"" + file + "\"", 15000, out o, out e);
                string aline = FirstLine(o);
                if (aline != null) { info.HasAudio = true; info.AudioCodec = aline.Trim(); }
                // 容器
                Exec(FfprobePath, "-v error -show_entries format=format_name -of default=noprint_wrappers=1:nokey=1 \"" + file + "\"", 15000, out o, out e);
                info.FormatName = FirstLine(o);
            }
            catch { }
            return info;
        }

        public static double ProbeDuration(string file)
        {
            if (FfprobePath == null) return 0;
            try
            {
                string o, e;
                Exec(FfprobePath, "-v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 \"" + file + "\"", 15000, out o, out e);
                foreach (string line in o.Split('\n'))
                {
                    double d;
                    if (double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0) return d;
                }
            }
            catch { }
            return 0;
        }

        // ---------------------------------------------------------------- 参数拼装

        public static readonly string[] VideoTargets = { "MP4 (H.264)", "MKV (H.264)", "MOV (H.264)", "AVI (MPEG-4)", "WEBM (VP9)", "FLV (H.264)", "GIF 动图" };
        public static readonly string[] AudioTargets = { "MP3", "M4A (AAC)", "AAC", "WAV", "FLAC", "OGG (Vorbis)" };
        public static readonly string[] QualityPresets = { "原样复制（不重编码，最快）", "高质量", "标准", "小体积" };
        public static readonly string[] Resolutions = { "保持原始", "1080p", "720p", "480p", "竖屏 720×1280" };

        public static string ExtOf(string target)
        {
            if (target.StartsWith("MP4")) return ".mp4";
            if (target.StartsWith("MKV")) return ".mkv";
            if (target.StartsWith("MOV")) return ".mov";
            if (target.StartsWith("AVI")) return ".avi";
            if (target.StartsWith("WEBM")) return ".webm";
            if (target.StartsWith("FLV")) return ".flv";
            if (target.StartsWith("GIF")) return ".gif";
            if (target == "MP3") return ".mp3";
            if (target.StartsWith("M4A")) return ".m4a";
            if (target == "AAC") return ".aac";
            if (target == "WAV") return ".wav";
            if (target == "FLAC") return ".flac";
            if (target.StartsWith("OGG")) return ".ogg";
            return ".mp4";
        }

        public static bool IsAudioTarget(string target) { return Array.IndexOf(AudioTargets, target) >= 0; }

        /// <summary>拼 ffmpeg 参数（不含输出 -y/-progress）</summary>
        public static string BuildArgs(string input, string output, string target, string quality, string resolution)
        {
            var a = new StringBuilder();
            a.Append("-y -hide_banner -nostdin -i \"").Append(input).Append("\" ");

            bool audio = IsAudioTarget(target);
            // 音频目标不能“原样复制”：换的容器装不下原编码（m4a 的 AAC 塞不进 mp3），会直接失败
            bool copy = quality.StartsWith("原样复制") && !target.StartsWith("GIF") && !audio;

            if (audio)
            {
                a.Append("-vn ");
                if (target == "MP3") a.Append(copy ? "-c:a copy " : "-c:a libmp3lame -q:a " + (quality == "高质量" ? "0" : quality == "小体积" ? "5" : "2") + " ");
                else if (target.StartsWith("M4A")) a.Append(copy ? "-c:a copy " : "-c:a aac -b:a " + (quality == "高质量" ? "256k" : quality == "小体积" ? "96k" : "160k") + " ");
                else if (target == "AAC") a.Append(copy ? "-c:a copy " : "-c:a aac -b:a " + (quality == "高质量" ? "256k" : quality == "小体积" ? "96k" : "160k") + " ");
                else if (target == "WAV") a.Append("-c:a pcm_s16le ");
                else if (target == "FLAC") a.Append("-c:a flac -compression_level " + (quality == "小体积" ? "8" : "5") + " ");
                else if (target.StartsWith("OGG")) a.Append("-c:a libvorbis -q:a " + (quality == "高质量" ? "7" : quality == "小体积" ? "3" : "5") + " ");
            }
            else if (target.StartsWith("GIF"))
            {
                string scale = resolution == "1080p" ? "scale=-2:1080" : resolution == "720p" ? "scale=-2:720" : resolution == "480p" ? "scale=-2:480" : "scale=-2:480";
                a.Append("-an -vf \"").Append(scale).Append(",fps=12,split[a][b];[a]palettegen[p];[b][p]paletteuse\" ");
            }
            else if (copy)
            {
                a.Append("-map 0:v:0? -map 0:a:0? -c copy ");
                if (target.StartsWith("MP4") || target.StartsWith("MOV")) a.Append("-movflags +faststart ");
            }
            else
            {
                string crf = quality == "高质量" ? "19" : quality == "小体积" ? "28" : "23";
                string preset = quality == "高质量" ? "slow" : quality == "小体积" ? "veryfast" : "medium";
                a.Append("-map 0:v:0? -map 0:a:0? ");
                if (target.StartsWith("WEBM")) a.Append("-c:v libvpx-vp9 -crf ").Append(crf).Append(" -b:v 0 -row-mt 1 -c:a libopus -b:a 128k ");
                else if (target.StartsWith("AVI")) a.Append("-c:v mpeg4 -q:v ").Append(quality == "高质量" ? "2" : quality == "小体积" ? "8" : "4").Append(" -c:a libmp3lame -b:a 128k ");
                else a.Append("-c:v libx264 -preset ").Append(preset).Append(" -crf ").Append(crf).Append(" -pix_fmt yuv420p -c:a aac -b:a 128k ");
                if (target.StartsWith("MP4") || target.StartsWith("MOV")) a.Append("-movflags +faststart ");
                if (target.StartsWith("FLV")) a.Append("-ar 44100 ");
                if (resolution != "保持原始")
                {
                    string vf = resolution == "1080p" ? "scale=-2:1080"
                              : resolution == "720p" ? "scale=-2:720"
                              : resolution == "480p" ? "scale=-2:480"
                              : "scale=720:-2";
                    a.Append("-vf \"").Append(vf).Append("\" ");
                }
            }
            a.Append("\"").Append(output).Append("\"");
            return a.ToString();
        }

        /// <summary>跑一次转换；progress 回调 0-100（未知时长时给 -1）</summary>
        public static bool Convert(string input, string output, string target, string quality, string resolution,
                                   double seconds, Action<int> progress, CancellationToken ct, out string error)
        {
            error = null;
            LastTolerant = false;
            if (!Available) { error = "没找到 ffmpeg.exe"; return false; }
            string args = BuildArgs(input, output, target, quality, resolution);

            string err1;
            if (RunFfmpeg(args, output, seconds, progress, ct, out err1))
            {
                if (progress != null) progress(100);
                return File.Exists(output);
            }
            if (err1 == "已取消") { error = err1; return false; }

            // 严格模式整段失败时再试一次：放宽解码容错，很多“只坏了几帧”的文件能救回来
            string tolerant = "-err_detect ignore_err -max_error_rate 1.0 -fflags +discardcorrupt " + args;
            string err2;
            if (RunFfmpeg(tolerant, output, seconds, progress, ct, out err2))
            {
                LastTolerant = true;
                if (progress != null) progress(100);
                return File.Exists(output);
            }
            if (err2 == "已取消") { error = err2; return false; }

            // 两次都失败：抽样解码前 2 秒确认是不是源文件的问题，再把 ffmpeg 原文翻成人话
            string why;
            bool decodable = CanDecode(input, out why);
            error = Diagnose(err2.Length > 0 ? err2 : err1, decodable, why);
            try
            {
                string raw = (err2.Length > 0 ? err2 : err1) ?? "";
                Log.Warn("音视频转换失败：" + Path.GetFileName(input) + " | 抽样解码" + (decodable ? "正常" : "也失败") + " | " + Shorten(raw, 800));
            }
            catch { }
            return false;
        }

        /// <summary>上一次转换是否靠“容错模式”救回来的（界面上说明一句）</summary>
        public static bool LastTolerant { get; private set; }

        // 抽样解码前 2 秒：顺利解出来说明源文件没坏，问题在编码/输出侧
        public static bool CanDecode(string file, out string why)
        {
            why = null;
            if (!Available || string.IsNullOrEmpty(file)) return false;
            try
            {
                string o, e;
                Exec(FfmpegPath, "-hide_banner -nostdin -v error -t 2 -i \"" + file + "\" -vn -f null -", 20000, out o, out e);
                string all = ((o ?? "") + "\n" + (e ?? "")).Trim();
                if (all.Length == 0) return true;
                why = Excerpt(all);
                return false;
            }
            catch (Exception ex) { why = ex.Message; return false; }
        }

        // 把 ffmpeg 的英文报错翻成用户能看懂的结论（附一小段原文）
        public static string Diagnose(string raw, bool decodable, string decodeWhy)
        {
            string t = raw ?? "";
            string rawPart = Excerpt(!decodable && !string.IsNullOrEmpty(decodeWhy) ? decodeWhy : t);

            bool decodeBroken = t.Contains("Prediction is not allowed") || t.Contains("invalid band type")
                || t.Contains("Decode error rate") || t.Contains("Error submitting packet to decoder")
                || t.Contains("Reserved bit set") || t.Contains("channel element")
                || (!decodable && t.Contains("Invalid data found when processing input"));

            if (decodeBroken)
                return "源文件的音轨数据坏了、或不是标准 AAC/MP3（ffmpeg 解不出来，这种文件换个播放器一般也没声）。"
                     + "建议重新下载或换个来源的源文件。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("moov atom not found"))
                return "文件没下载完或已损坏（找不到 moov 头），换一个完整的源文件。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("No such file or directory") || t.Contains("Error opening input"))
                return "源文件打不开：可能已被移动/删除，或路径里有程序不认的字符。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("No space left on device"))
                return "磁盘空间不足，换个输出目录或清理磁盘后再试。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("Permission denied") || t.Contains("being used by another process") || t.Contains("Device or resource busy"))
                return "文件被别的程序占用（播放器/同步盘/杀软），关掉占用它的程序再试。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("Unknown encoder") || t.Contains("Encoder not found") || t.Contains("Unknown decoder"))
                return "本机这版 ffmpeg 没带对应的编码器，换个目标格式（如 MP3 / MP4）再试。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("not supported in container") || t.Contains("Could not write header"))
                return "目标容器装不下源的编码，换目标格式或改用重编码（别选「原样复制」）。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("Nothing was written into output file") || t.Contains("Output file is empty"))
                return "一个数据包都没写出来——源文件解不了码，或里面没有能用的音视频轨。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            if (t.Contains("Output file #0 does not contain any stream"))
                return "产物里没有音视频轨（源文件缺对应的流）。" + (rawPart.Length > 0 ? " 原始信息：" + rawPart : "");
            return (rawPart.Length > 0 ? rawPart : "ffmpeg 执行失败，但没有给出原因。");
        }

        // 日志去重、截断：同一句重复几十遍没有意义
        static string Excerpt(string log)
        {
            if (string.IsNullOrEmpty(log)) return "";
            var seen = new List<string>();
            foreach (string raw in log.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line == "Conversion failed!") continue;
                if (seen.Contains(line)) continue;
                seen.Add(line);
                if (seen.Count >= 2) break;
            }
            if (seen.Count == 0) return "";
            string s = string.Join(" | ", seen.ToArray());
            return s.Length <= 220 ? s : s.Substring(0, 220) + "…";
        }

        // 真正执行一次 ffmpeg，失败时删掉半成品
        static bool RunFfmpeg(string args, string output, double seconds, Action<int> progress, CancellationToken ct, out string error)
        {
            error = null;
            string cmdline = "-hide_banner -nostdin -y -progress pipe:1 -nostats -loglevel error " + args;
            try
            {
                var psi = new ProcessStartInfo(FfmpegPath, cmdline)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                var errBuf = new StringBuilder();
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        // out_time_ms=1234567（单位其实还是“微秒”）
                        if (e.Data.StartsWith("out_time_ms=") || e.Data.StartsWith("out_time_us="))
                        {
                            string v = e.Data.Substring(e.Data.IndexOf('=') + 1);
                            long us;
                            if (long.TryParse(v, out us) && seconds > 0 && progress != null)
                            {
                                double done = us / 1000000.0;
                                int pct = (int)Math.Max(0, Math.Min(99, done * 100.0 / seconds));
                                progress(pct);
                            }
                        }
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (errBuf) errBuf.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    while (!p.HasExited)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try { p.Kill(); } catch { }
                            try { if (File.Exists(output)) File.Delete(output); } catch { }
                            error = "已取消";
                            return false;
                        }
                        p.WaitForExit(200);
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                    {
                        string msg;
                        lock (errBuf) msg = errBuf.ToString().Trim();
                        error = Shorten(msg, 600);
                        if (string.IsNullOrEmpty(error)) error = "ffmpeg 退出码 " + p.ExitCode;
                        try { if (File.Exists(output)) File.Delete(output); } catch { }
                        return false;
                    }
                }
                return File.Exists(output);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // ---------------------------------------------------------------- 私有工具

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            foreach (string raw in s.Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length > 0) return t;
            }
            return null;
        }

        static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.Replace("\r", "").Replace("\n", " ⏎ ");
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        static void Exec(string exe, string args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = stderr = "";
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                var so = new StringBuilder();
                var se = new StringBuilder();
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) se.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                stdout = so.ToString();
                stderr = se.ToString();
            }
        }
    }
}