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
    /// 这里只放程序自己的配置、日志、自检输出和运行结果，不含任何用户文件。
    /// 清理策略分三档：
    ///   一等（永不自动删）：config.json 以及用户真正想要的运行结果（歌单、同名不同歌手、重复清单、统计、搜索结果）
    ///   二等（过期删）：自检/诊断输出（各种 xxx.txt、截图 png），默认 3 天
    ///   三等（随时删）：临时/备份文件、0 字节残留，默认 7 天
    /// </summary>
    public static class DataJanitor
    {
        // 永远保留：设置 + 用户要的结果
        static readonly string[] KeepNames =
        {
            "config.json", "afm-est.log",
            "搜索结果.txt", "重复歌曲.txt", "重复文件.txt", "同名不同歌手.txt", "歌单.txt", "文件类型统计.txt",
            "对比报告.txt"
        };

        static readonly string[] DiagExts = { ".txt", ".png", ".jpg", ".jpeg" };

        static bool IsKeep(string name)
        {
            return KeepNames.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        }

        public static string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("数据目录：" + AppPaths.DataDir);
            sb.AppendLine("（只放程序自己的东西，你的文件一个都不在这里；整个目录删掉也只是丢设置，不会丢文件）");
            sb.AppendLine();
            int cfgN = 0, resN = 0, diagN = 0, tmpN = 0; long cfgS = 0, resS = 0, diagS = 0, tmpS = 0;
            var results = new List<string>();
            try
            {
                foreach (string f in Directory.EnumerateFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(f);
                    long len = 0; try { len = new FileInfo(f).Length; } catch { }
                    if (string.Equals(name, "config.json", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "afm-est.log", StringComparison.OrdinalIgnoreCase)) { cfgN++; cfgS += len; }
                    else if (IsKeep(name)) { resN++; resS += len; results.Add(name); }
                    else if (len == 0 || name.EndsWith(".tmp") || name.EndsWith(".bak")) { tmpN++; tmpS += len; }
                    else { diagN++; diagS += len; }
                }
            }
            catch { }
            sb.AppendLine("现在的内容：");
            sb.AppendLine("  设置与日志　" + cfgN + " 个，" + Fmt.Size(cfgS) + "（config.json 存窗格路径、主题、列宽、AI 模型、换行开关；afm-est.log 存启动耗时与卡顿记录）");
            sb.AppendLine("  运行结果　　" + resN + " 个，" + Fmt.Size(resS)
                          + (results.Count == 0 ? "" : "（" + string.Join("、", results.ToArray()) + "）")
                          + " 这类不会自动删，除非你手动清");
            sb.AppendLine("  自检/诊断　　" + diagN + " 个，" + Fmt.Size(diagS) + "（各命令行开关留下的现场，超过 3 天自动删）");
            sb.AppendLine("  临时/残留　　" + tmpN + " 个，" + Fmt.Size(tmpS) + "（超过 7 天或 0 字节的自动删）");
            return sb.ToString();
        }

        /// <summary>
        /// 自动清理：启动时无声跑一次。
        /// 自检/诊断输出超过 3 天、临时与 0 字节残留超过 7 天就删；日志超过 2 MB 轮转一次。
        /// config.json 和各类运行结果永远不动。
        /// </summary>
        public static void AutoClean()
        {
            try
            {
                int removed = 0; long freed = 0;
                DateTime now = DateTime.Now;
                foreach (string f in Directory.EnumerateFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(f);
                    if (IsKeep(name)) continue;
                    long len = 0; DateTime t;
                    try { len = new FileInfo(f).Length; t = File.GetLastWriteTime(f); }
                    catch { continue; }
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    bool tmp = len == 0 || ext == ".tmp" || ext == ".bak";
                    bool diag = DiagExts.Contains(ext);
                    if (!tmp && !diag) continue;                     // 不认识的东西一律不动
                    double days = (now - t).TotalDays;
                    double limit = tmp ? 7 : 3;
                    if (days < limit) continue;
                    try { File.Delete(f); removed++; freed += len; } catch { }
                }
                RotateLog();
                if (removed > 0) Log.Info("[数据] 自动清理 " + removed + " 个过期文件，释放 " + Fmt.Size(freed));
            }
            catch { }
        }

        // 日志超过 2 MB 就另存一份 .1（只留一份旧的），避免日志无限长拖慢启动
        static void RotateLog()
        {
            try
            {
                string log = AppPaths.LogFile;
                if (string.IsNullOrEmpty(log) || !File.Exists(log)) return;
                if (new FileInfo(log).Length < 2 * 1024 * 1024) return;
                string bak = log + ".1";
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(log, bak);
            }
            catch { }
        }

        /// <summary>手动清理：删掉全部自检/诊断输出、临时文件、残留空文件；设置与运行结果保留。</summary>
        public static string Clean(bool alsoShots)
        {
            var sb = new StringBuilder();
            int removed = 0; long freed = 0;
            var errors = new List<string>();
            try
            {
                foreach (string f in Directory.EnumerateFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(f);
                    if (IsKeep(name)) continue;
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (!(DiagExts.Contains(ext) || ext == ".tmp" || ext == ".bak" || ext == "")) continue;
                    try { long len = new FileInfo(f).Length; File.Delete(f); removed++; freed += len; }
                    catch (Exception ex) { errors.Add(name + "：" + ex.Message); }
                }
            }
            catch { }
            if (alsoShots)
            {
                try
                {
                    string shots = Path.Combine(AppPaths.ExeDir, "_shots");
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
                sb.AppendLine("有 " + errors.Count + " 个没删掉（多半被占用）：");
                foreach (string e in errors.Take(5)) sb.AppendLine("  " + e);
            }
            sb.AppendLine("设置（config.json）、日志和各类运行结果（歌单、同名不同歌手、重复清单、文件类型统计、搜索结果）都保留了。");
            try { Log.Info("[数据] " + sb.ToString().Replace("\r\n", " ")); } catch { }
            return sb.ToString();
        }

        /// <summary>设置面板里用的入口：先说明，再问要不要清理。</summary>
        public static void ShowDialog(IWin32Window owner)
        {
            string info = Describe();
            if (!Msg.YesNo(info + "\r\n现在清理自检/诊断输出和临时文件吗？（不影响设置、运行结果和任何用户文件）"))
            {
                Msg.Info(info);
                return;
            }
            string result = Clean(false);
            Msg.Info(info + "\r\n" + result + "\r\n" + Describe());
        }
    }
}