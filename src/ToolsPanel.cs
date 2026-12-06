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

        // media convert
        ComboBox _vTarget, _vQuality, _vRes;
        TextBox _vOutDir;
        Button _vRun, _vBrowse;
        Label _vInfo, _vFfmpeg;
        CheckBox _vAutoOpen;

        public event Action<string> StatusChanged;

        public ToolsPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 204, Padding = new Padding(6, 4, 6, 4) };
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
                Height = 96,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 2, 0, 0)
            };
            var btnAddSel = SmallButton("加入选中", 96);
            var btnAddFiles = SmallButton("添加文件", 96);
            var btnAddFolder = SmallButton("添加文件夹", 96);
            var btnRemove = SmallButton("移除", 96);
            var btnClear = SmallButton("清空", 96);
            var btnUp = SmallButton("上移", 96);
            var btnDown = SmallButton("下移", 96);
            btns.Controls.AddRange(new Control[] { btnAddSel, btnAddFiles, btnAddFolder, btnRemove, btnClear, btnUp, btnDown });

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
                    AttachSelection(ofd.FileNames.ToList(), Path.GetDirectoryName(ofd.FileNames[0]), true);
                }
            };
            btnAddFolder.Click += delegate
            {
                // 整个文件夹（含所有子目录）里的音视频一次加进来
                using (var fbd = new FolderBrowserDialog { Description = "选择文件夹（会一并扫描子目录里的音视频）" })
                {
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    var found = new List<string>();
                    try
                    {
                        foreach (string f in Directory.GetFiles(fbd.SelectedPath, "*", SearchOption.AllDirectories))
                            if (IsMediaFile(f)) found.Add(f);
                    }
                    catch (Exception ex) { Log.Warn("扫描文件夹失败: " + ex.Message); }
                    if (found.Count == 0) { Msg.Info("这个文件夹（含子目录）里没有可转换的音视频文件。"); return; }
                    found.Sort(NaturalComparer.Instance);
                    AttachSelection(found, fbd.SelectedPath, true);
                }
            };
            btnRemove.Click += delegate
            {
                foreach (ListViewItem it in _files.SelectedItems.Cast<ListViewItem>().ToList())
                {
                    // Tag 里的路径也要从去重表里去掉，否则移除后再加同一个文件会没反应
                    _attached.Remove(Convert.ToString(it.Tag));
                    _files.Items.Remove(it);
                }
                RefreshPreviews();
            };
            btnClear.Click += delegate
            {
                _files.Items.Clear();
                _attached.Clear();
                RefreshPreviews();
            };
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
            _sub.TabPages.Add(BuildMediaTab());
            _sub.TabPages.Add(BuildMergeTab());
            _sub.Resize += delegate { FitSubTabs(); };
            FitSubTabs();

            _status = new Label { Dock = DockStyle.Bottom, Height = 24, ForeColor = Theme.P.SubtleText, Padding = new Padding(8, 4, 0, 0), AutoEllipsis = true };

            Controls.Add(_sub);
            Controls.Add(_status);
            Controls.Add(top);
        }

        // 五个子标签要能在一个窄栏里排下，宽度按可用空间均分
        void FitSubTabs()
        {
            if (_sub == null || _sub.TabCount == 0) return;
            int avail = _sub.ClientSize.Width - 6;
            int w = avail / _sub.TabCount;
            w = Math.Max(62, Math.Min(96, w));
            if (_sub.ItemSize.Width != w)
            {
                _sub.ItemSize = new Size(w, 30);
                _sub.Invalidate();
            }
        }

        // ---------------------------------------------------------- 自检入口（诊断用）
        /// <summary>把文件加入列表、选中“音视频转换”页并真的跑一次转换，供 --convui 诊断</summary>
        public string SelfTestConvert(List<string> paths, string target)
        {
            AttachSelection(paths, Path.GetDirectoryName(paths[0]));
            foreach (TabPage pg in _sub.TabPages) if (pg.Text == "音视频转换") { _sub.SelectedTab = pg; break; }
            if (!string.IsNullOrEmpty(target))
            {
                int idx = _vTarget.Items.IndexOf(target);
                if (idx >= 0) _vTarget.SelectedIndex = idx;
            }
            _vOutDir.Text = "";
            _vAutoOpen.Checked = false;
            RunMediaConvert();
            return _vInfo.Text;
        }

        public string FfmpegStatus { get { return _vFfmpeg == null ? "" : _vFfmpeg.Text; } }
        public bool MediaTabPresent
        {
            get
            {
                foreach (TabPage pg in _sub.TabPages) if (pg.Text == "音视频转换") return true;
                return false;
            }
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

        TabPage BuildMediaTab()
        {
            var page = NewPage("音视频转换");
            var flow = NewFlow(page);

            AddNote(flow, "用本机 ffmpeg 转码：视频可转 MP4/MKV/MOV/AVI/WEBM/FLV/GIF，音频可转 MP3/M4A/AAC/WAV/FLAC/OGG。", 40);

            _vTarget = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string t in Media.VideoTargets) _vTarget.Items.Add(t);
            foreach (string t in Media.AudioTargets) _vTarget.Items.Add(t);
            _vTarget.SelectedIndex = 0;
            AddCombo(flow, "目标格式", _vTarget);

            _vQuality = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string q in Media.QualityPresets) _vQuality.Items.Add(q);
            _vQuality.SelectedIndex = 2;
            AddCombo(flow, "画质", _vQuality);

            _vRes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string r in Media.Resolutions) _vRes.Items.Add(r);
            _vRes.SelectedIndex = 0;
            AddCombo(flow, "分辨率", _vRes);

            _vBrowse = new Button { Text = "浏览" };
            _vOutDir = AddFieldWithButton(flow, "输出目录", new TextBox(), _vBrowse);

            AddNote(flow, "输出目录留空则存到源文件旁边，文件名 <原名>.<新扩展名>；同名会先询问。", 34);

            var chkRow = AddRow(flow, 26);
            _vAutoOpen = new CheckBox { Text = "完成后在预览里打开第一个", Dock = DockStyle.Left, Width = 210, Checked = true };
            chkRow.Controls.Add(_vAutoOpen);

            _vRun = new Button { Text = "开始转换", Width = 104 };
            AddButtons(flow, _vRun);

            var infoRow = AddRow(flow, 24);
            _vInfo = new Label { Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText, AutoEllipsis = true };
            infoRow.Controls.Add(_vInfo);

            var ffRow = AddRow(flow, 40);
            _vFfmpeg = new Label { Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText };
            ffRow.Controls.Add(_vFfmpeg);

            _vBrowse.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK) _vOutDir.Text = fbd.SelectedPath;
                }
            };
            _vTarget.SelectedIndexChanged += delegate
            {
                UpdateMediaHint();
            };
            _vRun.Click += delegate { RunMediaConvert(); };
            page.Enter += delegate { RefreshFfmpegInfo(); };
            RefreshFfmpegInfo();
            UpdateMediaHint();
            return page;
        }

        void UpdateMediaHint()
        {
            if (_vInfo == null || _vTarget == null) return;
            string target = Convert.ToString(_vTarget.SelectedItem);
            bool audio = Media.IsAudioTarget(target);
            if (_vRes != null) _vRes.Enabled = !audio;
            string ext = Media.ExtOf(target);
            _vInfo.Text = (audio ? "将只保留声音（画面去掉）：" : "将生成：") + " <原名>" + ext
                + (audio && Convert.ToString(_vQuality.SelectedItem).StartsWith("原样复制") ? "（音频会自动重编码，不走原样复制）" : "");
        }

        void RefreshFfmpegInfo()
        {
            if (_vFfmpeg == null) return;
            if (!Media.Available)
            {
                _vFfmpeg.Text = "没找到 ffmpeg.exe。请下载 ffmpeg 解压到 C:\\ffmpeg（能出现 C:\\ffmpeg\\bin\\ffmpeg.exe），或放进本程序目录。";
                _vFfmpeg.ForeColor = Color.FromArgb(200, 60, 60);
                return;
            }
            _vFfmpeg.ForeColor = Theme.P.SubtleText;
            _vFfmpeg.Text = "已就绪：" + Media.FfmpegPath + "\r\n正在读取版本…";
            // 版本号单独在后台读，别卡住界面
            var t = new System.Threading.Thread(delegate ()
            {
                string v = Media.Version();
                try
                {
                    if (IsDisposed || _vFfmpeg == null) return;
                    BeginInvoke(new Action(delegate
                    {
                        if (_vFfmpeg == null || IsDisposed) return;
                        _vFfmpeg.Text = "已就绪：" + Media.FfmpegPath + "\r\n" + (v ?? "");
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        static readonly string[] MediaExts = new string[]
        {
            ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".flv", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts",
            ".3gp", ".3g2", ".asf", ".ogv", ".rm", ".rmvb", ".vob", ".f4v", ".divx", ".gif",
            ".mp3", ".wav", ".wma", ".aac", ".m4a", ".flac", ".ogg", ".opus", ".aiff", ".aif", ".ac3", ".amr", ".ape"
        };

        static bool IsMediaFile(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(MediaExts, e) >= 0;
        }

        void RunMediaConvert()
        {
            var files = Files().Where(IsMediaFile).ToList();
            if (files.Count == 0) { Msg.Info("请先把要转换的音视频文件加入上方列表（加入选中 / 添加文件）。"); return; }
            if (!Media.Available)
            {
                Msg.Warn("没找到 ffmpeg.exe，无法转换。\n\n请把 ffmpeg 解压到 C:\\ffmpeg（保证 C:\\ffmpeg\\bin\\ffmpeg.exe 存在），或把 ffmpeg.exe 放到本程序所在目录后重试。");
                RefreshFfmpegInfo();
                return;
            }

            string target = Convert.ToString(_vTarget.SelectedItem);
            string quality = Convert.ToString(_vQuality.SelectedItem);
            string resolution = Convert.ToString(_vRes.SelectedItem);
            string ext = Media.ExtOf(target);
            string outDir = _vOutDir.Text.Trim();

            // 先算好每个输出的落地路径，处理重名
            var jobs = new List<KeyValuePair<string, string>>();
            foreach (string f in files)
            {
                string dir = string.IsNullOrEmpty(outDir) ? Path.GetDirectoryName(f) : outDir;
                string name = Path.GetFileNameWithoutExtension(f) + ext;
                jobs.Add(new KeyValuePair<string, string>(f, Path.Combine(dir, name)));
            }
            int same = jobs.Count(j => string.Equals(Path.GetFullPath(j.Key), Path.GetFullPath(j.Value), StringComparison.OrdinalIgnoreCase));
            if (same > 0)
            {
                Msg.Warn("有 " + same + " 个文件的输出路径和源文件相同（换的格式和原来一样）。请换一个目标格式或指定输出目录。");
                return;
            }
            int conflicts = jobs.Count(j => File.Exists(j.Value));
            bool overwrite = true;
            if (conflicts > 0)
            {
                var r = Msg.AskOverwrite("目标位置已有 " + conflicts + " 个同名结果文件。\n\n是：覆盖\n否：跳过这些文件\n取消：不做任何操作");
                if (r == DialogResult.Cancel) return;
                overwrite = r == DialogResult.Yes;
            }

            var errors = new StringBuilder();
            int done = 0, skipped = 0, rescued = 0;
            string firstOut = null;
            var form = new TaskProgressForm("正在转换音视频（" + (Media.IsAudioTarget(target) ? "仅音频" : target) + "）");
            form.Work = delegate (TaskProgressForm p)
            {
                int idx = 0;
                int total = jobs.Count;
                foreach (var job in jobs)
                {
                    if (p.Cts.IsCancellationRequested) break;
                    idx++;
                    string input = job.Key, output = job.Value;
                    if (!overwrite && File.Exists(output)) { skipped++; continue; }
                    try { Directory.CreateDirectory(Path.GetDirectoryName(output)); } catch { }
                    double dur = Media.ProbeDuration(input);
                    p.Report(idx + "/" + total + "  " + Path.GetFileName(input) + " → " + Path.GetFileName(output), (idx - 1) * 100 / total);
                    int basePct = (idx - 1) * 100 / total;
                    int span = 100 / total;
                    string err;
                    bool ok = Media.Convert(input, output, target, quality, resolution, dur,
                        delegate (int pct) { if (pct >= 0) p.Report(idx + "/" + total + "  " + Path.GetFileName(input) + "   " + pct + "%", basePct + pct * span / 100); },
                        p.Cts.Token, out err);
                    if (ok) { done++; if (Media.LastTolerant) rescued++; if (firstOut == null) firstOut = output; }
                    else if (err != "已取消") lock (errors) errors.AppendLine("· " + Path.GetFileName(input) + "\r\n  " + err);
                    p.Report(idx + "/" + total + "  完成 " + done + " 个", idx * 100 / total);
                    if (p.Cts.IsCancellationRequested) break;
                }
            };
            form.Run(this);

            var sb = new StringBuilder();
            sb.Append("完成 ").Append(done).Append(" / ").Append(jobs.Count);
            if (skipped > 0) sb.Append("，跳过 ").Append(skipped);
            if (rescued > 0) sb.Append("（其中 ").Append(rescued).Append(" 个走容错模式）");
            if (errors.Length > 0) sb.Append("，失败 ").Append(errors.ToString().Split('\n').Count(x => x.Trim().StartsWith("·")));
            _vInfo.Text = sb.ToString();
            if (StatusChanged != null) StatusChanged("音视频转换：" + sb.ToString());

            if (errors.Length > 0)
            {
                int bad = errors.ToString().Split('\n').Count(x => x.Trim().StartsWith("·"));
                Msg.Warn("有 " + bad + " 个文件没转成功：\n\n" + errors.ToString().Trim()
                    + "\n\n（原因已按 ffmpeg 的原始报错翻译；完整输出见 AFM-EST-data\\afm-est.log）"
                    + (rescued > 0 ? "\n另有 " + rescued + " 个文件源数据有小问题，已用容错模式转成功。" : ""));
                return;
            }
            if (done > 0 && _vAutoOpen.Checked && firstOut != null)
            {
                var main = FindForm() as MainForm;
                if (main != null && File.Exists(firstOut))
                {
                    try { main.ActivePane.SelectPath(firstOut); } catch { }
                    try { main.ShowTab("preview"); } catch { }
                }
            }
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

        void ForgetAttached(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            for (int i = _attached.Count - 1; i >= 0; i--)
                if (string.Equals(_attached[i], path, StringComparison.OrdinalIgnoreCase)) _attached.RemoveAt(i);
        }

        public void AttachSelection(List<string> paths, string currentDir)
        {
            AttachSelection(paths, currentDir, false);
        }

        // explain=true 时，若一个都没加进去（全在列表里）就弹框说清楚；拖放时静默，只更新状态行
        public void AttachSelection(List<string> paths, string currentDir, bool explain)
        {
            if (paths == null) return;
            int added = 0, dup = 0, missing = 0;
            foreach (string p in paths)
            {
                if (!File.Exists(p)) { missing++; continue; }
                if (_attached.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) { dup++; continue; }
                _attached.Add(p);
                var it = new ListViewItem(Path.GetFileName(p));
                it.Tag = p;
                it.SubItems.Add(Path.GetDirectoryName(p));
                it.SubItems.Add(Fmt.Size(new FileInfo(p).Length));
                _files.Items.Add(it);
                added++;
            }
            if (string.IsNullOrEmpty(_iOutDir.Text) && !string.IsNullOrEmpty(currentDir)) _iOutDir.Text = "";
            RefreshPreviews();
            string msg = "已添加 " + added + " 个待处理文件";
            if (dup > 0) msg += "（" + dup + " 个已在列表里，跳过）";
            if (missing > 0) msg += "（" + missing + " 个路径无效，跳过）";
            if (StatusChanged != null) StatusChanged(msg.Replace("已添加 0 个待处理文件", "没有新增文件：都在列表里了"));
            if (added == 0 && dup > 0 && missing == 0 && explain)
                Msg.Info("选中的文件已经在列表里了（列表共 " + _files.Items.Count + " 个）。\n\n想重新加一遍，先在列表里选中并点「移除」或「清空」。");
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
                // 标签顺序：0 批量重命名 · 1 编码转换 · 2 图片转换 · 3 音视频转换 · 4 合并与分割
                case "rename": _sub.SelectedIndex = 0; break;
                case "encoding": _sub.SelectedIndex = 1; break;
                case "image": _sub.SelectedIndex = 2; break;
                case "media": _sub.SelectedIndex = 3; break;
                case "merge": _sub.SelectedIndex = 4; break;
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
            form.Run(this);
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
            form.Run(this);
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
            form.Run(this);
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
            form.Run(this);
            int parts = (int)((new FileInfo(source).Length + chunk - 1) / chunk);
            _mInfo.Text = "已完成分割，共 " + parts + " 个分片，位于：" + dir;
        }
    // ---------------------------------------------------------- 自检：五个子标签逐个端到端跑一遍
        public string SelfTestAll(string root)
        {
            var sb = new StringBuilder();
            sb.AppendLine("工具面板功能自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("测试目录: " + root);
            sb.AppendLine("标签: " + string.Join(" / ", _sub.TabPages.Cast<TabPage>().Select(pg => pg.Text).ToArray()));
            sb.AppendLine();
            bool oldSilent = Msg.Silent, oldYes = Msg.AutoYes, oldRun = TaskProgressForm.AutoRun;
            Msg.Silent = true; Msg.AutoYes = true; TaskProgressForm.AutoRun = true;
            try
            {
                if (Directory.Exists(root)) { try { Directory.Delete(root, true); } catch { } }
                Directory.CreateDirectory(root);
                sb.Append(TestRename(root));
                sb.Append(TestEncoding(root));
                sb.Append(TestImage(root));
                sb.Append(TestMedia(root));
                sb.Append(TestMergeSplit(root));
                sb.AppendLine();
                sb.AppendLine("静默日志（被自动答“是”的确认框）:");
                foreach (string line in Msg.SilentLog) if (line.StartsWith("[询问]") || line.StartsWith("[覆盖询问]")) sb.AppendLine("  " + line);
            }
            catch (Exception ex) { sb.AppendLine("[失败] 自检异常：" + ex.Message); }
            finally { Msg.Silent = oldSilent; Msg.AutoYes = oldYes; TaskProgressForm.AutoRun = oldRun; }
            DetachAll();
            return sb.ToString();
        }

        void DetachAll()
        {
            _attached.Clear();
            _files.Items.Clear();
            RefreshPreviews();
        }

        static string Verdict(bool ok) { return ok ? "[通过] " : "[失败] "; }

        string TestRename(string root)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(root, "rename");
            Directory.CreateDirectory(dir);
            for (int i = 1; i <= 3; i++) File.WriteAllText(Path.Combine(dir, "a" + i + ".txt"), "x" + i);
            DetachAll();
            AttachSelection(Directory.GetFiles(dir).OrderBy(x => x).ToList(), dir);
            _rFind.Text = ""; _rReplace.Text = ""; _rPrefix.Text = ""; _rSuffix.Text = "";
            _rBase.Text = "p"; _rNumber.Checked = true; _rStart.Value = 1; _rDigits.Value = 3;
            RefreshPreviews();
            string preview = string.Join(" ", _rPreview.Items.Cast<ListViewItem>().Select(it => it.SubItems[0].Text + "→" + it.SubItems[1].Text).ToArray());
            RunRename();
            var got = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x).ToArray();
            bool ok = got.Length == 3 && got[0] == "p001.txt" && got[1] == "p002.txt" && got[2] == "p003.txt";
            sb.AppendLine(Verdict(ok) + "批量重命名（基础名+3位序号）");
            sb.AppendLine("       预览: " + preview);
            sb.AppendLine("       结果: " + string.Join(" ", got));
            return sb.ToString();
        }

        string TestEncoding(string root)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(root, "encoding");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "gbk.txt");
            File.WriteAllBytes(f, Encoding.GetEncoding(936).GetBytes("中文内容 GBK 编码"));
            DetachAll();
            AttachSelection(new List<string> { f }, dir);
            _eTarget.SelectedIndex = 0;      // UTF-8 无 BOM
            _eBackup.Checked = true;
            RunEncoding();
            byte[] bytes = File.ReadAllBytes(f);
            bool bomless = !(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            string back = Encoding.UTF8.GetString(bytes);
            bool ok = bomless && back == "中文内容 GBK 编码" && File.Exists(f + ".bak");
            sb.AppendLine(Verdict(ok) + "编码转换（GBK → UTF-8 无 BOM，留 .bak）");
            sb.AppendLine("       结果: " + back + " · 备份 " + (File.Exists(f + ".bak") ? "有" : "无") + " · BOM " + (bomless ? "无" : "有"));
            return sb.ToString();
        }

        string TestImage(string root)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(root, "image");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "big.png");
            using (var bmp = new Bitmap(1200, 800))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(30, 120, 200));
                g.FillEllipse(Brushes.Orange, 200, 150, 500, 400);
                bmp.Save(f, ImageFormat.Png);
            }
            DetachAll();
            AttachSelection(new List<string> { f }, dir);
            _iFormat.SelectedItem = "JPEG";
            _iQuality.SelectedItem = "85";
            _iMaxSize.Text = "800";
            _iOutDir.Text = "";
            RunImageConvert();
            string outFile = Path.Combine(dir, "big_converted.jpg");
            bool ok = false; string size = "（没生成）";
            if (File.Exists(outFile))
            {
                using (var im = Image.FromFile(outFile))
                {
                    size = im.Width + "×" + im.Height + " " + Fmt.Size(new FileInfo(outFile).Length);
                    ok = im.Width == 800 || im.Height == 800;   // 长边缩到 800
                }
            }
            sb.AppendLine(Verdict(ok) + "图片转换（PNG 1200×800 → JPEG 长边 800）");
            sb.AppendLine("       结果: " + size);
            return sb.ToString();
        }

        string TestMedia(string root)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(root, "media");
            Directory.CreateDirectory(dir);
            string src = null;
            foreach (string cand in new[] { @"D:\MyApp\测试文件\Free-WAV-Sample.wav", @"D:\MyApp\测试文件\成龙-感受.mp3" })
                if (File.Exists(cand)) { src = cand; break; }
            if (src == null) { sb.AppendLine("[跳过] 音视频转换（找不到测试音频）"); return sb.ToString(); }
            string copy = Path.Combine(dir, Path.GetFileName(src));
            File.Copy(src, copy, true);
            DetachAll();
            AttachSelection(new List<string> { copy }, dir);
            _vTarget.SelectedItem = "MP3";
            if (_vTarget.SelectedItem == null) _vTarget.SelectedIndex = 0;
            string target = Convert.ToString(_vTarget.SelectedItem);
            string ext = Media.ExtOf(target);
            string outFile = Path.Combine(dir, Path.GetFileNameWithoutExtension(copy) + ext);
            try { if (File.Exists(outFile) && !string.Equals(outFile, copy, StringComparison.OrdinalIgnoreCase)) File.Delete(outFile); } catch { }
            _vOutDir.Text = dir;
            _vAutoOpen.Checked = false;
            RunMediaConvert();
            long len = File.Exists(outFile) ? new FileInfo(outFile).Length : 0;
            bool ok = src.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
                ? (len > 1024)
                : (File.Exists(Path.Combine(dir, Path.GetFileNameWithoutExtension(copy) + ".mp3")) && new FileInfo(Path.Combine(dir, Path.GetFileNameWithoutExtension(copy) + ".mp3")).Length > 1024);
            sb.AppendLine(Verdict(ok) + "音视频转换（" + Path.GetExtension(src).TrimStart('.').ToUpperInvariant() + " → " + ext.TrimStart('.').ToUpperInvariant() + "）");
            sb.AppendLine("       目标: " + target + " · 输出: " + Path.GetFileName(outFile) + " " + (len > 0 ? Fmt.Size(len) : "（没生成）"));
            return sb.ToString();
        }

        string TestMergeSplit(string root)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(root, "merge");
            Directory.CreateDirectory(dir);
            var rnd = new Random(7);
            byte[] big = new byte[1536 * 1024]; rnd.NextBytes(big);
            byte[] small = new byte[1024 * 1024]; rnd.NextBytes(small);
            string f1 = Path.Combine(dir, "part-a.bin");
            string f2 = Path.Combine(dir, "part-b.bin");
            File.WriteAllBytes(f1, big);
            File.WriteAllBytes(f2, small);

            DetachAll();
            AttachSelection(new List<string> { f1, f2 }, dir);
            string merged = Path.Combine(dir, "merged.bin");
            try { if (File.Exists(merged)) File.Delete(merged); } catch { }
            _mOutput.Text = merged;
            RunMerge();
            long mergedLen = File.Exists(merged) ? new FileInfo(merged).Length : 0;
            bool okMerge = mergedLen == big.Length + small.Length;
            sb.AppendLine(Verdict(okMerge) + "合并（1.5 MB + 1 MB → 2.5 MB）");
            sb.AppendLine("       结果: " + (mergedLen > 0 ? Fmt.Size(mergedLen) : "（没生成）"));

            DetachAll();
            AttachSelection(new List<string> { merged }, dir);
            _mSplitMB.Value = 1;
            RunSplit();
            var parts = Directory.GetFiles(dir, "merged.bin.part*").OrderBy(x => x).ToArray();
            long sum = parts.Sum(p => new FileInfo(p).Length);
            bool okSplit = parts.Length == 3 && sum == mergedLen;
            sb.AppendLine(Verdict(okSplit) + "分割（2.5 MB 按每份 1 MB → 3 个分片）");
            sb.AppendLine("       结果: " + parts.Length + " 个分片，合计 " + Fmt.Size(sum));
            return sb.ToString();
        }
    }
}

