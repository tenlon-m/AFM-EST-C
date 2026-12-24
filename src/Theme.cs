using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AfmEst
{
    public class Palette
    {
        public Color Window;
        public Color Surface;
        public Color SurfaceAlt;
        public Color Toolbar;
        public Color Text;
        public Color SubtleText;
        public Color Border;
        public Color Accent;
        public Color Selection;
        public Color SelectionText;
        public Color Hover;
        public bool Dark;

        public static Palette LightTheme = new Palette
        {
            Window = Color.FromArgb(243, 243, 243),
            Surface = Color.White,
            SurfaceAlt = Color.FromArgb(250, 250, 250),
            Toolbar = Color.FromArgb(249, 249, 249),
            Text = Color.FromArgb(28, 28, 28),
            SubtleText = Color.FromArgb(110, 110, 110),
            Border = Color.FromArgb(225, 225, 225),
            Accent = Color.FromArgb(0, 95, 184),
            Selection = Color.FromArgb(204, 232, 255),
            SelectionText = Color.FromArgb(15, 20, 25),
            Hover = Color.FromArgb(232, 232, 232),
            Dark = false
        };

        public static Palette DarkTheme = new Palette
        {
            Window = Color.FromArgb(31, 31, 31),
            Surface = Color.FromArgb(42, 42, 42),
            SurfaceAlt = Color.FromArgb(38, 38, 38),
            Toolbar = Color.FromArgb(45, 45, 45),
            Text = Color.FromArgb(240, 240, 240),
            SubtleText = Color.FromArgb(158, 158, 158),
            Border = Color.FromArgb(64, 64, 64),
            Accent = Color.FromArgb(96, 179, 255),
            Selection = Color.FromArgb(38, 79, 120),
            SelectionText = Color.White,
            Hover = Color.FromArgb(62, 62, 62),
            Dark = true
        };
    }

    public static class Theme
    {
        public static Palette P = Palette.LightTheme;
        public static event EventHandler Changed;

        public static bool IsDark { get { return P.Dark; } }

        public static void Set(string name)
        {
            P = string.Equals(name, "dark", StringComparison.OrdinalIgnoreCase) ? Palette.DarkTheme : Palette.LightTheme;
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        public static void Apply(Control root)
        {
            if (root == null) return;
            ApplyOne(root);
            foreach (Control c in root.Controls) Apply(c);
        }

        static void ApplyOne(Control c)
        {
            var ms = c as MenuStrip;
            if (ms != null)
            {
                ms.BackColor = P.Toolbar;
                ms.ForeColor = P.Text;
                ms.Renderer = new FlatMenuRenderer();
                ms.Padding = new Padding(2, 2, 0, 2);
                return;
            }
            var ts = c as ToolStrip;
            if (ts != null)
            {
                ts.BackColor = P.Toolbar;
                ts.ForeColor = P.Text;
                ts.Renderer = new FlatToolStripRenderer();
                ts.GripStyle = ToolStripGripStyle.Hidden;
                return;
            }
            var ss = c as StatusStrip;
            if (ss != null)
            {
                ss.BackColor = P.Toolbar;
                ss.ForeColor = P.SubtleText;
                ss.Renderer = new FlatToolStripRenderer();
                return;
            }
            var tree = c as TreeView;
            if (tree != null)
            {
                tree.BackColor = P.Surface;
                tree.ForeColor = P.Text;
                tree.LineColor = P.Border;
                tree.BorderStyle = BorderStyle.None;
                tree.HideSelection = false;
                return;
            }
            var lv = c as ListView;
            if (lv != null)
            {
                lv.BackColor = P.Surface;
                lv.ForeColor = P.Text;
                lv.BorderStyle = BorderStyle.None;
                return;
            }
            var rtb = c as RichTextBox;
            if (rtb != null)
            {
                rtb.BackColor = P.Surface;
                rtb.ForeColor = P.Text;
                rtb.BorderStyle = BorderStyle.None;
                return;
            }
            var tb = c as TextBoxBase;
            if (tb != null)
            {
                tb.BackColor = P.Surface;
                tb.ForeColor = P.Text;
                tb.BorderStyle = BorderStyle.FixedSingle;
                return;
            }
            var cb = c as ComboBox;
            if (cb != null)
            {
                cb.BackColor = P.Surface;
                cb.ForeColor = P.Text;
                cb.FlatStyle = FlatStyle.Flat;
                if (cb.DrawMode != DrawMode.OwnerDrawFixed)
                {
                    cb.DrawMode = DrawMode.OwnerDrawFixed;
                    cb.DrawItem += ComboDrawItem;
                }
                return;
            }
            var btn = c as Button;
            if (btn != null)
            {
                btn.FlatStyle = FlatStyle.Flat;
                btn.BackColor = P.Dark ? P.SurfaceAlt : Color.FromArgb(252, 252, 252);
                btn.ForeColor = P.Text;
                btn.FlatAppearance.BorderColor = P.Border;
                btn.FlatAppearance.MouseOverBackColor = P.Hover;
                btn.UseVisualStyleBackColor = false;
                return;
            }
            var chk = c as CheckBox;
            if (chk != null) { chk.ForeColor = P.Text; chk.BackColor = Color.Transparent; return; }
            var rb = c as RadioButton;
            if (rb != null) { rb.ForeColor = P.Text; rb.BackColor = Color.Transparent; return; }
            var lbl = c as Label;
            if (lbl != null) { lbl.ForeColor = P.Text; lbl.BackColor = Color.Transparent; return; }
            var link = c as LinkLabel;
            if (link != null) { link.LinkColor = P.Accent; link.BackColor = Color.Transparent; return; }
            var gb = c as GroupBox;
            if (gb != null) { gb.ForeColor = P.Text; gb.BackColor = Color.Transparent; return; }
            var sc = c as SplitContainer;
            if (sc != null) { sc.BackColor = P.Border; sc.SplitterWidth = 4; return; }
            var tc = c as TabControl;
            if (tc != null) { tc.BackColor = P.Window; tc.ForeColor = P.Text; return; }
            var pnl = c as Panel;
            if (pnl != null) { pnl.BackColor = P.Window; pnl.ForeColor = P.Text; return; }
            var tp = c as TabPage;
            if (tp != null) { tp.BackColor = P.Window; tp.ForeColor = P.Text; return; }
            if (c is Form)
            {
                c.BackColor = P.Window;
                c.ForeColor = P.Text;
                return;
            }
            if (c is ScrollableControl) c.BackColor = P.Window;
        }

        static void ComboDrawItem(object sender, DrawItemEventArgs e)
        {
            var cb = sender as ComboBox;
            if (cb == null) return;
            e.DrawBackground();
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = selected ? P.Selection : cb.BackColor;
            Color fg = selected ? P.SelectionText : P.Text;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index >= 0 && e.Index < cb.Items.Count)
            {
                string text = cb.GetItemText(cb.Items[e.Index]);
                TextRenderer.DrawText(e.Graphics, text, cb.Font, e.Bounds, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            e.DrawFocusRectangle();
        }

        public static void StyleGrid(DataGridView g)
        {
            g.BackgroundColor = P.Surface;
            g.GridColor = P.Border;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = P.SurfaceAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = P.Text;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = P.SurfaceAlt;
            g.DefaultCellStyle.BackColor = P.Surface;
            g.DefaultCellStyle.ForeColor = P.Text;
            g.DefaultCellStyle.SelectionBackColor = P.Selection;
            g.DefaultCellStyle.SelectionForeColor = P.SelectionText;
            g.RowHeadersVisible = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        }

        // ---- thinner, explorer-like tab strip
        public class LineTabControl : TabControl
        {
            public LineTabControl()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
                DrawMode = TabDrawMode.OwnerDrawFixed;
                SizeMode = TabSizeMode.Fixed;
                ItemSize = new Size(94, 30);
                Multiline = false;
                Font = new Font("Microsoft YaHei UI", 9f);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                using (var b = new SolidBrush(Theme.P.Window)) g.FillRectangle(b, ClientRectangle);
                for (int i = 0; i < TabCount; i++)
                {
                    Rectangle r = GetTabRect(i);
                    bool sel = i == SelectedIndex;
                    if (sel && i != 0) { }
                    TextRenderer.DrawText(g, TabPages[i].Text, Font, r,
                        sel ? Theme.P.Text : Theme.P.SubtleText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    if (sel)
                    {
                        using (var pen = new Pen(Theme.P.Accent, 2.4f))
                            g.DrawLine(pen, r.Left + 12, r.Bottom - 3, r.Right - 12, r.Bottom - 3);
                    }
                }
                using (var pen = new Pen(Theme.P.Border))
                {
                    int top = DisplayRectangle.Top - 2;
                    g.DrawLine(pen, 0, top, ClientSize.Width, top);
                }
            }
        }

        // ---- flat segmented tab strip (Explorer style: text + accent underline)
        public class TabStrip : Control
        {
            string[] _items = new string[0];
            int _selected, _hover = -1, _drop = -1;

            public event EventHandler SelectionChanged;

            // 拖动文件经过某个标签时高亮它（右侧功能面板接收拖放）
            public int DropIndex
            {
                get { return _drop; }
                set { if (_drop != value) { _drop = value; Invalidate(); } }
            }

            public int IndexAt(int x) { return HitTest(x); }

            public TabStrip()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
                Height = 36;
                Font = new Font("Microsoft YaHei UI", 9f);
            }

            public int SelectedIndex
            {
                get { return _selected; }
                set
                {
                    if (value < 0 || value >= _items.Length || value == _selected) return;
                    _selected = value;
                    Invalidate();
                    if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                }
            }

            public string[] Items
            {
                get { return _items; }
                set { _items = value ?? new string[0]; if (_selected >= _items.Length) _selected = 0; Invalidate(); }
            }

            Rectangle ItemRect(int i)
            {
                int n = Math.Max(1, _items.Length);
                int w = ClientSize.Width / n;
                return new Rectangle(i * w, 0, w, ClientSize.Height);
            }

            int HitTest(int x)
            {
                for (int i = 0; i < _items.Length; i++)
                    if (ItemRect(i).Contains(x, 10)) return i;
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = HitTest(e.X);
                if (h != _hover) { _hover = h; Invalidate(); }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                if (_hover != -1) { _hover = -1; Invalidate(); }
                base.OnMouseLeave(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                int i = HitTest(e.X);
                if (i >= 0) SelectedIndex = i;
                base.OnMouseDown(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                using (var b = new SolidBrush(Theme.P.Window)) g.FillRectangle(b, ClientRectangle);
                for (int i = 0; i < _items.Length; i++)
                {
                    Rectangle r = ItemRect(i);
                    bool sel = i == _selected;
                    if (i == _hover && !sel)
                    {
                        using (var b = new SolidBrush(Theme.P.Hover))
                            g.FillRectangle(b, new Rectangle(r.X + 4, 4, r.Width - 8, r.Height - 8));
                    }
                    if (sel)
                    {
                        using (var pen = new Pen(Theme.P.Accent, 2.4f))
                            g.DrawLine(pen, r.X + 10, r.Bottom - 2, r.Right - 10, r.Bottom - 2);
                    }
                    if (i == _drop)
                    {
                        using (var b = new SolidBrush(Color.FromArgb(48, Theme.P.Accent)))
                            g.FillRectangle(b, new Rectangle(r.X + 4, 4, r.Width - 8, r.Height - 8));
                        using (var pen = new Pen(Theme.P.Accent, 1.6f))
                            g.DrawRectangle(pen, new Rectangle(r.X + 4, 4, r.Width - 9, r.Height - 9));
                    }
                    TextRenderer.DrawText(g, _items[i], Font, r,
                        sel ? Theme.P.Text : Theme.P.SubtleText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                using (var pen = new Pen(Theme.P.Border))
                    g.DrawLine(pen, 0, ClientSize.Height - 1, ClientSize.Width, ClientSize.Height - 1);
            }
        }

        public class SideTabPage
        {
            public string Text;
            public Control Page;
        }

        // ---- right-side function panel: flat tab strip + switched content
        public class SideTabHost : Panel
        {
            readonly TabStrip _strip;
            readonly Panel _host;
            readonly List<SideTabPage> _pages = new List<SideTabPage>();

            // 把窗格里的文件拖到标签上：页 = 投放到哪个标签，路径 = 拖入的文件
            public event Action<SideTabPage, string[]> FilesDropped;

            public SideTabHost()
            {
                _strip = new TabStrip { Dock = DockStyle.Top };
                _host = new Panel { Dock = DockStyle.Fill };
                Controls.Add(_host);
                Controls.Add(_strip);
                _strip.SelectionChanged += delegate { Sync(); };
                BackColor = Theme.P.Window;

                _strip.AllowDrop = true;
                _strip.DragEnter += StripDrag;
                _strip.DragOver += StripDrag;
                _strip.DragLeave += delegate { _strip.DropIndex = -1; };
                _strip.DragDrop += delegate (object s, DragEventArgs e)
                {
                    int idx = _strip.DropIndex;
                    _strip.DropIndex = -1;
                    Deliver(idx, e);
                };
                _host.AllowDrop = true;
                _host.DragEnter += delegate (object s, DragEventArgs e) { Accept(e); };
                _host.DragOver += delegate (object s, DragEventArgs e) { Accept(e); };
                _host.DragDrop += delegate (object s, DragEventArgs e) { Deliver(-1, e); };
            }

            void StripDrag(object s, DragEventArgs e)
            {
                if (!Accept(e)) { _strip.DropIndex = -1; return; }
                Point pt = _strip.PointToClient(new Point(e.X, e.Y));
                _strip.DropIndex = _strip.IndexAt(pt.X);
            }

            bool Accept(DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.None; return false; }
                e.Effect = DragDropEffects.Copy;
                return true;
            }

            void Deliver(int idx, DragEventArgs e)
            {
                if (FilesDropped == null) return;
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                if (idx < 0 || idx >= _pages.Count) idx = Math.Max(0, Math.Min(_pages.Count - 1, _strip.SelectedIndex));
                _strip.SelectedIndex = idx;
                FilesDropped(_pages[idx], files);
            }

            public SideTabPage SelectedTab
            {
                get { return _pages.Count == 0 ? null : _pages[Math.Max(0, Math.Min(_pages.Count - 1, _strip.SelectedIndex))]; }
                set
                {
                    int i = _pages.IndexOf(value);
                    if (i >= 0) _strip.SelectedIndex = i;
                }
            }

            public SideTabPage AddPage(string text, Control page)
            {
                var p = new SideTabPage { Text = text, Page = page };
                _pages.Add(p);
                page.Dock = DockStyle.Fill;
                page.Visible = false;
                _host.Controls.Add(page);
                _strip.Items = _pages.ConvertAll(x => x.Text).ToArray();
                if (_pages.Count == 1) Sync();
                EnableDrop(page, p, 0);      // 页内任意位置都能接住拖进来的文件
                return p;
            }

            // 递归给页内控件挂拖放（拖到面板空白处 = 拖到当前标签）
            void EnableDrop(Control c, SideTabPage page, int depth)
            {
                if (c == null || depth > 8) return;
                c.AllowDrop = true;
                c.DragEnter += delegate (object s, DragEventArgs e) { Accept(e); };
                c.DragOver += delegate (object s, DragEventArgs e)
                {
                    if (!Accept(e)) return;
                    int i = _pages.IndexOf(page);
                    if (i >= 0 && _strip.DropIndex != i && _strip.SelectedIndex != i) _strip.DropIndex = i;
                };
                c.DragLeave += delegate { if (_strip.SelectedIndex != _pages.IndexOf(page)) _strip.DropIndex = -1; };
                c.DragDrop += delegate (object s, DragEventArgs e)
                {
                    _strip.DropIndex = -1;
                    _strip.SelectedIndex = Math.Max(0, _pages.IndexOf(page));
                    if (FilesDropped == null) return;
                    if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                    string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null || files.Length == 0) return;
                    FilesDropped(page, files);
                };
                foreach (Control ch in c.Controls) EnableDrop(ch, page, depth + 1);
            }

            void Sync()
            {
                int idx = Math.Max(0, Math.Min(_pages.Count - 1, _strip.SelectedIndex));
                for (int i = 0; i < _pages.Count; i++)
                {
                    bool on = i == idx;
                    _pages[i].Page.Visible = on;
                    if (on) _pages[i].Page.BringToFront();
                }
            }

            public void ThemeChanged()
            {
                BackColor = Theme.P.Window;
                _strip.BackColor = Theme.P.Window;
                _strip.Invalidate();
            }
        }
    }

    public class FlatToolStripRenderer : ToolStripProfessionalRenderer
    {
        public FlatToolStripRenderer() : base(new FlatColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            bool hover = item.Selected || item.Pressed;
            if (!hover) return;
            Rectangle r = new Rectangle(1, 1, item.Width - 2, item.Height - 2);
            using (var b = new SolidBrush(item.Pressed ? Theme.P.Hover : Theme.P.Hover))
                e.Graphics.FillRectangle(b, r);
            if (Theme.P.Dark)
            {
                using (var pen = new Pen(Theme.P.Border))
                    e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(Theme.P.Border))
            {
                int y = e.Item.Height / 2;
                e.Graphics.DrawLine(pen, 6, y, e.Item.Width - 6, y);
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.P.Text;
            base.OnRenderArrow(e);
        }
    }

    class FlatColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.P.Surface; } }
        public override Color MenuStripGradientBegin { get { return Theme.P.Toolbar; } }
        public override Color MenuStripGradientEnd { get { return Theme.P.Toolbar; } }
        public override Color MenuItemSelected { get { return Theme.P.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.P.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.P.Hover; } }
        public override Color MenuItemBorder { get { return Theme.P.Hover; } }
        public override Color MenuBorder { get { return Theme.P.Border; } }
        public override Color ImageMarginGradientBegin { get { return Theme.P.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.P.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.P.Surface; } }
        public override Color ToolStripGradientBegin { get { return Theme.P.Toolbar; } }
        public override Color ToolStripGradientMiddle { get { return Theme.P.Toolbar; } }
        public override Color ToolStripGradientEnd { get { return Theme.P.Toolbar; } }
        public override Color StatusStripGradientBegin { get { return Theme.P.Toolbar; } }
        public override Color StatusStripGradientEnd { get { return Theme.P.Toolbar; } }
        public override Color ButtonSelectedHighlight { get { return Theme.P.Hover; } }
        public override Color ButtonSelectedGradientBegin { get { return Theme.P.Hover; } }
        public override Color ButtonSelectedGradientEnd { get { return Theme.P.Hover; } }
        public override Color ButtonPressedGradientBegin { get { return Theme.P.Hover; } }
        public override Color ButtonPressedGradientEnd { get { return Theme.P.Hover; } }
        public override Color ButtonCheckedGradientBegin { get { return Theme.P.Selection; } }
        public override Color ButtonCheckedGradientEnd { get { return Theme.P.Selection; } }
        public override Color SeparatorDark { get { return Theme.P.Border; } }
        public override Color SeparatorLight { get { return Theme.P.Border; } }
        public override Color CheckBackground { get { return Theme.P.Selection; } }
        public override Color CheckSelectedBackground { get { return Theme.P.Selection; } }
        public override Color CheckPressedBackground { get { return Theme.P.Selection; } }
    }

    class FlatMenuRenderer : ToolStripProfessionalRenderer
    {
        public FlatMenuRenderer() : base(new FlatColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.P.Text : Theme.P.SubtleText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            // 子菜单（下拉）里 AffectedBounds 常常只覆盖条目区，剩下的边框区会被系统画成白色，
            // 所以直接铺满整块可见区域，深色主题下才不会突然冒出一块白底
            using (var b = new SolidBrush(Theme.P.Toolbar)) e.Graphics.FillRectangle(b, e.Graphics.ClipBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // 只有下拉菜单画边框；顶部菜单栏本来就不该有圈边框
            if (!(e.ToolStrip is ToolStripDropDown)) return;
            using (var p = new Pen(Theme.P.Border))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.P.Surface)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
    }

    /// <summary>
    /// 主题色的二级菜单（下拉子菜单）。系统自带的 ToolStripDropDownMenu 在深色主题下会画成白底，
    /// 所以这里自己铺底色，并把渲染器固定成主题渲染器。
    /// </summary>
    public class ThemedDropDown : ToolStripDropDownMenu
    {
        public ThemedDropDown()
        {
            ShowImageMargin = false;
            ShowCheckMargin = false;
            Renderer = new FlatMenuRenderer();
            BackColor = Theme.P.Toolbar;
            ForeColor = Theme.P.Text;
            Padding = new Padding(0, 2, 0, 2);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (var b = new SolidBrush(Theme.P.Toolbar)) e.Graphics.FillRectangle(b, ClientRectangle);
            using (var p = new Pen(Theme.P.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    // ---------------------------------------------------------------- header sort helpers
    public static class HeaderSort
    {
        const int HDM_FIRST = 0x1200;
        const int HDM_GETITEMW = HDM_FIRST + 11;
        const int HDM_SETITEMW = HDM_FIRST + 12;
        const int HDI_FORMAT = 0x0004;
        const int HDF_SORTUP = 0x0400;
        const int HDF_SORTDOWN = 0x0200;
        const int LVM_GETHEADER = 0x1000 + 31;

        [StructLayout(LayoutKind.Sequential)]
        struct HDITEM
        {
            public int mask;
            public int cxy;
            public IntPtr pszText;
            public IntPtr hbm;
            public int cchTextMax;
            public int fmt;
            public IntPtr lParam;
            public int iImage;
            public int iOrder;
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref HDITEM lParam);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static void SetArrow(ListView lv, int column, bool ascending)
        {
            if (lv == null) return;
            IntPtr header = SendMessage(lv.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
            if (header == IntPtr.Zero) return;
            for (int i = 0; i < lv.Columns.Count; i++)
            {
                var item = new HDITEM();
                item.mask = HDI_FORMAT;
                SendMessage(header, HDM_GETITEMW, (IntPtr)i, ref item);
                item.fmt &= ~(HDF_SORTUP | HDF_SORTDOWN);
                if (i == column) item.fmt |= ascending ? HDF_SORTUP : HDF_SORTDOWN;
                SendMessage(header, HDM_SETITEMW, (IntPtr)i, ref item);
            }
        }
    }
}
