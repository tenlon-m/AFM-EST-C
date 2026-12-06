using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class SearchPanel : UserControl
    {
        TextBox _dir, _name, _content, _pattern;
        ComboBox _type;
        Button _btnSearch, _btnStop, _btnExport;
        ListView _list;
        Label _status;
        CancellationTokenSource _cts;
        int _found;
        DateTime _start;
        List<SearchHit> _hits = new List<SearchHit>();

        public event Action<string> RevealRequested;
        public event Action<List<string>> AiRequested;

        class SearchHit
        {
            public string Path;
            public string Name;
            public string Folder;
            public long Size;
            public DateTime Modified;
            public string Snippet;
        }

        public SearchPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;
            var top = new Panel { Dock = DockStyle.Top, Height = 174, Padding = new Padding(6, 6, 6, 4) };
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0)
            };
            top.Controls.Add(flow);

            Panel Row()
            {
                var p = new Panel { Height = 28, Width = 320, Margin = new Padding(0, 0, 0, 5) };
                flow.Controls.Add(p);
                return p;
            }

            Label Tag(string text, int width = 66)
            {
                return new Label { Text = text, Dock = DockStyle.Left, Width = width, TextAlign = ContentAlignment.MiddleLeft };
            }

            _dir = new TextBox();
            var btnBrowse = new Button { Text = "浏览", Dock = DockStyle.Right, Width = 56, Height = 24 };
            var r1 = Row();
            _dir.Dock = DockStyle.Fill;
            r1.Controls.Add(_dir);
            r1.Controls.Add(btnBrowse);
            r1.Controls.Add(Tag("目录"));

            _name = new TextBox();
            var r2 = Row();
            _name.Dock = DockStyle.Fill;
            r2.Controls.Add(_name);
            r2.Controls.Add(Tag("名称包含"));

            _type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            _type.Items.AddRange(new object[] { "*.*", "*.txt", "*.md", "*.cs", "*.py", "*.json", "*.log", "*.doc*", "*.xls*", "*.pdf", "*.jpg", "*.png", "*.zip" });
            _type.Text = "*.*";
            var r3 = Row();
            _type.Dock = DockStyle.Fill;
            r3.Controls.Add(_type);
            r3.Controls.Add(Tag("类型"));

            _content = new TextBox();
            var r4 = Row();
            _content.Dock = DockStyle.Fill;
            r4.Controls.Add(_content);
            r4.Controls.Add(Tag("内容包含"));

            _pattern = new TextBox { Visible = false };

            _btnSearch = new Button { Text = "开始搜索", Width = 92, Height = 26 };
            _btnStop = new Button { Text = "停止", Width = 66, Height = 26, Enabled = false };
            _btnExport = new Button { Text = "导出", Width = 66, Height = 26, Enabled = false };
            var r5 = Row();
            r5.Height = 32;
            int bx = 0;
            foreach (var b in new[] { _btnSearch, _btnStop, _btnExport })
            {
                b.Left = bx;
                b.Top = 2;
                r5.Controls.Add(b);
                bx += b.Width + 8;
            }

            btnBrowse.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = Directory.Exists(_dir.Text) ? _dir.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (fbd.ShowDialog(this) == DialogResult.OK) _dir.Text = fbd.SelectedPath;
                }
            };

            _btnSearch.Click += delegate { StartSearch(); };
            _btnStop.Click += delegate { if (_cts != null) _cts.Cancel(); };
            _btnExport.Click += delegate { Export(); };

            flow.Resize += delegate
            {
                int w = Math.Max(150, flow.ClientSize.Width - 18);
                foreach (Control c in flow.Controls) c.Width = w;
            };

            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
            _list.Columns.Add("名称", 190);
            _list.Columns.Add("位置", 200);
            _list.Columns.Add("大小", 80, HorizontalAlignment.Right);
            _list.Columns.Add("修改时间", 120);
            _list.Columns.Add("匹配", 220);
            _list.Resize += delegate
            {
                int avail = Math.Max(160, _list.ClientSize.Width - 22);
                _list.Columns[0].Width = (int)(avail * 0.30);
                _list.Columns[1].Width = (int)(avail * 0.26);
                _list.Columns[2].Width = (int)(avail * 0.12);
                _list.Columns[3].Width = (int)(avail * 0.14);
                _list.Columns[4].Width = Math.Max(80, avail - _list.Columns[0].Width - _list.Columns[1].Width - _list.Columns[2].Width - _list.Columns[3].Width);
            };
            _list.DoubleClick += delegate
            {
                if (_list.SelectedItems.Count == 0) return;
                var hit = (SearchHit)_list.SelectedItems[0].Tag;
                Shell.Open(hit.Path);
            };
            _list.MouseUp += delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Right || _list.SelectedItems.Count == 0) return;
                var hit = (SearchHit)_list.SelectedItems[0].Tag;
                var menu = new ContextMenuStrip();
                menu.ShowImageMargin = false;
                menu.Items.Add("打开", null, delegate { Shell.Open(hit.Path); });
                menu.Items.Add("打开所在文件夹", null, delegate { if (RevealRequested != null) RevealRequested(hit.Path); });
                menu.Items.Add("复制路径", null, delegate { Shell.CopyText(hit.Path); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("用 AI 分析", null, delegate
                {
                    var paths = _list.SelectedItems.Cast<ListViewItem>().Select(x => ((SearchHit)x.Tag).Path).ToList();
                    if (AiRequested != null) AiRequested(paths);
                });
                Theme.Apply(menu);
                menu.Show(_list, e.Location);
            };

            _status = new Label { Dock = DockStyle.Bottom, Height = 24, Text = "输入条件后开始搜索", ForeColor = Theme.P.SubtleText, Padding = new Padding(8, 4, 0, 0) };

            Controls.Add(_list);
            Controls.Add(_status);
            Controls.Add(top);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            _list.BackColor = Theme.P.Surface;
            _list.ForeColor = Theme.P.Text;
        }

        public void SetRoot(string path)
        {
            if (Directory.Exists(path)) _dir.Text = path;
        }

        // 把文件/文件夹拖到「搜索」标签：自动填目录 + 关键词，并直接开搜
        public void UseDropped(List<string> paths, bool startNow)
        {
            if (paths == null || paths.Count == 0) return;
            var files = paths.FindAll(x => File.Exists(x));
            var dirs = paths.FindAll(x => Directory.Exists(x));

            if (files.Count == 0 && dirs.Count > 0)
            {
                _dir.Text = dirs[0];
                _name.Text = "";
            }
            else if (files.Count == 1)
            {
                string d = Path.GetDirectoryName(files[0]);
                if (!string.IsNullOrEmpty(d)) _dir.Text = d;
                _name.Text = Path.GetFileName(files[0]);
            }
            else
            {
                string d = Path.GetDirectoryName(files[0]);
                if (!string.IsNullOrEmpty(d)) _dir.Text = d;
                var exts = new List<string>();
                foreach (string f in files)
                {
                    string e = Path.GetExtension(f);
                    if (!string.IsNullOrEmpty(e) && !exts.Contains(e, StringComparer.OrdinalIgnoreCase)) exts.Add(e);
                }
                // 同一个扩展名就按 *.ext 搜整类，否则按第一个文件的关键词片段搜
                _name.Text = exts.Count == 1 ? "*" + exts[0] : Path.GetFileNameWithoutExtension(files[0]);
            }
            _dir.Focus();
            if (startNow && Directory.Exists(_dir.Text.Trim())) StartSearch();
        }

        // 自检用：把当前目录/关键词/状态/命中数摊平成文字
        public string DumpState()
        {
            return "目录: " + _dir.Text + "\r\n名称包含: " + _name.Text + "\r\n状态: " + _status.Text + "\r\n命中: " + _list.Items.Count;
        }

        void StartSearch()
        {
            if (_cts != null) { _cts.Cancel(); return; }
            string root = _dir.Text.Trim();
            if (!Directory.Exists(root)) { Msg.Warn("请选择存在的搜索目录。"); return; }
            _hits.Clear();
            _list.Items.Clear();
            _found = 0;
            _start = DateTime.Now;
            _cts = new CancellationTokenSource();
            _btnSearch.Text = "搜索中...";
            _btnStop.Enabled = true;
            _btnExport.Enabled = false;
            _status.Text = "正在搜索...";

            string nameFilter = _name.Text.Trim();
            string typeFilter = _type.Text.Trim();
            string content = _content.Text;
            var query = SearchQuery.Parse(nameFilter);
            var token = _cts.Token;

            var thread = new Thread(delegate () { DoSearch(root, query, typeFilter, content, token); });
            thread.IsBackground = true;
            thread.Start();
        }

        // 搜索语法：name 里可混写 size:>10mb / size:<500kb / size:1mb-10mb
        //                            date:>2026-01-01 / date:<2026-06 / date:2026-01-01..2026-03-31
        //                            ext:jpg,png   （type: 同义）
        public class SearchQuery
        {
            public string Text = "";
            public long MinSize = -1, MaxSize = -1;
            public DateTime From = DateTime.MinValue, To = DateTime.MaxValue;
            public string[] Exts;

            public static SearchQuery Parse(string raw)
            {
                var q = new SearchQuery();
                if (string.IsNullOrEmpty(raw)) return q;
                var words = new List<string>();
                foreach (var part in raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string lower = part.ToLowerInvariant();
                    if (lower.StartsWith("size:")) { ParseSize(q, part.Substring(5)); continue; }
                    if (lower.StartsWith("date:")) { ParseDate(q, part.Substring(5)); continue; }
                    if (lower.StartsWith("ext:") || lower.StartsWith("type:"))
                    {
                        var exts = part.Substring(part.IndexOf(':') + 1).Split(',');
                        var list = new List<string>();
                        foreach (var e in exts)
                        {
                            string x = e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant();
                            if (x.Length > 0) list.Add(x);
                        }
                        if (list.Count > 0) q.Exts = list.ToArray();
                        continue;
                    }
                    words.Add(part);
                }
                q.Text = string.Join(" ", words.ToArray());
                return q;
            }

            static void ParseSize(SearchQuery q, string v)
            {
                v = v.Trim().ToLowerInvariant();
                bool gt = v.StartsWith(">"), lt = v.StartsWith("<");
                if (gt || lt) v = v.Substring(1);
                int dash = v.IndexOf('-', 1);
                if (!gt && !lt && dash > 0)
                {
                    long a, b;
                    if (TrySize(v.Substring(0, dash), out a)) q.MinSize = a;
                    if (TrySize(v.Substring(dash + 1), out b)) q.MaxSize = b;
                    return;
                }
                long n;
                if (!TrySize(v, out n)) return;
                if (gt) q.MinSize = n; else if (lt) q.MaxSize = n; else { q.MinSize = n; q.MaxSize = n; }
            }

            static bool TrySize(string s, out long bytes)
            {
                bytes = 0;
                s = s.Trim();
                double k = 1;
                if (s.EndsWith("kb")) { k = 1024; s = s.Substring(0, s.Length - 2); }
                else if (s.EndsWith("mb")) { k = 1024d * 1024; s = s.Substring(0, s.Length - 2); }
                else if (s.EndsWith("gb")) { k = 1024d * 1024 * 1024; s = s.Substring(0, s.Length - 2); }
                else if (s.EndsWith("k")) { k = 1024; s = s.Substring(0, s.Length - 1); }
                else if (s.EndsWith("m")) { k = 1024d * 1024; s = s.Substring(0, s.Length - 1); }
                else if (s.EndsWith("g")) { k = 1024d * 1024 * 1024; s = s.Substring(0, s.Length - 1); }
                double d;
                if (!double.TryParse(s, out d)) return false;
                bytes = (long)(d * k);
                return true;
            }

            static void ParseDate(SearchQuery q, string v)
            {
                v = v.Trim();
                bool gt = v.StartsWith(">"), lt = v.StartsWith("<");
                if (gt || lt) v = v.Substring(1);
                int dots = v.IndexOf("..", StringComparison.Ordinal);
                if (dots > 0)
                {
                    DateTime a, b;
                    if (DateTime.TryParse(v.Substring(0, dots), out a)) q.From = a;
                    if (DateTime.TryParse(v.Substring(dots + 2), out b)) q.To = b.AddDays(1).AddSeconds(-1);
                    return;
                }
                int dash = v.IndexOf('-', 1);
                int dash2 = dash > 0 ? v.IndexOf('-', dash + 1) : -1;
                if (dash2 < 0 && dash > 0 && v.Length <= 8)
                {
                    // 只给年月：2026-11
                    DateTime month;
                    if (DateTime.TryParse(v + "-01", out month))
                    {
                        if (lt) q.To = month.AddSeconds(-1);
                        else if (gt) q.From = month.AddMonths(1);
                        else { q.From = month; q.To = month.AddMonths(1).AddSeconds(-1); }
                        return;
                    }
                }
                DateTime d;
                if (!DateTime.TryParse(v, out d)) return;
                if (gt) q.From = d.AddDays(1);
                else if (lt) q.To = d.AddSeconds(-1);
                else { q.From = d; q.To = d.AddDays(1).AddSeconds(-1); }
            }

            public bool Match(FileInfo fi)
            {
                if (MinSize >= 0 && fi.Length < MinSize) return false;
                if (MaxSize >= 0 && fi.Length > MaxSize) return false;
                if (From > DateTime.MinValue && fi.LastWriteTime < From) return false;
                if (To < DateTime.MaxValue && fi.LastWriteTime > To) return false;
                if (Exts != null && Exts.Length > 0)
                {
                    string e = Path.GetExtension(fi.Name).TrimStart('.').ToLowerInvariant();
                    if (Array.IndexOf(Exts, e) < 0) return false;
                }
                return string.IsNullOrEmpty(Text) || fi.Name.IndexOf(Text, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        void DoSearch(string root, SearchQuery query, string typeFilter, string content, CancellationToken token)
        {
            string typeRegex = string.IsNullOrEmpty(typeFilter) || typeFilter == "*.*" ? null : WildcardToRegex(typeFilter);
            var stack = new Stack<string>();
            stack.Push(root);
            int scanned = 0;
            var pending = new List<SearchHit>();
            DateTime lastFlush = DateTime.Now;

            while (stack.Count > 0 && !token.IsCancellationRequested)
            {
                string dir = stack.Pop();
                if (dir.Length > 240) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        if (token.IsCancellationRequested) break;
                        scanned++;
                        string name = Path.GetFileName(f);
                        if (typeRegex != null && !Regex.IsMatch(name, typeRegex, RegexOptions.IgnoreCase)) continue;
                        if (!string.IsNullOrEmpty(query.Text) && name.IndexOf(query.Text, StringComparison.OrdinalIgnoreCase) < 0) continue;

                        string snippet = null;
                        if (!string.IsNullOrEmpty(content))
                        {
                            snippet = ContentMatch(f, content, token);
                            if (snippet == null) continue;
                        }
                        var fi = new FileInfo(f);
                        if (!query.Match(fi)) continue;
                        pending.Add(new SearchHit
                        {
                            Path = f,
                            Name = name,
                            Folder = dir,
                            Size = fi.Length,
                            Modified = fi.LastWriteTime,
                            Snippet = snippet
                        });
                        if (pending.Count > 100)
                        {
                            Flush(pending);
                            lastFlush = DateTime.Now;
                        }
                    }
                    foreach (string d in Directory.GetDirectories(dir))
                    {
                        try
                        {
                            var di = new DirectoryInfo(d);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch (Exception ex) { Log.Warn("搜索跳过目录 " + dir + " : " + ex.Message); }

                if ((DateTime.Now - lastFlush).TotalMilliseconds > 300)
                {
                    Flush(pending);
                    lastFlush = DateTime.Now;
                    UpdateStatus(scanned, false);
                }
                if (_hits.Count > 50000) break;
            }
            Flush(pending);
            UpdateStatus(scanned, true);
        }

        void Flush(List<SearchHit> pending)
        {
            if (pending.Count == 0) return;
            var batch = new List<SearchHit>(pending);
            pending.Clear();
            try
            {
                BeginInvoke(new Action(delegate
                {
                    _list.BeginUpdate();
                    foreach (var h in batch)
                    {
                        _hits.Add(h);
                        var it = new ListViewItem(h.Name);
                        it.Tag = h;
                        it.SubItems.Add(h.Folder);
                        it.SubItems.Add(Fmt.Size(h.Size));
                        it.SubItems.Add(Fmt.DateTime2(h.Modified));
                        it.SubItems.Add(h.Snippet ?? "");
                        _list.Items.Add(it);
                    }
                    _list.EndUpdate();
                    _found = _list.Items.Count;
                }));
            }
            catch { }
        }

        void UpdateStatus(int scanned, bool done)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    double sec = (DateTime.Now - _start).TotalSeconds;
                    _status.Text = "找到 " + _found + " 个结果  ·  扫描 " + scanned + " 个文件  ·  用时 " + sec.ToString("0.0") + " 秒" + (done ? "" : "  ·  搜索中...");
                    if (done)
                    {
                        _btnSearch.Text = "开始搜索";
                        _btnStop.Enabled = false;
                        _btnExport.Enabled = _found > 0;
                        _cts = null;
                    }
                }));
            }
            catch { }
        }

        static string ContentMatch(string path, string keyword, CancellationToken token)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Length > 20 * 1024 * 1024) return null;
                if (!TextFile.IsText(path)) return null;
                Encoding enc; bool truncated; long size;
                string body = TextFile.ReadText(path, 20 * 1024 * 1024, out enc, out truncated, out size);
                using (var reader = new StringReader(body))
                {
                    string line;
                    int lineNo = 0;
                    while ((line = reader.ReadLine()) != null)
                    {
                        lineNo++;
                        if (token.IsCancellationRequested) return null;
                        if (lineNo > 200000) break;
                        int idx = line.IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase);
                        if (idx >= 0)
                        {
                            int st = Math.Max(0, idx - 20);
                            int len = Math.Min(line.Length - st, keyword.Length + 60);
                            return "第 " + lineNo + " 行: " + line.Substring(st, len).Trim();
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        static string WildcardToRegex(string pattern)
        {
            return "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        }

        void Export()
        {
            if (_hits.Count == 0) return;
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "CSV 文件 (*.csv)|*.csv|HTML 报告 (*.html)|*.html";
                sfd.FileName = "搜索结果_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                if (sfd.FilterIndex == 2)
                {
                    sb.AppendLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>AFM-EST 搜索结果</title>");
                    sb.AppendLine("<style>body{font-family:'Microsoft YaHei UI',sans-serif;font-size:13px;margin:24px}h1{font-size:18px}table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #e5e5e5;padding:6px 8px;text-align:left}th{background:#f3f3f3}</style></head><body>");
                    sb.AppendLine("<h1>搜索结果 · " + _hits.Count + " 项</h1><table><tr><th>名称</th><th>位置</th><th>大小</th><th>修改时间</th><th>匹配</th></tr>");
                    foreach (var h in _hits)
                        sb.AppendLine("<tr><td>" + Html.E(h.Name) + "</td><td>" + Html.E(h.Folder) + "</td><td>" + Fmt.Size(h.Size) + "</td><td>" + Fmt.DateTime2(h.Modified) + "</td><td>" + Html.E(h.Snippet) + "</td></tr>");
                    sb.AppendLine("</table></body></html>");
                }
                else
                {
                    sb.AppendLine("名称,位置,大小,修改时间,匹配");
                    foreach (var h in _hits)
                        sb.AppendLine(Html.Csv(h.Name) + "," + Html.Csv(h.Folder) + "," + h.Size + "," + Fmt.DateTime2(h.Modified) + "," + Html.Csv(h.Snippet));
                }
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                Msg.Info("已导出：" + sfd.FileName);
            }
        }
    }
}
