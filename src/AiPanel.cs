using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class ChatMessage
    {
        public string Role;
        public string Content;
        public List<string> Images;     // 图像 data URI，只随当前这一轮发送（下一轮自动清空，避免重复上传）
        public ChatMessage(string role, string content) { Role = role; Content = content; }
    }

    public class AiModelInfo
    {
        public string Id;
        public long Size;
        public string Modified;
        public override string ToString() { return Id; }
    }

    public static class AiClient
    {
        public static string ChatUrl(string baseUrl)
        {
            string b = (baseUrl ?? "").Trim().TrimEnd('/');
            if (b.Length == 0) b = "http://127.0.0.1:11434/v1";
            if (b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return b;
            if (b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return b + "/chat/completions";
            if (b.IndexOf("/v1/", StringComparison.OrdinalIgnoreCase) >= 0) return b;
            return b + "/v1/chat/completions";
        }

        public static string ModelsUrl(string baseUrl)
        {
            string c = ChatUrl(baseUrl);
            return c.Substring(0, c.Length - "/chat/completions".Length) + "/models";
        }

        public static string RootUrl(string baseUrl)
        {
            string b = (baseUrl ?? "").Trim().TrimEnd('/');
            if (b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                b = b.Substring(0, b.Length - "/chat/completions".Length);
            if (b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                b = b.Substring(0, b.Length - 3);
            return b.TrimEnd('/');
        }

        static HttpWebRequest Create(string url, AiConfig cfg)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.ContentType = "application/json";
            req.Accept = "application/json";
            req.Timeout = Math.Max(5, cfg.TimeoutSec) * 1000;
            req.ReadWriteTimeout = Math.Max(5, cfg.TimeoutSec) * 1000;
            req.KeepAlive = false;
            req.Proxy = null;
            if (!string.IsNullOrWhiteSpace(cfg.ApiKey))
                req.Headers["Authorization"] = "Bearer " + cfg.ApiKey.Trim();
            return req;
        }

        public static List<AiModelInfo> ListModels(AiConfig cfg)
        {
            var list = new List<AiModelInfo>();
            string url = ModelsUrl(cfg.BaseUrl);
            try
            {
                var req = Create(url, cfg);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string body = reader.ReadToEnd();
                    var root = Json.Obj(Json.Parse(body));
                    foreach (var o in Json.Arr(Get(root, "data")))
                    {
                        var d = Json.Obj(o);
                        list.Add(new AiModelInfo { Id = Json.Get(d, "id", ""), Size = Json.Int(Get(d, "size"), 0) });
                    }
                    if (list.Count == 0)
                    {
                        foreach (var o in Json.Arr(Get(root, "models")))
                        {
                            var d = Json.Obj(o);
                            string id = Json.Get(d, "name", Json.Get(d, "model", ""));
                            if (!string.IsNullOrEmpty(id)) list.Add(new AiModelInfo { Id = id });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception(Msg.Friendly(ex, "获取模型列表") + "\n\n请求地址：" + url);
            }
            return list;
        }

        static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }

        public static string Chat(AiConfig cfg, List<ChatMessage> messages, Action<string> onDelta, CancellationToken token)
        {
            return Chat(cfg, messages, onDelta, null, null, token);
        }

        // onThinking：思考型模型（qwen3 等）的推理过程；onFinish：收到 finish_reason 时回调
        public static string Chat(AiConfig cfg, List<ChatMessage> messages, Action<string> onDelta,
                                  Action<string> onThinking, Action<string> onFinish, CancellationToken token)
        {
            string url = ChatUrl(cfg.BaseUrl);
            var body = new Dictionary<string, object>();
            body["model"] = cfg.Model;
            var arr = new List<object>();
            foreach (var m in messages)
            {
                if (m.Images != null && m.Images.Count > 0)
                {
                    // 多模态：content 变成 [文字段, 图像段...]，图像用 data URI 直接内嵌（Ollama 的 /v1 与 OpenAI 都认）
                    var parts = new List<object>();
                    if (!string.IsNullOrEmpty(m.Content))
                        parts.Add(new Dictionary<string, object> { { "type", "text" }, { "text", m.Content } });
                    foreach (string uri in m.Images)
                        parts.Add(new Dictionary<string, object>
                        {
                            { "type", "image_url" },
                            { "image_url", new Dictionary<string, object> { { "url", uri } } }
                        });
                    arr.Add(new Dictionary<string, object> { { "role", m.Role }, { "content", parts } });
                }
                else arr.Add(new Dictionary<string, object> { { "role", m.Role }, { "content", m.Content } });
            }
            body["messages"] = arr;
            body["temperature"] = cfg.Temperature;
            body["max_tokens"] = cfg.MaxTokens;
            body["stream"] = cfg.Stream;
            string json = Json.Serialize(body);
            byte[] data = Encoding.UTF8.GetBytes(json);

            var req = Create(url, cfg);
            req.Method = "POST";
            req.ContentLength = data.Length;
            var full = new StringBuilder();
            var thinkBuf = new StringBuilder();
            int loopCut = 0;
            string finish = null;

            using (var reg = token.Register(delegate { try { req.Abort(); } catch { } }))
            {
                try
                {
                    using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        if (cfg.Stream)
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                if (token.IsCancellationRequested) break;
                                if (line.Length == 0) continue;
                                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                                {
                                    // 有的服务（含 Ollama 原生 /api/chat）按行返回纯 JSON
                                    if (line.TrimStart().StartsWith("{")) line = "data: " + line;
                                    else continue;
                                }
                                string payload = line.Substring(5).Trim();
                                if (payload == "[DONE]") break;
                                string delta, thinking, fr;
                                ExtractParts(payload, out delta, out thinking, out fr);
                                if (!string.IsNullOrEmpty(fr)) finish = fr;
                                if (!string.IsNullOrEmpty(thinking) && onThinking != null) onThinking(thinking);
                                if (!string.IsNullOrEmpty(delta))
                                {
                                    full.Append(delta);
                                    if (onDelta != null) onDelta(delta);
                                }
                            }
                        }
                        else
                        {
                            string content = reader.ReadToEnd();
                            string text, thinking;
                            ExtractFull(content, out text, out thinking, out finish);
                            if (string.IsNullOrEmpty(text)) text = "";
                            if (!string.IsNullOrEmpty(thinking) && onThinking != null) onThinking(thinking);
                            full.Append(text);
                            if (text.Length > 0 && onDelta != null) onDelta(text);
                        }
                    }
                }
                catch (WebException wex)
                {
                    string detail = "";
                    try
                    {
                        if (wex.Response != null)
                            using (var sr = new StreamReader(wex.Response.GetResponseStream()))
                                detail = sr.ReadToEnd();
                    }
                    catch { }
                    if (token.IsCancellationRequested) throw new OperationCanceledException();
                    string msg = Msg.Friendly(wex, "AI 请求");
                    if (!string.IsNullOrEmpty(detail)) msg += "\n\n服务返回：" + Trim(detail, 500);
                    throw new Exception(msg);
                }
            }
            if (loopCut != 0)
            {
                string note = "\r\n\r\n[程序] 模型在同一段内容上反复重复（小模型常见的退化循环），已自动停止，"
                            + "避免一直算下去。可以换个模型，或把「最大输出 tokens」调小后重试。\r\n";
                if (loopCut == 2) full.Append(note);
                if (onDelta != null && loopCut == 2) onDelta(note);
                if (onThinking != null) onThinking(note);
            }
            if (onFinish != null) onFinish(finish ?? "");
            return full.ToString();
        }

        // 文本尾部是否在重复同一段（取末 300 字，在全文里出现 4 次以上就判定为退化循环）
        static bool Repeating(string s)
        {
            try
            {
                int win = 300;
                if (s == null || s.Length < win * 4) return false;
                string tail = s.Substring(s.Length - win);
                int count = 0, idx = 0;
                while ((idx = s.IndexOf(tail, idx, StringComparison.Ordinal)) >= 0)
                {
                    count++;
                    idx += win;
                    if (count >= 4) return true;
                }
            }
            catch { }
            return false;
        }

        static string Trim(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n) + "...";
        }

        // 从一行 SSE/JSON 里取出 正文 / 思考 / finish_reason
        static void ExtractParts(string payload, out string content, out string reasoning, out string finish)
        {
            content = "";
            reasoning = "";
            finish = null;
            try
            {
                var o = Json.Obj(Json.Parse(payload));
                var choices = Json.Arr(Get(o, "choices"));
                if (choices.Count == 0)
                {
                    // Ollama 原生 /api/chat：{"message":{"role":"assistant","content":"","thinking":"..."},"done":false}
                    var m0 = Json.Obj(Get(o, "message"));
                    if (m0 != null)
                    {
                        content = Json.Get(m0, "content", "") ?? "";
                        reasoning = Json.Get(m0, "thinking", "") ?? "";
                    }
                    if (Json.Bool(Get(o, "done"), false)) finish = "stop";
                    var e0 = Json.Obj(Get(o, "error"));
                    if (e0 != null) finish = "error:" + (Json.Get(e0, "message", "") ?? "");
                    return;
                }
                var c0 = Json.Obj(choices[0]);
                finish = Json.Get(c0, "finish_reason", null);
                var d = Json.Obj(Get(c0, "delta"));
                content = Json.Get(d, "content", null) ?? "";
                reasoning = Json.Get(d, "reasoning", null) ?? Json.Get(d, "reasoning_content", null) ?? "";
                if (content.Length == 0 && reasoning.Length == 0)
                {
                    var m = Json.Obj(Get(c0, "message"));
                    if (m != null)
                    {
                        content = Json.Get(m, "content", null) ?? "";
                        reasoning = Json.Get(m, "reasoning", null) ?? "";
                    }
                }
            }
            catch { }
        }

        // 非流式整包：正文 / 思考 / finish_reason
        static void ExtractFull(string body, out string text, out string reasoning, out string finish)
        {
            text = null;
            reasoning = "";
            finish = null;
            try
            {
                var o = Json.Obj(Json.Parse(body));
                var choices = Json.Arr(Get(o, "choices"));
                if (choices.Count > 0)
                {
                    var c0 = Json.Obj(choices[0]);
                    finish = Json.Get(c0, "finish_reason", null);
                    var msg = Json.Obj(Get(c0, "message"));
                    text = Json.Get(msg, "content", null);
                    reasoning = Json.Get(msg, "reasoning", null) ?? Json.Get(msg, "reasoning_content", null) ?? "";
                }
                else
                {
                    var m0 = Json.Obj(Get(o, "message"));
                    if (m0 != null)
                    {
                        text = Json.Get(m0, "content", null);
                        reasoning = Json.Get(m0, "thinking", null) ?? "";
                    }
                }
                if (string.IsNullOrEmpty(text))
                {
                    var err = Json.Obj(Get(o, "error"));
                    if (err != null) text = Json.Get(err, "message", null);
                }
            }
            catch { }
        }

        static string ExtractDelta(string payload)
        {
            string c, r, f;
            ExtractParts(payload, out c, out r, out f);
            return c;
        }

        static string ExtractMessage(string body)
        {
            string t, r, f;
            ExtractFull(body, out t, out r, out f);
            return t;
        }

        // ---------------- Ollama native endpoints -----------------------
        public static List<AiModelInfo> OllamaTags(AiConfig cfg)
        {
            string url = RootUrl(cfg.BaseUrl) + "/api/tags";
            var list = new List<AiModelInfo>();
            try
            {
                var req = Create(url, cfg);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    var root = Json.Obj(Json.Parse(reader.ReadToEnd()));
                    foreach (var o in Json.Arr(Get(root, "models")))
                    {
                        var d = Json.Obj(o);
                        list.Add(new AiModelInfo
                        {
                            Id = Json.Get(d, "name", Json.Get(d, "model", "")),
                            Size = Json.Int(Get(d, "size"), 0),
                            Modified = Json.Get(d, "modified_at", "")
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception("无法连接 Ollama 服务（" + url + "）。\n\n请确认已安装并运行：ollama serve\n\n" + Msg.Friendly(ex, "连接"));
            }
            return list;
        }

        public static void OllamaPull(AiConfig cfg, string model, Action<string, int> progress, CancellationToken token)
        {
            string url = RootUrl(cfg.BaseUrl) + "/api/pull";
            string json = Json.Serialize(new Dictionary<string, object> { { "model", model }, { "stream", true } });
            byte[] data = Encoding.UTF8.GetBytes(json);
            var req = Create(url, cfg);
            req.Method = "POST";
            req.ContentLength = data.Length;
            req.Timeout = 24 * 3600 * 1000;
            req.ReadWriteTimeout = 24 * 3600 * 1000;
            using (var reg = token.Register(delegate { try { req.Abort(); } catch { } }))
            {
                try
                {
                    using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (token.IsCancellationRequested) break;
                            if (line.Trim().Length == 0) continue;
                            var o = Json.Obj(Json.Parse(line));
                            string status = Json.Get(o, "status", "");
                            long total = (long)Json.Dbl(Get(o, "total"), 0);
                            long done = (long)Json.Dbl(Get(o, "completed"), 0);
                            int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : -1;
                            if (progress != null) progress(status, pct);
                        }
                    }
                }
                catch (WebException wex)
                {
                    string detail = "";
                    try
                    {
                        if (wex.Response != null)
                            using (var sr = new StreamReader(wex.Response.GetResponseStream()))
                                detail = sr.ReadToEnd();
                    }
                    catch { }
                    throw new Exception("拉取模型失败：" + wex.Message + (string.IsNullOrEmpty(detail) ? "" : "\n" + Trim(detail, 400)));
                }
            }
        }

        public static void OllamaDelete(AiConfig cfg, string model)
        {
            string url = RootUrl(cfg.BaseUrl) + "/api/delete";
            string json = Json.Serialize(new Dictionary<string, object> { { "model", model } });
            byte[] data = Encoding.UTF8.GetBytes(json);
            var req = Create(url, cfg);
            req.Method = "DELETE";
            req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var resp = (HttpWebResponse)req.GetResponse()) { }
        }
    }

    /// <summary>把选中的单个/多个文件拼成发送给模型的上下文（纯文本预算裁剪）。</summary>
    public static class AiContext
    {
        public static string Build(List<string> files, int imagesSent)
        {
            if (files == null || files.Count == 0) return "";
            var sb = new StringBuilder();
            sb.AppendLine("以下是需要分析的文件内容（由 AFM-EST 提供）：");
            int totalLimit = Math.Max(100, AppConfig.Ai.MaxTotalKB) * 1024;
            int perFile = Math.Max(20, AppConfig.Ai.MaxFileKB) * 1024;
            int used = 0;
            foreach (string f in files)
            {
                if (used >= totalLimit) { sb.AppendLine("\r\n[已达上下文上限，其余文件省略]"); break; }
                int budget = Math.Min(perFile, totalLimit - used);
                sb.AppendLine("\r\n===== 文件：" + f + " =====");
                try
                {
                    var fi = new FileInfo(f);
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp" || ext == ".ico" || ext == ".webp")
                    {
                        if (imagesSent > 0)
                            sb.AppendLine("（图片文件，" + Fmt.Size(fi.Length) + "；已作为图像数据随本条消息发送，请直接看图回答）");
                        else
                            sb.AppendLine("（图片文件，" + Fmt.Size(fi.Length) + "；未发送图像内容）");
                        continue;
                    }
                    if (TextFile.IsText(f))
                    {
                        Encoding enc; bool truncated; long size;
                        string text = TextFile.ReadText(f, budget, out enc, out truncated, out size);
                        sb.AppendLine("（" + Fmt.Size(size) + "，编码 " + enc.WebName + (truncated ? "，内容已截断" : "") + "）");
                        sb.AppendLine(text);
                        used += text.Length;
                    }
                    else
                    {
                        sb.AppendLine("（二进制文件，" + Fmt.Size(fi.Length) + "，未发送内容）");
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("（读取失败：" + ex.Message + "）");
                }
            }
            return sb.ToString();
        }
    }

    public class AiPanel : UserControl
    {
        Label _lblConfig;
        ComboBox _cbModel;
        Button _btnConfig, _btnManage, _btnRefreshModels;
        Label _lblFiles;
        Button _btnClearFiles, _btnAttach;
        SmoothChatBox _chat;
        TextBox _input;
        Button _btnSend, _btnStop, _btnClearChat;
        ComboBox _cbTemplate;
        Label _status;

        List<string> _files = new List<string>();
        List<ChatMessage> _history = new List<ChatMessage>();
        CancellationTokenSource _cts;
        readonly StringBuilder _buffer = new StringBuilder();
        readonly StringBuilder _thinkBuffer = new StringBuilder();
        readonly StringBuilder _thinkText = new StringBuilder();
        readonly object _bufLock = new object();
        System.Windows.Forms.Timer _flushTimer;
        int _assistantStart = -1;
        readonly StringBuilder _assistantText = new StringBuilder();
        bool _busy;
        bool _thinkHeader;
        string _lastFinish;

        public event Action<string> StatusChanged;

        public AiPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 76, Padding = new Padding(8, 6, 8, 2) };
            _lblConfig = new Label { Left = 0, Top = 2, Width = 300, Height = 20, ForeColor = Theme.P.SubtleText, AutoEllipsis = true };
            _btnConfig = new Button { Text = "AI 配置", Width = 78, Height = 24, Top = 0, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnManage = new Button { Text = "模型管理", Width = 78, Height = 24, Top = 0, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var lblModel = new Label { Text = "模型", Left = 0, Top = 36, Width = 36, Height = 22, TextAlign = ContentAlignment.MiddleLeft };
            _cbModel = new ComboBox { Left = 38, Top = 33, Width = 210, DropDownStyle = ComboBoxStyle.DropDown };
            _btnRefreshModels = new Button { Text = "刷新列表", Width = 78, Height = 24, Top = 32 };

            top.Controls.AddRange(new Control[] { _lblConfig, _btnConfig, _btnManage, lblModel, _cbModel, _btnRefreshModels });
            top.Resize += delegate
            {
                _btnManage.Left = top.Width - 82;
                _btnConfig.Left = top.Width - 166;
                _lblConfig.Width = Math.Max(120, top.Width - 180);
                _btnRefreshModels.Left = Math.Min(top.Width - 84, _cbModel.Right + 6);
            };

            var attachBar = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(8, 4, 8, 2) };
            _lblFiles = new Label { Dock = DockStyle.Fill, Text = "上下文：无（可选中文件后点“添加”）", ForeColor = Theme.P.SubtleText, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            _btnAttach = new Button { Text = "添加当前选中", Dock = DockStyle.Right, Width = 104, Height = 24 };
            _btnClearFiles = new Button { Text = "清除", Dock = DockStyle.Right, Width = 52, Height = 24 };
            attachBar.Controls.Add(_lblFiles);
            attachBar.Controls.Add(_btnClearFiles);
            attachBar.Controls.Add(_btnAttach);

            _chat = new SmoothChatBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                BackColor = Theme.P.Surface,
                ForeColor = Theme.P.Text,
                DetectUrls = true
            };
            _chat.LinkClicked += delegate (object s, LinkClickedEventArgs e) { try { System.Diagnostics.Process.Start(e.LinkText); } catch { } };

            var inputPanel = new Panel { Dock = DockStyle.Bottom, Height = 128, Padding = new Padding(8, 4, 8, 6) };
            _cbTemplate = new ComboBox { Left = 0, Top = 0, Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
            _cbTemplate.Items.AddRange(new object[] { "自由提问", "解析文件", "对比文件", "代码审查", "内容摘要", "提取要点 / TODO" });
            _cbTemplate.SelectedIndex = 0;
            _btnClearChat = new Button { Text = "清空对话", Width = 78, Height = 24, Top = 0, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnSend = new Button { Text = "发送", Width = 72, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            _btnStop = new Button { Text = "停止", Width = 72, Height = 30, Enabled = false, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            _input = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Microsoft YaHei UI", 9.5f), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            var tipInput = new ToolTip();
            tipInput.SetToolTip(_input, "也可以直接写指令，让程序干活：\r\n· 校验 D:\\Music\\雷鬼版 里重复的歌曲，并列出来\r\n· 把 D:\\Music\\落日微醺 里的 *.m4a 转成 MP3\r\n· 把当前文件夹的图片转成 PNG\r\n· 把当前文件夹里的视频压缩成 zip\r\n识别到操作会先说明清楚，确认后再执行。");

            inputPanel.Controls.AddRange(new Control[] { _cbTemplate, _btnClearChat, _input, _btnSend, _btnStop });
            inputPanel.Resize += delegate
            {
                int w = inputPanel.Width;
                _btnClearChat.Left = w - 86;
                _input.SetBounds(0, 28, Math.Max(120, w - 88), inputPanel.Height - 34);
                _btnSend.SetBounds(w - 82, 32, 74, 30);
                _btnStop.SetBounds(w - 82, 66, 74, 30);
            };

            _status = new Label { Dock = DockStyle.Bottom, Height = 22, Text = "", ForeColor = Theme.P.SubtleText, Padding = new Padding(8, 3, 0, 0) };

            Controls.Add(_chat);
            Controls.Add(_status);
            Controls.Add(inputPanel);
            Controls.Add(attachBar);
            Controls.Add(top);

            _btnConfig.Click += delegate { OpenConfig(); };
            _btnManage.Click += delegate { OpenConfig(true); };
            _btnRefreshModels.Click += delegate { ReloadModelList(); };
            _btnAttach.Click += delegate
            {
                var form = FindForm() as MainForm;
                if (form == null) return;
                AttachFiles(form.ActivePane.GetSelectedPaths().Where(p => File.Exists(p)).ToList());
            };
            _btnClearFiles.Click += delegate { _files.Clear(); UpdateFileLabel(); };
            _btnSend.Click += delegate { Send(); };
            _btnStop.Click += delegate { StopStreaming(); };
            _btnClearChat.Click += delegate { _chat.Clear(); _history.Clear(); _assistantText.Clear(); };
            _input.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    Send();
                }
            };
            _cbModel.SelectedIndexChanged += delegate
            {
                string m = Convert.ToString(_cbModel.SelectedItem);
                if (string.IsNullOrEmpty(m) || string.Equals(m, AppConfig.Ai.Model, StringComparison.Ordinal)) return;
                AppConfig.Ai.Model = m;
                AppConfig.Save();                 // 选完立刻落盘：就算之后被强杀或崩溃，下次启动还是这个模型
                UpdateConfigLabel();
                _status.Text = "已切换到 " + m + "（已记住，下次启动自动用它）";
            };
            _flushTimer = new System.Windows.Forms.Timer { Interval = 80 };
            _flushTimer.Tick += delegate { FlushBuffer(); };
            UpdateConfigLabel();
        }

        public void FocusInput()
        {
            _input.Focus();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            _chat.BackColor = Theme.P.Surface;
            _chat.ForeColor = Theme.P.Text;
            _input.BackColor = Theme.P.Surface;
            _input.ForeColor = Theme.P.Text;
        }

        void UpdateConfigLabel()
        {
            string prov = AppConfig.Ai.Provider;
            string url = AppConfig.Ai.BaseUrl;
            string model = string.IsNullOrEmpty(AppConfig.Ai.Model) ? "(未选择模型)" : AppConfig.Ai.Model;
            _lblConfig.Text = prov + " · " + model + " · " + url;
            if (string.IsNullOrEmpty(AppConfig.Ai.Model) || string.IsNullOrEmpty(AppConfig.Ai.BaseUrl))
                _status.Text = "未配置模型：点「AI 配置」填地址与 Key，或「模型管理」拉取本地模型";
        }

        void OpenConfig(bool modelsTab = false)
        {
            using (var dlg = new AiSettingsDialog(modelsTab))
            {
                dlg.ShowDialog(this);
            }
            UpdateConfigLabel();
            ReloadModelList();
        }

        // 在下拉项里找已记住的模型：忽略大小写，也容忍 ollama 省略/补上 ":latest" 的写法
        int IndexOfModel(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            string a = name.Trim();
            string aNoTag = a.Contains(":") ? a.Substring(0, a.IndexOf(':')) : a;
            for (int i = 0; i < _cbModel.Items.Count; i++)
            {
                string s = Convert.ToString(_cbModel.Items[i]);
                if (string.IsNullOrEmpty(s)) continue;
                if (string.Equals(s, a, StringComparison.OrdinalIgnoreCase)) return i;
                string sNoTag = s.Contains(":") ? s.Substring(0, s.IndexOf(':')) : s;
                if (string.Equals(sNoTag, aNoTag, StringComparison.OrdinalIgnoreCase)
                    && (a.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) || s.EndsWith(":latest", StringComparison.OrdinalIgnoreCase))) return i;
            }
            return -1;
        }

        public void ReloadModelList()
        {
            UpdateConfigLabel();
            var cfg = AppConfig.Ai.Clone();
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                List<AiModelInfo> models = null;
                string error = null;
                try { models = AiClient.ListModels(cfg); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    try { models = AiClient.OllamaTags(cfg); error = null; }
                    catch { }
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _cbModel.Items.Clear();
                        if (models != null)
                        {
                            foreach (var m in models) _cbModel.Items.Add(m.Id);
                            string saved = AppConfig.Ai.Model;
                            if (!string.IsNullOrEmpty(saved))
                            {
                                // 已记住的模型优先；本机列表里没有就原样显示并提示，绝不偷偷换成别的
                                int hit = IndexOfModel(saved);
                                if (hit >= 0) { _cbModel.SelectedIndex = hit; _status.Text = "已连接，使用已记住的模型 " + saved; }
                                else
                                {
                                    _cbModel.Text = saved;
                                    _status.Text = "已连接，发现 " + models.Count + " 个模型（已记住的 " + saved + " 不在本机，请重新选一个）";
                                }
                            }
                            else if (_cbModel.Items.Count > 0)
                            {
                                _cbModel.SelectedIndex = 0;
                                AppConfig.Ai.Model = Convert.ToString(_cbModel.Items[0]);
                                AppConfig.Save();
                                _status.Text = "还没有选过模型，先用 " + AppConfig.Ai.Model;
                            }
                            else _status.Text = "已连接，但没有可用模型";
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(AppConfig.Ai.Model)) _cbModel.Text = AppConfig.Ai.Model;
                            _status.Text = "模型列表获取失败：" + (error ?? "未知错误") + "（仍按已记住的模型尝试）";
                        }
                        UpdateConfigLabel();
                    }));
                }
                catch { }
            });
        }

        public void CheckConnection()
        {
            var cfg = AppConfig.Ai.Clone();
            _status.Text = "正在检查连接...";
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                string msg;
                try
                {
                    var models = AiClient.ListModels(cfg);
                    msg = "连接正常，模型 " + models.Count + " 个" + (models.Count > 0 ? "：" + string.Join(", ", models.Take(6).Select(x => x.Id).ToArray()) : "");
                }
                catch (Exception ex) { msg = Msg.Friendly(ex, "测试连接"); }
                try { BeginInvoke(new Action(delegate { _status.Text = msg; Msg.Info(msg); })); } catch { }
            });
        }

        public const int MaxFiles = 12;      // 上下文最多挂多少个文件（考虑本地小模型吃不下太多）

        public void AttachFiles(List<string> paths)
        {
            if (paths == null) return;
            int added = 0, dup = 0, dirs = 0, missing = 0, overflow = 0;
            foreach (string p in paths)
            {
                if (!File.Exists(p))
                {
                    if (Directory.Exists(p)) dirs++; else missing++;
                    continue;
                }
                if (_files.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) { dup++; continue; }
                if (_files.Count >= MaxFiles) { overflow++; continue; }
                _files.Add(p);
                added++;
            }
            UpdateFileLabel();

            // 不再静默丢：把“为什么只加进了一部分”写清楚
            var why = new List<string>();
            if (dirs > 0) why.Add(dirs + " 个是文件夹（请先打开，选中里面的文件）");
            if (missing > 0) why.Add(missing + " 个已不存在");
            if (dup > 0) why.Add(dup + " 个已在上下文里");
            if (overflow > 0) why.Add(overflow + " 个超出上限（上下文最多 " + MaxFiles + " 个文件，可点“清除”后重新添加）");

            if (added > 0) _status.Text = "已加入 " + added + " 个文件到上下文" + (why.Count > 0 ? "；未加入：" + string.Join("，", why.ToArray()) : "");
            else if (why.Count > 0) _status.Text = "没有加入文件：" + string.Join("，", why.ToArray());
        }

        // 自检用：当前已挂载到对话的文件数 / 文件标签文字
        public int AttachedCount { get { return _files.Count; } }
        public string AttachedLabel { get { return _lblFiles.Text; } }
        public string StatusText { get { return _status.Text; } }   // 自检用：面板状态行文字
        // 自检用：模型下拉框与配置里的模型是否一致
        public string ModelStateText
        {
            get { return "下拉框文字=" + _cbModel.Text + " | 选中序号=" + _cbModel.SelectedIndex + " | 设置里的模型=" + AppConfig.Ai.Model + " | 状态=" + _status.Text; }
        }
        public void SaveNow() { AppConfig.Save(); }
        public int ChatScrollPosition { get { return _chat.ScrollPosition; } }   // 自检用：对话区滚动位置
        public string ChatText { get { return _chat.Text; } }                    // 自检用：对话区纯文本

        void UpdateFileLabel()
        {
            if (_files.Count == 0)
                _lblFiles.Text = "上下文：无（可选中文件后点“添加”）";
            else
            {
                long total = 0;
                foreach (string f in _files) { try { total += new FileInfo(f).Length; } catch { } }
                _lblFiles.Text = "上下文：" + _files.Count + " 个文件 · " + Fmt.Size(total) + " · " + string.Join("；", _files.Take(3).Select(Path.GetFileName).ToArray()) + (_files.Count > 3 ? " 等" : "");
            }
        }

        // 供命令行/外部调用：直接提问
        public void Ask(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _input.Text = text;
            if (string.IsNullOrEmpty(AppConfig.Ai.Model))
            {
                try
                {
                    var models = AiClient.ListModels(AppConfig.Ai.Clone());
                    if (models.Count == 0) models = AiClient.OllamaTags(AppConfig.Ai.Clone());
                    if (models.Count > 0)
                    {
                        AppConfig.Ai.Model = models[0].Id;
                        _cbModel.Items.Clear();
                        foreach (var m in models) _cbModel.Items.Add(m.Id);
                        _cbModel.Text = AppConfig.Ai.Model;
                        UpdateConfigLabel();
                    }
                }
                catch { }
            }
            Send();
        }

        public void RunTemplate(string which)
        {
            switch (which)
            {
                case "compare": _cbTemplate.SelectedIndex = 2; break;
                case "analyze": _cbTemplate.SelectedIndex = 1; break;
                case "review": _cbTemplate.SelectedIndex = 3; break;
                case "summary": _cbTemplate.SelectedIndex = 4; break;
            }
            Send();
        }

        string TemplatePrompt()
        {
            switch (_cbTemplate.SelectedIndex)
            {
                case 1: return "请逐个解析以下文件：用途、结构/关键内容、值得注意的问题，并给出改进建议。";
                case 2: return "请对比以下文件的相同点与差异，说明差异带来的影响，并给出结论。";
                case 3: return "请对以下代码文件做审查：指出缺陷、风险与可读性问题，并给出具体修改建议（必要时给出代码）。";
                case 4: return "请为以下文件生成结构化摘要：核心内容、要点清单、结论。";
                case 5: return "请从以下文件中提取关键要点、待办事项（TODO）与风险项，用清单呈现。";
                default: return "";
            }
        }

        void Append(string text, Color color, Font font, bool newLine)
        {
            // 整批落字 + 一次滚动：流式输出时不再逐字重排、不再来回抖
            _chat.AppendSmooth(text + (newLine ? "\r\n" : ""), color, font);
        }

        // 当前模型读不了图时给的提示：能力按本机服务实际返回判断，候选模型取本机已装的，不写死任何模型名
        public string VisionHintFor(string model)
        {
            var cfg = AppConfig.Ai.Clone();
            bool? cap = AiImage.QueryVision(cfg, model);
            bool vision = cap.HasValue ? cap.Value : AiImage.IsVisionModel(model);
            if (vision) return "";

            var installed = KnownModels();
            var cand = AiImage.InstalledVisionModels(cfg, installed, model, 3);
            string head = cap.HasValue
                ? "[注意] 当前模型“" + model + "”在本机服务里没有图像（vision）能力，图片内容它读不到。"
                : "[注意] 当前模型“" + model + "”看不出有图像能力，图片内容多半读不到。";
            string tail = cand.Count > 0
                ? "本机已装能读图的模型：" + string.Join("、", cand.ToArray()) + " —— 在「AI 配置」里换成它再问即可。\r\n"
                : "本机当前没有检测到能读图的模型，可在「模型管理」里获取一个带视觉能力的模型后再问。\r\n";
            return head + "\r\n" + tail;
        }

        // 本机已安装的模型名（优先用界面里已加载的列表，没有就现查一次）
        public List<string> KnownModels()
        {
            var list = new List<string>();
            foreach (object o in _cbModel.Items)
            {
                string s = Convert.ToString(o);
                if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
            }
            if (list.Count == 0)
            {
                try
                {
                    var cfg = AppConfig.Ai.Clone();
                    List<AiModelInfo> models = null;
                    try { models = AiClient.ListModels(cfg); } catch { }
                    if (models == null) { try { models = AiClient.OllamaTags(cfg); } catch { } }
                    if (models != null) foreach (var m in models) if (!string.IsNullOrEmpty(m.Id) && !list.Contains(m.Id)) list.Add(m.Id);
                }
                catch { }
            }
            return list;
        }

        // 自检时置 true：识别到操作后不再弹确认框（脚本验收用）
        public static bool AutoConfirmCommand;

        // 问“你能做什么 / 有哪些命令”时，直接把本程序真能执行的那几条列出来
        bool TryExplainCapabilities(string text)
        {
            string t = (text ?? "").Trim().ToLowerInvariant();
            bool ask = t.Contains("你能做什么") || t.Contains("能帮我做什么") || t.Contains("能做什么")
                       || t.Contains("哪些功能") || t.Contains("功能命令") || t.Contains("哪些命令")
                       || t.Contains("支持哪些") || t.Contains("怎么用你") || t.Contains("帮助命令") || t == "help";
            if (!ask) return false;
            var main = FindForm() as MainForm;
            string dir = main != null && main.ActivePane != null ? main.ActivePane.CurrentPath : "(当前窗格)";

            Append("\r\n你  ·  " + DateTime.Now.ToString("HH:mm") + "\r\n", Theme.P.Accent, new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);
            Append(text, Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), true);
            Append("程序  ·  下面这些是我在本机能直接执行的操作，不是命令手册\r\n", Theme.P.SubtleText,
                   new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);

            var sb = new StringBuilder();
            sb.AppendLine("当前窗格：" + dir + "（说到“当前窗格/这里”就按它算）");
            sb.AppendLine();
            sb.AppendLine("1) 统计：这些说法都能直接跑");
            sb.AppendLine("   「左窗格不同类型文件各有多少个」「这个文件夹有多少 m4a、多少 mp3」");
            sb.AppendLine("2) 重复校验：");
            sb.AppendLine("   「校验 D:\\Music 里重复的歌曲」——按大小 + 首尾内容指纹比对，同名不同格式也会单列");
            sb.AppendLine("3) 歌单统计：");
            sb.AppendLine("   「列一下歌名相同但不同人唱的歌」「每位歌手有几首歌」——读 MP3/M4A/FLAC 标签");
            sb.AppendLine("4) 批量转格式：");
            sb.AppendLine("   「把 D:\\Music 里的 m4a 转成 mp3」（音频 MP3/M4A/WAV/FLAC/OGG，视频 MP4/MKV/MOV/AVI，图片 PNG/JPG）");
            sb.AppendLine("5) 压缩 / 校验值：");
            sb.AppendLine("   「把这个文件夹压成 zip」「算一下这里所有文件的 MD5」");
            sb.AppendLine("6) 搜索：");
            sb.AppendLine("   「搜索本机所有 *.m4a」「在 D:\\ 里找名字带 雷鬼 的文件」");
            sb.AppendLine("7) 对比：");
            sb.AppendLine("   「对比 D:\\A 和 D:\\B 这两个文件夹」——文件夹逐个文件比，文本文件逐行比");
            sb.AppendLine();
            sb.AppendLine("都能带路径、都能说“当前窗格”。执行前会先把要做的事说一遍让你确认，只读的统计类不改任何文件。");
            sb.AppendLine("另外，自由提问（解释概念、看我加进来的文件内容）照旧直接发给模型。");
            Append(sb.ToString(), Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), true);
            _input.Clear();
            return true;
        }

        // 判断一句话是不是“对本机文件做事”（而不是纯问答），值不值得先让模型翻成操作
        public static bool LooksLikeLocalTask(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            string low = t.ToLowerInvariant();
            // 明显是问概念/让我写代码的，别拦
            string[] ask = { "怎么", "如何", "为什么", "是什么", "什么是", "能不能讲", "解释", "原理", "代码", "脚本", "python", "正则", "怎么写" };
            foreach (string a in ask) if (low.Contains(a)) return false;
            // 带绝对路径，或者说“当前文件夹/这个目录/批量/所有文件”这类，才当成操作
            bool hasPath = false;
            for (int i = 0; i + 2 < t.Length; i++)
            {
                if ((char.IsLetter(t[i])) && t[i + 1] == ':' && (t[i + 2] == '\\' || t[i + 2] == '/')) { hasPath = true; break; }
            }
            if (hasPath) return true;
            string[] hints = { "文件夹", "目录", "批量", "所有文件", "这些文件", "当前窗格", "这个文件夹", "整个盘", "本机" };
            foreach (string h in hints) if (t.Contains(h)) return true;
            return false;
        }

        // 先看这句话针对哪块区域：导航栏 / 左窗格 / 右窗格 / 当前窗格
        // 返回要操作的目录，label 是给对话区看的区域名
        public static string ResolveTargetDir(MainForm main, string text, out string label)
        {
            label = "当前窗格";
            if (main == null) return null;
            string t = text ?? "";
            // “左右窗格”是两块一起比，别被下面的“右窗格”抢走
            if (t.Contains("左右窗格") || t.Contains("两个窗格") || t.Contains("左右两边") || t.Contains("左右两个"))
            {
                label = "左右两个窗格";
                return main.ActivePane != null ? main.ActivePane.CurrentPath
                     : (main.LeftPane != null ? main.LeftPane.CurrentPath : null);
            }
            bool nav = t.Contains("导航栏") || t.Contains("导航树") || t.Contains("左侧导航") || t.Contains("左边导航")
                       || t.Contains("导航区") || t.Contains("目录树");
            if (nav)
            {
                string p = main.NavSelectedPath;
                if (!string.IsNullOrEmpty(p)) { label = "导航栏选中的文件夹"; return p; }
                label = "导航栏（没选中文件夹，按当前窗格算）";
                return main.ActivePane != null ? main.ActivePane.CurrentPath : null;
            }
            bool right = t.Contains("右侧窗格") || t.Contains("右窗格") || t.Contains("右边窗格") || t.Contains("右侧的面板")
                         || t.Contains("右边那个");
            bool left = t.Contains("左侧窗格") || t.Contains("左窗格") || t.Contains("左边窗格") || t.Contains("左边那个");
            FilePane pane = main.ActivePane;
            if (right && main.RightPane != null) { pane = main.RightPane; label = "右窗格"; }
            else if (left && main.LeftPane != null) { pane = main.LeftPane; label = "左窗格"; }
            else if (pane != null) label = pane == main.LeftPane ? "左窗格（当前）" : (pane == main.RightPane ? "右窗格（当前）" : "当前窗格");
            return pane != null ? pane.CurrentPath : null;
        }

        // 输入框里写的如果是"把某目录的 *.m4a 转成 MP3"这类本程序能直接做的事，就本机执行
        // 返回 true 表示这句话已被当成操作处理（不再发给模型）
        public bool TryRunCommand(string text)
        {
            var main = FindForm() as MainForm;
            string dir = null;
            List<string> sel = null;
            FilePane pane = main != null ? main.ActivePane : null;
            string label;
            dir = ResolveTargetDir(main, text, out label);
            if (main != null)
            {
                string t = text ?? "";
                if (t.Contains("右侧窗格") || t.Contains("右窗格")) pane = main.RightPane;
                else if (t.Contains("左侧窗格") || t.Contains("左窗格")) pane = main.LeftPane;
            }
            if (pane != null) { try { sel = pane.GetSelectedPaths(); } catch { } }
            // 另一个窗格的路径：用于“对比左右窗格的文件区别”
            string otherDir = null;
            if (main != null)
            {
                FilePane other = pane == main.LeftPane ? main.RightPane : main.LeftPane;
                if (other != null) otherDir = other.CurrentPath;
            }
            var cmd = AiCommand.Parse(text, dir, sel, otherDir);
            if (cmd == null) return false;
            if (!string.IsNullOrEmpty(label)) cmd.Region = label;
            return RunParsedCommand(cmd, text, "区域：" + label);
        }

        // 规则没接住时，让模型把这句话翻成一条结构化操作，再由程序执行
        public bool TryPlanCommand(string text)
        {
            var main = FindForm() as MainForm;
            if (main == null) return false;
            string label;
            string dir = ResolveTargetDir(main, text, out label);
            bool hasModel = !string.IsNullOrEmpty(AppConfig.Ai.Model) && !string.IsNullOrEmpty(AppConfig.Ai.BaseUrl);

            AiPlan plan = null;
            if (hasModel)
            {
                var form = new TaskProgressForm("正在理解这句话要做什么…");
                form.Work = delegate (TaskProgressForm p)
                {
                    p.Report("问模型：这句话要做什么、对哪个路径做…", -1);
                    plan = AiPlan.Ask(AppConfig.Ai.Clone(), text, dir);
                };
                form.Run(this);
            }
            else
            {
                // 没配模型也能干活：按原话里的路径和关键词直接判
                plan = AiPlan.Guess(text, dir);
            }
            if (plan == null) return false;
            var cmd = AiCommand.FromPlan(plan);
            if (cmd == null) return false;
            return RunParsedCommand(cmd, text,
                (plan.FromModel ? "模型的计划：" : "按原话直接判定：") + PrettyPlan(plan) + "（区域：" + label + "）");
        }

        static string PrettyPlan(AiPlan p)
        {
            if (p == null) return "";
            var parts = new List<string>();
            parts.Add(p.Action);
            if (!string.IsNullOrEmpty(p.Path)) parts.Add("路径 " + p.Path);
            if (!string.IsNullOrEmpty(p.Path2)) parts.Add("另 " + p.Path2);
            if (!string.IsNullOrEmpty(p.Target)) parts.Add("格式 " + p.Target);
            if (!string.IsNullOrEmpty(p.Ext)) parts.Add("扩展名 " + p.Ext);
            if (!string.IsNullOrEmpty(p.Keyword)) parts.Add("关键字 " + p.Keyword);
            return string.Join(" · ", parts.ToArray());
        }

        // 把一条已经解析好的指令贴到对话区、确认、执行，并把结果写回
        bool RunParsedCommand(AiCommand cmd, string text, string planNote)
        {
            var main = FindForm() as MainForm;
            var fontText = new Font("Microsoft YaHei UI", 9.5f);
            Append("\r\n你  ·  " + DateTime.Now.ToString("HH:mm") + "\r\n", Theme.P.Accent, new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);
            Append(text, Theme.P.Text, fontText, true);
            bool fromModel = planNote != null && planNote.StartsWith("模型的计划");
            Append(fromModel ? "程序  ·  已理解你的指令，接着在本机执行（模型只负责看懂句子，文件由程序自己读）\r\n"
                             : "程序  ·  这条按本机操作执行，没有发给模型\r\n",
                   Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);
            _input.Clear();

            string title = cmd.Title();
            Append(title + "\r\n", Color.FromArgb(190, 110, 20), new Font("Microsoft YaHei UI", 9f), true);
            if (!string.IsNullOrEmpty(planNote))
                Append(planNote + "\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);
            if (!string.IsNullOrEmpty(cmd.Note))
                Append(cmd.Note + "\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);
            if (cmd.Kind == "bad") return true;
            if (cmd.Kind != "search" && cmd.Kind != "diff" && cmd.Kind != "dup" && cmd.Kind != "songs"
                && cmd.Kind != "stats" && cmd.Files.Count == 0)
            {
                Append("没找到匹配的文件，已停下（没有改动任何文件）。\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);
                return true;
            }
            bool confirmOk = AutoConfirmCommand || Msg.YesNo("识别到你让程序做这件事：\r\n\r\n" + title + "\r\n\r\n现在执行吗？");
            if (!confirmOk)
            {
                Append("已取消，没有改动任何文件。\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);
                return true;
            }

            string result;
            try { result = cmd.Run(this); }
            catch (Exception ex) { result = "执行出错：" + ex.Message; }
            if (result == null) result = "已取消，没有改动任何文件。";
            Append(result + "\r\n", Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), true);
            if (main != null && main.ActivePane != null) { try { main.ActivePane.Refresh2(); } catch { } }
            return true;
        }

        void Send()
        {
            if (_busy) return;
            string userText = _input.Text.Trim();
            string tpl = TemplatePrompt();
            if (userText.Length == 0 && _files.Count == 0) { Msg.Info("请输入问题，或先添加要分析的文件。"); return; }

            // 问“你能做什么”时，直接给本程序真实支持的操作清单（不让小模型胡编 Linux 命令）
            if (userText.Length > 0 && _files.Count == 0 && TryExplainCapabilities(userText)) return;
            // 让程序干活的指令（转格式 / 压缩 / 校验）：能解析就本机直接做，不麻烦模型
            if (userText.Length > 0 && _files.Count == 0 && TryRunCommand(userText)) return;
            // 规则没接住、但明显是“对本机文件做事”的句子：让模型翻成一条操作，再本地执行
            if (userText.Length > 0 && _files.Count == 0 && LooksLikeLocalTask(userText) && TryPlanCommand(userText)) return;

            if (string.IsNullOrEmpty(AppConfig.Ai.Model))
            {
                Msg.Info("尚未选择模型。请先打开“AI 配置”，获取并选择本地模型。");
                OpenConfig(false);
                return;
            }

            string question = userText.Length > 0 ? userText : tpl;
            if (userText.Length > 0 && tpl.Length > 0) question = tpl + "\n\n补充要求：" + userText;

            // 模板和附件数量对不上时先说清楚，别指望模型自己发现
            if (_cbTemplate.SelectedIndex == 2 && _files.Count < 2)
            {
                if (_files.Count == 0)
                {
                    Msg.Info("「对比文件」需要先在上下文里加至少 2 个文件（右上角「添加」）。");
                    return;
                }
                if (!Msg.YesNo("「对比文件」一般要 2 个以上文件，现在只有 1 个：" + Path.GetFileName(_files[0])
                    + "\n\n仍按单文件继续吗？")) return;
            }

            // 图片附件：挑出图片，压成 data URI 后随消息发送（模型能看图，才谈得上“解读图片”）
            var imgPaths = new List<string>();
            int imgExtra = 0;
            foreach (string f in _files)
            {
                if (!AiImage.IsImage(f)) continue;
                if (imgPaths.Count >= AiImage.MaxImages) { imgExtra++; continue; }
                imgPaths.Add(f);
            }
            bool vision = AiImage.IsVisionModel(AppConfig.Ai.Model);
            // 更准：先问本机服务这个模型到底带不带 vision，问不出来才按名字猜
            bool? capVision = AiImage.QueryVision(AppConfig.Ai.Clone(), AppConfig.Ai.Model);
            if (capVision.HasValue) vision = capVision.Value;
            bool capVisionFinal = vision;

            string context = BuildContext(_files, vision ? imgPaths.Count : 0);
            var content = new StringBuilder();
            if (context.Length > 0) content.Append(context).Append("\r\n\r\n");
            content.Append(question);

            var userMsg = new ChatMessage("user", content.ToString());
            _history.Add(userMsg);
            if (_history.Count > 12) _history.RemoveRange(0, _history.Count - 12);
            // 只让本轮带上图像，历史里的旧图不再重复上传
            foreach (var h in _history) if (h != userMsg) h.Images = null;

            Append("\r\n你  ·  " + DateTime.Now.ToString("HH:mm") + "\r\n", Theme.P.Accent, new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);
            string tag = _files.Count > 0 ? "[附带 " + _files.Count + " 个文件" + (vision && imgPaths.Count > 0 ? " · 其中图片 " + imgPaths.Count + " 张，图像随消息发送" : "") + "] " : "";
            Append(tag + question, Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), true);
            if (imgPaths.Count > 0)
            {
                string hint = VisionHintFor(AppConfig.Ai.Model);
                if (hint.Length > 0)
                    Append(hint, Color.FromArgb(190, 110, 20), new Font("Microsoft YaHei UI", 9f), true);
            }
            if (imgExtra > 0)
                Append("[提示] 一次最多发送 " + AiImage.MaxImages + " 张图片，" + imgExtra + " 张未发送。\r\n",
                       Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);
            Append("AI  ·  " + AppConfig.Ai.Model + "\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), true);

            _assistantStart = -1;
            _assistantText.Clear();
            _thinkText.Clear();
            _lastFinish = null;
            _thinkHeader = false;
            lock (_bufLock) { _buffer.Clear(); _thinkBuffer.Clear(); }
            _input.Clear();
            _busy = true;
            _btnSend.Enabled = false;
            _btnStop.Enabled = true;
            _status.Text = "正在请求 " + AppConfig.Ai.BaseUrl + " ...";
            _cts = new CancellationTokenSource();
            _flushTimer.Start();

            var cfg = AppConfig.Ai.Clone();
            var msgs = new List<ChatMessage>();
            msgs.Add(new ChatMessage("system", cfg.SystemPrompt));
            msgs.AddRange(_history);
            var token = _cts.Token;

            var thread = new Thread(delegate ()
            {
                string error = null;
                string answer = "";
                try
                {
                    if (capVisionFinal && imgPaths.Count > 0)
                    {
                        var uris = new List<string>();
                        var notes = new List<string>();
                        foreach (string p in imgPaths)
                        {
                            try
                            {
                                long bytes; string note;
                                uris.Add(AiImage.Encode(p, out bytes, out note));
                                notes.Add(Path.GetFileName(p) + "：" + note);
                            }
                            catch (Exception ex) { notes.Add(Path.GetFileName(p) + " 发送失败（" + ex.Message + "）"); }
                        }
                        userMsg.Images = uris;
                        string info = string.Join("；", notes.ToArray());
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                _status.Text = uris.Count > 0 ? "已随消息发送 " + uris.Count + " 张图片 · " + info : "图片未能发送 · " + info;
                            }));
                        }
                        catch { }
                    }

                    answer = AiClient.Chat(cfg, msgs, delegate (string delta)
                    {
                        lock (_bufLock) _buffer.Append(delta);
                    }, delegate (string think)
                    {
                        lock (_bufLock) _thinkBuffer.Append(think);
                    }, delegate (string fr)
                    {
                        _lastFinish = fr;
                    }, token);
                }
                catch (OperationCanceledException) { error = "已停止"; }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate { OnDone(answer, error); }));
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        // —— 自检用：直接问一句，供 --ai-ui 验证“输入问题后能否看到回答” ——
        public bool SelfTestBusy { get { return _busy; } }
        public void SelfTestAsk(string question)
        {
            _input.Text = question ?? "";
            Send();
        }

        // —— 自检用：按模板提问（0 自由提问 · 1 解析文件 · 2 对比文件 · 3 代码审查 · 4 内容摘要 · 5 提取要点/TODO）
        public string SelfTestTemplateNames()
        {
            return string.Join(" / ", _cbTemplate.Items.Cast<object>().Select(o => Convert.ToString(o)).ToArray());
        }
        public string SelfTestTemplatePrompt(int index)
        {
            int old = _cbTemplate.SelectedIndex;
            _cbTemplate.SelectedIndex = Math.Max(0, Math.Min(_cbTemplate.Items.Count - 1, index));
            string p = TemplatePrompt();
            _cbTemplate.SelectedIndex = old;
            return p;
        }
        public void SelfTestAskTemplate(int index, string question)
        {
            _cbTemplate.SelectedIndex = Math.Max(0, Math.Min(_cbTemplate.Items.Count - 1, index));
            _input.Text = question ?? "";
            Send();
        }
        public string SelfTestTranscript() { return _chat.Text; }
        public string SelfTestStatus() { return _status.Text; }
        void OnDone(string answer, string error)
        {
            FlushBuffer();
            // 图片只发这一轮，答完就释放，别一直占着几 MB 的 base64
            foreach (var h in _history) h.Images = null;
            _flushTimer.Stop();
            _busy = false;
            _btnSend.Enabled = true;
            _btnStop.Enabled = false;
            if (!string.IsNullOrEmpty(error) && error != "已停止")
            {
                Append("\r\n[错误] " + error + "\r\n", Color.FromArgb(200, 60, 60), new Font("Microsoft YaHei UI", 9f), true);
                _status.Text = "请求失败 · 详见上方说明";
                return;
            }
            string text = _assistantText.ToString();
            if (text.Length > 0)
            {
                _history.Add(new ChatMessage("assistant", text));
                ReformatAssistant(text);
            }
            if (error == "已停止") Append("\r\n[已停止生成]\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), true);

            // 正文为空是最常见的“AI 没反应”：把原因和下一步说清楚，而不是只显示“完成 0 字符”
            if (text.Length == 0)
            {
                string hint;
                if (_lastFinish == "length")
                {
                    // 建议里也不写死模型名：从本机列表里挑一个不带思考的，挑不出来就说“换一个”
                    var nonThink = new List<string>();
                    foreach (object o in _cbModel.Items)
                    {
                        string s = Convert.ToString(o);
                        if (string.IsNullOrEmpty(s) || nonThink.Contains(s)) continue;
                        if (string.Equals(s, AppConfig.Ai.Model, StringComparison.OrdinalIgnoreCase)) continue;
                        if (AiTuner.IsThinking(s)) continue;
                        nonThink.Add(s);
                        if (nonThink.Count >= 3) break;
                    }
                    hint = "模型把输出额度全部用在了思考过程上，正式回答被截断为空。\n" +
                           "处理办法：打开「AI 配置」把“最大输出 tokens”调大（例如 4096）" +
                           (nonThink.Count > 0
                               ? "，或换成本机另一个不做长思考的模型：" + string.Join("、", nonThink.ToArray()) + "。"
                               : "，或换一个不做长思考的模型。");
                }
                else if (_thinkText.Length > 0)
                    hint = "模型只返回了思考过程，没有给出正式回答。可把“最大输出 tokens”调大后重试，或换一个不做思考的模型。";
                else
                    hint = "模型没有返回任何内容。请检查「AI 配置」里的服务地址与模型名是否一致（可点“模型管理 → 测试连接”），必要时换一个模型。";
                Append("\r\n[提示] " + hint + "\r\n", Color.FromArgb(190, 110, 20), new Font("Microsoft YaHei UI", 9f), true);
                _status.Text = "未收到回答 · 见上方提示";
                return;
            }
            _status.Text = "完成 · " + text.Length + " 字符";
        }

        void FlushBuffer()
        {
            string think = null;
            string chunk;
            lock (_bufLock)
            {
                if (_thinkBuffer.Length > 0) { think = _thinkBuffer.ToString(); _thinkBuffer.Clear(); }
                if (_buffer.Length == 0) chunk = null; else { chunk = _buffer.ToString(); _buffer.Clear(); }
            }
            _chat.BeginBatch();      // 一批（思考块 + 正文）只重绘一次，滚动也只发生一次
            try
            {
                // 思考型模型（qwen3 等）的推理过程：先以暗色斜体显示，避免“界面半天没反应”
                if (!string.IsNullOrEmpty(think))
                {
                    if (!_thinkHeader)
                    {
                        _thinkHeader = true;
                        Append("（思考过程，仅供参考）\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 8.5f, FontStyle.Italic), true);
                    }
                    _thinkText.Append(think);
                    Append(think, Theme.P.SubtleText, new Font("Microsoft YaHei UI", 8.5f, FontStyle.Italic), false);
                }
                if (!string.IsNullOrEmpty(chunk))
                {
                    if (_assistantText.Length == 0)
                    {
                        _assistantStart = _chat.TextLength;   // 正式回答从这里开始，格式化时只重排这一段
                        if (_thinkHeader) Append("\r\n", Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), false);
                    }
                    _assistantText.Append(chunk);
                    Append(chunk, Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f), false);
                }
            }
            finally { _chat.EndBatch(); }
        }

        // 自检用：把一段含标题/表格/分隔线的示例按“回复渲染”的同一套逻辑画出来
        public void RenderMarkdownSample(string md)
        {
            _chat.ReadOnly = false;
            _chat.Clear();
            _chat.ReadOnly = true;
            Append("（自检样例：这一屏是模型回复的排版效果）\r\n\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 9f), false);
            _assistantStart = _chat.TextLength;
            _chat.AppendSmooth(md, Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f));
            ReformatAssistant(md);
            _chat.ResetScrollState();
        }

        void ReformatAssistant(string text)
        {
            if (_assistantStart < 0) return;
            try
            {
                _chat.BeginBatch();
                // 只读文本框里改 SelectedText 是无效的（旧实现因此把回答显示了两遍），先临时放开只读
                bool ro = _chat.ReadOnly;
                try
                {
                    _chat.ReadOnly = false;
                    int start = Math.Min(_assistantStart, _chat.TextLength);
                    _chat.Select(start, _chat.TextLength - start);
                    _chat.SelectedText = "";
                    _chat.SelectionStart = start;
                    AppendMarkdown(text);
                    _chat.ResetScrollState();
                }
                finally { _chat.ReadOnly = ro; }
            }
            catch (Exception ex) { Log.Warn("格式化回复失败: " + ex.Message); }
            finally { _chat.EndBatch(); }
        }

        void AppendMarkdown(string md)
        {
            bool inCode = false;
            var lines = md.Replace("\r\n", "\n").Split('\n');
            for (int idx = 0; idx < lines.Length; idx++)
            {
                string line = lines[idx].TrimEnd();
                if (line.TrimStart().StartsWith("```"))
                {
                    inCode = !inCode;
                    continue;
                }
                if (inCode)
                {
                    Append(line + "\r\n", Theme.P.Dark ? Color.FromArgb(170, 220, 255) : Color.FromArgb(30, 60, 100), new Font("Consolas", 9.5f), false);
                    continue;
                }
                if (line.StartsWith("#"))
                {
                    Append(line.TrimStart('#').Trim() + "\r\n", Theme.P.Text, new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold), false);
                    continue;
                }
                // 表格：连续的 | a | b | 行整体按列对齐，别把竖线原样吐出来
                if (IsTableRow(line))
                {
                    var block = new List<string>();
                    while (idx < lines.Length && IsTableRow(lines[idx].TrimEnd())) { block.Add(lines[idx].Trim()); idx++; }
                    idx--;
                    AppendTable(block);
                    continue;
                }
                string t = line.Trim();
                // --- / *** / ___ 这种分隔线不要原样露出来，画一条细线代替
                if (t.Length >= 3 && (t.All(ch => ch == '-') || t.All(ch => ch == '*') || t.All(ch => ch == '_')))
                {
                    Append("─".PadRight(Math.Min(40, Math.Max(12, t.Length * 4)), '─') + "\r\n", Theme.P.SubtleText, new Font("Microsoft YaHei UI", 8.5f), false);
                    continue;
                }
                AppendInline(line + "\r\n");
            }
        }

        static bool IsTableRow(string line)
        {
            string t = (line ?? "").Trim();
            if (t.Length < 3 || !t.StartsWith("|")) return false;
            return t.IndexOf('|', 1) > 0;
        }

        // |---|---| 这种对齐行
        static bool IsTableSeparator(string line)
        {
            string t = (line ?? "").Trim().Trim('|');
            if (t.Length == 0) return false;
            foreach (string cell in t.Split('|'))
            {
                string c = cell.Trim();
                if (c.Length == 0) return false;
                foreach (char ch in c) if (ch != '-' && ch != ':') return false;
            }
            return true;
        }

        static List<string> TableCells(string line)
        {
            string t = (line ?? "").Trim();
            if (t.StartsWith("|")) t = t.Substring(1);
            if (t.EndsWith("|")) t = t.Substring(0, t.Length - 1);
            var cells = new List<string>();
            foreach (string c in t.Split('|')) cells.Add(c.Trim());
            return cells;
        }

        void AppendTable(List<string> block)
        {
            if (block == null || block.Count == 0) return;
            var rows = new List<List<string>>();
            bool header = false;
            for (int i = 0; i < block.Count; i++)
            {
                if (IsTableSeparator(block[i])) { if (i == 1) header = true; continue; }
                rows.Add(TableCells(block[i]));
            }
            if (rows.Count == 0) return;

            int cols = 0;
            foreach (var r in rows) cols = Math.Max(cols, r.Count);
            if (cols == 0) return;

            // 制表位让各列在 RichTextBox 里对齐，长内容超出就自然折行
            int width = Math.Max(240, _chat.ClientSize.Width - 36);
            int step = Math.Max(64, width / cols);
            var tabs = new int[cols];
            for (int i = 0; i < cols; i++) tabs[i] = step * (i + 1);

            var normal = new Font("Microsoft YaHei UI", 9.5f);
            var bold = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            for (int r = 0; r < rows.Count; r++)
            {
                var cells = rows[r];
                var sb = new System.Text.StringBuilder();
                for (int c = 0; c < cols; c++)
                {
                    sb.Append(c < cells.Count ? cells[c] : "");
                    sb.Append(c == cols - 1 ? "\r\n" : "\t");
                }
                _chat.AppendSmooth(sb.ToString(), header && r == 0 ? Theme.P.Text : Theme.P.Text, header && r == 0 ? bold : normal, tabs);
            }
            _chat.AppendSmooth("\r\n", Theme.P.Text, normal);
        }

        void AppendInline(string line)
        {
            int i = 0;
            var normal = new Font("Microsoft YaHei UI", 9.5f);
            while (i < line.Length)
            {
                int b = line.IndexOf("**", i, StringComparison.Ordinal);
                int c = line.IndexOf("`", i, StringComparison.Ordinal);
                int next = -1;
                bool bold = false;
                if (b >= 0 && (c < 0 || b < c)) { next = b; bold = true; }
                else if (c >= 0) { next = c; }
                if (next < 0)
                {
                    Append(line.Substring(i), Theme.P.Text, normal, false);
                    return;
                }
                if (next > i) Append(line.Substring(i, next - i), Theme.P.Text, normal, false);
                string marker = bold ? "**" : "`";
                int end = line.IndexOf(marker, next + marker.Length, StringComparison.Ordinal);
                if (end < 0) { Append(line.Substring(next), Theme.P.Text, normal, false); return; }
                string inner = line.Substring(next + marker.Length, end - next - marker.Length);
                if (bold) Append(inner, Theme.P.Text, new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), false);
                else Append(inner, Theme.P.Dark ? Color.FromArgb(170, 220, 255) : Color.FromArgb(140, 40, 90), new Font("Consolas", 9.5f), false);
                i = end + marker.Length;
            }
        }

        string BuildContext(List<string> files, int imagesSent)
        {
            return AiContext.Build(files, imagesSent);
        }

        public void StopStreaming()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                _status.Text = "已请求停止...";
            }
        }
    }
}
