using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public enum DiffKind { Same, Added, Removed }

    public class DiffLine
    {
        public int LeftNo;
        public int RightNo;
        public string Text;
        public DiffKind Kind;
    }

    public static class DiffEngine
    {
        const int MaxDpLines = 2200;

        public static List<DiffLine> Compare(string left, string right, bool ignoreCase, bool ignoreWs)
        {
            string[] a = Split(left, ignoreCase, ignoreWs);
            string[] b = Split(right, ignoreCase, ignoreWs);
            var result = new List<DiffLine>();
            if (a.Length > MaxDpLines || b.Length > MaxDpLines)
            {
                // fallback: simple paired walk
                int n = Math.Max(a.Length, b.Length);
                for (int i = 0; i < n; i++)
                {
                    string la = i < a.Length ? a[i] : null;
                    string lb = i < b.Length ? b[i] : null;
                    if (la == lb) result.Add(new DiffLine { LeftNo = i + 1, RightNo = i + 1, Text = la, Kind = DiffKind.Same });
                    else
                    {
                        if (la != null) result.Add(new DiffLine { LeftNo = i + 1, RightNo = 0, Text = la, Kind = DiffKind.Removed });
                        if (lb != null) result.Add(new DiffLine { LeftNo = 0, RightNo = i + 1, Text = lb, Kind = DiffKind.Added });
                    }
                }
                return result;
            }

            int[,] dp = new int[a.Length + 1, b.Length + 1];
            for (int i = a.Length - 1; i >= 0; i--)
                for (int j = b.Length - 1; j >= 0; j--)
                    dp[i, j] = a[i] == b[j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            int x = 0, y = 0;
            while (x < a.Length && y < b.Length)
            {
                if (a[x] == b[y])
                {
                    result.Add(new DiffLine { LeftNo = x + 1, RightNo = y + 1, Text = a[x], Kind = DiffKind.Same });
                    x++; y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1])
                {
                    result.Add(new DiffLine { LeftNo = x + 1, RightNo = 0, Text = a[x], Kind = DiffKind.Removed });
                    x++;
                }
                else
                {
                    result.Add(new DiffLine { LeftNo = 0, RightNo = y + 1, Text = b[y], Kind = DiffKind.Added });
                    y++;
                }
            }
            while (x < a.Length) { result.Add(new DiffLine { LeftNo = x + 1, Text = a[x], Kind = DiffKind.Removed }); x++; }
            while (y < b.Length) { result.Add(new DiffLine { RightNo = y + 1, Text = b[y], Kind = DiffKind.Added }); y++; }
            return result;
        }

        static string[] Split(string text, bool ignoreCase, bool ignoreWs)
        {
            string src = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = src.Length == 0 ? new string[0] : src.Split('\n');
            // 末尾换行产生的空行不算独立行
            if (lines.Length > 0 && lines[lines.Length - 1].Length == 0)
                lines = lines.Take(lines.Length - 1).ToArray();
            if (!ignoreCase && !ignoreWs) return lines;
            var copy = new string[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i];
                if (ignoreWs) s = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray());
                if (ignoreCase) s = s.ToLowerInvariant();
                copy[i] = s;
            }
            return copy;
        }

        public static void Summarize(List<DiffLine> lines, out int added, out int removed, out int same)
        {
            added = removed = same = 0;
            foreach (var l in lines)
            {
                if (l.Kind == DiffKind.Added) added++;
                else if (l.Kind == DiffKind.Removed) removed++;
                else same++;
            }
        }
    }

    public class DiffPanel : UserControl
    {
        RadioButton _rbText, _rbFolder;
        TextBox _left, _right;
        Button _btnCompare, _btnExport, _btnCL, _btnCR;
        CheckBox _chkIgnoreCase, _chkIgnoreWs, _chkOnlyDiff, _chkHash;
        RichTextBox _diff;
        ListView _folderList;
        Label _summary;
        List<DiffLine> _lines = new List<DiffLine>();
        List<FolderDiffRow> _rows = new List<FolderDiffRow>();
        string _leftPath, _rightPath;

        class FolderDiffRow
        {
            public string Rel;
            public string Status;
            public long LeftSize;
            public long RightSize;
            public string LeftPath;
            public string RightPath;
        }

        public DiffPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 170, Padding = new Padding(8, 6, 8, 4) };
            _rbText = new RadioButton { Text = "文本对比", Left = 2, Top = 4, Width = 90, Checked = true };
            _rbFolder = new RadioButton { Text = "文件夹对比", Left = 96, Top = 4, Width = 100 };

            _left = new TextBox { Left = 2, Top = 34, Width = 300, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _btnCL = new Button { Text = "浏览", Width = 56, Height = 24, Top = 33, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _right = new TextBox { Left = 2, Top = 64, Width = 300, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _btnCR = new Button { Text = "浏览", Width = 56, Height = 24, Top = 63, Anchor = AnchorStyles.Top | AnchorStyles.Right };

            _btnCompare = new Button { Text = "开始比较", Left = 2, Top = 100, Width = 88, Height = 28 };
            _btnExport = new Button { Text = "导出报告", Left = 96, Top = 100, Width = 88, Height = 28, Enabled = false };
            _chkIgnoreCase = new CheckBox { Text = "忽略大小写", Left = 2, Top = 134, Width = 96 };
            _chkIgnoreWs = new CheckBox { Text = "忽略空白", Left = 102, Top = 134, Width = 88 };
            _chkOnlyDiff = new CheckBox { Text = "仅差异", Left = 194, Top = 134, Width = 76 };
            _chkHash = new CheckBox { Text = "按内容校验", Left = 2, Top = 134, Width = 110, Checked = true, Visible = false };

            top.Controls.AddRange(new Control[] { _rbText, _rbFolder, _left, _btnCL, _right, _btnCR, _btnCompare, _btnExport, _chkIgnoreCase, _chkIgnoreWs, _chkOnlyDiff, _chkHash });
            top.Resize += delegate
            {
                int w = top.Width;
                _btnCL.Left = w - 60;
                _btnCR.Left = w - 60;
                _left.Width = w - 70;
                _right.Width = w - 70;
            };

            _diff = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f), WordWrap = false, HideSelection = false };
            _folderList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None, Visible = false };
            _folderList.Columns.Add("相对路径", 300);
            _folderList.Columns.Add("状态", 90);
            _folderList.Columns.Add("左侧大小", 90, HorizontalAlignment.Right);
            _folderList.Columns.Add("右侧大小", 90, HorizontalAlignment.Right);
            _folderList.DoubleClick += delegate
            {
                if (_folderList.SelectedItems.Count == 0) return;
                var row = (FolderDiffRow)_folderList.SelectedItems[0].Tag;
                string p = !string.IsNullOrEmpty(row.LeftPath) ? row.LeftPath : row.RightPath;
                if (p != null && File.Exists(p)) Shell.Open(p);
            };

            _summary = new Label { Dock = DockStyle.Bottom, Height = 24, Text = "选择两个文件或文件夹开始比较", ForeColor = Theme.P.SubtleText, Padding = new Padding(8, 4, 0, 0) };

            _btnCL.Click += delegate { Browse(true); };
            _btnCR.Click += delegate { Browse(false); };
            _btnCompare.Click += delegate { CompareNow(); };
            _btnExport.Click += delegate { Export(); };
            _rbFolder.CheckedChanged += delegate
            {
                _chkHash.Visible = _rbFolder.Checked;
                _chkOnlyDiff.Visible = !_rbFolder.Checked;
                _chkIgnoreCase.Visible = !_rbFolder.Checked;
                _chkIgnoreWs.Visible = !_rbFolder.Checked;
                _diff.Visible = !_rbFolder.Checked;
                _folderList.Visible = _rbFolder.Checked;
                _summary.Text = "选择两个文件夹开始比较";
            };

            Controls.Add(_diff);
            Controls.Add(_folderList);
            Controls.Add(_summary);
            Controls.Add(top);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            _diff.BackColor = Theme.P.Surface;
            _diff.ForeColor = Theme.P.Text;
            _folderList.BackColor = Theme.P.Surface;
            _folderList.ForeColor = Theme.P.Text;
        }

        void Browse(bool left)
        {
            if (_rbFolder.Checked)
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    if (left) _left.Text = fbd.SelectedPath; else _right.Text = fbd.SelectedPath;
                }
            }
            else
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Filter = "所有文件 (*.*)|*.*";
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    if (left) _left.Text = ofd.FileName; else _right.Text = ofd.FileName;
                }
            }
        }

        // 给对话区回一句结果摘要（“新增 X 行 · 删除 Y 行 · 相同 Z 行”或文件夹差异统计）
        public string SummaryText { get { return _summary == null ? "" : _summary.Text; } }

        public void SetFiles(List<string> paths)
        {
            if (paths == null) return;
            if (paths.Count >= 2)
            {
                _left.Text = paths[0];
                _right.Text = paths[1];
                bool dirs = Directory.Exists(paths[0]) && Directory.Exists(paths[1]);
                _rbFolder.Checked = dirs;
                _rbText.Checked = !dirs;
                CompareNow();
            }
            else if (paths.Count == 1)
            {
                if (!string.IsNullOrEmpty(_left.Text) && !string.Equals(_left.Text, paths[0], StringComparison.OrdinalIgnoreCase))
                    _right.Text = paths[0];
                else
                    _left.Text = paths[0];
            }
        }

        void CompareNow()
        {
            _leftPath = _left.Text.Trim();
            _rightPath = _right.Text.Trim();
            if (_rbText.Checked)
            {
                if (!File.Exists(_leftPath) || !File.Exists(_rightPath)) { Msg.Warn("请选择两个存在的文本文件。"); return; }
                CompareText();
            }
            else
            {
                if (!Directory.Exists(_leftPath) || !Directory.Exists(_rightPath)) { Msg.Warn("请选择两个存在的文件夹。"); return; }
                CompareFolders();
            }
        }

        void CompareText()
        {
            try
            {
                Encoding e1, e2; bool t1, t2; long s1, s2;
                string a = TextFile.ReadText(_leftPath, 8 * 1024 * 1024, out e1, out t1, out s1);
                string b = TextFile.ReadText(_rightPath, 8 * 1024 * 1024, out e2, out t2, out s2);
                _lines = DiffEngine.Compare(a, b, _chkIgnoreCase.Checked, _chkIgnoreWs.Checked);
                RenderText(a, b, t1 || t2);
                _btnExport.Enabled = true;
            }
            catch (Exception ex)
            {
                Msg.Error(Msg.Friendly(ex, "比较"));
            }
        }

        void RenderText(string a, string b, bool truncated)
        {
            int added, removed, same;
            DiffEngine.Summarize(_lines, out added, out removed, out same);
            _summary.Text = "新增 " + added + " 行  ·  删除 " + removed + " 行  ·  相同 " + same + " 行" + (truncated ? "  ·  文件较大，仅比较前 8 MB" : "");
            _diff.SuspendLayout();
            _diff.Clear();
            _diff.BackColor = Theme.P.Surface;
            bool onlyDiff = _chkOnlyDiff.Checked;
            Color addColor = Theme.P.Dark ? Color.FromArgb(120, 220, 150) : Color.FromArgb(0, 128, 60);
            Color delColor = Theme.P.Dark ? Color.FromArgb(255, 150, 150) : Color.FromArgb(190, 30, 40);
            int lastShown = -2;
            for (int i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (onlyDiff && line.Kind == DiffKind.Same) continue;
                if (onlyDiff && lastShown >= 0 && i - lastShown > 3)
                {
                    AppendColored(_diff, "      ...\r\n", Theme.P.SubtleText);
                }
                string no = (line.LeftNo > 0 ? line.LeftNo.ToString().PadLeft(5) : "     ") + " " + (line.RightNo > 0 ? line.RightNo.ToString().PadLeft(5) : "     ");
                string prefix = line.Kind == DiffKind.Added ? " + " : line.Kind == DiffKind.Removed ? " - " : "   ";
                Color color = line.Kind == DiffKind.Added ? addColor : line.Kind == DiffKind.Removed ? delColor : Theme.P.Text;
                AppendColored(_diff, no + prefix + line.Text + "\r\n", color);
                lastShown = i;
            }
            _diff.ResumeLayout();
            _diff.Select(0, 0);
            _diff.ScrollToCaret();
        }

        static void AppendColored(RichTextBox rtb, string text, Color color)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionLength = 0;
            rtb.SelectionColor = color;
            rtb.AppendText(text);
        }

        void CompareFolders()
        {
            _folderList.Items.Clear();
            _rows.Clear();
            _btnExport.Enabled = false;
            _summary.Text = "正在比较文件夹...";
            string left = _leftPath, right = _rightPath;
            bool hash = _chkHash.Checked;
            var thread = new Thread(delegate ()
            {
                var rows = new List<FolderDiffRow>();
                try
                {
                    var leftFiles = Enumerate(left);
                    var rightFiles = Enumerate(right);
                    var all = new HashSet<string>(leftFiles.Keys, StringComparer.OrdinalIgnoreCase);
                    foreach (string k in rightFiles.Keys) all.Add(k);
                    foreach (string rel in all.OrderBy(x => x, NaturalComparer.Instance))
                    {
                        string lp, rp;
                        leftFiles.TryGetValue(rel, out lp);
                        rightFiles.TryGetValue(rel, out rp);
                        var row = new FolderDiffRow { Rel = rel, LeftPath = lp, RightPath = rp };
                        if (lp != null) row.LeftSize = SafeSize(lp);
                        if (rp != null) row.RightSize = SafeSize(rp);
                        if (lp == null) row.Status = "仅右侧";
                        else if (rp == null) row.Status = "仅左侧";
                        else if (row.LeftSize != row.RightSize) row.Status = "大小不同";
                        else if (hash && HashUtil.Compute(lp, "MD5", null, CancellationToken.None) != HashUtil.Compute(rp, "MD5", null, CancellationToken.None)) row.Status = "内容不同";
                        else row.Status = "相同";
                        rows.Add(row);
                    }
                }
                catch (Exception ex) { Log.Error("文件夹比较失败: " + ex.Message); }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _rows = rows;
                        _folderList.BeginUpdate();
                        foreach (var row in rows)
                        {
                            var it = new ListViewItem(row.Rel);
                            it.Tag = row;
                            it.SubItems.Add(row.Status);
                            it.SubItems.Add(row.LeftPath == null ? "" : Fmt.Size(row.LeftSize));
                            it.SubItems.Add(row.RightPath == null ? "" : Fmt.Size(row.RightSize));
                            if (row.Status != "相同") it.ForeColor = Theme.P.Dark ? Color.FromArgb(255, 200, 120) : Color.FromArgb(170, 90, 0);
                            _folderList.Items.Add(it);
                        }
                        _folderList.EndUpdate();
                        int diff = rows.Count(r => r.Status != "相同");
                        _summary.Text = "共 " + rows.Count + " 个文件  ·  差异 " + diff + " 个  ·  相同 " + (rows.Count - diff) + " 个";
                        _btnExport.Enabled = rows.Count > 0;
                    }));
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        static Dictionary<string, string> Enumerate(string root)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(root.TrimEnd('\\').Length).TrimStart('\\');
                    dict[rel] = f;
                }
            }
            catch (Exception ex) { Log.Warn("枚举目录失败: " + ex.Message); }
            return dict;
        }

        static long SafeSize(string path)
        {
            try { return new FileInfo(path).Length; } catch { return -1; }
        }

        void Export()
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = _rbText.Checked ? "差异文件 (*.diff)|*.diff|HTML 报告 (*.html)|*.html|文本文件 (*.txt)|*.txt" : "CSV 文件 (*.csv)|*.csv|HTML 报告 (*.html)|*.html";
                sfd.FileName = "对比报告_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                if (_rbText.Checked)
                {
                    sb.AppendLine("--- " + _leftPath);
                    sb.AppendLine("+++ " + _rightPath);
                    foreach (var l in _lines)
                    {
                        string prefix = l.Kind == DiffKind.Added ? "+" : l.Kind == DiffKind.Removed ? "-" : " ";
                        sb.AppendLine(prefix + (l.LeftNo > 0 ? l.LeftNo : l.RightNo) + "\t" + l.Text);
                    }
                }
                else
                {
                    sb.AppendLine("相对路径,状态,左侧大小,右侧大小");
                    foreach (var r in _rows)
                        sb.AppendLine(Html.Csv(r.Rel) + "," + Html.Csv(r.Status) + "," + r.LeftSize + "," + r.RightSize);
                }
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                Msg.Info("报告已导出：" + sfd.FileName);
            }
        }
    }
}
