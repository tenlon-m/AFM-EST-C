using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 数据目录（AFM-EST-data）的说明与清理。
    /// 这里只放程序自己的配置、日志和自检产物，不含用户文件，删掉也不会丢任何东西。
    /// </summary>
    public static class DataJanitor
    {
        // 这些是“运行产物”，随时可删
        static readonly string[] JunkPatterns =
        {
            "*.log", "*.txt", "*.tmp", "*.bak", "*.png", "*.jpg"
        };

        // 这些是必须保留的
        static readonly string[] KeepNames = { "config.json", "favorites.json", "history.json" };

        public static string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("数据目录：" + AppPaths.DataDir);
            sb.AppendLine();
            sb.AppendLine("它的作用（只放程序自己的东西，你的文件不在里面）：");
            sb.AppendLine("  config.json        你的设置：窗格路径、主题、列宽、AI 模型、自动换行开关等");
            sb.AppendLine("  *.log              运行日志，排查问题用");
            sb.AppendLine("  *.txt              自检/诊断和运行产物：重复歌曲.txt、同名不同歌手.txt、歌单.txt、");
            sb.AppendLine("                     文件类型统计.txt、搜索与对比结果等");
            sb.AppendLine("  临时文件           导出/转换过程中的中间文件，正常结束后会自动删，异常中断可能残留");
            sb.AppendLine();
            long total = 0; int files = 0;
            try
            {
                foreach (string f in Directory.EnumerateFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly))
                {
                    files++;
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            sb.AppendLine("现在占用：" + files + " 个文件，" + Fmt.Size(total) + "。");
            return sb.ToString();
        }

        /// <summary>
        /// 自动清理：启动时无声跑一次，只删“过期且一定没用”的东西。
        /// 临时/备份文件超过 7 天、诊断产物超过 30 天就删；config.json、收藏、历史永远不动。
        /// </summary>
        public static void AutoClean()
        {
            try
            {
                int removed = 0; long freed = 0;
                DateTime now = DateTime.Now;
                foreach (string f in Directory.EnumerateFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(f).ToLowerInvariant();
                    if (KeepNames.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))) continue;
                    bool temp = name.EndsWith(".tmp") || name.EndsWith(".bak");
                    bool diag = name.EndsWith(".txt");
                    bool shot = name.EndsWith(".png") || name.EndsWith(".jpg");
                    if (!temp && !diag && !shot) continue;
                    DateTime t;
                    try { t = File.GetLastWriteTime(f); } catch { continue; }
                    double days = (now - t).TotalDays;
                    if (temp && days < 7) continue;
                    if (diag && days < 30) continue;
                    if (shot && days < 30) continue;
                    try { long len = new FileInfo(f).Length; File.Delete(f); removed++; freed += len; } catch { }
                }
                if (removed > 0) Log.Info("[数据] 自动清理 " + removed + " 个过期文件，释放 " + Fmt.Size(freed));
            }
            catch { }
        }

        /// <summary>清理：删掉日志、诊断产物、临时文件；config.json 和收藏/历史都不动。</summary>
        public static string Clean(bool alsoShots)
        {
            var sb = new StringBuilder();
            int removed = 0; long freed = 0;
            var errors = new List<string>();
            foreach (string pattern in JunkPatterns)
            {
                IEnumerable<string> list;
                try { list = Directory.EnumerateFiles(AppPaths.DataDir, pattern, SearchOption.TopDirectoryOnly); }
                catch { continue; }
                foreach (string f in list)
                {
                    string name = Path.GetFileName(f).ToLowerInvariant();
                    if (KeepNames.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))) continue;
                    // 保留最近一份日志，方便出问题还能看
                    if (name.EndsWith(".log")) continue;
                    try
                    {
                        long len = new FileInfo(f).Length;
                        File.Delete(f);
                        removed++; freed += len;
                    }
                    catch (Exception ex) { errors.Add(Path.GetFileName(f) + "：" + ex.Message); }
                }
            }
            if (alsoShots)
            {
                string shots = Path.Combine(AppPaths.ExeDir, "_shots");
                try
                {
                    if (Directory.Exists(shots))
                        foreach (string f in Directory.EnumerateFiles(shots, "*", SearchOption.AllDirectories))
                        {
                            try { long len = new FileInfo(f).Length; File.Delete(f); removed++; freed += len; } catch { }
                        }
                }
                catch { }
            }
            sb.AppendLine("已清理 " + removed + " 个文件，释放 " + Fmt.Size(freed) + "。");
            if (errors.Count > 0)
            {
                sb.AppendLine("有 " + errors.Count + " 个没删掉：");
                foreach (string e in errors.Take(5)) sb.AppendLine("  " + e);
            }
            sb.AppendLine("设置文件 config.json 与收藏、历史记录都保留了。");
            try { Log.Info("[数据] " + sb.ToString().Replace("\r\n", " ")); } catch { }
            return sb.ToString();
        }

        /// <summary>设置面板里用的入口：先说明，再问要不要清理。</summary>
        public static void ShowDialog(IWin32Window owner)
        {
            string info = Describe();
            if (!Msg.YesNo(info + "\r\n要现在清理日志、诊断产物和临时文件吗？（不影响任何用户文件）"))
            {
                Msg.Info(info);
                return;
            }
            string result = Clean(false);
            Msg.Info(info + "\r\n" + result);
        }
    }
}