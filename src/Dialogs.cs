using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class InputDialog : Form
    {
        TextBox _tb;
        public string Value { get { return _tb.Text; } }

        public InputDialog(string title, string label, string def)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(420, 132);
            ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            var lbl = new Label { Text = label, Left = 14, Top = 14, Width = 390, Height = 20 };
            _tb = new TextBox { Left = 14, Top = 40, Width = 390, Text = def };
            var ok = new Button { Text = "确定", Left = 244, Top = 80, Width = 76, Height = 28, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 328, Top = 80, Width = 76, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { lbl, _tb, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Theme.Apply(this);
            _tb.SelectAll();
            _tb.Focus();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _tb.Focus();
            _tb.SelectAll();
        }
    }

    public class TaskProgressForm : Form
    {
        Label _lbl;
        Label _detail;
        ProgressBar _bar;
        Button _btnCancel;
        public CancellationTokenSource Cts = new CancellationTokenSource();
        public Action<TaskProgressForm> Work;
        Exception _error;
        bool _done;
        // 自检时置 true：不弹窗，Work 直接在当前线程跑完，便于脚本验证整条流程
        public static bool AutoRun;
        public void Run(Control owner)
        {
            if (AutoRun)
            {
                if (Work != null) Work(this);
                return;
            }
            ShowDialog(owner);
        }

        public TaskProgressForm(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 152);
            Font = new Font("Microsoft YaHei UI", 9f);

            _lbl = new Label { Text = title, Left = 16, Top = 16, Width = 428, Height = 20 };
            _detail = new Label { Text = "正在准备...", Left = 16, Top = 40, Width = 428, Height = 20, AutoEllipsis = true };
            _bar = new ProgressBar { Left = 16, Top = 66, Width = 428, Height = 18, Minimum = 0, Maximum = 100 };
            _btnCancel = new Button { Text = "取消", Left = 368, Top = 100, Width = 76, Height = 28 };
            _btnCancel.Click += delegate { Cts.Cancel(); _btnCancel.Enabled = false; _detail.Text = "正在取消..."; };
            Controls.AddRange(new Control[] { _lbl, _detail, _bar, _btnCancel });
            ControlBox = true;
            Theme.Apply(this);
        }

        public void Report(string text, int percent)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string, int>(Report), text, percent); } catch { } return; }
            _detail.Text = text;
            if (percent < 0) { _bar.Style = ProgressBarStyle.Marquee; }
            else
            {
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Value = Math.Max(0, Math.Min(100, percent));
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var t = new Thread(delegate ()
            {
                try
                {
                    if (Work != null) Work(this);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _error = ex; Log.Error("任务失败: " + ex); }
                finally
                {
                    _done = true;
                    try { BeginInvoke(new Action(delegate { DialogResult = DialogResult.OK; Close(); })); } catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_done && e.CloseReason == CloseReason.UserClosing)
            {
                Cts.Cancel();
            }
            base.OnFormClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            if (_error != null) Msg.Error(Msg.Friendly(_error, "操作"));
        }
    }

    public static class FileOps
    {
        // 复制/移动统一走 FileTransfer（详细进度 + 同名冲突按 Windows 方式处理）
        public static void Transfer(IWin32Window owner, string[] sources, string destDir, bool move)
        {
            FileTransfer.Run(owner, sources, destDir, move);
        }

    }

    public static class Dialogs
    {
        public static string Input(IWin32Window owner, string title, string label, string def)
        {
            using (var dlg = new InputDialog(title, label, def))
            {
                if (dlg.ShowDialog(owner) == DialogResult.OK) return dlg.Value;
            }
            return null;
        }

        public static void HashFiles(IWin32Window owner, string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            using (var dlg = new HashDialog(paths))
            {
                dlg.ShowDialog(owner);
            }
        }

        public static void Compress(IWin32Window owner, string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            string baseName = paths.Length == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : Path.GetFileName(paths[0].TrimEnd('\\')) + " 等" + paths.Length + "项";
            using (var sfd = new SaveFileDialog())
            {
                sfd.Title = "压缩为 ZIP";
                sfd.Filter = "ZIP 压缩文件 (*.zip)|*.zip";
                sfd.FileName = FsUtil.SafeFileName(baseName) + ".zip";
                string first = paths[0].TrimEnd('\\');
                sfd.InitialDirectory = Directory.Exists(first) ? Path.GetDirectoryName(first) : Path.GetDirectoryName(first);
                if (sfd.ShowDialog(owner) != DialogResult.OK) return;
                string zipPath = sfd.FileName;

                var form = new TaskProgressForm("正在压缩");
                form.Work = delegate (TaskProgressForm p)
                {
                    var files = new List<string>();
                    foreach (string path in paths)
                    {
                        if (Directory.Exists(path))
                        {
                            string rootName = Path.GetFileName(path.TrimEnd('\\'));
                            foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                                files.Add(f);
                        }
                        else if (File.Exists(path)) files.Add(path);
                    }
                    long total = 0;
                    foreach (string f in files) { try { total += new FileInfo(f).Length; } catch { } }
                    if (File.Exists(zipPath)) File.Delete(zipPath);
                    using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                    {
                        long done = 0;
                        foreach (string f in files)
                        {
                            if (p.Cts.IsCancellationRequested) throw new OperationCanceledException();
                            string entryName;
                            string rel = null;
                            foreach (string path in paths)
                            {
                                if (Directory.Exists(path) && f.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                                {
                                    rel = Path.GetFileName(path.TrimEnd('\\')) + "/" + f.Substring(path.TrimEnd('\\').Length).TrimStart('\\');
                                    break;
                                }
                            }
                            entryName = rel ?? Path.GetFileName(f);
                            entryName = entryName.Replace('\\', '/');
                            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                            using (var es = entry.Open())
                            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            {
                                byte[] buf = new byte[1 << 20];
                                int n;
                                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (p.Cts.IsCancellationRequested) throw new OperationCanceledException();
                                    es.Write(buf, 0, n);
                                    done += n;
                                    p.Report("压缩 " + Path.GetFileName(f), total > 0 ? (int)(done * 100 / total) : 0);
                                }
                            }
                        }
                    }
                    Log.Info("压缩完成: " + zipPath);
                };
                form.ShowDialog(owner);
                if (File.Exists(zipPath)) Msg.Info("压缩完成：\n" + zipPath);
            }
        }

        // 解压默认目标：一般是“压缩包同名子文件夹”；若压缩包内只有一层同名根目录，则直接解到当前目录，避免双层嵌套
        public static string ExtractTargetDir(string archivePath)
        {
            string dir = Path.GetDirectoryName(archivePath);
            string name = Path.GetFileNameWithoutExtension(archivePath);
            try
            {
                if (string.Equals(Path.GetExtension(archivePath), ".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using (var zip = ZipFile.OpenRead(archivePath))
                    {
                        string root = null;
                        bool single = true;
                        int count = 0;
                        foreach (var e in zip.Entries)
                        {
                            string full = e.FullName.Replace('\\', '/');
                            int slash = full.IndexOf('/');
                            if (slash <= 0) { single = false; break; }
                            string r = full.Substring(0, slash);
                            if (root == null) root = r;
                            else if (!string.Equals(root, r, StringComparison.OrdinalIgnoreCase)) { single = false; break; }
                            count++;
                        }
                        if (single && count > 0 && string.Equals(root, name, StringComparison.OrdinalIgnoreCase)) return dir;
                    }
                }
            }
            catch { }
            return Path.Combine(dir, name);
        }

        public static void Extract(IWin32Window owner, string archivePath)
        {
            string ext = Path.GetExtension(archivePath).ToLowerInvariant();
            string defaultDir = ExtractTargetDir(archivePath);
            bool createdDefault = false;
            try { if (!Directory.Exists(defaultDir)) { Directory.CreateDirectory(defaultDir); createdDefault = true; } }
            catch (Exception ex) { Msg.Warn(Msg.Friendly(ex, "创建解压目录")); defaultDir = Path.GetDirectoryName(archivePath); }
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择解压目标文件夹";
                fbd.ShowNewFolderButton = true;
                fbd.SelectedPath = defaultDir;
                if (fbd.ShowDialog(owner) != DialogResult.OK)
                {
                    // 取消时把刚建的空文件夹收回，不留垃圾
                    if (createdDefault)
                    {
                        try { if (Directory.Exists(defaultDir) && Directory.GetFileSystemEntries(defaultDir).Length == 0) Directory.Delete(defaultDir); } catch { }
                    }
                    return;
                }
                string dest = fbd.SelectedPath;
                if (string.IsNullOrEmpty(dest)) return;
                try { Directory.CreateDirectory(dest); } catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "创建解压目录")); return; }
                if (createdDefault && !string.Equals(defaultDir, dest, StringComparison.OrdinalIgnoreCase))
                {
                    try { if (Directory.Exists(defaultDir) && Directory.GetFileSystemEntries(defaultDir).Length == 0) Directory.Delete(defaultDir); } catch { }
                }

                bool overwrite = false;
                if (ext == ".zip")
                {
                    int conflicts = 0;
                    try
                    {
                        using (var zip0 = ZipFile.OpenRead(archivePath))
                            foreach (var e in zip0.Entries)
                            {
                                if (string.IsNullOrEmpty(e.Name)) continue;
                                if (File.Exists(Path.Combine(dest, e.FullName.Replace('/', '\\')))) conflicts++;
                            }
                    }
                    catch { }
                    if (conflicts > 0)
                    {
                        var r = Msg.AskOverwrite("目标文件夹里已有 " + conflicts + " 个同名文件。\n\n" +
                                                 "是：覆盖已有文件\n否：跳过这些文件（保留原来的）\n取消：不做任何操作");
                        if (r == DialogResult.Cancel) return;
                        overwrite = r == DialogResult.Yes;
                    }
                    var form = new TaskProgressForm("正在解压");
                    int skipped = 0;
                    form.Work = delegate (TaskProgressForm p)
                    {
                        using (var zip = ZipFile.OpenRead(archivePath))
                        {
                            int total = Math.Max(1, zip.Entries.Count);
                            int i = 0;
                            foreach (var entry in zip.Entries)
                            {
                                if (p.Cts.IsCancellationRequested) throw new OperationCanceledException();
                                i++;
                                if (string.IsNullOrEmpty(entry.Name)) continue;
                                string target = Path.Combine(dest, entry.FullName.Replace('/', '\\'));
                                if (!overwrite && File.Exists(target)) { skipped++; p.Report("跳过 " + entry.Name, i * 100 / total); continue; }
                                Directory.CreateDirectory(Path.GetDirectoryName(target));
                                entry.ExtractToFile(target, true);
                                p.Report("解压 " + entry.Name, i * 100 / total);
                            }
                        }
                    };
                    form.ShowDialog(owner);
                    Msg.Info("解压完成：" + dest + (skipped > 0 ? "\n已跳过 " + skipped + " 个同名文件（未覆盖）。" : ""));
                }
                else
                {
                    string sevenZip = Find7Zip();
                    if (sevenZip == null)
                    {
                        Msg.Warn("该格式需要 7-Zip 或 WinRAR 支持。\n请安装 7-Zip 后重试，或先转换为 ZIP。");
                        return;
                    }
                    bool skipExisting = false;
                    try
                    {
                        if (Directory.GetFileSystemEntries(dest).Length > 0)
                        {
                            var r = Msg.AskOverwrite("目标文件夹里已经有内容。\n\n是：覆盖同名文件\n否：跳过同名文件（保留原来的）\n取消：不做任何操作");
                            if (r == DialogResult.Cancel) return;
                            skipExisting = r != DialogResult.Yes;
                        }
                    }
                    catch { }
                    var psi = new System.Diagnostics.ProcessStartInfo(sevenZip,
                        "x \"" + archivePath + "\" -o\"" + dest + "\" -y " + (skipExisting ? "-aos" : "-aoa"))
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(archivePath) };
                    try
                    {
                        using (var proc = System.Diagnostics.Process.Start(psi))
                        {
                            proc.WaitForExit(600000);
                            if (proc.HasExited && proc.ExitCode != 0)
                                Msg.Warn("解压未完全成功（7-Zip 返回码 " + proc.ExitCode + "）。\n目标文件夹：" + dest + "\n若提示密码，请改用 7-Zip 主程序手动解压。");
                            else Msg.Info("解压完成：" + dest + (skipExisting ? "\n已跳过同名文件（未覆盖）。" : ""));
                        }
                    }
                    catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "解压")); }
                }
            }
        }

        public static string Find7Zip()
        {
            string[] candidates =
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe",
                @"C:\Program Files\WinRAR\WinRAR.exe",
                @"C:\Program Files\WinRAR\UnRAR.exe"
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "7z.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }
    }

    public class HashDialog : Form
    {
        ListView _list;
        ProgressBar _bar;
        Label _status;
        Button _btnCopy, _btnClose;
        string[] _paths;
        CancellationTokenSource _cts = new CancellationTokenSource();
        bool _running = true;

        public HashDialog(string[] paths)
        {
            _paths = paths;
            Text = "文件校验";
            ClientSize = new Size(760, 420);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = false };
            _list.Columns.Add("文件", 300);
            _list.Columns.Add("大小", 90);
            _list.Columns.Add("MD5", 300);
            _list.Columns.Add("SHA-256", 400);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 78 };
            _status = new Label { Left = 12, Top = 8, Width = 600, Height = 20, Text = "准备中..." };
            _bar = new ProgressBar { Left = 12, Top = 32, Width = 600, Height = 16, Minimum = 0, Maximum = 100 };
            _btnCopy = new Button { Text = "复制结果", Left = 628, Top = 8, Width = 116, Height = 28 };
            _btnClose = new Button { Text = "关闭", Left = 628, Top = 40, Width = 116, Height = 28 };
            _btnCopy.Click += delegate
            {
                var sb = new StringBuilder();
                foreach (ListViewItem it in _list.Items)
                {
                    sb.Append(it.Text).Append('\t');
                    for (int i = 1; i < it.SubItems.Count; i++) sb.Append(it.SubItems[i].Text).Append('\t');
                    sb.AppendLine();
                }
                Shell.CopyText(sb.ToString());
                _status.Text = "已复制到剪贴板";
            };
            _btnClose.Click += delegate { Close(); };
            bottom.Controls.AddRange(new Control[] { _status, _bar, _btnCopy, _btnClose });
            Controls.Add(_list);
            Controls.Add(bottom);
            Theme.Apply(this);

            Shown += delegate { StartWork(); };
            FormClosing += delegate { _cts.Cancel(); };
        }

        void StartWork()
        {
            var t = new Thread(delegate ()
            {
                try
                {
                    foreach (string path in _paths)
                    {
                        if (_cts.IsCancellationRequested) break;
                        if (Directory.Exists(path))
                        {
                            foreach (string f in SafeFiles(path))
                            {
                                if (_cts.IsCancellationRequested) break;
                                AddResult(f);
                            }
                        }
                        else AddResult(path);
                    }
                }
                catch (Exception ex) { Log.Warn("校验失败: " + ex.Message); }
                finally
                {
                    _running = false;
                    try { BeginInvoke(new Action(delegate { _status.Text = "完成"; _bar.Value = 100; })); } catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        static IEnumerable<string> SafeFiles(string dir)
        {
            var result = new List<string>();
            try
            {
                foreach (string f in Directory.GetFiles(dir)) result.Add(f);
                foreach (string d in Directory.GetDirectories(dir)) result.AddRange(SafeFiles(d));
            }
            catch { }
            return result;
        }

        void AddResult(string path)
        {
            string sizeText = "";
            long size = 0;
            try { size = new FileInfo(path).Length; sizeText = Fmt.Size(size); } catch { }
            string md5 = "", sha = "";
            try
            {
                md5 = HashUtil.Compute(path, "MD5", delegate (long done, int pct)
                {
                    try { if (!IsDisposed) BeginInvoke(new Action(delegate { _bar.Value = pct; _status.Text = "计算 " + Path.GetFileName(path); })); } catch { }
                }, _cts.Token);
                sha = HashUtil.Compute(path, "SHA256", null, _cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { md5 = "错误: " + ex.Message; }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    var item = new ListViewItem(path);
                    item.SubItems.Add(sizeText);
                    item.SubItems.Add(md5);
                    item.SubItems.Add(sha);
                    _list.Items.Add(item);
                }));
            }
            catch { }
        }
    }

    public class SettingsDialog : Form
    {
        public SettingsDialog()
        {
            Text = "设置";
            ClientSize = new Size(560, 470);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            var tabs = new Theme.LineTabControl { Dock = DockStyle.Fill };
            tabs.ItemSize = new Size(90, 30);

            var general = new TabPage("常规");
            var aiPage = new TabPage("AI");

            // 常规
            var lblTheme = new Label { Text = "界面主题", Left = 24, Top = 30, Width = 100 };
            var cboTheme = new ComboBox { Left = 130, Top = 26, Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
            cboTheme.Items.AddRange(new object[] { "浅色（Explorer 风格）", "深色" });
            cboTheme.SelectedIndex = AppConfig.Theme == "dark" ? 1 : 0;

            var lblFont = new Label { Text = "列表字号", Left = 24, Top = 72, Width = 100 };
            var numFont = new NumericUpDown { Left = 130, Top = 68, Width = 80, Minimum = 8, Maximum = 14, DecimalPlaces = 1, Increment = 0.5m, Value = (decimal)AppConfig.FontSize };

            var chkConfirm = new CheckBox { Text = "删除文件前确认", Left = 130, Top = 108, Width = 260, Checked = AppConfig.ConfirmDelete };
            var chkRemember = new CheckBox { Text = "记住上次打开的路径", Left = 130, Top = 136, Width = 260, Checked = AppConfig.RememberPath };
            var chkHidden = new CheckBox { Text = "显示隐藏文件", Left = 130, Top = 164, Width = 260, Checked = AppConfig.ShowHidden };

            var lblData = new Label { Text = "数据目录：" + AppPaths.DataDir, Left = 24, Top = 210, Width = 500, Height = 36, ForeColor = Theme.P.SubtleText };
            var btnOpenData = new Button { Text = "打开数据目录", Left = 24, Top = 252, Width = 120, Height = 28 };
            btnOpenData.Click += delegate { Shell.Open(AppPaths.DataDir); };
            var btnClearFav = new Button { Text = "重置收藏夹", Left = 154, Top = 252, Width = 110, Height = 28 };
            btnClearFav.Click += delegate { AppConfig.ResetDefaults(); Msg.Info("收藏夹已重置（保存后生效）。"); };

            general.Controls.AddRange(new Control[] { lblTheme, cboTheme, lblFont, numFont, chkConfirm, chkRemember, chkHidden, lblData, btnOpenData, btnClearFav });

            var lblAi = new Label
            {
                Left = 24, Top = 30, Width = 500, Height = 150,
                Text = "本地 AI 助手支持 OpenAI 兼容接口：\n\n" +
                       "• Ollama：安装后运行 ollama serve，地址 http://127.0.0.1:11434/v1\n" +
                       "• llama.cpp：启动 llama-server 后地址 http://127.0.0.1:8080/v1\n" +
                       "• LM Studio：开启本地服务器，默认 http://127.0.0.1:1234/v1\n" +
                       "• 在线服务：填写服务商 Base URL 与 API Key\n\n" +
                       "当前：" + AppConfig.Ai.Provider + "  " + AppConfig.Ai.BaseUrl + "\n" +
                       "模型：" + (string.IsNullOrEmpty(AppConfig.Ai.Model) ? "(未选择)" : AppConfig.Ai.Model)
            };
            var btnAi = new Button { Text = "打开 AI 配置与模型管理...", Left = 24, Top = 190, Width = 220, Height = 32 };
            btnAi.Click += delegate
            {
                using (var dlg = new AiSettingsDialog()) dlg.ShowDialog(this);
                lblAi.Text = "本地 AI 助手支持 OpenAI 兼容接口：\n\n当前：" + AppConfig.Ai.Provider + "  " + AppConfig.Ai.BaseUrl + "\n模型：" + (string.IsNullOrEmpty(AppConfig.Ai.Model) ? "(未选择)" : AppConfig.Ai.Model);
            };
            aiPage.Controls.AddRange(new Control[] { lblAi, btnAi });

            tabs.TabPages.Add(general);
            tabs.TabPages.Add(aiPage);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 50 };
            var ok = new Button { Text = "确定", Left = 360, Top = 10, Width = 84, Height = 30, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 452, Top = 10, Width = 84, Height = 30, DialogResult = DialogResult.Cancel };
            bottom.Controls.AddRange(new Control[] { ok, cancel });
            Controls.Add(tabs);
            Controls.Add(bottom);
            AcceptButton = ok;
            CancelButton = cancel;
            Theme.Apply(this);

            ok.Click += delegate
            {
                AppConfig.Theme = cboTheme.SelectedIndex == 1 ? "dark" : "light";
                AppConfig.FontSize = (float)numFont.Value;
                AppConfig.ConfirmDelete = chkConfirm.Checked;
                AppConfig.RememberPath = chkRemember.Checked;
                bool hiddenChanged = AppConfig.ShowHidden != chkHidden.Checked;
                AppConfig.ShowHidden = chkHidden.Checked;
                AppConfig.Save();
                Theme.Set(AppConfig.Theme);
                var main = Owner as MainForm;
                if (main != null) main.ReloadAfterSettings();
                if (hiddenChanged) { }
            };
        }
    }

    // 操作说明：左分类 + 右内容 + 关键字过滤；正文按节维护，节标题加粗、子标题用 ## 标记、条目用 · 开头
    public class HelpForm : Form
    {
        readonly ListBox _cats = new ListBox();
        readonly RichTextBox _view = new RichTextBox();
        readonly TextBox _search = new TextBox();
        readonly Label _hint = new Label();
        readonly List<int> _shown = new List<int>();
        string _keyword = "";

        public HelpForm() : this(null) { }

        public HelpForm(string sectionTitle)
        {
            Text = "操作说明 - AFM-EST 文件管理器";
            ClientSize = new Size(940, 660);
            MinimumSize = new Size(700, 460);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9f);

            var top = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 8, 10, 4) };
            var lblFind = new Label { Text = "查找", Dock = DockStyle.Left, Width = 40, TextAlign = ContentAlignment.MiddleLeft };
            _search.Dock = DockStyle.Left;
            _search.Width = 220;
            _search.Font = new Font("Microsoft YaHei UI", 9f);
            _hint.Dock = DockStyle.Fill;
            _hint.ForeColor = Color.Gray;
            _hint.TextAlign = ContentAlignment.MiddleLeft;
            _hint.Padding = new Padding(10, 0, 0, 0);
            _hint.Text = "输入关键字（如“转换”“歌词”“快捷键”）过滤左侧目录；Esc 关闭";
            top.Controls.Add(_hint);
            top.Controls.Add(_search);
            top.Controls.Add(lblFind);

            _cats.Dock = DockStyle.Left;
            _cats.Width = 210;
            _cats.BorderStyle = BorderStyle.None;
            _cats.IntegralHeight = false;
            _cats.ItemHeight = 26;
            _cats.Font = new Font("Microsoft YaHei UI", 9.5f);

            var left = new Panel { Dock = DockStyle.Left, Width = 210, Padding = new Padding(10, 0, 6, 6) };
            left.Controls.Add(_cats);

            _view.Dock = DockStyle.Fill;
            _view.ReadOnly = true;
            _view.BorderStyle = BorderStyle.None;
            _view.Font = new Font("Microsoft YaHei UI", 9.5f);
            _view.BackColor = Theme.P.Surface;
            _view.ForeColor = Theme.P.Text;
            _view.HideSelection = false;
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 2, 10, 6) };
            right.Controls.Add(_view);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(10, 6, 10, 6) };
            var btnCopy = new Button { Text = "复制本页", Dock = DockStyle.Right, Width = 96 };
            var btnClose = new Button { Text = "关闭", Dock = DockStyle.Right, Width = 88, DialogResult = DialogResult.OK };
            var lblTip = new Label { Dock = DockStyle.Fill, ForeColor = Color.Gray, TextAlign = ContentAlignment.MiddleLeft, Text = "说明与程序功能同步维护：改功能时一并改这里。" };
            bottom.Controls.Add(lblTip);
            bottom.Controls.Add(btnClose);
            bottom.Controls.Add(btnCopy);

            Controls.Add(right);
            Controls.Add(left);
            Controls.Add(bottom);
            Controls.Add(top);
            AcceptButton = btnClose;
            CancelButton = btnClose;
            KeyPreview = true;

            btnCopy.Click += delegate
            {
                try { Clipboard.SetText(_view.Text); _hint.Text = "本页内容已复制到剪贴板"; } catch { }
            };
            _search.TextChanged += delegate { FillCats(); };
            _cats.SelectedIndexChanged += delegate
            {
                if (_cats.SelectedIndex < 0 || _cats.SelectedIndex >= _shown.Count) return;
                ShowSection(_shown[_cats.SelectedIndex]);
            };
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { Close(); }
                else if (e.KeyCode == Keys.F && e.Control) { _search.Focus(); _search.SelectAll(); }
            };

            Theme.Apply(this);
            _view.BackColor = Theme.P.Surface;
            _view.ForeColor = Theme.P.Text;
            _cats.BackColor = Theme.P.Surface;
            _cats.ForeColor = Theme.P.Text;

            FillCats();
            if (!string.IsNullOrEmpty(sectionTitle))
            {
                for (int i = 0; i < _shown.Count; i++)
                {
                    if (Sections[_shown[i]][0].Contains(sectionTitle)) { _cats.SelectedIndex = i; break; }
                }
            }
        }

        // 自检/截图用：直接往查找框里填关键字
        public void SetSearchForTest(string keyword)
        {
            _search.Text = keyword ?? "";
            FillCats();
        }

        void FillCats()
        {
            _keyword = _search.Text.Trim();
            _cats.BeginUpdate();
            _cats.Items.Clear();
            _shown.Clear();
            for (int i = 0; i < Sections.Length; i++)
            {
                bool hit = _keyword.Length == 0
                    || Sections[i][0].IndexOf(_keyword, StringComparison.OrdinalIgnoreCase) >= 0
                    || Sections[i][1].IndexOf(_keyword, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!hit) continue;
                _shown.Add(i);
                _cats.Items.Add(Sections[i][0]);
            }
            _cats.EndUpdate();
            if (_cats.Items.Count > 0)
            {
                _cats.SelectedIndex = 0;
                if (_keyword.Length > 0)
                {
                    int n = 0;
                    for (int i = 0; i < _shown.Count; i++)
                        n += CountOf(Sections[_shown[i]][1], _keyword);
                    _hint.Text = "「" + _keyword + "」命中 " + _shown.Count + " 个分类 / 共 " + n + " 处，已在正文里标黄";
                }
                else _hint.Text = "输入关键字（如“转换”“歌词”“快捷键”）过滤左侧目录；Esc 关闭";
            }
            else
            {
                _view.Clear();
                _view.SelectionFont = new Font("Microsoft YaHei UI", 10f);
                _view.SelectionColor = Theme.P.Text;
                _view.AppendText("没有找到与「" + _keyword + "」相关的说明。\r\n\r\n可以换个说法，或清空查找框看全部分类。");
                _hint.Text = "没有匹配项";
            }
        }

        static int CountOf(string text, string kw)
        {
            int n = 0, at = 0;
            while (true)
            {
                int i = text.IndexOf(kw, at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                n++; at = i + kw.Length;
            }
            return n;
        }

        void ShowSection(int idx)
        {
            string[] sec = Sections[idx];
            _view.Clear();
            _view.SelectionFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            _view.SelectionColor = Theme.P.Accent;
            _view.AppendText(sec[0] + "\r\n\r\n");
            foreach (string raw in sec[1].Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0) { _view.AppendText("\r\n"); continue; }
                if (line.StartsWith("## "))
                {
                    _view.SelectionFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
                    _view.SelectionColor = Theme.P.Text;
                    _view.AppendText(line.Substring(3) + "\r\n");
                }
                else
                {
                    _view.SelectionFont = new Font("Microsoft YaHei UI", 9.5f);
                    _view.SelectionColor = Theme.P.Text;
                    _view.AppendText(line + "\r\n");
                }
            }
            _view.Select(0, 0);
            if (_keyword.Length > 0) HighlightAndScroll(_keyword);
        }

        // 把命中的关键字标黄，并滚到第一处，省得自己翻
        void HighlightAndScroll(string kw)
        {
            int first = -1, at = 0;
            while (true)
            {
                int i = _view.Text.IndexOf(kw, at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                _view.Select(i, kw.Length);
                _view.SelectionBackColor = Color.FromArgb(255, 232, 130);
                _view.SelectionColor = Color.Black;
                if (first < 0) first = i;
                at = i + kw.Length;
            }
            if (first >= 0)
            {
                _view.Select(first, kw.Length);
                _view.ScrollToCaret();
            }
            else _view.Select(0, 0);
        }

        // 全部说明：{ 分类标题, 正文 }；正文用 ## 标子标题、· 标条目
        public static readonly string[][] Sections = new string[][]
        {
            new string[] { "界面与操作目标", @"· 左侧：导航树（快速访问、收藏夹、此电脑、各磁盘、网络、控制面板、回收站），使用系统真实图标。
· 中间：左右两个独立窗格，各有后退/前进/向上/刷新、面包屑地址行、视图与分组，设置分别记忆。
· 顶部工具栏：复制、剪切、粘贴、删除、新建、重命名、压缩、解压、校验、对比、AI、系统、设置；右侧另有「分栏」「面板」布局开关与「本地 AI 文件助手」入口。
· 右侧功能面板：预览、搜索、对比、AI 对话、系统、工具，宽度可拖动，可用「面板」开关整个收起。
· 底部状态栏：当前路径、选中统计（含合计大小）、CPU、内存、磁盘、时钟。
## 操作目标：先看清，再动手
· 底部状态栏最左常显「目标：左窗格 · 当前路径 ⇄」，点这行字即可在左右窗格之间切换操作目标。
· 活动窗格有三重标记：顶部 4px 强调色细条、导航行右端「◀ 当前（左/右）」、非活动窗格地址栏与列表底色略暗。
· 把鼠标停在复制/剪切/粘贴/删除/新建/重命名/压缩/解压/校验/对比任一按钮上，提示末行会写「→ 作用在左窗格：D:\…」。
· 菜单栏里的同名命令，以及左侧导航点选后的落点，都作用于同一个当前窗格。" },

            new string[] { "窗格与导航", @"## 路径面包屑
· 地址行把当前路径拆成一段段（D: › MyApp › AFM-EST文件管理器 › src），当前段加粗。
· 点段名＝直接跳到该级目录。· 点段名右侧的 ▾＝下拉列出该段下辖的全部子文件夹（自然排序）；根段 D: ▾ 与「此电脑」列出所有盘符（带卷标）。
· 窗格窄、放不下时，前面几级自动折成「…」，点「…」仍能选被折掉的上级。
· 最右「编辑」按钮、Ctrl+L、F4、或直接点地址栏空白处＝切换成可输入的地址框；回车跳转，Esc 收回，失去焦点自动变回面包屑。
## 大目录加载
· 几万项的目录不再一次性画完：先显示前 800 行（约 0.15 秒就能点选、滚动），其余每 15 ms 补 250 行，状态栏显示「正在加载 3600 / 20200 …（17%）」。
· 续填期间可以正常操作；切到别的目录会自动放弃本次续填。排序、分组、计数、预览都按完整清单算。
## 前进与后退
· 后退 Alt+←，前进 Alt+→，向上 Alt+↑ 或 Backspace，刷新 F5。
· 每个窗格有独立的历史记录，互不影响。
## 左侧导航树
· 单击节点＝当前窗格跳转并展开；再单击同一节点＝折叠；点节点前的 +/− 只展开或折叠、不跳转；双击＝展开。
· 进入任意目录后，导航自动展开到该层并竖直居中选中；若某层无权限或被隐藏过滤，停在能到达的最深层。
· 在另一侧窗格点一下，会把该窗格切成当前操作窗格，导航随即跟随它。
· 「导航」标题右侧的刷新按钮＝右键菜单「刷新导航」：重建整棵树，保留各节点展开状态与当前选中。
· 导航树会跟着窗格里的操作实时更新：新建、重命名、删除、粘贴、复制/移动完成后，当前目录对应的节点立刻重建；已收起但读过的节点也会更新，展开时不会看到旧内容。
· 横向滚动条只在程序启动后第一次定位时归左（先看到根目录那一层）；之后你拖到哪就停在哪，程序不再改它。
· 把窗格里的文件/文件夹拖到导航树的某个文件夹上松手：弹出「复制到…（默认）/ 移动到…」让你选，复制与移动走本程序自己的文件操作；按住 Shift 直接移动，按住 Ctrl 直接复制。
· 反过来也能拖：把导航树里的文件夹拖到左右窗格的目标文件夹上松手，同样先问「复制到此处 / 移动到此处」，Shift 直接移动、Ctrl 直接复制。盘符根（E: 这种）不给拖，避免误操作整个盘；把文件夹拖进它自己或它的子目录会被拦下并提示。
· 右键菜单：在左窗格打开、在右窗格打开、在新窗口打开、复制到…（选任意磁盘根或文件夹）、移动到…、复制路径、属性、添加到收藏夹（或从收藏夹移除）、清空回收站（回收站节点）、弹出此磁盘（U 盘等可移动盘）、展开/折叠、刷新导航。
· 「复制到…/移动到…」弹的是本程序自己的目标选择框：左边树可逐级展开任意磁盘与文件夹，上面一条路径框可直接粘贴路径，还能就地新建文件夹；整盘复制/移动会被拒绝（请选盘里的具体文件夹）。
## 设备与特殊位置
· 插拔 U 盘、移动硬盘、光盘后，导航与两窗格的盘符下拉自动更新；停在被拔掉磁盘上的窗格自动退回「此电脑」。
· 弹出 U 盘：右键导航里的盘符（或窗格里「此电脑」下的盘符）选「弹出此磁盘」，确认后按系统卷控制流程锁定—卸下—弹出。点下后状态栏先显示「正在弹出 X: …」，成功后显示「已弹出 X:（可以安全拔出了）」并弹确认框，这条提示保留约 10 秒不会被状态刷新盖掉；同时立刻重建导航树并刷新两窗格的盘符列表（停在该盘的窗格退回「此电脑」），0.9 秒后再补刷一次确保盘符消失。盘上还有文件被占用时系统会拒绝锁定，程序会直接告诉你「有文件被占用、请关掉相关程序再试」，而不是只报一句失败。
· 网络、控制面板、回收站为只读浏览：能打开条目（回收站可还原），复制、粘贴、删除、重命名会被拦截。" },

            new string[] { "选择与文件操作", @"## 常用按键
· 全选 Ctrl+A，反向选择 Ctrl+I，复制 Ctrl+C，剪切 Ctrl+X，粘贴 Ctrl+V。
· 重命名 F2，新建文件夹 Ctrl+Shift+N，属性 Alt+Enter，打开 Enter。
· 「菜单 - 文件 - 属性」和资源管理器一样弹系统属性表：选中一项就显示该项，没选中就显示当前文件夹（等于在空白处按 Alt+Enter）；同时选中多项时系统表给不了合计，这里给一份「项数 / 合计大小 / 所在位置 / 前几项名单」。
· 删除 Delete（进回收站），永久删除 Shift+Delete；删除前是否确认可在「设置」里关掉。
## 右键菜单（窗格内）
· 打开、打开方式…、用记事本打开、预览、打开所在的位置、属性。
· 剪切 / 复制 / 粘贴 / 删除 / 永久删除 / 重命名 / 新建（文件夹、文件）。
· 压缩为 ZIP…、解压到…、文件校验 (MD5/SHA)、对比选中文件、AI 分析选中内容。
· 发送到（桌面快捷方式等）、固定到“开始”、复制路径、复制文件名、复制到文件夹…、移动到文件夹…、解除文件占用…。
· 撤销 Ctrl+Z：重命名改回原名、新建的删掉（里面已有东西就不删）、复制删掉本次写入的副本（改过的不动）、移动移回原位、删除到回收站的从回收站找回；编辑菜单和空白处右键都有「撤销」，会写出将要撤销什么。
· 固定到“开始”：会在开始菜单 Programs 下放一个快捷方式，开始菜单「所有应用」里立刻能搜到；Win11 已没有“一键固定”的系统接口（资源管理器的同名右键项也被移除了），所以再点一次右键「固定到开始」即可上磁贴；Win10 会先尝试系统动词。
· 空白处右键另有：撤销、刷新、粘贴、新建、在此打开终端 (CMD)、在此打开 PowerShell、打开回收站、选择列…。
## 拖放
· 两个窗格之间、窗格与导航树之间、与资源管理器之间都可以拖拽；落点窗格会先被设为当前操作窗格。
· 拖到导航树的文件夹上松手，先问「复制 / 移动」再执行；Shift 直接移动，Ctrl 直接复制。
· 拖到右侧「搜索」标签，会自动填好搜索条件并直接开搜。
## 压缩与校验
· ZIP 压缩与解压内置；RAR / 7Z 的清单查看与解压需要本机已装 7-Zip（自动查找常见安装位置与 PATH）。
· 文件校验计算 MD5 与 SHA-256，支持一次多个文件（文件夹会展开其下文件），结果可一键复制。
## 出问题时
· 复制/移动/删除报“文件被占用”：右键「解除文件占用…」，列出占用进程，结束进程后重试。
· 源文件读不了、目标盘满、权限不足时，程序会跳过该文件并说明原因，不会把整批操作判为失败。" },

            new string[] { "搜索", @"· 右侧「搜索」标签：目录、名称包含、类型、包含内容，点「开始搜索」；可随时「停止」，完成后可「导出」为 CSV / HTML。
· 搜索是递归的，包含所有子目录；隐藏与系统文件是否参与，跟随「显示隐藏文件」设置。
· 名称支持 * 与 ? 通配符，留空表示不限。
· 从窗格把文件或文件夹拖到「搜索」标签会自动填条件并开搜：单个文件填文件名、文件夹填所在目录、多个同扩展名文件按 *.扩展名。
· 搜索在后台线程进行，界面不卡；状态行显示已找到数量、已扫描文件数与用时。" },

            new string[] { "预览", @"## 支持的格式
· 文本：自动识别 UTF-8 / GBK / UTF-16，超过 600 KB 只显示前一段并提示。
· 图片：适应窗口或原始大小显示；原始尺寸超出容器时同时出现横向与纵向滚动条，滚轮上下滚动、Shift+滚轮横向滚动。
· 二进制：十六进制视图（前 8 KB）。
· 压缩包：列出条目与大小，双击条目可解压到临时目录并用默认程序打开。
· Office：Word / Excel / PowerPoint 调用本机 Office 或 WPS 只读解析（不修改原文件）；没有 Office/WPS 时给出提示。
· PDF：显示页数、页面尺寸、生成工具等信息并渲染首页；加密 PDF 会提示需要密码。
## 自动换行
· 预览工具栏「原始大小」后面是「自动换行」图标按钮：图标为灰色折行符号＝未换行，变成蓝底白符号＝已换行，一眼能看出按下与否。
· 对文本、Markdown、十六进制、Word/PPT 等文字类预览生效；图片、音视频、PDF 页面这类不走文字，按钮变灰。
· 选择会写进配置（previewWrap），下次预览自动沿用，不用每次再点。
## 音视频
· 进入预览默认不播放，必须手动点播放才开始，避免一选文件就出声。
· 音频：支持播放 / 暂停与进度显示；同目录有同名 .lrc 歌词文件时，会跟随播放进度高亮当前行。
· 同目录存在多个音视频文件时，可按文件列表顺序连续播放。
· 预览工具栏：打开（用系统默认程序）、复制路径、刷新；音频/视频打不开时可「用系统播放器打开」。" },

            new string[] { "对比", @"· 「对比」标签分「文本对比」与「文件夹对比」两种模式。
· 文本对比：选两个文件，逐行标出新增、删除与相同；可选「忽略大小写」「忽略空白」「仅显示差异」；超过 8 MB 只比较前段并提示。
· 文件夹对比：选两个文件夹，列出只在左、只在右、两边都有但内容不同的文件，并统计差异数量。
· 「导出报告」把比较结果存成文本文件。
· 工具栏「对比」按钮、窗格右键「对比选中文件」会把当前选中文件直接送进来；AI 对话的「对比文件」模板则让模型给出结论级差异说明。" },

            new string[] { "辅助工具", @"位置：右侧「工具」标签；菜单「工具」里每一项都会直接跳到对应子标签。
## 待处理列表
· 顶部按钮：加入选中、添加文件、添加文件夹、移除、清空。
· 同一个文件不会重复加入；一个都没加进去时会明确提示（已在列表里 / 路径无效），不会静默无反应。
## 批量重命名
· 支持查找替换、加前缀、加后缀、指定基础名，以及追加序号（起始值 + 位数）。
· 先点「预览」核对“原名 → 新名”对照表，再点「执行重命名」。
· 基础名留空则保留原名；勾选追加序号则按列表顺序编号。
## 编码转换
· 源编码可选自动检测（UTF-8、UTF-8 BOM、GBK/GB18030、UTF-16 LE、ANSI），目标编码 UTF-8（无 BOM / 有 BOM）、GBK、UTF-16 LE。
· 可保留 .bak 备份；只处理文本文件，二进制会被跳过。
## 图片转换
· 目标格式 PNG / JPEG / BMP / GIF / TIFF，JPEG 质量可选，最大边长可等比缩小（原始尺寸、3840、2560、1920、1280、800）。
· 输出目录留空则生成在源文件旁，文件名 <原名>_converted。
## 音视频转换
· 依赖本机 ffmpeg：放在 C:\ffmpeg\bin\ffmpeg.exe 或程序目录都能自动找到；面板底部显示是否就绪与版本。
· 视频目标：MP4 / MKV / MOV / AVI / WEBM / FLV / GIF 动图；音频目标：MP3 / M4A / AAC / WAV / FLAC / OGG。
· 画质：原样复制（不重编码，最快）/ 高质量 / 标准 / 小体积；选音频目标时分辨率自动置灰并提示“只保留声音”。
· 输出目录留空则存到源文件旁边，同名文件会先询问。
· 转换失败先用容错模式自动重试一次；两次都失败会逐条给出中文原因（音轨损坏、缺 moov、磁盘空间不足、文件被占用、缺编码器、容器不支持、没有音视频轨等），完整日志写入数据目录的 afm-est.log。
· 若源文件本身音轨损坏（常见表现：多个不同歌名的文件大小与 MD5 完全一样），任何工具都救不回来，换一份源文件。
## 文件校验 / 合并与分割
· 文件校验：对列表内文件批量算 MD5 与 SHA-256，结果可复制。
· 合并：按列表顺序拼成一个文件；分割：按“每份 MB”切分片到同一目录。" },

            new string[] { "AI 对话", @"## 配置
· 对话区右上「AI 配置」：填服务地址、模型、API Key。Ollama 默认 http://127.0.0.1:11434/v1，llama.cpp 为 http://127.0.0.1:8080/v1，LM Studio 为 http://127.0.0.1:1234/v1，也可用任意 OpenAI 兼容在线服务。
· 「按本机配置自动设置」：读取本机 CPU 核心数、内存、是否本地服务、模型规模与是否思考型，自动给出温度、max tokens、超时与上下文的建议值，并逐条列出取值理由，可一键填入。
· 可调项：温度、max tokens、超时秒数、是否流式输出。
## 模型管理
· 「模型管理」里「刷新列表」读取本机已安装模型，「拉取」下载新模型，「删除」卸载，列表显示每个模型的体积。
· 对话区顶部下拉可直接切换模型；换完点「刷新列表」确保列表是最新的。
## 上下文与图片
· 在窗格里选中文件后点「添加当前选中」（或窗格右键「AI 分析选中内容」）把文件加入上下文，「清除」清空。
· 附带的图片会随消息一起发送；模型能不能读图由程序向服务端查询该模型的能力决定，不支持时会提示本机已安装的视觉模型（候选来自实际列表），不会写死模型名。
· 如果回答里说“没收到图像数据”，说明当前模型是纯文本模型，换用视觉模型即可。
## 直接干活（把指令写在输入框）
· 写“把 D:\Music\落日微醺 里的 *.m4a 转成 MP3”，程序会先说清：哪个目录、匹配多少个文件、输出到哪，确认后直接调 ffmpeg 转换，结果写回对话区。
· 搜索：写“搜索本机所有 *.m4a”“查找 D:\Music 里的 mp4”“列出当前文件夹的 lrc 文件”，程序直接扫盘给出命中列表（默认含子文件夹），前 20 条写在对话区，完整列表存到 AFM-EST-data\搜索结果.txt，并把第 1 个命中在左窗格定位（跳到该目录并选中文件）。
· 对比：写“对比 D:\a.txt 和 D:\b.txt”“对比 D:\A 和 D:\B”，对话区给一句差异摘要（行数 / 大小 / 仅左有 / 仅右有），同时在右侧「对比」栏打开完整对照（文本逐行高亮、文件夹逐项列出，可导出报告）。
· 重复校验：写“校验 D:\Music\雷鬼版 里重复的歌曲，并列出来”，程序直接扫这个目录（默认含子文件夹），先按大小分组、同大小的再比 首 512KB + 尾 512KB 内容指纹，给出「内容完全相同」的分组和「同名/只差 (1)、- 副本，但内容不同」的版本列表，前 5 组写在对话区、完整清单存到 AFM-EST-data\重复歌曲.txt（说“重复的文件”则查全部文件，存 重复文件.txt），并在左窗格定位第一份。只读，不删文件。
· 能识别的指令：上述重复校验；音视频转格式（MP3、M4A、AAC、WAV、FLAC、OGG、MP4、MKV、MOV、AVI、WEBM、FLV、GIF）；“把某目录的图片转成 PNG / JPEG / BMP / GIF / TIFF”；“把某目录压缩为 ZIP”；“算某目录文件的 MD5”。
· 区域识别：句子里说“左窗格 / 右窗格 / 导航栏”就只在那块区域上做（导航栏用的是当前选中的文件夹），不说就按当前窗格；对话区会写明这次按哪个区域、哪个路径执行。
· 文件类型统计：写“左窗格不同类型文件各有多少个”“这个文件夹有多少 m4a、多少 mp3”，程序扫这个窗格（说“右窗格”就换右边），按扩展名给出个数与占用大小，完整结果存到 AFM-EST-data\文件类型统计.txt。
· 歌单统计：写“列一下歌名相同但不同人唱的歌”“每位歌手有几首歌”，程序读 MP3（ID3）、M4A/MP4（©nam/©ART）、FLAC（Vorbis）标签，读不到就按“歌手 - 歌名”拆文件名。
· 问“你能做什么 / 有哪些命令”时，直接给上面这份清单，不去麻烦模型，也不会出现 Linux 的 ls、rm 之类用不上的命令。
## 模型看不懂的说法
· 规则没接住的句子，程序会先让本机模型把它翻成一条结构化操作（搜索 / 重复校验 / 歌单 / 统计 / 对比 / 转格式 / 压缩 / 哈希），再由程序自己执行——模型只负责“听懂”，读盘和干活都在本机完成。
· 模型返回的 JSON 不合法（路径写成 D:\Music\ 结尾反斜杠、夹带解释文字等）会自动修补并重问一次；还不行就按原话里的路径和关键词自己判一条，不会掉回“我看不到你的磁盘”这类回答。
· 模型没配置或连不上时，这条路照样能用（走本地判定）。
· 路径写完整（D:\Music\落日微醺），或用“当前文件夹”指当前窗格目录；说“包含子文件夹”会连子目录一起处理。
· 识别不出来就照旧交给模型回答，不会动文件；这类操作不经模型，本地模型没配好也能用。
· 输出规则与「工具 - 音视频转换」一致：落在源文件旁、同名先询问覆盖或跳过；图片输出为 原名_converted.新扩展名。
## 使用
· 模板：自由提问、解析文件、对比文件、代码审查、内容摘要、提取要点 / TODO；选「对比文件」却只附了 1 个文件时会先确认。
· 发送后可随时「停止」；「清空对话」重开一轮。
· 回答按 Markdown 排版显示：标题、列表、代码块、表格按列对齐、分隔线。" },

            new string[] { "系统信息", @"· 「系统」标签显示 CPU、内存、磁盘、GPU、网络与常用系统参数，「刷新」重新采集。
· 「复制系统摘要」把当前信息整理成文本放进剪贴板，便于贴给别人看。
· 菜单「系统」下：系统信息面板、打开终端（定位到当前窗格目录）、打开数据目录、复制系统摘要。
· 状态栏持续显示：当前路径、选中统计与合计大小、CPU、内存、磁盘与时钟。" },

            new string[] { "视图与主题", @"· 视图模式：大图标 Ctrl+Shift+1、详细信息 Ctrl+Shift+2、列表 Ctrl+Shift+3、缩略图 Ctrl+Shift+4、平铺 Ctrl+Shift+5；每个窗格各自记忆。
· 分组：无、按类型、按修改日期、按大小。
· 显示隐藏文件 Ctrl+H（两个窗格同步切换）。
· 列：拖动列宽、右键表头勾选要显示的列，「恢复默认列」还原。
· 布局：显示导航窗格、显示第二窗格 Ctrl+2、显示功能面板 Ctrl+3；工具栏右上「分栏」「面板」两个开关同效。
· 主题：浅色（Explorer 风格）/ 深色，切换立即生效并记住。
· 合计大小：选中文件夹或磁盘后，该行“大小”列显示其下全部文件合计，状态栏同步显示；结果缓存 60 秒。" },

            new string[] { "快捷键一览", @"## 选择与文件
· Ctrl+A 全选  ·  Ctrl+I 反向选择
· Ctrl+C 复制  ·  Ctrl+X 剪切  ·  Ctrl+V 粘贴
· Ctrl+Z 撤销（重命名 / 新建 / 复制 / 移动 / 删除到回收站，可连续退 40 步）
· F2 重命名  ·  Delete 删除到回收站  ·  Shift+Delete 永久删除
· Ctrl+Shift+N 新建文件夹  ·  Alt+Enter 属性  ·  Enter 打开
## 浏览
· Alt+← 后退  ·  Alt+→ 前进  ·  Alt+↑ / Backspace 向上
· F5 刷新（窗格与导航）  ·  Ctrl+L / F4 编辑地址栏  ·  Esc 退出地址编辑
## 视图与布局
· Ctrl+Shift+1…5 大图标 / 详细信息 / 列表 / 缩略图 / 平铺
· Ctrl+H 显示隐藏文件  ·  Ctrl+2 第二窗格  ·  Ctrl+3 功能面板
## 其它
· F1 打开本说明  ·  说明窗口内 Ctrl+F 跳到查找框、Esc 关闭
· 视频/音频预览中空格＝播放/暂停" },

            new string[] { "设置与数据文件", @"· 菜单「工具」→「设置…」：界面主题、列表字号、删除前确认、记住上次路径、显示隐藏文件、打开数据目录、重置收藏夹；「AI」页可直接进入 AI 配置与模型管理。
· 所有设置保存在程序目录下的 AFM-EST-data\config.json：两个窗格的路径、主题、视图与分组、排序与列宽列显隐、导航/第二窗格/功能面板的显隐与宽度、上次停留的标签页、窗口位置大小、收藏夹与最近路径、字号、删除确认、AI 全部配置。删掉该文件即恢复默认。
· 运行日志在同一目录的 afm-est.log，记录异常与关键动作；反馈问题时把这份日志一起发过来最快。日志里还有启动分段耗时（图标缓存 / 导航树 / 首屏）和「界面线程阻塞约 X 秒」的记录，遇到卡顿、未响应时看这两行就能定位。
· 数据目录只放程序自己的东西，没有你的文件：config.json（设置）、afm-est.log（日志）、各类诊断与统计产物（搜索结果.txt、重复歌曲.txt、同名不同歌手.txt、歌单.txt、文件类型统计.txt 等）、以及异常中断时残留的临时文件。
· 清理：菜单「工具」→「数据目录 / 清理…」先列出占用大小，确认后只删日志、诊断产物和临时文件，设置与收藏、历史都保留；也可以自己手动删 AFM-EST-data 里除 config.json 外的文件，效果一样。
· 绿色单文件：不写注册表、不装服务、不需要安装运行时（.NET Framework 4.8 为 Windows 自带），拷走 exe 即可运行。" },

            new string[] { "命令行开关（进阶）", @"用于自检与排查，正常使用不需要。所有结果都写到 AFM-EST-data 下的 txt 文件。
· --selftest 基础功能自检（文件复制/移动/删除、搜索语法、配置读写等）
· --crtest 面包屑自检  ·  --toolstest 工具页六个子标签自检
· --navtest ""路径"" 模拟点导航“+”，验证一次点击就展开  ·  --navsync ""路径1|路径2"" 导航是否精确跟随窗格
· --navez ""有东西的文件夹"" 核对导航节点新功能：右键菜单是否有复制到/移动到、能不能拖出、盘符根是否拒绝拖出、拖放落地是否真的复制成功、拖进自己内部是否被拦
· --ejectui 核对“弹出磁盘”的提示与刷新（不真弹）：成功提示是否立刻可见、再刷状态栏后是否仍保留、拔盘刷新链路是否跑通
· --undotest 撤销自检：真做重命名/新建/复制/移动/删除，再逐个 Ctrl+Z 核对是否复原
· --bigdir ""大目录"" 量第一批可见耗时与全部画完耗时  ·  --pintest ""路径"" 真建一次开始菜单快捷方式并清理
· --scrollkeep 视口保持自检（3000 项目录滚到中段选中一行再刷新）  ·  --navjump 导航点击稳定性自检（树是否自己滚动/换节点）
· --navnewtest 新建文件夹后导航是否立刻出现（含快速访问/收藏夹/此电脑同名镜像节点）  ·  --previewstay ""目录"" 外部新增文件时正在看的预览是否稳定不重建
· --emptytest 回收站：只读统计项数/体积 + 进度窗截图（不删）  ·  --emptyreal 真清一次并每 5 秒采样进度
· --dctest 深度清理逻辑自检（临时目录模拟回收站，不碰真实数据）  ·  --updatetest 只读远端版本号并核对标题/关于里的版本
· 启动耗时看日志里的 [启动] 界面就绪 总计 N ms（本机约 0.5 秒），超过 1.5 秒会另记一条警告
· --mediaerr ""文件"" 分析某个音视频为何转换失败  ·  --convbad ""文件"" 在转换面板里跑一遍并把失败提示留在屏幕上
· --preview ""文件"" 直接预览某文件  ·  --diff、--ai-test、--ask、--sysinfo 等其余开关见 README
· 例：AFM-EST.exe --mediaerr ""D:\Music\a.m4a""，完成后看 AFM-EST-data\mediaerr.txt" },

            new string[] { "常见问题", @"## 让模型解读图片，它却回答“没收到图像数据”
· 当前模型是纯文本模型。程序会提示本机已安装的视觉模型，换一个再问即可；提示里的候选来自本机实际模型列表，不会写死某个名字。
## 音视频转换失败，提示 Prediction is not allowed in AAC-LC
· 这是源文件音轨损坏（常见于同一份坏文件被复制成多个歌名）。程序已自动容错重试并给出中文原因；换一份正常源文件重转即可。
## 视频/音频预览黑屏或没声音
· 先确认本机解码器可用；仍不行点「用系统播放器打开」。音视频预览默认不播放，需手动点播放。
## 导航树点 + 要连点两次才展开
· 该问题已修（展开前先备好子目录并开启双缓冲）。若仍偶发，点「导航」右侧刷新按钮重建树。
## 窗格里看不到某些文件
· 检查 Ctrl+H 是否显示隐藏文件；系统文件与隐藏文件默认不显示。
## 界面元素错位或字号太大
· 设置里调「列表字号」，或用「面板」开关收起右侧面板给窗格腾位置。" }
        };

        public const string HelpText = "见 HelpForm.Sections（按分类维护）。";
    }

    public class AboutForm : Form
    {
        public AboutForm()
        {
            Text = "关于 AFM-EST";
            ClientSize = new Size(520, 340);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            var title = new Label { Text = AppInfo.Title, Left = 24, Top = 22, Width = 460, Height = 30, Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold) };
            var sub = new Label { Text = "C# 双窗格文件管理器 · 本地 AI 增强版", Left = 26, Top = 58, Width = 460, Height = 22, ForeColor = Theme.P.SubtleText };
            var info = new Label
            {
                Left = 26, Top = 96, Width = 470, Height = 190,
                Text = "版本：v" + AppInfo.Version + "（构建 " + AppInfo.BuildDate + "）\n运行时：.NET Framework 4.8（Windows 自带，无需安装）\n界面：WinForms 原生控件，单文件绿色运行\n仓库：" + AppInfo.RepoUrl + "\n\n" +
                       "功能：双窗格浏览、预览、搜索、文本/文件夹对比、压缩解压、\n哈希校验、批量重命名、编码与图片转换、文件合并、\n本地 AI 对话（Ollama / llama.cpp / OpenAI 兼容）、模型管理、系统信息。\n\n" +
                       "数据目录：" + AppPaths.DataDir
            };
            var btnUpdate = new Button { Text = "检查更新…", Left = 296, Top = 292, Width = 96, Height = 30 };
            btnUpdate.Click += delegate { using (var f = new UpdateForm(true)) f.ShowDialog(this); };
            var close = new Button { Text = "关闭", Left = 400, Top = 292, Width = 90, Height = 30, DialogResult = DialogResult.OK };
            Controls.AddRange(new Control[] { title, sub, info, btnUpdate, close });
            AcceptButton = close;
            Theme.Apply(this);
        }
    }

    // 文件被占用：列出占用进程，可结束它们以解除锁定
    public class FileLockDialog : Form
    {
        readonly string[] _paths;
        readonly ListView _list;

        public FileLockDialog(string[] paths)
        {
            _paths = paths ?? new string[0];
            Text = "解除文件占用";
            ClientSize = new Size(600, 380);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            var tip = new Label
            {
                Dock = DockStyle.Top,
                Height = 54,
                Padding = new Padding(14, 10, 14, 0),
                Text = "以下文件正在被其他程序占用，复制/移动/删除前需要先解除锁定。\r\n结束进程会丢失该程序未保存的内容，请先确认。"
            };

            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, BorderStyle = BorderStyle.FixedSingle };
            _list.Columns.Add("进程", 300);
            _list.Columns.Add("PID", 80, HorizontalAlignment.Right);
            _list.Columns.Add("路径", 420);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(12, 8, 12, 8) };
            var btnKill = new Button { Text = "结束选中进程并解除", Dock = DockStyle.Right, Width = 160 };
            btnKill.Click += delegate { DoKill(); };
            var btnRetry = new Button { Text = "仅重试检测", Dock = DockStyle.Right, Width = 120 };
            btnRetry.Click += delegate { Reload(); };
            var btnClose = new Button { Text = "关闭", Dock = DockStyle.Right, Width = 80, DialogResult = DialogResult.Cancel };
            bar.Controls.Add(btnClose);
            bar.Controls.Add(btnRetry);
            bar.Controls.Add(btnKill);

            Controls.Add(_list);
            Controls.Add(bar);
            Controls.Add(tip);
            Theme.Apply(this);
            Reload();
        }

        void Reload()
        {
            _list.Items.Clear();
            var holders = FileLock.Who(_paths);
            if (holders.Count == 0)
            {
                _list.Items.Add(new ListViewItem(new[] { "（未检测到占用进程，可能已被释放）", "", "" }));
                return;
            }
            foreach (var h in holders)
            {
                var it = new ListViewItem(new[] { h.Name, h.Pid.ToString(), h.Path });
                it.Tag = h;
                _list.Items.Add(it);
            }
        }

        void DoKill()
        {
            var chosen = new List<FileLock.Holder>();
            foreach (ListViewItem it in _list.SelectedItems)
            {
                var h = it.Tag as FileLock.Holder;
                if (h != null) chosen.Add(h);
            }
            if (chosen.Count == 0) { Msg.Info("请先在列表中选择要结束的进程。"); return; }
            if (!Msg.Confirm("确定结束选中的 " + chosen.Count + " 个进程？未保存的内容会丢失。")) return;
            int n = FileLock.Kill(chosen);
            Log.Info("手动解除占用：结束进程 " + n + " 个");
            System.Threading.Thread.Sleep(300);
            Reload();
            if (n > 0) Msg.Info("已结束 " + n + " 个进程，文件锁定应已解除。");
        }
    }
}
