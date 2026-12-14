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
        public List<string> Roots = new List<string>();   // 搜索用：要扫的根目录
        public string Keyword;                            // 搜索用：文件名关键字
        public List<string> Pair = new List<string>();    // 对比用：左右两个路径
        public List<string> Hits = new List<string>();    // 搜索命中的文件（供窗格定位）
        public bool AudioOnly;                            // 重复校验：只看音频
        public bool SameNameOnly;                         // 歌单统计：只要“同名不同歌手”
        public string Raw;                                // 原话（统计时用来判断用户点名了哪个格式）
        public string Region = "当前窗格";                 // 这句话针对哪块区域：左窗格 / 右窗格 / 导航栏

        public class SongRow
        {
            public string Title;
            public string Artist;
            public string Path;
        }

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
            return Parse(raw, currentDir, selected, null);
        }

        // otherPaneDir：另一个窗格的当前路径，用来直接对比左右窗格
        public static AiCommand Parse(string raw, string currentDir, List<string> selected, string otherPaneDir)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string text = raw.Trim().Replace('＊', '*');
            if (text.Length < 4) return null;
            string low = text.ToLowerInvariant();

            // 「对比左右窗格的文件区别」这类：不用两个路径，直接拿两个窗格当前目录比
            bool paneCompare = (low.Contains("左右窗格") || low.Contains("两个窗格") || low.Contains("左右两个窗格")
                                || low.Contains("左右窗格文件") || low.Contains("左右两边"))
                               && (low.Contains("对比") || low.Contains("比较") || low.Contains("区别") || low.Contains("差异")
                                   || low.Contains("不同") || low.Contains("差在"));
            if (paneCompare && !string.IsNullOrEmpty(currentDir) && !string.IsNullOrEmpty(otherPaneDir))
            {
                var pc = new AiCommand { Raw = text };
                pc.Kind = "diff";
                pc.Pair.Add(currentDir);
                pc.Pair.Add(otherPaneDir);
                pc.Dir = currentDir;
                return pc;
            }

            string wZip, wHash, wConv, wFind, wDiff, wDup, wSongs;
            int kZip = IndexOfAny(low, new[] { "压缩", "打包" }, out wZip);
            int kHash = IndexOfAny(low, new[] { "md5", "sha256", "哈希", "校验值", "校验和" }, out wHash);
            int kConv = IndexOfAny(low, new[] { "转换", "转成", "转为", "转码", "导出为", "换个格式", "换成", "变成" }, out wConv);
            int kFind = IndexOfAny(low, new[] { "搜索", "搜一下", "搜出", "查找", "找一下", "找出", "列出", "找找" }, out wFind);
            int kDiff = IndexOfAny(low, new[] { "对比", "比较", "差异", "差别", "diff" }, out wDiff);
            int kDup = IndexOfAny(low, new[] { "重复", "重名", "一个歌两份", "duplicate", "一模一样", "内容相同",
                                              "相同内容", "一样的歌", "同样的歌", "同一首歌" }, out wDup);
            int kSongs = IndexOfAny(low, new[] { "歌名", "歌曲", "歌单", "不同人唱", "不同歌手", "翻唱", "几位歌手", "谁唱的" }, out wSongs);

            // 几个动作里取最靠前的那个；都没有就不是指令
            string kind = null; int kw = -1;
            if (kConv >= 0 && (kw < 0 || kConv < kw)) { kw = kConv; kind = "convert"; }
            if (kHash >= 0 && (kw < 0 || kHash < kw)) { kw = kHash; kind = "hash"; }
            if (kZip >= 0 && (kw < 0 || kZip < kw)) { kw = kZip; kind = "zip"; }
            if (kFind >= 0 && (kw < 0 || kFind < kw)) { kw = kFind; kind = "search"; }
            if (kDiff >= 0 && (kw < 0 || kDiff < kw)) { kw = kDiff; kind = "diff"; }
            // 「重复」优先级最高：写成“校验/列出 重复的歌曲”时不该被当成哈希或搜索
            if (kDup >= 0) { kw = kDup; kind = "dup"; }
            // 歌名/歌手统计（“歌名相同但不同人唱”“统计歌曲和歌手”）：
            // 句子里同时有转格式/压缩/哈希/对比时不抢，交给那些动作
            else if (kSongs >= 0 && (low.Contains("歌名") || low.Contains("歌手") || low.Contains("歌曲") || low.Contains("歌单")
                     || low.Contains("不同人") || low.Contains("翻唱") || low.Contains("谁唱"))
                     && kConv < 0 && kZip < 0 && kHash < 0 && kDiff < 0)
            { kw = kSongs; kind = "songs"; }
            // 本机文件类型统计（“左窗格不同类型文件各有多少个”“多少 m4a、多少 MP3”）：
            // 只要没有转格式/压缩/哈希/对比/重复/歌单这些更明确的动作，就按统计处理
            bool wantsCount = low.Contains("多少") || low.Contains("几个") || low.Contains("几种") || low.Contains("统计")
                              || low.Contains("数量") || low.Contains("各有多") || low.Contains("有多少");
            bool wantsType = low.Contains("类型") || low.Contains("格式") || low.Contains("扩展名") || low.Contains("种类")
                             || low.Contains("文件数") || low.Contains("文件") || low.Contains("文件夹") || AiPlan.HasExtWord(low);
            int kStats = (wantsCount && wantsType && kConv < 0 && kZip < 0 && kHash < 0 && kDiff < 0 && kDup < 0 && kSongs < 0) ? 0 : -1;
            if (kStats >= 0) { kw = 0; kind = "stats"; }
            if (kind == null) return null;

            var cmd = new AiCommand { Raw = text };
            if (kind == "dup") return ParseDup(text, low, cmd, currentDir);
            if (kind == "songs") return ParseSongs(text, low, cmd, currentDir);
            if (kind == "stats") return ParseStats(text, low, cmd, currentDir);
            if (kind == "search") return ParseSearch(text, low, cmd, currentDir);
            if (kind == "diff") return ParseDiff(text, low, cmd, currentDir);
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

        static AiCommand ParseDiff(string text, string low, AiCommand cmd, string currentDir)
        {
            var all = ExtractPaths(text);
            var ok = new List<string>();
            foreach (string p in all)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (!Directory.Exists(p) && !File.Exists(p)) continue;
                if (!ok.Contains(p)) ok.Add(p);
            }
            bool cur = low.Contains("当前") || low.Contains("此文件夹") || low.Contains("当前目录") || low.Contains("这里");
            if (ok.Count >= 2) { cmd.Pair.Add(ok[0]); cmd.Pair.Add(ok[1]); }
            else if (ok.Count == 1 && cur && !string.IsNullOrEmpty(currentDir)) { cmd.Pair.Add(currentDir); cmd.Pair.Add(ok[0]); }
            else return null;    // 凑不齐两个路径，交给模型问清楚

            bool d1 = Directory.Exists(cmd.Pair[0]), d2 = Directory.Exists(cmd.Pair[1]);
            if (d1 != d2)
            {
                cmd.Kind = "bad";
                cmd.Note = "一个是文件、一个是文件夹，没法直接对比。";
                return cmd;
            }
            cmd.Kind = "diff";
            cmd.Dir = d1 ? cmd.Pair[0] : Path.GetDirectoryName(cmd.Pair[0]);
            return cmd;
        }

        // 从一句话里抠出所有“X:\...”路径（能带中文），逐个用存在性校正尾部多出来的说明文字
        static List<string> ExtractPaths(string text)
        {
            var list = new List<string>();
            int i = 0;
            while (i < text.Length - 2)
            {
                int at;
                string cand = ExtractPath(text.Substring(i), out at);
                if (at < 0) break;
                int abs = i + at;
                string p = TrimPath(text.Substring(abs));
                if (!string.IsNullOrEmpty(p)) list.Add(p);
                i = abs + (p != null ? Math.Max(1, Math.Min(p.Length, text.Length - abs)) : 1);
            }
            return list;
        }

        static AiCommand ParseSearch(string text, string low, AiCommand cmd, string currentDir)
        {
            cmd.Kind = "search";
            cmd.Recursive = true;

            bool all = low.Contains("本机") || low.Contains("全盘") || low.Contains("所有盘") || low.Contains("所有硬盘")
                    || low.Contains("整个电脑") || low.Contains("电脑上") || low.Contains("全部磁盘") || low.Contains("每个盘")
                    || low.Contains("所有磁盘");
            string path = null; int at;
            string cand = ExtractPath(text, out at);
            if (!string.IsNullOrEmpty(cand)) { path = TrimPath(cand); cmd.DirFromPrompt = true; }
            if (path == null && (low.Contains("当前") || low.Contains("此文件夹") || low.Contains("这个文件夹") || low.Contains("当前目录") || low.Contains("这里")))
            { path = currentDir; cmd.DirFromPrompt = true; }

            if (path != null && (Directory.Exists(path) || File.Exists(path)))
            {
                string d = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                cmd.Dir = d;
                cmd.Roots.Add(d);
            }
            else if (all)
            {
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (di.IsReady && (di.DriveType == DriveType.Fixed || di.DriveType == DriveType.Removable))
                            cmd.Roots.Add(di.RootDirectory.FullName);
                    }
                    catch { }
                }
                cmd.Dir = "本机所有磁盘";
                if (cmd.Roots.Count == 0) { cmd.Kind = "bad"; cmd.Note = "没找到可搜索的磁盘。"; return cmd; }
            }
            else
            {
                if (string.IsNullOrEmpty(currentDir)) { cmd.Kind = "bad"; cmd.Note = "没说搜哪儿，也没法确定当前目录。"; return cmd; }
                cmd.Dir = currentDir;
                cmd.Roots.Add(currentDir);
                cmd.Note = "没指定范围，按当前窗格目录搜（含子文件夹）。";
            }

            // 要找什么：*.ext → 裸扩展名 → 引号里的名字
            string ext = null;
            int star = low.IndexOf("*.", StringComparison.Ordinal);
            if (star >= 0)
            {
                int j = star + 2;
                var sb = new System.Text.StringBuilder();
                while (j < low.Length && IsAsciiWord(low[j])) { sb.Append(low[j]); j++; }
                if (sb.Length > 0) ext = "." + sb.ToString();
            }
            if (ext == null)
            {
                string[] allExts = MediaExts.Concat(ImageExts).Concat(new[] { ".txt", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".zip", ".7z", ".rar", ".exe", ".iso", ".json", ".csv", ".lrc", ".log" }).Distinct().ToArray();
                int best = -1;
                foreach (string e in allExts)
                {
                    string bare = e.Substring(1);
                    int k = low.IndexOf(bare, StringComparison.Ordinal);
                    while (k >= 0)
                    {
                        bool okL = k == 0 || !IsAsciiWord(low[k - 1]);
                        int after = k + bare.Length;
                        bool okR = after >= low.Length || !IsAsciiWord(low[after]);
                        if (okL && okR) { if (best < 0 || k < best) { best = k; ext = e; } break; }
                        k = low.IndexOf(bare, k + 1, StringComparison.Ordinal);
                    }
                }
            }
            if (ext != null) cmd.Pattern = "*" + ext;
            else
            {
                string q = QuotedText(text);
                if (!string.IsNullOrEmpty(q)) cmd.Keyword = q;
            }
            if (cmd.Pattern == null && string.IsNullOrEmpty(cmd.Keyword)) return null;   // 不知道找什么，交给模型
            return cmd;
        }

        // 「校验 D:\Music\雷鬼版 里重复的歌曲，并列出来」——按 大小 + 首尾指纹 找内容相同的文件
        static AiCommand ParseDup(string text, string low, AiCommand cmd, string currentDir)
        {
            cmd.Kind = "dup";
            string path = null; int at;
            string cand = ExtractPath(text, out at);
            if (!string.IsNullOrEmpty(cand)) { path = TrimPath(cand); cmd.DirFromPrompt = true; }
            if (path == null && (low.Contains("当前") || low.Contains("此文件夹") || low.Contains("这个文件夹")
                || low.Contains("当前目录") || low.Contains("当前窗格") || low.Contains("这里")))
            { path = currentDir; cmd.DirFromPrompt = true; }

            // 默认连子文件夹一起查（歌多半按专辑分子目录）；说“只看这一层/不含子文件夹”才只看本层
            cmd.Recursive = true;
            if (low.Contains("不含子") || low.Contains("不看子") || low.Contains("只要当前层") || low.Contains("只看这一层")
                || low.Contains("不要子文件") || low.Contains("仅当前目录"))
                cmd.Recursive = false;

            // 只看音频还是看全部文件
            cmd.AudioOnly = low.Contains("歌曲") || low.Contains("音乐") || low.Contains("音频") || low.Contains("歌");

            if (path == null)
            {
                path = currentDir;
                cmd.Note = "没写目录，按当前窗格目录查。";
            }
            if (path == null || (!Directory.Exists(path) && !File.Exists(path)))
            {
                cmd.Dir = path;
                cmd.Kind = "bad";
                cmd.Note = "没找到这个目录：" + (path ?? "(空)");
                return cmd;
            }
            cmd.Dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            return cmd;
        }

        // 「统计 D:\Music\雷鬼版 里歌名相同但不同人唱的歌曲」——读音频标签再按歌名分组
        static AiCommand ParseSongs(string text, string low, AiCommand cmd, string currentDir)
        {
            cmd.Kind = "songs";
            cmd.AudioOnly = true;
            string path = null; int at;
            string cand = ExtractPath(text, out at);
            if (!string.IsNullOrEmpty(cand)) { path = TrimPath(cand); cmd.DirFromPrompt = true; }
            if (path == null && (low.Contains("当前") || low.Contains("此文件夹") || low.Contains("这个文件夹")
                || low.Contains("当前目录") || low.Contains("当前窗格") || low.Contains("这里")))
            { path = currentDir; cmd.DirFromPrompt = true; }

            cmd.Recursive = true;
            if (low.Contains("不含子") || low.Contains("不看子") || low.Contains("只要当前层") || low.Contains("只看这一层")
                || low.Contains("不要子文件") || low.Contains("仅当前目录"))
                cmd.Recursive = false;

            cmd.SameNameOnly = low.Contains("同名") || low.Contains("歌名相同") || low.Contains("同一个歌名")
                || low.Contains("不同人") || low.Contains("不同歌手") || low.Contains("翻唱")
                || low.Contains("几个人唱") || low.Contains("几位歌手");

            if (path == null)
            {
                path = currentDir;
                cmd.Note = "没写目录，按当前窗格目录查。";
            }
            if (path == null || (!Directory.Exists(path) && !File.Exists(path)))
            {
                cmd.Dir = path;
                cmd.Kind = "bad";
                cmd.Note = "没找到这个目录：" + (path ?? "(空)");
                return cmd;
            }
            cmd.Dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            return cmd;
        }

        static string QuotedText(string text)
        {
            string[] pairs = { "“”", "\"\"", "「」", "‘’" };
            foreach (string p in pairs)
            {
                int a = text.IndexOf(p[0]);
                int b = text.IndexOf(p[1], a + 1);
                if (a >= 0 && b > a + 1) return text.Substring(a + 1, b - a - 1).Trim();
            }
            return null;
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

        // ---------------------------------------------------------------- 由模型的结构化计划构造指令

        static bool TakeDir(AiCommand cmd, string path, bool recursive)
        {
            if (string.IsNullOrEmpty(path) || (!Directory.Exists(path) && !File.Exists(path)))
            {
                cmd.Dir = path;
                cmd.Kind = "bad";
                cmd.Note = "没找到这个路径：" + (string.IsNullOrEmpty(path) ? "(空)" : path);
                return false;
            }
            cmd.Dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            cmd.Recursive = recursive;
            return true;
        }

        /// <summary>模型给出的 {action,path,...} → 本程序能跑的指令；认不出就返回 null</summary>
        public static AiCommand FromPlan(AiPlan plan)
        {
            if (plan == null) return null;
            string a = (plan.Action ?? "").Trim().ToLowerInvariant();
            if (a.Length == 0 || a == "none") return null;
            var cmd = new AiCommand();
            cmd.DirFromPrompt = !string.IsNullOrEmpty(plan.Path);

            if (a == "search")
            {
                cmd.Kind = "search";
                cmd.Recursive = true;
                if (!string.IsNullOrEmpty(plan.Path) && (Directory.Exists(plan.Path) || File.Exists(plan.Path)))
                {
                    cmd.Dir = Directory.Exists(plan.Path) ? plan.Path : Path.GetDirectoryName(plan.Path);
                    cmd.Roots.Add(cmd.Dir);
                }
                else
                {
                    foreach (DriveInfo di in DriveInfo.GetDrives())
                    {
                        try
                        {
                            if (di.IsReady && (di.DriveType == DriveType.Fixed || di.DriveType == DriveType.Removable))
                                cmd.Roots.Add(di.RootDirectory.FullName);
                        }
                        catch { }
                    }
                    cmd.Dir = "本机所有磁盘";
                    if (cmd.Roots.Count == 0) { cmd.Kind = "bad"; cmd.Note = "没找到可搜索的磁盘。"; return cmd; }
                }
                if (!string.IsNullOrEmpty(plan.Ext)) cmd.Pattern = "*" + plan.Ext;
                if (!string.IsNullOrEmpty(plan.Keyword)) cmd.Keyword = plan.Keyword;
                if (cmd.Pattern == null && string.IsNullOrEmpty(cmd.Keyword)) return null;
                return cmd;
            }

            if (a == "stats")
            {
                cmd.Kind = "stats";
                cmd.Raw = "";
                if (!TakeDir(cmd, plan.Path, plan.Recursive)) return cmd;
                return cmd;
            }

            if (a == "dup")
            {
                cmd.Kind = "dup";
                cmd.AudioOnly = plan.AudioOnly;
                if (!TakeDir(cmd, plan.Path, plan.Recursive)) return cmd;
                return cmd;
            }

            if (a == "songs")
            {
                cmd.Kind = "songs";
                cmd.AudioOnly = true;
                cmd.SameNameOnly = plan.SameName;
                if (!TakeDir(cmd, plan.Path, plan.Recursive)) return cmd;
                return cmd;
            }

            if (a == "diff")
            {
                cmd.Kind = "diff";
                cmd.Pair.Add(plan.Path);
                cmd.Pair.Add(plan.Path2);
                if (string.IsNullOrEmpty(plan.Path) || string.IsNullOrEmpty(plan.Path2)
                    || (!Directory.Exists(plan.Path) && !File.Exists(plan.Path))
                    || (!Directory.Exists(plan.Path2) && !File.Exists(plan.Path2)))
                {
                    cmd.Kind = "bad";
                    cmd.Note = "对比需要两个真实存在的路径，模型只给出了：" + plan.Path + " ｜ " + plan.Path2;
                    return cmd;
                }
                cmd.Dir = Directory.Exists(plan.Path) ? plan.Path : Path.GetDirectoryName(plan.Path);
                return cmd;
            }

            if (a == "convert")
            {
                string fmt = (plan.Target ?? "").Trim().TrimStart('.').ToUpperInvariant();
                if (fmt == "JPG") fmt = "JPEG";
                bool isImage = ImageTargets.Contains(fmt);
                bool isMedia = AudioTargets.Contains(fmt) || VideoTargets.Contains(fmt);
                if (!isImage && !isMedia) return null;
                cmd.Kind = isImage ? "image" : "media";
                cmd.Format = fmt;
                if (!string.IsNullOrEmpty(plan.Ext)) cmd.Pattern = "*" + plan.Ext;
                if (!TakeDir(cmd, plan.Path, plan.Recursive)) return cmd;
                Collect(cmd);
                return cmd;
            }

            if (a == "zip" || a == "md5")
            {
                cmd.Kind = a == "zip" ? "zip" : "hash";
                if (!TakeDir(cmd, plan.Path, plan.Recursive)) return cmd;
                Collect(cmd);
                return cmd;
            }
            return null;
        }

        // ---------------------------------------------------------------- 文件类型统计

        static AiCommand ParseStats(string text, string low, AiCommand cmd, string currentDir)
        {
            string dir = currentDir;
            string cand;
            int at;
            cand = ExtractPath(text, out at);
            if (!string.IsNullOrEmpty(cand))
            {
                string p = TrimPath(cand);
                if (Directory.Exists(p)) { dir = p; cmd.DirFromPrompt = true; }
                else if (File.Exists(p)) { dir = Path.GetDirectoryName(p); cmd.DirFromPrompt = true; }
            }
            if (string.IsNullOrEmpty(dir)) { cmd.Kind = "bad"; cmd.Note = "不知道该统计哪个目录。"; return cmd; }
            cmd.Kind = "stats";
            cmd.Dir = dir;
            cmd.Recursive = low.Contains("包含子文件夹") || low.Contains("含子文件夹") || low.Contains("递归") || low.Contains("所有子");
            return cmd;
        }

        string RunStats(Control owner)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            int totalFiles = 0, totalDirs = 0;
            long totalBytes = 0;
            var opt = Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var form = new TaskProgressForm("正在统计 " + Dir + " 里的文件类型");
            form.Work = delegate (TaskProgressForm p)
            {
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(Dir, "*", opt))
                    {
                        if (p.Cts.IsCancellationRequested) return;
                        totalDirs++;
                    }
                    foreach (string f in Directory.EnumerateFiles(Dir, "*", opt))
                    {
                        if (p.Cts.IsCancellationRequested) return;
                        string ext = Path.GetExtension(f);
                        if (string.IsNullOrEmpty(ext)) ext = "(无扩展名)";
                        ext = ext.ToLowerInvariant();
                        int n; sizes.TryGetValue(ext, out long sz);
                        counts.TryGetValue(ext, out n);
                        counts[ext] = n + 1;
                        long len = 0;
                        try { len = new FileInfo(f).Length; } catch { }
                        sizes[ext] = sz + len;
                        totalFiles++; totalBytes += len;
                        if (totalFiles % 200 == 0) p.Report("已统计 " + totalFiles + " 个文件…", -1);
                    }
                }
                catch (Exception ex) { Log.Warn("统计失败: " + ex.Message); }
            };
            form.Run(owner);
            if (counts.Count == 0) return Dir + " 里没有文件（" + (Recursive ? "含子文件夹" : "只看这一层") + "）。";

            var sb = new StringBuilder();
            sb.AppendLine("【" + (DirFromPrompt ? Dir : Region + " " + Dir) + "】" + (Recursive ? "含子文件夹" : "只看这一层"));
            sb.AppendLine("合计 " + totalFiles + " 个文件 · " + totalDirs + " 个文件夹 · 共 " + Fmt.Size(totalBytes));
            sb.AppendLine();
            foreach (var kv in counts.OrderByDescending(k => k.Value))
                sb.AppendLine("  " + kv.Key.PadRight(12) + kv.Value.ToString().PadLeft(6) + " 个   "
                              + Fmt.Size(sizes.ContainsKey(kv.Key) ? sizes[kv.Key] : 0));

            // 用户点名了某个格式，就把那一条先单独说清楚
            string named = null;
            string lowText = (Raw ?? "").ToLowerInvariant();
            // 用户点了多个格式时，按在句子里出现的先后顺序取第一个（“多少 m4a？多少 MP3？”先答 m4a）
            int bestAt = int.MaxValue;
            foreach (string e in AudioExts.Concat(VideoExts).Concat(ImageExts))
            {
                int pos = lowText.IndexOf(e.TrimStart('.'), StringComparison.Ordinal);
                if (pos >= 0 && pos < bestAt) { bestAt = pos; named = e; }
            }
            if (named == null) named = AiPlan.FirstExtWord(lowText);
            if (!string.IsNullOrEmpty(named) && counts.ContainsKey(named))
                sb.AppendLine().AppendLine("你问的 " + named + "：" + counts[named] + " 个，共 " + Fmt.Size(sizes[named]) + "。");

            try
            {
                string outPath = Path.Combine(AppPaths.DataDir, "文件类型统计.txt");
                File.WriteAllText(outPath, sb.ToString(), System.Text.Encoding.UTF8);
                sb.AppendLine().AppendLine("完整清单已存：" + outPath);
            }
            catch { }
            return sb.ToString().TrimEnd();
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
            if (Kind == "search")
            {
                string where = Roots.Count > 1 ? "本机 " + Roots.Count + " 个磁盘" : (Roots.Count > 0 ? Roots[0] : Dir);
                string aim = Pattern != null ? Pattern : "名字含「" + Keyword + "」";
                return "搜索 " + where + " 里的 " + aim + "（含子文件夹）。";
            }
            if (Kind == "diff")
                return "对比 " + Pair[0] + "\r\n与 " + Pair[1] + "\r\n（" + (Directory.Exists(Pair[0]) ? "文件夹逐个文件比" : "两个文件逐行比") + "）";
            if (Kind == "dup")
                return "校验 " + Dir + " 里重复的" + (AudioOnly ? "歌曲" : "文件")
                     + "（" + (Recursive ? "含子文件夹" : "只看这一层") + "）：先按文件大小分组，同大小的再算 首 512KB + 尾 512KB 内容指纹，"
                     + "指纹相同的算重复；文件名相同但内容不同的也单独列一份。只读扫描，不会删任何文件。";
            if (Kind == "stats")
                return "统计 " + Dir + " 里各类文件的数量和大小（" + (Recursive ? "含子文件夹" : "只看这一层") + "）：按扩展名分组，只读扫描，不改任何文件。";
            if (Kind == "songs")
                return (SameNameOnly ? "统计 " + Dir + " 里【歌名相同、但不同歌手唱的】歌曲" : "统计 " + Dir + " 里的歌曲（歌名 / 歌手）")
                     + "（" + (Recursive ? "含子文件夹" : "只看这一层") + "）：逐首读音频标签里的 歌名 和 歌手"
                     + "（M4A/MP4 读 ©nam·©ART，MP3 读 ID3，FLAC 读 Vorbis；读不到就按「歌手 - 歌名」拆文件名），"
                     + "再按歌名分组。只读，不改文件。";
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
            if (Kind == "search") return RunSearch(owner);
            if (Kind == "diff") return RunDiff(owner);
            if (Kind == "dup") return RunDup(owner);
            if (Kind == "songs") return RunSongs(owner);
            if (Kind == "stats") return RunStats(owner);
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

        string RunSongs(Control owner)
        {
            var rows = new List<SongRow>();
            var noTag = new List<string>();
            var form = new TaskProgressForm("正在读 " + Dir + " 里每首歌的歌名和歌手");
            form.Work = delegate (TaskProgressForm p)
            {
                var opt = Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                int n = 0;
                try
                {
                    foreach (string f in Directory.EnumerateFiles(Dir, "*", opt))
                    {
                        if (p.Cts.IsCancellationRequested) return;
                        if (!AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                        n++;
                        if (n % 20 == 0) p.Report("已读 " + n + " 首…", -1);
                        string title, artist;
                        AudioTags.Read(f, out title, out artist);
                        rows.Add(new SongRow { Title = title, Artist = artist, Path = f });
                        if (string.IsNullOrWhiteSpace(artist)) noTag.Add(f);
                    }
                }
                catch { }
            };
            form.Run(owner);

            var sb = new StringBuilder();
            if (rows.Count == 0)
            {
                sb.Append("扫描 ").Append(Dir).Append("：没有音频文件。");
                return sb.ToString();
            }
            sb.Append("扫描 ").Append(Dir).Append("：").Append(rows.Count).Append(" 首（")
              .Append(Recursive ? "含子文件夹" : "只看这一层").Append("）");
            if (noTag.Count > 0) sb.Append("；其中 ").Append(noTag.Count).Append(" 首没有歌手标签，已按文件名拆");
            sb.AppendLine();

            // 歌名归一后分组：括号里的版本/后缀不影响“是不是同一首歌”
            foreach (var r in rows) r.Title = r.Title ?? "";
            var groups = rows.GroupBy(r => SongKey(r.Title)).ToList();
            var sameName = groups
                .Select(g => new { Key = g.Key, Rows = g.ToList() })
                .Select(x => new { x.Key, x.Rows, Artists = x.Rows.Select(r => (r.Artist ?? "").Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() })
                .Where(x => x.Rows.Count > 1 && x.Artists.Count > 1)
                .OrderByDescending(x => x.Artists.Count)
                .ToList();

            if (SameNameOnly)
            {
                if (sameName.Count == 0)
                    sb.Append("没有找到“歌名相同、歌手不同”的歌（共 ").Append(groups.Count).Append(" 个歌名，" + rows.Count + " 首）。");
                else
                {
                    sb.Append("歌名相同、歌手不同的有 ").Append(sameName.Count).Append(" 首（组）：");
                    int k = 0;
                    foreach (var g in sameName)
                    {
                        k++;
                        if (k > 20) { sb.Append("\r\n…（其余 ").Append(sameName.Count - 20).Append(" 组见清单文件）"); break; }
                        sb.Append("\r\n\r\n").Append(k).Append(". 《").Append(SongDisplay(g.Rows[0].Title)).Append("》 —— ")
                          .Append(g.Artists.Count).Append(" 位歌手：").Append(string.Join("、", g.Artists.ToArray()));
                        foreach (var r in g.Rows)
                            sb.Append("\r\n     ").Append(string.IsNullOrWhiteSpace(r.Artist) ? "(无歌手标签)" : r.Artist)
                              .Append("  ·  ").Append(r.Path);
                    }
                }
            }
            else
            {
                sb.Append("共 ").Append(groups.Count).Append(" 个歌名、")
                  .Append(rows.Select(r => (r.Artist ?? "").Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count())
                  .Append(" 位歌手；其中歌名相同但歌手不同的 ").Append(sameName.Count).Append(" 组。");
                int k = 0;
                foreach (var g in sameName)
                {
                    k++;
                    if (k > 10) { sb.Append("\r\n…（其余 ").Append(sameName.Count - 10).Append(" 组见清单文件）"); break; }
                    sb.Append("\r\n  · 《").Append(SongDisplay(g.Rows[0].Title)).Append("》：").Append(string.Join("、", g.Artists.ToArray()));
                }
            }

            // 清单落盘
            try
            {
                string outFile = Path.Combine(AppPaths.DataDir, SameNameOnly ? "同名不同歌手.txt" : "歌单.txt");
                var full = new StringBuilder();
                full.Append("歌曲标签统计  ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).AppendLine();
                full.Append("目录 ").Append(Dir).Append("（").Append(Recursive ? "含子文件夹" : "只看这一层").Append("）").AppendLine();
                full.Append("歌曲 ").Append(rows.Count).Append(" 首，歌名 ").Append(groups.Count).Append(" 个").AppendLine();
                full.AppendLine();
                full.AppendLine("== 歌名相同、歌手不同 ==");
                if (sameName.Count == 0) full.AppendLine("（没有）");
                foreach (var g in sameName)
                {
                    full.Append("《").Append(SongDisplay(g.Rows[0].Title)).Append("》  ").Append(g.Artists.Count).Append(" 位：")
                        .Append(string.Join("、", g.Artists.ToArray())).AppendLine();
                    foreach (var r in g.Rows) full.AppendLine("    " + (r.Artist ?? "(无)") + "  ·  " + r.Path);
                    full.AppendLine();
                }
                full.AppendLine("== 全部歌曲 ==");
                foreach (var r in rows.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase))
                    full.AppendLine((r.Artist ?? "(无歌手)") + "  -  " + r.Title + "    " + r.Path);
                File.WriteAllText(outFile, full.ToString(), Encoding.UTF8);
                sb.Append("\r\n\r\n完整清单：").Append(outFile);
            }
            catch { }

            var main = owner != null ? owner.FindForm() as MainForm : null;
            if (main != null)
            {
                string aim = sameName.Count > 0 ? sameName[0].Rows[0].Path : rows[0].Path;
                try { main.LocateInLeftPane(aim); sb.Append("\r\n已在左窗格定位：").Append(Path.GetFileName(aim)); } catch { }
            }
            sb.Append("\r\n（只读统计：标签读不到时会按「歌手 - 歌名」拆文件名，想改标签可以用工具面板的功能，或告诉我按文件名统计。）");
            return sb.ToString();
        }

        // 歌名归一：忽略大小写、空格、BOM，去掉结尾的「(雷鬼版)」「- 伴奏」「Remix」这类版本标记，
// 这样「爱江山更爱美人 (雷鬼版)」和「爱江山更爱美人」会被认成同一首歌
        static string SongKey(string title)
        {
            string n = (title ?? "").Replace("\uFEFF", "").Replace("\u200B", "").ToLowerInvariant();
            n = n.Replace('（', '(').Replace('）', ')').Replace('【', '[').Replace('】', ']').Replace('　', ' ');
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ");
            n = n.Trim();
            // 反复去掉结尾的括号说明：(雷鬼版) (伴奏) [Live] …
            for (int i = 0; i < 3; i++)
            {
                string m = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[\(\[](?:[^\(\)\[\]]{1,20})[\)\]]\s*$", "");
                if (m == n) break;
                n = m;
            }
            // 去掉结尾的版本词（不带括号直接连着的写法）
            n = System.Text.RegularExpressions.Regex.Replace(n,
                @"\s*[-_—·]?\s*(雷鬼版|雷鬼|伴奏版|伴奏|现场版|翻唱版|翻唱|remix|dj版|舞曲版|新版|完整版)\s*$", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"[\s\-_—·]+$", "");
            return n.Trim();
        }

        // 显示用的歌名：去掉结尾的版本标记，但保留原来的大小写和写法
        static string SongDisplay(string title)
        {
            string n = (title ?? "").Replace("\uFEFF", "").Replace("\u200B", "").Trim();
            for (int i = 0; i < 3; i++)
            {
                string m = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[\(（\[【](?:[^\(\)（）\[\]【】]{1,20})[\)）\]】]\s*$", "");
                if (m == n) break;
                n = m;
            }
            n = System.Text.RegularExpressions.Regex.Replace(n,
                @"\s*[-_—·]?\s*(雷鬼版|雷鬼|伴奏版|伴奏|现场版|翻唱版|翻唱|remix|dj版|舞曲版|新版|完整版)\s*$", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"[\s\-_—·]+$", "");
            return n.Trim().Length == 0 ? (title ?? "") : n.Trim();
        }

        const int MaxHits = 3000;

        // ---------------------------------------------------------------- 重复校验

        // 同大小再比内容：首 512KB + 尾 512KB + 长度一起做 SHA-256
        static string Fingerprint(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16))
            {
                long len = fs.Length;
                byte[] sizeBuf = BitConverter.GetBytes(len);
                sha.TransformBlock(sizeBuf, 0, sizeBuf.Length, null, 0);
                int chunk = (int)Math.Min(512 * 1024, len);
                var buf = new byte[chunk];
                int read = fs.Read(buf, 0, chunk);
                if (read > 0) sha.TransformBlock(buf, 0, read, null, 0);
                if (len > chunk)
                {
                    fs.Seek(-chunk, SeekOrigin.End);
                    read = fs.Read(buf, 0, chunk);
                    if (read > 0) sha.TransformBlock(buf, 0, read, null, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "");
            }
        }

        // 文件名归一：去掉 “(1)”“（副本）”“- 副本”“_1” 这类尾巴，用来认“同一首歌的不同版本”
        static string NameKey(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant().Trim();
            // 全角括号/空格先统一，省得「（雷鬼版）」和「(雷鬼版)」被当成两首歌
            n = n.Replace('（', '(').Replace('）', ')').Replace('【', '[').Replace('】', ']')
                 .Replace('　', ' ').Replace('\t', ' ');
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[\(\[]\s*(副本|复件|copy|副本\s*\d+|\d+)\s*[\)\]]\s*$", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[-_—－]\s*(副本|复件|copy)\s*$", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[-_—－]\s*\d{1,3}\s*$", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*([\(\)\[\]])\s*", "$1");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[-_—－]\s*", "-");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ");
            return n.Trim();
        }

        string RunDup(Control owner)
        {
            string what = AudioOnly ? "音频" : "文件";
            var all = new List<string>();
            var groups = new List<List<string>>();     // 内容相同的分组
            var sameNameDiff = new List<List<string>>(); // 同名但内容不同
            long totalBytes = 0;
            int denied = 0, sizeGroups = 0;

            var form = new TaskProgressForm("正在校验 " + Dir + " 里的重复" + (AudioOnly ? "歌曲" : "文件"));
            form.Work = delegate (TaskProgressForm p)
            {
                var opt = Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                // 1) 收文件 + 按大小分组（大小不同的绝不可能是同一份内容）
                var bySize = new Dictionary<long, List<string>>();
                int seen = 0;
                try
                {
                    foreach (string f in Directory.EnumerateFiles(Dir, "*", opt))
                    {
                        if (p.Cts.IsCancellationRequested) return;
                        seen++;
                        if (seen % 200 == 0) p.Report("已看 " + seen + " 个文件，候选 " + all.Count + " 个…", -1);
                        string e = Path.GetExtension(f).ToLowerInvariant();
                        if (AudioOnly && !AudioExts.Contains(e)) continue;
                        FileInfo fi;
                        try { fi = new FileInfo(f); } catch { continue; }
                        if (fi.Length <= 0) continue;
                        totalBytes += fi.Length;
                        all.Add(f);
                        List<string> l;
                        if (!bySize.TryGetValue(fi.Length, out l)) { l = new List<string>(); bySize[fi.Length] = l; }
                        l.Add(f);
                    }
                }
                catch { denied++; }

                // 2) 只对“同大小且不止一个”的组算指纹
                var sizeCand = bySize.Where(kv => kv.Value.Count > 1).ToList();
                sizeGroups = sizeCand.Count;
                int done = 0;
                foreach (var kv in sizeCand)
                {
                    if (p.Cts.IsCancellationRequested) return;
                    done++;
                    p.Report("比对第 " + done + " / " + sizeCand.Count + " 组（同大小 " + SizeText(kv.Key) + "）…",
                             sizeCand.Count > 0 ? done * 100 / sizeCand.Count : -1);
                    var byHash = new Dictionary<string, List<string>>();
                    foreach (string f in kv.Value)
                    {
                        string h;
                        try { h = Fingerprint(f); } catch { continue; }
                        List<string> l;
                        if (!byHash.TryGetValue(h, out l)) { l = new List<string>(); byHash[h] = l; }
                        l.Add(f);
                    }
                    foreach (var g in byHash.Values) if (g.Count > 1) groups.Add(g);
                }

                // 3) 名字一样或只差“(1)/- 副本/_1”这类尾巴，但内容不同：多半是同曲不同版本
                foreach (var byName in all.GroupBy(x => NameKey(x)))
                {
                    var list = byName.ToList();
                    if (list.Count < 2) continue;
                    var fp = new HashSet<string>();
                    foreach (string f in list) { try { fp.Add(Fingerprint(f)); } catch { } }
                    if (fp.Count > 1) sameNameDiff.Add(list);
                }
            };
            form.Run(owner);

            var sb = new StringBuilder();
            sb.Append("扫描 ").Append(Dir).Append("：").Append(all.Count).Append(" 个").Append(what).Append("（")
              .Append(Recursive ? "含子文件夹" : "只看这一层").Append("），共 ").Append(SizeText(totalBytes));
            if (denied > 0) sb.Append("；").Append(denied).Append(" 处无权限已跳过");
            sb.AppendLine();

            long waste = 0;
            foreach (var g in groups) { try { waste += new FileInfo(g[0]).Length * (g.Count - 1); } catch { } }
            if (groups.Count == 0)
            {
                sb.Append("没发现内容重复的").Append(what).Append("（同大小再比首尾内容的组共 ").Append(sizeGroups).Append(" 个，均已排除）。");
            }
            else
            {
                sb.Append("发现 ").Append(groups.Count).Append(" 组重复，多占 ").Append(SizeText(waste)).Append("：");
                var sorted = groups.OrderByDescending(g => { try { return new FileInfo(g[0]).Length * (g.Count - 1); } catch { return 0; } }).ToList();
                int shown = 0;
                foreach (var g in sorted)
                {
                    shown++;
                    long one = 0; try { one = new FileInfo(g[0]).Length; } catch { }
                    sb.Append("\r\n\r\n").Append("第 ").Append(shown).Append(" 组（").Append(g.Count).Append(" 个 · 每个 ")
                      .Append(SizeText(one)).Append("）");
                    if (shown <= 5)
                        foreach (string f in g) sb.Append("\r\n  · ").Append(f);
                    else if (shown == 6)
                        sb.Append("\r\n  …（其余 ").Append(sorted.Count - 5).Append(" 组只在清单文件里列出）");
                }
            }

            if (sameNameDiff.Count > 0)
            {
                sb.Append("\r\n\r\n同一首歌的多个版本 / 多种格式（名字一样或只差尾巴，内容不同，别当重复删）：")
                  .Append(sameNameDiff.Count).Append(" 组");
                int k = 0;
                foreach (var g in sameNameDiff)
                {
                    k++;
                    if (k > 5) { sb.Append("\r\n  …（其余 ").Append(sameNameDiff.Count - 5).Append(" 组见清单文件）"); break; }
                    sb.Append("\r\n  · ").Append(Path.GetFileName(g[0]));
                    foreach (string f in g)
                    {
                        long len = 0; try { len = new FileInfo(f).Length; } catch { }
                        sb.Append("\r\n      ").Append(f).Append("   ").Append(SizeText(len));
                    }
                }
            }

            // 完整清单落盘，供你逐条核
            try
            {
                string outFile = Path.Combine(AppPaths.DataDir, AudioOnly ? "重复歌曲.txt" : "重复文件.txt");
                var full = new StringBuilder();
                full.Append("重复校验 ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).AppendLine();
                full.Append("目录 ").Append(Dir).Append("（").Append(Recursive ? "含子文件夹" : "只看这一层").Append("）").AppendLine();
                full.Append("扫描 ").Append(all.Count).Append(" 个").Append(what).Append("，共 ").Append(SizeText(totalBytes)).AppendLine();
                full.Append("判定方式：同大小 + 首 512KB + 尾 512KB + 长度 的 SHA-256 一致").AppendLine();
                full.Append("重复组 ").Append(groups.Count).Append(" 个，多占 ").Append(SizeText(waste)).AppendLine();
                int i = 0;
                foreach (var g in groups.OrderByDescending(g => { try { return new FileInfo(g[0]).Length * (g.Count - 1); } catch { return 0; } }))
                {
                    i++;
                    full.AppendLine();
                    full.Append("第 ").Append(i).Append(" 组（").Append(g.Count).Append(" 个）").AppendLine();
                    foreach (string f in g) full.AppendLine("  " + f);
                }
                if (sameNameDiff.Count > 0)
                {
                    full.AppendLine();
                    full.AppendLine("同一首歌的多个版本 / 多种格式（名字一样或只差尾巴，内容不同）：");
                    foreach (var g in sameNameDiff)
                    {
                        full.AppendLine("  " + Path.GetFileName(g[0]));
                        foreach (string f in g) full.AppendLine("      " + f);
                    }
                }
                File.WriteAllText(outFile, full.ToString(), Encoding.UTF8);
                sb.Append("\r\n\r\n完整清单：").Append(outFile);
            }
            catch { }

            // 在左窗格定位第一组里的第一个文件，方便直接看/删
            var main = owner != null ? owner.FindForm() as MainForm : null;
            if (main != null)
            {
                string aim = groups.Count > 0 ? groups[0][0] : (sameNameDiff.Count > 0 ? sameNameDiff[0][0] : null);
                if (aim != null)
                {
                    try
                    {
                        main.LocateInLeftPane(aim);
                        sb.Append("\r\n已在左窗格定位：").Append(Path.GetFileName(aim));
                    }
                    catch { }
                }
            }
            sb.Append("\r\n（只读扫描，没有删除任何文件；确认哪份不要了，用窗格里 Delete 或 Shift+Delete 删，回收站还能捞回来。）");
            return sb.ToString();
        }

        bool MatchName(string name)
        {
            if (Pattern != null)
                return string.Equals(Path.GetExtension(name), Pattern.Substring(1), StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(Keyword))
                return name.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) >= 0;
            return false;
        }

        static string SizeText(long n)
        {
            if (n >= 1073741824L) return (n / 1073741824.0).ToString("0.##") + " GB";
            if (n >= 1048576L) return (n / 1048576.0).ToString("0.#") + " MB";
            if (n >= 1024L) return (n / 1024.0).ToString("0.#") + " KB";
            return n + " B";
        }

        string RunDiff(Control owner)
        {
            string a = Pair[0], b = Pair[1];
            bool da = Directory.Exists(a), db = Directory.Exists(b);
            if (da != db) return "一个是文件、一个是文件夹，没法直接比。";
            string text = da ? DiffFolders(a, b) : DiffFiles(a, b);
            var main = owner != null ? owner.FindForm() as MainForm : null;
            if (main != null)
            {
                try
                {
                    main.StartDiff(a, b);
                    return text + "\r\n\r\n完整对照已在右侧「对比」栏打开（红=仅左有、绿=仅右有，可导出报告）。";
                }
                catch { }
            }
            return text;
        }

        // 两个文件：文本按行比，其它按大小/MD5 比
        string DiffFiles(string a, string b)
        {
            var sb = new StringBuilder();
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            sb.Append("文件对比\r\n").Append(a).Append("\r\n↔ ").Append(b).Append("\r\n");
            sb.Append("大小：").Append(SizeText(fa.Length)).Append(" ↔ ").Append(SizeText(fb.Length)).Append("\r\n");

            bool canText = IsTextExt(a) && IsTextExt(b) && fa.Length < 4 * 1024 * 1024 && fb.Length < 4 * 1024 * 1024;
            if (canText)
            {
                string[] la = ReadAllLinesSafe(a);
                string[] lb = ReadAllLinesSafe(b);
                if (la != null && lb != null)
                {
                    sb.Append("行数：").Append(la.Length).Append(" 行 ↔ ").Append(lb.Length).Append(" 行\r\n");
                    int[] diff;
                    var lines = LineDiff(la, lb, out diff);
                    if (lines != null)
                    {
                        sb.Append("相同 ").Append(diff[0]).Append(" 行，仅左有 ").Append(diff[1]).Append(" 行，仅右有 ").Append(diff[2]).Append(" 行。");
                        if (diff[1] == 0 && diff[2] == 0) return sb.Append("\r\n内容逐行一致。").ToString();
                        sb.Append("\r\n前几处差异：");
                        int shown = 0;
                        foreach (string l in lines)
                        {
                            if (shown++ >= 8) break;
                            sb.Append("\r\n· ").Append(l);
                        }
                        if (lines.Count > 8) sb.Append("\r\n… 另有 ").Append(lines.Count - 8).Append(" 处");
                        return sb.ToString();
                    }
                }
            }
            // 二进制或太大：比大小 + MD5
            bool same = fa.Length == fb.Length && Md5Of(a) == Md5Of(b);
            sb.Append(same ? "两个文件内容完全相同（MD5 一致）。" : "两个文件内容不同（MD5 或大小不一致）。");
            if (!same && fa.Length == fb.Length) sb.Append("\r\n大小相同但内容不同，说明不是同一份文件。");
            return sb.ToString();
        }

        // 两个文件夹：按相对路径 + 大小比
        string DiffFolders(string a, string b)
        {
            var ma = MapDir(a);
            var mb = MapDir(b);
            long sizeA = 0, sizeB = 0;
            foreach (var v in ma.Values) sizeA += v;
            foreach (var v in mb.Values) sizeB += v;

            var onlyA = new List<string>();
            var onlyB = new List<string>();
            var diffSize = new List<string>();
            int same = 0;
            foreach (var kv in ma)
            {
                long o;
                if (!mb.TryGetValue(kv.Key, out o)) onlyA.Add(kv.Key);
                else if (o != kv.Value) diffSize.Add(kv.Key);
                else same++;
            }
            foreach (string k in mb.Keys) if (!ma.ContainsKey(k)) onlyB.Add(k);

            var sb = new StringBuilder();
            sb.Append("文件夹对比\r\n").Append(a).Append("\r\n↔ ").Append(b).Append("\r\n");
            sb.Append("左侧 ").Append(ma.Count).Append(" 个文件（").Append(SizeText(sizeA)).Append("），右侧 ")
              .Append(mb.Count).Append(" 个（").Append(SizeText(sizeB)).Append("）\r\n");
            sb.Append("同名同大小 ").Append(same).Append("，仅左有 ").Append(onlyA.Count)
              .Append("，仅右有 ").Append(onlyB.Count).Append("，大小不同 ").Append(diffSize.Count).Append("。");

            AppendList(sb, "仅左有", onlyA);
            AppendList(sb, "仅右有", onlyB);
            if (diffSize.Count > 0)
            {
                sb.Append("\r\n大小不同：");
                int n = 0;
                foreach (string k in diffSize)
                {
                    if (n++ >= 8) { sb.Append("\r\n… 另有 ").Append(diffSize.Count - 8).Append(" 个"); break; }
                    sb.Append("\r\n· ").Append(k).Append("   ").Append(SizeText(ma[k])).Append(" ↔ ").Append(SizeText(mb[k]));
                }
            }
            if (onlyA.Count == 0 && onlyB.Count == 0 && diffSize.Count == 0) sb.Append("\r\n两边的文件名和大小完全一致。");
            return sb.ToString();
        }

        static void AppendList(StringBuilder sb, string title, List<string> list)
        {
            if (list.Count == 0) return;
            sb.Append("\r\n").Append(title).Append("：");
            int n = 0;
            foreach (string k in list)
            {
                if (n++ >= 8) { sb.Append("\r\n… 另有 ").Append(list.Count - 8).Append(" 个"); break; }
                sb.Append("\r\n· ").Append(k);
            }
        }

        static Dictionary<string, long> MapDir(string root)
        {
            var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                try
                {
                    foreach (string f in Directory.EnumerateFiles(d))
                    {
                        string rel = f.Substring(root.Length).TrimStart('\\');
                        try { map[rel] = new FileInfo(f).Length; } catch { map[rel] = 0; }
                    }
                    foreach (string sub in Directory.EnumerateDirectories(d))
                    {
                        try { if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                        stack.Push(sub);
                    }
                }
                catch { }
            }
            return map;
        }

        // 逐行比：先做 LCS；行数太多时退化成“行内容集合”比较
        List<string> LineDiff(string[] la, string[] lb, out int[] stat)
        {
            stat = new int[3];
            var detail = new List<string>();
            int n = la.Length, m = lb.Length;
            if ((long)n * m > 4000000)
            {
                var ca = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (string l in la) { int c; ca.TryGetValue(l, out c); ca[l] = c + 1; }
                var cb = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (string l in lb) { int c; cb.TryGetValue(l, out c); cb[l] = c + 1; }
                int same = 0;
                foreach (var kv in ca) { int c2; cb.TryGetValue(kv.Key, out c2); same += Math.Min(kv.Value, c2); }
                stat[0] = same; stat[1] = n - same; stat[2] = m - same;
                detail.Add("两边行数较多，按行内容集合比较（不标行号）");
                foreach (var kv in ca) { int c2; cb.TryGetValue(kv.Key, out c2); if (kv.Value > c2) detail.Add("仅左：" + Snip(kv.Key)); }
                foreach (var kv in cb) { int c2; ca.TryGetValue(kv.Key, out c2); if (kv.Value > c2) detail.Add("仅右：" + Snip(kv.Key)); }
                return detail;
            }

            int[,] dp = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    dp[i, j] = string.Equals(la[i], lb[j], StringComparison.Ordinal) ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            int sameLines = dp[0, 0];
            stat[0] = sameLines;
            stat[1] = n - sameLines;
            stat[2] = m - sameLines;

            int x = 0, y = 0, lineNoA = 1, lineNoB = 1;
            while (x < n && y < m)
            {
                if (string.Equals(la[x], lb[y], StringComparison.Ordinal)) { x++; y++; lineNoA++; lineNoB++; continue; }
                if (dp[x + 1, y] >= dp[x, y + 1]) { detail.Add("第 " + lineNoA + " 行 仅左：" + Snip(la[x])); x++; lineNoA++; }
                else { detail.Add("第 " + lineNoB + " 行 仅右：" + Snip(lb[y])); y++; lineNoB++; }
                if (detail.Count > 40) break;
            }
            while (x < n && detail.Count <= 40) { detail.Add("第 " + lineNoA + " 行 仅左：" + Snip(la[x])); x++; lineNoA++; }
            while (y < m && detail.Count <= 40) { detail.Add("第 " + lineNoB + " 行 仅右：" + Snip(lb[y])); y++; lineNoB++; }
            return detail;
        }

        static string Snip(string s)
        {
            if (s == null) return "";
            s = s.Replace("\t", " ").Trim();
            return s.Length > 70 ? s.Substring(0, 70) + "…" : (s.Length == 0 ? "（空行）" : s);
        }

        static bool IsTextExt(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            string[] ok = { ".txt", ".md", ".log", ".ini", ".cfg", ".conf", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ts", ".cs", ".py", ".java", ".c", ".cpp", ".h", ".hpp", ".sql", ".bat", ".cmd", ".ps1", ".sh", ".yml", ".yaml", ".csv", ".lrc", ".srt", ".sln", ".csproj", ".props", ".targets" };
            return Array.IndexOf(ok, e) >= 0;
        }

        static string[] ReadAllLinesSafe(string path)
        {
            try
            {
                var enc = Encoding.UTF8;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buf = new byte[Math.Min(fs.Length, 4 * 1024 * 1024)];
                    int read = fs.Read(buf, 0, buf.Length);
                    if (read >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) enc = Encoding.Unicode;
                    else if (read >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) enc = Encoding.UTF8;
                }
                return File.ReadAllLines(path, enc);
            }
            catch { return null; }
        }

        static string Md5Of(string path)
        {
            try
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                using (var fs = File.OpenRead(path))
                {
                    byte[] h = md5.ComputeHash(fs);
                    var sb = new StringBuilder();
                    foreach (byte x in h) sb.Append(x.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "?"; }
        }

        string RunSearch(Control owner)
        {
            string aim = Pattern ?? ("名字含 " + Keyword);
            var hits = Hits;
            hits.Clear();
            int dirs = 0, denied = 0;
            bool capped = false;
            var form = new TaskProgressForm("正在搜索 " + aim);
            form.Work = delegate (TaskProgressForm p)
            {
                var stack = new Stack<string>();
                for (int i = Roots.Count - 1; i >= 0; i--) stack.Push(Roots[i]);
                while (stack.Count > 0)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    string d = stack.Pop();
                    dirs++;
                    if (dirs % 50 == 0) p.Report("已查 " + dirs + " 个文件夹，命中 " + hits.Count + " 个…", -1);
                    try
                    {
                        foreach (string f in Directory.EnumerateFiles(d))
                        {
                            if (!MatchName(Path.GetFileName(f))) continue;
                            lock (hits) hits.Add(f);
                            if (hits.Count >= MaxHits) { capped = true; break; }
                        }
                    }
                    catch { denied++; }
                    if (capped) break;
                    try
                    {
                        foreach (string sub in Directory.EnumerateDirectories(d))
                        {
                            string nm = Path.GetFileName(sub);
                            if (string.Equals(nm, "$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)) continue;
                            if (string.Equals(nm, "System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                            try
                            {
                                if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            }
                            catch { continue; }
                            stack.Push(sub);
                        }
                    }
                    catch { denied++; }
                }
            };
            form.Run(owner);

            var sb = new StringBuilder();
            if (hits.Count == 0)
            {
                sb.Append("搜完 ").Append(dirs).Append(" 个文件夹，没找到 ").Append(aim).Append("。");
                return sb.ToString();
            }
            hits.Sort(StringComparer.OrdinalIgnoreCase);
            sb.Append("命中 ").Append(hits.Count).Append(" 个，扫描 ").Append(dirs).Append(" 个文件夹");
            if (denied > 0) sb.Append("（").Append(denied).Append(" 个目录无权限已跳过）");
            if (capped) sb.Append("；达到上限 ").Append(MaxHits).Append(" 个，只列这些");
            sb.Append("：");
            int show = Math.Min(hits.Count, 20);
            for (int i = 0; i < show; i++)
            {
                string f = hits[i];
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                sb.Append("\r\n· ").Append(f).Append(len > 0 ? "   " + SizeText(len) : "");
            }
            if (hits.Count > show) sb.Append("\r\n… 另有 ").Append(hits.Count - show).Append(" 个未列出");

            // 默认在左侧窗格定位第 1 个结果，省得再自己找一遍
            var main = owner != null ? owner.FindForm() as MainForm : null;
            if (main != null)
            {
                try
                {
                    main.LocateInLeftPane(hits[0]);
                    sb.Append("\r\n已在左窗格定位第 1 个结果：").Append(Path.GetFileName(hits[0]));
                }
                catch { }
            }
            try
            {
                string outFile = Path.Combine(AppPaths.DataDir, "搜索结果.txt");
                var all = new StringBuilder();
                all.Append("搜索 ").Append(aim).AppendLine();
                all.Append("范围 ").Append(string.Join("；", Roots.ToArray())).AppendLine();
                all.Append("命中 ").Append(hits.Count).AppendLine();
                foreach (string f in hits) all.AppendLine(f);
                File.WriteAllText(outFile, all.ToString(), Encoding.UTF8);
                sb.Append("\r\n完整列表：").Append(outFile);
            }
            catch { }
            return sb.ToString();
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