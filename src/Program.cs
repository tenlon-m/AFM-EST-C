using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    static class Program
    {
        // 从进程进入 Main 开始计时：用来量“双击图标到能用”的真实总耗时
        public static readonly Stopwatch Boot = Stopwatch.StartNew();

        [STAThread]
        static int Main(string[] args)
        {
            Boot.Restart();          // 静态字段要等第一次用到 Program 才开始计时，这里显式归零
            AppPaths.Init();
            if (args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
                return SelfTest.Run();
            if (args.Any(a => string.Equals(a, "--ai-test", StringComparison.OrdinalIgnoreCase)))
                return AiSelfTest.Run();
            if (args.Any(a => string.Equals(a, "--ai-files", StringComparison.OrdinalIgnoreCase)))
                return AiFilesSelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--icontest", StringComparison.OrdinalIgnoreCase)))
                return IconSelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--sysinfo", StringComparison.OrdinalIgnoreCase)))
                return SysSelfTest.Run();
            if (args.Any(a => string.Equals(a, "--imgtest", StringComparison.OrdinalIgnoreCase)))
                return ImgSelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--p2test", StringComparison.OrdinalIgnoreCase)))
                return P2SelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--sorttest", StringComparison.OrdinalIgnoreCase)))
                return SortSelfTest.Run();
            if (args.Any(a => a.StartsWith("--enctest", StringComparison.OrdinalIgnoreCase)))
                return EncSelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--crtest", StringComparison.OrdinalIgnoreCase)))
                return CrumbSelfTest.Run(args);
            if (args.Any(a => string.Equals(a, "--deepclean", StringComparison.OrdinalIgnoreCase)))
                return DeepClean.RunElevated(args);

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                PreviewPanel.InstallWheelRouter();     // 鼠标停在图片预览上时，滚轮滚图片而不是滚列表
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate (object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    Log.Error("UI 异常: " + e.Exception);
                    string tip = Msg.Friendly(e.Exception, "界面操作");
                    MessageBox.Show(tip + "\n\n这通常不影响已完成的文件操作；若反复出现，请把日志发给我：\n" + AppPaths.LogFile,
                                    "AFM-EST 提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
                {
                    Log.Error("未处理异常: " + e.ExceptionObject);
                };

                AppConfig.Load();
                IconCache.Init();
                Theme.Set(AppConfig.Theme);
                var form = new MainForm();
                string first = args.FirstOrDefault(a => !a.StartsWith("-") && (Directory.Exists(a) || File.Exists(a)));
                if (!string.IsNullOrEmpty(first)) form.StartPath = first;
                if (args.Any(a => string.Equals(a, "--devtest", StringComparison.OrdinalIgnoreCase))) form.DevTest = true;
                if (args.Any(a => string.Equals(a, "--aitune", StringComparison.OrdinalIgnoreCase))) form.AiTuneTest = true;
                if (args.Any(a => string.Equals(a, "--ffmpeg", StringComparison.OrdinalIgnoreCase))) form.FfmpegTest = true;
                if (args.Any(a => string.Equals(a, "--navrefresh", StringComparison.OrdinalIgnoreCase))) form.NavRefreshTest = true;
                if (args.Any(a => string.Equals(a, "--aihint", StringComparison.OrdinalIgnoreCase))) form.AiHintTest = true;
                if (args.Any(a => string.Equals(a, "--toolstest", StringComparison.OrdinalIgnoreCase))) form.ToolsTest = true;
                if (args.Any(a => string.Equals(a, "--mdsample", StringComparison.OrdinalIgnoreCase))) form.MdSampleTest = true;
                if (args.Any(a => string.Equals(a, "--statustarget", StringComparison.OrdinalIgnoreCase))) form.StatusTargetTest = true;
                if (args.Any(a => string.Equals(a, "--dataclean", StringComparison.OrdinalIgnoreCase))) form.DataCleanTest = true;
                if (args.Any(a => string.Equals(a, "--aimodeltest", StringComparison.OrdinalIgnoreCase))) form.AiModelTest = true;
                if (args.Any(a => string.Equals(a, "--ejectui", StringComparison.OrdinalIgnoreCase))) form.EjectUiTest = true;
                if (args.Any(a => string.Equals(a, "--undotest", StringComparison.OrdinalIgnoreCase))) form.UndoTest = true;
                if (args.Any(a => string.Equals(a, "--emptytest", StringComparison.OrdinalIgnoreCase))) form.EmptyBinTest = true;
                if (args.Any(a => string.Equals(a, "--emptyreal", StringComparison.OrdinalIgnoreCase))) form.EmptyReal = true;
                if (args.Any(a => string.Equals(a, "--dctest", StringComparison.OrdinalIgnoreCase))) form.DcTest = true;
                if (args.Any(a => string.Equals(a, "--updatetest", StringComparison.OrdinalIgnoreCase))) form.UpdateTest = true;
                if (args.Any(a => string.Equals(a, "--uishot", StringComparison.OrdinalIgnoreCase))) form.UiShot = true;
                if (args.Any(a => string.Equals(a, "--probeui", StringComparison.OrdinalIgnoreCase))) form.ProbeUiShot = true;
                if (args.Any(a => string.Equals(a, "--emptyflow", StringComparison.OrdinalIgnoreCase))) form.EmptyFlowTest = true;
                if (args.Any(a => string.Equals(a, "--navdeltest", StringComparison.OrdinalIgnoreCase))) form.NavDeleteTest = true;
                if (args.Any(a => string.Equals(a, "--navnewtest", StringComparison.OrdinalIgnoreCase))) form.NavNewTest = true;
                if (args.Any(a => string.Equals(a, "--navdelui", StringComparison.OrdinalIgnoreCase))) form.NavDeleteUi = true;
                if (args.Any(a => string.Equals(a, "--navdeluidark", StringComparison.OrdinalIgnoreCase))) { form.NavDeleteUi = true; form.NavDeleteUiDark = true; }
                if (args.Any(a => string.Equals(a, "--probetime", StringComparison.OrdinalIgnoreCase))) form.ProbeTest = true;
                if (args.Any(a => string.Equals(a, "--scrollkeep", StringComparison.OrdinalIgnoreCase))) form.ScrollKeepTest = true;
                if (args.Any(a => string.Equals(a, "--navjump", StringComparison.OrdinalIgnoreCase))) form.NavJumpTest = true;
                if (args.Any(a => string.Equals(a, "--scrollkeepui", StringComparison.OrdinalIgnoreCase))) form.ScrollKeepUi = true;
                if (args.Any(a => string.Equals(a, "--updateapply", StringComparison.OrdinalIgnoreCase))) form.UpdateApply = true;
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--emptyop", StringComparison.OrdinalIgnoreCase))
                    {
                        int v;
                        if (int.TryParse(args[i + 1], out v)) form.EmptyOpCount = v;
                    }
                }
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--aicmd", StringComparison.OrdinalIgnoreCase))
                    {
                        form.AiCmdText = args[i + 1];
                        if (args.Any(a => string.Equals(a, "--run", StringComparison.OrdinalIgnoreCase))) form.AiCmdRun = true;
                    }
                }
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--helpshot", StringComparison.OrdinalIgnoreCase))
                    {
                        form.HelpShotPath = args[i + 1];
                        form.HelpShotKeyword = (i + 2 < args.Length && !args[i + 2].StartsWith("--")) ? args[i + 2] : null;
                    }
                }
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--tab", StringComparison.OrdinalIgnoreCase)) form.TabToShow = args[i + 1];
                    if (string.Equals(args[i], "--preview", StringComparison.OrdinalIgnoreCase)) form.PreviewPath = args[i + 1];
                    if (string.Equals(args[i], "--wrapbtn", StringComparison.OrdinalIgnoreCase)) form.WrapTestPath = args[i + 1];
                    if (string.Equals(args[i], "--imgzoom", StringComparison.OrdinalIgnoreCase)) form.ImgZoomPath = args[i + 1];
                    if (string.Equals(args[i], "--imgwheel", StringComparison.OrdinalIgnoreCase)) form.ImgWheelPath = args[i + 1];
                    if (string.Equals(args[i], "--select", StringComparison.OrdinalIgnoreCase)) form.SelectAfterShow = args[i + 1];
                    if (string.Equals(args[i], "--navsync", StringComparison.OrdinalIgnoreCase)) { form.NavSyncPath = args[i + 1]; form.NavSyncDebug = true; }
                    if (string.Equals(args[i], "--filemenu", StringComparison.OrdinalIgnoreCase)) form.FileMenuPath = args[i + 1];
                    if (string.Equals(args[i], "--livesync", StringComparison.OrdinalIgnoreCase)) form.LiveSyncPath = args[i + 1];
                    if (string.Equals(args[i], "--navtest", StringComparison.OrdinalIgnoreCase)) form.NavTestPath = args[i + 1];
                    if (string.Equals(args[i], "--navcheck", StringComparison.OrdinalIgnoreCase)) form.NavCheckPath = args[i + 1];
                    if (string.Equals(args[i], "--previewstay", StringComparison.OrdinalIgnoreCase)) form.PreviewStayPath = args[i + 1];
                    if (string.Equals(args[i], "--proptest", StringComparison.OrdinalIgnoreCase)) form.PropTestPath = args[i + 1];
                    if (string.Equals(args[i], "--navez", StringComparison.OrdinalIgnoreCase)) form.NavEzPath = args[i + 1];
                    if (string.Equals(args[i], "--bigdir", StringComparison.OrdinalIgnoreCase)) form.BigDirPath = args[i + 1];
                    if (string.Equals(args[i], "--scrollkeep", StringComparison.OrdinalIgnoreCase)) form.ScrollKeepTest = true;
                    if (string.Equals(args[i], "--navjump", StringComparison.OrdinalIgnoreCase)) form.NavJumpTest = true;
                    if (string.Equals(args[i], "--pintest", StringComparison.OrdinalIgnoreCase)) form.PinTestPath = args[i + 1];
                    if (string.Equals(args[i], "--duptest", StringComparison.OrdinalIgnoreCase)) form.DupTestPath = args[i + 1];
                    if (string.Equals(args[i], "--songstest", StringComparison.OrdinalIgnoreCase)) form.SongsTestPath = args[i + 1];
                    if (string.Equals(args[i], "--aiplan", StringComparison.OrdinalIgnoreCase)) form.AiPlanText = args[i + 1];
                    if (string.Equals(args[i], "--dataclean", StringComparison.OrdinalIgnoreCase)) form.DataCleanTest = true;
                    if (string.Equals(args[i], "--propopen", StringComparison.OrdinalIgnoreCase)) form.PropOpenPath = args[i + 1];
                    if (string.Equals(args[i], "--navdrop", StringComparison.OrdinalIgnoreCase) && i + 2 < args.Length)
                    {
                        form.NavDropSource = args[i + 1];
                        form.NavDropTarget = args[i + 2];
                        form.NavDropMove = args.Any(a => string.Equals(a, "--navdropmove", StringComparison.OrdinalIgnoreCase));
                    }
                    if (string.Equals(args[i], "--navhold", StringComparison.OrdinalIgnoreCase)) form.NavHoldPath = args[i + 1];
                    if (string.Equals(args[i], "--videopreview", StringComparison.OrdinalIgnoreCase)) form.VideoPreviewPath = args[i + 1];
                    if (string.Equals(args[i], "--videoplay", StringComparison.OrdinalIgnoreCase)) form.VideoPlayPath = args[i + 1];
                    if (string.Equals(args[i], "--videoplayearly", StringComparison.OrdinalIgnoreCase)) { form.VideoPlayPath = args[i + 1]; form.VideoPlayEarly = true; }
                    if (string.Equals(args[i], "--convert", StringComparison.OrdinalIgnoreCase) && i + 2 < args.Length)
                    {
                        form.ConvertPath = args[i + 1];
                        form.ConvertTarget = args[i + 2];
                        if (i + 3 < args.Length && !args[i + 3].StartsWith("--") && Directory.Exists(args[i + 3])) form.ConvertOutDir = args[i + 3];
                    }
                    if (string.Equals(args[i], "--convui", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        form.ConvUiPath = args[i + 1];
                        if (i + 2 < args.Length && !args[i + 2].StartsWith("--")) form.ConvUiTarget = args[i + 2];
                    }
                    if (string.Equals(args[i], "--ai-ui", StringComparison.OrdinalIgnoreCase)) form.AiUiQuestion = args[i + 1];
                    if (string.Equals(args[i], "--ai-img", StringComparison.OrdinalIgnoreCase))
                    {
                        form.AiImgPath = args[i + 1];
                        if (i + 2 < args.Length && !args[i + 2].StartsWith("--")) form.AiImgQuestion = args[i + 2];
                    }
                    if (string.Equals(args[i], "--ai-tpl", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx;
                        if (int.TryParse(args[i + 1], out idx)) form.AiTplIndex = idx;
                        if (i + 2 < args.Length && !args[i + 2].StartsWith("--")) form.AiTplFile = args[i + 2];
                        if (i + 3 < args.Length && !args[i + 3].StartsWith("--")) form.AiTplQuestion = args[i + 3];
                    }
                    if (string.Equals(args[i], "--pastetest", StringComparison.OrdinalIgnoreCase)) form.PasteTestPath = args[i + 1];
                    if (string.Equals(args[i], "--audittest", StringComparison.OrdinalIgnoreCase)) form.AuditTestPath = args[i + 1];
                    if (string.Equals(args[i], "--left", StringComparison.OrdinalIgnoreCase)) form.LeftStartPath = args[i + 1];
                    if (string.Equals(args[i], "--right", StringComparison.OrdinalIgnoreCase)) form.RightStartPath = args[i + 1];
                    if (string.Equals(args[i], "--mediaerr", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) form.MediaErrPath = args[i + 1];
                    if (string.Equals(args[i], "--convbad", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) form.ConvBadPath = args[i + 1];
                    if (string.Equals(args[i], "--searchdrop", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) form.SearchDropPath = args[i + 1];
                    if (string.Equals(args[i], "--navmenu", StringComparison.OrdinalIgnoreCase)) form.NavMenuFor = args[i + 1];
                    if (string.Equals(args[i], "--crumbmenu", StringComparison.OrdinalIgnoreCase)) form.CrumbMenuPath = args[i + 1];
                    if (string.Equals(args[i], "--crumbshot", StringComparison.OrdinalIgnoreCase)) form.CrumbShotPath = args[i + 1];
                    if (string.Equals(args[i], "--crumbedit", StringComparison.OrdinalIgnoreCase)) form.CrumbEditShot = args[i + 1];
                    if (string.Equals(args[i], "--ask", StringComparison.OrdinalIgnoreCase)) form.AskText = args[i + 1];
                    if (string.Equals(args[i], "--aicmd-ui", StringComparison.OrdinalIgnoreCase))
                    {
                        // 直接把这句话写进 AI 对话框并发出去，确认框自动通过（截图/自检用）
                        AiPanel.AutoConfirmCommand = true;
                        TaskProgressForm.AutoRun = true;
                        form.AskText = args[i + 1];
                    }
                    if (string.Equals(args[i], "--dialog", StringComparison.OrdinalIgnoreCase)) form.DialogToShow = args[i + 1];
                    if (string.Equals(args[i], "--toggle", StringComparison.OrdinalIgnoreCase)) form.ToggleAfterShow = args[i + 1];
                    if (string.Equals(args[i], "--xfer", StringComparison.OrdinalIgnoreCase) && i + 2 < args.Length)
                    {
                        form.XferSource = args[i + 1];
                        form.XferDest = args[i + 2];
                        form.XferMove = Array.IndexOf(args, "--move") >= 0;
                        int ai = Array.IndexOf(args, "--auto");
                        if (ai >= 0 && ai + 1 < args.Length) form.XferAuto = args[ai + 1];
                    }
                    if (string.Equals(args[i], "--diff", StringComparison.OrdinalIgnoreCase))
                    {
                        var ps = new List<string>();
                        for (int j = i + 1; j < args.Length && !args[j].StartsWith("--"); j++) ps.Add(args[j]);
                        form.DiffPaths = ps;
                    }
                }
                Application.Run(form);
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("启动失败: " + ex);
                MessageBox.Show("启动失败：" + ex.Message + "\n\n日志：" + AppPaths.LogFile, "AFM-EST", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }
    }

    public static class AiSelfTest
    {
        public static int Run()
        {
            var sb = new StringBuilder();
            int code = 0;
            sb.AppendLine("AFM-EST AI 连通性测试  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            AppConfig.Load();
            var cfg = AppConfig.Ai.Clone();
            sb.AppendLine("配置: " + cfg.Provider + "  " + cfg.BaseUrl + "  模型=" + (string.IsNullOrEmpty(cfg.Model) ? "(未设置)" : cfg.Model));
            sb.AppendLine(new string('-', 60));
            try
            {
                var models = AiClient.ListModels(cfg);
                sb.AppendLine("模型列表(" + models.Count + "): " + string.Join(", ", models.Take(8).Select(m => m.Id).ToArray()));
                if (string.IsNullOrEmpty(cfg.Model) && models.Count > 0) cfg.Model = models[0].Id;
                sb.AppendLine("使用模型: " + cfg.Model);
                var msgs = new List<ChatMessage>();
                msgs.Add(new ChatMessage("user", "用一句话介绍你自己，并说明你能怎样帮助我整理文件。"));
                var sw = Stopwatch.StartNew();
                string deltaLog = "";
                string thinkLog = "";
                string finish = "";
                string reply = AiClient.Chat(cfg, msgs,
                    delegate (string d) { deltaLog += d; },
                    delegate (string t) { thinkLog += t; },
                    delegate (string fr) { finish = fr ?? ""; },
                    CancellationToken.None);
                sw.Stop();
                sb.AppendLine("流式增量累计: " + deltaLog.Length + " 字");
                sb.AppendLine("思考过程: " + thinkLog.Length + " 字（" + (thinkLog.Length > 0 ? "该模型会先思考，界面已用暗色显示" : "无") + "）");
                sb.AppendLine("finish_reason: " + (string.IsNullOrEmpty(finish) ? "(未返回)" : finish) + "，maxTokens=" + cfg.MaxTokens);
                sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("回复: " + (reply ?? "").Trim());
                bool ok = !string.IsNullOrWhiteSpace(reply);
                if (!ok && finish == "length")
                    sb.AppendLine("诊断: 输出额度（maxTokens=" + cfg.MaxTokens + "）被思考过程耗尽，请调大 maxTokens 或换非思考模型。");
                sb.AppendLine(ok ? "结果: 通过" : "结果: 失败（空回复）");
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("结果: 失败 - " + ex.Message);
                code = 1;
            }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ai-test.txt"), sb.ToString(), Encoding.UTF8); } catch { }
            Console.Out.Write(sb.ToString());
            return code;
        }
    }

    public static class AiFilesSelfTest
    {
        public static int Run(string[] args)
        {
            var sb = new StringBuilder();
            int code = 0;
            sb.AppendLine("AFM-EST 文件分析测试  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            AppConfig.Load();
            var cfg = AppConfig.Ai.Clone();
            int i = Array.FindIndex(args, a => string.Equals(a, "--ai-files", StringComparison.OrdinalIgnoreCase));
            var rest = args.Skip(i + 1).ToList();
            string question = rest.Count > 0 ? rest[0] : "请对比这些文件的差异并给出结论。";
            var files = rest.Skip(1).Where(File.Exists).ToList();
            sb.AppendLine("问题: " + question);
            sb.AppendLine("文件: " + string.Join(" | ", files.ToArray()));
            sb.AppendLine(new string('-', 60));
            try
            {
                if (files.Count == 0) throw new Exception("没有可用文件");
                var models = AiClient.ListModels(cfg);
                if (string.IsNullOrEmpty(cfg.Model) && models.Count > 0) cfg.Model = models[0].Id;
                sb.AppendLine("模型: " + cfg.Model);

                string context = AiContext.Build(files, 0);
                sb.AppendLine("上下文长度: " + context.Length + " 字符");
                var msgs = new List<ChatMessage>();
                msgs.Add(new ChatMessage("system", cfg.SystemPrompt));
                msgs.Add(new ChatMessage("user", context + "\r\n\r\n问题：" + question));
                var sw = Stopwatch.StartNew();
                string reply = AiClient.Chat(cfg, msgs, delegate (string d) { }, CancellationToken.None);
                sw.Stop();
                sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("回复: " + (reply ?? "").Trim());
                bool ok = !string.IsNullOrWhiteSpace(reply);
                sb.AppendLine(ok ? "结果: 通过" : "结果: 失败（空回复）");
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("结果: 失败 - " + ex.Message);
                code = 1;
            }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ai-files-test.txt"), sb.ToString(), Encoding.UTF8); } catch { }
            Console.Out.Write(sb.ToString());
            return code;
        }
    }

    public static class IconSelfTest
    {
        // 把若干样本的图标渲染成一张对照图，便于肉眼核对是否与资源管理器一致
        public static int Run(string[] args)
        {
            try
            {
                IconCache.Init();
                var samples = new List<string>();
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                samples.Add(profile);
                samples.Add(Path.Combine(profile, "Downloads"));
                samples.Add(@"C:\Windows");
                samples.Add(@"C:\");
                samples.Add(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
                samples.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
                try
                {
                    var lnk = Directory.GetFiles(desktop, "*.lnk").FirstOrDefault();
                    if (lnk != null) samples.Add(lnk);
                }
                catch { }
                samples.Add(Path.Combine(profile, "Desktop"));
                foreach (string f in Directory.GetFiles(Environment.SystemDirectory, "*.dll").Take(1)) samples.Add(f);
                samples.Add(Path.Combine(profile, "sample.docx"));
                samples.Add(Path.Combine(profile, "sample.pdf"));
                samples.Add(Path.Combine(profile, "sample.png"));
                samples.Add(Path.Combine(profile, "sample.zip"));
                samples.Add(Path.Combine(profile, "sample.txt"));
                samples.Add(Path.Combine(profile, "noext"));

                int cell = 150, rowH = 74;
                using (var bmp = new Bitmap(cell * 5, rowH * 3))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    using (var font = new Font("Microsoft YaHei UI", 8f))
                    {
                        for (int i = 0; i < samples.Count && i < 15; i++)
                        {
                            int cx = (i % 5) * cell, cy = (i / 5) * rowH;
                            int idx = IconCache.LargeIndex(samples[i], Directory.Exists(samples[i]));
                            using (var img = IconCache.Large.Images[idx]) g.DrawImage(img, cx + 8, cy + 6, 32, 32);
                            Icon direct = Shell.GetPathIcon(samples[i], true);
                            if (direct != null) { using (var d = IconCache.Render(direct, 32)) g.DrawImage(d, cx + 46, cy + 6, 32, 32); }
                            g.DrawString(Path.GetFileName(samples[i].TrimEnd('\\')), font, Brushes.Black, cx + 8, cy + 42);
                            g.DrawString("idx=" + idx, font, Brushes.Gray, cx + 8, cy + 56);
                        }
                    }
                    bmp.Save(Path.Combine(AppPaths.DataDir, "icontest.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                Console.Out.Write("icontest.png 已生成\r\n");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Out.Write("图标测试失败: " + ex + "\r\n");
                return 1;
            }
        }
    }

    public static class SysSelfTest
    {
        public static int Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("AFM-EST 硬件采样  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                Performance.Sample();
                GpuInfo.Sample();
                NetSpeed.Sample();
                Performance.Sample();
                GpuInfo.Sample();
                NetSpeed.Sample();
                Thread.Sleep(1000);
                Performance.Sample();
                GpuInfo.Sample();
                NetSpeed.Sample();
                sb.AppendLine("CPU: " + Performance.CpuPercent.ToString("0.0") + "%");
                sb.AppendLine("内存: " + Performance.MemoryPercent.ToString("0.0") + "%  " + Fmt.Size(Performance.MemoryUsed) + " / " + Fmt.Size(Performance.MemoryTotal));
                sb.AppendLine("GPU PDH 可用: " + GpuInfo.Available);
                sb.AppendLine("GPU 名称: " + string.Join(" / ", GpuInfo.Names));
                sb.AppendLine("GPU 占用: " + GpuInfo.UsagePercent.ToString("0.0") + "%");
                sb.AppendLine("显存: " + Fmt.Size(GpuInfo.MemUsed) + " / " + Fmt.Size(GpuInfo.MemTotal) + "  (" + GpuInfo.MemPercent.ToString("0.0") + "%)");
                sb.AppendLine("网络网卡: " + (string.IsNullOrEmpty(NetSpeed.ActiveSummary) ? "(无)" : NetSpeed.ActiveSummary));
                sb.AppendLine("下载速率: " + NetSpeed.Rate(NetSpeed.DownBytesPerSec));
                sb.AppendLine("上传速率: " + NetSpeed.Rate(NetSpeed.UpBytesPerSec));
            }
            catch (Exception ex) { sb.AppendLine("采样失败: " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "sysinfo.txt"), sb.ToString(), Encoding.UTF8); } catch { }
            Console.Out.Write(sb.ToString());
            return 0;
        }
    }

    public static class SelfTest
    {
        static readonly StringBuilder Report = new StringBuilder();
        static int _fail;

        public static int Run()
        {
            Report.AppendLine("AFM-EST 自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Report.AppendLine("数据目录: " + AppPaths.DataDir);
            Report.AppendLine("系统: " + Environment.OSVersion + " / .NET " + Environment.Version);
            Report.AppendLine(new string('-', 60));

            string temp = Path.Combine(Path.GetTempPath(), "afmest-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(temp);
            try
            {
                Test("JSON 解析", delegate
                {
                    var o = Json.Obj(Json.Parse("{\"a\":1,\"b\":[1,2,\"x\"],\"c\":{\"d\":true}}"));
                    Assert(Json.Int(o["a"], 0) == 1, "a != 1");
                    Assert(Json.Arr(o["b"]).Count == 3, "b 长度错误");
                    Assert(Json.Bool(Json.Obj(o["c"])["d"], false), "c.d != true");
                    string round = Json.Serialize(o);
                    Assert(Json.Serialize(Json.Parse(round)).Length == round.Length, "序列化往返失败");
                });

                Test("文件大小格式化", delegate
                {
                    Assert(Fmt.Size(0) == "0 B", "0B");
                    Assert(Fmt.Size(1536).StartsWith("1.5"), "1.5KB -> " + Fmt.Size(1536));
                    Assert(Fmt.Size(1024L * 1024 * 3) == "3.00 MB", "3MB -> " + Fmt.Size(1024L * 1024 * 3));
                });

                Test("哈希计算", delegate
                {
                    string f = Path.Combine(temp, "abc.txt");
                    File.WriteAllText(f, "abc");
                    string md5 = HashUtil.Compute(f, "MD5", null, CancellationToken.None);
                    Assert(md5 == "900150983cd24fb0d6963f7d28e17f72", "MD5 错误: " + md5);
                    string sha = HashUtil.Compute(f, "SHA256", null, CancellationToken.None);
                    Assert(sha == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "SHA256 错误: " + sha);
                });

                Test("编码检测与读写", delegate
                {
                    string f1 = Path.Combine(temp, "utf8.txt");
                    File.WriteAllText(f1, "中文测试 UTF-8 内容", new UTF8Encoding(false));
                    Encoding e1; bool t1; long s1;
                    string r1 = TextFile.ReadText(f1, 100000, out e1, out t1, out s1);
                    Assert(r1.Contains("中文测试"), "UTF-8 读回失败");
                    Assert(e1.WebName.Contains("utf"), "UTF-8 检测失败: " + e1.WebName);

                    string f2 = Path.Combine(temp, "gbk.txt");
                    File.WriteAllText(f2, "中文测试 GBK 内容", Encoding.GetEncoding(936));
                    Encoding e2; bool t2; long s2;
                    string r2 = TextFile.ReadText(f2, 100000, out e2, out t2, out s2);
                    Assert(r2.Contains("中文测试"), "GBK 读回失败");

                    // UTF-8 带 BOM：不能残留 BOM 字符
                    string f3 = Path.Combine(temp, "utf8bom.txt");
                    File.WriteAllText(f3, "觉醒吧 UTF8-BOM", new UTF8Encoding(true));
                    Encoding e3; bool t3; long s3;
                    string r3 = TextFile.ReadText(f3, 100000, out e3, out t3, out s3);
                    Assert(r3 == "觉醒吧 UTF8-BOM", "BOM 未剥离: " + r3);

                    // 前 5 KB 全是英文、中文在后面的 GBK 文件（旧实现只看 4 KB 头，会误判成 UTF-8 乱码）
                    string f4 = Path.Combine(temp, "gbk-late.txt");
                    File.WriteAllText(f4, new string('A', 5000) + "\r\n中文在后面 GBK\r\n", Encoding.GetEncoding(936));
                    Encoding e4; bool t4; long s4;
                    string r4 = TextFile.ReadText(f4, 100000, out e4, out t4, out s4);
                    Assert(r4.Contains("中文在后面 GBK"), "GBK 长英文前缀误判: " + e4.CodePage + " / " + r4.Substring(r4.Length - 12));

                    // UTF-8 末尾被读取上限截断在半个字符中间：仍应判成 UTF-8，且不出现乱码方块
                    string f5 = Path.Combine(temp, "utf8-cut.txt");
                    File.WriteAllText(f5, "中文测试", new UTF8Encoding(false));
                    Encoding e5; bool t5; long s5;
                    string r5 = TextFile.ReadText(f5, 7, out e5, out t5, out s5);
                    Assert(e5.CodePage == 65001, "截断文件误判为 " + e5.CodePage);
                    Assert(r5 == "中文", "截断处未正确丢弃半个字符: " + r5);

                    // UTF-16 LE / BE 带 BOM
                    string f6 = Path.Combine(temp, "u16le.txt");
                    File.WriteAllText(f6, "中文 UTF-16LE", Encoding.Unicode);
                    Encoding e6; bool t6; long s6;
                    string r6 = TextFile.ReadText(f6, 100000, out e6, out t6, out s6);
                    Assert(e6.CodePage == 1200 && r6 == "中文 UTF-16LE", "UTF-16LE 失败: " + e6.CodePage + " / " + r6);
                    string f7 = Path.Combine(temp, "u16be.txt");
                    File.WriteAllText(f7, "中文 UTF-16BE", Encoding.BigEndianUnicode);
                    Encoding e7; bool t7; long s7;
                    string r7 = TextFile.ReadText(f7, 100000, out e7, out t7, out s7);
                    Assert(e7.CodePage == 1201 && r7 == "中文 UTF-16BE", "UTF-16BE 失败: " + e7.CodePage + " / " + r7);

                    // UTF-16 LE 无 BOM（ASCII 为主，靠零字节分布识别）
                    string f8 = Path.Combine(temp, "u16nobom.txt");
                    File.WriteAllBytes(f8, new UnicodeEncoding(false, false).GetBytes("Hello AFM-EST 12345"));
                    Encoding e8; bool t8; long s8;
                    string r8 = TextFile.ReadText(f8, 100000, out e8, out t8, out s8);
                    Assert(e8.CodePage == 1200 && r8 == "Hello AFM-EST 12345", "无 BOM UTF-16 失败: " + e8.CodePage + " / " + r8);
                });

                Test("ZIP 压缩与解压", delegate
                {
                    string src = Path.Combine(temp, "zip-src");
                    Directory.CreateDirectory(src);
                    File.WriteAllText(Path.Combine(src, "a.txt"), "hello zip");
                    string zip = Path.Combine(temp, "t.zip");
                    if (File.Exists(zip)) File.Delete(zip);
                    ZipFile.CreateFromDirectory(src, zip);
                    Assert(new FileInfo(zip).Length > 0, "zip 未生成");
                    string dst = Path.Combine(temp, "zip-dst");
                    ZipFile.ExtractToDirectory(zip, dst);
                    Assert(File.ReadAllText(Path.Combine(dst, "a.txt")) == "hello zip", "解压内容不一致");
                });

                Test("文本差异算法", delegate
                {
                    var lines = DiffEngine.Compare("a\nb\nc\n", "a\nx\nc\n", false, false);
                    int add, del, same;
                    DiffEngine.Summarize(lines, out add, out del, out same);
                    Assert(add == 1 && del == 1, "差异统计错误 add=" + add + " del=" + del);
                    Assert(same == 2, "相同行统计错误 same=" + same);
                });

                Test("自然排序", delegate
                {
                    var names = new List<string> { "file10.txt", "file2.txt", "file1.txt" };
                    names.Sort(NaturalComparer.Instance);
                    Assert(names[0] == "file1.txt" && names[1] == "file2.txt", "自然排序错误: " + string.Join(",", names));
                });

                Test("唯一文件名", delegate
                {
                    string dir = Path.Combine(temp, "uniq");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "x.txt"), "");
                    string p = FsUtil.UniquePath(dir, "x.txt", false);
                    Assert(Path.GetFileName(p) == "x (2).txt", "唯一名错误: " + p);
                });

                Test("目录大小统计", delegate
                {
                    string dir = Path.Combine(temp, "size");
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir, "a.bin"), new byte[4096]);
                    File.WriteAllBytes(Path.Combine(dir, "b.bin"), new byte[2048]);
                    long size = FsUtil.DirectorySize(dir, CancellationToken.None);
                    Assert(size == 6144, "目录大小错误: " + size);
                });

                Test("系统资源采样", delegate
                {
                    Performance.Sample();
                    Thread.Sleep(120);
                    Performance.Sample();
                    Assert(Performance.MemoryTotal > 0, "内存总量为 0");
                    Assert(Performance.MemoryUsed > 0, "已用内存为 0");
                    Report.AppendLine("    CPU " + Performance.CpuPercent.ToString("0.0") + "%，内存 " + Performance.MemoryPercent.ToString("0.0") + "% (" + Fmt.Size(Performance.MemoryUsed) + "/" + Fmt.Size(Performance.MemoryTotal) + ")");
                });

                Test("AI 接口地址推导", delegate
                {
                    Assert(AiClient.ChatUrl("http://127.0.0.1:11434") == "http://127.0.0.1:11434/v1/chat/completions", "ollama url");
                    Assert(AiClient.ChatUrl("http://127.0.0.1:11434/v1") == "http://127.0.0.1:11434/v1/chat/completions", "v1 url");
                    Assert(AiClient.ModelsUrl("http://127.0.0.1:8080/v1") == "http://127.0.0.1:8080/v1/models", "models url");
                    Assert(AiClient.RootUrl("http://127.0.0.1:11434/v1") == "http://127.0.0.1:11434", "root url");
                });

                Test("shell 图标提取", delegate
                {
                    Icon ico = Shell.GetIconForExtension(".txt", false);
                    Assert(ico != null, "未取到图标");
                    Assert(Shell.GetTypeName(Path.Combine(temp, "abc.txt")).Length > 0, "类型名为空");
                    Icon dirIcon = Shell.GetIconForExtension("", true);
                    Assert(dirIcon != null, "文件夹图标为空");
                });

                Test("目录递归复制", delegate
                {
                    string src = Path.Combine(temp, "cp-src");
                    Directory.CreateDirectory(Path.Combine(src, "sub"));
                    File.WriteAllText(Path.Combine(src, "a.txt"), "A");
                    File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "B");
                    string dst = Path.Combine(temp, "cp-dst");
                    FsUtil.CopyDirectory(src, dst, null, CancellationToken.None);
                    Assert(File.ReadAllText(Path.Combine(dst, "a.txt")) == "A", "根文件未复制");
                    Assert(File.ReadAllText(Path.Combine(dst, "sub", "b.txt")) == "B", "子目录未复制");
                    Assert(Directory.GetFiles(dst, "*", SearchOption.AllDirectories).Length == 2, "文件数量不符");
                });

                Test("永久删除", delegate
                {
                    string f = Path.Combine(temp, "del.txt");
                    File.WriteAllText(f, "x");
                    string d = Path.Combine(temp, "del-dir");
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, "y.txt"), "y");
                    FsUtil.DeletePermanent(new[] { f, d });
                    Assert(!File.Exists(f), "文件未删除");
                    Assert(!Directory.Exists(d), "目录未删除");
                });

                Test("文件移动与重命名", delegate
                {
                    string a = Path.Combine(temp, "mv-src.txt");
                    File.WriteAllText(a, "mv");
                    string b = Path.Combine(temp, "mv-dst.txt");
                    File.Move(a, b);
                    Assert(!File.Exists(a) && File.Exists(b), "移动失败");
                    string c = Path.Combine(temp, "mv-renamed.txt");
                    File.Move(b, c);
                    Assert(File.ReadAllText(c) == "mv", "重命名后内容丢失");
                    string uniq = FsUtil.UniquePath(temp, "mv-renamed.txt", false);
                    Assert(Path.GetFileName(uniq) == "mv-renamed (2).txt", "冲突名处理错误: " + uniq);
                });

                Test("搜索语法解析", delegate
                {
                    var q = SearchPanel.SearchQuery.Parse("报表 size:>1mb date:2026-11 ext:docx,xlsx");
                    Assert(q.Text == "报表", "关键字解析错误: " + q.Text);
                    Assert(q.MinSize == 1024 * 1024, "size 下界错误: " + q.MinSize);
                    Assert(q.From.Year == 2026 && q.From.Month == 11 && q.From.Day == 1, "月份起点错误: " + q.From);
                    Assert(q.To.Month == 11 && q.To.Day == 30, "月份终点错误: " + q.To);
                    Assert(q.Exts != null && q.Exts.Length == 2 && q.Exts[0] == "docx", "扩展名解析错误");
                    var f = new FileInfo(Path.Combine(temp, "报表-测试.docx"));
                    File.WriteAllBytes(f.FullName, new byte[2 * 1024 * 1024]);
                    File.SetLastWriteTime(f.FullName, new DateTime(2026, 11, 15, 10, 0, 0));
                    Assert(q.Match(f), "应命中却未命中");
                    var q2 = SearchPanel.SearchQuery.Parse("size:<10kb");
                    Assert(!q2.Match(f), "大小上限判断错误");
                    var q3 = SearchPanel.SearchQuery.Parse("ext:txt");
                    Assert(!q3.Match(f), "扩展名过滤错误");
                    f.Delete();
                });

                Test("配置读写", delegate
                {
                    string backup = AppPaths.ConfigFile + ".selftest.bak";
                    bool existed = File.Exists(AppPaths.ConfigFile);
                    if (existed) File.Copy(AppPaths.ConfigFile, backup, true);
                    try
                    {
                        AppConfig.Ai.Model = "selftest-model";
                        AppConfig.Ai.Temperature = 0.55;
                        AppConfig.Save();
                        AppConfig.Ai.Model = "";
                        AppConfig.Load();
                        Assert(AppConfig.Ai.Model == "selftest-model", "模型配置未往返");
                        Assert(Math.Abs(AppConfig.Ai.Temperature - 0.55) < 0.001, "温度未往返");
                    }
                    finally
                    {
                        if (existed) { File.Copy(backup, AppPaths.ConfigFile, true); File.Delete(backup); }
                        else { try { File.Delete(AppPaths.ConfigFile); } catch { } }
                        AppConfig.Load();   // 恢复内存态，避免自检值被后续保存写回
                    }
                });
            }
            catch (Exception ex)
            {
                _fail++;
                Report.AppendLine("自检框架异常: " + ex);
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }

            Report.AppendLine(new string('-', 60));
            Report.AppendLine(_fail == 0 ? "全部通过" : "失败 " + _fail + " 项");
            string file = Path.Combine(AppPaths.DataDir, "selftest.txt");
            try { File.WriteAllText(file, Report.ToString(), new UTF8Encoding(true)); } catch { }
            try { Console.WriteLine(Report.ToString()); } catch { }
            return _fail == 0 ? 0 : 1;
        }

        static void Test(string name, Action action)
        {
            try
            {
                action();
                Report.AppendLine("[通过] " + name);
            }
            catch (Exception ex)
            {
                _fail++;
                Report.AppendLine("[失败] " + name + " : " + ex.Message);
            }
        }

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
