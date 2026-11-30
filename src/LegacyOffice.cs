using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace AfmEst
{
    // 旧版 Office / WPS 二进制格式（.doc .xls .ppt .wps .et .dps 等）的内容预览。
    // 这些格式没有公开的 OOXML 结构，只能借助本机已安装的 Office / WPS 的 COM 接口只读打开并抽取内容，
    // 不修改原文件，也不显示版式（只做纯内容预览）。
    public static class LegacyOffice
    {
        static readonly string[] DocExt = { ".doc", ".dot", ".wps", ".wpt", ".rtf" };
        static readonly string[] SheetExt = { ".xls", ".xlt", ".et", ".ett" };
        static readonly string[] SlideExt = { ".ppt", ".pps", ".dps", ".dpt", ".pot" };

        public static bool IsLegacyDoc(string ext) { return Array.IndexOf(DocExt, ext.ToLowerInvariant()) >= 0; }
        public static bool IsLegacySheet(string ext) { return Array.IndexOf(SheetExt, ext.ToLowerInvariant()) >= 0; }
        public static bool IsLegacySlide(string ext) { return Array.IndexOf(SlideExt, ext.ToLowerInvariant()) >= 0; }

        public static bool Any(string ext) { return IsLegacyDoc(ext) || IsLegacySheet(ext) || IsLegacySlide(ext); }

        // ---------------- COM 基础设施 ----------------
        static object Create(string[] progIds, out string used)
        {
            used = null;
            foreach (var id in progIds)
            {
                try
                {
                    Type t = Type.GetTypeFromProgID(id, false);
                    if (t == null) continue;
                    object o = Activator.CreateInstance(t);
                    if (o == null) continue;
                    used = id;
                    return o;
                }
                catch { }
            }
            return null;
        }

        static object Get(object o, string name)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
            catch { return null; }
        }

        static object Get(object o, string name, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, args); }
            catch { return null; }
        }

        static void Set(object o, string name, object value)
        {
            if (o == null) return;
            try { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new object[] { value }); }
            catch { }
        }

        static object Call(object o, string name, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }
            catch { return null; }
        }

        static void Release(params object[] objs)
        {
            foreach (var o in objs)
            {
                if (o == null) continue;
                try { if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
            }
        }

        // ---------------- Word / WPS 文字 ----------------
        public class TextResult
        {
            public string Text = "";
            public string Engine = "";
            public bool Ok { get { return !string.IsNullOrEmpty(Engine); } }
        }

        public static TextResult ReadDoc(string path, int maxChars)
        {
            var r = new TextResult();
            string engine;
            object app = Create(new[] { "Word.Application", "KWPS.Application", "kwps.Application" }, out engine);
            if (app == null) return r;
            r.Engine = engine;
            object docs = null, doc = null, content = null;
            try
            {
                Set(app, "Visible", false);
                Set(app, "DisplayAlerts", 0);
                docs = Get(app, "Documents");
                doc = Call(docs, "Open", path, false, true, false); // FileName, ConfirmConversions, ReadOnly, AddToRecentFiles
                if (doc == null) { r.Engine = ""; return r; }
                content = Get(doc, "Content");
                string text = content == null ? "" : Convert.ToString(Get(content, "Text"));
                if (text != null && text.Length > maxChars) text = text.Substring(0, maxChars) + "\r\n……（已截断）";
                r.Text = text ?? "";
            }
            catch (Exception ex) { Log.Warn("Word/WPS 解析失败: " + ex.Message); r.Engine = ""; }
            finally
            {
                try { if (doc != null) Call(doc, "Close", 0); } catch { }
                try { if (app != null) Call(app, "Quit", 0); } catch { }
                Release(content, doc, docs, app);
            }
            return r;
        }

        // ---------------- Excel / WPS 表格 ----------------
        public class SheetResult
        {
            public string Engine = "";
            public string SheetName = "";
            public List<string[]> Rows = new List<string[]>();
            public bool Ok { get { return !string.IsNullOrEmpty(Engine); } }
        }

        public static SheetResult ReadSheet(string path, int maxRows, int maxCols)
        {
            var r = new SheetResult();
            string engine;
            object app = Create(new[] { "Excel.Application", "KET.Application", "ket.Application" }, out engine);
            if (app == null) return r;
            r.Engine = engine;
            object books = null, book = null, sheet = null, used = null;
            try
            {
                Set(app, "Visible", false);
                Set(app, "DisplayAlerts", false);
                Set(app, "AskToUpdateLinks", false);
                books = Get(app, "Workbooks");
                book = Call(books, "Open", path, 0, true); // FileName, UpdateLinks, ReadOnly
                if (book == null) { r.Engine = ""; return r; }
                sheet = Get(book, "ActiveSheet");
                if (sheet != null) r.SheetName = Convert.ToString(Get(sheet, "Name"));
                used = Get(sheet, "UsedRange");
                object val = Get(used, "Value2");
                var arr = val as object[,];
                if (arr != null)
                {
                    int rows = Math.Min(maxRows, arr.GetLength(0));
                    int cols = Math.Min(maxCols, arr.GetLength(1));
                    for (int i = 0; i < rows; i++)
                    {
                        var line = new string[cols];
                        for (int j = 0; j < cols; j++)
                        {
                            object v = arr[i + 1, j + 1];
                            line[j] = v == null ? "" : Convert.ToString(v);
                        }
                        r.Rows.Add(line);
                    }
                }
                else if (val != null)
                {
                    r.Rows.Add(new[] { Convert.ToString(val) });
                }
            }
            catch (Exception ex) { Log.Warn("Excel/WPS 解析失败: " + ex.Message); r.Engine = ""; }
            finally
            {
                try { if (book != null) Call(book, "Close", false); } catch { }
                try { if (app != null) Call(app, "Quit"); } catch { }
                Release(used, sheet, book, books, app);
            }
            return r;
        }

        // ---------------- PowerPoint / WPS 演示 ----------------
        public class SlideResult
        {
            public string Engine = "";
            public string Text = "";
            public int Slides;
            public bool Ok { get { return !string.IsNullOrEmpty(Engine); } }
        }

        public static SlideResult ReadSlides(string path, int maxSlides)
        {
            var r = new SlideResult();
            string engine;
            object app = Create(new[] { "PowerPoint.Application", "KWPP.Application", "kwpp.Application" }, out engine);
            if (app == null) return r;
            r.Engine = engine;
            object pres = null, slides = null;
            try
            {
                object presentations = Get(app, "Presentations");
                pres = Call(presentations, "Open", path, -1, 0, 0); // ReadOnly(-1=msoTrue), Untitled, WithWindow(0=msoFalse)
                if (pres == null) { r.Engine = ""; return r; }
                slides = Get(pres, "Slides");
                int count = slides == null ? 0 : Convert.ToInt32(Get(slides, "Count"));
                r.Slides = count;
                var sb = new StringBuilder();
                for (int i = 1; i <= Math.Min(count, maxSlides); i++)
                {
                    sb.AppendLine("── 第 " + i + " 页 ──");
                    object slide = Get(slides, "Item", i);
                    object shapes = Get(slide, "Shapes");
                    int shapeCount = shapes == null ? 0 : Convert.ToInt32(Get(shapes, "Count"));
                    for (int s = 1; s <= shapeCount; s++)
                    {
                        object shape = Get(shapes, "Item", s);
                        object tf = Get(shape, "HasTextFrame");
                        bool hasText = tf != null && Convert.ToInt32(tf) != 0;
                        if (!hasText) { Release(shape); continue; }
                        object frame = Get(shape, "TextFrame");
                        object range = Get(frame, "TextRange");
                        string t = range == null ? "" : Convert.ToString(Get(range, "Text"));
                        if (!string.IsNullOrEmpty(t)) sb.AppendLine(t.Trim());
                        Release(range, frame, shape);
                    }
                    sb.AppendLine();
                    Release(shapes, slide);
                }
                r.Text = sb.ToString();
            }
            catch (Exception ex) { Log.Warn("PowerPoint/WPS 解析失败: " + ex.Message); r.Engine = ""; }
            finally
            {
                try { if (pres != null) Call(pres, "Close"); } catch { }
                try { if (app != null) Call(app, "Quit"); } catch { }
                Release(slides, pres, app);
            }
            return r;
        }
    }
}
