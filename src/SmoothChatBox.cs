using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AfmEst
{
    // 流式输出用的富文本框：整批落字 + 一次性滚到底，避免逐字 AppendText/ScrollToCaret 造成的抖动
    public class SmoothChatBox : RichTextBox
    {
        const int WM_SETREDRAW = 0x000B;
        const int WM_VSCROLL = 0x0115;
        const int WM_MOUSEWHEEL = 0x020A;
        const int SB_VERT = 1;
        const int SB_BOTTOM = 7;
        const int SIF_ALL = 0x17;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern bool GetScrollInfo(IntPtr hWnd, int fnBar, ref SCROLLINFO si);

        [StructLayout(LayoutKind.Sequential)]
        struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin, nMax, nPage, nPos, nTrackPos;
        }

        bool _stick = true;      // 是否跟随最新内容（用户往上翻后就不再拽回底部）
        int _suspend;

        /// <summary>用户是否停在底部（允许几个像素误差）</summary>
        public bool IsAtBottom(int slack)
        {
            if (!IsHandleCreated) return true;
            var si = new SCROLLINFO();
            si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
            si.fMask = SIF_ALL;
            if (!GetScrollInfo(Handle, SB_VERT, ref si)) return true;
            if (si.nPage == 0) return true;                      // 还没排版好，当作在底部
            return si.nPos >= si.nMax - si.nPage - slack;
        }

        /// <summary>当前纵向滚动位置（自检用：流式时应单调不减，不能来回跳）</summary>
        public int ScrollPosition
        {
            get
            {
                if (!IsHandleCreated) return 0;
                var si = new SCROLLINFO();
                si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
                si.fMask = SIF_ALL;
                if (!GetScrollInfo(Handle, SB_VERT, ref si)) return 0;
                return si.nPos;
            }
        }

        void SuspendRedraw()
        {
            if (_suspend++ == 0) SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }

        void ResumeRedraw()
        {
            if (_suspend == 0) return;
            if (--_suspend == 0)
            {
                SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                Invalidate();
            }
        }

        // 直接滚到最后一行：比 ScrollToCaret 少一次“先定位 caret 再校正”的跳动
        public void ScrollToBottomSoft()
        {
            if (!IsHandleCreated) return;
            SendMessage(Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero);
        }

        /// <summary>整批追加一段带样式的文字；一批只重绘一次、只滚一次</summary>
        // 聊天区最多留这么多字，超出就丢最早的，避免长对话越用越卡
        public int MaxKeep = 240000;

        public void AppendSmooth(string text, Color color, Font font)
        {
            AppendSmooth(text, color, font, null);
        }

        /// <summary>同上，附带制表位（渲染 Markdown 表格时用，让各列对齐）</summary>
        public void AppendSmooth(string text, Color color, Font font, int[] tabs)
        {
            if (string.IsNullOrEmpty(text)) return;
            // 聊天越堆越长会让重排越来越慢（打字都发涩）：超过上限就砍掉最早的 1/4
            try
            {
                if (TextLength > MaxKeep)
                {
                    int cut = TextLength - (MaxKeep - MaxKeep / 4);
                    Select(0, cut);
                    SelectedText = "……（更早的对话已省略，可点「清空」重来）\r\n";
                }
            }
            catch { }
            bool wasBottom = IsAtBottom(4);
            SuspendRedraw();
            try
            {
                Select(TextLength, 0);
                SelectionColor = color;
                if (font != null) SelectionFont = font;
                if (tabs != null && tabs.Length > 0) { try { SelectionTabs = tabs; } catch { } }
                SelectedText = text;                 // 等价 AppendText，但不会触发整体重排闪烁
            }
            finally { ResumeRedraw(); }

            if (wasBottom) { _stick = true; ScrollToBottomSoft(); }
            else _stick = false;
        }

        /// <summary>大段重排（如流式结束后格式化 Markdown）时用这个包起来</summary>
        public void BeginBatch() { SuspendRedraw(); }
        public void EndBatch()
        {
            ResumeRedraw();
            if (_stick) ScrollToBottomSoft();
        }

        public void ResetScrollState() { _stick = true; }

        protected override void WndProc(ref Message m)
        {
            bool scrollMsg = m.Msg == WM_VSCROLL || m.Msg == WM_MOUSEWHEEL
                             || m.Msg == 0x0201 /*WM_LBUTTONDOWN*/ || m.Msg == 0x0200 /*WM_MOUSEMOVE*/;
            base.WndProc(ref m);
            if (scrollMsg && _suspend == 0 && IsHandleCreated)
                _stick = IsAtBottom(4);
        }
    }
}
