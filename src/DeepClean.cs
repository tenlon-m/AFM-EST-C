using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 深度清理回收站：绕过 shell 直接删 $RECYCLE.BIN\&lt;SID&gt; 里的内容。
    /// shell 的 SHEmptyRecycleBin 在回收站项数很大或存在损坏项时会极慢甚至删不动，
    /// 这条路先 takeown + icacls 取得权限，再逐个删，能给出真实进度。
    /// 必须管理员权限（由主程序用 runas 拉起自己 --deepclean）。
    /// </summary>
    public static class DeepClean
    {
        public static string ReportPath
        {
            get { return Path.Combine(AppPaths.DataDir, "deepclean.txt"); }
        }

        public static bool IsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string CurrentSid()
        {
            try { using (var id = WindowsIdentity.GetCurrent()) return id.User.Value; }
            catch { return ""; }
        }

        /// <summary>当前用户在各固定/可移动盘上的回收站目录（存在的才返回）。</summary>
        public static List<string> BinDirs(out string sid)
        {
            var list = new List<string>();
            sid = CurrentSid();
            if (string.IsNullOrEmpty(sid)) return list;
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                        if (!d.IsReady) continue;
                        string p = Path.Combine(d.RootDirectory.FullName, "$RECYCLE.BIN", sid);
                        if (Directory.Exists(p)) list.Add(p);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        /// <summary>目录里的条目数（只数 $R* 与其它非 $I 项，用于给确认框一个量级）。</summary>
        public static int CountEntries(string dir)
        {
            int n = 0;
            try
            {
                foreach (var f in Directory.EnumerateFileSystemEntries(dir))
                {
                    string name = Path.GetFileName(f);
                    if (name.StartsWith("$I", StringComparison.OrdinalIgnoreCase)) continue;
                    n++;
                }
            }
            catch { }
            return n;
        }

        static void RunTool(string exe, string args, StringBuilder log)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(600000);
                    if (log != null)
                    {
                        if (!string.IsNullOrEmpty(o) && o.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0) log.AppendLine("  " + exe + ": " + o.Trim());
                        if (!string.IsNullOrEmpty(e)) log.AppendLine("  " + exe + " err: " + e.Trim());
                    }
                }
            }
            catch (Exception ex) { if (log != null) log.AppendLine("  " + exe + " 调用失败: " + ex.Message); }
        }

        /// <summary>取得某目录的所有权与完全控制（递归），失败也继续尝试删除。</summary>
        public static void TakeOwnership(string dir, StringBuilder log)
        {
            RunTool("takeown.exe", "/f \"" + dir + "\" /r /d y", log);
            RunTool("icacls.exe", "\"" + dir + "\" /grant *S-1-5-32-544:(OI)(CI)F /t /c /q", log);
            RunTool("attrib.exe", "-r -h -s \"" + dir + "\\*\" /s /d", log);
        }

        /// <summary>删掉目录里的所有内容（保留目录本身），返回 [删除成功数, 失败数, 释放字节]。</summary>
        public static long[] PurgeDirectory(string dir, Action<string, long> progress, out List<string> failures, StringBuilder log)
        {
            failures = new List<string>();
            long ok = 0, failed = 0, freed = 0;
            if (!Directory.Exists(dir)) return new long[] { 0, 0, 0 };

            FileSystemInfo[] items;
            try { items = new DirectoryInfo(dir).GetFileSystemInfos(); }
            catch (Exception ex)
            {
                failures.Add(dir + "：无法枚举（" + ex.Message + "）");
                if (log != null) log.AppendLine("枚举失败 " + dir + ": " + ex.Message);
                return new long[] { 0, 0, 0 };
            }

            foreach (var it in items)
            {
                string name = it.Name;
                // $I 是记录文件，$R 才是数据；两个都删掉，但 $I 不计入“项”
                try
                {
                    long size = 0;
                    if (it is FileInfo) size = ((FileInfo)it).Length;
                    it.Attributes = FileAttributes.Normal;
                    if (it is DirectoryInfo) ((DirectoryInfo)it).Delete(true);
                    else ((FileInfo)it).Delete();
                    ok++;
                    freed += size;
                    if (progress != null) progress(name, ok);
                }
                catch (Exception ex)
                {
                    failed++;
                    if (failures.Count < 20) failures.Add(name + "：" + ex.Message);
                    if (log != null) log.AppendLine("删除失败 " + name + ": " + ex.Message);
                }
            }
            return new long[] { ok, failed, freed };
        }

        /// <summary>--deepclean 子进程入口：提权后跑界面 + 清理，最后写报告。</summary>
        public static int RunElevated(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string sid;
            var dirs = BinDirs(out sid);
            using (var f = new DeepCleanForm(dirs, sid))
            {
                Application.Run(f);
            }
            return 0;
        }
    }

    /// <summary>提权后的清理界面：当前盘、已处理项数、进度条、日志尾巴。</summary>
    public class DeepCleanForm : Form
    {
        readonly List<string> _dirs;
        readonly string _sid;
        Label _lblTitle, _lblNow, _lblCount;
        ThemeBar _bar;
        TextBox _log;
        System.Windows.Forms.Timer _timer;
        readonly object _lock = new object();
        bool _running = true;
        int _dirIndex;
        long _done, _failed, _freed;

        public DeepCleanForm(List<string> dirs, string sid)
        {
            _dirs = dirs ?? new List<string>();
            _sid = sid;
            Text = "深度清理回收站（管理员）";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(640, 330);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Theme.P.Window;
            ForeColor = Theme.P.Text;

            _lblTitle = new Label
            {
                Left = 16, Top = 14, Width = 608, Height = 22,
                Text = "正在绕过回收站直接删除（SID " + (_sid ?? "").Substring(Math.Max(0, (_sid ?? "").Length - 4)) + "…）"
            };
            _lblNow = new Label { Left = 16, Top = 40, Width = 608, Height = 20, Text = "准备中…", AutoEllipsis = true };
            _bar = new ThemeBar { Left = 16, Top = 66, Width = 608, Height = 18 };
            _lblCount = new Label { Left = 16, Top = 92, Width = 608, Height = 20, Text = "已删除 0 项" };
            _log = new TextBox
            {
                Left = 16, Top = 118, Width = 608, Height = 190,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.P.SurfaceAlt, ForeColor = Theme.P.Text, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9f)
            };
            Controls.Add(_lblTitle);
            Controls.Add(_lblNow);
            Controls.Add(_bar);
            Controls.Add(_lblCount);
            Controls.Add(_log);

            Shown += delegate { StartWork(); };
            FormClosing += delegate (object s, FormClosingEventArgs e) { if (_running) e.Cancel = true; };
        }

        void Append(string line)
        {
            if (_log == null || _log.IsDisposed) return;
            if (_log.TextLength > 60000) _log.Clear();
            _log.AppendText(line + "\r\n");
        }

        long TotalOk() { lock (_lock) { return _done; } }
        long TotalFailed() { lock (_lock) { return _failed; } }
        long TotalFreed() { lock (_lock) { return _freed; } }

        void StartWork()
        {
            _timer = new System.Windows.Forms.Timer { Interval = 200 };
            _timer.Tick += delegate
            {
                int i;
                lock (_lock) { i = _dirIndex; }
                if (i < _dirs.Count) _lblNow.Text = "正在清理 " + _dirs[i] + "（第 " + (i + 1) + "/" + _dirs.Count + " 个磁盘）";
                _bar.Pct = _dirs.Count == 0 ? 1 : Math.Min(1.0, (double)i / _dirs.Count);
                _lblCount.Text = "已删除 " + TotalOk().ToString("N0") + " 项 · 失败 " + TotalFailed().ToString("N0")
                    + " 项 · 释放 " + Fmt.Size(TotalFreed());
            };
            _timer.Start();
            var t = new System.Threading.Thread(Work);
            t.IsBackground = true;
            t.Start();
        }

        void Work()
        {
            var log = new StringBuilder();
            log.AppendLine("深度清理 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine("管理员：" + DeepClean.IsAdmin() + "  SID：" + _sid);
            if (!DeepClean.IsAdmin())
                log.AppendLine("没有管理员权限，只能尝试普通删除，多数项会被拒绝。");

            long totalOk = 0, totalFailed = 0, totalFreed = 0;
            for (int i = 0; i < _dirs.Count; i++)
            {
                bool stop;
                lock (_lock) { stop = !_running; _dirIndex = i; }
                if (stop) break;
                string dir = _dirs[i];
                Post("== " + dir);
                log.AppendLine("== " + dir);
                if (DeepClean.IsAdmin())
                {
                    Post("  取得所有权与权限…");
                    log.AppendLine("  执行 takeown / icacls / attrib");
                    DeepClean.TakeOwnership(dir, log);
                }
                var sw = Stopwatch.StartNew();
                List<string> failures;
                long[] r = DeepClean.PurgeDirectory(dir, delegate (string name, long n)
                {
                    lock (_lock) { _done = totalOk + n; }
                    if (n % 500 == 0) Post("  已删 " + n.ToString("N0") + " 项…");
                }, out failures, log);
                totalOk += r[0];
                totalFailed += r[1];
                totalFreed += r[2];
                log.AppendLine("  结果：成功 " + r[0] + "，失败 " + r[1] + "，用时 " + sw.ElapsedMilliseconds + " ms");
                foreach (var f in failures) log.AppendLine("    " + f);
                lock (_lock) { _done = totalOk; _failed = totalFailed; _freed = totalFreed; }
            }

            // 清完再顺手把每盘的回收站统计刷新一遍（有些系统需要重新读）
            long left = 0;
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    long it, by; RecycleBinTool.QueryDrive(d.Name, out it, out by);
                    if (it > 0) left += it;
                }
                catch { }
            }

            var rep = new StringBuilder();
            rep.AppendLine("深度清理回收站  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            rep.AppendLine("管理员：" + DeepClean.IsAdmin() + "   SID：" + _sid);
            rep.AppendLine();
            rep.Append(log.ToString());
            rep.AppendLine();
            rep.AppendLine("总计：删除 " + totalOk.ToString("N0") + " 项，失败 " + totalFailed.ToString("N0") + " 项，释放 " + Fmt.Size(totalFreed));
            rep.AppendLine("系统仍报告回收站有 " + left.ToString("N0") + " 项（若不为 0，说明这些项属于其他用户或系统账户）");
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                File.WriteAllText(DeepClean.ReportPath, rep.ToString(), Encoding.UTF8);
            }
            catch { }

            var summary = "深度清理完成：删除 " + totalOk.ToString("N0") + " 项，失败 " + totalFailed.ToString("N0") + " 项，释放 " + Fmt.Size(totalFreed)
                + (left > 0 ? "\n\n系统仍报告还有 " + left.ToString("N0") + " 项（可能属于其他用户账户）。" : "\n\n回收站已经清空。");

            try
            {
                BeginInvoke(new Action(delegate
                {
                    lock (_lock) { _running = false; _done = totalOk; _failed = totalFailed; _freed = totalFreed; }
                    if (_timer != null) _timer.Stop();
                    _bar.Pct = 1;
                    _lblTitle.Text = "深度清理完成";
                    _lblNow.Text = summary.Replace("\n\n", "  ");
                    Application.DoEvents();
                    MessageBox.Show(this, summary + "\n\n详细记录：" + DeepClean.ReportPath, "深度清理回收站", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                }));
            }
            catch { }
        }

        void Post(string line)
        {
            try { BeginInvoke(new Action(delegate { Append(line); })); } catch { }
        }
    }
}
