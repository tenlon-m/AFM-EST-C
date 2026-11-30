using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class ToolsPanel : UserControl
    {
        ListView _files;
        Theme.LineTabControl _sub;
        Label _status;

        // rename
        TextBox _rFind, _rReplace, _rPrefix, _rSuffix, _rBase;
        NumericUpDown _rStart, _rDigits;
        CheckBox _rNumber;
        ListView _rPreview;
        Button _rRun, _rPreviewBtn;

        // encoding
        ComboBox _eSource, _eTarget;
        CheckBox _eBackup;
        RichTextBox _eInfo;
        Button _eRun;

        // image
        ComboBox _iFormat, _iQuality, _iMaxSize;
        TextBox _iOutDir;
        Button _iRun, _iBrowse;
        Label _iInfo;

        // merge
        TextBox _mOutput;
        NumericUpDown _mSplitMB;
        Button _mMerge, _mSplit;
        Label _mInfo;

        public event Action<string> StatusChanged;

        public ToolsPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 172, Padding = new Padding(6, 4, 6, 4) };
            var lbl = new Label
            {
                Text = "待处理文件",
                Dock = DockStyle.Top,
                Height = 20,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold)
            };

            var btns = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 64,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 2, 0, 0)
            };
            var btnAddSel = SmallButton("加入选中", 106);
            var btnAddFiles = SmallButton("添加文件", 106);
            var btnRemove = SmallButton("移除", 106);
            var btnClear = SmallButton("清空", 106);
            var btnUp = SmallButton("上移", 106);
            var btnDown = SmallButton("下移", 106);
            btns.Controls.AddRange(new Control[] { btnAddSel, btnAddFiles, btnRemove, btnClear, btnUp, btnDown });

            _files = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = true,
                BorderStyle = BorderStyle.FixedSingle,
                HideSelection = false
            };
            _files.Columns.Add("文件名", 180);
            _files.Columns.Add("位置", 200);
            _files.Columns.Add("大小", 80, HorizontalAlignment.Right);

            btnAddSel.Click += delegate
            {
                var form = FindForm() as MainForm;
                if (form != null) AttachSelection(form.ActivePane.GetSelectedPaths(), form.ActivePane.CurrentPath);
            };
            btnAddFiles.Click += delegate
            {
                using (var ofd = new OpenFileDialog { Multiselect = true, Filter = "所有文件 (*.*)|*.*" })
                {
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    AttachSelection(ofd.FileNames.ToList(), Path.GetDirectoryName(ofd.FileNames[0]));
                }
            };
            btnRemove.Click += delegate
            {
                foreach (ListViewItem it in _files.SelectedItems.Cast<ListViewItem>().ToList())
                {
                    _files.Items.Remove(it);
                }
                RefreshPreviews();
            };
            btnClear.Click += delegate { _files.Items.Clear(); RefreshPreviews(); };
            btnUp.Click += delegate { MoveSelected(-1); };
            btnDown.Click += delegate { MoveSelected(1); };
            _files.SelectedIndexChanged += delegate { RefreshPreviews(); };
            _files.Resize += delegate
            {
                int avail = Math.Max(140, _files.ClientSize.Width - 22);
                int size = (int)(avail * 0.22);
                _files.Columns[2].Width = size;
                _files.Columns[0].Width = avail - size - Math.Min(150, (int)(avail * 0.34));
                _files.Columns[1].Width = Math.Max(80, avail - size - _files.Columns[0].Width);
            };

            top.Controls.Add(_files);
            top.Controls.Add(btns);
            top.Controls.Add(lbl);

            _sub = new Theme.LineTabControl { Dock = DockStyle.Fill };
            _sub.ItemSize = new Size(88, 30);
            _sub.TabPages.Add(BuildRenameTab());
            _sub.TabPages.Add(BuildEncodingTab());
            _sub.TabPages.Add(BuildImageTab());
            _sub.TabPages.Add(BuildMergeTab());

            _status = new Label { Dock = DockStyle.Bottom, Height = 24, ForeColor = Theme.P.SubtleText, Padding = new Padding(8, 4, 0, 0), AutoEllipsis = true };

            Controls.Add(_sub);
            Controls.Add(_status);
            Controls.Add(top);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            if (_files != null) { _files.BackColor = Theme.P.Surface; _files.ForeColor = Theme.P.Text; }
            if (_rPreview != null) { _rPreview.BackColor = Theme.P.Surface; _rPreview.ForeColor = Theme.P.Text; }
            if (_eInfo != null) { _eInfo.BackColor = Theme.P.Surface; _eInfo.ForeColor = Theme.P.Text; }
            if (_sub != null)
            {
                _sub.BackColor = Theme.P.Window;
                foreach (TabPage pg in _sub.TabPages) pg.BackColor = Theme.P.Window;
                _sub.Invalidate();
            }
        }

        // ---------------------------------------------------------- 窄栏友好的布局助手
        static Button SmallButton(string text, int width)
        {
            return new Button { Text = text, Width = width, Height = 26, Margin = new Padding(0, 0, 6, 5) };
        }

        static TabPage NewPage(string text)
        {
            return new TabPage(text) { BackColor = Theme.P.Window, Padding = new Padding(2) };
        }

        static FlowLayoutPanel NewFlow(TabPage page)
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(4, 6, 4, 6)
            };
            page.Controls.Add(flow);
            flow.Resize += delegate
            {
                int w = Math.Max(150, flow.ClientSize.Width - flow.Padding.Horizontal - 20);
                foreach (Control c in flow.Controls) c.Width = w;
            };
            return flow;
        }

        static Panel AddRow(FlowLayoutPanel flow, int height)
        {
            var p = new Panel { Height = height, Width = 200, Margin = new Padding(0, 0, 0, 4) };
            flow.Controls.Add(p);
            return p;
        }

        static Label RowLabel(string text, int width = 76)
        {
            return new Label { Text = text, Dock = DockStyle.Left, Width = width, TextAlign = ContentAlignment.MiddleLeft };
        }

        static TextBox AddField(FlowLayoutPanel flow, string label, TextBox box)
        {
            var row = AddRow(flow, 28);
            box.Dock = DockStyle.Fill;
            row.Controls.Add(box);
            row.Controls.Add(RowLabel(label));
            return box;
        }

        static ComboBox AddCombo(FlowLayoutPanel flow, string label, ComboBox box)
        {
            var row = AddRow(flow, 28);
            box.Dock = DockStyle.Fill;
            row.Controls.Add(box);
            row.Controls.Add(RowLabel(label));
            return box;
        }

        static TextBox AddFieldWithButton(FlowLayoutPanel flow, string label, TextBox box, Button btn)
        {
            var row = AddRow(flow, 28);
            btn.Dock = DockStyle.Right;
            btn.Width = 58;
            btn.Height = 24;
            box.Dock = DockStyle.Fill;
            row.Controls.Add(box);
            row.Controls.Add(btn);
            row.Controls.Add(RowLabel(label));
            return box;
        }

        static Panel AddButtons(FlowLayoutPanel flow, params Button[] buttons)
        {
            var row = AddRow(flow, 32);
            int x = 0;
            foreach (var b in buttons)
            {
                b.Left = x;
                b.Top = 2;
                b.Height = 28;
                row.Controls.Add(b);
                x += b.Width + 8;
            }
            return row;
        }

        static Label AddNote(FlowLayoutPanel flow, string text, int height = 22)
        {
            var row = AddRow(flow, height);
            var l = new Label { Text = text, Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText };
            row.Controls.Add(l);
            return l;
        }

        TabPage BuildRenameTab()
        {
            var page = NewPage("批量重命名");
            var flow = NewFlow(page);

            _rFind = AddField(flow, "查找", new TextBox());
            _rReplace = AddField(flow, "替换为", new TextBox());
            _rPrefix = AddField(flow, "前缀", new TextBox());
            _rSuffix = AddField(flow, "后缀", new TextBox());
            _rBase = AddField(flow, "基础名", new TextBox());

            var numRow = AddRow(flow, 30);
            _rNumber = new CheckBox { Text = "追加序号", Dock = DockStyle.Left, Width = 92 };
            var lblStart = new Label { Text = "起始", Dock = DockStyle.Left, Width = 36, TextAlign = ContentAlignment.MiddleLeft };
            _rStart = new NumericUpDown { Dock = DockStyle.Left, Width = 58, Minimum = 0, Maximum = 99999, Value = 1 };
            var lblDig = new Label { Text = "位数", Dock = DockStyle.Left, Width = 36, TextAlign = ContentAlignment.MiddleLeft };
            _rDigits = new NumericUpDown { Dock = DockStyle.Left, Width = 48, Minimum = 1, Maximum = 6, Value = 2 };
            numRow.Controls.Add(_rDigits);
            numRow.Controls.Add(lblDig);
            numRow.Controls.Add(_rStart);
            numRow.Controls.Add(lblStart);
            numRow.Controls.Add(_rNumber);

            AddNote(flow, "基础名留空则保留原名；勾选追加序号则按列表顺序编号。", 34);

            _rPreviewBtn = new Button { Text = "预览", Width = 76 };
            _rRun = new Button { Text = "执行重命名", Width = 104 };
            AddButtons(flow, _rPreviewBtn, _rRun);

            var listRow = AddRow(flow, 210);
            _rPreview = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle };
            _rPreview.Columns.Add("原名", 150);
            _rPreview.Columns.Add("新名", 150);
            listRow.Controls.Add(_rPreview);

            _rPreviewBtn.Click += delegate { RefreshPreviews(); };
            _rRun.Click += delegate { RunRename(); };
            return page;
        }

        TabPage BuildEncodingTab()
        {
            var page = NewPage("编码转换");
            var flow = NewFlow(page);

            _eSource = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _eSource.Items.AddRange(new object[] { "自动检测", "UTF-8", "UTF-8 (BOM)", "GBK / GB18030", "UTF-16 LE", "ANSI" });
            _eSource.SelectedIndex = 0;
            AddCombo(flow, "源编码", _eSource);

            _eTarget = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _eTarget.Items.AddRange(new object[] { "UTF-8 (无 BOM)", "UTF-8 (BOM)", "GBK / GB18030", "UTF-16 LE" });
            _eTarget.SelectedIndex = 0;
            AddCombo(flow, "目标编码", _eTarget);

            var chkRow = AddRow(flow, 28);
            _eBackup = new CheckBox { Text = "保留 .bak 备份", Dock = DockStyle.Left, Width = 160, Checked = true };
            chkRow.Controls.Add(_eBackup);

            AddNote(flow, "只处理文本文件，转换前会先检测编码。", 34);

            _eRun = new Button { Text = "开始转换", Width = 104 };
            AddButtons(flow, _eRun);

            var infoRow = AddRow(flow, 180);
            _eInfo = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9f) };
            infoRow.Controls.Add(_eInfo);

            _eRun.Click += delegate { RunEncoding(); };
            return page;
        }

        TabPage BuildImageTab()
        {
            var page = NewPage("图片转换");
            var flow = NewFlow(page);

            _iFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _iFormat.Items.AddRange(new object[] { "PNG", "JPEG", "BMP", "GIF", "TIFF" });
            _iFormat.SelectedIndex = 0;
            AddCombo(flow, "目标格式", _iFormat);

            _iQuality = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var q in new object[] { "95", "90", "85", "75", "60" }) _iQuality.Items.Add(q);
            _iQuality.SelectedIndex = 1;
            AddCombo(flow, "JPEG 质量", _iQuality);

            _iMaxSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            _iMaxSize.Items.AddRange(new object[] { "原始尺寸", "3840", "2560", "1920", "1280", "800" });
            _iMaxSize.Text = "原始尺寸";
            AddCombo(flow, "最大边长", _iMaxSize);

            _iBrowse = new Button { Text = "浏览" };
            _iOutDir = AddFieldWithButton(flow, "输出目录", new TextBox(), _iBrowse);

            AddNote(flow, "留空则在源文件目录生成 <原名>_converted.<扩展名>", 34);

            _iRun = new Button { Text = "开始转换", Width = 104 };
            AddButtons(flow, _iRun);

            var infoRow = AddRow(flow, 24);
            _iInfo = new Label { Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText, AutoEllipsis = true };
            infoRow.Controls.Add(_iInfo);

            _iBrowse.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK) _iOutDir.Text = fbd.SelectedPath;
                }
            };
            _iRun.Click += delegate { RunImageConvert(); };
            return page;
        }

        TabPage BuildMergeTab()
        {
            var page = NewPage("合并与分割");
            var flow = NewFlow(page);

            AddNote(flow, "合并：按上方列表顺序拼接为一个文件（适合分卷/分段）。\r\n分割：把第一个文件按指定大小切分为 .part001、.part002 ...", 46);

            var btnOut = new Button { Text = "选择..." };
            _mOutput = AddFieldWithButton(flow, "输出文件", new TextBox(), btnOut);

            var splitRow = AddRow(flow, 30);
            var lblSplit = new Label { Text = "每份 MB", Dock = DockStyle.Left, Width = 66, TextAlign = ContentAlignment.MiddleLeft };
            _mSplitMB = new NumericUpDown { Dock = DockStyle.Left, Width = 80, Minimum = 1, Maximum = 102400, Value = 64 };
            splitRow.Controls.Add(_mSplitMB);
            splitRow.Controls.Add(lblSplit);

            _mMerge = new Button { Text = "合并", Width = 84 };
            _mSplit = new Button { Text = "分割", Width = 84 };
            AddButtons(flow, _mMerge, _mSplit);

            var infoRow = AddRow(flow, 44);
            _mInfo = new Label { Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText };
            infoRow.Controls.Add(_mInfo);

            btnOut.Click += delegate
            {
                using (var sfd = new SaveFileDialog { Filter = "所有文件 (*.*)|*.*" })
                {
                    if (sfd.ShowDialog(this) == DialogResult.OK) _mOutput.Text = sfd.FileName;
                }
            };
            _mMerge.Click += delegate { RunMerge(); };
            _mSplit.Click += delegate { RunSplit(); };
            return page;
        }

        readonly List<string> _attached = new List<string>();

        public void AttachSelection(List<string> paths, string currentDir)
        {
            if (paths == null) return;
            foreach (string p in paths)
            {
                if (!File.Exists(p)) continue;
                if (_attached.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) continue;
                _attached.Add(p);
                var it = new ListViewItem(Path.GetFileName(p));
                it.Tag = p;
                it.SubItems.Add(Path.GetDirectoryName(p));
                it.SubItems.Add(Fmt.Size(new FileInfo(p).Length));
                _files.Items.Add(it);
            }
            if (string.IsNullOrEmpty(_iOutDir.Text) && !string.IsNullOrEmpty(currentDir)) _iOutDir.Text = "";
            RefreshPreviews();
            if (StatusChanged != null) StatusChanged("已添加 " + _files.Items.Count + " 个待处理文件");
        }

        void MoveSelected(int delta)
        {
            if (_files.SelectedItems.Count != 1) return;
            int idx = _files.SelectedItems[0].Index;
            int target = idx + delta;
            if (target < 0 || target >= _files.Items.Count) return;
            var item = _files.Items[idx];
            _files.Items.RemoveAt(idx);
            _files.Items.Insert(target, item);
            item.Selected = true;
            RefreshPreviews();
        }

        public void ActivateSubTab(string which)
        {
            switch (which)
            {
                case "rename": _sub.SelectedIndex = 0; break;
                case "encoding": _sub.SelectedIndex = 1; break;
                case "image": _sub.SelectedIndex = 2; break;
                case "merge": _sub.SelectedIndex = 3; break;
                case "hash":
                    var paths = _files.Items.Cast<ListViewItem>().Select(x => (string)x.Tag).ToArray();
                    if (paths.Length == 0) { Msg.Info("请先添加文件。"); return; }
                    Dialogs.HashFiles(this, paths);
                    break;
            }
        }

        List<string> Files()
        {
            return _files.Items.Cast<ListViewItem>().Select(x => (string)x.Tag).ToList();
        }

        void RefreshPreviews()
        {
            if (_rPreview != null)
            {
                _rPreview.BeginUpdate();
                _rPreview.Items.Clear();
                foreach (string f in Files())
                {
                    string newName = ComputeNewName(f, Files().IndexOf(f) + 1);
                    var it = new ListViewItem(Path.GetFileName(f));
                    it.SubItems.Add(newName);
                    _rPreview.Items.Add(it);
                }
                _rPreview.EndUpdate();
            }
            if (_eInfo != null && _eInfo.TextLength == 0) _eInfo.Text = "添加文件后可查看编码检测结果。";
            _sub.Refresh();
        }

        string ComputeNewName(string file, int index)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string ext = Path.GetExtension(file);
            if (!string.IsNullOrEmpty(_rFind.Text) && _rFind.Text.Length > 0)
                name = name.Replace(_rFind.Text, _rReplace.Text);
            string baseName = string.IsNullOrWhiteSpace(_rBase.Text) ? name : _rBase.Text;
            if (!string.IsNullOrEmpty(_rPrefix.Text)) baseName = _rPrefix.Text + baseName;
            if (!string.IsNullOrEmpty(_rSuffix.Text)) baseName = baseName + _rSuffix.Text;
            if (_rNumber.Checked)
            {
                int n = (int)_rStart.Value + index - 1;
                baseName = baseName + n.ToString(new string('0', (int)_rDigits.Value));
            }
            return baseName + ext;
        }

        void RunRename()
        {
            var files = Files();
            if (files.Count == 0) { Msg.Info("请先添加文件。"); return; }
            var plan = new List<Tuple<string, string>>();
            for (int i = 0; i < files.Count; i++)
            {
                string target = Path.Combine(Path.GetDirectoryName(files[i]), ComputeNewName(files[i], i + 1));
                if (!string.Equals(target, files[i], StringComparison.OrdinalIgnoreCase)) plan.Add(Tuple.Create(files[i], target));
            }
            if (plan.Count == 0) { Msg.Info("没有需要重命名的文件。"); return; }
            var dupGroups = plan.GroupBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
            if (dupGroups.Count > 0)
            {
                Msg.Warn("有 " + dupGroups.Count + " 组新文件名重复（例如“" + Path.GetFileName(dupGroups[0].Key) + "”），执行会互相覆盖。\n请调整编号 / 前后缀后重试。");
                return;
            }
            var taken = plan.Where(x => (File.Exists(x.Item2) || Directory.Exists(x.Item2))
                                        && !plan.Any(y => string.Equals(y.Item1, x.Item2, StringComparison.OrdinalIgnoreCase))).ToList();
            if (taken.Count > 0)
            {
                Msg.Warn("目标名字已被别的文件占用 " + taken.Count + " 个（例如“" + Path.GetFileName(taken[0].Item2) + "”）。\n请调整规则，或先把占用者移走。");
                return;
            }
            if (!Msg.YesNo("将重命名 " + plan.Count + " 个文件，继续吗？")) return;
            int done = 0;
            var errors = new StringBuilder();
            // two-phase rename to avoid collisions
            var temps = new List<Tuple<string, string, string>>();
            try
            {
                foreach (var p in plan)
                {
                    string temp = p.Item1 + ".afm_tmp_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                    File.Move(p.Item1, temp);
                    temps.Add(Tuple.Create(temp, p.Item1, p.Item2));
                }
                foreach (var t in temps)
                {
                    File.Move(t.Item1, t.Item3);
                    done++;
                }
            }
            catch (Exception ex)
            {
                errors.AppendLine(ex.Message);
                // best effort rollback
                foreach (var t in temps)
                {
                    try { if (File.Exists(t.Item1)) File.Move(t.Item1, t.Item2); } catch { }
                }
            }
            Msg.Info("完成 " + done + " / " + plan.Count + " 个" + (errors.Length > 0 ? "\n\n错误：" + errors : ""));
            _attached.Clear();
            _files.Items.Clear();
            RefreshPreviews();
        }

        void RunEncoding()
        {
            var files = Files().Where(TextFile.IsText).ToList();
            if (files.Count == 0) { Msg.Info("请先添加文本文件。"); return; }
            Encoding target = TargetEncoding();
            bool backup = _eBackup.Checked;
            var info = new StringBuilder();
            var form = new TaskProgressForm("正在转换编码");
            form.Work = delegate (TaskProgressForm p)
            {
                int i = 0;
                foreach (string f in files)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    i++;
                    p.Report(Path.GetFileName(f), i * 100 / files.Count);
                    try
                    {
                        Encoding srcEnc; bool truncated; long size;
                        string text = TextFile.ReadText(f, 16 * 1024 * 1024, out srcEnc, out truncated, out size);
                        if (backup && !File.Exists(f + ".bak")) File.Copy(f, f + ".bak", true);
                        File.WriteAllText(f, text, target);
                        lock (info) info.AppendLine(Path.GetFileName(f) + "  [" + srcEnc.WebName + " → " + target.WebName + "]");
                    }
                    catch (Exception ex)
                    {
                        lock (info) info.AppendLine("失败 " + Path.GetFileName(f) + "：" + ex.Message);
                    }
                }
            };
            form.ShowDialog(this);
            _eInfo.Text = info.ToString();
        }

        Encoding TargetEncoding()
        {
            switch (_eTarget.SelectedIndex)
            {
                case 1: return new UTF8Encoding(true);
                case 2: try { return Encoding.GetEncoding(936); } catch { return Encoding.Default; }
                case 3: return Encoding.Unicode;
                default: return new UTF8Encoding(false);
            }
        }

        void RunImageConvert()
        {
            var files = Files().Where(f =>
            {
                string e = Path.GetExtension(f).ToLowerInvariant();
                return e == ".jpg" || e == ".jpeg" || e == ".png" || e == ".bmp" || e == ".gif" || e == ".tif" || e == ".tiff" || e == ".webp" || e == ".ico";
            }).ToList();
            if (files.Count == 0) { Msg.Info("请先添加图片文件。"); return; }
            string format = Convert.ToString(_iFormat.SelectedItem);
            int quality = int.Parse(Convert.ToString(_iQuality.SelectedItem));
            int maxSize = 0;
            int.TryParse(_iMaxSize.Text, out maxSize);
            string outDir = _iOutDir.Text.Trim();
            var errors = new StringBuilder();
            int done = 0;
            bool overwriteImg = true;
            {
                int conflicts = 0;
                foreach (string f in files)
                {
                    string ext0 = format == "JPEG" ? ".jpg" : "." + format.ToLowerInvariant();
                    string dir0 = string.IsNullOrEmpty(outDir) ? Path.GetDirectoryName(f) : outDir;
                    if (File.Exists(Path.Combine(dir0, Path.GetFileNameWithoutExtension(f) + "_converted" + ext0))) conflicts++;
                }
                if (conflicts > 0)
                {
                    var r = Msg.AskOverwrite("目标位置已有 " + conflicts + " 个同名转换结果。\n\n是：覆盖\n否：跳过这些文件\n取消：不做任何操作");
                    if (r == DialogResult.Cancel) return;
                    overwriteImg = r == DialogResult.Yes;
                }
            }

            var form = new TaskProgressForm("正在转换图片");
            form.Work = delegate (TaskProgressForm p)
            {
                int i = 0;
                foreach (string f in files)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    i++;
                    p.Report(Path.GetFileName(f), i * 100 / files.Count);
                    try
                    {
                        using (var img = Image.FromFile(f))
                        {
                            Image work = img;
                            Bitmap resized = null;
                            if (maxSize > 0 && (img.Width > maxSize || img.Height > maxSize))
                            {
                                double scale = Math.Min((double)maxSize / img.Width, (double)maxSize / img.Height);
                                int w = Math.Max(1, (int)(img.Width * scale));
                                int h = Math.Max(1, (int)(img.Height * scale));
                                resized = new Bitmap(w, h);
                                using (var g = Graphics.FromImage(resized))
                                {
                                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                    g.DrawImage(img, 0, 0, w, h);
                                }
                                work = resized;
                            }
                            string ext = format == "JPEG" ? ".jpg" : "." + format.ToLowerInvariant();
                            string dir = string.IsNullOrEmpty(outDir) ? Path.GetDirectoryName(f) : outDir;
                            Directory.CreateDirectory(dir);
                            string target = Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + "_converted" + ext);
                            if (!overwriteImg && File.Exists(target)) { if (resized != null) resized.Dispose(); continue; }
                            SaveImage(work, target, format, quality);
                            if (resized != null) resized.Dispose();
                        }
                        done++;
                    }
                    catch (Exception ex) { lock (errors) errors.AppendLine(Path.GetFileName(f) + "：" + ex.Message); }
                }
            };
            form.ShowDialog(this);
            _iInfo.Text = "完成 " + done + " / " + files.Count + (errors.Length > 0 ? "  错误：" + errors.ToString().Replace("\r\n", " ") : "");
        }

        static void SaveImage(Image img, string path, string format, int quality)
        {
            switch (format)
            {
                case "JPEG":
                    var enc = ImageCodecInfo.GetImageEncoders().FirstOrDefault(x => x.FormatID == ImageFormat.Jpeg.Guid);
                    if (enc != null)
                    {
                        using (var ps = new EncoderParameters(1))
                        {
                            ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                            img.Save(path, enc, ps);
                            return;
                        }
                    }
                    img.Save(path, ImageFormat.Jpeg);
                    return;
                case "BMP": img.Save(path, ImageFormat.Bmp); return;
                case "GIF": img.Save(path, ImageFormat.Gif); return;
                case "TIFF": img.Save(path, ImageFormat.Tiff); return;
                default: img.Save(path, ImageFormat.Png); return;
            }
        }

        void RunMerge()
        {
            var files = Files();
            if (files.Count == 0) { Msg.Info("请先添加要合并的文件。"); return; }
            if (files.Count == 1 && !Msg.YesNo("列表只有一个文件，仍要生成合并副本吗？")) return;
            string output = _mOutput.Text.Trim();
            bool askedByDialog = false;
            if (string.IsNullOrEmpty(output))
            {
                using (var sfd = new SaveFileDialog { Filter = "所有文件 (*.*)|*.*", FileName = "merged" + Path.GetExtension(files[0]) })
                {
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;
                    output = sfd.FileName;
                    askedByDialog = true;
                }
            }
            try
            {
                string outFull = Path.GetFullPath(output);
                if (files.Any(f => string.Equals(Path.GetFullPath(f), outFull, StringComparison.OrdinalIgnoreCase)))
                {
                    Msg.Warn("输出文件不能是参与合并的源文件之一，请另选一个路径。");
                    return;
                }
                if (!askedByDialog && File.Exists(output) && !Msg.YesNo("输出文件已存在：\n" + output + "\n要覆盖它吗？")) return;
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "检查输出路径")); return; }
            var form = new TaskProgressForm("正在合并文件");
            form.Work = delegate (TaskProgressForm p)
            {
                long total = files.Sum(f => new FileInfo(f).Length);
                long done = 0;
                using (var outStream = new FileStream(output, FileMode.Create, FileAccess.Write))
                {
                    foreach (string f in files)
                    {
                        if (p.Cts.IsCancellationRequested) break;
                        using (var input = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            byte[] buf = new byte[1 << 20];
                            int n;
                            while ((n = input.Read(buf, 0, buf.Length)) > 0)
                            {
                                outStream.Write(buf, 0, n);
                                done += n;
                                p.Report("合并 " + Path.GetFileName(f), total > 0 ? (int)(done * 100 / total) : 0);
                            }
                        }
                    }
                }
            };
            form.ShowDialog(this);
            _mInfo.Text = "已输出：" + output + "  (" + Fmt.Size(new FileInfo(output).Length) + ")";
        }

        void RunSplit()
        {
            var files = Files();
            if (files.Count == 0) { Msg.Info("请先添加要分割的文件。"); return; }
            string source = files[0];
            long chunk = (long)_mSplitMB.Value * 1024 * 1024;
            string dir = Path.GetDirectoryName(source);
            string baseName = Path.GetFileName(source);
            int existedParts = 0;
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (Path.GetFileName(f).StartsWith(baseName + ".part", StringComparison.OrdinalIgnoreCase)) existedParts++;
            }
            catch { }
            if (!Msg.YesNo("将把 “" + baseName + "” 每 " + _mSplitMB.Value + " MB 分割为一个分片，输出到源目录。"
                + (existedParts > 0 ? "\n\n注意：目录里已有 " + existedParts + " 个同名分片，会被覆盖。" : "") + "\n继续？")) return;
            var form = new TaskProgressForm("正在分割文件");
            form.Work = delegate (TaskProgressForm p)
            {
                long total = new FileInfo(source).Length;
                long done = 0;
                int part = 1;
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    while (done < total)
                    {
                        if (p.Cts.IsCancellationRequested) break;
                        string target = Path.Combine(dir, baseName + ".part" + part.ToString("000"));
                        using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
                        {
                            byte[] buf = new byte[1 << 20];
                            long written = 0;
                            while (written < chunk && done < total)
                            {
                                int want = (int)Math.Min(buf.Length, Math.Min(chunk - written, total - done));
                                int n = input.Read(buf, 0, want);
                                if (n <= 0) break;
                                output.Write(buf, 0, n);
                                written += n;
                                done += n;
                                p.Report("写入 " + Path.GetFileName(target), total > 0 ? (int)(done * 100 / total) : 0);
                            }
                        }
                        part++;
                    }
                }
            };
            form.ShowDialog(this);
            int parts = (int)((new FileInfo(source).Length + chunk - 1) / chunk);
            _mInfo.Text = "已完成分割，共 " + parts + " 个分片，位于：" + dir;
        }
    }
}

