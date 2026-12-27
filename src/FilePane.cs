using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class FileItem
    {
        public string Name;
        public string FullPath;
        public string TypeName;
        public bool IsDir;
        public long Size;
        public DateTime Modified;
        public FileAttributes Attributes;
        // 选中文件夹时异步算出的“下辖合计大小”，仅用于显示，不参与排序
        public bool HasComputedSize;
        public long ComputedSize;

        public bool IsHidden
        {
            get { return (Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0; }
        }
    }

    public static class ClipboardFiles
    {
        public static List<string> Paths = new List<string>();
        public static bool Cut;
        public static bool HasFiles { get { return Paths.Count > 0; } }
    }

    // 键盘呼出右键菜单（Shift+F10 / Apps 键）时 Windows 给的是 WM_CONTEXTMENU(lParam=-1)，
    // ListView 不把它转成 KeyDown，所以要在 WndProc 里接住，才能让菜单出现在选中项旁边。
    public class FileListView : ListView
    {
        const int WM_CONTEXTMENU = 0x007B;
        public event Action KeyboardContextMenu;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CONTEXTMENU && m.LParam.ToInt64() == -1)
            {
                if (KeyboardContextMenu != null) KeyboardContextMenu();
                return;
            }
            base.WndProc(ref m);
        }
    }

    public class FilePane : UserControl
    {
        public const string ComputerPath = "::computer";

        public FileListView List;
        Panel _header;
        ToolStripLabel _activeBadge;
        Panel _addrPanel;
        ComboBox _cbDrive;
        ComboBox _cbPath;
        BreadCrumb _crumb;
        Button _btnEditPath;
        ToolStrip _nav;
        ToolStripButton _btnBack, _btnForward, _btnUp;
        ToolStripDropDownButton _btnView, _btnGroup;

        string _path = "";
        List<FileItem> _items = new List<FileItem>();
        readonly List<string> _history = new List<string>();
        int _histIndex = -1;
        int _loadVersion;
        int _sortColumn = 0;
        int _sortDir;            // 0 = 原序（不排序），1 = 正序，2 = 倒序
        string _colVisible = "111";   // 本窗格的列显隐：修改日期 / 类型 / 大小
        bool _active;
        bool _suppressNavigate;
        readonly bool _isLeft;

        public event Action<FilePane> PaneActivated;
        public event Action<FilePane> SelectionInfoChanged;
        public event Action<FilePane> PathChanged;
        public event Action<FilePane> ColumnVisibilityChanged;
        public event Action<string> PreviewRequested;
        public event Action<List<string>> CompareRequested;
        public event Action<List<string>> AiRequested;
        public event Action<string> StatusMessage;
        // 当前目录有增删改（含外部程序如资源管理器造成的变化）时通知外面（主窗体用它刷新导航树）
        public event Action<FilePane> DirectoryChanged;

        FileSystemWatcher _watcher;
        bool _renaming;                  // 是否正在就地重命名（此时不自动刷新）
        System.Windows.Forms.Timer _watchTimer;

        public string CurrentPath { get { return _path; } }
        public bool IsLeft { get { return _isLeft; } }

        public FilePane(bool isLeft)
        {
            _isLeft = isLeft;
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;
            Padding = new Padding(0);

            _header = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = Theme.P.Border };
            if (_isLeft) _header.Padding = new Padding(0);

            _nav = new ToolStrip();
            _nav.Dock = DockStyle.Top;
            _nav.GripStyle = ToolStripGripStyle.Hidden;
            _nav.RenderMode = ToolStripRenderMode.Professional;
            _nav.Padding = new Padding(4, 2, 4, 2);
            _nav.AutoSize = false;
            _nav.Height = 32;

            _btnBack = NavButton("\uE72B", "后退 (Alt+←)", delegate { GoBack(); });
            _btnForward = NavButton("\uE72A", "前进 (Alt+→)", delegate { GoForward(); });
            _btnUp = NavButton("\uE74A", "向上 (Backspace)", delegate { GoUp(); });
            var btnRefresh = NavButton("\uE72C", "刷新 (F5)", delegate { Refresh2(); });
            var btnHome = NavButton("\uE80F", "打开用户主目录", delegate { Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); });
            var btnComputer = NavButton("\uE977", "此电脑", delegate { Navigate(ComputerPath); });

            _btnView = new ToolStripDropDownButton();
            _btnView.Text = "视图";
            _btnView.ToolTipText = "视图模式";
            _btnView.ShowDropDownArrow = true;
            AddViewItems();

            _btnGroup = new ToolStripDropDownButton();
            _btnGroup.Text = "分组";
            _btnGroup.ToolTipText = "分组方式";
            AddGroupItems();

            _nav.Items.AddRange(new ToolStripItem[] { _btnBack, _btnForward, _btnUp, btnRefresh, new ToolStripSeparator(), btnHome, btnComputer, new ToolStripSeparator(), _btnView, _btnGroup });

            // 明确标出“这个窗格现在就是工具栏/菜单操作的目标”，免得看错窗格操作错文件
            _activeBadge = new ToolStripLabel("◀ 当前（左）");
            _activeBadge.Alignment = ToolStripItemAlignment.Right;
            _activeBadge.ForeColor = Theme.P.Accent;
            _activeBadge.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            _activeBadge.Visible = false;
            _activeBadge.ToolTipText = "工具栏操作作用于该窗格";
            _nav.Items.Add(_activeBadge);
            _nav.Enter += delegate { Activate(); };

            _addrPanel = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(6, 3, 6, 3) };

            _cbDrive = new ComboBox();
            _cbDrive.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbDrive.Width = 100;
            _cbDrive.Dock = DockStyle.Left;
            _cbDrive.Visible = false;      // 盘符已并入面包屑根段（点 D: ▾ 就是全部盘符），这里不再占地方
            _cbDrive.DropDown += delegate { FillDrives(); };
            _cbDrive.Enter += delegate { Activate(); };
            _cbDrive.SelectedIndexChanged += OnDriveSelected;
            _cbDrive.Font = new Font("Microsoft YaHei UI", 9f);

            _cbPath = new ComboBox();
            _cbPath.Dock = DockStyle.Fill;
            _cbPath.FlatStyle = FlatStyle.Flat;
            _cbPath.Font = new Font("Microsoft YaHei UI", 9f);
            _cbPath.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            _cbPath.AutoCompleteSource = AutoCompleteSource.FileSystem;
            _cbPath.KeyDown += OnPathKeyDown;
            _cbPath.Enter += delegate { Activate(); };
            _cbPath.DropDown += delegate { FillPathHistory(); };
            _cbPath.Click += delegate
            {
                if (_cbPath.SelectionLength == 0) _cbPath.SelectAll();
            };
            // 点到别处（或按 Tab 走开）就退回面包屑，除非下拉列表正开着
            _cbPath.Leave += delegate
            {
                if (!IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (_cbPath.Visible && !_cbPath.Focused && !_cbPath.DroppedDown) ShowPathEditor(false);
                    }));
                }
                catch { }
            };

            _addrPanel.Controls.Add(_cbPath);

            // 面包屑：点段名直接跳过去，点段名右边的小箭头列出该段的子文件夹
            _crumb = new BreadCrumb { Dock = DockStyle.Fill };
            _crumb.NavigateRequested += delegate (string p)
            {
                try { Navigate(p); } catch (Exception ex) { Log.Warn("面包屑跳转失败: " + ex.Message); }
                if (List != null) List.Focus();
            };

            _btnEditPath = new Button
            {
                Text = "编辑",
                Dock = DockStyle.Right,
                Width = 40,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9f),
                TabStop = false
            };
            _btnEditPath.FlatAppearance.BorderSize = 0;
            _btnEditPath.Click += delegate { ShowPathEditor(true); };
            var editTip = new ToolTip();
            editTip.SetToolTip(_btnEditPath, "直接输入路径（Ctrl+L）");

            _cbPath.Visible = false;
            _addrPanel.Controls.Add(_crumb);
            _addrPanel.Controls.Add(_btnEditPath);
            _addrPanel.Controls.Add(_cbDrive);

            List = new FileListView();
            List.Dock = DockStyle.Fill;
            List.View = View.Details;
            List.FullRowSelect = true;
            List.HideSelection = false;
            List.MultiSelect = true;
            List.LabelEdit = true;
            List.AllowColumnReorder = false;
            List.ShowItemToolTips = true;
            List.ShowGroups = false;
            List.BorderStyle = BorderStyle.None;
            List.Font = new Font("Microsoft YaHei UI", AppConfig.FontSize);
            List.SmallImageList = IconCache.Small;
            List.LargeImageList = IconCache.Large;
            List.Columns.Add("名称", 300, HorizontalAlignment.Left);
            List.Columns.Add("修改日期", 145, HorizontalAlignment.Left);
            List.Columns.Add("类型", 130, HorizontalAlignment.Left);
            List.Columns.Add("大小", 90, HorizontalAlignment.Right);
            List.AllowDrop = true;

            List.ItemActivate += delegate { OpenSelected(); };
            List.MouseWheel += OnListMouseWheel;
            List.MouseUp += OnListMouseUp;
            List.ItemSelectionChanged += delegate { RaiseSelection(); };
            List.ColumnClick += OnColumnClick;
            List.ColumnWidthChanged += OnColumnWidthChanged;
            List.AfterLabelEdit += OnAfterLabelEdit;
            List.KeyDown += OnListKeyDown;
            List.KeyboardContextMenu += ShowKeyboardContextMenu;
            List.ItemDrag += OnItemDrag;
            List.DragEnter += OnDragEnter;
            List.DragOver += OnDragEnter;
            List.DragDrop += OnDragDrop;
            List.Resize += delegate { AdjustColumns(); };
            List.MouseDown += delegate { Activate(); };

            Controls.Add(List);
            Controls.Add(_addrPanel);
            Controls.Add(_nav);
            Controls.Add(_header);

            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            UpdateViewChecks();
            FillDrives();
        }

        ToolStripButton NavButton(string glyph, string tip, EventHandler click)
        {
            var b = new ToolStripButton();
            b.Text = glyph;
            b.ToolTipText = tip;
            b.Font = new Font("Segoe MDL2 Assets", 11f);
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.AutoSize = false;
            b.Width = 30;
            b.Height = 26;
            b.Click += click;
            b.Margin = new Padding(0, 1, 1, 1);
            return b;
        }

        void AddViewItems()
        {
            AddViewItem("大图标", "large");
            AddViewItem("详细信息", "details");
            AddViewItem("列表", "list");
            AddViewItem("平铺", "tile");
            AddViewItem("缩略图", "thumb");
        }

        void AddViewItem(string text, string key)
        {
            var mi = new ToolStripMenuItem(text);
            mi.Tag = key;
            mi.Click += delegate { SetViewMode(key); };
            _btnView.DropDownItems.Add(mi);
        }

        void AddGroupItems()
        {
            AddGroupItem("无分组", "none");
            AddGroupItem("按类型", "type");
            AddGroupItem("按修改日期", "date");
            AddGroupItem("按大小", "size");
        }

        void AddGroupItem(string text, string key)
        {
            var mi = new ToolStripMenuItem(text);
            mi.Tag = key;
            mi.Click += delegate { SetGroupMode(key); };
            _btnGroup.DropDownItems.Add(mi);
        }

        void UpdateViewChecks()
        {
            foreach (ToolStripItem it in _btnView.DropDownItems)
            {
                var mi = it as ToolStripMenuItem;
                if (mi != null) mi.Checked = string.Equals(Convert.ToString(mi.Tag), AppConfig.ViewMode, StringComparison.OrdinalIgnoreCase);
            }
            foreach (ToolStripItem it in _btnGroup.DropDownItems)
            {
                var mi = it as ToolStripMenuItem;
                if (mi != null) mi.Checked = string.Equals(Convert.ToString(mi.Tag), AppConfig.GroupMode, StringComparison.OrdinalIgnoreCase);
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            if (_activeBadge != null) _activeBadge.ForeColor = Theme.P.Accent;
            _nav.BackColor = Theme.P.Toolbar;
            _nav.ForeColor = Theme.P.Text;
            _nav.Renderer = new FlatToolStripRenderer();
            _addrPanel.BackColor = Theme.P.Toolbar;
            _cbDrive.BackColor = Theme.P.Surface;
            _cbDrive.ForeColor = Theme.P.Text;
            _cbPath.BackColor = Theme.P.Surface;
            _cbPath.ForeColor = Theme.P.Text;
            if (_crumb != null) _crumb.RefreshTheme();
            if (_btnEditPath != null)
            {
                _btnEditPath.BackColor = Theme.P.SurfaceAlt;
                _btnEditPath.ForeColor = Theme.P.Text;
                _btnEditPath.FlatAppearance.MouseOverBackColor = Theme.P.Surface;
            }
            List.BackColor = Theme.P.Surface;
            List.ForeColor = Theme.P.Text;
            SetActive(_active);      // 放在最后：激活色/底色不能被主题默认值盖掉
        }

        public void SetActive(bool active)
        {
            _active = active;
            _header.BackColor = active ? Theme.P.Accent : Theme.P.Border;
            _header.Height = active ? 4 : 1;
            if (_activeBadge != null)
            {
                _activeBadge.Visible = active;
                _activeBadge.Text = _isLeft ? "◀ 当前（左）" : "◀ 当前（右）";
            }
            if (_addrPanel != null) _addrPanel.BackColor = active ? Theme.P.Toolbar : Theme.P.Window;
            if (List != null) List.BackColor = active ? Theme.P.Surface : Theme.P.SurfaceAlt;
        }

        public void Activate()
        {
            if (_active) return;
            if (PaneActivated != null) PaneActivated(this);
        }

        // ------------------------------------------------------------ navigation
        public void Navigate(string path, bool addHistory = true)
        {
            path = NormalizePath(path);
            if (path == null) return;
            if (path != ComputerPath && !ShellNamespace.IsShellPath(path))
            {
                if (File.Exists(path))
                {
                    string parent = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Navigate(parent, addHistory);
                        SelectPath(path);
                        return;
                    }
                }
                if (!Directory.Exists(path))
                {
                    if (StatusMessage != null) StatusMessage("路径不存在：" + path);
                    return;
                }
            }
            if (addHistory)
            {
                if (_histIndex < _history.Count - 1)
                    _history.RemoveRange(_histIndex + 1, _history.Count - _histIndex - 1);
                if (_history.Count == 0 || !string.Equals(_history[_history.Count - 1], path, StringComparison.OrdinalIgnoreCase))
                    _history.Add(path);
                _histIndex = _history.Count - 1;
            }
            _path = path;
            LoadItems();
            UpdateNavButtons();
            WatchDirectory();
            if (PathChanged != null) PathChanged(this);
        }

        // 监视当前目录（只一层）：资源管理器或别处改了东西，窗格立刻反映，不必手动刷新
        void WatchDirectory()
        {
            if (_watcher != null)
            {
                try { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); } catch { }
                _watcher = null;
            }
            if (string.IsNullOrEmpty(_path) || _path == ComputerPath || ShellNamespace.IsShellPath(_path)) return;
            if (!Directory.Exists(_path)) return;
            try
            {
                var w = new FileSystemWatcher(_path);
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                                 | NotifyFilters.Size | NotifyFilters.Attributes;
                w.IncludeSubdirectories = false;
                FileSystemEventHandler h = delegate { OnFsChanged(); };
                RenamedEventHandler r = delegate { OnFsChanged(); };
                w.Created += h;
                w.Deleted += h;
                w.Changed += h;
                w.Renamed += r;
                w.Error += delegate { OnFsChanged(); };
                w.EnableRaisingEvents = true;
                _watcher = w;

            }
            catch (Exception ex) { Log.Warn("监视目录失败（该位置仍可手动刷新）: " + ex.Message); }
        }

        void OnFsChanged()
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (IsDisposed) return;
                    if (_watchTimer == null)
                    {
                        _watchTimer = new System.Windows.Forms.Timer { Interval = 350 };
                        _watchTimer.Tick += delegate
                        {
                            _watchTimer.Stop();
                            RefreshKeepView();
                            if (DirectoryChanged != null) DirectoryChanged(this);
                        };
                    }
                    _watchTimer.Stop();
                    _watchTimer.Start();
                }));
            }
            catch { }
        }

        // 保留选中项、焦点和纵向滚动位置刷新（外部改动/窗口重新激活时用，比 Refresh2 温和）
        public void RefreshKeepView()
        {
            if (IsDisposed) return;
            if (_renaming) return;   // 正在就地重命名时不刷新，避免打断编辑
            if (_path == ComputerPath || ShellNamespace.IsShellPath(_path)) { Refresh2(); return; }
            if (!Directory.Exists(_path))
            {
                string up = FsUtil.Parent(_path);
                Navigate(string.IsNullOrEmpty(up) ? ComputerPath : up);
                return;
            }
            // 记“顶行”的路径而不是行号：重排/过滤后行号会变，路径不会变
            _pendingTopPath = TopPath();
            if (string.IsNullOrEmpty(_pendingTopPath)) _pendingTopPath = FocusedPath();
            Refresh2();
            TryRestoreTop();
        }

        // 当前视口最上面那一行的路径（增量填充/分组视图下也可靠）
        string TopPath()
        {
            try
            {
                if (List.Items.Count == 0) return null;
                var top = List.TopItem;
                if (top != null)
                {
                    var f = top.Tag as FileItem;
                    if (f != null) return f.FullPath;
                }
            }
            catch { }
            return null;
        }

        ListViewItem FindListItem(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return null;
            try
            {
                foreach (ListViewItem it in List.Items)
                {
                    var f = it.Tag as FileItem;
                    if (f != null && string.Equals(f.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) return it;
                }
            }
            catch { }
            return null;
        }

        // 把视口恢复成“刷新前那一行仍在最上面”。用 TopItem 直接定位，
        // 而不是 EnsureVisible（后者只保证“可见”，会把选中项挤到可视区最后一行）
        bool TryRestoreTop()
        {
            if (string.IsNullOrEmpty(_pendingTopPath)) return false;
            var it = FindListItem(_pendingTopPath);
            if (it == null) return false;
            try { List.TopItem = it; } catch { try { it.EnsureVisible(); } catch { } }
            _pendingTopPath = null;
            return true;
        }

        // 目录内容是否真的变了（供窗口重新激活时做轻量校验，避免每次切回窗口都重建列表）
        public bool ContentChanged()
        {
            if (IsDisposed) return false;
            if (_path == ComputerPath || ShellNamespace.IsShellPath(_path)) return false;
            if (!Directory.Exists(_path)) return true;
            try
            {
                var di = new DirectoryInfo(_path);
                DateTime stamp = di.LastWriteTimeUtc;
                int n = 0;
                foreach (var dummy in di.EnumerateFileSystemInfos()) n++;
                return n != _dirEntryCount || stamp != _dirStamp;
            }
            catch { return false; }
        }

        // 自检（--scrollkeep）：把列表滚到中段、选中中间某行，再刷新，看视口和选中项是否还在原处
        string _slogFile;
        void Slog(string s)
        {
            try { File.AppendAllText(_slogFile, s + "\r\n", System.Text.Encoding.UTF8); } catch { }
        }

        public string RunScrollKeepTest(string dir)
        {
            var sb = new System.Text.StringBuilder();
            _slogFile = Path.Combine(AppPaths.DataDir, "scrollkeep.txt");
            void Add(string s) { sb.AppendLine(s); Slog(s); }
            Add("窗格视口保持自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                Add("步骤1 打开目录…");
                Navigate(dir);
                WaitFill();
                Add("步骤2 行数 " + List.Items.Count + "（扫描到 " + _dirEntryCount + " 项）");
                if (List.Items.Count < 1800) { Add("行数不足 1800，无法测中段，跳过"); return sb.ToString(); }

                Add("步骤3 滚到中段…");
                try { List.TopItem = List.Items[1500]; } catch (Exception ex) { Add("设置 TopItem 失败: " + ex.Message); }
                var target = List.Items[1505];
                target.Selected = true;
                target.Focused = true;
                string topBefore = TopPath();
                int topBeforeIdx = TopIndex();
                int selBeforeIdx = target.Index;
                Add("刷新前：顶行 index=" + topBeforeIdx + "（" + topBefore + "），选中 index=" + selBeforeIdx + "（" + ((FileItem)target.Tag).Name + "）");

                Add("步骤4 刷新（保视口）…");
                RefreshKeepView();
                WaitFill();

                string topAfter = TopPath();
                int topAfterIdx = TopIndex();
                var selNow = List.FocusedItem;
                int selAfterIdx = selNow == null ? -1 : selNow.Index;
                Add("刷新后：顶行 index=" + topAfterIdx + "（" + topAfter + "），选中 index=" + selAfterIdx + "（" + (selNow == null ? "空" : ((FileItem)selNow.Tag).Name) + "）");

                bool ok1 = string.Equals(topBefore, topAfter, StringComparison.OrdinalIgnoreCase);
                bool ok2 = topBeforeIdx == topAfterIdx;
                bool ok3 = selNow != null && selAfterIdx == selBeforeIdx && selNow.Selected;
                bool ok4 = selNow != null && RowVisible(selNow);
                Add("");
                Add((ok1 ? "[通过] " : "[失败] ") + "顶行路径保持不变");
                Add((ok2 ? "[通过] " : "[失败] ") + "顶行行号不变（视口没有被拉回顶部）");
                Add((ok3 ? "[通过] " : "[失败] ") + "选中项仍是同一行且仍选中");
                Add((ok4 ? "[通过] " : "[失败] ") + "选中项仍在可视区内（没被挤到末行或跑出屏幕）");

                Add("步骤5 轻量校验…");
                bool changed = ContentChanged();
                int topBefore2 = TopIndex();
                if (changed) RefreshKeepView();
                Add("");
                Add("轻量校验 ContentChanged()=" + changed + "（内容没变时应为 False）");
                Add((!changed && TopIndex() == topBefore2 ? "[通过] " : "[失败] ") + "内容未变时不刷新，顶行 index 仍为 " + topBefore2 + " → " + TopIndex());
            }
            catch (Exception ex) { Add("自检异常：" + ex); }
            return sb.ToString();
        }

        void WaitFill()
        {            long deadline = Environment.TickCount + 120000;
            while (FillPending && Environment.TickCount < deadline)
            {
                System.Windows.Forms.Application.DoEvents();
                System.Threading.Thread.Sleep(20);
            }
        }

        // 截图用：把列表停在中段并选中其中一行（证明视口没被拉回顶部）
        public void ShowMidViewport(string dir)
        {
            Navigate(dir);
            WaitFill();
            try
            {
                if (List.Items.Count > 1600)
                {
                    List.TopItem = List.Items[1500];
                    var it = List.Items[1505];
                    it.Selected = true;
                    it.Focused = true;
                }
            }
            catch { }
            try { List.Focus(); } catch { }
            System.Windows.Forms.Application.DoEvents();
        }

        int TopIndex()
        {
            try { return List.TopItem == null ? -1 : List.TopItem.Index; } catch { return -1; }
        }

        bool RowVisible(ListViewItem it)
        {
            try
            {
                Rectangle r = it.Bounds;
                if (r.Height <= 0) return false;
                Rectangle c = List.ClientRectangle;
                return r.Bottom > c.Top && r.Top < c.Bottom;
            }
            catch { return false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_watchTimer != null) { try { _watchTimer.Stop(); _watchTimer.Dispose(); } catch { } _watchTimer = null; }
                if (_watcher != null) { try { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); } catch { } _watcher = null; }
            }
            base.Dispose(disposing);
        }

        string NormalizePath(string path)
        {
            if (path == null) return null;
            path = path.Trim().Trim('"');
            if (path.Length == 0) return null;
            if (path == ComputerPath || path == "此电脑" || path == "计算机") return ComputerPath;
            if (path == "回收站") return ShellNamespace.Recycle;
            if (path == "网络") return ShellNamespace.Network;
            if (path == "控制面板") return ShellNamespace.ControlPanel;
            if (ShellNamespace.IsShellPath(path)) return path.Length > 3 && path.EndsWith("\\") ? path.TrimEnd('\\') : path;
            path = Environment.ExpandEnvironmentVariables(path);
            if (path.StartsWith("~")) path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.Substring(1);
            try
            {
                if (!Path.IsPathRooted(path) && _path != ComputerPath && Directory.Exists(_path))
                    path = Path.GetFullPath(Path.Combine(_path, path));
                else
                    path = Path.GetFullPath(path);
            }
            catch { }
            if (path.Length > 3) path = path.TrimEnd('\\');
            return path;
        }

        public void GoBack()
        {
            if (_histIndex <= 0) return;
            _histIndex--;
            Navigate(_history[_histIndex], false);
            UpdateNavButtons();
        }

        public void GoForward()
        {
            if (_histIndex >= _history.Count - 1) return;
            _histIndex++;
            Navigate(_history[_histIndex], false);
            UpdateNavButtons();
        }

        public void GoUp()
        {
            if (_path == ComputerPath) return;
            if (ShellNamespace.IsShellPath(_path)) { Navigate(ComputerPath); return; }
            if (FsUtil.IsDriveRoot(_path))
            {
                Navigate(ComputerPath);
                return;
            }
            string parent = FsUtil.Parent(_path);
            if (parent != null) Navigate(parent);
        }

        void UpdateNavButtons()
        {
            _btnBack.Enabled = _histIndex > 0;
            _btnForward.Enabled = _histIndex < _history.Count - 1;
            _btnUp.Enabled = _path != ComputerPath;
            string display = _path == ComputerPath ? "此电脑"
                : (ShellNamespace.IsShellPath(_path) ? ShellNamespace.TitleOf(_path) : _path);
            _suppressNavigate = true;
            _cbPath.Text = display;
            _suppressNavigate = false;
            if (_crumb != null)
            {
                _crumb.SetPath(_path);
                if (_cbPath.Visible) ShowPathEditor(false);
            }
            SyncDriveCombo();
        }

        void OnDriveSelected(object sender, EventArgs e)
        {
            // 程序内部同步盘符（SyncDriveCombo / FillDrives）时不要触发导航，
            // 否则切到别的盘会把窗格跳到盘符根目录
            if (_suppressNavigate || !_cbDrive.Focused) return;
            var entry = _cbDrive.SelectedItem as DriveEntry;
            if (entry == null) return;
            Navigate(entry.Root);
        }

        void SyncDriveCombo()
        {
            string root = null;
            if (_path == ComputerPath || ShellNamespace.IsShellPath(_path)) root = ComputerPath;
            else { try { root = Path.GetPathRoot(_path); } catch { } }
            if (string.IsNullOrEmpty(root)) return;
            foreach (object o in _cbDrive.Items)
            {
                var d = o as DriveEntry;
                if (d != null && string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cbDrive.SelectedItem != o)
                    {
                        _suppressNavigate = true;
                        _cbDrive.SelectedItem = o;
                        _suppressNavigate = false;
                    }
                    return;
                }
            }
        }

        void FillDrives()
        {
            string current = _cbDrive.SelectedItem == null ? null : ((DriveEntry)_cbDrive.SelectedItem).Root;
            _suppressNavigate = true;
            _cbDrive.Items.Clear();
            _cbDrive.Items.Add(new DriveEntry { Text = "此电脑", Root = ComputerPath });
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady && d.DriveType == DriveType.NoRootDirectory) continue;
                    string label = "";
                    try { label = d.IsReady ? d.VolumeLabel : ""; } catch { }
                    string text = (string.IsNullOrEmpty(label) ? (d.DriveType == DriveType.Fixed ? "本地磁盘" : d.DriveType.ToString()) : label) + " (" + d.Name.TrimEnd('\\') + ")";
                    _cbDrive.Items.Add(new DriveEntry { Text = text, Root = d.Name });
                }
            }
            catch (Exception ex) { Log.Warn("枚举驱动器失败: " + ex.Message); }
            _cbDrive.DisplayMember = "Text";
            if (current != null)
            {
                foreach (object o in _cbDrive.Items)
                    if (string.Equals(((DriveEntry)o).Root, current, StringComparison.OrdinalIgnoreCase)) { _cbDrive.SelectedItem = o; break; }
            }
            else if (_cbDrive.Items.Count > 0) _cbDrive.SelectedIndex = 0;
            _suppressNavigate = false;
        }

        // 供外部（设备插入/移除）刷新盘符下拉，保留当前选择
        public void RefreshDrives() { FillDrives(); }

        void FillPathHistory()
        {
            string cur = _cbPath.Text;
            _cbPath.Items.Clear();
            foreach (string h in _history) _cbPath.Items.Add(h == ComputerPath ? "此电脑" : h);
            foreach (string f in AppConfig.Favorites) if (!_cbPath.Items.Contains(f)) _cbPath.Items.Add(f);
            _cbPath.Text = cur;
        }

        void OnPathKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                string text = _cbPath.Text;
                if (string.IsNullOrWhiteSpace(text)) return;
                Navigate(text);
                ShowPathEditor(false);
                List.Focus();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                ShowPathEditor(false);
                List.Focus();
            }
        }

        public void ClearSelection()
        {
            try { List.SelectedItems.Clear(); } catch { }
        }

        // 自检用：取某个条目的客户区坐标（模拟把文件拖到它上面）
        public bool TryGetItemPoint(string fullPath, out Point clientPoint)
        {
            clientPoint = Point.Empty;
            foreach (ListViewItem it in List.Items)
            {
                var fi = it.Tag as FileItem;
                if (fi != null && string.Equals(fi.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    var r = it.Bounds;
                    clientPoint = new Point(r.Left + Math.Max(2, r.Width / 2), r.Top + Math.Max(1, r.Height / 2));
                    return true;
                }
            }
            return false;
        }
        // 自检用：列表里当前是否有这个路径
        public bool ContainsItem(string fullPath)
        {
            foreach (ListViewItem it in List.Items)
            {
                var fi = it.Tag as FileItem;
                if (fi != null && string.Equals(fi.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public void SelectPath(string fullPath) { SelectPath(fullPath, true); }

        public void SelectPath(string fullPath, bool ensureVisible)
        {
            foreach (ListViewItem it in List.Items)
            {
                var fi = it.Tag as FileItem;
                if (fi != null && string.Equals(fi.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    it.Selected = true;
                    it.Focused = true;
                    if (ensureVisible) it.EnsureVisible();
                    return;
                }
            }
        }

        // ------------------------------------------------------------ loading
        public void Refresh2()
        {
            if (_path == ComputerPath || ShellNamespace.IsShellPath(_path)) { LoadItems(); return; }
            if (!Directory.Exists(_path)) { Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); return; }
            LoadItems();
        }

        void LoadItems()
        {
            int ver = ++_loadVersion;
            string path = _path;
            List<string> selected = GetSelectedPaths();
            string focused = List.FocusedItem == null ? null : ((FileItem)List.FocusedItem.Tag).FullPath;
            // 重建列表会让滚动条回到顶部；先把当前顶行的路径记下来，重建后原样放回去
            if (string.IsNullOrEmpty(_pendingTopPath)) { _pendingTopPath = TopPath(); if (string.IsNullOrEmpty(_pendingTopPath)) _pendingTopPath = focused; }

            if (path == ComputerPath)
            {
                var drives = new List<FileItem>();
                try
                {
                    foreach (var d in DriveInfo.GetDrives())
                    {
                        long total = 0, free = 0;
                        try { if (d.IsReady) { total = d.TotalSize; free = d.TotalFreeSpace; } } catch { }
                        string label = "";
                        try { label = d.IsReady ? d.VolumeLabel : ""; } catch { }
                        string name = (string.IsNullOrEmpty(label) ? (d.DriveType == DriveType.Fixed ? "本地磁盘" : d.DriveType == DriveType.Removable ? "可移动磁盘" : d.DriveType.ToString()) : label) + " (" + d.Name.TrimEnd('\\') + ")";
                        drives.Add(new FileItem
                        {
                            Name = name,
                            FullPath = d.Name,
                            IsDir = true,
                            TypeName = "驱动器",
                            Size = total,
                            Modified = DateTime.MinValue,
                            Attributes = FileAttributes.Directory,
                        });
                    }
                }
                catch (Exception ex) { Log.Warn(ex.Message); }
                ApplyItems(drives, selected, focused);
                return;
            }

            if (ShellNamespace.IsShellPath(path))
            {
                ApplyItems(ShellNamespace.List(path), selected, focused);
                return;
            }

            List<FileItem> result = new List<FileItem>();
            string error = null;
            int scanned = 0;
            var swEnum = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var di = new DirectoryInfo(path);
                _dirStamp = di.LastWriteTimeUtc;
                foreach (var fsi in di.EnumerateFileSystemInfos())
                {
                    scanned++;
                    try
                    {
                        bool hidden = (fsi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                        if (hidden && !AppConfig.ShowHidden) continue;
                        var fd = fsi as FileInfo;
                        var item = new FileItem();
                        item.Name = fsi.Name;
                        item.FullPath = fsi.FullName;
                        item.Attributes = fsi.Attributes;
                        item.Modified = fsi.LastWriteTime;
                        item.IsDir = fd == null;
                        if (fd != null)
                        {
                            item.Size = fd.Length;
                            item.TypeName = TypeNameOf(fsi.Extension, fsi.Name);
                        }
                        else
                        {
                            item.Size = -1;
                            item.TypeName = "文件夹";
                        }
                        result.Add(item);
                    }
                    catch (Exception ex) { Log.Warn("读取项失败: " + ex.Message); }
                }
            }
            catch (Exception ex) { error = ex.Message; }

            if (ver != _loadVersion) return;
            _dirEntryCount = scanned;
            long enumMs = swEnum.ElapsedMilliseconds;
            var swFill = System.Diagnostics.Stopwatch.StartNew();
            ApplyItems(result, selected, focused);
            if (enumMs + swFill.ElapsedMilliseconds > 40)
                Log.Info("[加载] " + path + " 枚举 " + enumMs + " ms / 上屏 " + swFill.ElapsedMilliseconds + " ms / " + result.Count + " 项");
            if (error != null && StatusMessage != null) StatusMessage("无法读取目录：" + error);
            if (!AppConfig.ShowHidden)
            {
                // keep behavior consistent with explorer: hidden items skipped
            }
        }

        static string TypeNameOf(string ext, string name)
        {
            if (string.IsNullOrEmpty(ext)) return "文件";
            string e = ext.ToLowerInvariant();
            switch (e)
            {
                case ".txt": return "文本文档";
                case ".md": return "Markdown 文档";
                case ".log": return "日志文件";
                case ".pdf": return "PDF 文档";
                case ".doc": case ".docx": return "Word 文档";
                case ".xls": case ".xlsx": case ".csv": return "Excel 工作表";
                case ".ppt": case ".pptx": return "PowerPoint 演示文稿";
                case ".jpg": case ".jpeg": return "JPEG 图片";
                case ".png": return "PNG 图片";
                case ".gif": return "GIF 图片";
                case ".bmp": return "位图";
                case ".ico": return "图标";
                case ".webp": return "WebP 图片";
                case ".mp3": return "MP3 音频";
                case ".wav": return "WAV 音频";
                case ".flac": return "FLAC 音频";
                case ".mp4": return "MP4 视频";
                case ".mkv": return "MKV 视频";
                case ".avi": return "AVI 视频";
                case ".zip": return "ZIP 压缩文件";
                case ".rar": return "RAR 压缩文件";
                case ".7z": return "7Z 压缩文件";
                case ".tar": return "TAR 归档";
                case ".gz": return "GZ 压缩文件";
                case ".exe": return "应用程序";
                case ".msi": return "安装程序";
                case ".lnk": return "快捷方式";
                case ".dll": return "应用程序扩展";
                case ".cs": return "C# 源文件";
                case ".py": return "Python 源文件";
                case ".js": return "JavaScript 文件";
                case ".json": return "JSON 文件";
                case ".xml": return "XML 文档";
                case ".html": case ".htm": return "HTML 文档";
                case ".css": return "样式表";
                case ".ini": case ".cfg": case ".conf": return "配置文件";
                case ".bat": case ".cmd": return "批处理文件";
                case ".ps1": return "PowerShell 脚本";
                case ".iso": return "光盘映像";
                default: return e.TrimStart('.').ToUpperInvariant() + " 文件";
            }
        }

        // 大目录不再一次性塞进列表：先加前 800 项让界面立刻可用，其余每 30ms 追加 800 项。
        // 排序、计数、预览都基于完整的 _items，列表只是逐步把行画出来。
        const int FillFirst = 800;
        const int FillBatch = 250;
        System.Windows.Forms.Timer _fillTimer;
        List<FileItem> _fillItems;
        int _fillIndex;
        List<string> _fillSelected;
        string _fillFocused;
        int _fillVersion;
        string _pendingTopPath;          // 刷新后要恢复的“顶行”路径（null=不恢复）
        DateTime _dirStamp;              // 上次读到的目录修改时间（轻量变化校验用）
        int _dirEntryCount = -1;         // 上次扫描到的目录项总数（含隐藏项）

        void ApplyItems(List<FileItem> items, List<string> selected, string focused)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long tSort, tRows, tView, tRest, tRaise;
            _items = items;
            SortItems();
            tSort = sw.ElapsedMilliseconds;
            StopIncrementalFill();

            List.BeginUpdate();
            long icT0 = IconCache.Ticks, icC0 = IconCache.Calls;
            _mkNew = _mkSub = _mkMisc = 0;
            try
            {
                List.Items.Clear();
                List.Groups.Clear();
                BuildGroups(items);
                int first = Math.Min(items.Count, FillFirst);
                // 一次性 AddRange 比逐个 Add 少走 65 次内部集合通知/分组查找（实测省约一半建行时间）
                var batch = new ListViewItem[first];
                for (int i = 0; i < first; i++) batch[i] = MakeListItem(items[i]);
                long tIns0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (first > 0) List.Items.AddRange(batch);
                _mkIns = System.Diagnostics.Stopwatch.GetTimestamp() - tIns0;
            }
            finally { List.EndUpdate(); }
            tRows = sw.ElapsedMilliseconds;

            ApplyViewMode();
            RestoreSelection(selected, focused);
            TryRestoreTop();              // 先恢复选中（不滚动），再把刷新前的顶行放回最上面
            if (items.Count <= FillFirst) _pendingTopPath = null;   // 没有续填了，没恢复上就不用再等
            tView = sw.ElapsedMilliseconds;
            RaiseSelection();
            tRest = sw.ElapsedMilliseconds;
            UpdateCounts();
            tRaise = sw.ElapsedMilliseconds;
            if (sw.ElapsedMilliseconds > 60)
            {
                double icMs = (IconCache.Ticks - icT0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                double fq = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                Log.Info("[填充] " + items.Count + " 项 排序 " + tSort + " / 建行 " + (tRows - tSort)
                    + "（取图标 " + icMs.ToString("0") + " ms/" + (IconCache.Calls - icC0) + " 次"
                    + "；新建 " + (_mkNew * fq).ToString("0") + " 子项 " + (_mkSub * fq).ToString("0")
                    + " 插入 " + (_mkIns * fq).ToString("0")
                    + " 提示+分组 " + (_mkMisc * fq).ToString("0") + " ms）"
                    + " / 视图+选中 " + (tView - tRows) + " / 选中事件 " + (tRest - tView) + " / 计数 " + (tRaise - tRest) + " ms");
            }

            if (items.Count > FillFirst)
            {
                StartIncrementalFill(items, FillFirst, selected, focused);
                if (StatusMessage != null)
                    StatusMessage("正在加载 " + FillFirst + " / " + items.Count + " …（目录项很多，先显示前面这些）");
            }
        }

        ListViewItem MakeListItem(FileItem f)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var lvi = new ListViewItem(f.Name);
            lvi.Tag = f;
            string ip = string.IsNullOrEmpty(f.FullPath) ? f.Name : f.FullPath;
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            lvi.ImageIndex = ip.StartsWith("::{", StringComparison.Ordinal)
                ? IconCache.NamespaceIndex(ip, false, f.IsDir)
                : IconCache.SmallIndex(ip, f.IsDir);
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            lvi.SubItems.Add(f.Modified.Year > 1900 ? Fmt.DateTime2(f.Modified) : "");
            lvi.SubItems.Add(f.TypeName);
            lvi.SubItems.Add(f.IsDir ? (f.TypeName == "驱动器" && f.Size > 0 ? Fmt.Size(f.Size) : "") : Fmt.Size(f.Size));
            if (f.IsHidden) lvi.ForeColor = Theme.P.SubtleText;
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            lvi.ToolTipText = f.IsDir ? f.FullPath : f.FullPath + "\n" + Fmt.Size(f.Size) + "  ·  " + Fmt.DateTime2(f.Modified);
            lvi.Group = GroupOf(f);
            long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
            _mkNew += t2 - t0; _mkSub += t3 - t2; _mkMisc += t4 - t3;
            return lvi;
        }

        static long _mkNew, _mkSub, _mkMisc, _mkIns;

        void RestoreSelection(List<string> selected, string focused)
        {
            if (selected != null && selected.Count > 0)
            {
                var set = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
                foreach (ListViewItem it in List.Items)
                {
                    var fi = it.Tag as FileItem;
                    if (fi != null && set.Contains(fi.FullPath)) it.Selected = true;
                }
            }
            // 这里不滚动：视口位置统一由 TryRestoreTop 负责，
            // 否则 EnsureVisible 会把选中项顶到可视区最后一行、看起来像“跳回顶部”
            if (focused != null) SelectPath(focused, false);
        }

        void StartIncrementalFill(List<FileItem> items, int start, List<string> selected, string focused)
        {
            _fillItems = items;
            _fillIndex = start;
            _fillSelected = selected;
            _fillFocused = focused;
            _fillVersion = _loadVersion;
            if (_fillTimer == null)
            {
                _fillTimer = new System.Windows.Forms.Timer { Interval = 15 };
                _fillTimer.Tick += OnFillTick;
            }
            _fillTimer.Start();
        }

        void StopIncrementalFill()
        {
            if (_fillTimer != null) _fillTimer.Stop();
            _fillItems = null;
            _fillIndex = 0;
        }

        void OnFillTick(object sender, EventArgs e)
        {
            // 期间又切了目录，直接放弃这次续填
            if (_fillItems == null || _fillVersion != _loadVersion) { StopIncrementalFill(); return; }
            try
            {
                List.BeginUpdate();
                int end = Math.Min(_fillItems.Count, _fillIndex + FillBatch);
                for (; _fillIndex < end; _fillIndex++) List.Items.Add(MakeListItem(_fillItems[_fillIndex]));
            }
            catch (Exception ex) { Log.Warn("续填列表失败: " + ex.Message); StopIncrementalFill(); return; }
            finally { try { List.EndUpdate(); } catch { } }

            if (_fillIndex < _fillItems.Count)
            {
                if (StatusMessage != null) StatusMessage("正在加载 " + _fillIndex + " / " + _fillItems.Count + " …（" + (_fillIndex * 100 / Math.Max(1, _fillItems.Count)) + "%）");
                return;
            }
            _fillTimer.Stop();
            RestoreSelection(_fillSelected, _fillFocused);
            if (!TryRestoreTop()) _pendingTopPath = null;   // 顶行项已被删掉就不必再等
            UpdateCounts();
            if (AppConfig.ViewMode == "thumb") StartThumbnails();   // 缩略图等行都加完再取
            _fillItems = null;
        }

        void UpdateCounts()
        {
            if (StatusMessage != null)
            {
                int folders = _items.Count(x => x.IsDir);
                int files = _items.Count - folders;
                string msg = folders + " 个文件夹, " + files + " 个文件";
                StatusMessage(msg);
            }
        }

        ListViewGroup GroupOf(FileItem f)
        {
            if (AppConfig.GroupMode == "none" || List.Groups.Count == 0) return null;
            string key = GroupKey(f);
            foreach (ListViewGroup g in List.Groups)
                if (g.Header == key) return g;
            return null;
        }

        void BuildGroups(List<FileItem> items)
        {
            if (AppConfig.GroupMode == "none") { List.ShowGroups = false; return; }
            List.ShowGroups = true;
            var keys = new List<string>();
            foreach (var f in items)
            {
                string k = GroupKey(f);
                if (!keys.Contains(k)) keys.Add(k);
            }
            keys.Sort(NaturalComparer.Instance);
            foreach (string k in keys) List.Groups.Add(new ListViewGroup(k, HorizontalAlignment.Left));
        }

        string GroupKey(FileItem f)
        {
            switch (AppConfig.GroupMode)
            {
                case "type":
                    if (f.IsDir) return "文件夹";
                    string ext = Path.GetExtension(f.Name);
                    return string.IsNullOrEmpty(ext) ? "其他文件" : ext.TrimStart('.').ToUpperInvariant() + " 文件";
                case "date":
                    if (f.Modified.Year < 1900) return "未知日期";
                    DateTime today = DateTime.Today;
                    if (f.Modified.Date == today) return "今天";
                    if (f.Modified.Date == today.AddDays(-1)) return "昨天";
                    if (f.Modified > today.AddDays(-7)) return "本周早些时候";
                    if (f.Modified > today.AddMonths(-1)) return "上个月";
                    if (f.Modified.Year == today.Year) return "今年早些时候";
                    return f.Modified.Year + " 年";
                case "size":
                    if (f.IsDir) return "文件夹";
                    long s = f.Size;
                    if (s == 0) return "空文件";
                    if (s < 16 * 1024) return "很小 (0 - 16 KB)";
                    if (s < 1024 * 1024) return "小 (16 KB - 1 MB)";
                    if (s < 16 * 1024 * 1024) return "中 (1 - 16 MB)";
                    if (s < 128 * 1024 * 1024) return "大 (16 - 128 MB)";
                    return "很大 (128 MB 以上)";
                default: return "";
            }
        }

        void SortItems()
        {
            // 原序：目录在前 + 名称自然序（不加排序箭头）
            if (_sortDir == 0)
            {
                _items.Sort(delegate (FileItem a, FileItem b)
                {
                    if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
                    return Native.StrCmpLogicalW(a.Name, b.Name);
                });
                return;
            }
            Comparison<FileItem> cmp;
            int col = _sortColumn;
            bool asc = _sortDir == 1;
            if (col == 0)
                cmp = delegate (FileItem a, FileItem b) { int r = Native.StrCmpLogicalW(a.Name, b.Name); return asc ? r : -r; };
            else if (col == 1)
                cmp = delegate (FileItem a, FileItem b) { int r = a.Modified.CompareTo(b.Modified); return asc ? r : -r; };
            else if (col == 2)
                cmp = delegate (FileItem a, FileItem b) { int r = string.Compare(a.TypeName, b.TypeName, StringComparison.CurrentCulture); return asc ? r : -r; };
            else
                cmp = delegate (FileItem a, FileItem b) { int r = a.Size.CompareTo(b.Size); return asc ? r : -r; };

            _items.Sort(delegate (FileItem a, FileItem b)
            {
                if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
                int r = cmp(a, b);
                if (r == 0) r = Native.StrCmpLogicalW(a.Name, b.Name);
                return r;
            });
        }

        void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            CycleSort(e.Column);
        }

        // 点击列头：同列三态循环（正序 → 倒序 → 原序），换列则从正序开始
        public void CycleSort(int column)
        {
            // 三态循环：点一次 正序 → 再点 倒序 → 再点 原序 → 正序 …
            if (column == _sortColumn) _sortDir = (_sortDir + 1) % 3;
            else { _sortColumn = column; _sortDir = 1; }
            var selected = GetSelectedPaths();
            var focused = List.FocusedItem == null ? null : ((FileItem)List.FocusedItem.Tag).FullPath;
            SortItems();
            ApplyItems(_items, selected, focused);
            HeaderSort.SetArrow(List, _sortDir == 0 ? -1 : _sortColumn, _sortDir == 1);
            if (StatusMessage != null)
                StatusMessage(_sortDir == 0 ? "排序：原序（目录在前 + 名称自然序）"
                    : "排序：" + new[] { "名称", "修改日期", "类型", "大小" }[Math.Min(_sortColumn, 3)] + (_sortDir == 1 ? " 正序" : " 倒序"));
        }

        // ------------------------------------------------------------ view modes
        public void SetViewMode(string mode)
        {
            AppConfig.ViewMode = mode;
            UpdateViewChecks();
            ApplyViewMode();
            if (PathChanged != null) PathChanged(this);
        }

        void ApplyViewMode()
        {
            switch (AppConfig.ViewMode)
            {
                case "large": List.View = View.LargeIcon; List.ShowGroups = AppConfig.GroupMode != "none"; break;
                case "list": List.View = View.List; List.ShowGroups = false; break;
                case "tile": List.View = View.Tile; List.ShowGroups = AppConfig.GroupMode != "none"; break;
                case "thumb": List.View = View.LargeIcon; List.ShowGroups = AppConfig.GroupMode != "none"; break;
                default: List.View = View.Details; List.ShowGroups = AppConfig.GroupMode != "none"; break;
            }
            if (List.View == View.LargeIcon || List.View == View.Tile)
            {
                foreach (ListViewItem it in List.Items)
                {
                    var f = it.Tag as FileItem;
                    it.ImageIndex = IconCache.LargeIndex(f.FullPath, f.IsDir);
                    it.ImageKey = null;
                }
            }
            else if (List.View == View.List)
            {
                foreach (ListViewItem it in List.Items)
                {
                    var f = it.Tag as FileItem;
                    it.ImageIndex = IconCache.SmallIndex(f.FullPath, f.IsDir);
                }
            }
            if (AppConfig.ViewMode == "thumb") StartThumbnails();
            AdjustColumns();
        }

        void StartThumbnails()
        {
            var targets = new List<FileItem>();
            foreach (var f in _items)
            {
                if (f.IsDir) continue;
                string ext = Path.GetExtension(f.Name).ToLowerInvariant();
                if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".bmp" || ext == ".gif" || ext == ".ico" || ext == ".webp")
                    targets.Add(f);
                if (targets.Count >= 300) break;
            }
            if (targets.Count == 0) return;
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                foreach (var f in targets)
                {
                    Image th;
                    try { th = IconCache.GetThumbnail(f.FullPath, 96); }
                    catch { th = null; }
                    if (th == null) continue;
                    var path = f.FullPath;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (AppConfig.ViewMode != "thumb") return;
                            foreach (ListViewItem it in List.Items)
                            {
                                var fi = it.Tag as FileItem;
                                if (fi == null || !string.Equals(fi.FullPath, path, StringComparison.OrdinalIgnoreCase)) continue;
                                var bmp = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                using (var g = Graphics.FromImage(bmp))
                                {
                                    g.Clear(Color.Transparent);
                                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                    double sc = Math.Min(64.0 / th.Width, 64.0 / th.Height);
                                    int w = Math.Max(1, (int)(th.Width * sc)), h = Math.Max(1, (int)(th.Height * sc));
                                    g.DrawImage(th, (64 - w) / 2, (64 - h) / 2, w, h);
                                }
                                IconCache.Large.Images.Add(bmp);
                                it.ImageIndex = IconCache.Large.Images.Count - 1;
                                break;
                            }
                        }));
                    }
                    catch { return; }
                }
            });
        }

        public void SetGroupMode(string mode)
        {
            AppConfig.GroupMode = mode;
            UpdateViewChecks();
            var selected = GetSelectedPaths();
            var focused = List.FocusedItem == null ? null : ((FileItem)List.FocusedItem.Tag).FullPath;
            ApplyItems(_items, selected, focused);
        }

        void AdjustColumns()
        {
            if (List.View != View.Details || List.Columns.Count < 4) return;
            int w = List.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            if (w < 160) return;
            bool showDate = ColVisible(0), showType = ColVisible(1), showSize = ColVisible(2);
            int dateW = !showDate ? 0 : (_colDate > 0 ? _colDate : Math.Max(104, (int)(w * 0.30)));
            int typeW = !showType ? 0 : (_colType > 0 ? _colType : Math.Max(56, (int)(w * 0.16)));
            int sizeW = !showSize ? 0 : (_colSize > 0 ? _colSize : Math.Max(52, (int)(w * 0.12)));
            int used = dateW + typeW + sizeW;
            if (used > w - 110)
            {
                double k = Math.Max(0.45, (w - 110) / (double)used);
                if (showDate) dateW = Math.Max(72, (int)(dateW * k));
                if (showType) typeW = Math.Max(44, (int)(typeW * k));
                if (showSize) sizeW = Math.Max(42, (int)(sizeW * k));
            }
            int nameW = Math.Max(96, w - dateW - typeW - sizeW - 6);
            _adjustingCols = true;
            _progDate = dateW; _progType = typeW; _progSize = sizeW;
            try
            {
                List.Columns[0].Width = nameW;
                List.Columns[1].Width = dateW;
                List.Columns[2].Width = typeW;
                List.Columns[3].Width = sizeW;
            }
            finally
            {
                // ColumnWidthChanged 可能在本方法返回后才派发，延后清除标记，避免把自动布局当成用户拖动记下来
                try
                {
                    if (IsHandleCreated) BeginInvoke(new Action(delegate { _adjustingCols = false; }));
                    else _adjustingCols = false;
                }
                catch { _adjustingCols = false; }
            }
        }

        int _colDate, _colType, _colSize;
        // 列显隐：0=修改日期 1=类型 2=大小（名称列始终显示），按窗格独立
        public bool ColVisible(int index)
        {
            string s = _colVisible;
            if (string.IsNullOrEmpty(s) || s.Length < 3) return true;
            return s[index] == '1';
        }

        void SetColVisible(int index, bool visible)
        {
            var chars = (string.IsNullOrEmpty(_colVisible) || _colVisible.Length < 3) ? "111".ToCharArray() : _colVisible.ToCharArray();
            chars[index] = visible ? '1' : '0';
            _colVisible = new string(chars);
            AdjustColumns();
            if (ColumnVisibilityChanged != null) ColumnVisibilityChanged(this);
        }

        void ShowColumnMenu(Point pos)
        {
            var menu = new ContextMenuStrip();
            menu.ShowImageMargin = true;
            menu.Font = new Font("Microsoft YaHei UI", 9f);
            var nameItem = new ToolStripMenuItem("名称") { Checked = true, Enabled = false };
            menu.Items.Add(nameItem);
            string[] labels = { "修改日期", "类型", "大小" };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                var mi = new ToolStripMenuItem(labels[i]) { CheckOnClick = true, Checked = ColVisible(i) };
                mi.Click += delegate { SetColVisible(idx, mi.Checked); };
                menu.Items.Add(mi);
            }
            menu.Items.Add(new ToolStripSeparator());
            var reset = new ToolStripMenuItem("恢复默认列");
            reset.Click += delegate
            {
                _colVisible = "111";
                _colDate = _colType = _colSize = 0;
                _colWidthsApplied = false;
                AdjustColumns();
                if (ColumnVisibilityChanged != null) ColumnVisibilityChanged(this);
            };
            menu.Items.Add(reset);
            Theme.Apply(menu);
            menu.Show(List, pos);
        }
        int _progDate = -1, _progType = -1, _progSize = -1;
        bool _adjustingCols;
        bool _colWidthsApplied;

        void OnColumnWidthChanged(object sender, ColumnWidthChangedEventArgs e)
        {
            if (_adjustingCols || e.ColumnIndex < 1 || List.Columns.Count < 4) return;
            if (List.ClientSize.Width < 240) return;
            int d = List.Columns[1].Width, t = List.Columns[2].Width, z = List.Columns[3].Width;
            // 与程序自己刚设过的值一致，说明是自动布局而非用户拖动
            if (d == _progDate && t == _progType && z == _progSize) return;
            _colDate = d; _colType = t; _colSize = z;
        }

        public int SortColumn
        {
            get { return _sortColumn; }
            set { if (value >= 0 && value < 4) _sortColumn = value; }
        }

        public bool SortAsc
        {
            get { return _sortDir != 2; }
            set { _sortDir = value ? 1 : 2; }
        }

        // 排序状态字符串："列,状态"（状态 0=原序 1=正序 2=倒序）
        public string SortState
        {
            get { return _sortColumn + "," + _sortDir; }
            set
            {
                if (string.IsNullOrEmpty(value)) return;
                var p = value.Split(',');
                int c, d;
                if (p.Length == 2 && int.TryParse(p[0], out c) && int.TryParse(p[1], out d) && c >= 0 && c < 4 && d >= 0 && d <= 2)
                {
                    _sortColumn = c;
                    _sortDir = d;
                }
            }
        }

        // 本窗格的列显隐
        public string ColumnVisibleState
        {
            get { return _colVisible; }
            set
            {
                if (string.IsNullOrEmpty(value) || value.Length < 3) return;
                _colVisible = value;
                AdjustColumns();
            }
        }

        public string ColumnWidths
        {
            get
            {
                if (List.Columns.Count < 4) return "";
                return List.Columns[0].Width + "," + List.Columns[1].Width + "," + List.Columns[2].Width + "," + List.Columns[3].Width;
            }
        }

        public void ApplyColumnWidths(string csv)
        {
            if (string.IsNullOrEmpty(csv) || List.Columns.Count < 4) return;
            if (_colWidthsApplied) return;
            _colWidthsApplied = true;
            var parts = csv.Split(',');
            int v;
            if (parts.Length >= 4 && int.TryParse(parts[1], out v) && v > 30) _colDate = v;
            if (parts.Length >= 4 && int.TryParse(parts[2], out v) && v > 30) _colType = v;
            if (parts.Length >= 4 && int.TryParse(parts[3], out v) && v > 30) _colSize = v;
            AdjustColumns();
        }

        public void ApplySortArrow()
        {
            try { HeaderSort.SetArrow(List, _sortDir == 0 ? -1 : _sortColumn, _sortDir == 1); } catch { }
        }

        // ------------------------------------------------------------ selection & status
        public List<FileItem> GetSelectedItems()
        {
            var list = new List<FileItem>();
            foreach (ListViewItem it in List.SelectedItems)
            {
                var f = it.Tag as FileItem;
                if (f != null) list.Add(f);
            }
            return list;
        }

        public List<string> GetSelectedPaths()
        {
            var list = new List<string>();
            foreach (ListViewItem it in List.SelectedItems)
            {
                var f = it.Tag as FileItem;
                if (f != null) list.Add(f.FullPath);
            }
            return list;
        }

        public string FocusedPath()
        {
            var f = List.FocusedItem == null ? null : List.FocusedItem.Tag as FileItem;
            return f == null ? null : f.FullPath;
        }

        void RaiseSelection()
        {
            RequestSelectionSizes();
            if (SelectionInfoChanged != null) SelectionInfoChanged(this);
        }

        // ---------------------------------------------------------- 选中文件夹合计大小
        // 选中文件夹（或磁盘）后，后台递归统计其下辖所有文件合计大小，显示在“大小”列并计入状态栏。
        // 结果缓存 60 秒，反复点选不再重复扫盘。
        static readonly Dictionary<string, long> _dirSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> _dirSizeStamp = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly object _dirSizeLock = new object();
        int _sizeVersion;

        static bool TryCachedDirSize(string path, out long size)
        {
            lock (_dirSizeLock)
            {
                DateTime t;
                if (_dirSizes.TryGetValue(path, out size) && _dirSizeStamp.TryGetValue(path, out t)
                    && (DateTime.Now - t).TotalSeconds < 60) return true;
                size = 0;
                return false;
            }
        }

        static void StoreDirSize(string path, long size)
        {
            lock (_dirSizeLock)
            {
                _dirSizes[path] = size;
                _dirSizeStamp[path] = DateTime.Now;
                if (_dirSizes.Count > 500) { _dirSizes.Clear(); _dirSizeStamp.Clear(); }
            }
        }

        // 迭代式递归求和：不用 AllDirectories，避免无权限目录抛异常中断整体统计
        public static long MeasureDirSize(string path)
        {
            long total = 0;
            var stack = new Stack<string>();
            stack.Push(path);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try
                {
                    foreach (string f in Directory.EnumerateFiles(dir))
                    {
                        try { total += new FileInfo(f).Length; } catch { }
                    }
                }
                catch { }
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(dir))
                    {
                        try
                        {
                            var di = new DirectoryInfo(d);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue; // 跳过符号链接/联接，防死循环
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }
                if (total < 0) break;
            }
            return total;
        }

        void RequestSelectionSizes()
        {
            int ver = ++_sizeVersion;
            var selected = GetSelectedItems();
            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in selected) sel.Add(f.FullPath);

            // 未选中的旧结果恢复为空
            foreach (ListViewItem it in List.Items)
            {
                var fi = it.Tag as FileItem;
                if (fi == null || !fi.HasComputedSize) continue;
                if (sel.Contains(fi.FullPath)) continue;
                fi.HasComputedSize = false;
                it.SubItems[3].Text = "";
            }
            if (List.View != View.Details) return;

            var pending = new List<FileItem>();
            foreach (var f in selected)
            {
                if (!f.IsDir) continue;
                if (f.FullPath == ComputerPath) continue;
                string root = null;
                try { root = Path.GetPathRoot(f.FullPath); } catch { }
                bool isDrive = !string.IsNullOrEmpty(root) && string.Equals(root, f.FullPath, StringComparison.OrdinalIgnoreCase);
                if (isDrive)
                {
                    // 磁盘根：直接给“已用空间”，无需扫盘
                    try
                    {
                        var di = new DriveInfo(root);
                        long used = di.TotalSize - di.TotalFreeSpace;
                        ShowComputedSize(f, used);
                    }
                    catch { }
                    continue;
                }
                long cached;
                if (TryCachedDirSize(f.FullPath, out cached)) ShowComputedSize(f, cached);
                else pending.Add(f);
            }
            if (pending.Count == 0) return;

            var targets = pending.Select(x => x.FullPath).ToList();
            ThreadPool.QueueUserWorkItem(delegate (object _st)
            {
                foreach (string p in targets)
                {
                    if (ver != _sizeVersion) return;
                    long size = 0;
                    try { size = MeasureDirSize(p); } catch { }
                    StoreDirSize(p, size);
                    long s = size;
                    string path = p;
                    try
                    {
                        if (IsHandleCreated)
                            BeginInvoke(new Action(delegate
                            {
                                if (ver != _sizeVersion) return;
                                foreach (ListViewItem it in List.Items)
                                {
                                    var fi = it.Tag as FileItem;
                                    if (fi != null && fi.HasComputedSize == false
                                        && string.Equals(fi.FullPath, path, StringComparison.OrdinalIgnoreCase))
                                        ShowComputedSize(fi, s);
                                }
                                if (SelectionInfoChanged != null) SelectionInfoChanged(this);
                            }));
                    }
                    catch { }
                }
            });
        }

        void ShowComputedSize(FileItem f, long size)
        {
            f.HasComputedSize = true;
            f.ComputedSize = size;
            foreach (ListViewItem it in List.Items)
            {
                if (!object.ReferenceEquals(it.Tag, f)) continue;
                it.SubItems[3].Text = Fmt.Size(size);
                it.ToolTipText = f.FullPath + "\n合计 " + Fmt.Size(size) + "（含子文件夹）";
                break;
            }
        }

        // 选中项合计（文件直接取大小，文件夹取缓存值；未算完时提示计算中）
        long SelectionTotal(out bool computing)
        {
            computing = false;
            long total = 0;
            foreach (var f in GetSelectedItems())
            {
                if (!f.IsDir) { total += Math.Max(0, f.Size); continue; }
                if (f.HasComputedSize) { total += f.ComputedSize; continue; }
                long cached;
                if (TryCachedDirSize(f.FullPath, out cached)) { total += cached; continue; }
                string root = null;
                try { root = Path.GetPathRoot(f.FullPath); } catch { }
                if (!string.IsNullOrEmpty(root) && string.Equals(root, f.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var di = new DriveInfo(root);
                        total += di.TotalSize - di.TotalFreeSpace;
                        continue;
                    }
                    catch { }
                }
                computing = true;
            }
            return total;
        }

        public string SelectionSummary()
        {
            var items = GetSelectedItems();
            if (items.Count == 0) return "";
            bool computing;
            long size = SelectionTotal(out computing);
            string tail = computing ? "  ·  合计中…" : (size > 0 ? "  ·  " + Fmt.Size(size) : "");
            return "已选 " + items.Count + " 项" + tail;
        }

        // ------------------------------------------------------------ item actions
        void OnListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelected(); }
            else if (e.KeyCode == Keys.Back) { e.SuppressKeyPress = true; GoUp(); }
            else if (e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; BeginRename(); }
            else if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; DeleteSelected(e.Shift); }
            else if (e.KeyCode == Keys.F5) { e.SuppressKeyPress = true; RefreshKeepView(); if (DirectoryChanged != null) DirectoryChanged(this); }
            else if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10))
            {
                // 键盘呼出的右键菜单出现在当前选中项旁边（和资源管理器一致），而不是固定钉在左上角
                e.SuppressKeyPress = true;
                ShowKeyboardContextMenu();
            }
            else if (e.KeyCode == Keys.F4 || (e.Control && e.KeyCode == Keys.L)) { e.SuppressKeyPress = true; FocusAddress(); }
            else if (e.Alt && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowPropertiesSelected(); }
            else if (e.Control && e.Shift && e.KeyCode == Keys.N) { e.SuppressKeyPress = true; CreateFolder(); }
            else if (e.Alt && e.KeyCode == Keys.Left) { e.SuppressKeyPress = true; GoBack(); }
            else if (e.Alt && e.KeyCode == Keys.Right) { e.SuppressKeyPress = true; GoForward(); }
            else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; foreach (ListViewItem it in List.Items) it.Selected = true; }
        }

        // 地址栏：选中全部并聚焦，可直接输入路径（带系统级自动补全）
        public void FocusAddress()
        {
            ShowPathEditor(true);
        }

        // 自检用：切到「直接输入路径」编辑态并自截图，再切回来确认面包屑能复原
        public void CrumbEditDemo(string shotPrefix)
        {
            if (_cbPath == null || _crumb == null) return;
            var form = FindForm();
            ShowPathEditor(true);
            var timer = new System.Windows.Forms.Timer { Interval = 700 };
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                ShotRow(form, shotPrefix + "_on.png");
                ShowPathEditor(false);
                var t2 = new System.Windows.Forms.Timer { Interval = 500 };
                t2.Tick += delegate
                {
                    t2.Stop();
                    t2.Dispose();
                    ShotRow(form, shotPrefix + "_off.png");
                };
                t2.Start();
            };
            timer.Start();
        }

        void ShotRow(Form form, string file)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || form == null) return;
                int w = Math.Min(760, form.Width);
                using (var bmp = new Bitmap(w, 120))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(form.Left, form.Top + 90, 0, 0, bmp.Size);
                    bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) { Log.Warn("地址行截图失败: " + ex.Message); }
        }

        // 自检用：把某一级的下拉菜单直接弹出来，并自己截一张图（--crumbmenu 截图用）
        public void CrumbMenuDemo(string path, string shotPath)
        {
            if (_crumb == null) return;
            ShowPathEditor(false);
            var form = FindForm();
            if (form != null) Cursor.Position = new Point(form.Right - 30, form.Top + 6);   // 别让鼠标停在菜单上
            var menu = _crumb.BuildMenu(path);
            if (menu.Items.Count == 0) { menu.Dispose(); return; }
            menu.Show(_crumb, new Point(2, _crumb.Height));
            var timer = new System.Windows.Forms.Timer { Interval = 900 };
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                try
                {
                    if (!string.IsNullOrEmpty(shotPath) && form != null)
                    {
                        int w = Math.Min(900, form.Width);
                        int h = Math.Min(620, form.Height - 90);
                        using (var bmp = new Bitmap(w, h))
                        {
                            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(form.Left, form.Top + 90, 0, 0, bmp.Size);
                            bmp.Save(shotPath, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
                catch (Exception ex) { Log.Warn("面包屑截图失败: " + ex.Message); }
                menu.Close();
                menu.Dispose();
            };
            timer.Start();
        }

        // 在「面包屑」和「输入框」之间切换
        public void ShowPathEditor(bool on)
        {
            if (_cbPath == null || _crumb == null) return;
            if (on)
            {
                _cbPath.Text = _path == ComputerPath ? "此电脑"
                    : (ShellNamespace.IsShellPath(_path) ? ShellNamespace.TitleOf(_path) : _path);
                _crumb.Visible = false;
                _cbPath.Visible = true;
                _cbPath.BringToFront();
                _cbPath.Focus();
                _cbPath.SelectAll();
            }
            else
            {
                _cbPath.Visible = false;
                _crumb.Visible = true;
            }
        }

        // Ctrl + 滚轮切换视图（资源管理器同款）
        void OnListMouseWheel(object sender, MouseEventArgs e)
        {
            if ((Control.ModifierKeys & Keys.Control) != Keys.Control || e.Delta == 0) return;
            string[] order = { "details", "list", "tile", "large", "thumb" };
            int i = Array.IndexOf(order, ViewModeOfList());
            if (i < 0) i = 0;
            i = e.Delta > 0 ? Math.Max(0, i - 1) : Math.Min(order.Length - 1, i + 1);
            SetViewMode(order[i]);
        }

        string ViewModeOfList()
        {
            switch (List.View)
            {
                case View.LargeIcon: return List.LargeImageList != null && List.LargeImageList.ImageSize.Width >= 96 ? "thumb" : "large";
                case View.List: return "list";
                case View.Tile: return "tile";
                case View.SmallIcon: return "list";
                default: return "details";
            }
        }

        public void OpenSelected()
        {
            var items = GetSelectedItems();
            if (items.Count == 0) return;
            if (ShellNamespace.IsShellPath(_path))
            {
                foreach (var f in items)
                {
                    string p = f.FullPath ?? "";
                    // 控制面板小程序 / 网络位置 / 回收站项：执行命名空间里的默认动词（打开或还原）
                    if (ShellNamespace.OpenItem(_path, p, f.Name)) continue;
                    if (!string.IsNullOrEmpty(p) && f.IsDir && Directory.Exists(p)) Navigate(p);
                    else if (!string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))) Shell.Open(p);
                    else if (!string.IsNullOrEmpty(p)) OpenViaExplorer(p);
                }
                return;
            }
            if (items.Count == 1)
            {
                var f = items[0];
                if (f.IsDir) Navigate(f.FullPath);
                else if (f.TypeName == "快捷方式")
                {
                    try
                    {
                        string target = ResolveShortcut(f.FullPath);
                        if (!string.IsNullOrEmpty(target) && Directory.Exists(target)) Navigate(target);
                        else Shell.Open(f.FullPath);
                    }
                    catch { Shell.Open(f.FullPath); }
                }
                else Shell.Open(f.FullPath);
                return;
            }
            foreach (var f in items) Shell.Open(f.FullPath);
        }

        static string ResolveShortcut(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                string target = (string)sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
                return target;
            }
            catch { return null; }
        }

        public void BeginRename()
        {
            if (ShellNamespace.IsShellPath(_path)) { Msg.Info("此位置仅支持浏览与打开，不能重命名。"); return; }
            if (List.SelectedItems.Count != 1) return;
            List.LabelEdit = true;
            _renaming = true;
            List.SelectedItems[0].BeginEdit();
        }

        void OnAfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            _renaming = false;
            if (e.Label == null) return;
            var item = List.Items[e.Item];
            var f = item.Tag as FileItem;
            if (f == null) return;
            string newName = e.Label.Trim();
            if (newName.Length == 0 || newName == f.Name) { e.CancelEdit = true; return; }
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                e.CancelEdit = true;
                Msg.Warn("文件名包含无效字符。");
                return;
            }
            try
            {
                string target = Path.Combine(Path.GetDirectoryName(f.FullPath), newName);
                if (File.Exists(target) || Directory.Exists(target))
                {
                    e.CancelEdit = true;
                    Msg.Warn("已存在同名文件或文件夹。");
                    return;
                }
                if (f.IsDir) Directory.Move(f.FullPath, target);
                else File.Move(f.FullPath, target);
                Log.Info("重命名: " + f.FullPath + " -> " + target);
                UndoStack.Push(new RenameStep { OldPath = f.FullPath, NewPath = target });
                BeginInvoke(new Action(delegate { RefreshAndNotify(); SelectPath(target); }));
            }
            catch (Exception ex)
            {
                e.CancelEdit = true;
                Msg.Error(Msg.Friendly(ex, "重命名"));
            }
        }

        public void CreateFolder()
        {
            if (_path == ComputerPath) return;
            if (ShellNamespace.IsShellPath(_path)) { Msg.Info("此位置仅支持浏览与打开，不能新建文件夹。"); return; }
            try
            {
                string target = FsUtil.UniquePath(_path, "新建文件夹", true);
                Directory.CreateDirectory(target);
                UndoStack.Push(new NewItemStep { Path = target, IsDir = true });
                RefreshAndNotify();
                SelectPath(target);
                foreach (ListViewItem it in List.SelectedItems) { List.LabelEdit = true; _renaming = true; it.BeginEdit(); }
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "新建文件夹")); }
        }

        public void CreateFile()
        {
            if (_path == ComputerPath) return;
            string name = Dialogs.Input(this, "新建文件", "输入文件名（可带扩展名）：", "新建文本文档.txt");
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                string target = Path.Combine(_path, FsUtil.SafeFileName(name));
                if (File.Exists(target) || Directory.Exists(target)) { Msg.Warn("已存在同名文件。"); return; }
                File.WriteAllText(target, "");
                UndoStack.Push(new NewItemStep { Path = target, IsDir = false });
                RefreshAndNotify();
                SelectPath(target);
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "新建文件")); }
        }

        public void CopySelected(bool cut)
        {
            if (ShellNamespace.IsShellPath(_path)) { Msg.Info("此位置仅支持浏览与打开，不能复制。"); return; }
            var paths = GetSelectedPaths();
            if (paths.Count == 0) return;
            ClipboardFiles.Paths = paths;
            ClipboardFiles.Cut = cut;
            if (StatusMessage != null) StatusMessage((cut ? "已剪切 " : "已复制 ") + paths.Count + " 项");
        }

        // 粘贴目标：选中了文件夹就粘进那个文件夹，否则粘到当前目录（与资源管理器一致）
        public string PasteTargetDirectory()
        {
            var items = GetSelectedItems();
            if (items.Count == 1 && items[0].IsDir && !ShellNamespace.IsShellPath(items[0].FullPath)
                && Directory.Exists(items[0].FullPath))
                return items[0].FullPath;
            return _path;
        }

        public void Paste()
        {
            if (!ClipboardFiles.HasFiles || _path == ComputerPath) return;
            if (ShellNamespace.IsShellPath(_path)) { Msg.Info("此位置仅支持浏览与打开，不能粘贴。"); return; }
            string dest = PasteTargetDirectory();
            if (string.IsNullOrEmpty(dest) || !Directory.Exists(dest)) { Msg.Warn("粘贴目标文件夹已不存在，请刷新后重试。"); return; }
            var sources = new List<string>(ClipboardFiles.Paths);
            bool move = ClipboardFiles.Cut;
            string destLabel = string.Equals(dest, _path, StringComparison.OrdinalIgnoreCase)
                ? "当前文件夹" : "“" + Path.GetFileName(dest.TrimEnd('\\')) + "”";
            if (StatusMessage != null) StatusMessage((move ? "正在移动到 " : "正在复制到 ") + destLabel + " …");
            FileOps.Transfer(this, sources.ToArray(), dest, move);
            if (move) { ClipboardFiles.Paths.Clear(); ClipboardFiles.Cut = false; }
            RefreshAndNotify();
            if (!string.Equals(dest, _path, StringComparison.OrdinalIgnoreCase)) SelectPath(dest);
        }

        public void DeleteSelected(bool permanent)
        {
            if (ShellNamespace.IsShellPath(_path)) { Msg.Info("回收站里请右键用系统菜单删除/清空。"); return; }
            var items = GetSelectedItems();
            if (items.Count == 0) return;
            string what = items.Count == 1 ? "“" + items[0].Name + "”" : items.Count + " 个项目";
            if (AppConfig.ConfirmDelete)
            {
                string text = permanent ? "要永久删除 " + what + " 吗？\n\n此操作无法撤销。" : "要将 " + what + " 移到回收站吗？";
                if (!Msg.YesNo(text)) return;
            }
            var paths = items.Select(x => x.FullPath).ToArray();
            try
            {
                bool recycled = false;
                if (permanent) FsUtil.DeletePermanent(paths);
                else
                {
                    if (!Native.Recycle(paths))
                    {
                        if (Msg.YesNo("无法移到回收站（可能是网络位置或权限限制）。\n是否永久删除？"))
                            FsUtil.DeletePermanent(paths);
                    }
                    else recycled = true;
                }
                // 永久删除无法撤销，所以只有进了回收站的那次才记一条
                if (recycled) UndoStack.Push(new RecycleStep { Paths = new List<string>(paths) });
                RefreshAndNotify();
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "删除")); }
        }

        // 供诊断使用：按名称选中 / 清空选中 / 全选
        public void SelectByNameForTest(string name)
        {
            foreach (ListViewItem it in List.Items)
            {
                var fi = it.Tag as FileItem;
                if (fi != null && string.Equals(fi.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    it.Selected = true; it.Focused = true; it.EnsureVisible();
                    return;
                }
            }
        }

        public void ClearSelectionForTest() { List.SelectedItems.Clear(); }

        public void SelectAllForTest() { foreach (ListViewItem it in List.Items) it.Selected = true; }

        public void ShowPropertiesSelected()
        {
            var items = GetSelectedItems();
            string target = PropertiesTargetPath(out bool multi);
            if (!multi)
            {
                if (string.IsNullOrEmpty(target)) return;
                Shell.NativeProperties(FindForm(), target);
                return;
            }
            Msg.Info(BuildMultiPropertiesText());
        }

        // 属性该作用在谁身上：没选中＝当前文件夹，单选＝该项，多选＝空（用合计信息代替）
        public string PropertiesTargetPath(out bool multi)
        {
            multi = false;
            var items = GetSelectedItems();
            if (items.Count == 0) return _path;
            if (items.Count == 1) return items[0].FullPath;
            multi = true;
            return "";
        }

        public string BuildMultiPropertiesText()
        {
            var items = GetSelectedItems();
            bool computing;
            long total = SelectionTotal(out computing);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("已选择 " + items.Count + " 项");
            sb.AppendLine("合计大小：" + (computing ? "正在统计…" : Fmt.Size(total)));
            string dir = "";
            try { if (items.Count > 0) dir = Path.GetDirectoryName(items[0].FullPath.TrimEnd('\\')); } catch { }
            sb.AppendLine("所在位置：" + dir);
            int shown = 0;
            foreach (var it in items)
            {
                if (shown >= 6) { sb.AppendLine("…（其余 " + (items.Count - shown) + " 项未列出）"); break; }
                sb.AppendLine("  · " + it.Name);
                shown++;
            }
            sb.AppendLine();
            sb.AppendLine("提示：系统属性对话框只能显示单个对象，选中一项后按 Alt+Enter 可看完整属性。");
            return sb.ToString();
        }

        // ------------------------------------------------------------ drag/drop
        void OnItemDrag(object sender, ItemDragEventArgs e)
        {
            var paths = GetSelectedPaths();
            if (paths.Count == 0) return;
            var data = new DataObject(DataFormats.FileDrop, paths.ToArray());
            var effect = e.Button == MouseButtons.Right ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.Copy | DragDropEffects.Move;
            DoDragDrop(data, effect);
        }

        void OnDragEnter(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.None; return; }
            bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            bool shift = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            bool crossVolume = false;
            try
            {
                var arr = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (arr != null && arr.Length > 0 && !string.IsNullOrEmpty(_path))
                    crossVolume = !string.Equals(Path.GetPathRoot(arr[0]), Path.GetPathRoot(_path), StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            // 与参考实现一致：默认复制；按住 Shift 才是移动（Ctrl 也强制复制）
            if (shift) e.Effect = DragDropEffects.Move;
            else e.Effect = DragDropEffects.Copy;
        }

        void OnDragDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0) return;
            Point pt = List.PointToClient(new Point(e.X, e.Y));
            string dest = ResolveDropDirectory(pt);
            if (string.IsNullOrEmpty(dest)) return;
            bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            bool shift = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            // 参考实现（wjssdb-qt6）的做法：不按修饰键时给一次“复制到此处 / 移动到此处”的选择；
            // Ctrl 直接复制，Shift 直接移动。
            if (ctrl) { DoDrop(files, dest, false); return; }
            if (shift) { DoDrop(files, dest, true); return; }
            ShowDropMenu(files, dest, pt);
        }

        // 拖放落点所在的目录：落在文件夹上→该文件夹；落在文件上→文件所在目录；空白处→当前目录
        public string ResolveDropDirectory(Point clientPoint)
        {
            if (_path == ComputerPath) return null;
            if (ShellNamespace.IsShellPath(_path)) return null;
            ListViewItem target = List.GetItemAt(clientPoint.X, clientPoint.Y);
            string dest = _path;
            if (target != null)
            {
                var fi = target.Tag as FileItem;
                if (fi != null)
                {
                    if (fi.IsDir) dest = fi.FullPath;
                    else dest = Path.GetDirectoryName(fi.FullPath);
                }
            }
            if (string.IsNullOrEmpty(dest) || !Directory.Exists(dest)) dest = Directory.Exists(_path) ? _path : null;
            return dest;
        }

        void ShowDropMenu(string[] files, string dest, Point clientPoint)
        {
            string label = string.Equals(Path.GetFullPath(dest).TrimEnd('\\'), Path.GetFullPath(_path).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                ? "当前文件夹" : "“" + Path.GetFileName(dest.TrimEnd('\\')) + "”";
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("复制到" + label + "（默认）", null, delegate { DoDrop(files, dest, false); }));
            menu.Items.Add(new ToolStripMenuItem("移动到" + label, null, delegate { DoDrop(files, dest, true); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("取消", null, delegate { }));
            Theme.Apply(menu);
            menu.Closed += delegate
            {
                var m = menu;
                BeginInvoke(new Action(delegate { try { m.Dispose(); } catch { } }));
            };
            menu.Show(List, clientPoint);
        }

        // 自检入口（--pastetest）直接调用这里，保证测的就是真实落地逻辑
        public void HandleDrop(string[] files, Point clientPoint, DragDropEffects effect)
        {
            string dest = ResolveDropDirectory(clientPoint);
            if (string.IsNullOrEmpty(dest)) return;
            DoDrop(files, dest, effect == DragDropEffects.Move);
        }

        // 导航树里把文件拖到某个文件夹后调用：复制/移动都走本程序同一套落地逻辑
        public void DropToFolder(string[] files, string destFolder, bool move)
        {
            DoDrop(files, destFolder, move);
        }

        // 自检用：目录项总数 / 列表里已画出的行数（大目录分批填充时两者会短暂不同）
        public int TotalCount { get { return _items == null ? 0 : _items.Count; } }
        public int DisplayedCount { get { return List.Items.Count; } }
        public bool FillPending { get { return _fillItems != null && _fillTimer != null && _fillTimer.Enabled; } }

        // 拖到导航节点上松手：在鼠标位置给一次“复制到 / 移动到”的选择（与窗格内拖放一致）
        public void ShowDropChoiceAt(Point screenPoint, string[] files, string destFolder)
        {
            if (files == null || files.Length == 0) return;
            if (string.IsNullOrEmpty(destFolder) || !Directory.Exists(destFolder)) return;
            string label = "“" + Path.GetFileName(destFolder.TrimEnd('\\')) + "”";
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("复制到" + label + "（默认）", null, delegate { DoDrop(files, destFolder, false); }));
            menu.Items.Add(new ToolStripMenuItem("移动到" + label, null, delegate { DoDrop(files, destFolder, true); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("取消", null, delegate { }));
            Theme.Apply(menu);
            menu.Closed += delegate
            {
                var m = menu;
                if (IsHandleCreated) BeginInvoke(new Action(delegate { try { m.Dispose(); } catch { } }));
            };
            menu.Show(screenPoint);
        }

        // 程序自己做完文件操作后：刷新列表并通知外部（导航树等）立刻同步
        void RefreshAndNotify()
        {
            Refresh2();
            if (DirectoryChanged != null) DirectoryChanged(this);
        }

        void DoDrop(string[] files, string dest, bool move)
        {
            if (files == null || files.Length == 0) return;
            if (string.IsNullOrEmpty(dest) || !Directory.Exists(dest)) { Msg.Warn("拖放目标文件夹已不存在，请刷新后重试。"); return; }
            string destDir = Path.GetFullPath(dest).TrimEnd('\\');
            int selfDepth = 0;
            var sources = files.Where(delegate (string x)
            {
                if (string.IsNullOrEmpty(x)) return false;
                try
                {
                    string p = Path.GetFullPath(x).TrimEnd('\\');
                    // 丢掉“拖回自己原来所在文件夹”的项
                    if (string.Equals(Path.GetDirectoryName(p), destDir, StringComparison.OrdinalIgnoreCase)) return false;
                    // 丢掉“把文件夹拖进它自己或它的子目录”——不拦会无限嵌套
                    if (string.Equals(p, destDir, StringComparison.OrdinalIgnoreCase)
                        || destDir.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        selfDepth++;
                        return false;
                    }
                    return true;
                }
                catch { return false; }
            }).ToArray();
            if (selfDepth > 0)
            {
                // 目标在源文件夹内部：单独说清楚，不要和“已经在这里”混为一谈
                Msg.Warn("不能把文件夹放进它自己或它的子目录里，已跳过这些项目。");
            }
            if (sources.Length == 0)
            {
                if (selfDepth > 0) return;
                // 与“粘贴到同一目录”的说法保持一致，并明确提示一次，避免用户以为拖放没生效
                Msg.Info("这些项目已经在该文件夹里了，无需" + (move ? "移动" : "复制") + "。");
                if (StatusMessage != null) StatusMessage("这些项目已经在该文件夹里了");
                return;
            }
            if (StatusMessage != null)
                StatusMessage((move ? "正在移动到 " : "正在复制到 ") +
                    (string.Equals(destDir, Path.GetFullPath(_path).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                        ? "当前文件夹" : "“" + Path.GetFileName(destDir) + "”") + " …");
            FileOps.Transfer(this, sources, dest, move);
            RefreshAndNotify();
        }

        // ------------------------------------------------------------ context menu
        void OnListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                // 右键表头：选择显示哪些列
                if (List.View == View.Details && e.Y < 26)
                {
                    ShowColumnMenu(new Point(e.X, e.Y));
                    return;
                }
                var item = List.GetItemAt(e.X, e.Y);
                if (item != null && !item.Selected)
                {
                    List.SelectedItems.Clear();
                    item.Selected = true;
                    item.Focused = true;
                }
                ShowContextMenu(new Point(e.X, e.Y));
            }
        }

        void ShowContextMenu(Point pos)
        {
            ContextMenuStrip menu = BuildContextMenu();
            Theme.Apply(menu);
            menu.Show(List, pos);
        }

        // 键盘（Apps 键 / Shift+F10）呼出右键菜单：出现在当前选中项旁边；没有选中项时落在列表左上
        void ShowKeyboardContextMenu()
        {
            List.Focus();
            var it = List.FocusedItem;
            if (it == null && List.SelectedItems.Count > 0) it = List.SelectedItems[0];
            Point at;
            if (it != null)
            {
                int x = Math.Min(it.Bounds.Left + 24, Math.Max(8, List.ClientSize.Width - 40));
                int y = it.Bounds.Top + Math.Max(2, it.Bounds.Height / 2);
                at = new Point(x, y);
            }
            else at = new Point(24, 24);
            ShowContextMenu(at);
        }

        // 自检用：返回当前选择下的右键菜单文字（含“发送到”等子菜单），不弹出
        public string ContextMenuTextForTest()
        {
            ContextMenuStrip menu = BuildContextMenu();
            var sb = new System.Text.StringBuilder();
            foreach (ToolStripItem it in menu.Items)
            {
                if (it is ToolStripSeparator) continue;
                var mi = it as ToolStripMenuItem;
                if (mi != null && mi.DropDownItems.Count > 0)
                {
                    var subs = new List<string>();
                    foreach (ToolStripItem s in mi.DropDownItems)
                    {
                        if (s is ToolStripSeparator) continue;
                        subs.Add(s.Text);
                    }
                    sb.Append(mi.Text + "[" + string.Join("/", subs.ToArray()) + "] ");
                }
                else sb.Append(it.Text + " ");
            }
            return sb.ToString().Trim();
        }

        ContextMenuStrip BuildContextMenu()
        {
            var items = GetSelectedItems();
            var menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Font = new Font("Microsoft YaHei UI", 9f);

            if (items.Count == 0)
            {
                AddMenuItem(menu, UndoStack.CanUndo ? "撤销 " + UndoStack.TopText : "撤销", delegate
                {
                    var f = FindForm() as MainForm;
                    if (f != null) f.DoUndoFromPane();
                }, UndoStack.CanUndo, false, "Ctrl+Z");
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "刷新", delegate { Refresh2(); });
                AddMenuItem(menu, "粘贴", delegate { Paste(); }, ClipboardFiles.HasFiles);
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "新建文件夹", delegate { CreateFolder(); });
                AddMenuItem(menu, "新建文件", delegate { CreateFile(); });
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "在此打开终端 (CMD)", delegate { OpenTerminal(_path); });
                AddMenuItem(menu, "在此打开 PowerShell", delegate { Shell.OpenPowerShell(_path); });
                AddMenuItem(menu, "打开回收站", delegate { Shell.OpenRecycleBin(); });
                AddMenuItem(menu, "选择列...", delegate { ShowColumnMenu(new Point(20, 26)); });
                AddMenuItem(menu, "属性", delegate { Shell.NativeProperties(FindForm(), _path); });
            }
            else
            {
                AddMenuItem(menu, "打开", delegate { OpenSelected(); }, true, true);
                AddMenuItem(menu, "打开方式...", delegate { foreach (var f in items) Shell.OpenWith(f.FullPath); });
                AddMenuItem(menu, "用记事本打开", delegate { Shell.Notepad(items[0].FullPath); }, items.Count == 1 && !items[0].IsDir);
                AddMenuItem(menu, "预览", delegate { if (PreviewRequested != null) PreviewRequested(items[0].FullPath); }, items.Count == 1);
                if (items.Count == 1 && items[0].IsDir)
                {
                    AddMenuItem(menu, "在此打开 CMD", delegate { Shell.OpenCmd(items[0].FullPath); });
                    AddMenuItem(menu, "在此打开 PowerShell", delegate { Shell.OpenPowerShell(items[0].FullPath); });
                }
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "剪切", delegate { CopySelected(true); }, true, false, "Ctrl+X");
                AddMenuItem(menu, "复制", delegate { CopySelected(false); }, true, false, "Ctrl+C");
                AddMenuItem(menu, "粘贴", delegate { Paste(); }, ClipboardFiles.HasFiles, false, "Ctrl+V");
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "删除", delegate { DeleteSelected(false); }, true, false, "Delete");
                AddMenuItem(menu, "永久删除", delegate { DeleteSelected(true); }, true, false, "Shift+Delete");
                AddMenuItem(menu, "重命名", delegate { BeginRename(); }, items.Count == 1, false, "F2");
                menu.Items.Add(new ToolStripSeparator());

                var newMenu = new ToolStripMenuItem("新建");
                newMenu.DropDownItems.Add("文件夹", null, delegate { CreateFolder(); });
                newMenu.DropDownItems.Add("文件", null, delegate { CreateFile(); });
                menu.Items.Add(newMenu);

                AddMenuItem(menu, "压缩为 ZIP...", delegate { Dialogs.Compress(this, items.Select(x => x.FullPath).ToArray()); });
                bool canExtract = items.Count == 1 && IsArchive(items[0].FullPath);
                AddMenuItem(menu, "解压到...", delegate { Dialogs.Extract(this, items[0].FullPath); }, canExtract);
                menu.Items.Add(new ToolStripSeparator());

                AddMenuItem(menu, "文件校验 (MD5/SHA)", delegate { Dialogs.HashFiles(this, items.Select(x => x.FullPath).ToArray()); });
                AddMenuItem(menu, "对比选中文件", delegate
                {
                    var paths = items.Select(x => x.FullPath).ToList();
                    if (CompareRequested != null) CompareRequested(paths);
                }, items.Count >= 2);
                AddMenuItem(menu, "AI 分析选中内容", delegate
                {
                    var paths = items.Select(x => x.FullPath).ToList();
                    if (AiRequested != null) AiRequested(paths);
                }, items.Any(x => !x.IsDir));
                menu.Items.Add(new ToolStripSeparator());

                var sendTo = new ToolStripMenuItem("发送到");
                var toDesktop = new ToolStripMenuItem("桌面快捷方式", null, delegate
                {
                    int ok = 0;
                    Exception last = null;
                    foreach (var it in items)
                    {
                        try { Shell.DesktopShortcut(it.FullPath); ok++; }
                        catch (Exception ex) { last = ex; }
                    }
                    if (ok > 0 && StatusMessage != null) StatusMessage("已在桌面创建 " + ok + " 个快捷方式");
                    if (last != null) Msg.Error(Msg.Friendly(last, "创建桌面快捷方式"));
                });
                sendTo.DropDownItems.Add(toDesktop);
                sendTo.DropDownItems.Add("另一窗格", null, delegate
                {
                    var other = FindOtherPane();
                    if (other != null && other.CurrentPath != ComputerPath)
                    {
                        FileOps.Transfer(this, items.Select(x => x.FullPath).ToArray(), other.CurrentPath, false);
                        other.Refresh2();
                    }
                });
                foreach (string fav in AppConfig.Favorites)
                    sendTo.DropDownItems.Add(fav, null, delegate { FileOps.Transfer(this, items.Select(x => x.FullPath).ToArray(), fav, false); });
                menu.Items.Add(sendTo);

                // 固定到“开始”：放一个开始菜单快捷方式（Win11 已无“一键固定”动词，系统右键项也被移除）
                AddMenuItem(menu, "固定到“开始”", delegate { Shell.PinToStart(FindForm(), items[0].FullPath); }, items.Count == 1);

                AddMenuItem(menu, "复制路径", delegate { Shell.CopyText(string.Join("\r\n", items.Select(x => x.FullPath))); });
                AddMenuItem(menu, "复制文件名", delegate { Shell.CopyText(string.Join("\r\n", items.Select(x => x.Name))); });
                menu.Items.Add(new ToolStripSeparator());
                AddMenuItem(menu, "复制到文件夹...", delegate { CopyToFolder(false); });
                AddMenuItem(menu, "移动到文件夹...", delegate { CopyToFolder(true); });
                // 选中的是 U 盘根时，给一个“弹出”，省得再去任务栏找
                bool singleDriveRoot = items.Count == 1 && items[0].IsDir && IsDriveRoot(items[0].FullPath);
                if (singleDriveRoot && DriveEject.IsRemovable(items[0].FullPath))
                    AddMenuItem(menu, "弹出此磁盘", delegate { EjectDrive(items[0].FullPath); });
                AddMenuItem(menu, "解除文件占用...", delegate { UnlockSelected(); }, items.Any(x => !x.IsDir));
                menu.Items.Add(new ToolStripSeparator());
                var locate = new ToolStripMenuItem("打开所在的位置");
                locate.DropDownItems.Add("在此窗格中定位", null, delegate { RevealSelected(); });
                locate.DropDownItems.Add("在资源管理器中显示", null, delegate { Shell.RevealInExplorer(items[0].FullPath); });
                menu.Items.Add(locate);
                AddMenuItem(menu, "属性", delegate { ShowPropertiesSelected(); }, true, false, "Alt+Enter");
            }
            return menu;
        }

        // 这个路径是不是磁盘根（"E:\"）
        static bool IsDriveRoot(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                string full = Path.GetFullPath(path).TrimEnd('\\');
                string root = Path.GetPathRoot(full);
                return !string.IsNullOrEmpty(root)
                       && string.Equals(root.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)
                       && root.Length >= 2 && root[1] == ':';
            }
            catch { return false; }
        }

        // 弹出 U 盘 / 移动介质，成功后把窗格从该盘挪开并同步导航
        void EjectDrive(string root)
        {
            string letter = root.TrimEnd('\\');
            string msg;
            if (!DriveEject.IsRemovable(root))
            {
                DriveEject.Eject(root, out msg);
                Msg.Warn(msg);
                return;
            }
            if (!Msg.YesNo("确定弹出 " + letter + " 吗？\n\n弹出前请先关掉正在使用这个盘的程序（播放器、编辑器、其他资源管理器窗口）。")) return;
            // 即时反馈：弹出期间界面会停不到一秒，写一句免得像“没反应”
            if (StatusMessage != null) StatusMessage("正在弹出 " + letter + " …");
            Application.DoEvents();
            bool ok = DriveEject.Eject(root, out msg);
            if (ok)
            {
                Log.Info("[磁盘] " + msg.Replace("\r\n", " "));
                if (StatusMessage != null) StatusMessage("已弹出 " + letter + "（可以安全拔出了）");
                // 还停在这个盘里就退到“此电脑”，否则一刷新就是一片空白
                try
                {
                    if (!string.IsNullOrEmpty(_path) && _path.StartsWith(letter, StringComparison.OrdinalIgnoreCase)
                        && (_path.Length == letter.Length || _path[letter.Length] == '\\'))
                        Navigate(ComputerPath);
                }
                catch { }
                RefreshAndNotify();
                var form = FindForm() as MainForm;
                if (form != null) form.AfterDriveEjected();
                Msg.Info(msg);
            }
            else
            {
                Log.Warn("[磁盘] 弹出失败：" + msg.Replace("\r\n", " "));
                if (StatusMessage != null) StatusMessage("弹出 " + letter + " 失败，原因见提示");
                Msg.Error(msg);
            }
        }

        // shell 命名空间条目（CLSID 路径）交给资源管理器打开
        static void OpenViaExplorer(string path)
        {
            try
            {
                bool raw = path.StartsWith("::{", StringComparison.Ordinal) || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
                System.Diagnostics.Process.Start("explorer.exe", raw ? path : "\"" + path + "\"");
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开")); }
        }

        // 打开选中项所在的位置（文件 → 父目录并选中该文件；文件夹 → 父目录并选中该文件夹）
        public void RevealSelected()
        {
            var items = GetSelectedItems();
            if (items.Count == 0) return;
            string target = items[0].FullPath;
            string dir = Path.GetDirectoryName(target.TrimEnd('\\'));
            if (string.IsNullOrEmpty(dir)) return;
            Navigate(dir);
            SelectPath(target);
        }

        // 复制/移动到指定文件夹（文件管理器经典操作）
        void CopyToFolder(bool move)
        {
            var items = GetSelectedItems();
            if (items.Count == 0) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = move ? "移动到哪个文件夹？" : "复制到哪个文件夹？";
                dlg.ShowNewFolderButton = true;
                var other = FindOtherPane();
                if (other != null && Directory.Exists(other.CurrentPath)) dlg.SelectedPath = other.CurrentPath;
                else if (Directory.Exists(_path)) dlg.SelectedPath = _path;
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                string dest = dlg.SelectedPath;
                if (string.IsNullOrEmpty(dest)) return;
                FileOps.Transfer(FindForm(), items.Select(x => x.FullPath).ToArray(), dest, move);
                RefreshAndNotify();
            }
        }

        // 查看/解除占用
        void UnlockSelected()
        {
            var items = GetSelectedItems().Where(x => !x.IsDir).Select(x => x.FullPath).ToArray();
            if (items.Length == 0) { Msg.Info("请先选中文件。"); return; }
            using (var dlg = new FileLockDialog(items)) dlg.ShowDialog(FindForm());
            Refresh2();
        }

        FilePane FindOtherPane()
        {
            var form = FindForm() as MainForm;
            if (form == null) return null;
            return _isLeft ? form.RightPane : form.LeftPane;
        }

        static void AddMenuItem(ContextMenuStrip menu, string text, EventHandler handler)
        {
            AddMenuItem(menu, text, handler, true);
        }

        static void AddMenuItem(ContextMenuStrip menu, string text, EventHandler handler, bool enabled)
        {
            AddMenuItem(menu, text, handler, enabled, false, null);
        }

        static void AddMenuItem(ContextMenuStrip menu, string text, EventHandler handler, bool enabled, bool bold)
        {
            AddMenuItem(menu, text, handler, enabled, bold, null);
        }

        static void AddMenuItem(ContextMenuStrip menu, string text, EventHandler handler, bool enabled, bool bold, string shortcut)
        {
            var mi = new ToolStripMenuItem(text);
            mi.Enabled = enabled;
            if (handler != null) mi.Click += handler;
            if (bold) mi.Font = new Font(mi.Font, FontStyle.Bold);
            if (!string.IsNullOrEmpty(shortcut)) mi.ShortcutKeyDisplayString = shortcut;
            menu.Items.Add(mi);
        }

        public static bool IsArchive(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".zip" || ext == ".7z" || ext == ".rar" || ext == ".tar" || ext == ".gz" || ext == ".bz2" || ext == ".xz" || ext == ".iso";
        }

        public static void OpenTerminal(string path)
        {
            try { ProcessStartInfoHelper.Start("cmd.exe", "/k cd /d \"" + path + "\"", path); }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "打开终端")); }
        }
    }

    public class DriveEntry
    {
        public string Text;
        public string Root;
        public override string ToString() { return Text; }
    }

    public static class ProcessStartInfoHelper
    {
        public static void Start(string file, string args, string workDir)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(file, args);
            psi.UseShellExecute = true;
            if (!string.IsNullOrEmpty(workDir)) psi.WorkingDirectory = workDir;
            System.Diagnostics.Process.Start(psi);
        }
    }
}
