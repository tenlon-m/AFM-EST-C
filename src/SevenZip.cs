using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace AfmEst
{
    // 7-Zip 引擎封装：RAR / 7Z / TAR / GZ 等的目录列表与解压
    public static class SevenZip
    {
        static string _exe;
        static bool _probed;

        public static string ExePath
        {
            get
            {
                if (_probed) return _exe;
                _probed = true;
                var cand = new List<string>();
                cand.Add(Path.Combine(AppPaths.ExeDir, "7z.exe"));
                cand.Add(Path.Combine(AppPaths.ExeDir, "7za.exe"));
                cand.Add(@"C:\Program Files\7-Zip\7z.exe");
                cand.Add(@"C:\Program Files (x86)\7-Zip\7z.exe");
                string pf = Environment.GetEnvironmentVariable("ProgramW6432");
                if (!string.IsNullOrEmpty(pf)) cand.Add(Path.Combine(pf, "7-Zip", "7z.exe"));
                foreach (var c in cand) { try { if (File.Exists(c)) { _exe = c; return _exe; } } catch { } }
                string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var d in pathVar.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(d)) continue;
                    try
                    {
                        string p = Path.Combine(d.Trim(), "7z.exe");
                        if (File.Exists(p)) { _exe = p; return _exe; }
                    }
                    catch { }
                }
                return null;
            }
        }

        public static bool Available { get { return ExePath != null; } }

        public class Entry
        {
            public string Name;
            public long Size;
            public long Packed;
            public DateTime Modified;
            public bool IsDir;
        }

        static ProcessStartInfo Psi(string args)
        {
            var psi = new ProcessStartInfo(ExePath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.WorkingDirectory = Path.GetDirectoryName(ExePath);
            return psi;
        }

        public static List<Entry> List(string archive)
        {
            var list = new List<Entry>();
            if (!Available) throw new InvalidOperationException("未找到 7-Zip 引擎（7z.exe）。请把 7z.exe 放到程序目录，或安装 7-Zip。");
            string full = Path.GetFullPath(archive);
            using (var p = Process.Start(Psi("l -sccUTF-8 -slt -y -p- \"" + full + "\"")))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode >= 2)
                    throw new IOException("7-Zip 无法读取该压缩包：" + (string.IsNullOrWhiteSpace(stderr) ? "退出码 " + p.ExitCode : stderr.Trim()));
                var cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in stdout.Replace("\r\n", "\n").Split('\n'))
                {
                    string line = raw.TrimEnd();
                    if (line.Length == 0)
                    {
                        if (cur.ContainsKey("Path") && cur.ContainsKey("Size")) AddEntry(list, cur);
                        cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        continue;
                    }
                    int eq = line.IndexOf(" = ");
                    if (eq <= 0) continue;
                    cur[line.Substring(0, eq).Trim()] = line.Substring(eq + 3);
                }
                if (cur.ContainsKey("Path") && cur.ContainsKey("Size")) AddEntry(list, cur);
            }
            return list;
        }

        static void AddEntry(List<Entry> list, Dictionary<string, string> d)
        {
            var e = new Entry();
            e.Name = d["Path"];
            long v;
            e.Size = long.TryParse(d.ContainsKey("Size") ? d["Size"] : "0", out v) ? v : 0;
            e.Packed = long.TryParse(d.ContainsKey("Packed Size") ? d["Packed Size"] : "0", out v) ? v : 0;
            DateTime t;
            if (d.ContainsKey("Modified") && DateTime.TryParse(d["Modified"], out t)) e.Modified = t;
            string attr = d.ContainsKey("Attributes") ? d["Attributes"] : "";
            e.IsDir = attr.StartsWith("D") || e.Name.EndsWith("/") || e.Name.EndsWith("\\");
            list.Add(e);
        }

        public static bool ExtractAll(string archive, string destDir, out string error)
        {
            error = null;
            if (!Available) { error = "未找到 7-Zip 引擎"; return false; }
            Directory.CreateDirectory(destDir);
            using (var p = Process.Start(Psi("-sccUTF-8 x -y -p- -o\"" + Path.GetFullPath(destDir) + "\" \"" + Path.GetFullPath(archive) + "\"")))
            {
                string err = p.StandardError.ReadToEnd();
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) { error = string.IsNullOrWhiteSpace(err) ? "解压失败（退出码 " + p.ExitCode + "）" : err.Trim(); return false; }
            }
            return true;
        }

        public static bool ExtractOne(string archive, string entry, string destDir, out string error)
        {
            error = null;
            if (!Available) { error = "未找到 7-Zip 引擎"; return false; }
            Directory.CreateDirectory(destDir);
            using (var p = Process.Start(Psi("-sccUTF-8 x -y -p- -o\"" + Path.GetFullPath(destDir) + "\" \"" + Path.GetFullPath(archive) + "\" \"" + entry + "\"")))
            {
                string err = p.StandardError.ReadToEnd();
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) { error = string.IsNullOrWhiteSpace(err) ? "解压失败" : err.Trim(); return false; }
            }
            return true;
        }
    }
}
