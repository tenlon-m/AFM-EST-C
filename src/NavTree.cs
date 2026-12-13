using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>导航树：拦下“点 +/− 按钮”这一种鼠标操作，改由程序自己展开/折叠。
    /// 系统树控件在“按下时展开、松开时再反转一次”的情况下会把刚展开的节点又收回去
    /// （表现为：按住能展开，一松手就折叠，只有快速点击才行），所以这里不让它自己处理。</summary>
    public class NavTree : TreeView
    {
        /// <summary>点击 +/− 时回调；返回 true 表示已接管，系统控件不再处理。</summary>
        public Func<TreeNode, bool> ButtonToggle;

        bool _swallowUp;

        [StructLayout(LayoutKind.Sequential)]
        struct TVHITTESTINFO
        {
            public int x;
            public int y;
            public int flags;
            public IntPtr hItem;
        }

        const int WM_LBUTTONDOWN = 0x0201;
        const int WM_LBUTTONUP = 0x0202;
        const int WM_LBUTTONDBLCLK = 0x0203;
        const int TVM_HITTEST = 0x1111;
        const int TVHT_ONITEMBUTTON = 0x0010;   // 注意：是 0x10（0x20 是 ONITEMRIGHT，别搞混）

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref TVHITTESTINFO lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int left, top, right, bottom; }

        const int TVM_GETITEMRECT = 0x1104;

        // 自检用：节点所在行的矩形
        Rectangle RowRect(TreeNode node)
        {
            var r = new RECT();
            r.left = (int)node.Handle;
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(RECT)));
            try
            {
                Marshal.StructureToPtr(r, p, false);
                SendMessage(Handle, TVM_GETITEMRECT, (IntPtr)1, p);
                r = (RECT)Marshal.PtrToStructure(p, typeof(RECT));
            }
            finally { Marshal.FreeHGlobal(p); }
            return Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
        }

        // 自检用：找出该行“+”/“−”小方块的位置；找不到返回 null
        public System.Drawing.Point? FindButtonPoint(TreeNode node)
        {
            if (node == null || Handle == IntPtr.Zero) return null;
            try { node.EnsureVisible(); } catch { }
            Rectangle r = RowRect(node);
            int y = r.Top + r.Height / 2;
            for (int x = Math.Max(0, r.Left - 28); x <= r.Left + 10; x++)
                if (HitButton(x, y) == node) return new System.Drawing.Point(x, y);
            return null;
        }

        // 自检用：把行矩形与“+”附近命中情况打印出来（排查定位失败时用）
        public string DebugInfo(TreeNode node)
        {
            if (node == null) return "节点为空";
            try { node.EnsureVisible(); } catch { }
            Rectangle r = RowRect(node);
            var sb = new System.Text.StringBuilder();
            sb.Append("行矩形=[" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + "] 可见=" + (r.Height > 0));
            int y = r.Top + r.Height / 2;
            for (int x = Math.Max(0, r.Left - 30); x <= r.Left + 12; x += 2)
            {
                var ht = new TVHITTESTINFO();
                ht.x = x; ht.y = y;
                SendMessage(Handle, TVM_HITTEST, IntPtr.Zero, ref ht);
                if ((ht.flags & TVHT_ONITEMBUTTON) != 0) sb.Append(" · 按钮@" + x + "(" + (TreeNode.FromHandle(this, ht.hItem) == node ? "本节点" : "别的节点") + ")");
            }
            return sb.ToString();
        }

        // 自检用：往树上发一条鼠标按下/松开（走真实的消息路径）
        public void SendMouse(bool down, System.Drawing.Point p)
        {
            SendMessage(Handle, down ? WM_LBUTTONDOWN : WM_LBUTTONUP,
                (IntPtr)(down ? 1 : 0), (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)));
        }

        // 横向滚动条当前的位置（自检用；0 = 最左）
        [StructLayout(LayoutKind.Sequential)]
        struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin;
            public int nMax;
            public uint nPage;
            public int nPos;
            public int nTrackPos;
        }

        [DllImport("user32.dll")]
        static extern bool GetScrollInfo(IntPtr hWnd, int nBar, ref SCROLLINFO si);

        public int HScrollPos()
        {
            try
            {
                if (Handle == IntPtr.Zero) return 0;
                var si = new SCROLLINFO();
                si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
                si.fMask = 0x17;                       // SIF_ALL
                if (GetScrollInfo(Handle, 0 /*SB_HORZ*/, ref si)) return si.nPos;
            }
            catch { }
            return 0;
        }

        // 把横向滚动条拨回最左：显示根目录那一层，右侧展开的结构由用户自己拖
        public void ScrollHorizontalToLeft()
        {
            if (Handle == IntPtr.Zero) return;
            for (int i = 0; i < 4 && HScrollPos() > 0; i++)
                SendMessage(Handle, 0x0114 /*WM_HSCROLL*/, (IntPtr)6 /*SB_LEFT*/, IntPtr.Zero);
        }

        // 命中“+”/“−”小方块时返回对应节点，否则返回 null
        TreeNode HitButton(int clientX, int clientY)
        {
            if (Handle == IntPtr.Zero) return null;
            var ht = new TVHITTESTINFO();
            ht.x = clientX;
            ht.y = clientY;
            SendMessage(Handle, TVM_HITTEST, IntPtr.Zero, ref ht);
            if ((ht.flags & TVHT_ONITEMBUTTON) == 0 || ht.hItem == IntPtr.Zero) return null;
            return TreeNode.FromHandle(this, ht.hItem);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_LBUTTONDOWN || m.Msg == WM_LBUTTONDBLCLK)
            {
                int lp = m.LParam.ToInt32();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                TreeNode node = HitButton(x, y);
                if (node != null && ButtonToggle != null)
                {
                    _swallowUp = true;          // 配套吞掉松开消息，避免系统再反转一次
                    try { if (CanFocus) Focus(); } catch { }   // 保持“点一下就能用键盘操作树”的习惯
                    ButtonToggle(node);
                    return;
                }
            }
            if (_swallowUp && m.Msg == WM_LBUTTONUP)
            {
                _swallowUp = false;
                return;
            }
            base.WndProc(ref m);
        }
    }
}