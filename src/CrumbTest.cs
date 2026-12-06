using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 面包屑自检（--crtest）：不开窗口，直接验证分段、折叠、下拉菜单内容与点击跳转。
    /// </summary>
    static class CrumbSelfTest
    {
        public static int Run(string[] args)
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<bool, string> Check = delegate (bool ok, string what)
            {
                if (ok) { pass++; sb.AppendLine("[通过] " + what); }
                else { fail++; sb.AppendLine("[失败] " + what); }
            };

            var crumb = new BreadCrumb { Width = 900, Height = 26 };
            string lastNav = null;
            crumb.NavigateRequested += delegate (string p) { lastNav = p; };

            // 1 分段
            crumb.SetPath(@"D:\MyApp\Novel_Reader\publish-v2");
            Check(crumb.SegLabelCountFor(@"D:\MyApp\Novel_Reader\publish-v2") == 4, "本地路径拆成 4 段（D: / MyApp / Novel_Reader / publish-v2）");
            Check(crumb.SegLabelCountFor(FilePane.ComputerPath) == 1, "「此电脑」单段");
            Check(crumb.SegLabelCountFor(@"\\srv\share\a\b") == 3, "UNC 路径拆成 3 段（srv\\share / a / b）");

            // 2 宽宽够时不折叠
            crumb.SetPath(@"D:\MyApp\Novel_Reader\publish-v2");
            Check(crumb.HiddenCount == 0, "宽度 900 时不折叠（HiddenCount=0）");

            // 3 窄宽度折叠，且「…」里是被折掉的上级
            crumb.Width = 300;
            Application.DoEvents();
            crumb.SetPath(@"D:\MyApp\Novel_Reader\publish-v2");
            var hidden = crumb.PeekHiddenLabels();
            sb.AppendLine("  宽 300 时折叠段: " + string.Join(" / ", hidden));
            Check(crumb.HiddenCount > 0, "宽度不足时折叠出「…」（HiddenCount=" + crumb.HiddenCount + "）");
            Check(hidden.Length > 0 && hidden[0] == "D:", "折叠的第 1 段是 D:");
            var hm = crumb.PeekHiddenMenuLabels();
            sb.AppendLine("  「…」菜单: " + string.Join(" , ", hm));
            Check(hm.Length == crumb.HiddenCount && (hm.Length == 0 || hm[0] == "D:"), "「…」下拉列出被折掉的上级（" + hm.Length + " 项）");
            crumb.Width = 900;
            Application.DoEvents();

            // 4 段下拉菜单：列出子文件夹
            var items = crumb.PeekMenuLabels(@"D:\MyApp");
            sb.AppendLine("  D:\\MyApp 下拉: " + string.Join(" , ", items));
            Check(Array.IndexOf(items, "Novel_Reader") >= 0, "点 MyApp 的下拉里有 Novel_Reader");
            Check(Array.IndexOf(items, "AFM-EST文件管理器") >= 0, "点 MyApp 的下拉里有 AFM-EST文件管理器");

            // 5 盘符下拉（此电脑段）
            string[] drives = crumb.PeekMenuLabels(FilePane.ComputerPath);
            sb.AppendLine("  盘符下拉: " + string.Join(" , ", drives));
            Check(drives.Length > 0 && drives[0].IndexOf("(灰)") < 0, "「此电脑」下拉列出盘符（" + drives.Length + " 个）");

            // 6 空目录提示
            string empty = Path.Combine(Path.GetTempPath(), "afmest-crumb-empty-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            try
            {
                Directory.CreateDirectory(empty);
                var e2 = crumb.PeekMenuLabels(empty);
                Check(e2.Length == 1 && e2[0].IndexOf("灰") > 0, "空文件夹下拉显示灰色「（没有子文件夹）」");
            }
            finally { try { Directory.Delete(empty, true); } catch { } }

            // 7 点下拉里的条目会跳转
            lastNav = null;
            int idx = Array.IndexOf(items, "Novel_Reader");
            bool clicked = crumb.TryClickMenu(@"D:\MyApp", idx);
            Check(clicked && lastNav != null, "点下拉条目触发跳转（回调收到: " + (lastNav ?? "无") + "）");
            Check(string.Equals(lastNav, @"D:\MyApp\Novel_Reader", StringComparison.OrdinalIgnoreCase), "跳转目标是 D:\\MyApp\\Novel_Reader");

            // 8 特殊路径不崩
            foreach (var p in new string[] { "", @"Z:\nonexist\x", "::computer" })
            {
                try { var t = crumb.PeekMenuLabels(p); Check(true, "特殊路径不崩: 「" + p + "」→ " + t.Length + " 项"); }
                catch (Exception ex) { Check(false, "特殊路径崩了: 「" + p + "」→ " + ex.Message); }
            }

            crumb.Dispose();
            sb.Insert(0, "面包屑自检 " + (fail == 0 ? "全部通过" : (fail + " 项失败")) + "：通过 " + pass + " / 共 " + (pass + fail) + "\r\n\r\n");
            string file = Path.Combine(AppPaths.DataDir, "crtest.txt");
            try { File.WriteAllText(file, sb.ToString(), Encoding.UTF8); } catch { }
            return fail == 0 ? 0 : 1;
        }
    }
}