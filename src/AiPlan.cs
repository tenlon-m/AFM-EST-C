using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AfmEst
{
    /// <summary>
    /// 让本地模型把一句人话翻成一条“本机操作”，由程序自己执行。
    /// 模型看不到磁盘，能给的只有“要做什么、对哪个路径做”，真正的读盘/比对/转换都在程序里跑。
    /// 模型答不出合法 JSON 就返回 null，句子照旧走普通问答。
    /// </summary>
    public class AiPlan
    {
        public string Action;     // search / dup / songs / diff / convert / zip / md5 / none
        public string Path;       // 目录或文件
        public string Path2;      // 对比用第二个路径
        public string Target;     // 转换目标格式，如 MP3
        public string Keyword;    // 搜索关键字
        public string Ext;        // 搜索/处理扩展名，如 .mp4
        public bool Recursive;
        public bool SameName = true;
        public bool AudioOnly;          // 是否只看音视频（原话里提到“歌/音乐/音频”）    // songs 用：只列“歌名相同、歌手不同”的一组
        public bool FromModel;          // true=模型给的计划；false=按原话直接判定
        public string Raw;        // 模型原样返回，便于排错

        const string SystemPrompt =
            "你是一个“把中文指令翻译成本机操作”的翻译器。你无法访问文件系统，只输出一条 JSON，不要解释、不要代码块。\n" +
            "可用 action：\n" +
            "search  = 按名字/扩展名查找文件，字段 path, keyword, ext, recursive\n" +
            "dup     = 查找内容重复的文件，字段 path, recursive\n" +
            "songs   = 统计歌曲的歌名/歌手（例如歌名相同不同人唱），字段 path, recursive\n" +
            "stats   = 统计目录里各类文件的数量/大小（例如“左窗格有多少个 m4a”），字段 path, recursive\n" +
            "diff    = 对比两个文件或两个文件夹，字段 path, path2\n" +
            "convert = 转换音视频/图片格式，字段 path, target(MP3/MP4/PNG/JPEG 等), recursive\n" +
            "zip     = 把目录里的文件压缩成 ZIP，字段 path, recursive\n" +
            "md5     = 算目录里文件的 MD5/SHA-256，字段 path, recursive\n" +
            "none    = 这句话不是本机文件操作（闲聊、问概念、让我写代码等）\n" +
            "规则：path 必须是用户原话里出现的绝对路径；用户说“当前文件夹/这里”时 path 留空。" +
            "recursive 默认 true。路径里的分隔符一律用正斜杠 / 写，不要用反斜杠，例如 D:/Music/a。" +
            "只输出 JSON，例如 {\"action\":\"dup\",\"path\":\"D:/Music/a\",\"recursive\":true}";

        public static AiPlan Ask(AiConfig cfg, string text, string currentDir)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.Model) || string.IsNullOrEmpty(cfg.BaseUrl)) return null;
            string url = AiClient.ChatUrl(cfg.BaseUrl);
            string nudge = "";
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string body = BuildBody(cfg.Model, text, nudge);
                try
                {
                    var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                    req.Method = "POST";
                    req.ContentType = "application/json";
                    req.Accept = "application/json";
                    req.Timeout = Math.Max(15, Math.Min(cfg.TimeoutSec, 120)) * 1000;
                    req.ReadWriteTimeout = req.Timeout;
                    req.KeepAlive = false;
                    req.Proxy = null;
                    if (!string.IsNullOrWhiteSpace(cfg.ApiKey)) req.Headers["Authorization"] = "Bearer " + cfg.ApiKey.Trim();
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    req.ContentLength = data.Length;
                    using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                    string resp;
                    using (var r = (System.Net.HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                        resp = sr.ReadToEnd();
                    string content = ExtractContent(resp);
                    var plan = ParseJson(content, currentDir);
                    if (plan != null)
                    {
                        plan = Reconcile(text, plan);
                        plan.FromModel = true;
                        plan.Raw = content;
                        return plan;
                    }
                    // 小模型常把 JSON 写成散文或带坏转义：再要一次，明确要求只给 JSON
                    nudge = "\n上一次你的回复不是一条合法 JSON。请只输出一个 JSON 对象，不要任何解释和代码块，" +
                            "路径用正斜杠 / 分隔。";
                }
                catch (Exception ex)
                {
                    Log.Warn("指令翻译失败: " + ex.Message);
                    return Guess(text, currentDir);
                }
            }
            // 两次都没给出 JSON：不退化成闲聊，按原话自己判一条能执行的操作
            var g = Guess(text, currentDir);
            if (g != null) g.FromModel = false;
            return g;
        }

        /// <summary>不看模型，直接按原话里的路径和关键词判一条操作；判不出返回 null。</summary>
        public static AiPlan Guess(string text, string currentDir)
        {
            string t = text ?? "";
            var paths = FindExistingPaths(t);
            string path = paths.Count > 0 ? paths[0] : null;
            if (string.IsNullOrEmpty(path)) path = currentDir;
            string ext = FindExt(t);
            var p = new AiPlan { Path = TidyPath(path ?? ""), Recursive = true, FromModel = false };
            bool song = ExtOfSong(t);
            bool same = t.Contains("一模一样") || t.Contains("重复") || t.Contains("重名") || t.Contains("相同内容")
                        || t.Contains("内容相同") || t.Contains("同一首") || t.Contains("一样的歌")
                        || t.Contains("同样的歌") || t.Contains("同一首歌") || t.Contains("重复的");

            if (same) { p.Action = "dup"; p.AudioOnly = ExtOfSong(t); return p; }
            // “每位歌手几首”这种是列整份歌单，不是只挑重名
            if (song && (t.Contains("同名") || t.Contains("不同歌手") || t.Contains("不同人唱") || t.Contains("翻唱")
                         || t.Contains("几位歌手") || t.Contains("谁唱的") || t.Contains("歌手") || t.Contains("歌名")))
            {
                p.Action = "songs";
                p.SameName = !WantAllSongs(t);
                return p;
            }
            if ((t.Contains("转换") || t.Contains("转成") || t.Contains("转格式") || t.Contains("另存为")) && !string.IsNullOrEmpty(ext))
            {
                string fmt = TargetFromText(t);
                if (!string.IsNullOrEmpty(fmt)) { p.Action = "convert"; p.Target = fmt; return p; }
            }
            if ((t.Contains("对比") || t.Contains("比较") || t.Contains("差异")) && paths.Count >= 2)
            { p.Action = "diff"; p.Path = paths[0]; p.Path2 = paths[1]; return p; }
            if (t.Contains("压缩") || t.Contains("打包") || t.Contains("zip")) { p.Action = "zip"; return p; }
            if (t.Contains("哈希") || t.Contains("md5") || t.Contains("sha")) { p.Action = "md5"; return p; }
            if ((t.Contains("统计") || t.Contains("多少") || t.Contains("几个") || t.Contains("类型"))
                && (t.Contains("类型") || t.Contains("格式") || t.Contains("扩展名") || !string.IsNullOrEmpty(ext)))
            { p.Action = "stats"; p.Ext = ext; return p; }
            if (!string.IsNullOrEmpty(ext)) { p.Action = "search"; p.Ext = ext; return p; }
            return null;
        }

        static bool WantAllSongs(string t)
        {
            return t.Contains("分组") || t.Contains("按歌手") || t.Contains("每位") || t.Contains("每个歌手")
                   || t.Contains("全部歌曲") || t.Contains("歌单") || t.Contains("所有歌")
                   || t.Contains("有几首") || t.Contains("多少首");
        }

        static bool ExtOfSong(string t)
        {
            return t.Contains("歌") || t.Contains("音乐") || t.Contains("曲") || t.Contains("m4a") || t.Contains("mp3");
        }

        static string TargetFromText(string t)
        {
            string low = t.ToLowerInvariant();
            string[] fmts = { "mp3", "m4a", "wav", "flac", "aac", "ogg", "mp4", "mkv", "mov", "avi", "png", "jpg", "jpeg", "bmp", "gif", "webp" };
            // 取“转成/转为”后面出现的那个格式
            int k = low.IndexOf("转成");
            if (k < 0) k = low.IndexOf("转为");
            if (k < 0) k = low.IndexOf("转换");
            foreach (string f in fmts)
            {
                int pos = k >= 0 ? low.IndexOf(f, Math.Max(0, k), StringComparison.Ordinal) : -1;
                if (pos >= 0) return f == "jpg" ? "JPEG" : (f == "jpeg" ? "JPEG" : f.ToUpperInvariant());
            }
            foreach (string f in fmts) if (low.Contains(f)) return f == "jpg" || f == "jpeg" ? "JPEG" : f.ToUpperInvariant();
            return "";
        }

        public static bool HasExtWord(string t)
        {
            return !string.IsNullOrEmpty(FirstExtWord(t));
        }

        // 原话里点到的第一个扩展名（支持用户写成 m4a 而不带点）
        public static string FirstExtWord(string t)
        {
            string e = FindExt(t ?? "");
            return e;
        }

        static string FindExt(string t)
        {
            string[] known = { ".m4a", ".mp3", ".wav", ".flac", ".aac", ".ogg", ".mp4", ".mkv", ".mov", ".avi", ".flv", ".wmv", ".ts",
                               ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".txt", ".pdf", ".docx", ".xlsx", ".zip" };
            string low = (t ?? "").ToLowerInvariant();
            foreach (string e in known) if (low.Contains(e)) return e;
            // 用户常把扩展名写得没有点：“把 m4a 转成 mp3”
            foreach (string e in known) if (low.Contains(e.TrimStart('.'))) return e;
            return "";
        }

        // 从原话里找出所有真存在的路径：用户常把路径和后面的中文挤在一起（"D:\Music\雷鬼版里有没有…"）
        static List<string> FindExistingPaths(string t)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(t)) return found;
            for (int i = 0; i + 2 < t.Length; i++)
            {
                if (!char.IsLetter(t[i])) continue;
                if (t[i + 1] != ':') continue;
                if (t[i + 2] != '\\' && t[i + 2] != '/') continue;
                string rest = t.Substring(i);
                int cut = rest.IndexOfAny(new[] { '\r', '\n', '"', '?', '？', '，', '。', '；', ';', '！', '!' });
                if (cut > 0) rest = rest.Substring(0, cut);
                rest = rest.Trim().Trim('"', '“', '”', '\'', '`');
                // 从长到短试，直到命中真实目录/文件（把粘在路径后面的中文剥掉）
                for (int len = rest.Length; len >= 3; len--)
                {
                    string cand = rest.Substring(0, len).Replace('/', '\\').TrimEnd('\\', ' ');
                    if (cand.Length < 3) break;
                    try
                    {
                        if (Directory.Exists(cand) || File.Exists(cand))
                        {
                            if (!found.Contains(cand)) found.Add(cand);
                            i += len - 1;   // 跳过这一段，接着找第二个路径
                            break;
                        }
                    }
                    catch { }
                }
            }
            return found;
        }

        // 小模型给出的计划有时“大类对、细节弱”（比如把“内容一模一样”翻成 search 又不给条件），
        // 这里按原话里的关键词把明显跑偏的计划拉回来，避免掉回闲聊。
        static AiPlan Reconcile(string text, AiPlan p)
        {
            if (p == null) return null;
            string t = text ?? "";
            bool saysSame = t.Contains("一模一样") || t.Contains("一样的歌") || t.Contains("相同内容")
                            || t.Contains("内容相同") || t.Contains("重复");
            bool saysSong = t.Contains("歌") || t.Contains("音乐") || t.Contains("曲");
            bool saysDiff = t.Contains("对比") || t.Contains("比较") || t.Contains("差异") || t.Contains("区别");

            // 没给任何搜索条件的 search：按原话猜真正的意图
            if (p.Action == "search" && string.IsNullOrEmpty(p.Keyword) && string.IsNullOrEmpty(p.Ext))
            {
                if (saysSame) { p.Action = "dup"; p.AudioOnly = saysSong; }
                else if (saysSong) { p.Action = "songs"; p.AudioOnly = true; }
                else if (saysDiff) p.Action = "diff";
            }
            if (p.Action == "none")
            {
                if (saysSame) { p.Action = "dup"; p.AudioOnly = saysSong; }
                else if (saysSong) p.Action = "songs";
                else if (saysDiff && !string.IsNullOrEmpty(p.Path2)) p.Action = "diff";
            }
            // 说“同名/不同人唱”的，一定是按歌名分组统计
            if ((t.Contains("同名") || t.Contains("不同人唱") || t.Contains("不同歌手") || t.Contains("翻唱"))
                && (p.Action == "search" || p.Action == "none")) p.Action = "songs";
            if (p.Action == "songs") p.SameName = !WantAllSongs(t);
            return p;
        }

        static string BuildBody(string model, string text, string nudge)
        {
            var sb = new StringBuilder();
            sb.Append("{\"model\":").Append(JsonStr(model));
            sb.Append(",\"stream\":false,\"temperature\":0,\"messages\":[");
            sb.Append("{\"role\":\"system\",\"content\":").Append(JsonStr(SystemPrompt + (nudge ?? ""))).Append("},");
            sb.Append("{\"role\":\"user\",\"content\":").Append(JsonStr(text)).Append("}]}");
            return sb.ToString();
        }

        static string JsonStr(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append(" ");
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        // 兼容 OpenAI 风格的 choices[0].message.content 与 Ollama 原生 message.content
        static string ExtractContent(string resp)
        {
            try
            {
                var root = Json.Obj(Json.Parse(resp));
                var choices = Json.Arr(Get(root, "choices"));
                if (choices.Count > 0)
                {
                    var msg = Json.Obj(Get(Json.Obj(choices[0]), "message"));
                    string c = Json.Get(msg, "content", "");
                    if (!string.IsNullOrEmpty(c)) return c;
                }
                var m2 = Json.Obj(Get(root, "message"));
                string c2 = Json.Get(m2, "content", "");
                if (!string.IsNullOrEmpty(c2)) return c2;
                return Json.Get(root, "response", "");
            }
            catch { return resp ?? ""; }
        }

        static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }

        static AiPlan ParseJson(string content, string currentDir)
        {
            if (string.IsNullOrEmpty(content)) return null;
            int a = content.IndexOf('{');
            int b = content.LastIndexOf('}');
            if (a < 0 || b <= a) return null;
            string body = FixLooseJson(content.Substring(a, b - a + 1));
            var root = TryParse(body);
            // 宽松修一次还不行，就把 JSON 里所有反斜杠都当普通字符读（模型把路径写成 D:\a\b 时常见）
            if (root == null) root = TryParse(body.Replace("\\\\", "\\").Replace("\\\"", "'"));
            if (root == null) return null;
            try
            {
                string action = Json.Get(root, "action", "").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(action)) return null;
                var plan = new AiPlan
                {
                    Action = action,
                    Path = Json.Get(root, "path", "").Trim(),
                    Path2 = Json.Get(root, "path2", "").Trim(),
                    Target = Json.Get(root, "target", "").Trim(),
                    Keyword = Json.Get(root, "keyword", "").Trim(),
                    Ext = Json.Get(root, "ext", "").Trim(),
                    Recursive = true
                };
                object rec = Get(root, "recursive");
                if (rec is bool) plan.Recursive = (bool)rec;
                else if (rec is string) plan.Recursive = !string.Equals((string)rec, "false", StringComparison.OrdinalIgnoreCase);

                // 路径校正：模型偶尔会加引号、反斜杠写少、或者干脆把“当前文件夹”填成空
                plan.Path = TidyPath(plan.Path);
                plan.Path2 = TidyPath(plan.Path2);
                if (string.IsNullOrEmpty(plan.Path) && !string.IsNullOrEmpty(currentDir)) plan.Path = currentDir;
                if (!string.IsNullOrEmpty(plan.Ext) && !plan.Ext.StartsWith(".")) plan.Ext = "." + plan.Ext;
                return plan;
            }
            catch { return null; }
        }

        static Dictionary<string, object> TryParse(string body)
        {
            try { return Json.Obj(Json.Parse(body)); }
            catch { return null; }
        }

        // 修掉小模型常见的坏 JSON：代码块围栏、非法转义（\M）、路径以反斜杠结尾把引号吃掉
        static string FixLooseJson(string s)
        {
            var sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\') { sb.Append(c); continue; }
                if (i + 1 >= s.Length) { sb.Append("\\\\"); continue; }
                char n = s[i + 1];
                bool valid = n == '"' || n == '\\' || n == '/' || n == 'b' || n == 'f' || n == 'n' || n == 'r' || n == 't' || n == 'u';
                if (!valid) { sb.Append("\\\\").Append(n); i++; continue; }
                if (n == '"')
                {
                    // 形如 "...\\" 后面紧跟 , 或 } ：这里的反斜杠其实是目录分隔符，不是转义引号
                    int k = i + 2;
                    while (k < s.Length && (s[k] == ' ' || s[k] == '\r' || s[k] == '\n' || s[k] == '\t')) k++;
                    if (k >= s.Length || s[k] == ',' || s[k] == '}' || s[k] == ']')
                    {
                        sb.Append("\\\\").Append('"');
                        i++;
                        continue;
                    }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string TidyPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            p = p.Trim().Trim('"', '\'', '`', '“', '”', ' ');
            p = p.Replace("/", "\\");
            if (p.Length >= 2 && p[0] == '\\' && p[1] == '\\') return p;      // UNC
            p = p.Replace("\\\\", "\\");
            if (p.EndsWith("\\") && p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }
    }
}