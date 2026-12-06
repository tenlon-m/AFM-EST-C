using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 把「帮我把 D:\Music 里的 *.m4a 转成 MP3」这类句子解析成本机操作。
    /// 先解析成一份看得懂的说明，用户确认后才真跑，跑完把结果写回对话区。
    /// 解析不出来的句子一律返回 null，照旧交给模型正常回答。
    /// </summary>
    public class AiCommand
    {
        public string Kind;          // media / image / zip / hash
        public string Dir;           // 源目录
        public string Pattern;       // *.m4a，可为空
        public string Format;        // MP3 / JPEG
        public bool Recursive;
        public string Note;          // 解析时的小提醒
        public bool DirFromPrompt;   // 路径是否来自用户原话
        public List<string> Files = new List<string>();

        static readonly string[] AudioTargets = { "MP3", "M4A", "AAC", "WAV", "FLAC", "OGG" };
        static readonly string[] VideoTargets = { "MP4", "MKV", "MOV", "AVI", "WEBM", "FLV" };
        static readonly string[] ImageTargets = { "PNG", "JPEG", "JPG", "BMP", "GIF", "TIFF" };

        static readonly string[] AudioExts = { ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus", ".wma", ".amr", ".aiff", ".ape" };
        static readonly string[] VideoExts = { ".mp4", ".mkv", ".mov", ".avi", ".webm", ".flv", ".wmv", ".m4v", ".ts", ".mpg", ".mpeg", ".rmvb", ".3gp" };
        static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico" };
        static readonly string[] MediaExts = AudioExts.Concat(VideoExts).ToArray();

        // ---------------------------------------------------------------- 解析

        public static AiCommand Parse(string raw, string currentDir, List<string> selected)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string text = raw.Trim().Replace('＊', '*');
            if (text.Length < 4) return null;
            string low = text.ToLowerInvariant();

            string wZip, wHash, wConv;
            int kZip = IndexOfAny(low, new[] { "压缩", "打包" }, out wZip);
            int kHash = IndexOfAny(low, new[] { "md5", "sha256", "哈希", "校验值", "校验和" }, out wHash);
            int kConv = IndexOfAny(low, new[] { "转换", "转成", "转为", "转码", "导出为", "换个格式", "换成", "变成" }, out wConv);

            // 三个动作里取最靠前的那个；都没有就不是指令
            string kind = null; int kw = -1;
            if (kConv >= 0 && (kw < 0 || kConv < kw)) { kw = kConv; kind = "convert"; }
            if (kHash >= 0 && (kw < 0 || kHash < kw)) { kw = kHash; kind = "hash"; }
            if (kZip >= 0 && (kw < 0 || kZip < kw)) { kw = kZip; kind = "zip"; }
            if (kind == null) return null;

            var cmd = new AiCommand();
            string path = null;
            int at;
            string cand = ExtractPath(text, out at);
            if (!string.IsNullOrEmpty(cand))
            {
                path = TrimPath(cand);
                cmd.DirFromPrompt = true;
            }
            if (path == null && (low.Contains("当前") || low.Contains("此文件夹") || low.Contains("这个文件夹") || low.Contains("当前目录") || low.Contains("这里")))
            {
                path = currentDir;
                cmd.DirFromPrompt = true;
            }
            if (low.Contains("包含子文件夹") || low.Contains("递归") || low.Contains("所有子")) cmd.Recursive = true;

            bool pathIsFile = path != null && File.Exists(path) && !Directory.Exists(path);
            if (path == null)
            {
                path = currentDir;
                cmd.Note = "没指定路径，按当前窗格目录算。";
            }
            if (path == null || (!Directory.Exists(path) && !File.Exists(path)))
            {
                cmd.Dir = path;
                cmd.Kind = "bad";
                cmd.Note = "没找到这个目录：" + path;
                return cmd;
            }
            cmd.Dir = pathIsFile ? Path.GetDirectoryName(path) : path;

            if (kind == "convert")
            {
                string head = kw > 0 ? low.Substring(0, kw) : "";
                string tail = kw < low.Length ? low.Substring(kw) : "";

                string target = FirstFormat(tail);
                if (target == null) return null;   // 没说转成什么格式，交给模型

                // 源扩展名：动作词之前最后一个出现的音视频/图片扩展名
                string srcExt = null; int best = -1;
                foreach (string e in MediaExts.Concat(ImageExts).Distinct())
                {
                    int k = head.LastIndexOf(e, StringComparison.Ordinal);
                    if (k > best) { best = k; srcExt = e; }
                }
                // 用户常写成“m4a 转 mp3”（不带点）：再按裸扩展名找一次
                if (srcExt == null)
                {
                    foreach (string e in MediaExts.Concat(ImageExts).Distinct())
                    {
                        string bare = e.Substring(1);
                        int k = head.LastIndexOf(bare, StringComparison.Ordinal);
                        if (k < 0) continue;
                        if (k > 0 && IsAsciiWord(head[k - 1])) continue;
                        int after = k + bare.Length;
                        if (after < head.Length && IsAsciiWord(head[after])) continue;
                        if (k > best) { best = k; srcExt = e; }
                    }
                }
                if (srcExt == null && pathIsFile)
                {
                    string pe = Path.GetExtension(path).ToLowerInvariant();
                    if (MediaExts.Contains(pe) || ImageExts.Contains(pe)) srcExt = pe;
                }

                bool imageWord = low.Contains("图片") || low.Contains("图像") || low.Contains("照片") || low.Contains("截图");
                bool imageSrc = srcExt != null && ImageExts.Contains(srcExt);
                bool isImage = ImageTargets.Contains(target) && (imageWord || imageSrc);

                cmd.Kind = isImage ? "image" : "media";
                cmd.Format = isImage ? (target == "JPG" ? "JPEG" : target) : target;
                cmd.Pattern = srcExt != null ? "*" + srcExt : null;

                if (pathIsFile) cmd.Files.Add(path);
                else Collect(cmd);
                return cmd;
            }

            // 压缩 / 校验：路径是文件就只处理它，否则该目录下的文件
            if (pathIsFile) cmd.Files.Add(path);
            else if (selected != null && selected.Count > 0) cmd.Files.AddRange(selected);
            else Collect(cmd, null);
            cmd.Kind = kind;
            return cmd;
        }

        static void Collect(AiCommand cmd, string pattern = null)
        {
            string pat = pattern != null ? pattern : cmd.Pattern;
            string wantExt = cmd.Pattern != null ? cmd.Pattern.Substring(1) : null;
            try
            {
                var opt = cmd.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                IEnumerable<string> all = pat != null ? Directory.EnumerateFiles(cmd.Dir, pat, opt) : Directory.EnumerateFiles(cmd.Dir, "*", opt);
                var list = new List<string>();
                foreach (string f in all)
                {
                    string e = Path.GetExtension(f).ToLowerInvariant();
                    if (wantExt != null && e != wantExt) continue;
                    if (wantExt == null)
                    {
                        if (cmd.Kind == "media" && !MediaExts.Contains(e)) continue;
                        if (cmd.Kind == "image" && !ImageExts.Contains(e)) continue;
                    }
                    list.Add(f);
                }
                list.Sort(StringComparer.CurrentCultureIgnoreCase);
                cmd.Files = list;
            }
            catch (Exception ex) { cmd.Note = "读取目录失败：" + ex.Message; }
        }

        static string FirstFormat(string tail)
        {
            int best = -1; string hit = null;
            foreach (string f in AudioTargets.Concat(VideoTargets).Concat(ImageTargets))
            {
                int k = tail.IndexOf(f.ToLowerInvariant(), StringComparison.Ordinal);
                if (k >= 0 && (best < 0 || k < best)) { best = k; hit = f; }
            }
            return hit;
        }

        static bool IsAsciiWord(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
        }

        static int IndexOfAny(string s, string[] words, out string hit)
        {
            int best = -1; hit = null;
            foreach (string w in words)
            {
                int k = s.IndexOf(w, StringComparison.Ordinal);
                if (k >= 0 && (best < 0 || k < best)) { best = k; hit = w; }
            }
            return best;
        }

        static string ExtractPath(string text, out int at)
        {
            at = -1;
            for (int i = 0; i + 2 < text.Length; i++)
            {
                if (!char.IsLetter(text[i])) continue;
                if (text[i + 1] != ':') continue;
                if (text[i + 2] != '\\' && text[i + 2] != '/') continue;
                if (i > 0 && (IsAsciiWord(text[i - 1]) || text[i - 1] == '\\' || text[i - 1] == '/')) continue;
                at = i;
                return text.Substring(i);
            }
            return null;
        }

        static string TrimPath(string s)
        {
            s = s.Trim().Trim('"', '\'', '“', '”', '「', '」', '《', '》', ' ').Trim();
            int sp = -1;
            for (int i = 0; i < s.Length; i++) if (char.IsWhiteSpace(s[i])) { sp = i; break; }
            if (sp > 0) s = s.Substring(0, sp);
            char[] tail = { '。', '，', ',', '、', '；', ';', '！', '!', '？', '?', ')', '）', ']', '】' };
            s = s.TrimEnd(tail).Trim().Replace('/', '\\');
            if (Directory.Exists(s) || File.Exists(s)) return s;

            // 路径后面直接连着说明文字（中文、无空格）：从长到短找真实存在的最长前缀
            for (int len = s.Length - 1; len >= 3; len--)
            {
                string q = s.Substring(0, len).TrimEnd('\\', ' ');
                if (q.Length >= 3 && (Directory.Exists(q) || File.Exists(q))) return q;
            }
            return s;
        }

        // ---------------------------------------------------------------- 说明

        public string FormatExt()
        {
            if (Kind == "image") return Format == "JPEG" ? ".jpg" : "." + Format.ToLowerInvariant();
            return Media.ExtOf(MediaTarget(Format));
        }

        public string Title()
        {
            if (Kind == "bad") return Note;
            string n = Files.Count + " 个";
            string what = Pattern == null ? "文件" : Pattern;
            if (Kind == "media")
                return "把 " + Dir + " 里的 " + (Pattern == null ? "全部音视频" : what) + "（" + n + "）转成 " + Format
                     + "，输出到各自所在目录，文件名不变、只换扩展名 " + FormatExt() + "。";
            if (Kind == "image")
                return "把 " + Dir + " 里的 " + (Pattern == null ? "全部图片" : what) + "（" + n + "）转成 " + Format
                     + "，输出为 原名_converted" + FormatExt() + "。";
            if (Kind == "zip") return "把 " + Dir + " 里的 " + n + "文件压缩为 ZIP（随后选保存位置）。";
            if (Kind == "hash") return "计算 " + Dir + " 里 " + n + "文件的 MD5 / SHA-256。";
            return "";
        }

        static string MediaTarget(string f)
        {
            if (f == "M4A") return "M4A (AAC)";
            if (f == "OGG") return "OGG (Vorbis)";
            if (f == "MP4") return "MP4 (H.264)";
            if (f == "MKV") return "MKV (H.264)";
            if (f == "MOV") return "MOV (H.264)";
            if (f == "AVI") return "AVI (MPEG-4)";
            if (f == "WEBM") return "WEBM (VP9)";
            if (f == "FLV") return "FLV (H.264)";
            if (f == "GIF") return "GIF 动图";
            return f;
        }

        // ---------------------------------------------------------------- 执行

        /// <summary>执行；返回给对话区显示的结果文本。返回 null 表示用户取消。</summary>
        public string Run(Control owner)
        {
            if (Kind == "bad") return Note;
            if (Files.Count == 0) return "这个目录里没有匹配的文件（" + Dir + (Pattern == null ? "" : " · " + Pattern) + "）。";
            if (Kind == "media") return RunMedia(owner);
            if (Kind == "image") return RunImage(owner);
            if (Kind == "zip")
            {
                Dialogs.Compress(owner, Files.ToArray());
                return "已打开压缩面板（" + Files.Count + " 项），选好 ZIP 保存位置即开始。";
            }
            if (Kind == "hash")
            {
                Dialogs.HashFiles(owner, Files.ToArray());
                return "已打开校验面板（" + Files.Count + " 个文件），MD5 / SHA-256 可直接复制。";
            }
            return null;
        }

        string RunMedia(Control owner)
        {
            string target = MediaTarget(Format);
            if (!Media.Available)
                return "没找到 ffmpeg.exe，没法转。把 ffmpeg 放到 C:\\ffmpeg（保证 C:\\ffmpeg\\bin\\ffmpeg.exe 存在）或本程序目录后重试。";

            string ext = Media.ExtOf(target);
            var jobs = new List<KeyValuePair<string, string>>();
            foreach (string f in Files)
                jobs.Add(new KeyValuePair<string, string>(f, Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + ext)));

            int same = jobs.Count(j => string.Equals(Path.GetFullPath(j.Key), Path.GetFullPath(j.Value), StringComparison.OrdinalIgnoreCase));
            if (same > 0) return "有 " + same + " 个文件的源格式已经是 " + Format + "，不用转（已停止）。";

            bool overwrite = true;
            int conflicts = jobs.Count(j => File.Exists(j.Value));
            if (conflicts > 0)
            {
                var r = Msg.AskOverwrite("目标位置已有 " + conflicts + " 个同名结果文件。\n\n是：覆盖\n否：跳过这些文件\n取消：不做任何操作");
                if (r == DialogResult.Cancel) return null;
                overwrite = r == DialogResult.Yes;
            }

            var errors = new StringBuilder();
            int done = 0, skipped = 0, rescued = 0;
            string firstOut = null;
            var form = new TaskProgressForm("正在转换（" + (Media.IsAudioTarget(target) ? "仅音频" : Format) + "）");
            form.Work = delegate (TaskProgressForm p)
            {
                int idx = 0, total = jobs.Count;
                foreach (var job in jobs)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    idx++;
                    string input = job.Key, output = job.Value;
                    if (!overwrite && File.Exists(output)) { skipped++; continue; }
                    try { Directory.CreateDirectory(Path.GetDirectoryName(output)); } catch { }
                    double dur = Media.ProbeDuration(input);
                    int basePct = (idx - 1) * 100 / total;
                    int span = 100 / total;
                    p.Report(idx + "/" + total + "  " + Path.GetFileName(input) + " → " + Path.GetFileName(output), basePct);
                    string err;
                    bool ok = Media.Convert(input, output, target, "标准", "保持原始", dur,
                        delegate (int pct) { if (pct >= 0) p.Report(idx + "/" + total + "  " + Path.GetFileName(input) + "   " + pct + "%", basePct + pct * span / 100); },
                        p.Cts.Token, out err);
                    if (ok) { done++; if (Media.LastTolerant) rescued++; if (firstOut == null) firstOut = output; }
                    else if (err != "已取消") lock (errors) errors.AppendLine("· " + Path.GetFileName(input) + "  " + err);
                    p.Report(idx + "/" + total + "  完成 " + done + " 个", idx * 100 / total);
                }
            };
            form.Run(owner);

            var sb = new StringBuilder();
            sb.Append("转换完成 ").Append(done).Append(" / ").Append(jobs.Count);
            if (skipped > 0) sb.Append("，跳过 ").Append(skipped);
            if (rescued > 0) sb.Append("（其中 ").Append(rescued).Append(" 个走容错模式）");
            int bad = errors.Length > 0 ? errors.ToString().Split('\n').Count(x => x.Trim().StartsWith("·")) : 0;
            if (bad > 0) sb.Append("，失败 ").Append(bad);
            if (firstOut != null) sb.Append("。输出示例：").Append(firstOut);
            if (bad > 0) sb.Append("\r\n").Append(errors.ToString().Trim()).Append("\r\n（原因已翻成中文；完整输出见 AFM-EST-data\\afm-est.log）");
            return sb.ToString();
        }

        string RunImage(Control owner)
        {
            string fmt = Format == "JPG" ? "JPEG" : Format;
            string ext = fmt == "JPEG" ? ".jpg" : "." + fmt.ToLowerInvariant();
            var jobs = new List<KeyValuePair<string, string>>();
            foreach (string f in Files)
                jobs.Add(new KeyValuePair<string, string>(f, Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + "_converted" + ext)));

            bool overwrite = true;
            int conflicts = jobs.Count(j => File.Exists(j.Value));
            if (conflicts > 0)
            {
                var r = Msg.AskOverwrite("目标位置已有 " + conflicts + " 个同名结果文件。\n\n是：覆盖\n否：跳过这些文件\n取消：不做任何操作");
                if (r == DialogResult.Cancel) return null;
                overwrite = r == DialogResult.Yes;
            }

            var errors = new StringBuilder();
            int done = 0;
            var form = new TaskProgressForm("正在转换图片（→ " + fmt + "）");
            form.Work = delegate (TaskProgressForm p)
            {
                int i = 0;
                foreach (var job in jobs)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    i++;
                    p.Report(i + "/" + jobs.Count + "  " + Path.GetFileName(job.Key), (i - 1) * 100 / jobs.Count);
                    try
                    {
                        if (!overwrite && File.Exists(job.Value)) continue;
                        using (var img = Image.FromFile(job.Key))
                        {
                            try { Directory.CreateDirectory(Path.GetDirectoryName(job.Value)); } catch { }
                            ToolsPanel.SaveImage(img, job.Value, fmt, 92);
                        }
                        done++;
                    }
                    catch (Exception ex) { lock (errors) errors.AppendLine("· " + Path.GetFileName(job.Key) + "  " + ex.Message); }
                    p.Report(i + "/" + jobs.Count + "  完成 " + done + " 个", i * 100 / jobs.Count);
                }
            };
            form.Run(owner);

            var sb = new StringBuilder();
            sb.Append("图片转换完成 ").Append(done).Append(" / ").Append(jobs.Count);
            if (errors.Length > 0) sb.Append("\r\n").Append(errors.ToString().Trim());
            return sb.ToString();
        }
    }
}