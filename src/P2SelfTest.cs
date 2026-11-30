using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AfmEst
{
    // --p2test 文件1 [文件2 ...]：验证 P2 引擎（7z/rar 列表、Office/PDF 解析、文件占用检测）
    public static class P2SelfTest
    {
        public static int Run(string[] args)
        {
            var sb = new StringBuilder();
            sb.AppendLine("AFM-EST P2 引擎测试  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("7-Zip 引擎: " + (SevenZip.Available ? SevenZip.ExePath : "未找到"));
            sb.AppendLine(new string('-', 60));

            var files = args.Where(a => !a.StartsWith("--") && File.Exists(a)).ToArray();
            bool doUnlock = args.Any(a => string.Equals(a, "--unlock", StringComparison.OrdinalIgnoreCase));
            if (files.Length == 0) sb.AppendLine("未提供存在的文件，用法：AFM-EST.exe --p2test 文件1 文件2");

            int ok = 0, fail = 0;
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                try
                {
                    if (FilePane.IsArchive(f))
                    {
                        var list = SevenZip.List(f);
                        var head = string.Join(", ", list.Take(5).Select(e => e.Name + (e.IsDir ? "/" : " (" + Fmt.Size(e.Size) + ")")));
                        sb.AppendLine(string.Format("[通过] 压缩包 {0}  条目 {1}  {2}", Path.GetFileName(f), list.Count, head));
                        ok++;
                        continue;
                    }
                    if (OfficePreview.IsWord(ext))
                    {
                        int paras, tables;
                        string text = OfficePreview.ReadDocxText(f, out paras, out tables);
                        sb.AppendLine(string.Format("[通过] Word {0}  段落 {1} 表格 {2}  预览 {3} 字",
                            Path.GetFileName(f), paras, tables, text.Length));
                        sb.AppendLine(Indent(text, 300));
                        ok++;
                        continue;
                    }
                    if (OfficePreview.IsSheet(ext))
                    {
                        var names = OfficePreview.SheetNames(f);
                        var sheet = OfficePreview.ReadSheet(f, 0, 6, 4);
                        sb.AppendLine(string.Format("[通过] Excel {0}  工作表 {1} ({2})  前 6×4 单元格 {3} 行",
                            Path.GetFileName(f), names.Count, string.Join("/", names), sheet.Rows.Count));
                        ok++;
                        continue;
                    }
                    if (OfficePreview.IsSlide(ext))
                    {
                        int slides;
                        string text = OfficePreview.ReadPptxText(f, out slides);
                        sb.AppendLine(string.Format("[通过] PPT {0}  页数 {1}  提取 {2} 字", Path.GetFileName(f), slides, text.Length));
                        sb.AppendLine(Indent(text, 300));
                        ok++;
                        continue;
                    }
                    if (ext == ".pdf")
                    {
                        var info = PdfPreview.Read(f);
                        sb.AppendLine(string.Format("[通过] PDF {0}  页数 {1}  {2}×{3} pt  标题 “{4}”  加密 {5}",
                            Path.GetFileName(f), info.Pages, (int)info.WidthPt, (int)info.HeightPt, info.Title, info.Encrypted));
                        var thumb = PdfPreview.TryShellThumbnail(f, 400, 400);
                        sb.AppendLine("        系统缩略图: " + (thumb == null ? "无（走信息预览）" : thumb.Width + "×" + thumb.Height));
                        if (thumb != null) thumb.Dispose();
                        ok++;
                        continue;
                    }
                    bool busy = FileLock.IsBusy(f);
                    sb.AppendLine(string.Format("[通过] 占用检测 {0}  {1}", Path.GetFileName(f), busy ? "被占用" : "空闲"));
                    if (busy)
                    {
                        var holders = FileLock.Who(new[] { f });
                        foreach (var h in holders)
                            sb.AppendLine(string.Format("        占用者: {0} (PID {1})  {2}", h.Name, h.Pid, h.Path));
                        if (doUnlock)
                        {
                            int n = FileLock.Kill(holders);
                            System.Threading.Thread.Sleep(300);
                            sb.AppendLine(string.Format("        已结束 {0} 个进程，解除后状态: {1}", n, FileLock.IsBusy(f) ? "仍被占用" : "已解除"));
                        }
                    }
                    ok++;
                }
                catch (Exception ex)
                {
                    sb.AppendLine(string.Format("[失败] {0}  {1}", Path.GetFileName(f), ex.Message));
                    fail++;
                }
            }

            sb.AppendLine(new string('-', 60));
            sb.AppendLine("通过 " + ok + " / 失败 " + fail);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "p2test.txt"), sb.ToString(), Encoding.UTF8); } catch { }
            Console.Out.Write(sb.ToString());
            return fail == 0 ? 0 : 1;
        }

        static string Indent(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "        （空）";
            text = text.Replace("\r", "").Replace("\n", " ⏎ ");
            if (text.Length > max) text = text.Substring(0, max) + "…";
            return "        " + text;
        }
    }
}
