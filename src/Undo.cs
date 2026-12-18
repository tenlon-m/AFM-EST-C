using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AfmEst
{
    /// <summary>一步可撤销的操作。Undo 返回 true 表示确实回退了，可以从栈里去掉。</summary>
    public abstract class UndoStep
    {
        public abstract string Text { get; }
        public abstract bool Undo(out string message);
    }

    /// <summary>撤销栈：只记“能安全回退”的操作（重命名、新建、复制、移动、删除到回收站）。</summary>
    public static class UndoStack
    {
        const int Limit = 40;
        static readonly List<UndoStep> _steps = new List<UndoStep>();

        public static int Count { get { return _steps.Count; } }
        public static bool CanUndo { get { return _steps.Count > 0; } }
        public static string TopText { get { return _steps.Count == 0 ? "" : _steps[_steps.Count - 1].Text; } }

        public static void Push(UndoStep step)
        {
            if (step == null) return;
            _steps.Add(step);
            while (_steps.Count > Limit) _steps.RemoveAt(0);
        }

        public static void Clear() { _steps.Clear(); }

        public static bool Undo(out string message)
        {
            message = "";
            if (_steps.Count == 0) { message = "没有可撤销的操作。"; return false; }
            UndoStep step = _steps[_steps.Count - 1];
            bool ok;
            try { ok = step.Undo(out message); }
            catch (Exception ex) { ok = false; message = "撤销失败：" + ex.Message; }
            // 成功的必须出栈，避免“已撤销还在栈里”；失败的保留，方便处理掉占用后再按一次
            if (ok) _steps.RemoveAt(_steps.Count - 1);
            Log.Info("[撤销] " + step.Text + " → " + (ok ? "成功" : "失败") + "：" + message);
            return ok;
        }
    }

    /// <summary>重命名：把新名字改回旧名字。</summary>
    public class RenameStep : UndoStep
    {
        public string OldPath;
        public string NewPath;

        public override string Text { get { return "重命名 “" + Path.GetFileName(NewPath) + "”"; } }

        public override bool Undo(out string message)
        {
            message = "";
            if (!File.Exists(NewPath) && !Directory.Exists(NewPath)) { message = "该项目已经不在原处（可能被移动或删除），无法撤销重命名。"; return false; }
            if (File.Exists(OldPath) || Directory.Exists(OldPath)) { message = "原名 “" + Path.GetFileName(OldPath) + "” 的位置已经被占用，无法改回去。"; return false; }
            if (Directory.Exists(NewPath)) Directory.Move(NewPath, OldPath);
            else File.Move(NewPath, OldPath);
            message = "已改回 “" + Path.GetFileName(OldPath) + "”";
            return true;
        }
    }

    /// <summary>新建文件夹 / 新建文件：删掉刚建的那个（文件夹里已有东西就不删）。</summary>
    public class NewItemStep : UndoStep
    {
        public string Path;
        public bool IsDir;

        public override string Text { get { return "新建 “" + System.IO.Path.GetFileName(Path) + "”"; } }

        public override bool Undo(out string message)
        {
            message = "";
            if (IsDir)
            {
                if (!Directory.Exists(Path)) { message = "新建的文件夹已经不在了。"; return false; }
                bool empty;
                try { empty = !Directory.EnumerateFileSystemEntries(Path).Any(); }
                catch { empty = false; }
                if (!empty) { message = "“" + System.IO.Path.GetFileName(Path) + "” 里已经有文件了，为安全起见没有删除。"; return false; }
                Directory.Delete(Path);
            }
            else
            {
                if (!File.Exists(Path)) { message = "新建的文件已经不在了。"; return false; }
                File.SetAttributes(Path, FileAttributes.Normal);
                File.Delete(Path);
            }
            message = "已撤销新建 “" + System.IO.Path.GetFileName(Path) + "”";
            return true;
        }
    }

    /// <summary>一次复制/移动里实际落地的文件（顶层记录，撤销时按文件处理，合并场景不会误删原有文件）。</summary>
    public class XferItem
    {
        public string Src;
        public string Dst;
        public bool Replaced;      // 目标原来就存在（替换），撤销时不能删，否则连旧文件一起没了
        public long Length;
        public DateTime WrittenUtc;
    }

    /// <summary>复制 / 移动的撤销：移动改回原位；复制删掉本次写入的副本（被改过的不删）。</summary>
    public class TransferStep : UndoStep
    {
        public bool Move;
        public List<XferItem> Items = new List<XferItem>();
        public List<string> CreatedDirs = new List<string>();   // 本次新建的目录（深→浅删空目录）

        public override string Text
        {
            get { return (Move ? "移动 " : "复制 ") + Items.Count + " 个文件"; }
        }

        public override bool Undo(out string message)
        {
            int done = 0, gone = 0, kept = 0;
            var errs = new List<string>();

            for (int i = Items.Count - 1; i >= 0; i--)
            {
                XferItem it = Items[i];
                try
                {
                    if (Move)
                    {
                        if (!File.Exists(it.Dst) && !Directory.Exists(it.Dst)) { gone++; continue; }
                        if (File.Exists(it.Src) || Directory.Exists(it.Src)) { kept++; errs.Add("原位置已有同名项：" + Path.GetFileName(it.Src)); continue; }
                        // 移动目录时原目录已被删掉，移回前先把上级目录建出来
                        string backDir = Path.GetDirectoryName(it.Src);
                        if (!string.IsNullOrEmpty(backDir) && !Directory.Exists(backDir)) Directory.CreateDirectory(backDir);
                        if (Directory.Exists(it.Dst)) Directory.Move(it.Dst, it.Src);
                        else File.Move(it.Dst, it.Src);
                        done++;
                    }
                    else
                    {
                        if (!File.Exists(it.Dst)) { gone++; continue; }
                        // 覆盖过原文件的、复制之后被改过的，一律不动，避免“撤销”变成又一次数据丢失
                        if (it.Replaced) { kept++; continue; }
                        var fi = new FileInfo(it.Dst);
                        if (fi.Length != it.Length || Math.Abs((fi.LastWriteTimeUtc - it.WrittenUtc).TotalSeconds) > 2) { kept++; continue; }
                        File.SetAttributes(it.Dst, FileAttributes.Normal);
                        File.Delete(it.Dst);
                        done++;
                    }
                }
                catch (Exception ex) { errs.Add(Path.GetFileName(it.Dst) + "：" + ex.Message); }
            }

            // 本次新建的目录：无论是复制还是移动，只要已经空了就删掉（复制撤销后变空、移动后目标侧变空）
            foreach (string d in CreatedDirs.OrderByDescending(x => x.Length))
            {
                try
                {
                    if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                }
                catch { }
            }

            var sb = new System.Text.StringBuilder();
            sb.Append(Move ? "已移回 " : "已撤销复制 ");
            sb.Append(done).Append(" 项");
            if (gone > 0) sb.Append("，").Append(gone).Append(" 项已经不在了");
            if (kept > 0) sb.Append("，").Append(kept).Append(" 项被改过或原位置被占用，保留了");
            if (errs.Count > 0) sb.Append("；").Append(errs[0]);
            message = sb.ToString();
            return errs.Count == 0;
        }
    }

    /// <summary>
    /// 删除到回收站的撤销：按“文件名 + 原目录”在回收站里找到对应项，复制回原位置。
    /// （不用 Shell 的“还原”动词：它会弹系统确认框并可能阻塞；复制回来效果一样，
    ///   代价是回收站里那份仍然留着，提示里会说明。）
    /// </summary>
    public class RecycleStep : UndoStep
    {
        public List<string> Paths = new List<string>();

        public override string Text { get { return "删除 " + Paths.Count + " 个项目"; } }

        public override bool Undo(out string message)
        {
            object shell = null;
            var restored = new List<string>();
            var missing = new List<string>();
            var errs = new List<string>();
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) { message = "系统缺少 Shell 组件，无法从回收站还原。"; return false; }
                shell = Activator.CreateInstance(t);
                object bin = t.InvokeMember("Namespace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { 10 });
                if (bin == null) { message = "打不开回收站。"; return false; }

                // 把回收站里的项按 “文件名|原目录” 建索引
                var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                object items = bin.GetType().InvokeMember("Items", System.Reflection.BindingFlags.InvokeMethod, null, bin, null);
                var en = items as System.Collections.IEnumerable;
                if (en != null)
                {
                    foreach (object it in en)
                    {
                        try
                        {
                            string nm = Convert.ToString(GetProp(it, "Name"));
                            string from = Convert.ToString(it.GetType().InvokeMember("ExtendedProperty",
                                System.Reflection.BindingFlags.InvokeMethod, null, it, new object[] { "System.Recycle.DeletedFrom" }));
                            if (string.IsNullOrEmpty(nm) || string.IsNullOrEmpty(from)) continue;
                            map[nm + "|" + from.TrimEnd('\\')] = it;   // 同名优先取后出现的（较新）
                        }
                        catch { }
                    }
                }

                foreach (string p in Paths)
                {
                    string name = Path.GetFileName(p.TrimEnd('\\'));
                    string parent = Path.GetDirectoryName(p.TrimEnd('\\'));
                    object item = null;
                    if (parent != null) map.TryGetValue(name + "|" + parent.TrimEnd('\\'), out item);
                    if (item == null) { missing.Add(name); continue; }

                    object destFolder = t.InvokeMember("Namespace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { parent });
                    if (destFolder == null) { errs.Add(name + "：原目录不存在"); continue; }

                    // 4=静默 16=不确认；复制是异步的，等文件真的出现
                    destFolder.GetType().InvokeMember("CopyHere", System.Reflection.BindingFlags.InvokeMethod, null, destFolder, new object[] { item, 20 });
                    DateTime deadline = DateTime.Now.AddSeconds(5);
                    bool ok = false;
                    while (DateTime.Now < deadline)
                    {
                        if (File.Exists(p) || Directory.Exists(p)) { ok = true; break; }
                        System.Threading.Thread.Sleep(120);
                    }
                    if (ok) restored.Add(name); else errs.Add(name + "：回收站复制超时");
                }
            }
            catch (Exception ex)
            {
                message = "从回收站还原失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (shell != null) { try { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); } catch { } }
            }

            var sb = new System.Text.StringBuilder();
            if (restored.Count > 0) sb.Append("已从回收站找回 ").Append(restored.Count).Append(" 项");
            if (missing.Count > 0) sb.Append(sb.Length > 0 ? "；" : "").Append("回收站里找不到 ").Append(missing.Count).Append(" 项（可能已被清空）");
            if (errs.Count > 0) sb.Append(sb.Length > 0 ? "；" : "").Append(errs[0]);
            if (restored.Count > 0) sb.Append("（回收站里那份仍然保留，确认无误后可自行清空）");
            message = sb.Length == 0 ? "没有可还原的项目。" : sb.ToString();
            return restored.Count == Paths.Count;
        }

        static object GetProp(object o, string name)
        {
            try
            {
                return o.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, o, null);
            }
            catch { return null; }
        }
    }
}
