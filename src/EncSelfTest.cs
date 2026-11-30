using System;
using System.IO;
using System.Text;

namespace AfmEst
{
    // 编码探测自检：AFM-EST.exe --enctest [文件]
    // 不带参数跑内置用例；带文件时额外给出该文件的探测结果和三种候选编码的解码样本，
    // 便于排查“某个文件预览仍是乱码”时到底被判成了什么编码。
    public static class EncSelfTest
    {
        public static int Run(string[] args)
        {
            var sb = new StringBuilder();
            int fail = 0;
            sb.AppendLine("AFM-EST 编码探测自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(new string('-', 60));

            string temp = Path.Combine(Path.GetTempPath(), "afmest-enc-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(temp);
            try
            {
                Check(sb, ref fail, "UTF-8 无 BOM", Path.Combine(temp, "a.txt"), "中文测试 UTF-8", new UTF8Encoding(false), 65001);
                Check(sb, ref fail, "UTF-8 带 BOM", Path.Combine(temp, "b.txt"), "中文测试 UTF-8 BOM", new UTF8Encoding(true), 65001);
                Check(sb, ref fail, "GBK 短文本", Path.Combine(temp, "c.txt"), "中文测试 GBK", Encoding.GetEncoding(936), 54936);
                Check(sb, ref fail, "UTF-16 LE 带 BOM", Path.Combine(temp, "d.txt"), "中文测试 UTF-16LE", Encoding.Unicode, 1200);
                Check(sb, ref fail, "UTF-16 BE 带 BOM", Path.Combine(temp, "e.txt"), "中文测试 UTF-16BE", Encoding.BigEndianUnicode, 1201);

                // 关键回归：前 5 KB 全英文、中文在后面的 GBK 文件
                string late = Path.Combine(temp, "f.txt");
                File.WriteAllText(late, new string('A', 5000) + "\r\n中文排在很后面\r\n", Encoding.GetEncoding(936));
                Encoding el; bool tl; long sl;
                string rl = TextFile.ReadText(late, 200000, out el, out tl, out sl);
                bool okLate = rl.Contains("中文排在很后面") && el.CodePage != 65001;
                sb.AppendLine((okLate ? "[通过] " : "[失败] ") + "GBK 长英文前缀：判定 " + el.CodePage + "，中文" + (rl.Contains("中文排在很后面") ? "正确" : "乱码"));
                if (!okLate) fail++;

                // 关键回归：600 KB 上限正好切在汉字中间
                string cut = Path.Combine(temp, "g.txt");
                File.WriteAllText(cut, "A" + new string('中', 300000), new UTF8Encoding(false));
                Encoding ec; bool tc; long sc;
                string rc = TextFile.ReadText(cut, 600 * 1024, out ec, out tc, out sc);
                bool okCut = ec.CodePage == 65001 && rc.IndexOf('\uFFFD') < 0 && rc.StartsWith("A中中");
                sb.AppendLine((okCut ? "[通过] " : "[失败] ") + "600KB 截断在半个汉字处：判定 " + ec.CodePage + "，末尾乱码=" + (rc.IndexOf('\uFFFD') >= 0));
                if (!okCut) fail++;

                // 无 BOM 的 UTF-16（ASCII 为主）
                string nb = Path.Combine(temp, "h.txt");
                File.WriteAllBytes(nb, new UnicodeEncoding(false, false).GetBytes("Hello AFM-EST 12345"));
                Encoding en; bool tn; long sn;
                string rn = TextFile.ReadText(nb, 200000, out en, out tn, out sn);
                bool okNb = en.CodePage == 1200 && rn == "Hello AFM-EST 12345";
                sb.AppendLine((okNb ? "[通过] " : "[失败] ") + "UTF-16 无 BOM：判定 " + en.CodePage);
                if (!okNb) fail++;

                // 用户指定文件：给出探测结果与三种候选解码样本
                string target = null;
                foreach (string a in args)
                    if (a.StartsWith("--enctest", StringComparison.OrdinalIgnoreCase) && a.Length > "--enctest".Length)
                        target = a.Substring("--enctest".Length).Trim('"', ' ');
                if (target == null)
                {
                    for (int i = 0; i < args.Length; i++)
                        if (string.Equals(args[i], "--enctest", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                        { target = args[i + 1]; break; }
                }
                if (!string.IsNullOrEmpty(target) && File.Exists(target))
                {
                    sb.AppendLine(new string('-', 60));
                    sb.AppendLine("文件: " + target);
                    sb.AppendLine("大小: " + new FileInfo(target).Length + " 字节");
                    Encoding eff; bool tr; long fs;
                    string text = TextFile.ReadText(target, 200000, out eff, out tr, out fs);
                    sb.AppendLine("自动判定: " + eff.CodePage + " (" + eff.WebName + ")" + (tr ? "，已截断" : ""));
                    sb.AppendLine("解码样本: " + Head(text, 120));
                    foreach (string name in new[] { "UTF-8", "GB18030", "UTF-16LE" })
                    {
                        Encoding e = name == "UTF-8" ? (Encoding)new UTF8Encoding(false)
                                   : name == "GB18030" ? TryGet(54936) : Encoding.Unicode;
                        if (e == null) continue;
                        sb.AppendLine("  按 " + name + " 看: " + Head(TextFile.ReadTextWith(target, 200000, e, out eff, out tr, out fs), 120));
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("[异常] " + ex);
                fail++;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }

            sb.AppendLine(new string('-', 60));
            sb.AppendLine(fail == 0 ? "全部通过" : "失败 " + fail + " 项");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "enctest.txt"), sb.ToString(), new UTF8Encoding(true)); } catch { }
            Console.Out.Write(sb.ToString());
            return fail == 0 ? 0 : 1;
        }

        static Encoding TryGet(int cp)
        {
            try { return Encoding.GetEncoding(cp); } catch { return null; }
        }

        static string Head(string s, int n)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= n ? s : s.Substring(0, n) + "…";
        }

        static void Check(StringBuilder sb, ref int fail, string label, string path, string content, Encoding enc, int expectCodePage)
        {
            File.WriteAllText(path, content, enc);
            Encoding e; bool tr; long fs;
            string r = TextFile.ReadText(path, 200000, out e, out tr, out fs);
            bool ok = e.CodePage == expectCodePage && r == content;
            sb.AppendLine((ok ? "[通过] " : "[失败] ") + label + "：判定 " + e.CodePage + (ok ? "" : "，期望 " + expectCodePage + "，内容=" + Head(r, 60)));
            if (!ok) fail++;
        }
    }
}
