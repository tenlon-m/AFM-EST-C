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

    public class HelpForm : Form
    {
        public HelpForm()
        {
            Text = "操作说明 - AFM-EST";
            ClientSize = new Size(760, 620);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9f);
            var rtb = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Microsoft YaHei UI", 9.5f) };
            rtb.Text = HelpText;
            rtb.SelectAll();
            rtb.SelectionFont = new Font("Microsoft YaHei UI", 9.5f);
            rtb.Select(0, 0);
            Controls.Add(rtb);
            Theme.Apply(this);
        }

        public const string HelpText =
@"AFM-EST 文件管理器 · C# 版

一、界面
· 左侧导航树：快速访问、此电脑、收藏夹，点击即可让当前窗格跳转。
· 左右双窗格：各自独立的地址栏、历史记录与视图设置，可互相拖拽文件。
· 中间工具栏：复制、剪切、粘贴、删除、新建、压缩、解压、校验、对比、AI、系统。
· 右侧功能面板：预览、搜索、对比、AI 对话、系统信息、辅助工具。

二、导航
· 地址栏输入路径回车；下拉可选择历史路径与收藏。
· Alt+← 后退，Alt+→ 前进，Backspace 向上，F5 刷新。
· Ctrl+L 聚焦地址栏。

三、文件操作
· Ctrl+C / Ctrl+X / Ctrl+V 复制、剪切、粘贴。
· Delete 删除到回收站，Shift+Delete 永久删除。
· F2 重命名，Ctrl+Shift+N 新建文件夹，Alt+Enter 属性。
· 右键菜单：打开方式、预览、压缩、解压、校验、对比、AI 分析、发送到另一窗格。

四、视图
· Ctrl+1 大图标，Ctrl+2 详细信息，Ctrl+3 列表，Ctrl+4 缩略图，Ctrl+5 平铺。
· 可切换分组：按类型、按日期、按大小。
· Ctrl+H 显示/隐藏隐藏文件。

五、预览与对比
· 选中文件即自动在预览标签显示（文本、图片、十六进制、压缩包清单）。
· 对比标签可选择两个文件做逐行差异，或选择两个文件夹做目录差异。

六、AI 助手
· 工具 → AI 配置：选择 Ollama / llama.cpp / LM Studio / 在线服务，填写 Base URL 与模型。
· 模型管理：获取模型列表、拉取（Ollama）、删除、显示大小。
· AI 对话：勾选或选中文件后发送，可对单个或多个文件做解析、对比、审查、摘要。

七、系统信息
· 显示 CPU、内存、磁盘、GPU、网络与常用系统参数，状态栏实时刷新。
";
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

            var title = new Label { Text = "AFM-EST 文件管理器", Left = 24, Top = 22, Width = 460, Height = 30, Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold) };
            var sub = new Label { Text = "C# 双窗格文件管理器 · 本地 AI 增强版", Left = 26, Top = 58, Width = 460, Height = 22, ForeColor = Theme.P.SubtleText };
            var info = new Label
            {
                Left = 26, Top = 96, Width = 470, Height = 170,
                Text = "版本：1.0.0\n运行时：.NET Framework 4.8（Windows 自带，无需安装）\n界面：WinForms 原生控件，单文件绿色运行\n\n" +
                       "功能：双窗格浏览、预览、搜索、文本/文件夹对比、压缩解压、\n哈希校验、批量重命名、编码与图片转换、文件合并、\n本地 AI 对话（Ollama / llama.cpp / OpenAI 兼容）、模型管理、系统信息。\n\n" +
                       "数据目录：" + AppPaths.DataDir
            };
            var close = new Button { Text = "关闭", Left = 400, Top = 288, Width = 90, Height = 30, DialogResult = DialogResult.OK };
            Controls.AddRange(new Control[] { title, sub, info, close });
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
