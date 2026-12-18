using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public enum ConflictAction { Skip, Replace, KeepBoth, Cancel }

    // ---------------------------------------------------------------- 传输进度窗口
    // 显示：源全路径 / 目标全路径 / 当前文件全路径 / 当前文件夹进度 / 总进度 / 单文件进度 / 速度与剩余时间
    public class TransferProgressForm : Form
    {
        Label _lblSource, _lblDest;
        Label _lblFile, _lblFileBytes;
        Label _lblFolder, _lblFolderBytes;
        Label _lblTotal, _lblTotalBytes, _lblSpeed;
        ProgressBar _barFile, _barFolder, _barTotal;
        Button _btnCancel;
        System.Windows.Forms.Timer _timer;
        System.Windows.Forms.Timer _reveal;

        public CancellationTokenSource Cts = new CancellationTokenSource();
        public IWin32Window OwnerWindow;      // 失败提示挂在主窗口上，避免弹到后面
        public Action<TransferProgressForm> Work;

        // 由工作线程写入，UI 定时器读取（数值型用 Interlocked 保证可见）
        public string SourceText = "";
        public string DestText = "";
        public string CurrentFile = "";
        long _fileDone, _fileTotal;
        string _folderName = "";
        volatile string _folderPath = "";
        long _folderDone, _folderTotal;
        long _totalDone, _totalTotal;
        volatile int _filesDone;
        int _filesTotal;
        long _startTick;
        volatile bool _finished;
        Exception _error;
        public int FailedCount;
        public string Summary = "";

        public TransferProgressForm(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 372);
            Opacity = 0;               // 操作很快时就不显示（Windows 也是这样）
            Font = new Font("Microsoft YaHei UI", 9f);
            _startTick = DateTime.Now.Ticks;

            int y = 12;
            _lblSource = MakeLabel(16, y, 648, "源：", true); y += 22;
            _lblDest = MakeLabel(16, y, 648, "目标：", true); y += 26;

            var sep = new Label { Left = 16, Top = y, Width = 648, Height = 1, BorderStyle = BorderStyle.Fixed3D }; y += 10;

            _lblFile = MakeLabel(16, y, 648, "当前文件：", true); y += 22;
            _barFile = new ProgressBar { Left = 16, Top = y, Width = 648, Height = 14, Minimum = 0, Maximum = 100 }; y += 18;
            _lblFileBytes = MakeLabel(16, y, 648, "0 B / 0 B", false); y += 26;

            _lblFolder = MakeLabel(16, y, 648, "当前文件夹：", true); y += 22;
            _barFolder = new ProgressBar { Left = 16, Top = y, Width = 648, Height = 14, Minimum = 0, Maximum = 100 }; y += 18;
            _lblFolderBytes = MakeLabel(16, y, 648, "0 B / 0 B", false); y += 26;

            _lblTotal = MakeLabel(16, y, 648, "总进度：", true); y += 22;
            _barTotal = new ProgressBar { Left = 16, Top = y, Width = 648, Height = 18, Minimum = 0, Maximum = 100 }; y += 24;
            _lblTotalBytes = MakeLabel(16, y, 648, "0 B / 0 B", false); y += 22;
            _lblSpeed = MakeLabel(16, y, 648, "", false); y += 30;

            _btnCancel = new Button { Text = "取消", Left = 588, Top = y, Width = 76, Height = 28 };
            _btnCancel.Click += delegate
            {
                Cts.Cancel();
                _btnCancel.Enabled = false;
                _lblSpeed.Text = "正在取消（当前文件完成后停止）...";
            };
            Controls.AddRange(new Control[] { _lblSource, _lblDest, sep, _lblFile, _barFile, _lblFileBytes,
                _lblFolder, _barFolder, _lblFolderBytes, _lblTotal, _barTotal, _lblTotalBytes, _lblSpeed, _btnCancel });
            ControlBox = true;
            Theme.Apply(this);

            _timer = new System.Windows.Forms.Timer { Interval = 120 };
            _timer.Tick += delegate { RefreshUi(); };
            _reveal = new System.Windows.Forms.Timer { Interval = 380 };
            _reveal.Tick += delegate
            {
                _reveal.Stop();
                if (!_finished && !IsDisposed) { Opacity = 1; RefreshUi(); }
            };
        }

        Label MakeLabel(int x, int y, int w, string text, bool ellipsis)
        {
            var l = new Label { Left = x, Top = y, Width = w, Height = 20, Text = text, AutoEllipsis = ellipsis };
            return l;
        }

        public void BeginSet(string source, string dest)
        {
            SourceText = source;
            DestText = dest;
            _lblSource.Text = "源：" + source;
            _lblSource.Tag = source;
            _lblDest.Text = "目标：" + dest;
            _lblDest.Tag = dest;
            var tip = new ToolTip();
            tip.SetToolTip(_lblSource, source);
            tip.SetToolTip(_lblDest, dest);
            tip.SetToolTip(_lblFile, source);
        }

        public void BeginItem(string folderName, long folderBytes)
        {
            _folderName = folderName;
            Interlocked.Exchange(ref _folderDone, 0);
            Interlocked.Exchange(ref _folderTotal, folderBytes);
            _lblFolder.Text = "当前文件夹：" + folderName;
        }

        // 正在写入的目标目录（随递归深入更新，便于看出复制到了哪一层）
        public void SetCurrentFolder(string path) { _folderPath = path; }

        public void SetFile(string path, long totalBytes)
        {
            CurrentFile = path;
            Interlocked.Exchange(ref _fileDone, 0);
            Interlocked.Exchange(ref _fileTotal, totalBytes);
        }

        public void AddFileBytes(long n) { Interlocked.Add(ref _fileDone, n); Interlocked.Add(ref _folderDone, n); Interlocked.Add(ref _totalDone, n); }
        public void SetFolderBytes(long done) { Interlocked.Exchange(ref _folderDone, done); }
        public void AddTotalBytes(long n) { Interlocked.Add(ref _totalDone, n); }

        public void SetTotals(long totalBytes, int files)
        {
            Interlocked.Exchange(ref _totalTotal, totalBytes);
            _filesTotal = files;
        }

        public void AddFileDone() { Interlocked.Increment(ref _filesDone); }
        public void AddFilesDone(int n) { Interlocked.Add(ref _filesDone, n); }

        public void MarkFinished() { _finished = true; }

        // 供工作线程在收尾时写一句总结
        public void SetSummary(string text) { Summary = text; }

        void RefreshUi()
        {
            if (IsDisposed) return;
            try
            {
                string src = SourceText, dst = DestText;
                _lblSource.Text = "源：" + src;
                _lblDest.Text = "目标：" + dst;
                _lblFile.Text = "当前文件：" + (string.IsNullOrEmpty(CurrentFile) ? "—" : CurrentFile);
                string fp = _folderPath;
                _lblFolder.Text = "当前文件夹：" + (string.IsNullOrEmpty(fp) ? (string.IsNullOrEmpty(_folderName) ? "—" : _folderName) : fp);

                long fd = Interlocked.Read(ref _fileDone), ft = Interlocked.Read(ref _fileTotal);
                long od = Interlocked.Read(ref _folderDone), ot = Interlocked.Read(ref _folderTotal);
                long td = Interlocked.Read(ref _totalDone), tt = Interlocked.Read(ref _totalTotal);

                _barFile.Value = Percent(fd, ft);
                _lblFileBytes.Text = Fmt.Size(fd) + " / " + Fmt.Size(ft) + (ft > 0 ? "   (" + Percent(fd, ft) + "%)" : "");
                _barFolder.Value = Percent(od, ot);
                _lblFolderBytes.Text = Fmt.Size(od) + " / " + Fmt.Size(ot) + (ot > 0 ? "   (" + Percent(od, ot) + "%)" : "");
                _barTotal.Value = Percent(td, tt);
                _lblTotal.Text = "总进度：" + Interlocked.CompareExchange(ref _filesDone, 0, 0) + " / " + _filesTotal + " 个文件";
                _lblTotalBytes.Text = Fmt.Size(td) + " / " + Fmt.Size(tt) + (tt > 0 ? "   (" + Percent(td, tt) + "%)" : "");

                double secs = Math.Max(0.5, (DateTime.Now.Ticks - _startTick) / 10000000.0);
                double speed = td / secs;
                string eta = "";
                if (speed > 1024 && tt > td)
                {
                    double left = (tt - td) / speed;
                    eta = " · 剩余约 " + FmtDuration(left);
                }
                _lblSpeed.Text = "速度 " + Fmt.Size((long)speed) + "/s" + eta + (FailedCount > 0 ? " · 失败 " + FailedCount + " 个" : "");
            }
            catch { }
        }

        static string FmtDuration(double sec)
        {
            if (sec < 60) return ((int)sec) + " 秒";
            if (sec < 3600) return ((int)(sec / 60)) + " 分 " + ((int)(sec % 60)) + " 秒";
            return ((int)(sec / 3600)) + " 时 " + ((int)((sec % 3600) / 60)) + " 分";
        }

        static int Percent(long done, long total)
        {
            if (total <= 0) return 0;
            long p = done * 100 / total;
            return (int)Math.Max(0, Math.Min(100, p));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshUi();
            _timer.Start();
            _reveal.Start();
            var t = new Thread(delegate ()
            {
                try
                {
                    if (Work != null) Work(this);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _error = ex; Log.Error("传输失败: " + ex); }
                finally
                {
                    MarkFinished();
                    try { BeginInvoke(new Action(delegate { _timer.Stop(); DialogResult = DialogResult.OK; Close(); })); } catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_finished && e.CloseReason == CloseReason.UserClosing) Cts.Cancel();
            base.OnFormClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _timer.Stop();
            try { _reveal.Stop(); } catch { }
            if (_error != null) MessageBox.Show(OwnerWindow, "操作未完成：" + _error.Message, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (!string.IsNullOrEmpty(Summary)) MessageBox.Show(OwnerWindow, Summary, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------------------------------------------------------------- 同名冲突（替换/跳过/保留两者）
    public class TransferConflictForm : Form
    {
        public ConflictAction Action = ConflictAction.Skip;
        public bool ApplyToAll;

        public TransferConflictForm(string srcFile, string dstFile, bool moving, bool isDir = false)
        {
            Text = (moving ? "目标已存在同名" : "目标已存在同名") + (isDir ? "文件夹（" : "文件（") + (moving ? "移动" : "复制") + "）";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(660, 384);
            Font = new Font("Microsoft YaHei UI", 9f);

            FileInfo s = isDir ? null : SafeInfo(srcFile), d = isDir ? null : SafeInfo(dstFile);
            long sBytes = 0, dBytes = 0; int sCount = 0, dCount = 0;
            DateTime sTime = DateTime.MinValue, dTime = DateTime.MinValue;
            if (isDir)
            {
                DirStats(srcFile, out sBytes, out sCount, out sTime);
                DirStats(dstFile, out dBytes, out dCount, out dTime);
            }

            int y = 12;
            AddLabel(16, ref y, 620, (isDir ? "源文件夹：" : "源文件：") + srcFile, true);
            AddLabel(16, ref y, 620, (isDir ? "目标文件夹：" : "目标文件：") + dstFile, true);
            y += 4;
            AddLabel(16, ref y, 620, isDir
                ? "目标已有同名文件夹。合并会把源中的文件并入目标（同名文件仍会逐个询问），默认不覆盖任何已有文件。"
                : "请对比后选择处理方式（默认“跳过”，不会覆盖目标文件）", false, Theme.P.Accent);
            y += 6;

            var grid = new TableLayoutPanel
            {
                Left = 16, Top = y, Width = 628, Height = 116,
                ColumnCount = 3, RowCount = 4,
                CellBorderStyle = TableLayoutPanelCellBorderStyle.Single
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            for (int i = 1; i < 4; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            AddCell(grid, 0, 0, "");
            AddCell(grid, 1, 0, "源（将被复制）");
            AddCell(grid, 2, 0, "目标（已存在）");
            if (isDir)
            {
                AddCell(grid, 0, 1, "合计大小");
                AddCell(grid, 1, 1, Fmt.Size(sBytes));
                AddCell(grid, 2, 1, Fmt.Size(dBytes));
                AddCell(grid, 0, 2, "文件数");
                AddCell(grid, 1, 2, sCount + " 个");
                AddCell(grid, 2, 2, dCount + " 个");
                AddCell(grid, 0, 3, "修改时间");
                AddCell(grid, 1, 3, FmtTime(sTime));
                AddCell(grid, 2, 3, FmtTime(dTime));
            }
            else
            {
                AddCell(grid, 0, 1, "大小");
                AddCell(grid, 1, 1, s == null ? "—" : Fmt.Size(s.Length));
                AddCell(grid, 2, 1, d == null ? "—" : Fmt.Size(d.Length));
                AddCell(grid, 0, 2, "修改时间");
                AddCell(grid, 1, 2, s == null ? "—" : s.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                AddCell(grid, 2, 2, d == null ? "—" : d.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                AddCell(grid, 0, 3, "属性");
                AddCell(grid, 1, 3, s == null ? "—" : AttrText(s));
                AddCell(grid, 2, 3, d == null ? "—" : AttrText(d));
            }
            Controls.Add(grid);
            y += 122;

            string verdict = isDir ? DirVerdict(sBytes, sCount, dBytes, dCount, sTime, dTime) : Verdict(s, d);
            AddLabel(16, ref y, 628, "对比结论：" + verdict, false);
            y += 26;

            var chk = new CheckBox
            {
                Text = isDir ? "对之后所有同名文件夹都使用此操作（不再逐个询问）" : "对之后所有同名文件都使用此操作（不再逐个询问）",
                Left = 16, Top = y, Width = 628, Height = 24
            };
            Controls.Add(chk);
            y += 34;

            var bSkip = new Button { Text = isDir ? "跳过该文件夹" : "跳过", Left = 16, Top = y, Width = 100, Height = 30 };
            var bReplace = new Button { Text = isDir ? "合并" : "替换目标", Left = 124, Top = y, Width = 110, Height = 30 };
            var bKeep = new Button { Text = "保留两者", Left = 242, Top = y, Width = 110, Height = 30 };
            var bCancel = new Button { Text = "取消整个操作", Left = 512, Top = y, Width = 132, Height = 30 };

            bSkip.Click += delegate { Action = ConflictAction.Skip; ApplyToAll = chk.Checked; DialogResult = DialogResult.OK; };
            bReplace.Click += delegate { Action = ConflictAction.Replace; ApplyToAll = chk.Checked; DialogResult = DialogResult.OK; };
            bKeep.Click += delegate { Action = ConflictAction.KeepBoth; ApplyToAll = chk.Checked; DialogResult = DialogResult.OK; };
            bCancel.Click += delegate { Action = ConflictAction.Cancel; DialogResult = DialogResult.Cancel; };
            Controls.AddRange(new Control[] { bSkip, bReplace, bKeep, bCancel });
            AcceptButton = bSkip;      // 回车＝跳过，避免误覆盖
            CancelButton = bCancel;
            Theme.Apply(this);
        }

        static FileInfo SafeInfo(string path)
        {
            try { var f = new FileInfo(path); return f.Exists ? f : null; }
            catch { return null; }
        }

        static void DirStats(string dir, out long bytes, out int count, out DateTime time)
        {
            bytes = 0; count = 0; time = DateTime.MinValue;
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists) return;
                time = di.LastWriteTime;
                foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    try { bytes += f.Length; count++; } catch { }
                }
            }
            catch { }
        }

        static string FmtTime(DateTime t)
        {
            return t == DateTime.MinValue ? "—" : t.ToString("yyyy-MM-dd HH:mm:ss");
        }

        static string DirVerdict(long sb, int sc, long db, int dc, DateTime st, DateTime dt)
        {
            var parts = new List<string>();
            if (sb == db) parts.Add("合计大小相同");
            else if (sb > db) parts.Add("源更大（多 " + Fmt.Size(sb - db) + "）");
            else parts.Add("目标更大（多 " + Fmt.Size(db - sb) + "）");
            if (sc == dc) parts.Add("文件数相同");
            else parts.Add("源 " + sc + " 个文件 / 目标 " + dc + " 个文件");
            if (st != DateTime.MinValue && dt != DateTime.MinValue)
            {
                int cmp = st.CompareTo(dt);
                if (cmp > 0) parts.Add("源较新");
                else if (cmp < 0) parts.Add("目标较新");
            }
            return string.Join("，", parts.ToArray());
        }

        static string AttrText(FileInfo f)
        {
            var list = new List<string>();
            try
            {
                if ((f.Attributes & FileAttributes.ReadOnly) != 0) list.Add("只读");
                if ((f.Attributes & FileAttributes.Hidden) != 0) list.Add("隐藏");
                if ((f.Attributes & FileAttributes.System) != 0) list.Add("系统");
            }
            catch { }
            return list.Count == 0 ? "普通" : string.Join("、", list.ToArray());
        }

        static string Verdict(FileInfo s, FileInfo d)
        {
            if (s == null) return "源文件已不可用";
            if (d == null) return "目标文件已不存在，可直接复制";
            var parts = new List<string>();
            if (s.Length == d.Length) parts.Add("大小相同");
            else if (s.Length > d.Length) parts.Add("源更大（多 " + Fmt.Size(s.Length - d.Length) + "）");
            else parts.Add("目标更大（多 " + Fmt.Size(d.Length - s.Length) + "）");
            int cmp = s.LastWriteTime.CompareTo(d.LastWriteTime);
            if (cmp == 0) parts.Add("修改时间相同");
            else if (cmp > 0) parts.Add("源较新");
            else parts.Add("目标较新");
            if ((d.Attributes & FileAttributes.ReadOnly) != 0) parts.Add("目标为只读");
            return string.Join("，", parts.ToArray());
        }

        void AddLabel(int x, ref int y, int w, string text, bool ellipsis)
        {
            AddLabel(x, ref y, w, text, ellipsis, Color.Empty);
        }

        void AddLabel(int x, ref int y, int w, string text, bool ellipsis, Color fore)
        {
            var l = new Label { Left = x, Top = y, Width = w, Height = 20, Text = text, AutoEllipsis = ellipsis };
            if (fore != Color.Empty) l.ForeColor = fore;
            Controls.Add(l);
            y += 22;
        }

        static void AddCell(TableLayoutPanel grid, int col, int row, string text)
        {
            var l = new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new Padding(4, 2, 2, 2) };
            grid.Controls.Add(l, col, row);
        }
    }

    // ---------------------------------------------------------------- 传输引擎
    public static class FileTransfer
    {
        public static void Run(IWin32Window owner, string[] sources, string destDir, bool move)
        {
            Run(owner, sources, destDir, move, null);
        }

        // autoAction: 诊断/自动化用，skip / replace / keepboth 时不再弹冲突框
        public static void Run(IWin32Window owner, string[] sources, string destDir, bool move, string autoAction)
        {
            if (sources == null || sources.Length == 0) return;
            if (!Directory.Exists(destDir)) { Msg.Warn("目标目录不存在：" + destDir); return; }

            // 源本来就在目标文件夹里 → 直接说清楚，而不是弹个进度窗又什么都没做
            string destFull = Path.GetFullPath(destDir).TrimEnd('\\');
            var usable = sources.Where(delegate (string s)
            {
                try { return !string.Equals(Path.GetDirectoryName(Path.GetFullPath(s).TrimEnd('\\')), destFull, StringComparison.OrdinalIgnoreCase); }
                catch { return true; }
            }).ToArray();
            if (usable.Length == 0)
            {
                Msg.Info("这些项目已经在该文件夹里了，无需" + (move ? "移动" : "复制") + "。");
                return;
            }
            if (usable.Length != sources.Length)
            {
                int skipped = sources.Length - usable.Length;
                Log.Info("已在目标文件夹内，跳过 " + skipped + " 项");
                sources = usable;
            }

            // 避免把文件夹复制到它自己里面
            foreach (string s in sources)
            {
                if (!Directory.Exists(s)) continue;
                string sd = Path.GetFullPath(s).TrimEnd('\\');
                string dd = Path.GetFullPath(destDir).TrimEnd('\\');
                if (string.Equals(sd, dd, StringComparison.OrdinalIgnoreCase) || dd.StartsWith(sd + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    Msg.Warn("不能把文件夹复制/移动到它自己或它的子目录里：\r\n" + s);
                    return;
                }
            }

            var files = sources.Where(File.Exists).ToArray();
            if (files.Length > 0) FileLock.TryUnlockForWrite(owner, files, false);

            long totalBytes = 0;
            int totalFiles = 0;
            foreach (string s in sources)
            {
                try
                {
                    if (Directory.Exists(s))
                    {
                        foreach (var f in new DirectoryInfo(s).EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            try { totalBytes += f.Length; totalFiles++; } catch { }
                        }
                    }
                    else if (File.Exists(s)) { totalFiles++; totalBytes += new FileInfo(s).Length; }
                }
                catch { }
            }

            Control ctl = owner as Control;
            if (ctl == null) ctl = Form.ActiveForm;

            var form = new TransferProgressForm(move ? "正在移动" : "正在复制");
            string srcText = sources.Length == 1 ? sources[0] : (sources[0] + "  等 " + sources.Length + " 项");
            form.OwnerWindow = owner;
            form.BeginSet(srcText, destDir);
            form.SetTotals(totalBytes, totalFiles);

            var state = new XferState
            {
                Owner = owner,
                Ctl = ctl,
                Move = move,
                DestDir = destDir,
                Progress = form,
                Failed = 0
            };
            if (!string.IsNullOrEmpty(autoAction))
            {
                state.AllSet = state.AllSetDir = true;
                string a = autoAction.Trim().ToLowerInvariant();
                state.AllAction = state.AllActionDir = a == "replace" ? ConflictAction.Replace
                    : a == "keepboth" ? ConflictAction.KeepBoth : ConflictAction.Skip;
            }

            form.Work = delegate (TransferProgressForm p)
            {
                foreach (string src in sources)
                {
                    if (p.Cts.IsCancellationRequested) throw new OperationCanceledException();
                    string name = Path.GetFileName(src.TrimEnd('\\'));
                    long itemBytes = 0;
                    try
                    {
                        if (Directory.Exists(src)) itemBytes = new DirectoryInfo(src).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => { try { return x.Length; } catch { return 0L; } });
                        else if (File.Exists(src)) itemBytes = new FileInfo(src).Length;
                    }
                    catch { }
                    p.BeginItem(name, itemBytes);
                    try
                    {
                        if (Directory.Exists(src)) CopyDirectory(state, src, Path.Combine(destDir, name));
                        else if (File.Exists(src)) CopyFile(state, src, Path.Combine(destDir, name));
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        state.Failed++;
                        Log.Warn("传输失败 " + src + " : " + ex.Message);
                    }
                }

                if (state.Canceled) Log.Info("传输已取消");
                else if (state.Failed > 0) p.SetSummary((move ? "移动" : "复制") + "完成，但有 " + state.Failed + " 个失败（详见日志）。");
            };

            form.ShowDialog(owner);

            // 有真落地的文件才记一条撤销；用户可以用 Ctrl+Z 整组退回去
            if (state.Done.Count > 0 || state.CreatedDirs.Count > 0)
                UndoStack.Push(new TransferStep { Move = move, Items = state.Done, CreatedDirs = state.CreatedDirs });
        }

        class XferState
        {
            public IWin32Window Owner;
            public Control Ctl;
            public bool Move;
            public string DestDir;
            public TransferProgressForm Progress;
            public int Failed;
            public bool Canceled;
            public bool AllSet;                       // 文件冲突的“全部应用”
            public ConflictAction AllAction = ConflictAction.Skip;
            public bool AllSetDir;                    // 文件夹冲突的“全部应用”（与文件分开，比照资源管理器）
            public ConflictAction AllActionDir = ConflictAction.Skip;
            public List<XferItem> Done = new List<XferItem>();   // 真落地的文件，供 Ctrl+Z 撤销
            public List<string> CreatedDirs = new List<string>();
        }

        static void CopyDirectory(XferState st, string srcDir, string dstDir)
        {
            var p = st.Progress;
            if (p.Cts.IsCancellationRequested) { st.Canceled = true; throw new OperationCanceledException(); }

            bool dstExisted = Directory.Exists(dstDir);
            if (dstExisted)
            {
                ConflictAction dact = st.AllSetDir ? st.AllActionDir : AskConflict(st, srcDir, dstDir, true);
                if (dact == ConflictAction.Cancel) { st.Canceled = true; p.Cts.Cancel(); throw new OperationCanceledException(); }
                if (dact == ConflictAction.Skip)
                {
                    long b; int c;
                    DirCount(srcDir, out b, out c);
                    p.AddTotalBytes(b);
                    p.AddFilesDone(c);
                    Log.Info("跳过同名文件夹：" + dstDir);
                    return;
                }
                if (dact == ConflictAction.KeepBoth)
                {
                    dstDir = FsUtil.UniquePath(Path.GetDirectoryName(dstDir), Path.GetFileName(dstDir), true);
                    dstExisted = Directory.Exists(dstDir);
                }
            }

            Directory.CreateDirectory(dstDir);
            if (!dstExisted) st.CreatedDirs.Add(dstDir);
            p.SetCurrentFolder(dstDir);
            foreach (string f in Directory.GetFiles(srcDir))
            {
                if (p.Cts.IsCancellationRequested) { st.Canceled = true; throw new OperationCanceledException(); }
                try { CopyFile(st, f, Path.Combine(dstDir, Path.GetFileName(f))); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { st.Failed++; Log.Warn("复制失败 " + f + " : " + ex.Message); }
            }
            foreach (string d in Directory.GetDirectories(srcDir))
            {
                if (p.Cts.IsCancellationRequested) { st.Canceled = true; throw new OperationCanceledException(); }
                try { CopyDirectory(st, d, Path.Combine(dstDir, Path.GetFileName(d))); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { st.Failed++; Log.Warn("复制目录失败 " + d + " : " + ex.Message); }
            }
            if (st.Move)
            {
                try { Directory.Delete(srcDir, true); }
                catch (Exception ex) { st.Failed++; Log.Warn("删除源目录失败 " + srcDir + " : " + ex.Message); }
            }
        }

        static void CopyFile(XferState st, string src, string dst)
        {
            var p = st.Progress;
            string target = dst;
            // 源与目标是同一个文件时绝不能走“替换目标”（会先删掉源文件，等于把文件弄丢）
            try
            {
                if (string.Equals(Path.GetFullPath(src).TrimEnd('\\'), Path.GetFullPath(dst).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    long sz0 = 0; try { sz0 = new FileInfo(src).Length; } catch { }
                    p.SetFile(src, sz0);
                    p.AddFileBytes(sz0);
                    p.AddFileDone();
                    Log.Info("跳过：源与目标是同一个文件 " + src);
                    return;
                }
            }
            catch { }
            bool exists = File.Exists(dst);
            bool replaced = false;
            if (exists)
            {
                ConflictAction act = st.AllSet ? st.AllAction : AskConflict(st, src, dst);
                if (act == ConflictAction.Cancel) { st.Canceled = true; p.Cts.Cancel(); throw new OperationCanceledException(); }
                if (act == ConflictAction.Skip)
                {
                    long sz0 = 0; try { sz0 = new FileInfo(src).Length; } catch { }
                    p.SetFile(src, sz0);
                    p.AddFileBytes(sz0);
                    p.AddFileDone();
                    Log.Info("跳过同名文件：" + dst);
                    return;
                }
                if (act == ConflictAction.KeepBoth)
                    target = FsUtil.UniquePath(Path.GetDirectoryName(dst), Path.GetFileName(dst), false);
                else
                {
                    try { File.SetAttributes(dst, FileAttributes.Normal); File.Delete(dst); replaced = true; }
                    catch (Exception ex) { Log.Warn("删除目标失败 " + dst + " : " + ex.Message); throw; }
                }
            }

            long size = 0;
            try { size = new FileInfo(src).Length; } catch { }
            p.SetFile(src, size);

            bool sameVolume = string.Equals(Path.GetPathRoot(src), Path.GetPathRoot(st.DestDir), StringComparison.OrdinalIgnoreCase);
            try
            {
                if (st.Move && sameVolume && !File.Exists(target))
                {
                    File.Move(src, target);
                    p.SetFile(src, size);
                    p.AddFileBytes(size);
                    p.AddFileDone();
                    st.Done.Add(new XferItem { Src = src, Dst = target, Replaced = false });
                    return;
                }

                using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[1 << 20];
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (p.Cts.IsCancellationRequested) { st.Canceled = true; throw new OperationCanceledException(); }
                        output.Write(buf, 0, n);
                        p.AddFileBytes(n);
                    }
                }
                try
                {
                    File.SetLastWriteTime(target, File.GetLastWriteTime(src));
                    File.SetAttributes(target, File.GetAttributes(src) & ~FileAttributes.ReadOnly);
                }
                catch { }
                if (st.Move) { try { File.Delete(src); } catch (Exception ex) { st.Failed++; Log.Warn("删除源文件失败 " + src + " : " + ex.Message); } }
                p.AddFileDone();
                long len = 0; DateTime writ = DateTime.MinValue;
                try { var fi = new FileInfo(target); len = fi.Length; writ = fi.LastWriteTimeUtc; } catch { }
                st.Done.Add(new XferItem { Src = src, Dst = target, Replaced = replaced, Length = len, WrittenUtc = writ });
            }
            catch (OperationCanceledException)
            {
                // 取消：删掉没写完的目标文件，保持目标目录干净
                try { if (File.Exists(target)) File.Delete(target); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(target) && new FileInfo(target).Length == 0) File.Delete(target); } catch { }
                Log.Warn("复制失败 " + src + " -> " + target + " : " + ex.Message);
                throw;
            }
        }

        static void DirCount(string dir, out long bytes, out int count)
        {
            bytes = 0; count = 0;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    try { bytes += f.Length; count++; } catch { }
                }
            }
            catch { }
        }

        static ConflictAction AskConflict(XferState st, string src, string dst, bool isDir = false)
        {
            ConflictAction act = ConflictAction.Skip;
            bool applyAll = false;
            Action show = delegate
            {
                using (var dlg = new TransferConflictForm(src, dst, st.Move, isDir))
                {
                    // 以进度窗口为父，避免冲突框被压在进度窗口后面
                    var parent = (IWin32Window)st.Progress ?? st.Owner;
                    var r = parent != null ? dlg.ShowDialog(parent) : dlg.ShowDialog();
                    act = dlg.Action;
                    applyAll = dlg.ApplyToAll;
                }
            };
            Control ctl = st.Ctl;
            if (ctl != null && ctl.InvokeRequired) ctl.Invoke(show);
            else if (ctl != null) ctl.Invoke(show);
            else show();
            if (applyAll)
            {
                if (isDir) { st.AllSetDir = true; st.AllActionDir = act; }
                else { st.AllSet = true; st.AllAction = act; }
            }
            return act;
        }
    }
}
