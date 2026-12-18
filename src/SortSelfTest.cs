using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    // --sorttest：验证两个窗格的列头点击（正序 / 倒序 / 原序三态）互不影响，
    // 以及列显隐设置按窗格独立生效，结果写 sorttest.txt
    public static class SortSelfTest
    {
        public static int Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("AFM-EST 排序 / 列设置测试  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(new string('-', 60));
            int fail = 0;

            string leftDir = Path.Combine(AppPaths.DataDir, "sorttest-left");
            string rightDir = Path.Combine(AppPaths.DataDir, "sorttest-right");
            string subDir = Path.Combine(leftDir, "sub");
            try
            {
                BuildSamples(leftDir, new[] { "c 文件.txt", "a 文件.txt", "b 文件.txt" }, new long[] { 4096 });
                BuildSamples(rightDir, new[] { "z 文件.txt", "x 文件.txt", "y 文件.txt" }, new long[0]);
                // 目录合计大小样例：sub 下 3 个 1500 字节文件，合计 4500
                Directory.CreateDirectory(subDir);
                for (int si = 0; si < 3; si++) File.WriteAllBytes(Path.Combine(subDir, "s" + si + ".bin"), new byte[1500]);
            }
            catch (Exception ex)
            {
                sb.AppendLine("准备样例失败: " + ex.Message);
                Write(sb);
                return 2;
            }

            MainForm form = null;
            string cfgBackup = null;
            bool cfgExisted = File.Exists(AppPaths.ConfigFile);
            try { if (cfgExisted) cfgBackup = File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8); } catch { }
            try
            {
                AppConfig.Load();
                IconCache.Init();
                form = new MainForm();
                form.Show();
                Pump(900);          // 等主窗口自己的启动导航跑完，再覆盖路径

                var left = form.LeftPane;
                var right = form.RightPane;
                sb.AppendLine("AppConfig 路径: 左=" + AppConfig.LeftPath + " 右=" + AppConfig.RightPath);
                sb.AppendLine("启动完成后：左=" + left.CurrentPath + "  右=" + right.CurrentPath);
                left.Navigate(leftDir);
                sb.AppendLine("Navigate 返回后立即读：左=" + left.CurrentPath);
                right.Navigate(rightDir);
                Pump(500);
                sb.AppendLine("导航后：左=" + left.CurrentPath + "  右=" + right.CurrentPath);
                sb.AppendLine("样例目录：" + leftDir + " / " + rightDir + "  存在=" + Directory.Exists(leftDir) + "/" + Directory.Exists(rightDir));

                // 左窗格：点“大小”一次 = 正序
                left.CycleSort(3);
                Pump(200);
                sb.AppendLine("左窗格 大小 第 1 次点击 → " + left.SortState + "（期望 3,1 正序）");
                string l1 = Names(left);
                if (left.SortState != "3,1") { sb.AppendLine("  [失败] 状态不是 3,1，实际 " + left.SortState); fail++; }
                if (!l1.EndsWith("big.bin")) { sb.AppendLine("  [失败] 正序时最大的文件应排在最后，实际: " + l1); fail++; }

                // 第 2 次 = 倒序
                left.CycleSort(3);
                Pump(200);
                sb.AppendLine("左窗格 大小 第 2 次点击 → " + left.SortState + "（期望 3,2 倒序）");
                string l2 = Names(left);
                if (left.SortState != "3,2") { sb.AppendLine("  [失败] 状态不是 3,2"); fail++; }
                if (l2 == l1) { sb.AppendLine("  [失败] 倒序与正序顺序相同: " + l2); fail++; }

                // 第 3 次 = 原序
                left.CycleSort(3);
                Pump(200);
                sb.AppendLine("左窗格 大小 第 3 次点击 → " + left.SortState + "（期望 3,0 原序）");
                string l3 = Names(left);
                if (left.SortState != "3,0") { sb.AppendLine("  [失败] 状态不是 3,0"); fail++; }
                if (!l3.StartsWith("sub | a 文件.txt")) { sb.AppendLine("  [失败] 原序应为 目录在前 + 名称自然序，实际: " + l3); fail++; }

                // 右窗格独立点“名称”一次 = 正序，左窗格状态不应被带动
                right.SortState = "0,0";
                right.CycleSort(0);
                Pump(200);
                sb.AppendLine("右窗格 名称 第 1 次点击 → " + right.SortState + "（期望 0,1 正序）");
                sb.AppendLine("  左窗格状态仍为 " + left.SortState + "（期望 3,0）");
                if (right.SortState != "0,1") { sb.AppendLine("  [失败] 右窗格状态错误"); fail++; }
                if (left.SortState != "3,0") { sb.AppendLine("  [失败] 左窗格被右窗格带动了"); fail++; }

                // 左右两窗格分别隐藏不同的列，互不影响
                left.ColumnVisibleState = "100";
                right.ColumnVisibleState = "001";
                Pump(200);
                sb.AppendLine("列显隐：左=" + left.ColumnVisibleState + "  右=" + right.ColumnVisibleState + "（期望 100 / 001）");
                if (left.ColumnVisibleState != "100" || right.ColumnVisibleState != "001")
                { sb.AppendLine("  [失败] 列显隐没有按窗格独立保存"); fail++; }

                int wl1 = left.List.Columns[1].Width, wl3 = left.List.Columns[3].Width;
                int wr1 = right.List.Columns[1].Width, wr3 = right.List.Columns[3].Width;
                sb.AppendLine(string.Format("列宽实测：左 日期={0} 大小={1}；右 日期={2} 大小={3}（隐藏的列宽应为 0）", wl1, wl3, wr1, wr3));
                if (wl1 == 0 || wl3 != 0) { sb.AppendLine("  [失败] 左窗格列显隐未生效"); fail++; }
                if (wr1 != 0 || wr3 == 0) { sb.AppendLine("  [失败] 右窗格列显隐未生效"); fail++; }

                // 表头文字应与列一一对应（隐藏后不错位）
                sb.AppendLine("左窗格表头: " + Headers(left) + "   可见列: 名称 + 修改日期");
                sb.AppendLine("右窗格表头: " + Headers(right) + "   可见列: 名称 + 大小");

                // 选中文件夹后应显示其下辖合计大小（4500 字节）
                ListViewItem subItem = null;
                foreach (ListViewItem it in left.List.Items)
                    if (it.Text == "sub") { subItem = it; break; }
                if (subItem == null) { sb.AppendLine("  [失败] 没找到 sub 目录行"); fail++; }
                else
                {
                    left.List.SelectedItems.Clear();
                    subItem.Selected = true;
                    left.List.Focus();
                    Pump(1500);
                    string cell = subItem.SubItems[3].Text;
                    string summary = left.SelectionSummary();
                    sb.AppendLine("选中 sub 后“大小”列 = " + (string.IsNullOrEmpty(cell) ? "(空)" : cell) + "（期望 " + Fmt.Size(4500) + "）");
                    sb.AppendLine("状态栏摘要: " + summary);
                    if (cell != Fmt.Size(4500)) { sb.AppendLine("  [失败] 文件夹合计大小未显示或数值不对"); fail++; }
                    if (summary.IndexOf("合计", StringComparison.Ordinal) < 0) { sb.AppendLine("  [失败] 状态栏没有合计大小"); fail++; }
                    left.List.SelectedItems.Clear();
                }

                // 选中磁盘根时应显示“已用空间”（无需扫全盘）
                try
                {
                    left.Navigate(FilePane.ComputerPath);
                    Pump(700);
                    ListViewItem driveItem = null;
                    foreach (ListViewItem it in left.List.Items)
                    {
                        var fi = it.Tag as FileItem;
                        if (fi != null && fi.FullPath == "D:\\") { driveItem = it; break; }
                    }
                    if (driveItem == null) sb.AppendLine("  [跳过] 列表里没有 D 盘（可能不存在）");
                    else
                    {
                        left.List.SelectedItems.Clear();
                        driveItem.Selected = true;
                        Pump(600);
                        var di = new DriveInfo("D:\\");
                        long expect = di.TotalSize - di.TotalFreeSpace;
                        string cell = driveItem.SubItems[3].Text;
                        sb.AppendLine("选中 D 盘后“大小”列 = " + (string.IsNullOrEmpty(cell) ? "(空)" : cell) + "（期望已用空间 " + Fmt.Size(expect) + "）");
                        if (cell != Fmt.Size(expect)) { sb.AppendLine("  [失败] 磁盘合计大小不正确"); fail++; }
                        left.List.SelectedItems.Clear();
                    }
                }
                catch (Exception ex) { sb.AppendLine("  [失败] 磁盘合计大小测试异常: " + ex.Message); fail++; }

                // 工具栏 AI 入口：面板折叠时应能自动展开并切到 AI 对话
                form.CollapseFunctionPanelForTest();
                Pump(300);
                bool collapsed = !form.FunctionPanelExpanded;
                form.OpenAiTab();
                Pump(400);
                sb.AppendLine("AI 入口：折叠成功=" + collapsed + " 展开后=" + form.FunctionPanelExpanded + " 当前标签=" + form.CurrentToolTab);
                if (!collapsed) { sb.AppendLine("  [跳过] 面板本来就没折叠"); }
                else if (!form.FunctionPanelExpanded || form.CurrentToolTab != "ai")
                { sb.AppendLine("  [失败] AI 按钮没有展开面板或没切到 AI 对话"); fail++; }

                // 导航树：网络 / 控制面板 / 回收站 三个系统位置要存在且能打开
                sb.AppendLine("导航树：网络=" + form.HasNavItem("网络") + " 控制面板=" + form.HasNavItem("控制面板") + " 回收站=" + form.HasNavItem("回收站"));
                if (!form.HasNavItem("网络") || !form.HasNavItem("控制面板") || !form.HasNavItem("回收站"))
                { sb.AppendLine("  [失败] 导航树缺少系统位置节点"); fail++; }

                // 导航树：展开后再次点击同一节点应折叠
                string toggle = form.NavToggleForTest("Tools (D:)");
                sb.AppendLine("导航折叠：" + toggle);
                if (toggle.IndexOf("第一次点击展开=True", StringComparison.Ordinal) < 0
                    || toggle.IndexOf("再次点击后展开=False", StringComparison.Ordinal) < 0)
                { sb.AppendLine("  [失败] 再次点击已展开节点没有折叠"); fail++; }

                // 控制面板条目可打开：能找到该 FolderItem 且有默认动词
                foreach (var pair in new[] { new[] { ShellNamespace.Recycle, "回收站" }, new[] { ShellNamespace.ControlPanel, "控制面板" }, new[] { ShellNamespace.Network, "网络" } })
                {
                    left.Navigate(pair[0]);
                    Pump(1200);
                    sb.AppendLine(pair[1] + "：路径=" + left.CurrentPath + "  条目=" + left.List.Items.Count);
                    if (left.CurrentPath != pair[0]) { sb.AppendLine("  [失败] 没有进入 " + pair[1]); fail++; }
                }
                left.Navigate(ShellNamespace.ControlPanel);
                Pump(1200);
                if (left.List.Items.Count > 0)
                {
                    left.List.Items[0].Selected = true;
                    var first = left.List.Items[0].Tag as FileItem;
                    int vc = first == null ? -1 : ShellNamespace.VerbCount(ShellNamespace.ControlPanel, first.FullPath, first.Name);
                    sb.AppendLine("控制面板首项：" + (first == null ? "?" : first.Name) + "  默认动词数=" + vc);
                    if (vc < 1) { sb.AppendLine("  [失败] 控制面板条目没有可执行动词（双击打不开）"); fail++; }
                }
                left.Navigate(leftDir);
                Pump(400);

                // 导航节点右键菜单项
                string menuDisk = form.NavMenuTexts("Tools (D:)");
                string menuNet = form.NavMenuTexts("网络");
                sb.AppendLine("右键菜单(磁盘)： " + menuDisk);
                sb.AppendLine("右键菜单(网络)： " + menuNet);
                if (menuDisk.IndexOf("在左窗格打开", StringComparison.Ordinal) < 0
                    || menuDisk.IndexOf("在右窗格打开", StringComparison.Ordinal) < 0
                    || menuDisk.IndexOf("复制路径", StringComparison.Ordinal) < 0
                    || menuDisk.IndexOf("属性", StringComparison.Ordinal) < 0)
                { sb.AppendLine("  [失败] 磁盘节点右键菜单缺少关键项"); fail++; }

                string menuRecycle = form.NavMenuTexts("回收站");
                sb.AppendLine("右键菜单(回收站)： " + menuRecycle);
                if (menuRecycle.IndexOf("清空回收站", StringComparison.Ordinal) < 0)
                { sb.AppendLine("  [失败] 回收站节点缺少“清空回收站”"); fail++; }
                if (menuRecycle.IndexOf("深度清理", StringComparison.Ordinal) < 0)
                { sb.AppendLine("  [失败] 回收站节点缺少“深度清理”"); fail++; }

                // 窗格右键“打开所在的位置”：文件 → 所在目录并选中它；文件夹 → 父目录并选中它
                left.Navigate(subDir);
                Pump(300);
                left.SelectPath(Path.Combine(subDir, "s0.bin"));
                left.RevealSelected();
                Pump(300);
                string selName = "";
                if (left.List.SelectedItems.Count > 0) selName = Convert.ToString(left.List.SelectedItems[0].Text);
                sb.AppendLine("打开所在位置(文件)：当前=" + left.CurrentPath + " 选中=" + selName);
                if (!string.Equals(left.CurrentPath, subDir, StringComparison.OrdinalIgnoreCase) || selName != "s0.bin")
                { sb.AppendLine("  [失败] 文件定位不正确"); fail++; }

                left.Navigate(leftDir);
                Pump(300);
                left.SelectPath(subDir);
                left.RevealSelected();
                Pump(300);
                selName = left.List.SelectedItems.Count > 0 ? Convert.ToString(left.List.SelectedItems[0].Text) : "";
                sb.AppendLine("打开所在位置(文件夹)：当前=" + left.CurrentPath + " 选中=" + selName);
                if (!string.Equals(left.CurrentPath, leftDir, StringComparison.OrdinalIgnoreCase) || selName != "sub")
                { sb.AppendLine("  [失败] 文件夹定位不正确"); fail++; }

                // 拖到右侧标签：预览 / 对比 / AI 对话 / 工具
                string pdf = Path.Combine(AppPaths.DataDir, "demo", "sample.pdf");
                string docx = Path.Combine(AppPaths.DataDir, "demo", "sample.docx");
                string t1 = Path.Combine(leftDir, "a 文件.txt");
                string t2 = Path.Combine(leftDir, "b 文件.txt");
                sb.AppendLine("拖放-预览：" + form.DropOnPanelForTest("预览", new[] { pdf }));
                sb.AppendLine("拖放-对比：" + form.DropOnPanelForTest("对比", new[] { t1, t2 }));
                sb.AppendLine("拖放-AI ：" + form.DropOnPanelForTest("AI 对话", new[] { docx }));
                sb.AppendLine("拖放-工具：" + form.DropOnPanelForTest("工具", new[] { pdf }));
                if (form.DropOnPanelForTest("预览", new[] { pdf }).IndexOf("当前页=preview", StringComparison.Ordinal) < 0
                    || form.DropOnPanelForTest("对比", new[] { t1, t2 }).IndexOf("当前页=diff", StringComparison.Ordinal) < 0
                    || form.DropOnPanelForTest("AI 对话", new[] { docx }).IndexOf("当前页=ai", StringComparison.Ordinal) < 0
                    || form.DropOnPanelForTest("工具", new[] { pdf }).IndexOf("当前页=tools", StringComparison.Ordinal) < 0)
                { sb.AppendLine("  [失败] 拖到右侧标签没有切到对应功能页"); fail++; }
            }
            catch (Exception ex)
            {
                sb.AppendLine("测试异常: " + ex);
                fail++;
            }
            finally
            {
                try { if (form != null) { form.Close(); form.Dispose(); } } catch { }
                // 测试会借用主窗口（关闭时会写 config），这里把用户原配置还原
                try
                {
                    if (cfgExisted && cfgBackup != null) File.WriteAllText(AppPaths.ConfigFile, cfgBackup, new UTF8Encoding(false));
                    else if (!cfgExisted) File.Delete(AppPaths.ConfigFile);
                    AppConfig.Load();
                }
                catch { }
                try { if (Directory.Exists(leftDir)) Directory.Delete(leftDir, true); } catch { }
                try { if (Directory.Exists(rightDir)) Directory.Delete(rightDir, true); } catch { }
            }

            sb.AppendLine(new string('-', 60));
            sb.AppendLine(fail == 0 ? "全部通过" : "失败 " + fail + " 项");
            Write(sb);
            Console.Out.Write(sb.ToString());
            return fail == 0 ? 0 : 1;
        }

        static void Write(StringBuilder sb)
        {
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "sorttest.txt"), sb.ToString(), Encoding.UTF8); } catch { }
        }

        static void Pump(int ms)
        {
            var end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }
        }

        static string Names(FilePane pane)
        {
            var names = new List<string>();
            foreach (ListViewItem it in pane.List.Items) names.Add(it.Text);
            return string.Join(" | ", names.ToArray());
        }

        static string Headers(FilePane pane)
        {
            var heads = new List<string>();
            foreach (ColumnHeader c in pane.List.Columns) heads.Add(c.Text + "(" + c.Width + ")");
            return string.Join(", ", heads.ToArray());
        }

        static void BuildSamples(string dir, string[] names, long[] sizes)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            int i = 0;
            foreach (var n in names)
            {
                string p = Path.Combine(dir, n);
                File.WriteAllText(p, "x");
                File.SetLastWriteTime(p, new DateTime(2026, 1, 1).AddDays(i++));
            }
            foreach (var s in sizes)
            {
                string p = Path.Combine(dir, "big.bin");
                using (var fs = File.Create(p)) fs.SetLength(Math.Max(1024, s));
                File.SetLastWriteTime(p, new DateTime(2025, 12, 31));
            }
        }
    }
}
