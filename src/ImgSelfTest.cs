using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace AfmEst
{
    // --imgtest 文件1 [文件2 ...]：验证图片解码链（GDI+ → WIC）实际用了哪个引擎
    public static class ImgSelfTest
    {
        public static int Run(string[] args)
        {
            var sb = new StringBuilder();
            sb.AppendLine("AFM-EST 图片解码测试  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(new string('-', 60));
            var files = args.Where(a => !a.StartsWith("--") && File.Exists(a)).ToArray();
            if (files.Length == 0) sb.AppendLine("未提供存在的文件，用法：AFM-EST.exe --imgtest 图片1 图片2");
            int ok = 0, fail = 0;
            foreach (var f in files)
            {
                try
                {
                    using (var img = ImageLoader.Load(f))
                    {
                        sb.AppendLine(string.Format("[通过] {0}  {1} 引擎  {2}×{3}  {4}",
                            Path.GetFileName(f), ImageLoader.LastEngine, img.Width, img.Height, Fmt.Size(new FileInfo(f).Length)));
                        ok++;
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine(string.Format("[失败] {0}  {1}", Path.GetFileName(f), ex.Message));
                    fail++;
                }
            }
            sb.AppendLine(new string('-', 60));
            sb.AppendLine("通过 " + ok + " / 失败 " + fail);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "imgtest.txt"), sb.ToString(), Encoding.UTF8); } catch { }
            Console.Out.Write(sb.ToString());
            return fail == 0 ? 0 : 1;
        }
    }
}
