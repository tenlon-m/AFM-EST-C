using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace AfmEst
{
    // Office Open XML 内容预览（docx / xlsx / pptx，零外部依赖）
    public static class OfficePreview
    {
        static readonly string[] DocExt = { ".docx", ".docm", ".dotx" };
        static readonly string[] SheetExt = { ".xlsx", ".xlsm", ".xltx", ".csv" };
        static readonly string[] SlideExt = { ".pptx", ".pptm" };

        public static bool IsWord(string ext) { return Array.IndexOf(DocExt, ext.ToLowerInvariant()) >= 0; }
        public static bool IsSheet(string ext) { return Array.IndexOf(SheetExt, ext.ToLowerInvariant()) >= 0; }
        public static bool IsSlide(string ext) { return Array.IndexOf(SlideExt, ext.ToLowerInvariant()) >= 0; }

        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";

        // ---------------- Word ----------------
        public static string ReadDocxText(string path, out int paragraphs, out int tables)
        {
            paragraphs = 0; tables = 0;
            var sb = new StringBuilder();
            using (var zip = ZipFile.OpenRead(path))
            {
                var e = zip.GetEntry("word/document.xml");
                if (e == null) return "（不是有效的 docx 文件：缺少 word/document.xml）";
                var doc = new XmlDocument();
                using (var s = e.Open()) doc.Load(s);
                var ns = new XmlNamespaceManager(doc.NameTable);
                ns.AddNamespace("w", W);
                var body = doc.SelectSingleNode("/w:document/w:body", ns);
                if (body == null) return "（文档为空）";
                foreach (XmlNode node in body.ChildNodes)
                {
                    if (node.LocalName == "p")
                    {
                        string text = TextOf(node, ".//w:t", ns);
                        string style = AttrOf(node, "w:pPr/w:pStyle", "w:val", ns);
                        if (!string.IsNullOrEmpty(style) && style.StartsWith("Heading")) sb.AppendLine();
                        sb.AppendLine(text);
                        paragraphs++;
                    }
                    else if (node.LocalName == "tbl")
                    {
                        tables++;
                        foreach (XmlNode tr in node.SelectNodes("w:tr", ns))
                        {
                            var cells = new List<string>();
                            foreach (XmlNode tc in tr.SelectNodes("w:tc", ns)) cells.Add(TextOf(tc, ".//w:t", ns).Trim());
                            sb.AppendLine(string.Join("  |  ", cells.ToArray()));
                        }
                        sb.AppendLine();
                    }
                }
            }
            return sb.ToString();
        }

        static string TextOf(XmlNode node, string xpath, XmlNamespaceManager ns)
        {
            var sb = new StringBuilder();
            foreach (XmlNode t in node.SelectNodes(xpath, ns)) sb.Append(t.InnerText);
            return sb.ToString();
        }

        static string AttrOf(XmlNode node, string childXPath, string attrName, XmlNamespaceManager ns)
        {
            var c = node.SelectSingleNode(childXPath, ns);
            if (c == null || c.Attributes == null) return "";
            var a = c.Attributes[attrName];
            return a == null ? "" : a.Value;
        }

        // ---------------- Excel ----------------
        public class Sheet
        {
            public string Name;
            public List<string[]> Rows = new List<string[]>();
            public bool Truncated;
        }

        public static List<string> SheetNames(string path)
        {
            var names = new List<string>();
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    var e = zip.GetEntry("xl/workbook.xml");
                    if (e == null) return names;
                    var doc = new XmlDocument();
                    using (var s = e.Open()) doc.Load(s);
                    var ns = new XmlNamespaceManager(doc.NameTable);
                    ns.AddNamespace("s", S);
                    foreach (XmlNode n in doc.SelectNodes("//s:sheets/s:sheet", ns))
                        names.Add(n.Attributes["name"] != null ? n.Attributes["name"].Value : "Sheet");
                }
            }
            catch { }
            return names;
        }

        public static Sheet ReadSheet(string path, int index, int maxRows, int maxCols)
        {
            var sheet = new Sheet { Name = "Sheet" + (index + 1) };
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    var shared = new List<string>();
                    var se = zip.GetEntry("xl/sharedStrings.xml");
                    if (se != null)
                    {
                        var sdoc = new XmlDocument();
                        using (var s = se.Open()) sdoc.Load(s);
                        var sns = new XmlNamespaceManager(sdoc.NameTable);
                        sns.AddNamespace("s", S);
                        foreach (XmlNode si in sdoc.SelectNodes("//s:si", sns))
                        {
                            var sb = new StringBuilder();
                            foreach (XmlNode t in si.SelectNodes(".//s:t", sns)) sb.Append(t.InnerText);
                            shared.Add(sb.ToString());
                        }
                    }
                    string target = "xl/worksheets/sheet" + (index + 1) + ".xml";
                    var we = zip.GetEntry(target);
                    if (we == null) return sheet;
                    var doc = new XmlDocument();
                    using (var s = we.Open()) doc.Load(s);
                    var ns = new XmlNamespaceManager(doc.NameTable);
                    ns.AddNamespace("s", S);
                    foreach (XmlNode row in doc.SelectNodes("//s:sheetData/s:row", ns))
                    {
                        if (sheet.Rows.Count >= maxRows) { sheet.Truncated = true; break; }
                        var cells = new string[maxCols];
                        foreach (XmlNode c in row.SelectNodes("s:c", ns))
                        {
                            int col = ColumnIndex(c.Attributes["r"] != null ? c.Attributes["r"].Value : "");
                            if (col < 0 || col >= maxCols) continue;
                            string type = c.Attributes["t"] != null ? c.Attributes["t"].Value : "";
                            string val;
                            if (type == "s")
                            {
                                var v = c.SelectSingleNode("s:v", ns);
                                int idx;
                                val = (v != null && int.TryParse(v.InnerText, out idx) && idx >= 0 && idx < shared.Count) ? shared[idx] : "";
                            }
                            else if (type == "inlineStr")
                            {
                                val = TextOf(c, ".//s:t", ns);
                            }
                            else
                            {
                                var v = c.SelectSingleNode("s:v", ns);
                                val = v == null ? "" : v.InnerText;
                            }
                            cells[col] = val;
                        }
                        sheet.Rows.Add(cells);
                    }
                }
            }
            catch (Exception ex) { Log.Warn("读取 Excel 失败: " + ex.Message); }
            return sheet;
        }

        static int ColumnIndex(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return -1;
            int col = 0, i = 0;
            while (i < cellRef.Length && char.IsLetter(cellRef[i]))
            {
                col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
                i++;
            }
            return col > 0 ? col - 1 : -1;
        }

        // ---------------- PowerPoint ----------------
        public static string ReadPptxText(string path, out int slides)
        {
            slides = 0;
            var sb = new StringBuilder();
            using (var zip = ZipFile.OpenRead(path))
            {
                var entries = zip.Entries
                    .Where(e => e.FullName.StartsWith("ppt/slides/slide") && e.FullName.EndsWith(".xml"))
                    .OrderBy(e => NumOf(e.FullName))
                    .ToList();
                foreach (var e in entries)
                {
                    slides++;
                    sb.AppendLine("── 第 " + slides + " 页 ──");
                    var doc = new XmlDocument();
                    using (var s = e.Open()) doc.Load(s);
                    var ns = new XmlNamespaceManager(doc.NameTable);
                    ns.AddNamespace("a", A);
                    foreach (XmlNode p in doc.SelectNodes("//a:p", ns))
                    {
                        var line = new StringBuilder();
                        foreach (XmlNode t in p.SelectNodes(".//a:t", ns)) line.Append(t.InnerText);
                        if (line.Length > 0) sb.AppendLine(line.ToString());
                    }
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        static int NumOf(string name)
        {
            var digits = new string(name.Where(char.IsDigit).ToArray());
            int n;
            return int.TryParse(digits, out n) ? n : 0;
        }
    }
}
