using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public static class Performance
    {
        public static double CpuPercent;
        public static double MemoryPercent;
        public static long MemoryUsed;
        public static long MemoryTotal;

        static ulong _prevIdle, _prevKernel, _prevUser;
        static bool _inited;

        public static void Sample()
        {
            try
            {
                Native.FILETIME idle, kernel, user;
                if (Native.GetSystemTimes(out idle, out kernel, out user))
                {
                    ulong i = (ulong)Native.FileTimeToLong(idle);
                    ulong k = (ulong)Native.FileTimeToLong(kernel);
                    ulong u = (ulong)Native.FileTimeToLong(user);
                    if (_inited)
                    {
                        ulong di = i - _prevIdle;
                        ulong dk = k - _prevKernel;
                        ulong du = u - _prevUser;
                        ulong total = dk + du;
                        if (total > 0)
                        {
                            double busy = (double)(total - di);
                            CpuPercent = Math.Max(0, Math.Min(100, busy * 100.0 / total));
                        }
                    }
                    _prevIdle = i; _prevKernel = k; _prevUser = u;
                    _inited = true;
                }
            }
            catch { }
            try
            {
                var mem = new Native.MEMORYSTATUSEX();
                if (Native.GlobalMemoryStatusEx(mem))
                {
                    MemoryTotal = (long)mem.ullTotalPhys;
                    MemoryUsed = (long)(mem.ullTotalPhys - mem.ullAvailPhys);
                    MemoryPercent = mem.ullTotalPhys > 0 ? (double)mem.ullTotalPhys * 0 + (double)(mem.ullTotalPhys - mem.ullAvailPhys) * 100.0 / mem.ullTotalPhys : 0;
                }
            }
            catch { }
        }
    }

    /// <summary>PDH 通配计数器：一次采集拿到同名计数器的所有实例值。</summary>
    internal class PdhQuery
    {
        const uint PDH_FMT_DOUBLE = 0x00000200;

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
        [DllImport("pdh.dll")]
        static extern uint PdhCloseQuery(IntPtr query);

        [StructLayout(LayoutKind.Sequential)]
        struct FmtItem
        {
            public IntPtr Name;
            public uint Status;
            public double Value;
        }

        IntPtr _query, _counter;
        bool _ready;
        public bool Ready { get { return _ready; } }

        public bool Open(string counterPath)
        {
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) return false;
                if (PdhAddEnglishCounter(_query, counterPath, IntPtr.Zero, out _counter) != 0)
                {
                    PdhCloseQuery(_query);
                    _query = IntPtr.Zero;
                    return false;
                }
                PdhCollectQueryData(_query);   // 首帧建基线
                _ready = true;
                return true;
            }
            catch { return false; }
        }

        /// <summary>采集并返回 (实例名, 数值) 列表，按实例名过滤。</summary>
        public List<KeyValuePair<string, double>> Collect(Func<string, bool> filter)
        {
            var list = new List<KeyValuePair<string, double>>();
            if (!_ready) return list;
            try
            {
                if (PdhCollectQueryData(_query) != 0) return list;
                uint size = 0, count = 0;
                uint rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
                if (size == 0) return list;
                IntPtr buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out count, buf);
                    if (rc != 0) return list;
                    int stride = Marshal.SizeOf(typeof(FmtItem));
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr p = new IntPtr(buf.ToInt64() + i * stride);
                        var item = (FmtItem)Marshal.PtrToStructure(p, typeof(FmtItem));
                        string name = item.Name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(item.Name);
                        if (filter != null && !filter(name)) continue;
                        if (item.Status != 0) continue;
                        if (double.IsNaN(item.Value) || double.IsInfinity(item.Value)) continue;
                        list.Add(new KeyValuePair<string, double>(name, item.Value));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { }
            return list;
        }
    }

    /// <summary>GPU 占用 / 显存占用（PDH，无需管理员权限，兼容 Intel/AMD/NVIDIA）。</summary>
    public static class GpuInfo
    {
        public static double UsagePercent;
        public static long MemUsed;
        public static long MemTotal;
        public static bool Available;
        public static string[] Names = new string[0];

        static PdhQuery _engines = new PdhQuery();
        static PdhQuery _memory = new PdhQuery();
        static bool _init;
        static bool _memReady;

        public static void Init()
        {
            if (_init) return;
            _init = true;
            try
            {
                var names = new List<string>();
                using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string name = Convert.ToString(mo["Name"]).Trim();
                        if (name.Length > 0) names.Add(name);
                    }
                }
                Names = names.ToArray();

                // 多显卡（含虚拟显示驱动）时以显存最大的那块为主显卡，避免把虚拟显卡算进总量
                var adapters = ReadAdaptersFromRegistry();
                long best = 0; string bestName = null;
                foreach (var a in adapters)
                {
                    if (a.Value > best) { best = a.Value; bestName = a.Key; }
                }
                MemTotal = best;
                if (!string.IsNullOrEmpty(bestName)) PrimaryName = bestName;
                if (string.IsNullOrEmpty(PrimaryName) && Names.Length > 0) PrimaryName = Names[0];
                Available = _engines.Open(@"\GPU Engine(*)\Utilization Percentage");
                _memReady = _memory.Open(@"\GPU Adapter Memory(*)\Dedicated Usage");
            }
            catch (Exception ex) { Log.Warn("GPU 信息初始化失败: " + ex.Message); }
        }

        public static string PrimaryName = "";

        // 注册表里的 qwMemorySize 是 64 位字节数，比 WMI AdapterRAM（32 位上限 4GB）准确
        static List<KeyValuePair<string, long>> ReadAdaptersFromRegistry()
        {
            var list = new List<KeyValuePair<string, long>>();
            try
            {
                using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return list;
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;
                        using (var k = cls.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            object v = k.GetValue("HardwareInformation.qwMemorySize");
                            if (v == null) continue;
                            long bytes = 0;
                            try { bytes = Convert.ToInt64(v); } catch { }
                            string desc = Convert.ToString(k.GetValue("DriverDesc") ?? "").Trim();
                            if (bytes > 0) list.Add(new KeyValuePair<string, long>(desc, bytes));
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        public static void Sample()
        {
            Init();
            long used = 0;
            string primaryLuid = null;
            if (_memReady)
            {
                try
                {
                    long bestMem = -1;
                    foreach (var kv in _memory.Collect(delegate (string n) { return n == null || n.IndexOf("pid_", StringComparison.OrdinalIgnoreCase) < 0; }))
                    {
                        used += (long)kv.Value;
                        string luid = LuidOf(kv.Key ?? "");
                        if ((long)kv.Value > bestMem) { bestMem = (long)kv.Value; primaryLuid = luid; }
                    }
                    MemUsed = used;
                }
                catch { }
            }
            try
            {
                // 每个进程的 3D 引擎都要计入；有虚拟显示驱动时只统计主显卡（显存占用最大的那块），
                // 与任务管理器“GPU 利用率 = 主适配器 3D 引擎合计”的口径一致
                var perAdapter = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in _engines.Collect(delegate (string n) { return n != null && n.Contains("engtype_3D"); }))
                {
                    string luid = LuidOf(kv.Key ?? "");
                    double cur;
                    perAdapter.TryGetValue(luid, out cur);
                    perAdapter[luid] = cur + kv.Value;
                }
                double best = 0;
                if (primaryLuid != null && perAdapter.ContainsKey(primaryLuid)) best = perAdapter[primaryLuid];
                else foreach (var v in perAdapter.Values) if (v > best) best = v;
                UsagePercent = Math.Max(0, Math.Min(100, best));
            }
            catch { }
        }

        static string LuidOf(string instance)
        {
            int i = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return "";
            int j = instance.IndexOf("_phys_", i, StringComparison.OrdinalIgnoreCase);
            return j > i ? instance.Substring(i, j - i) : instance.Substring(i);
        }

        public static double MemPercent { get { return MemTotal > 0 ? Math.Min(100, MemUsed * 100.0 / MemTotal) : 0; } }
    }

    /// <summary>网络实时速率（所有活动物理网卡求和，字节/秒）。</summary>
    public static class NetSpeed
    {
        public static double DownBytesPerSec;
        public static double UpBytesPerSec;
        public static string ActiveSummary = "";
        public static bool Available;

        static long _prevRx = -1, _prevTx = -1;
        static DateTime _prevAt = DateTime.MinValue;

        public static void Sample()
        {
            try
            {
                long rx = 0, tx = 0;
                var sb = new StringBuilder();
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPv4InterfaceStatistics st = null;
                    try { st = ni.GetIPv4Statistics(); } catch { continue; }
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                    if (sb.Length < 90)
                    {
                        var ips = ni.GetIPProperties().UnicastAddresses
                            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            .Select(a => a.Address.ToString()).ToArray();
                        if (ips.Length > 0) sb.Append(ni.Name + "  " + string.Join(", ", ips) + "    ");
                    }
                }
                Available = rx > 0 || tx > 0;
                DateTime now = DateTime.UtcNow;
                if (_prevRx >= 0)
                {
                    double secs = (now - _prevAt).TotalSeconds;
                    if (secs > 0.05)
                    {
                        DownBytesPerSec = Math.Max(0, (rx - _prevRx) / secs);
                        UpBytesPerSec = Math.Max(0, (tx - _prevTx) / secs);
                    }
                }
                _prevRx = rx; _prevTx = tx; _prevAt = now;
                ActiveSummary = sb.ToString().Trim();
            }
            catch { }
        }

        public static string Rate(double bytesPerSec)
        {
            return Fmt.Size((long)Math.Round(bytesPerSec)) + "/s";
        }
    }

    public class UsageBar : Control
    {
        double _value;
        public Color BarColor = Color.FromArgb(0, 120, 212);

        public double Value
        {
            get { return _value; }
            set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        public UsageBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            Height = 8;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = RoundRect(r, Math.Min(4, Height / 2)))
            {
                using (var b = new SolidBrush(Theme.P.Dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(230, 230, 230))) g.FillPath(b, path);
                int w = (int)((Width - 1) * (_value / 100.0));
                if (w > 0)
                {
                    var fill = new Rectangle(0, 0, Math.Max(2, w), Height - 1);
                    using (var path2 = RoundRect(fill, Math.Min(4, Height / 2)))
                    using (var b2 = new SolidBrush(BarColor)) g.FillPath(b2, path2);
                }
            }
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            if (radius <= 0) { path.AddRectangle(r); return path; }
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class SystemInfoPanel : UserControl
    {
        FlowLayoutPanel _flow;
        Label _lblHead;
        Button _btnRefresh, _btnCopy;
        List<Tuple<string, string>> _overview = new List<Tuple<string, string>>();
        string _cpuName = "", _gpuName = "", _osName = "";
        int _cores, _logical;
        bool _loading;
        System.Windows.Forms.Timer _timer;
        List<Tuple<string, UsageBar, Label>> _diskRows = new List<Tuple<string, UsageBar, Label>>();
        UsageBar _barCpu, _barMem, _barGpu;
        Label _lblCpuText, _lblMemText, _lblGpuUse, _lblGpuText, _lblNetName, _lblNetRate;

        public SystemInfoPanel()
        {
            BuildUi();
            _timer = new System.Windows.Forms.Timer { Interval = 1000 };
            _timer.Tick += delegate { UpdateLive(); };
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 6, 8, 2) };
            _lblHead = new Label { Dock = DockStyle.Fill, Text = "系统信息", Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            _btnRefresh = new Button { Dock = DockStyle.Right, Width = 70, Text = "刷新", Height = 26 };
            _btnCopy = new Button { Dock = DockStyle.Right, Width = 84, Text = "复制摘要", Height = 26 };
            top.Controls.Add(_lblHead);
            top.Controls.Add(_btnRefresh);
            top.Controls.Add(_btnCopy);

            _flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 4, 8, 8) };

            Controls.Add(_flow);
            Controls.Add(top);

            _btnRefresh.Click += delegate { Refresh(); };
            _btnCopy.Click += delegate { Shell.CopyText(GetSummaryText()); _lblHead.Text = "系统信息（摘要已复制）"; };
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            _flow.BackColor = Theme.P.Window;
            foreach (Control c in _flow.Controls) StyleCard(c);
        }

        void StyleCard(Control card)
        {
            card.BackColor = Theme.P.Surface;
            foreach (Control c in card.Controls)
            {
                var lbl = c as Label;
                if (lbl != null) lbl.ForeColor = lbl.Font.Bold ? Theme.P.Text : Theme.P.Text;
                if (c.HasChildren) StyleCard(c);
            }
        }

        Panel CreateCard(string title, int height)
        {
            var card = new Panel
            {
                Width = Math.Max(300, _flow.ClientSize.Width - 26),
                Height = height,
                Margin = new Padding(0, 0, 0, 8),
                BackColor = Theme.P.Surface,
                Padding = new Padding(14, 10, 14, 8)
            };
            var lbl = new Label { Text = title, Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text };
            card.Controls.Add(lbl);
            _flow.Controls.Add(card);
            return card;
        }

        Label AddRow(Control parent, string key, string value, ref int y)
        {
            var k = new Label { Text = key, Left = 0, Top = y, Width = 104, Height = 22, ForeColor = Theme.P.SubtleText };
            var v = new Label { Text = value, Left = 108, Top = y, Width = Math.Max(100, parent.Width - 124), Height = 22, AutoEllipsis = true, ForeColor = Theme.P.Text, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            parent.Controls.Add(k);
            parent.Controls.Add(v);
            y += 24;
            return v;
        }

        public new void Refresh()
        {
            if (_loading) return;
            _loading = true;
            _lblHead.Text = "系统信息 · 正在读取...";
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                var overview = new List<Tuple<string, string>>();
                string cpu = "", gpu = "", os = "";
                int cores = 0, logical = 0;
                try
                {
                    overview.Add(Tuple.Create("计算机名", Environment.MachineName));
                    overview.Add(Tuple.Create("当前用户", Environment.UserName + (IsAdmin() ? "（管理员）" : "")));
                    overview.Add(Tuple.Create("系统类型", Environment.Is64BitOperatingSystem ? "64 位 Windows" : "32 位 Windows"));

                    using (var searcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, InstallDate, LastBootUpTime, TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            os = Convert.ToString(mo["Caption"]);
                            string ver = Convert.ToString(mo["Version"]);
                            string build = Convert.ToString(mo["BuildNumber"]);
                            overview.Add(Tuple.Create("操作系统", os.Trim()));
                            overview.Add(Tuple.Create("版本 / 内部版本", ver + "  (Build " + build + ")"));
                            try
                            {
                                DateTime boot = ManagementDateTimeConverter.ToDateTime(Convert.ToString(mo["LastBootUpTime"]));
                                overview.Add(Tuple.Create("启动时间", boot.ToString("yyyy-MM-dd HH:mm:ss")));
                                overview.Add(Tuple.Create("已运行", Fmt.Span((long)(DateTime.Now - boot).TotalSeconds)));
                            }
                            catch { }
                            break;
                        }
                    }
                    using (var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            cpu = Convert.ToString(mo["Name"]).Trim();
                            cores = Convert.ToInt32(mo["NumberOfCores"] ?? 0);
                            logical = Convert.ToInt32(mo["NumberOfLogicalProcessors"] ?? 0);
                            overview.Add(Tuple.Create("处理器", cpu));
                            overview.Add(Tuple.Create("核心 / 线程", cores + " 核 " + logical + " 线程  ·  " + Convert.ToInt32(mo["MaxClockSpeed"] ?? 0) + " MHz"));
                            break;
                        }
                    }
                    using (var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            overview.Add(Tuple.Create("制造商 / 型号", Convert.ToString(mo["Manufacturer"]).Trim() + "  " + Convert.ToString(mo["Model"]).Trim()));
                            break;
                        }
                    }
                    using (var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
                    {
                        int i = 0;
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            string name = Convert.ToString(mo["Name"]).Trim();
                            gpu += (i > 0 ? " / " : "") + name;
                            i++;
                        }
                    }
                    overview.Add(Tuple.Create("运行时", ".NET Framework " + Environment.Version));
                    overview.Add(Tuple.Create("进程数量", Process.GetProcesses().Length + " 个"));
                    overview.Add(Tuple.Create("屏幕分辨率", Screen.PrimaryScreen.Bounds.Width + " × " + Screen.PrimaryScreen.Bounds.Height));
                    overview.Add(Tuple.Create("系统目录", Environment.SystemDirectory));
                }
                catch (Exception ex) { Log.Warn("读取系统信息失败: " + ex.Message); }

                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _overview = overview;
                        _cpuName = cpu;
                        _gpuName = gpu;
                        _osName = os;
                        _cores = cores;
                        _logical = logical;
                        BuildCards();
                        UpdateLive();
                        _lblHead.Text = "系统信息";
                        _loading = false;
                    }));
                }
                catch { _loading = false; }
            });
        }

        static bool IsAdmin()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        void BuildCards()
        {
            _flow.SuspendLayout();
            _diskRows.Clear();
            foreach (Control c in _flow.Controls) c.Dispose();
            _flow.Controls.Clear();

            int width = Math.Max(320, _flow.ClientSize.Width - 26);
            GpuInfo.Init();

            var overview = new Panel { Width = width, Height = 34 + _overview.Count * 24, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
            overview.Controls.Add(new Label { Text = "系统概览", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
            int y = 30;
            foreach (var row in _overview) AddRow(overview, row.Item1, row.Item2, ref y);
            _flow.Controls.Add(overview);

            var cpuCard = new Panel { Width = width, Height = 96, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
            cpuCard.Controls.Add(new Label { Text = "处理器", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
            var cpuName = new Label { Text = _cpuName, Left = 0, Top = 30, Width = width - 30, Height = 22, AutoEllipsis = true, ForeColor = Theme.P.Text };
            _barCpu = new UsageBar { Left = 0, Top = 56, Width = width - 30, Height = 8 };
            _lblCpuText = new Label { Left = 0, Top = 66, Width = width - 30, Height = 20, ForeColor = Theme.P.SubtleText };
            cpuCard.Controls.Add(cpuName);
            cpuCard.Controls.Add(_barCpu);
            cpuCard.Controls.Add(_lblCpuText);
            _flow.Controls.Add(cpuCard);

            var memCard = new Panel { Width = width, Height = 96, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
            memCard.Controls.Add(new Label { Text = "内存", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
            _barMem = new UsageBar { Left = 0, Top = 56, Width = width - 30, Height = 8 };
            _lblMemText = new Label { Left = 0, Top = 66, Width = width - 30, Height = 20, ForeColor = Theme.P.SubtleText };
            memCard.Controls.Add(_barMem);
            memCard.Controls.Add(_lblMemText);
            _flow.Controls.Add(memCard);

            var diskCard = new Panel { Width = width, Height = 60, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
            diskCard.Controls.Add(new Label { Text = "磁盘", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
            int dy = 30;
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    bool ready = d.IsReady;
                    string text = d.Name.TrimEnd('\\') + "  " + (ready ? Fmt.Size(d.TotalSize - d.TotalFreeSpace) + " / " + Fmt.Size(d.TotalSize) : "未就绪");
                    var lbl = new Label { Text = text, Left = 0, Top = dy, Width = width - 30, Height = 20, ForeColor = Theme.P.Text, AutoEllipsis = true };
                    var bar = new UsageBar { Left = 0, Top = dy + 22, Width = width - 30, Height = 8 };
                    bar.BarColor = ready && (d.TotalSize - d.TotalFreeSpace) * 100.0 / Math.Max(1, d.TotalSize) > 90 ? Color.FromArgb(220, 80, 80) : Color.FromArgb(0, 120, 212);
                    if (ready) bar.Value = (d.TotalSize - d.TotalFreeSpace) * 100.0 / Math.Max(1, d.TotalSize);
                    diskCard.Controls.Add(lbl);
                    diskCard.Controls.Add(bar);
                    _diskRows.Add(Tuple.Create(d.Name, bar, lbl));
                    dy += 34;
                }
            }
            catch (Exception ex) { Log.Warn("读取磁盘失败: " + ex.Message); }
            diskCard.Height = dy + 10;
            _flow.Controls.Add(diskCard);

            Panel gpuCard = null;
            if (!string.IsNullOrEmpty(_gpuName))
            {
                gpuCard = new Panel { Width = width, Height = 118, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
                gpuCard.Controls.Add(new Label { Text = "显卡 / GPU", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
                var gpuName = new Label { Text = string.IsNullOrEmpty(GpuInfo.PrimaryName) ? _gpuName : GpuInfo.PrimaryName, Left = 0, Top = 30, Width = width - 30, Height = 22, AutoEllipsis = true, ForeColor = Theme.P.Text };
                var lblUse = new Label { Left = 0, Top = 52, Width = width - 30, Height = 20, ForeColor = Theme.P.SubtleText };
                _barGpu = new UsageBar { Left = 0, Top = 74, Width = width - 30, Height = 8 };
                _lblGpuText = new Label { Left = 0, Top = 86, Width = width - 30, Height = 20, ForeColor = Theme.P.SubtleText, AutoEllipsis = true };
                _lblGpuUse = lblUse;
                gpuCard.Controls.Add(gpuName);
                gpuCard.Controls.Add(lblUse);
                gpuCard.Controls.Add(_barGpu);
                gpuCard.Controls.Add(_lblGpuText);
                _flow.Controls.Add(gpuCard);
            }

            var netCard = new Panel { Width = width, Height = 84, Margin = new Padding(0, 0, 0, 8), BackColor = Theme.P.Surface, Padding = new Padding(14, 10, 14, 8) };
            netCard.Controls.Add(new Label { Text = "网络", Dock = DockStyle.Top, Height = 24, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Theme.P.Text });
            var netName = new Label { Left = 0, Top = 30, Width = width - 30, Height = 20, ForeColor = Theme.P.Text, AutoEllipsis = true };
            _lblNetRate = new Label { Left = 0, Top = 52, Width = width - 30, Height = 22, ForeColor = Theme.P.SubtleText };
            _lblNetName = netName;
            netCard.Controls.Add(netName);
            netCard.Controls.Add(_lblNetRate);
            _flow.Controls.Add(netCard);

            UpdateNetName();

            // 常用指标优先：CPU / 内存 / GPU / 网络 置顶，磁盘与系统概览后置
            var order = new List<Control>();
            order.Add(cpuCard);
            order.Add(memCard);
            if (gpuCard != null) order.Add(gpuCard);
            order.Add(netCard);
            order.Add(diskCard);
            order.Add(overview);
            for (int i = 0; i < order.Count; i++) _flow.Controls.SetChildIndex(order[i], i);

            _flow.ResumeLayout();
            _timer.Start();
        }

        void UpdateNetName()
        {
            if (_lblNetName == null) return;
            NetSpeed.Sample();
            _lblNetName.Text = string.IsNullOrEmpty(NetSpeed.ActiveSummary) ? "未检测到活动网络" : NetSpeed.ActiveSummary;
        }

        void UpdateLive()
        {
            Performance.Sample();
            GpuInfo.Sample();
            NetSpeed.Sample();
            if (_barCpu != null)
            {
                _barCpu.Value = Performance.CpuPercent;
                _barCpu.BarColor = Performance.CpuPercent > 85 ? Color.FromArgb(220, 80, 80) : Color.FromArgb(0, 120, 212);
                _lblCpuText.Text = _cores + " 核 " + _logical + " 线程  ·  当前占用 " + Performance.CpuPercent.ToString("0.0") + "%";
            }
            if (_barMem != null)
            {
                _barMem.Value = Performance.MemoryPercent;
                _barMem.BarColor = Performance.MemoryPercent > 88 ? Color.FromArgb(220, 80, 80) : Color.FromArgb(16, 137, 62);
                _lblMemText.Text = "已用 " + Fmt.Size(Performance.MemoryUsed) + " / " + Fmt.Size(Performance.MemoryTotal) + "  ·  占用 " + Performance.MemoryPercent.ToString("0.0") + "%";
            }
            if (_barGpu != null)
            {
                _barGpu.Value = GpuInfo.UsagePercent;
                _barGpu.BarColor = GpuInfo.UsagePercent > 85 ? Color.FromArgb(220, 80, 80) : Color.FromArgb(136, 96, 208);
                if (_lblGpuUse != null) _lblGpuUse.Text = "GPU 占用 " + GpuInfo.UsagePercent.ToString("0.0") + "%";
                if (_lblGpuText != null)
                {
                    if (GpuInfo.MemTotal > 0)
                        _lblGpuText.Text = "显存 " + Fmt.Size(GpuInfo.MemUsed) + " / " + Fmt.Size(GpuInfo.MemTotal) + "  (" + GpuInfo.MemPercent.ToString("0.0") + "%)";
                    else
                        _lblGpuText.Text = "显存占用 " + Fmt.Size(GpuInfo.MemUsed);
                }
            }
            if (_lblNetRate != null)
            {
                if (_lblNetName != null)
                    _lblNetName.Text = string.IsNullOrEmpty(NetSpeed.ActiveSummary) ? "未检测到活动网络" : NetSpeed.ActiveSummary;
                _lblNetRate.Text = "↓ " + NetSpeed.Rate(NetSpeed.DownBytesPerSec) + "    ↑ " + NetSpeed.Rate(NetSpeed.UpBytesPerSec);
            }
            foreach (var row in _diskRows)
            {
                try
                {
                    var d = new DriveInfo(row.Item1);
                    if (!d.IsReady) continue;
                    double pct = (d.TotalSize - d.TotalFreeSpace) * 100.0 / Math.Max(1, d.TotalSize);
                    row.Item2.Value = pct;
                    row.Item3.Text = d.Name.TrimEnd('\\') + "  " + Fmt.Size(d.TotalSize - d.TotalFreeSpace) + " / " + Fmt.Size(d.TotalSize) + "  可用 " + Fmt.Size(d.TotalFreeSpace) + "  (" + pct.ToString("0") + "% 已用)";
                }
                catch { }
            }
        }

        public string GetSummaryText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("AFM-EST 系统摘要  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (var row in _overview) sb.AppendLine(row.Item1 + "：" + row.Item2);
            sb.AppendLine("CPU 占用：" + Performance.CpuPercent.ToString("0.0") + "%");
            sb.AppendLine("内存占用：" + Performance.MemoryPercent.ToString("0.0") + "%  (" + Fmt.Size(Performance.MemoryUsed) + " / " + Fmt.Size(Performance.MemoryTotal) + ")");
            sb.AppendLine("GPU 占用：" + GpuInfo.UsagePercent.ToString("0.0") + "%  ·  显存 " + Fmt.Size(GpuInfo.MemUsed) + " / " + Fmt.Size(GpuInfo.MemTotal));
            sb.AppendLine("网络速率：下载 " + NetSpeed.Rate(NetSpeed.DownBytesPerSec) + "，上传 " + NetSpeed.Rate(NetSpeed.UpBytesPerSec));
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed) continue;
                    sb.AppendLine("磁盘 " + d.Name.TrimEnd('\\') + "：" + Fmt.Size(d.TotalSize - d.TotalFreeSpace) + " / " + Fmt.Size(d.TotalSize) + "，可用 " + Fmt.Size(d.TotalFreeSpace));
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(_gpuName)) sb.AppendLine("显卡：" + _gpuName);
            return sb.ToString();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _flow.Resize += delegate
            {
                foreach (Control c in _flow.Controls)
                {
                    c.Width = Math.Max(300, _flow.ClientSize.Width - 26);
                    foreach (Control child in c.Controls)
                    {
                        if (child is Label && child.Left > 0 && child.Width > 60) child.Width = Math.Max(80, c.Width - 140);
                    }
                }
            };
        }
    }
}



