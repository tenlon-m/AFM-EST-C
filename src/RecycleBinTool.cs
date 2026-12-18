using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>某个磁盘的回收站占用（用系统 API 查，比遍历 shell 项快，也不用读 $RECYCLE.BIN）。</summary>
    public class RecycleBinDrive
    {
        public string Root;      // C:\
        public long Items;
        public long Bytes;
    }

    /// <summary>
    /// 清空回收站：先按盘统计数量与体积给确认框，再调系统 API 清空；
    /// 系统 API 没有进度回调，这里每 250 ms 查一次各盘剩余量来还原真实进度。
    /// </summary>
    public static class RecycleBinTool
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        const uint NOCONFIRMATION = 0x1, NOPROGRESSUI = 0x2, NOSOUND = 0x4;

        /// <summary>查单个盘的回收站占用；失败返回 -1。</summary>
        internal static void QueryDrive(string root, out long items, out long bytes)
        {
            items = -1; bytes = -1;
            try
            {
                var info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(root, ref info) == 0) { items = info.i64NumItems; bytes = info.i64Size; }
            }
            catch { }
        }

        /// <summary>直接数 $RECYCLE.BIN\&lt;SID&gt; 里的条目（毫秒级，不受 shell 卡顿影响）；不可读返回 -1。
        /// 每个被删项对应一个 $I 元数据文件，所以数 $I 就是项数。</summary>
        internal static long QuickItems(string root, string sid, out long bytes)
        {
            return QuickItems(root, sid, true, out bytes);
        }

        /// <summary>withBytes=false 时只数条目不 stat 文件（清空过程中高频轮询用，快 10 倍）。</summary>
        internal static long QuickItems(string root, string sid, bool withBytes, out long bytes)
        {
            bytes = -1;
            try
            {
                string dir = Path.Combine(root, "$RECYCLE.BIN", sid);
                if (!Directory.Exists(dir)) { bytes = 0; return 0; }
                long n = 0, b = 0, others = 0;
                foreach (var e in Directory.EnumerateFileSystemEntries(dir))
                {
                    string name = Path.GetFileName(e);
                    if (name.StartsWith("$I", StringComparison.OrdinalIgnoreCase)) { n++; continue; }
                    others++;
                    if (!withBytes) continue;
                    try
                    {
                        var fi = new FileInfo(e);
                        if ((fi.Attributes & FileAttributes.Directory) == 0) b += fi.Length;
                    }
                    catch { }
                }
                if (n == 0) n = others;          // 老系统/异常情况没有 $I，退回数 $R
                bytes = withBytes ? b : -1;
                return n;
            }
            catch { return -1; }
        }

        /// <summary>各盘回收站的项数与字节数（只返回有内容的盘，可移动盘也算）。</summary>
        public static List<RecycleBinDrive> Snapshot()
        {
            var list = new List<RecycleBinDrive>();
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { return list; }
            foreach (var d in drives)
            {
                try
                {
                    DriveType t = d.DriveType;
                    if (t != DriveType.Fixed && t != DriveType.Removable) continue;
                    long items, bytes;
                    QueryDrive(d.Name, out items, out bytes);
                    if (items <= 0) continue;
                    list.Add(new RecycleBinDrive { Root = d.Name, Items = items, Bytes = Math.Max(0, bytes) });
                }
                catch { }
            }
            list.Sort(delegate (RecycleBinDrive a, RecycleBinDrive b) { return string.Compare(a.Root, b.Root, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        /// <summary>确认框要显示的那段文字：总量 + 各盘分布 + 不可撤销提示。</summary>
        public static string Describe(List<RecycleBinDrive> drives)
        {
            long items = 0, bytes = 0;
            var roots = new List<string>();
            foreach (var d in drives) { items += d.Items; bytes += d.Bytes; roots.Add(d.Root.TrimEnd('\\')); }
            var sb = new StringBuilder();
            sb.Append("回收站里共有 ").Append(items.ToString("N0")).Append(" 项，合计 ").Append(Fmt.Size(bytes)).Append("。\n");
            if (drives.Count > 1)
            {
                sb.Append("分布：");
                var parts = new List<string>();
                foreach (var d in drives) parts.Add(d.Root.TrimEnd('\\') + " " + d.Items.ToString("N0") + " 项 · " + Fmt.Size(d.Bytes));
                sb.Append(string.Join("，", parts.ToArray())).Append("\n");
            }
            else if (drives.Count == 1)
            {
                sb.Append("全部位于 ").Append(drives[0].Root.TrimEnd('\\')).Append("。\n");
            }
            sb.Append("\n清空后无法通过回收站还原。确定要永久删除吗？");
            return sb.ToString();
        }

        /// <summary>清空并显示进度，返回一句话结果。</summary>
        public static string EmptyAll(IWin32Window owner, List<RecycleBinDrive> drives)
        {
            if (drives == null || drives.Count == 0) return "回收站已经是空的。";
            using (var form = new EmptyRecycleForm(drives))
            {
                form.ShowDialog(owner);
                return form.Summary;
            }
        }

        /// <summary>后台线程调用：清空全部回收站（系统只支持一次清全部，传单盘参数在本机会被静默忽略）。</summary>
        internal static int EmptyAllNow()
        {
            try { return SHEmptyRecycleBin(IntPtr.Zero, null, NOCONFIRMATION | NOPROGRESSUI | NOSOUND); }
            catch (Exception ex) { Log.Warn("清空回收站失败: " + ex.Message); return -1; }
        }

        // ---------- 逐项删除实验（shell 文件夹枚举 + IFileOperation） ----------
        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IFileOperation
        {
            [PreserveSig] int Advise(IntPtr pfops, out uint pdwCookie);
            [PreserveSig] int Unadvise(uint dwCookie);
            [PreserveSig] int SetOperationFlags(uint dwOperationFlags);
            [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
            [PreserveSig] int SetProgressDialog(IntPtr popd);
            [PreserveSig] int SetProperties(IntPtr pproparray);
            [PreserveSig] int SetOwnerWindow(uint hwndOwner);
            [PreserveSig] int ApplyPropertiesToItem(IShellItem psiItem);
            [PreserveSig] int ApplyPropertiesToItems(IntPtr punkItems);
            [PreserveSig] int RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            [PreserveSig] int RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            [PreserveSig] int MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            [PreserveSig] int MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);
            [PreserveSig] int CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszCopyName, IntPtr pfopsItem);
            [PreserveSig] int CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);
            [PreserveSig] int DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
            [PreserveSig] int DeleteItems(IntPtr punkItems);
            [PreserveSig] int NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, IntPtr pfopsItem);
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted(out bool pfAnyOperationsAborted);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetParent(out IShellItem ppsi);
            [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
            [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellFolder
        {
            [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out IntPtr pidl, ref uint attrs);
            [PreserveSig] int EnumObjects(IntPtr hwnd, uint flags, out IEnumIDList list);
            [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int CompareIDs(IntPtr param, IntPtr pidl1, IntPtr pidl2);
            [PreserveSig] int CreateViewObject(IntPtr hwnd, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetAttributesOf(uint cidl, IntPtr apidl, ref uint attrs);
            [PreserveSig] int GetUIObjectOf(IntPtr hwnd, uint cidl, IntPtr apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
            [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
            [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
        }

        [ComImport, Guid("000214F2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IEnumIDList
        {
            [PreserveSig] int Next(uint celt, out IntPtr rgelt, out uint fetched);
            [PreserveSig] int Skip(uint celt);
            [PreserveSig] int Reset();
            [PreserveSig] int Clone(out IEnumIDList copy);
        }

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderIDList(ref Guid rfid, uint flags, IntPtr token, out IntPtr pidl);

        [DllImport("shell32.dll")]
        static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);

        [DllImport("shell32.dll")]
        static extern int SHCreateItemFromIDList(IntPtr pidl, ref Guid riid, out IShellItem ppv);

        /// <summary>枚举回收站所有项（IShellItem）。必须在有消息泵的线程调用。</summary>
        internal static List<IShellItem> EnumRecycleItems(out int hrOut, int max)
        {
            var result = new List<IShellItem>();
            hrOut = 0;
            Guid fid = new Guid("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
            IntPtr binPidl;
            int hr = SHGetKnownFolderIDList(ref fid, 0, IntPtr.Zero, out binPidl);
            if (hr != 0) { hrOut = hr; return result; }
            Guid iidFolder = new Guid("000214E6-0000-0000-C000-000000000046");
            IntPtr parent, child;
            hr = SHBindToParent(binPidl, ref iidFolder, out parent, out child);
            if (hr != 0) { hrOut = hr; return result; }
            var parentFolder = (IShellFolder)Marshal.GetObjectForIUnknown(parent);
            IntPtr binPtr;
            Guid iid2 = iidFolder;
            hr = parentFolder.BindToObject(child, IntPtr.Zero, ref iid2, out binPtr);
            if (hr != 0) { hrOut = hr; return result; }
            var binFolder = (IShellFolder)Marshal.GetObjectForIUnknown(binPtr);
            IEnumIDList list;
            hr = binFolder.EnumObjects(IntPtr.Zero, 0x20 | 0x40 | 0x2000, out list);
            if (hr != 0) { hrOut = hr; return result; }
            IntPtr pidlItem; uint fetched;
            int guard = 0;
            while ((max <= 0 || result.Count < max) && guard++ < 200000 &&
                   list.Next(1, out pidlItem, out fetched) == 0 && fetched == 1)
            {
                Guid iidItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                IShellItem item;
                if (SHCreateItemFromIDList(pidlItem, ref iidItem, out item) == 0 && item != null) result.Add(item);
            }
            return result;
        }

        /// <summary>用 IFileOperation 删掉给定项；返回 true 表示没被中途取消。</summary>
        internal static bool DeleteShellItems(List<IShellItem> items, out int hrOut)
        {
            hrOut = 0;
            if (items == null || items.Count == 0) return true;
            object opObj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            var op = (IFileOperation)opObj;
            int hr = op.SetOperationFlags(0x10 | 0x400);   // NOCONFIRMATION | NOERRORUI
            if (hr != 0) { hrOut = hr; return false; }
            foreach (var it in items)
            {
                hr = op.DeleteItem(it, IntPtr.Zero);
                if (hr != 0) { hrOut = hr; return false; }
            }
            hr = op.PerformOperations();
            bool aborted;
            op.GetAnyOperationsAborted(out aborted);
            hrOut = hr;
            return !aborted;
        }
    }

    /// <summary>跟随主题配色的进度条（系统 ProgressBar 只会画成绿色，和深色皮肤不搭）。
    /// Indeterminate=true 时改成来回滑动的色块，用于"总数未知、只能等"的阶段。</summary>
    public class ThemeBar : Control
    {
        double _pct;
        bool _ind;
        int _phase;
        System.Windows.Forms.Timer _anim;

        public double Pct
        {
            get { return _pct; }
            set
            {
                if (value < 0) value = 0;
                if (value > 1) value = 1;
                if (Math.Abs(value - _pct) > 0.0004) { _pct = value; Invalidate(); }
            }
        }

        /// <summary>来回滑动的“不确定进度”：表示还在跑，但算不出百分比。</summary>
        public bool Indeterminate
        {
            get { return _ind; }
            set
            {
                if (_ind == value) return;
                _ind = value;
                if (value)
                {
                    if (_anim == null)
                    {
                        _anim = new System.Windows.Forms.Timer { Interval = 40 };
                        _anim.Tick += delegate { _phase = (_phase + 2) % 200; Invalidate(); };
                    }
                    _anim.Start();
                }
                else if (_anim != null) _anim.Stop();
                Invalidate();
            }
        }

        public ThemeBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 18;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _anim != null) { try { _anim.Stop(); _anim.Dispose(); } catch { } _anim = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Theme.P.SurfaceAlt)) g.FillRectangle(b, ClientRectangle);
            if (_ind)
            {
                int cw = Math.Max(60, ClientSize.Width / 4);
                double t = _phase <= 100 ? _phase / 100.0 : (200 - _phase) / 100.0;   // 0→1→0
                int x = (int)Math.Round((ClientSize.Width - cw) * t);
                using (var b = new SolidBrush(Theme.P.Accent)) g.FillRectangle(b, x, 1, cw, ClientSize.Height - 2);
            }
            else
            {
                int w = (int)Math.Round(ClientSize.Width * _pct);
                if (w > 2)
                    using (var b = new SolidBrush(Theme.P.Accent)) g.FillRectangle(b, 0, 0, w, ClientSize.Height);
            }
            using (var p = new Pen(Theme.P.Border)) g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    /// <summary>
    /// 清空回收站的进度窗：进度 = 各盘剩余项数的下降量（系统 API 无回调，靠轮询还原），
    /// 同时显示已用时间、速率与估算剩余时间。取消只能等本次系统调用返回。
    /// </summary>
    public class EmptyRecycleForm : Form
    {
        readonly List<RecycleBinDrive> _drives;
        Label _lblTotal, _lblCurrent, _lblTime, _lblDone;
        ThemeBar _bar;
        Button _btnCancel;
        System.Windows.Forms.Timer _timer;
        volatile bool _cancel;
        volatile bool _stopMon;
        long _totalItems, _totalBytes;
        readonly object _sync = new object();
        long _liveItems, _liveBytes;      // 已清空项数/字节（监控线程写、UI 线程读）
        DateTime _start;
        string _sid;                      // 当前用户 SID：进度直接数 $RECYCLE.BIN\<SID> 目录
        bool _fastOk = true;
        public string Summary = "";
        /// <summary>演练模式：只走界面流程、不真删（自检截图用）。</summary>
        public bool DryRun;
        public bool AllowClose;
        /// <summary>给自检采样用：当前进度那一行。</summary>
        public string ProgressText { get { return _lblDone == null ? "" : _lblDone.Text; } }

        public EmptyRecycleForm(List<RecycleBinDrive> drives)
        {
            _drives = drives;
            _sid = DeepClean.CurrentSid();
            var roots = new List<string>();
            foreach (var d in drives) { _totalItems += d.Items; _totalBytes += d.Bytes; roots.Add(d.Root.TrimEnd('\\')); }

            Text = "正在清空回收站";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 232);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Theme.P.Window;
            ForeColor = Theme.P.Text;

            int y = 14;
            _lblTotal = MakeLabel(16, y, 528, "共 " + _totalItems.ToString("N0") + " 项 · " + Fmt.Size(_totalBytes) + "（" + string.Join("、", roots.ToArray()) + "）"); y += 26;
            _lblCurrent = MakeLabel(16, y, 528, "准备中…"); y += 28;
            _bar = new ThemeBar { Left = 16, Top = y, Width = 528, Height = 18 };
            Controls.Add(_bar); y += 30;
            _lblTime = MakeLabel(16, y, 528, "已用 0 秒"); y += 24;
            _lblDone = MakeLabel(16, y, 528, ""); y += 34;

            _btnCancel = new Button { Text = "取消", Left = 464, Top = y, Width = 80, Height = 26 };
            _btnCancel.Click += delegate { _cancel = true; _btnCancel.Enabled = false; _btnCancel.Text = "正在停止…"; };
            Controls.Add(_btnCancel);

            Controls.Add(_lblTotal);
            Controls.Add(_lblCurrent);
            Controls.Add(_lblTime);
            Controls.Add(_lblDone);

            Shown += delegate { StartWork(); };
            FormClosing += delegate (object s, FormClosingEventArgs e) { if (!AllowClose && _timer != null && _timer.Enabled) e.Cancel = true; };
        }

        static Label MakeLabel(int x, int y, int w, string text)
        {
            return new Label { Left = x, Top = y, Width = w, Height = 20, Text = text, AutoEllipsis = true };
        }

        /// <summary>清空进度用的“还剩多少”：优先直接数目录（毫秒级），不可读才退回系统接口。
        /// 轮询只数条目不算体积，体积按“总量 - 已清字节”由周期性的完整统计补正。</summary>
        void Remain(out long items, out long bytes)
        {
            items = 0; bytes = 0;
            foreach (var d in _drives)
            {
                long it = -1, by = -1;
                if (_fastOk && !string.IsNullOrEmpty(_sid)) it = RecycleBinTool.QuickItems(d.Root, _sid, false, out by);
                if (it < 0)
                {
                    _fastOk = false;
                    long q1, q2;
                    RecycleBinTool.QueryDrive(d.Root, out q1, out q2);
                    it = q1 < 0 ? 0 : q1;
                    by = Math.Max(0, q2);
                }
                if (it > 0) items += it;
                if (by > 0) bytes += by;
            }
            if (bytes <= 0 && _totalBytes > 0)
            {
                // 只数条目拿不到体积：按剩余项数比例估算（进度条只用它显示“已释放”）
                bytes = _totalItems <= 0 ? 0 : (long)(_totalBytes * ((double)items / _totalItems));
            }
        }

        void StartWork()
        {
            _start = DateTime.Now;
            _timer = new System.Windows.Forms.Timer { Interval = 200 };
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Run(); });
        }

        void SetLive(long items, long bytes)
        {
            lock (_sync) { _liveItems = items; _liveBytes = bytes; }
        }

        void GetLive(out long items, out long bytes)
        {
            lock (_sync) { items = _liveItems; bytes = _liveBytes; }
        }

        void Run()
        {
            _stopMon = false;
            System.Threading.Thread mon = null;
            if (!DryRun)
            {
                mon = new System.Threading.Thread(delegate ()
                {
                    while (!_stopMon)
                    {
                        long remain, remainBytes;
                        Remain(out remain, out remainBytes);
                        long doneItems = _totalItems - remain;
                        long doneBytes = _totalBytes - remainBytes;
                        if (doneItems < 0) doneItems = 0;
                        if (doneItems > _totalItems) doneItems = _totalItems;
                        if (doneBytes < 0) doneBytes = 0;
                        if (doneBytes > _totalBytes) doneBytes = _totalBytes;
                        SetLive(doneItems, doneBytes);
                        System.Threading.Thread.Sleep(250);
                    }
                });
                mon.IsBackground = true;
                mon.Start();
            }

            int hr;
            if (DryRun)
            {
                for (int k = 1; k <= 12; k++)
                {
                    SetLive(_totalItems * k / 12, _totalBytes * k / 12);
                    System.Threading.Thread.Sleep(160);
                }
                hr = 0;
            }
            else hr = RecycleBinTool.EmptyAllNow();

            _stopMon = true;
            if (mon != null) { try { mon.Join(900); } catch { } }

            long leftItems, leftBytes;
            Remain(out leftItems, out leftBytes);
            long doneItems2 = Math.Max(0, _totalItems - Math.Max(0, leftItems));

            var sb = new StringBuilder();
            sb.Append("回收站清空完成：已删除 ").Append(doneItems2.ToString("N0")).Append(" 项");
            long doneBytes2 = Math.Max(0, _totalBytes - Math.Max(0, leftBytes));
            if (doneBytes2 > 0) sb.Append("，释放 ").Append(Fmt.Size(doneBytes2));
            if (leftItems > 0)
                sb.Append("；仍有 ").Append(leftItems.ToString("N0")).Append(" 项未能删除（可能被程序占用或权限不足），可稍后再试");
            if (hr != 0 && hr != 1)
                sb.Append("；系统返回 0x").Append(hr.ToString("X"));
            if (_cancel) sb.Append("（已取消，只清了当前这一批）");
            sb.Append("。耗时 ").Append(((DateTime.Now - _start).TotalSeconds).ToString("0.0")).Append(" 秒");
            Summary = sb.ToString();

            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (_timer != null) _timer.Stop();
                    // 停在“完成”状态 1 秒，让人看清结果，再自动关闭
                    Text = "清空完成";
                    _lblCurrent.Text = "完成";
                    try { _bar.Pct = 1; } catch { }
                    _lblTime.Text = "用时 " + FmtEta((DateTime.Now - _start).TotalSeconds);
                    _btnCancel.Enabled = false;
                    _btnCancel.Text = "完成";
                    var t2 = new System.Windows.Forms.Timer { Interval = 900 };
                    t2.Tick += delegate { t2.Stop(); AllowClose = true; Close(); };
                    t2.Start();
                }));
            }
            catch { }
        }

        void Tick()
        {
            double sec = (DateTime.Now - _start).TotalSeconds;
            long doneItems, doneBytes;
            GetLive(out doneItems, out doneBytes);
            double pctReal = _totalItems <= 0 ? 1 : Math.Min(1, Math.Max(0, (double)doneItems / _totalItems));
            _bar.Pct = pctReal;

            _lblCurrent.Text = "正在清空回收站… 系统正在逐个删除，进度按剩余项数实时计算";
            string eta;
            if (doneItems <= 0)
                eta = "预计剩余：计算中…";
            else
            {
                double rate = doneItems / Math.Max(0.6, sec);          // 项/秒
                double left = Math.Max(0, _totalItems - doneItems) / Math.Max(0.3, rate);
                eta = "预计剩余：" + FmtEta(left) + "（" + rate.ToString("0.0") + " 项/秒）";
            }
            _lblTime.Text = "已用 " + FmtEta(sec) + "  ·  " + eta;
            int pct = _totalItems <= 0 ? 100 : (int)Math.Min(100, doneItems * 100.0 / _totalItems);
            _lblDone.Text = "已清空 " + pct + "%（" + doneItems.ToString("N0") + " / " + _totalItems.ToString("N0") + " 项 · "
                + Fmt.Size(doneBytes) + " / " + Fmt.Size(_totalBytes) + "）";
        }

        static string FmtEta(double seconds)
        {
            if (seconds < 1) return "不到 1 秒";
            if (seconds < 60) return "约 " + Math.Round(seconds) + " 秒";
            int m = (int)(seconds / 60), s = (int)Math.Round(seconds % 60);
            if (s == 60) { m++; s = 0; }
            if (m < 60) return "约 " + m + " 分 " + s + " 秒";
            return "约 " + (m / 60) + " 小时 " + (m % 60) + " 分";
        }
    }

    /// <summary>
    /// 回收站统计结果。系统接口 SHQueryRecycleBin 在项数多时要整秒级（本机 D 盘 2 万项实测 2.2 秒），
    /// 所以统计一律放后台线程做，UI 线程只显示进度。
    /// </summary>
    public class RecycleProbe
    {
        public bool Deep;
        public List<RecycleBinDrive> Drives = new List<RecycleBinDrive>();
        public List<string> BinDirs = new List<string>();
        public List<int> BinCounts = new List<int>();
        public string Sid = "";
        public bool Cancelled;
        public string Error = "";
        public long ElapsedMs;

        public long BinEntries
        {
            get { long s = 0; foreach (var c in BinCounts) s += c; return s; }
        }
        public long TotalItems { get { long s = 0; foreach (var d in Drives) s += d.Items; return s; } }
        public long TotalBytes { get { long s = 0; foreach (var d in Drives) s += d.Bytes; return s; } }
    }

    /// <summary>
    /// “正在统计回收站”窗：后台线程查各盘占用（深度清理模式再数 $RECYCLE.BIN 条目），
    /// 界面显示不确定进度条 + 当前阶段 + 已用时间，随时可取消，绝不阻塞 UI。
    /// </summary>
    public class RecycleProbeForm : Form
    {
        readonly bool _deep;
        Label _lblHead, _lblStage, _lblTime, _lblNote;
        ThemeBar _bar;
        Button _btnCancel;
        System.Windows.Forms.Timer _timer;
        DateTime _start;
        volatile bool _cancel;
        readonly object _sync = new object();
        string _stage = "准备中…";
        public RecycleProbe Result;
        public bool AllowClose;

        public string StageText { get { lock (_sync) return _stage; } }

        public RecycleProbeForm(bool deep)
        {
            _deep = deep;
            Text = deep ? "深度清理 — 正在统计" : "清空回收站 — 正在统计";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 196);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Theme.P.Window;
            ForeColor = Theme.P.Text;

            int y = 14;
            _lblHead = MakeLabel(16, y, 528, deep ? "正在统计回收站与各盘 $RECYCLE.BIN…" : "正在读取回收站占用…");
            Controls.Add(_lblHead); y += 26;
            _bar = new ThemeBar { Left = 16, Top = y, Width = 528, Height = 18, Indeterminate = true };
            Controls.Add(_bar); y += 28;
            _lblStage = MakeLabel(16, y, 528, "准备中…");
            Controls.Add(_lblStage); y += 24;
            _lblTime = MakeLabel(16, y, 528, "已用不到 1 秒");
            Controls.Add(_lblTime); y += 26;
            _lblNote = MakeLabel(16, y, 528, "统计在后台进行，窗口可以拖动、不会卡住；完成后会弹出确认框。");
            Controls.Add(_lblNote); y += 34;
            _btnCancel = new Button { Text = "取消", Left = 464, Top = y, Width = 80, Height = 26 };
            _btnCancel.Click += delegate { CancelWork(); };
            Controls.Add(_btnCancel);

            Shown += delegate { StartWork(); };
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (!AllowClose) { e.Cancel = true; CancelWork(); }
            };
        }

        static Label MakeLabel(int x, int y, int w, string text)
        {
            return new Label { Left = x, Top = y, Width = w, Height = 20, Text = text, AutoEllipsis = true };
        }

        /// <summary>用户取消：立刻关窗，后台那次查询的结果直接丢掉。</summary>
        void CancelWork()
        {
            if (_cancel) return;
            _cancel = true;
            try { _btnCancel.Enabled = false; _btnCancel.Text = "已取消"; } catch { }
            AllowClose = true;
            Close();
        }

        void StartWork()
        {
            _start = DateTime.Now;
            _timer = new System.Windows.Forms.Timer { Interval = 150 };
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Run(); });
        }

        void SetStage(string text)
        {
            lock (_sync) _stage = text;
            try
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(delegate { if (!IsDisposed) _lblStage.Text = text; }));
            }
            catch { }
        }

        static string ShortRoot(string dir)
        {
            try
            {
                string root = Path.GetPathRoot(dir);
                return string.IsNullOrEmpty(root) ? dir : root.TrimEnd('\\');
            }
            catch { return dir; }
        }

        void Run()
        {
            var r = new RecycleProbe { Deep = _deep };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (_deep)
                {
                    SetStage("扫描各盘 $RECYCLE.BIN…");
                    var dirs = DeepClean.BinDirs(out r.Sid);
                    r.BinDirs.AddRange(dirs);
                    for (int i = 0; i < dirs.Count; i++)
                    {
                        if (_cancel) break;
                        SetStage("统计 " + ShortRoot(dirs[i]) + " 的回收站条目…（" + (i + 1) + "/" + dirs.Count + "）");
                        r.BinCounts.Add(DeepClean.CountEntries(dirs[i]));
                    }
                }

                var ds = new List<DriveInfo>();
                try
                {
                    foreach (var d in DriveInfo.GetDrives())
                    {
                        try
                        {
                            DriveType t = d.DriveType;
                            if (t == DriveType.Fixed || t == DriveType.Removable) ds.Add(d);
                        }
                        catch { }
                    }
                }
                catch { }

                for (int i = 0; i < ds.Count; i++)
                {
                    if (_cancel) break;
                    string name = ds[i].Name;
                    SetStage("查询 " + name.TrimEnd('\\') + " 回收站…（" + (i + 1) + "/" + ds.Count + " 个磁盘）");
                    long items, bytes;
                    RecycleBinTool.QueryDrive(name, out items, out bytes);
                    if (items > 0) r.Drives.Add(new RecycleBinDrive { Root = name, Items = items, Bytes = Math.Max(0, bytes) });
                }
                r.Drives.Sort(delegate (RecycleBinDrive a, RecycleBinDrive b)
                { return string.Compare(a.Root, b.Root, StringComparison.OrdinalIgnoreCase); });
            }
            catch (Exception ex) { r.Error = ex.Message; }

            r.ElapsedMs = sw.ElapsedMilliseconds;
            r.Cancelled = _cancel;
            Result = r;
            if (_cancel) return;

            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (_timer != null) _timer.Stop();
                    AllowClose = true;
                    try { _bar.Indeterminate = false; _bar.Pct = 1; } catch { }
                    try { _lblStage.Text = "统计完成"; } catch { }
                    Close();
                }));
            }
            catch { }
        }

        void Tick()
        {
            double sec = (DateTime.Now - _start).TotalSeconds;
            _lblTime.Text = "已用 " + FmtEta(sec) + "（后台统计，界面可正常操作）";
            string s = StageText;
            if (_lblStage.Text != s) _lblStage.Text = s;
        }

        /// <summary>后台统计，返回结果；用户中途取消返回 null。</summary>
        public static RecycleProbe Run(IWin32Window owner, bool deep)
        {
            using (var f = new RecycleProbeForm(deep))
            {
                f.ShowDialog(owner);
                return f.Result != null && !f.Result.Cancelled ? f.Result : null;
            }
        }

        static string FmtEta(double seconds)
        {
            if (seconds < 1) return "不到 1 秒";
            if (seconds < 60) return "约 " + Math.Round(seconds) + " 秒";
            int m = (int)(seconds / 60), s = (int)Math.Round(seconds % 60);
            if (s == 60) { m++; s = 0; }
            return m < 60 ? "约 " + m + " 分 " + s + " 秒" : "约 " + (m / 60) + " 小时 " + (m % 60) + " 分";
        }
    }
}
