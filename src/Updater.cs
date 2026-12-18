using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>程序版本与发布信息（在线更新按 version.txt 比对）。</summary>
    public static class AppInfo
    {
        public const string Version = "1.1.1";
        public const string RepoOwner = "tenlon-m";
        public const string RepoName = "AFM-EST-C";
        public const string RepoUrl = "https://github.com/tenlon-m/AFM-EST-C";

        public static string Title { get { return "AFM-EST 文件管理器 v" + Version; } }

        public static string BuildDate
        {
            get
            {
                try { return File.GetLastWriteTime(Application.ExecutablePath).ToString("yyyy-MM-dd"); }
                catch { return "—"; }
            }
        }

        /// <summary>把 "1.2.3" 拆成数字数组比较；解析失败按 0 处理。</summary>
        public static int CompareVersion(string a, string b)
        {
            int[] x = Parse(a), y = Parse(b);
            int n = Math.Max(x.Length, y.Length);
            for (int i = 0; i < n; i++)
            {
                int p = i < x.Length ? x[i] : 0;
                int q = i < y.Length ? y[i] : 0;
                if (p != q) return p < q ? -1 : 1;
            }
            return 0;
        }

        static int[] Parse(string v)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(v)) return new int[0];
            var sb = new StringBuilder();
            foreach (char c in v.Trim().TrimStart('v', 'V'))
            {
                if (char.IsDigit(c)) sb.Append(c);
                else if (sb.Length > 0) { int n; if (int.TryParse(sb.ToString(), out n)) list.Add(n); sb.Length = 0; }
            }
            if (sb.Length > 0) { int n; if (int.TryParse(sb.ToString(), out n)) list.Add(n); }
            return list.ToArray();
        }
    }

    /// <summary>从 GitHub 拉取 version.txt / AFM-EST.exe，替换本地程序并重启。</summary>
    public static class Updater
    {
        public static string RawUrl(string path)
        {
            return "https://raw.githubusercontent.com/" + AppInfo.RepoOwner + "/" + AppInfo.RepoName + "/main/" + path;
        }

        /// <summary>备用地址（raw 域名偶尔 502，改用 github.com 的 raw 跳转）。</summary>
        static string MirrorUrl(string path)
        {
            return "https://github.com/" + AppInfo.RepoOwner + "/" + AppInfo.RepoName + "/raw/main/" + path;
        }

        static string Get(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "AFM-EST-Updater/" + AppInfo.Version;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }

        /// <summary>主地址 + 备用地址，各试 2 次（raw 域名偶发 502）。</summary>
        static string GetWithRetry(string path, int timeoutMs)
        {
            var urls = new string[] { RawUrl(path), MirrorUrl(path) };
            string last = "未知错误";
            foreach (var u in urls)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try { return Get(u, timeoutMs); }
                    catch (Exception ex)
                    {
                        last = u + "：" + ex.Message;
                        if (attempt == 0) System.Threading.Thread.Sleep(1200);
                    }
                }
            }
            throw new Exception(last);
        }

        /// <summary>读远端 version.txt，返回远端版本号；失败抛异常。</summary>
        public static string RemoteVersion(int timeoutMs)
        {
            string txt = GetWithRetry("version.txt", timeoutMs);
            if (string.IsNullOrEmpty(txt)) throw new Exception("version.txt 为空");
            string line = txt.Replace("\r", "").Split('\n')[0].Trim();
            if (line.Length == 0) throw new Exception("version.txt 第一行为空");
            return line;
        }

        /// <summary>下载远端 exe 到本地临时文件，progress 回调 (已下载字节, 总字节)。</summary>
        public static void DownloadExe(string dest, int timeoutMs, Action<long, long> progress)
        {
            var urls = new string[] { RawUrl("AFM-EST.exe"), MirrorUrl("AFM-EST.exe") };
            string last = "未知错误";
            foreach (var u in urls)
            {
                try
                {
                    DownloadOne(u, dest, timeoutMs, progress);
                    var fi = new FileInfo(dest);
                    if (fi.Length < 100 * 1024) throw new Exception("下载到的文件太小（" + fi.Length + " 字节），可能不是有效程序");
                    return;
                }
                catch (Exception ex)
                {
                    last = u + "：" + ex.Message;
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                }
            }
            throw new Exception(last);
        }

        static void DownloadOne(string url, string dest, int timeoutMs, Action<long, long> progress)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "AFM-EST-Updater/" + AppInfo.Version;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long total = resp.ContentLength;
                var buf = new byte[64 * 1024];
                long got = 0;
                int n;
                int tick = 0;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, n);
                    got += n;
                    if (progress != null && (tick++ % 4 == 0 || got == total)) progress(got, total);
                }
            }
        }

        /// <summary>写一个等待本进程退出、替换并重启的批处理，然后调用方应立刻退出程序。</summary>
        public static void ApplyAndRestart(string newExe, out string batPath)
        {
            string exe = Application.ExecutablePath;
            int pid = Process.GetCurrentProcess().Id;
            string dir = Path.GetDirectoryName(exe);
            string bak = Path.Combine(dir, "AFM-EST.old.exe");
            string log = Path.Combine(Path.GetTempPath(), "afm_est_update.log");
            batPath = Path.Combine(Path.GetTempPath(), "afm_est_update_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bat");

            // 说明：不用 timeout（无控制台时会直接报错），改用 ping 做延时；替换失败重试 12 次
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("setlocal enabledelayedexpansion");
            sb.AppendLine("set LOG=" + log);
            sb.AppendLine("echo [start %date% %time%] > \"%LOG%\"");
            sb.AppendLine(":wait");
            sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul");
            sb.AppendLine("if not errorlevel 1 (");
            sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
            sb.AppendLine("  goto wait");
            sb.AppendLine(")");
            sb.AppendLine("echo [exited] >> \"%LOG%\"");
            sb.AppendLine("ping -n 4 127.0.0.1 >nul");
            sb.AppendLine("if exist \"" + bak + "\" del /f /q \"" + bak + "\" >> \"%LOG%\" 2>&1");
            sb.AppendLine("set N=0");
            sb.AppendLine(":retry");
            sb.AppendLine("set /a N+=1");
            sb.AppendLine("echo [try !N!] >> \"%LOG%\"");
            sb.AppendLine("move /y \"" + exe + "\" \"" + bak + "\" >> \"%LOG%\" 2>&1");
            sb.AppendLine("move /y \"" + newExe + "\" \"" + exe + "\" >> \"%LOG%\" 2>&1");
            sb.AppendLine("if exist \"" + newExe + "\" (");
            sb.AppendLine("  if !N! lss 12 (");
            sb.AppendLine("    ping -n 3 127.0.0.1 >nul");
            sb.AppendLine("    goto retry");
            sb.AppendLine("  )");
            sb.AppendLine(")");
            sb.AppendLine("if exist \"" + newExe + "\" (");
            sb.AppendLine("  echo [failed restore] >> \"%LOG%\"");
            sb.AppendLine("  if not exist \"" + exe + "\" if exist \"" + bak + "\" move /y \"" + bak + "\" \"" + exe + "\" >> \"%LOG%\" 2>&1");
            sb.AppendLine(") else (");
            sb.AppendLine("  echo [replaced ok] >> \"%LOG%\"");
            sb.AppendLine("  if exist \"" + bak + "\" del /f /q \"" + bak + "\" >> \"%LOG%\" 2>&1");
            sb.AppendLine(")");
            sb.AppendLine("start \"\" \"" + exe + "\"");
            sb.AppendLine("(goto) 2>nul & del \"%~f0\"");

            File.WriteAllText(batPath, sb.ToString(), Encoding.Default);
        }

        public static void RunBatch(string batPath)
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + batPath + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch (Exception ex) { Log.Warn("启动更新脚本失败: " + ex.Message); }
        }
    }

    /// <summary>检查更新的小窗口：当前/最新版本、下载进度、立即更新。</summary>
    public class UpdateForm : Form
    {
        Label _lblCur, _lblNew, _lblState;
        ThemeBar _bar;
        Button _btnGo, _btnClose;
        readonly object _lock = new object();
        long _got, _total;
        string _remote;
        bool _busy;
        TextBox _log;

        public UpdateForm(bool autoCheck)
        {
            Text = "检查更新";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 300);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Theme.P.Window;
            ForeColor = Theme.P.Text;

            _lblCur = new Label { Left = 16, Top = 14, Width = 528, Height = 20, Text = "当前版本：v" + AppInfo.Version + "（构建 " + AppInfo.BuildDate + "）" };
            _lblNew = new Label { Left = 16, Top = 38, Width = 528, Height = 20, Text = "最新版本：查询中…" };
            _bar = new ThemeBar { Left = 16, Top = 66, Width = 528, Height = 18 };
            _lblState = new Label { Left = 16, Top = 90, Width = 528, Height = 20, Text = "正在连接 GitHub…" };
            _log = new TextBox
            {
                Left = 16, Top = 116, Width = 528, Height = 130,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.P.SurfaceAlt, ForeColor = Theme.P.Text, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9f), Text = "仓库：" + AppInfo.RepoUrl + "\r\n"
            };
            _btnGo = new Button { Left = 384, Top = 258, Width = 76, Height = 28, Text = "立即更新", Enabled = false };
            _btnClose = new Button { Left = 468, Top = 258, Width = 76, Height = 28, Text = "关闭" };

            Controls.Add(_lblCur); Controls.Add(_lblNew); Controls.Add(_bar); Controls.Add(_lblState);
            Controls.Add(_log); Controls.Add(_btnGo); Controls.Add(_btnClose);

            _btnClose.Click += delegate { if (_busy) { LogLine("正在下载，暂时不能关闭。"); return; } Close(); };
            _btnGo.Click += delegate { StartDownload(); };
            Shown += delegate { if (autoCheck) StartCheck(); };
        }

        void LogLine(string s)
        {
            if (_log.IsDisposed) return;
            if (_log.TextLength > 40000) _log.Clear();
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
        }

        void StartCheck()
        {
            _busy = true;
            _btnClose.Enabled = false;
            _lblState.Text = "正在连接 GitHub…";
            LogLine("读取 " + Updater.RawUrl("version.txt"));
            var t = new System.Threading.Thread(delegate ()
            {
                string err = null, remote = null;
                var sw = Stopwatch.StartNew();
                try { remote = Updater.RemoteVersion(15000); }
                catch (Exception ex) { err = ex.Message; }
                sw.Stop();
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _btnClose.Enabled = true;
                        if (err != null)
                        {
                            _lblNew.Text = "最新版本：查询失败";
                            _lblState.Text = "无法连接 GitHub：" + err;
                            LogLine("失败：" + err);
                            LogLine("排查：浏览器能否打开 " + AppInfo.RepoUrl + "；公司网络/代理可能需要放行 raw.githubusercontent.com。");
                            return;
                        }
                        _remote = remote;
                        LogLine("远端版本 " + remote + "，用时 " + sw.ElapsedMilliseconds + " ms");
                        int cmp = AppInfo.CompareVersion(remote, AppInfo.Version);
                        _lblNew.Text = "最新版本：v" + remote;
                        if (cmp <= 0)
                        {
                            _lblState.Text = "已是最新版本，无需更新。";
                            _bar.Pct = 1;
                            LogLine("版本相同或更旧，不更新。");
                        }
                        else
                        {
                            _lblState.Text = "发现新版本 v" + remote + "，可以点「立即更新」下载并自动替换。";
                            _btnGo.Enabled = true;
                            LogLine("发现新版本，等待确认。");
                        }
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void StartDownload()
        {
            if (_busy) return;
            var r = MessageBox.Show(this,
                "将下载 v" + _remote + " 并替换当前的 AFM-EST.exe，替换后程序会自动重启。\n\n" +
                "下载期间请勿关闭窗口；替换前会先备份为 AFM-EST.old.exe，失败会自动还原。\n\n继续吗？",
                "更新到 v" + _remote, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            _busy = true;
            _btnGo.Enabled = false;
            _btnClose.Enabled = false;
            _lblState.Text = "开始下载…";
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string tmp = Path.Combine(dir, "AFM-EST.update.exe");
            LogLine("下载到 " + tmp);

            var t = new System.Threading.Thread(delegate ()
            {
                string err = null;
                try
                {
                    Updater.DownloadExe(tmp, 120000, delegate (long got, long total)
                    {
                        lock (_lock) { _got = got; _total = total; }
                    });
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _btnClose.Enabled = true;
                        if (err != null)
                        {
                            _lblState.Text = "下载失败：" + err;
                            LogLine("下载失败：" + err);
                            _btnGo.Enabled = true;
                            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                            return;
                        }
                        long got; lock (_lock) { got = _got; }
                        _bar.Pct = 1;
                        _lblState.Text = "下载完成（" + Fmt.Size(got) + "），即将重启完成更新…";
                        LogLine("下载完成 " + Fmt.Size(got));
                        string bat;
                        try
                        {
                            Updater.ApplyAndRestart(tmp, out bat);
                            LogLine("已生成更新脚本 " + bat + "，程序将退出并自动重启。");
                        }
                        catch (Exception ex)
                        {
                            _lblState.Text = "写更新脚本失败：" + ex.Message;
                            LogLine("写脚本失败：" + ex.Message);
                            return;
                        }
                        var timer = new System.Windows.Forms.Timer { Interval = 1200 };
                        timer.Tick += delegate
                        {
                            timer.Stop();
                            Updater.RunBatch(bat);
                            Application.Exit();
                        };
                        timer.Start();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();

            var ticker = new System.Windows.Forms.Timer { Interval = 200 };
            ticker.Tick += delegate
            {
                if (!_busy) { ticker.Stop(); return; }
                long got, total;
                lock (_lock) { got = _got; total = _total; }
                if (total > 0)
                {
                    _bar.Pct = Math.Min(1.0, (double)got / total);
                    _lblState.Text = "正在下载 " + Fmt.Size(got) + " / " + Fmt.Size(total) + "（" + (got * 100 / total) + "%）";
                }
                else _lblState.Text = "正在下载 " + Fmt.Size(got) + "…";
            };
            ticker.Start();
        }
    }
}


