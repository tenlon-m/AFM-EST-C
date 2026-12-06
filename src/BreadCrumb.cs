using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 路径面包屑：把当前路径拆成可点的几段，点段名直接跳过去，点段名右侧的小箭头
    /// 列出该段下面的子文件夹（选一个就跳过去）。宽度不够时从前面折成「…」。
    /// </summary>
    public class BreadCrumb : UserControl
    {
        public event Action<string> NavigateRequested;

        class Seg
        {
            public string Label;
            public string Path;
            public Seg(string label, string path) { Label = label; Path = path; }
        }

        string _path = "";
        int _hidden;
        readonly List<Control> _items = new List<Control>();
        static readonly Font F = new Font("Microsoft YaHei UI", 9f);
        static readonly Font FBold = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        static readonly Font FArrow = new Font("Microsoft YaHei UI", 7f);
        const int SegHeight = 22;
        const int ArrowWidth = 14;
        const int SepWidth = 9;

        public BreadCrumb()
        {
            SetStyle(ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Theme.P.Toolbar;
            Height = SegHeight + 4;
            Margin = Padding.Empty;
        }

        public string CurrentPath { get { return _path; } }

        // 换主题后重新画一遍
        public void RefreshTheme()
        {
            BackColor = Theme.P.Toolbar;
            Rebuild();
        }

        public void SetPath(string path)
        {
            path = path ?? "";
            if (string.Equals(path, _path, StringComparison.OrdinalIgnoreCase) && Controls.Count > 0) return;
            _path = path;
            Rebuild();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Rebuild();
        }

        void Clear()
        {
            foreach (Control c in _items) { Controls.Remove(c); c.Dispose(); }
            _items.Clear();
        }

        void Rebuild()
        {
            if (IsDisposed) return;
            SuspendLayout();
            Clear();
            _hidden = 0;
            var segs = Split(_path);
            if (segs.Count > 0 && ClientSize.Width > 20)
            {
                int avail = ClientSize.Width - 4;
                var widths = new int[segs.Count];
                for (int i = 0; i < segs.Count; i++)
                {
                    Font f = i == segs.Count - 1 ? FBold : F;
                    widths[i] = TextRenderer.MeasureText(segs[i].Label, f).Width + 10 + ArrowWidth;
                }
                int start = segs.Count - 1;
                int total = widths[start];
                while (start > 0)
                {
                    int need = total + SepWidth + widths[start - 1];
                    int reserve = (start - 1) > 0 ? 30 : 0;     // 还要留「…」的位置
                    if (need + reserve > avail) break;
                    total = need;
                    start--;
                }

                int x = 2;
                _hidden = start;
                if (start > 0)
                {
                    var more = MakeMoreButton(segs, start);
                    more.Location = new Point(x, 2);
                    Controls.Add(more);
                    _items.Add(more);
                    x += more.Width + SepWidth;
                }
                for (int i = start; i < segs.Count; i++)
                {
                    bool cur = i == segs.Count - 1;
                    var seg = MakeSegButton(segs[i], cur);
                    seg.Location = new Point(x, 2);
                    Controls.Add(seg);
                    _items.Add(seg);
                    x += seg.Width;
                    if (!cur)
                    {
                        var sep = new Label
                        {
                            Text = "›",
                            AutoSize = false,
                            Width = SepWidth,
                            Height = SegHeight,
                            Location = new Point(x, 2),
                            TextAlign = ContentAlignment.MiddleCenter,
                            ForeColor = Theme.P.SubtleText,
                            BackColor = Theme.P.Toolbar,
                            Font = F
                        };
                        Controls.Add(sep);
                        _items.Add(sep);
                        x += SepWidth;
                    }
                }
            }
            ResumeLayout();
        }

        Panel MakeSegButton(Seg seg, bool current)
        {
            int nameW = TextRenderer.MeasureText(seg.Label, current ? FBold : F).Width + 10;
            var box = new Panel
            {
                Width = nameW + ArrowWidth,
                Height = SegHeight,
                BackColor = Theme.P.Toolbar,
                Margin = Padding.Empty
            };
            var name = new Button
            {
                Text = seg.Label,
                Bounds = new Rectangle(0, 0, nameW, SegHeight),
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = current ? FBold : F,
                ForeColor = Theme.P.Text,
                BackColor = current ? Theme.P.SurfaceAlt : Theme.P.Toolbar,
                Padding = Padding.Empty,
                TabStop = false
            };
            name.FlatAppearance.BorderSize = 0;
            name.FlatAppearance.MouseOverBackColor = Theme.P.Surface;
            string target = seg.Path;
            name.Click += delegate { Rise(target); };
            name.MouseUp += delegate (object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Middle) Rise(target);
            };

            var arrow = new Button
            {
                Text = "▾",
                Bounds = new Rectangle(nameW, 0, ArrowWidth, SegHeight),
                FlatStyle = FlatStyle.Flat,
                Font = FArrow,
                ForeColor = Theme.P.SubtleText,
                BackColor = Theme.P.Toolbar,
                Padding = Padding.Empty,
                TabStop = false
            };
            arrow.FlatAppearance.BorderSize = 0;
            arrow.FlatAppearance.MouseOverBackColor = Theme.P.Surface;
            arrow.Click += delegate { ShowDropDown(arrow, seg.Path); };

            box.Controls.Add(name);
            box.Controls.Add(arrow);
            return box;
        }

        // 前面被折起来的那几级，点开还能选
        // 前面被折起来的那几级，点开还能选
        ContextMenuStrip BuildHiddenMenu(List<Seg> segs, int hiddenCount)
        {
            var menu = NewMenu();
            for (int i = 0; i < hiddenCount && i < segs.Count; i++)
            {
                var it = new ToolStripMenuItem(segs[i].Label) { Tag = segs[i].Path, Font = F };
                it.Click += delegate (object s, EventArgs e)
                {
                    var mi = s as ToolStripMenuItem;
                    if (mi != null) Rise(Convert.ToString(mi.Tag));
                };
                menu.Items.Add(it);
            }
            return menu;
        }

        Panel MakeMoreButton(List<Seg> segs, int hiddenCount)
        {
            var box = new Panel { Width = 26, Height = SegHeight, BackColor = Theme.P.Toolbar };
            var btn = new Button
            {
                Text = "…",
                Bounds = new Rectangle(0, 0, 26, SegHeight),
                FlatStyle = FlatStyle.Flat,
                Font = F,
                ForeColor = Theme.P.SubtleText,
                BackColor = Theme.P.Toolbar,
                Padding = Padding.Empty,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Theme.P.Surface;
            btn.Click += delegate
            {
                var menu = BuildHiddenMenu(segs, hiddenCount);
                if (menu.Items.Count > 0) menu.Show(btn, new Point(0, btn.Height));
                else menu.Dispose();
            };
            box.Controls.Add(btn);
            return box;
        }

        static ContextMenuStrip NewMenu()
        {
            return new ContextMenuStrip
            {
                Font = F,
                ShowImageMargin = false,
                BackColor = Theme.P.Surface,
                ForeColor = Theme.P.Text,
                Renderer = new ToolStripProfessionalRenderer()
            };
        }

        // D: / D:\ 这类根路径：下拉列盘符
        static bool IsDriveRoot(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            try
            {
                string root = Path.GetPathRoot(p);
                return !string.IsNullOrEmpty(root) && root.Length <= 3 && p.Replace("/", "\\").TrimEnd('\\').Length <= 2;
            }
            catch { return false; }
        }

        void ShowDropDown(Control anchor, string path)
        {
            var menu = BuildMenu(path);
            if (menu.Items.Count > 0) menu.Show(anchor, new Point(0, anchor.Height));
            else menu.Dispose();
        }

        // 某一段下面的子文件夹；根段（D:\ 或「此电脑」）列出所有盘符
        internal ContextMenuStrip BuildMenu(string path)
        {
            var menu = NewMenu();
            bool drives = string.Equals(path, FilePane.ComputerPath, StringComparison.OrdinalIgnoreCase) || IsDriveRoot(path);
            if (drives)
            {
                try
                {
                    foreach (DriveInfo d in DriveInfo.GetDrives())
                    {
                        string name = d.Name;
                        string label = name.TrimEnd('\\');
                        try { if (!string.IsNullOrEmpty(d.VolumeLabel)) label += "  " + d.VolumeLabel; } catch { }
                        var it = new ToolStripMenuItem(label) { Tag = name, Font = F };
                        it.Click += delegate (object s, EventArgs e)
                        {
                            var mi = s as ToolStripMenuItem;
                            if (mi != null) Rise(Convert.ToString(mi.Tag));
                        };
                        menu.Items.Add(it);
                    }
                }
                catch (Exception ex) { Log.Warn("列举盘符失败: " + ex.Message); }
                if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("（没有可用的驱动器）") { Enabled = false });
            }
            else
            {
                string[] dirs = null;
                try { dirs = Directory.GetDirectories(path); }
                catch (Exception ex) { Log.Warn("列举子文件夹失败: " + path + " → " + ex.Message); }
                if (dirs != null && dirs.Length > 0)
                {
                    var list = new List<string>(dirs);
                    list.Sort(NaturalComparer.Instance);
                    foreach (string d in list)
                    {
                        var it = new ToolStripMenuItem(Path.GetFileName(d)) { Tag = d, Font = F };
                        it.Click += delegate (object s, EventArgs e)
                        {
                            var mi = s as ToolStripMenuItem;
                            if (mi != null) Rise(Convert.ToString(mi.Tag));
                        };
                        menu.Items.Add(it);
                    }
                }
                else
                {
                    menu.Items.Add(new ToolStripMenuItem("（没有子文件夹）") { Enabled = false });
                }
            }
            return menu;
        }

        // ---- 自检用：不弹窗，只把菜单内容 / 折叠信息交出去 ----
        internal void ShowMenuForTesting(string path)
        {
            var menu = BuildMenu(path);
            if (menu.Items.Count == 0) { menu.Dispose(); return; }
            menu.Show(this, new Point(2, Height));
        }

        internal int HiddenCount { get { return _hidden; } }
        internal string[] PeekHiddenMenuLabels()
        {
            var menu = BuildHiddenMenu(Split(_path), _hidden);
            var res = new List<string>();
            foreach (ToolStripItem it in menu.Items) res.Add(it.Text);
            menu.Dispose();
            return res.ToArray();
        }
        internal string[] PeekHiddenLabels()
        {
            var segs = Split(_path);
            var res = new List<string>();
            for (int i = 0; i < _hidden && i < segs.Count; i++) res.Add(segs[i].Label);
            return res.ToArray();
        }
        internal string[] PeekMenuLabels(string path)
        {
            var menu = BuildMenu(path);
            var res = new List<string>();
            foreach (ToolStripItem it in menu.Items) res.Add(it.Text + (it.Enabled ? "" : "(灰)"));
            menu.Dispose();
            return res.ToArray();
        }
        internal bool TryClickMenu(string path, int index)
        {
            var menu = BuildMenu(path);
            if (index < 0 || index >= menu.Items.Count) { menu.Dispose(); return false; }
            menu.Items[index].PerformClick();
            menu.Dispose();
            return true;
        }
        internal int SegLabelCountFor(string path) { return Split(path).Count; }

        void Rise(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (NavigateRequested != null) NavigateRequested(path);
        }

        // 把路径拆成「段」：D: › MyApp › 测试文件；UNC 根算一段
        static List<Seg> Split(string p)
        {
            var list = new List<Seg>();
            if (string.IsNullOrEmpty(p)) return list;
            if (string.Equals(p, FilePane.ComputerPath, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new Seg("此电脑", FilePane.ComputerPath));
                return list;
            }
            if (ShellNamespace.IsShellPath(p))
            {
                list.Add(new Seg(ShellNamespace.TitleOf(p), p));
                return list;
            }
            try
            {
                if (p.StartsWith("\\\\"))
                {
                    string[] parts = p.Substring(2).Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        string root = "\\\\" + parts[0] + "\\" + parts[1];
                        list.Add(new Seg(parts[0] + "\\" + parts[1], root));
                        string acc = root;
                        for (int i = 2; i < parts.Length; i++)
                        {
                            acc = acc + "\\" + parts[i];
                            list.Add(new Seg(parts[i], acc));
                        }
                        return list;
                    }
                }
                string rootPath = Path.GetPathRoot(p);
                if (string.IsNullOrEmpty(rootPath))
                {
                    list.Add(new Seg(p, p));
                    return list;
                }
                list.Add(new Seg(rootPath.TrimEnd('\\'), rootPath));
                string rest = p.Substring(rootPath.Length);
                string[] bits = rest.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                string cur = rootPath.TrimEnd('\\');
                for (int i = 0; i < bits.Length; i++)
                {
                    cur = cur + "\\" + bits[i];
                    list.Add(new Seg(bits[i], cur));
                }
            }
            catch
            {
                list.Clear();
                list.Add(new Seg(p, p));
            }
            return list;
        }
    }
}