using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AfmEst
{
    public class MainForm : Form
    {
        public FilePane LeftPane;
        public FilePane RightPane;
        public FilePane ActivePane;
        public string StartPath;
        public string LeftStartPath;   // --left <路径>：启动时左窗格进入该目录（截图/回归用）
        public string RightStartPath;  // --right <路径>：启动时右窗格进入该目录
        public string TabToShow;
        public string PreviewPath;
        public string SelectAfterShow;   // --select <路径>：启动后选中该项（截图/演示用）
        public string NavMenuFor;        // --navmenu <节点名>：启动后弹出该导航节点的右键菜单
        public string AskText;
        public string DialogToShow;
        public List<string> DiffPaths;
        public string ToggleAfterShow;   // 诊断用：panel / pane
        public string XferSource;        // --xfer <源> <目标目录> [--move]：启动后跑一次复制/移动
        public string XferDest;
        public bool XferMove;
        public string NavSyncPath;     // --navsync <路径>：诊断导航定位
        public string FileMenuPath;    // --filemenu <路径>：打印右键菜单项（验证“发送到/固定到开始”）
        public string LiveSyncPath;    // --livesync <目录>：验证外部改动后窗格与导航自动刷新
        public string AiUiQuestion;    // --ai-ui <问题>：在真实界面里提问，验证能否看到回答
        public string PasteTestPath;   // --pastetest <目录>：验证“粘贴/拖放到选中文件夹”是否真的落到该文件夹
        public string AuditTestPath;   // --audittest <目录>：逻辑一致性自检（自身复制/同名跳过/递归防护/解压默认目录/拖回原处提示）
        public string XferAuto;      // --auto skip/replace/keepboth：诊断时不弹冲突框

        SplitContainer _rootSplit;
        SplitContainer _navSplit;
        SplitContainer _panesSplit;
        TreeView _tree;
        TreeNode _lastNavNode;           // 上一次点击的导航节点（用于“再点一次折叠”）
        ImageList _treeIcons;
        Theme.SideTabHost _tabs;
        Theme.SideTabPage _tabPreview, _tabSearch, _tabDiff, _tabAi, _tabSystem, _tabTools;
        PreviewPanel _preview;
        SearchPanel _search;
        DiffPanel _diff;
        AiPanel _ai;
        SystemInfoPanel _system;
        ToolsPanel _tools;

        StatusStrip _status;
        ToolStripStatusLabel _lblPath, _lblSel, _lblCpu, _lblMem, _lblDisk, _lblClock;
        ToolStrip _toolbar;
        Timer _timer, _previewTimer;
        string _pendingPreview;
        bool _navVisible = true;

        public MainForm()
        {
            Text = "AFM-EST 文件管理器";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(980, 620);
            Size = new Size(AppConfig.WinW > 800 ? AppConfig.WinW : 1360, AppConfig.WinH > 520 ? AppConfig.WinH : 820);
            if (AppConfig.WinX > -10000 && AppConfig.WinY > -10000 && AppConfig.WinX != -1)
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(AppConfig.WinX, AppConfig.WinY);
            }
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;
            Icon = LoadAppIcon();

            BuildUi();
            Theme.Set(AppConfig.Theme);
            Theme.Apply(this);
            ApplyThemeToAll();

            Load += OnLoaded;
            FormClosing += OnClosing;
            // 从别的程序（资源管理器、下载工具…）切回来时，自动把两个窗格刷成最新内容
            Activated += delegate { OnFormActivated(); };
        }

        bool _uiReady;

        void OnFormActivated()
        {
            if (!_uiReady || IsDisposed) return;
            RefreshAllVisible();
        }

        // 保留选中项与滚动位置刷新两侧窗格，并同步导航树里对应节点的子目录
        public void RefreshAllVisible()
        {
            try
            {
                LeftPane.RefreshKeepView();
                RightPane.RefreshKeepView();
                RefreshNavNode(LeftPane.CurrentPath);
                RefreshNavNode(RightPane.CurrentPath);
                UpdateStatus();
            }
            catch (Exception ex) { Log.Warn("激活后刷新失败: " + ex.Message); }
        }

        void RefreshNavNode(string path)
        {
            if (_tree == null || string.IsNullOrEmpty(path)) return;
            if (path == FilePane.ComputerPath || ShellNamespace.IsShellPath(path)) return;
            TreeNode node = FindNodeByTag(path);
            if (node == null)
            {
                // 深层目录一般没有自己的节点：退而刷新最近的祖先节点（例如所在盘符）
                string probe = path;
                for (int i = 0; i < 12 && node == null; i++)
                {
                    probe = FsUtil.Parent(probe);
                    if (string.IsNullOrEmpty(probe)) break;
                    node = FindNodeByTag(probe);
                }
            }
            if (node == null || !node.IsExpanded) return;
            try
            {
                FillDriveNode(node);
                node.Expand();
                SyncNavSelection();
            }
            catch (Exception ex) { Log.Warn("刷新导航节点失败: " + ex.Message); }
        }

        static Icon LoadAppIcon()
        {
            try
            {
                string ico = Path.Combine(AppPaths.ExeDir, "AFM-EST.ico");
                if (File.Exists(ico)) return new Icon(ico);
            }
            catch { }
            return SystemIcons.Application;
        }

        void BuildUi()
        {
            var menu = BuildMenu();
            _toolbar = BuildToolbar();
            _status = BuildStatus();

            _tabs = new Theme.SideTabHost();
            _tabs.Dock = DockStyle.Fill;

            _preview = new PreviewPanel();
            _preview.Dock = DockStyle.Fill;
            _tabPreview = _tabs.AddPage("预览", _preview);

            _search = new SearchPanel();
            _search.Dock = DockStyle.Fill;
            _search.RevealRequested += delegate (string path) { RevealPath(path); };
            _tabSearch = _tabs.AddPage("搜索", _search);

            _diff = new DiffPanel();
            _diff.Dock = DockStyle.Fill;
            _tabDiff = _tabs.AddPage("对比", _diff);

            _ai = new AiPanel();
            _ai.Dock = DockStyle.Fill;
            _ai.StatusChanged += delegate (string s) { _lblPath.Text = s; };
            _tabAi = _tabs.AddPage("AI 对话", _ai);

            _system = new SystemInfoPanel();
            _system.Dock = DockStyle.Fill;
            _tabSystem = _tabs.AddPage("系统", _system);

            _tools = new ToolsPanel();
            _tools.Dock = DockStyle.Fill;
            _tools.StatusChanged += delegate (string s) { _lblPath.Text = s; };
            _tabTools = _tabs.AddPage("工具", _tools);
            _tabs.FilesDropped += OnPanelFilesDropped;

            _treeIcons = new ImageList();
            _treeIcons.ColorDepth = ColorDepth.Depth32Bit;
            _treeIcons.ImageSize = new Size(16, 16);
            _treeIcons.TransparentColor = Color.Transparent;

            _tree = new TreeView();
            _tree.Dock = DockStyle.Fill;
            _tree.HideSelection = false;
            _tree.ShowLines = false;
            _tree.FullRowSelect = true;
            _tree.ShowPlusMinus = true;
            _tree.BorderStyle = BorderStyle.None;
            _tree.ImageList = _treeIcons;
            _tree.ItemHeight = 24;
            _tree.ShowRootLines = false;
            _tree.NodeMouseClick += OnTreeClick;
            _tree.NodeMouseDoubleClick += OnTreeDoubleClick;
            _tree.AfterExpand += OnTreeExpand;
            _tree.KeyDown += OnTreeKeyDown;

            var navHeader = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 8, 6, 2) };
            var navTitle = new Label { Text = "导航", Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            navHeader.Controls.Add(navTitle);
            var navPanel = new Panel { Dock = DockStyle.Fill };
            navPanel.Controls.Add(_tree);
            navPanel.Controls.Add(navHeader);

            LeftPane = new FilePane(true);
            RightPane = new FilePane(false);
            LeftPane.Dock = DockStyle.Fill;
            RightPane.Dock = DockStyle.Fill;
            WirePane(LeftPane);
            WirePane(RightPane);

            _panesSplit = new SplitContainer();
            _panesSplit.Dock = DockStyle.Fill;
            _panesSplit.Orientation = Orientation.Vertical;
            _panesSplit.Panel1.Controls.Add(LeftPane);
            _panesSplit.Panel2.Controls.Add(RightPane);

            _navSplit = new SplitContainer();
            _navSplit.Dock = DockStyle.Fill;
            _navSplit.Orientation = Orientation.Vertical;
            _navSplit.FixedPanel = FixedPanel.Panel1;
            _navSplit.Panel1.Controls.Add(navPanel);
            _navSplit.Panel2.Controls.Add(_panesSplit);

            _rootSplit = new SplitContainer();
            _rootSplit.Dock = DockStyle.Fill;
            _rootSplit.Orientation = Orientation.Vertical;
            _rootSplit.FixedPanel = FixedPanel.Panel2;
            _rootSplit.Panel1.Controls.Add(_navSplit);
            _rootSplit.Panel2.Controls.Add(_tabs);

            Controls.Add(_rootSplit);
            Controls.Add(_toolbar);
            Controls.Add(_status);
            Controls.Add(menu);
            MainMenuStrip = menu;

            _timer = new Timer { Interval = 1000 };
            _timer.Tick += delegate { Tick(); };
            _timer.Start();

            _previewTimer = new Timer { Interval = 220 };
            _previewTimer.Tick += delegate
            {
                _previewTimer.Stop();
                if (_pendingPreview != null)
                {
                    string p = _pendingPreview;
                    _pendingPreview = null;
                    _preview.ShowPath(p);
                }
            };

            ActivePane = LeftPane;
        }

        void WirePane(FilePane pane)
        {
            pane.PaneActivated += delegate (FilePane p)
            {
                ActivePane = p;
                LeftPane.SetActive(p == LeftPane);
                RightPane.SetActive(p == RightPane);
                UpdateStatus();
                SyncNavSelection();
                UpdateMenuChecks();
            };
            pane.SelectionInfoChanged += delegate (FilePane p)
            {
                if (p == ActivePane)
                {
                    UpdateStatus();
                    SchedulePreview();
                }
            };
            pane.PathChanged += delegate (FilePane p)
            {
                // 正在操作的那个窗格变了路径，导航就跟着定位（点另一侧窗格的工具栏也先把该窗格激活）
                if (p == ActivePane || p.ContainsFocus) { UpdateStatus(); SyncNavSelection(); }
                if (p == LeftPane) AppConfig.LeftPath = p.CurrentPath;
                if (p == RightPane) AppConfig.RightPath = p.CurrentPath;
            };
            pane.PreviewRequested += delegate (string path)
            {
                ShowToolPanel(_tabPreview);
                _preview.ShowPath(path);
            };
            pane.CompareRequested += delegate (List<string> paths)
            {
                ShowToolPanel(_tabDiff);
                _diff.SetFiles(paths);
            };
            pane.AiRequested += delegate (List<string> paths)
            {
                ShowToolPanel(_tabAi);
                _ai.AttachFiles(paths);
            };
            pane.StatusMessage += delegate (string msg)
            {
                _lblSel.Text = msg;
            };
            // 当前目录被外部改动（资源管理器增删改名）时，同步刷新导航树里对应的节点
            pane.DirectoryChanged += delegate (FilePane p)
            {
                RefreshNavNode(p.CurrentPath);
                if (p == ActivePane) UpdateStatus();
            };
            pane.ColumnVisibilityChanged += delegate (FilePane p)
            {
                // 列显隐按窗格分别落盘，立即保存，避免异常退出丢设置
                AppConfig.VisibleLeft = LeftPane.ColumnVisibleState;
                AppConfig.VisibleRight = RightPane.ColumnVisibleState;
                AppConfig.Save();
            };
        }

        // ------------------------------------------------------------ menus
        MenuStrip BuildMenu()
        {
            var menu = new MenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9f);

            var file = new ToolStripMenuItem("文件(&F)");
            file.DropDownItems.Add(MenuItem("新建文件夹", "Ctrl+Shift+N", delegate { ActivePane.CreateFolder(); }));
            file.DropDownItems.Add(MenuItem("新建文件", "", delegate { ActivePane.CreateFile(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(MenuItem("打开", "Enter", delegate { ActivePane.OpenSelected(); }));
            file.DropDownItems.Add(MenuItem("打开方式...", "", delegate
            {
                foreach (var p in ActivePane.GetSelectedPaths()) Shell.OpenWith(p);
            }));
            file.DropDownItems.Add(MenuItem("在资源管理器中显示", "", delegate
            {
                var p = ActivePane.FocusedPath();
                if (p != null) Shell.RevealInExplorer(p);
            }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(MenuItem("属性", "Alt+Enter", delegate { ActivePane.ShowPropertiesSelected(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(MenuItem("退出", "Alt+F4", delegate { Close(); }));

            var edit = new ToolStripMenuItem("编辑(&E)");
            edit.DropDownItems.Add(MenuItem("剪切", "Ctrl+X", delegate { ActivePane.CopySelected(true); }));
            edit.DropDownItems.Add(MenuItem("复制", "Ctrl+C", delegate { ActivePane.CopySelected(false); }));
            edit.DropDownItems.Add(MenuItem("粘贴", "Ctrl+V", delegate { ActivePane.Paste(); }));
            edit.DropDownItems.Add(new ToolStripSeparator());
            edit.DropDownItems.Add(MenuItem("删除到回收站", "Delete", delegate { ActivePane.DeleteSelected(false); }));
            edit.DropDownItems.Add(MenuItem("永久删除", "Shift+Delete", delegate { ActivePane.DeleteSelected(true); }));
            edit.DropDownItems.Add(MenuItem("重命名", "F2", delegate { ActivePane.BeginRename(); }));
            edit.DropDownItems.Add(new ToolStripSeparator());
            edit.DropDownItems.Add(MenuItem("全选", "Ctrl+A", delegate { ActivePane.List.Select(); SelectAll(ActivePane); }));
            edit.DropDownItems.Add(MenuItem("反向选择", "Ctrl+I", delegate { InvertSelection(ActivePane); }));

            var view = new ToolStripMenuItem("查看(&V)");
            var vm = new ToolStripMenuItem("视图模式");
            vm.DropDownItems.Add(MenuItem("大图标", "Ctrl+Shift+1", delegate { SetView("large"); }));
            vm.DropDownItems.Add(MenuItem("详细信息", "Ctrl+Shift+2", delegate { SetView("details"); }));
            vm.DropDownItems.Add(MenuItem("列表", "Ctrl+Shift+3", delegate { SetView("list"); }));
            vm.DropDownItems.Add(MenuItem("缩略图", "Ctrl+Shift+4", delegate { SetView("thumb"); }));
            vm.DropDownItems.Add(MenuItem("平铺", "Ctrl+Shift+5", delegate { SetView("tile"); }));
            view.DropDownItems.Add(vm);

            var gm = new ToolStripMenuItem("分组");
            gm.DropDownItems.Add(MenuItem("无分组", "", delegate { SetGroup("none"); }));
            gm.DropDownItems.Add(MenuItem("按类型", "", delegate { SetGroup("type"); }));
            gm.DropDownItems.Add(MenuItem("按修改日期", "", delegate { SetGroup("date"); }));
            gm.DropDownItems.Add(MenuItem("按大小", "", delegate { SetGroup("size"); }));
            view.DropDownItems.Add(gm);

            view.DropDownItems.Add(new ToolStripSeparator());
            var showHidden = new ToolStripMenuItem("显示隐藏文件");
            showHidden.ShortcutKeys = Keys.Control | Keys.H;
            showHidden.Click += delegate
            {
                AppConfig.ShowHidden = !AppConfig.ShowHidden;
                LeftPane.Refresh2();
                RightPane.Refresh2();
                UpdateMenuChecks();
            };
            view.DropDownItems.Add(showHidden);

            var nav = new ToolStripMenuItem("显示导航窗格");
            nav.Click += delegate { ToggleNav(); UpdateMenuChecks(); };
            view.DropDownItems.Add(nav);

            var second = new ToolStripMenuItem("显示第二窗格");
            second.ShortcutKeys = Keys.Control | Keys.D2;
            second.Click += delegate { ToggleSecondPane(); UpdateMenuChecks(); };
            view.DropDownItems.Add(second);

            var fp = new ToolStripMenuItem("显示功能面板");
            fp.ShortcutKeys = Keys.Control | Keys.D3;
            fp.Click += delegate { ToggleFunctionPanel(); UpdateMenuChecks(); };
            view.DropDownItems.Add(fp);

            view.DropDownItems.Add(new ToolStripSeparator());
            view.DropDownItems.Add(MenuItem("刷新", "F5", delegate { RefreshAllVisible(); }));

            var theme = new ToolStripMenuItem("主题");
            theme.DropDownItems.Add(MenuItem("浅色（Explorer 风格）", "", delegate { ChangeTheme("light"); }));
            theme.DropDownItems.Add(MenuItem("深色", "", delegate { ChangeTheme("dark"); }));
            view.DropDownItems.Add(theme);

            var viewModeMenu = vm;
            var groupMenu = gm;
            viewModeMenu.Name = "viewModeMenu";
            groupMenu.Name = "groupMenu";
            _viewMenu = viewModeMenu;
            _groupMenu = groupMenu;
            _showHiddenItem = showHidden;
            _navItem = nav;
            _panelItem = fp;
            _secondPaneItem = second;

            var tools = new ToolStripMenuItem("工具(&T)");
            tools.DropDownItems.Add(MenuItem("批量重命名", "", delegate { OpenTools("rename"); }));
            tools.DropDownItems.Add(MenuItem("文件编码转换", "", delegate { OpenTools("encoding"); }));
            tools.DropDownItems.Add(MenuItem("图片格式转换", "", delegate { OpenTools("image"); }));
            tools.DropDownItems.Add(MenuItem("文件校验", "", delegate { OpenTools("hash"); }));
            tools.DropDownItems.Add(MenuItem("文件合并 / 分割", "", delegate { OpenTools("merge"); }));
            tools.DropDownItems.Add(new ToolStripSeparator());
            tools.DropDownItems.Add(MenuItem("压缩为 ZIP...", "", delegate
            {
                var paths = ActivePane.GetSelectedPaths();
                if (paths.Count == 0) { Msg.Info("请先选择要压缩的文件或文件夹。"); return; }
                Dialogs.Compress(this, paths.ToArray());
                ActivePane.Refresh2();
            }));
            tools.DropDownItems.Add(MenuItem("解压...", "", delegate
            {
                var p = ActivePane.FocusedPath();
                if (p == null || !FilePane.IsArchive(p)) { Msg.Info("请选择一个压缩文件（ZIP / 7Z / RAR 等）。"); return; }
                Dialogs.Extract(this, p);
                ActivePane.Refresh2();
            }));
            tools.DropDownItems.Add(MenuItem("计算哈希...", "", delegate
            {
                var paths = ActivePane.GetSelectedPaths();
                if (paths.Count == 0) { Msg.Info("请先选择文件。"); return; }
                Dialogs.HashFiles(this, paths.ToArray());
            }));
            tools.DropDownItems.Add(new ToolStripSeparator());
            tools.DropDownItems.Add(MenuItem("设置...", "", delegate
            {
                using (var dlg = new SettingsDialog()) dlg.ShowDialog(this);
            }));

            var ai = new ToolStripMenuItem("AI(&A)");
            ai.DropDownItems.Add(MenuItem("AI 配置与模型管理...", "", delegate
            {
                using (var dlg = new AiSettingsDialog()) dlg.ShowDialog(this);
                _ai.ReloadModelList();
            }));
            ai.DropDownItems.Add(MenuItem("用 AI 分析选中文件", "", delegate
            {
                var paths = ActivePane.GetSelectedPaths().Where(p => File.Exists(p)).ToList();
                if (paths.Count == 0) { Msg.Info("请先选择要分析的文件。"); return; }
                ShowToolPanel(_tabAi);
                _ai.AttachFiles(paths);
                _ai.FocusInput();
            }));
            ai.DropDownItems.Add(MenuItem("用 AI 对比选中文件", "", delegate
            {
                var paths = ActivePane.GetSelectedPaths().Where(p => File.Exists(p)).ToList();
                if (paths.Count < 2) { Msg.Info("请选择至少两个文件。"); return; }
                ShowToolPanel(_tabAi);
                _ai.AttachFiles(paths);
                _ai.RunTemplate("compare");
            }));
            ai.DropDownItems.Add(new ToolStripSeparator());
            ai.DropDownItems.Add(MenuItem("打开 AI 对话", "", delegate { ShowToolPanel(_tabAi); }));
            ai.DropDownItems.Add(MenuItem("检查模型连接", "", delegate { _ai.CheckConnection(); }));

            var sys = new ToolStripMenuItem("系统(&S)");
            sys.DropDownItems.Add(MenuItem("系统信息面板", "", delegate { ShowToolPanel(_tabSystem); _system.Refresh(); }));
            sys.DropDownItems.Add(MenuItem("打开终端", "", delegate { FilePane.OpenTerminal(ActivePane.CurrentPath); }));
            sys.DropDownItems.Add(MenuItem("打开数据目录", "", delegate { Shell.Open(AppPaths.DataDir); }));
            sys.DropDownItems.Add(new ToolStripSeparator());
            sys.DropDownItems.Add(MenuItem("复制系统摘要", "", delegate { Shell.CopyText(_system.GetSummaryText()); }));

            var help = new ToolStripMenuItem("帮助(&H)");
            help.DropDownItems.Add(MenuItem("操作说明", "F1", delegate { using (var dlg = new HelpForm()) dlg.ShowDialog(this); }));
            help.DropDownItems.Add(MenuItem("关于", "", delegate { using (var dlg = new AboutForm()) dlg.ShowDialog(this); }));

            menu.Items.AddRange(new ToolStripItem[] { file, edit, view, tools, ai, sys, help });
            return menu;
        }

        ToolStripMenuItem _viewMenu, _groupMenu;
        ToolStripMenuItem _showHiddenItem, _navItem, _panelItem, _secondPaneItem;

        static ToolStripMenuItem MenuItem(string text, string shortcut, EventHandler handler)
        {
            var item = new ToolStripMenuItem(text);
            if (!string.IsNullOrEmpty(shortcut)) item.ShortcutKeyDisplayString = shortcut;
            if (handler != null) item.Click += handler;
            return item;
        }

        ToolStrip BuildToolbar()
        {
            var tb = new ToolStrip();
            tb.Dock = DockStyle.Top;
            tb.GripStyle = ToolStripGripStyle.Hidden;
            tb.AutoSize = false;
            tb.Height = 42;
            tb.ImageScalingSize = new Size(18, 18);
            tb.Padding = new Padding(6, 2, 6, 2);

            tb.Items.Add(ToolButton("\uE8C8", "复制", "复制 (Ctrl+C)", delegate { ActivePane.CopySelected(false); }));
            tb.Items.Add(ToolButton("\uE8C6", "剪切", "剪切 (Ctrl+X)", delegate { ActivePane.CopySelected(true); }));
            tb.Items.Add(ToolButton("\uE77F", "粘贴", "粘贴 (Ctrl+V)", delegate { ActivePane.Paste(); }));
            tb.Items.Add(ToolButton("\uE74D", "删除", "删除 (Delete)", delegate { ActivePane.DeleteSelected(false); }));
            tb.Items.Add(new ToolStripSeparator());
            tb.Items.Add(ToolButton("\uE8F4", "新建", "新建文件夹 (Ctrl+Shift+N)", delegate { ActivePane.CreateFolder(); }));
            tb.Items.Add(ToolButton("\uE8AC", "重命名", "重命名 (F2)", delegate { ActivePane.BeginRename(); }));
            tb.Items.Add(new ToolStripSeparator());
            tb.Items.Add(ToolButton("\uE7B8", "压缩", "压缩为 ZIP", delegate
            {
                var p = ActivePane.GetSelectedPaths();
                if (p.Count == 0) { Msg.Info("请先选择文件。"); return; }
                Dialogs.Compress(this, p.ToArray());
                ActivePane.Refresh2();
            }));
            tb.Items.Add(ToolButton("\uE896", "解压", "解压到...", delegate
            {
                var p = ActivePane.FocusedPath();
                if (p == null || !FilePane.IsArchive(p)) { Msg.Info("请选择一个压缩文件。"); return; }
                Dialogs.Extract(this, p);
                ActivePane.Refresh2();
            }));
            tb.Items.Add(ToolButton("\uE9D9", "校验", "计算 MD5 / SHA", delegate
            {
                var p = ActivePane.GetSelectedPaths();
                if (p.Count == 0) { Msg.Info("请先选择文件。"); return; }
                Dialogs.HashFiles(this, p.ToArray());
            }));
            tb.Items.Add(ToolButton("\uE8A5", "对比", "对比选中文件", delegate
            {
                var paths = ActivePane.GetSelectedPaths();
                ShowToolPanel(_tabDiff);
                _diff.SetFiles(paths);
            }));
            tb.Items.Add(new ToolStripSeparator());
            tb.Items.Add(ToolButton("\uE8F1", "AI", "AI 对话与模型管理", delegate { OpenAiTab(); }));
            tb.Items.Add(ToolButton("\uE946", "系统", "系统信息", delegate { ShowToolPanel(_tabSystem); _system.Refresh(); }));
            tb.Items.Add(ToolButton("\uE713", "设置", "设置", delegate { using (var dlg = new SettingsDialog()) dlg.ShowDialog(this); }));

            // 原来这里是个灰色只读标签，看起来像“禁用的按钮”；改成可点击入口
            var btnLocalAi = new ToolStripButton("本地 AI 文件助手");
            btnLocalAi.ForeColor = Theme.P.Accent;
            btnLocalAi.ToolTipText = "打开右侧「AI 对话」面板（含模型管理）";
            btnLocalAi.Alignment = ToolStripItemAlignment.Right;
            btnLocalAi.Click += delegate { OpenAiTab(); };
            tb.Items.Add(btnLocalAi);

            // 布局开关：第二窗格 / 辅助功能面板
            _btnPanel = LayoutButton("面板", "显示或隐藏右侧功能面板（预览/搜索/AI/系统/工具）", false, delegate
            {
                ToggleFunctionPanel();
                UpdateMenuChecks();
            });
            _btnSecondPane = LayoutButton("分栏", "显示或隐藏右侧第二窗格（单/双窗格切换）", true, delegate
            {
                ToggleSecondPane();
                UpdateMenuChecks();
            });
            tb.Items.Add(_btnPanel);
            tb.Items.Add(_btnSecondPane);
            return tb;
        }

        ToolStripButton _btnSecondPane, _btnPanel;

        ToolStripButton LayoutButton(string text, string tip, bool twoPane, EventHandler handler)
        {
            var b = new ToolStripButton();
            b.Text = text;
            b.ToolTipText = tip;
            b.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            b.TextImageRelation = TextImageRelation.ImageBeforeText;
            b.Image = LayoutGlyph(18, twoPane);
            b.ImageScaling = ToolStripItemImageScaling.None;
            b.Alignment = ToolStripItemAlignment.Right;
            b.Padding = new Padding(2, 4, 2, 4);
            b.Margin = new Padding(1, 0, 1, 0);
            b.AutoToolTip = true;
            b.Click += handler;
            return b;
        }

        // 自绘小图标，避免不同系统上 MDL2 字形缺失
        public static Image LayoutGlyph(int size, bool twoPane)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color c = Theme.P.Text;
                using (var pen = new Pen(c, 1.3f))
                using (var fill = new SolidBrush(Color.FromArgb(190, c)))
                {
                    float top = size * 0.2f, h = size * 0.6f;
                    if (twoPane)
                    {
                        float w = size * 0.34f;
                        g.DrawRectangle(pen, size * 0.08f, top, w, h);
                        var r = new RectangleF(size * 0.54f, top, w, h);
                        g.FillRectangle(fill, r);
                    }
                    else
                    {
                        float w = size * 0.78f;
                        g.DrawRectangle(pen, size * 0.1f, top, w, h);
                        g.FillRectangle(fill, new RectangleF(size * 0.1f + w * 0.62f, top + 1, w * 0.38f - 1, h - 2));
                    }
                }
            }
            return bmp;
        }

        ToolStripButton ToolButton(string glyph, string text, string tip, EventHandler handler)
        {
            var b = new ToolStripButton();
            b.Text = text;
            b.Tag = glyph;
            b.ToolTipText = tip;
            b.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            b.TextImageRelation = TextImageRelation.ImageBeforeText;
            b.Image = GlyphIcon(glyph, 18);
            b.ImageScaling = ToolStripItemImageScaling.None;
            b.Padding = new Padding(2, 4, 2, 4);
            b.Margin = new Padding(1, 0, 1, 0);
            b.Click += handler;
            return b;
        }

        public static Image GlyphIcon(string glyph, int size)
        {
            try
            {
                var bmp = new Bitmap(size, size);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    using (var f = new Font("Segoe MDL2 Assets", size * 0.82f, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(Theme.P.Text))
                    {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(glyph, f, brush, new RectangleF(0, 0, size, size), sf);
                    }
                }
                return bmp;
            }
            catch { return null; }
        }

        StatusStrip BuildStatus()
        {
            var s = new StatusStrip();
            s.SizingGrip = true;
            _lblPath = new ToolStripStatusLabel("就绪");
            _lblPath.Spring = true;
            _lblPath.TextAlign = ContentAlignment.MiddleLeft;
            _lblPath.AutoSize = false;
            _lblSel = new ToolStripStatusLabel("");
            _lblSel.BorderSides = ToolStripStatusLabelBorderSides.Left;
            // 自适应宽度：选中项合计大小变长后不再被截断
            _lblSel.AutoSize = true;
            _lblSel.TextAlign = ContentAlignment.MiddleLeft;
            _lblCpu = new ToolStripStatusLabel("CPU -");
            _lblCpu.BorderSides = ToolStripStatusLabelBorderSides.Left;
            _lblCpu.AutoSize = false;
            _lblCpu.Width = 86;
            _lblMem = new ToolStripStatusLabel("内存 -");
            _lblMem.BorderSides = ToolStripStatusLabelBorderSides.Left;
            _lblMem.AutoSize = false;
            _lblMem.Width = 165;
            _lblDisk = new ToolStripStatusLabel("磁盘 -");
            _lblDisk.BorderSides = ToolStripStatusLabelBorderSides.Left;
            _lblDisk.AutoSize = false;
            _lblDisk.Width = 240;
            _lblClock = new ToolStripStatusLabel("");
            _lblClock.BorderSides = ToolStripStatusLabelBorderSides.Left;
            _lblClock.AutoSize = false;
            _lblClock.Width = 178;
            _lblClock.TextAlign = ContentAlignment.MiddleRight;
            s.Items.AddRange(new ToolStripItem[] { _lblPath, _lblSel, _lblCpu, _lblMem, _lblDisk, _lblClock });
            return s;
        }

        // ------------------------------------------------------------ nav tree
        int _iconFolder = -1;
        readonly Dictionary<string, int> _treeIconMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void BuildNavTree()
        {
            // 重建前记住哪些节点是展开的，重建后恢复，避免插拔 U 盘后导航“全塌了”
            string selectedTag = _tree.SelectedNode == null ? "" : Convert.ToString(_tree.SelectedNode.Tag);
            var expanded = new List<string>();
            try
            {
                var stack = new Stack<TreeNode>();
                foreach (TreeNode n in _tree.Nodes) stack.Push(n);
                while (stack.Count > 0)
                {
                    TreeNode n = stack.Pop();
                    string tag = Convert.ToString(n.Tag);
                    if (n.IsExpanded && !string.IsNullOrEmpty(tag)) expanded.Add(tag);
                    foreach (TreeNode c in n.Nodes) stack.Push(c);
                }
            }
            catch { }

            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            _treeIcons.Images.Clear();
            _treeIconMap.Clear();
            _iconFolder = -1;

            // 通用文件夹图标：所有普通子目录都用它，避免逐个子目录取图标拖慢展开
            int folderIcon = TreeIconForFolder();
            int quickIcon = TreeIconFor(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), folderIcon);

            var quick = new TreeNode("快速访问") { ImageIndex = quickIcon, SelectedImageIndex = quickIcon, Tag = "" };
            AddNavNode(quick, "桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), -1);
            AddNavNode(quick, "下载", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), -1);
            AddNavNode(quick, "文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), -1);
            AddNavNode(quick, "图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), -1);
            AddNavNode(quick, "音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), -1);
            AddNavNode(quick, "视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), -1);
            AddNavNode(quick, "用户目录", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), -1);
            _tree.Nodes.Add(quick);

            string favPath = Environment.GetFolderPath(Environment.SpecialFolder.Favorites);
            int favIcon = string.IsNullOrEmpty(favPath) ? folderIcon : TreeIconFor(favPath, folderIcon);
            var fav = new TreeNode("收藏夹") { ImageIndex = favIcon, SelectedImageIndex = favIcon, Tag = "" };
            foreach (string f in AppConfig.Favorites)
                AddNavNode(fav, Path.GetFileName(f.TrimEnd('\\')), f, -1);
            _tree.Nodes.Add(fav);

            // 此电脑：优先用 shell 命名空间图标，再退回系统内置图标 / 磁盘图标
            int pcIcon = TreeIconFromIcon(Shell.GetNamespaceIcon("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", false), -1);
            if (pcIcon < 0) pcIcon = TreeIconFromIcon(Shell.GetStockIcon(0x10F, false), -1);
            if (pcIcon < 0) pcIcon = TreeIconFor(Path.GetPathRoot(Environment.SystemDirectory), folderIcon);
            var computer = new TreeNode("此电脑") { ImageIndex = pcIcon, SelectedImageIndex = pcIcon, Tag = FilePane.ComputerPath };
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady && d.DriveType == DriveType.NoRootDirectory) continue;
                    string label = "";
                    try { label = d.IsReady ? d.VolumeLabel : ""; } catch { }
                    string text = (string.IsNullOrEmpty(label) ? (d.DriveType == DriveType.Fixed ? "本地磁盘" : d.DriveType == DriveType.Removable ? "可移动磁盘" : d.Name) : label) + " (" + d.Name.TrimEnd('\\') + ")";
                    int di = TreeIconFor(d.Name, folderIcon);
                    var node = new TreeNode(text) { ImageIndex = di, SelectedImageIndex = di, Tag = d.Name };
                    node.Nodes.Add(new TreeNode("加载中...") { Tag = "" });
                    computer.Nodes.Add(node);
                }
            }
            catch (Exception ex) { Log.Warn("导航树枚举驱动器失败: " + ex.Message); }
            _tree.Nodes.Add(computer);

            // 网络 / 控制面板 / 回收站（shell 命名空间，只读浏览，双击用系统默认动作）
            int netIcon = TreeIconFromIcon(Shell.GetNamespaceIcon("::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", false), -1);
            if (netIcon < 0) netIcon = TreeIconFromIcon(Shell.GetStockIcon(16, false), folderIcon);
            _tree.Nodes.Add(new TreeNode("网络") { ImageIndex = netIcon, SelectedImageIndex = netIcon, Tag = ShellNamespace.Network, ToolTipText = "网络位置" });

            int cpIcon = TreeIconFromIcon(Shell.GetNamespaceIcon("::{26EE0668-A00A-44D7-9371-BEB064C98683}", false), -1);
            if (cpIcon < 0) cpIcon = folderIcon;
            _tree.Nodes.Add(new TreeNode("控制面板") { ImageIndex = cpIcon, SelectedImageIndex = cpIcon, Tag = ShellNamespace.ControlPanel, ToolTipText = "控制面板" });

            int rbIcon = TreeIconFromIcon(Shell.GetNamespaceIcon("::{645FF040-5081-101B-9F08-00AA002F954E}", false), -1);
            if (rbIcon < 0) rbIcon = TreeIconFromIcon(Shell.GetStockIcon(22, false), folderIcon);
            _tree.Nodes.Add(new TreeNode("回收站") { ImageIndex = rbIcon, SelectedImageIndex = rbIcon, Tag = ShellNamespace.Recycle, ToolTipText = "回收站" });

            quick.Expand();
            computer.Expand();
            _tree.EndUpdate();

            // 恢复展开状态与选中项（路径已不存在的节点自然找不到，直接忽略）
            foreach (string tag in expanded)
            {
                TreeNode n = FindNodeByTag(tag);
                if (n != null && !n.IsExpanded) n.Expand();
            }
            if (!string.IsNullOrEmpty(selectedTag))
            {
                TreeNode sn = FindNodeByTag(selectedTag);
                if (sn != null) _tree.SelectedNode = sn;
            }
        }

        TreeNode FindNodeByTag(string tag)
        {
            var stack = new Stack<TreeNode>();
            foreach (TreeNode n in _tree.Nodes) stack.Push(n);
            while (stack.Count > 0)
            {
                TreeNode n = stack.Pop();
                if (string.Equals(Convert.ToString(n.Tag), tag, StringComparison.OrdinalIgnoreCase)) return n;
                foreach (TreeNode c in n.Nodes) stack.Push(c);
            }
            return null;
        }

        TreeNode FindNodeByText(TreeNode node, string text)
        {
            if (node.Text == text) return node;
            foreach (TreeNode c in node.Nodes)
            {
                TreeNode hit = FindNodeByText(c, text);
                if (hit != null) return hit;
            }
            return null;
        }

        int TreeIconFromIcon(Icon ic, int fallback)
        {
            if (ic == null) return fallback;
            try
            {
                _treeIcons.Images.Add(IconCache.Render(ic, 16));
                return _treeIcons.Images.Count - 1;
            }
            catch { return fallback; }
        }

        // 每个路径单独取系统图标（桌面/下载/文档…各不相同），同路径复用
        int TreeIconFor(string path, int fallback)
        {
            if (string.IsNullOrEmpty(path)) return fallback;
            int idx;
            if (_treeIconMap.TryGetValue(path, out idx)) return idx;
            idx = AddTreeIcon(IconCache.PathIndex(path, false));
            _treeIconMap[path] = idx;
            return idx;
        }

        int TreeIconForFolder()
        {
            if (_iconFolder < 0)
                _iconFolder = AddTreeIcon(IconCache.Index("folder", true, false));
            return _iconFolder;
        }

        void AddNavNode(TreeNode parent, string text, string path, int icon)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!Directory.Exists(path)) return;
            int i = icon;
            if (i < 0) i = TreeIconFor(path, TreeIconForFolder());
            var node = new TreeNode(text) { ImageIndex = i, SelectedImageIndex = i, Tag = path, ToolTipText = path };
            parent.Nodes.Add(node);
        }

        int AddTreeIcon(int iconIndex)
        {
            Image img = null;
            if (iconIndex >= 0 && iconIndex < IconCache.Small.Images.Count) img = IconCache.Small.Images[iconIndex];
            if (img == null) img = SystemIcons.Application.ToBitmap();
            _treeIcons.Images.Add(img);
            return _treeIcons.Images.Count - 1;
        }

        void OnTreeExpand(object sender, TreeViewEventArgs e)
        {
            if (e.Node.Nodes.Count == 1 && string.IsNullOrEmpty(Convert.ToString(e.Node.Nodes[0].Tag)) && Convert.ToString(e.Node.Nodes[0].Text) == "加载中...")
            {
                FillDriveNode(e.Node);
            }
        }

        void FillDriveNode(TreeNode node)
        {
            string root = Convert.ToString(node.Tag);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            node.Nodes.Clear();
            int folderIcon = TreeIconForFolder();
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    try
                    {
                        if ((new DirectoryInfo(dir).Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 && !AppConfig.ShowHidden) continue;
                    }
                    catch { }
                    var child = new TreeNode(Path.GetFileName(dir)) { Tag = dir, ToolTipText = dir, ImageIndex = folderIcon, SelectedImageIndex = folderIcon };
                    child.Nodes.Add(new TreeNode("加载中...") { Tag = "" });
                    node.Nodes.Add(child);
                }
            }
            catch { }
        }

        // 点的是节点左边的 +/- 展开按钮吗（是则交给树自己处理，避免刚折叠又被程序展开）
        [StructLayout(LayoutKind.Sequential)]
        struct TVHitTestInfo { public int X; public int Y; public uint Flags; public IntPtr Item; }

        bool OnExpandGlyph(int x, int y)
        {
            try
            {
                IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TVHitTestInfo)));
                try
                {
                    var info = new TVHitTestInfo { X = x, Y = y };
                    Marshal.StructureToPtr(info, p, false);
                    Native.SendMessage(_tree.Handle, 0x1111, IntPtr.Zero, p);   // TVM_HITTEST
                    info = (TVHitTestInfo)Marshal.PtrToStructure(p, typeof(TVHitTestInfo));
                    return (info.Flags & 0x0040) != 0;                          // TVHT_ONITEMBUTTON
                }
                finally { Marshal.FreeHGlobal(p); }
            }
            catch { return false; }
        }

        void OnTreeClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                _tree.SelectedNode = e.Node;
                ShowNavMenu(e.Node);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks > 1) return;                       // 双击交给 OnTreeDoubleClick
            if (OnExpandGlyph(e.X, e.Y)) return;            // 点 +/- 完全交给树本身

            var node = e.Node;
            bool again = ReferenceEquals(_lastNavNode, node);
            _lastNavNode = node;
            ApplyNavClick(node, again);
        }

        // 导航节点点击：首次点击跳转并展开，再点同一节点则折叠
        void ApplyNavClick(TreeNode node, bool again)
        {
            string path = Convert.ToString(node.Tag);
            if (string.IsNullOrEmpty(path))
            {
                if (again) node.Toggle();                   // 分组标题：再点一次折叠/展开
                return;
            }
            if (path != FilePane.ComputerPath && !ShellNamespace.IsShellPath(path) && !Directory.Exists(path)) return;

            ActivePane.Navigate(path);
            ActivePane.SetActive(true);
            if (again && node.IsExpanded) { node.Collapse(); return; }   // 再点已展开的节点：折叠
            if (node.Nodes.Count == 1 && Convert.ToString(node.Nodes[0].Tag) == "" && node.Nodes[0].Text == "加载中...")
                FillDriveNode(node);
            if (!node.IsExpanded && node.Nodes.Count > 0) node.Expand();
        }

        // 自检用：对某个导航节点连续点两次，返回“展开→折叠”的结果
        public string NavToggleForTest(string nodeText)
        {
            TreeNode hit = null;
            foreach (TreeNode n in _tree.Nodes) { hit = FindNodeByText(n, nodeText); if (hit != null) break; }
            if (hit == null) return "没找到节点 " + nodeText;
            ApplyNavClick(hit, false);
            bool first = hit.IsExpanded;
            ApplyNavClick(hit, true);
            bool second = hit.IsExpanded;
            return nodeText + "：第一次点击展开=" + first + "，再次点击后展开=" + second;
        }

        // 导航栏右键菜单：在任一侧打开、新窗口、复制路径、收藏、属性
        void ShowNavMenu(TreeNode node)
        {
            ContextMenuStrip menu = BuildNavMenu(node);
            menu.Show(_tree, _tree.PointToClient(Cursor.Position));
        }

        // 自检：取某个导航节点的右键菜单项文字
        public string NavMenuTexts(string nodeText)
        {
            foreach (TreeNode n in _tree.Nodes)
            {
                TreeNode hit = FindNodeByText(n, nodeText);
                if (hit == null) continue;
                ContextMenuStrip m = BuildNavMenu(hit);
                var names = new List<string>();
                foreach (ToolStripItem it in m.Items) if (!(it is ToolStripSeparator)) names.Add(it.Text);
                return string.Join(" / ", names.ToArray());
            }
            return "";
        }

        ContextMenuStrip BuildNavMenu(TreeNode node)
        {
            string path = Convert.ToString(node.Tag);
            bool isHeader = string.IsNullOrEmpty(path);
            bool isShell = !isHeader && ShellNamespace.IsShellPath(path);
            bool isNormal = !isHeader && !isShell && path != FilePane.ComputerPath;
            bool inFavorites = node.Parent != null && node.Parent.Text == "收藏夹";

            var menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.BackColor = Theme.P.Toolbar;
            menu.ForeColor = Theme.P.Text;
            menu.Renderer = new FlatMenuRenderer();
            menu.Font = Font;
            if (!isHeader)
            {
                menu.Items.Add(MenuItem("在左窗格打开", "", delegate { LeftPane.Navigate(path); LeftPane.SetActive(true); RightPane.SetActive(false); }));
                menu.Items.Add(MenuItem("在右窗格打开", "", delegate { RightPane.Navigate(path); RightPane.SetActive(true); LeftPane.SetActive(false); }));
                menu.Items.Add(MenuItem("在新窗口打开", "", delegate
                {
                    try
                    {
                        string arg = isShell ? ShellArg(path) : "\"" + path + "\"";
                        System.Diagnostics.Process.Start("explorer.exe", arg);
                    }
                    catch (Exception ex) { Log.Warn("打开新窗口失败: " + ex.Message); }
                }));
                menu.Items.Add(new ToolStripSeparator());
            }
            if (isNormal || isShell)
            {
                menu.Items.Add(MenuItem("复制路径", "", delegate
                {
                    try { Clipboard.SetText(isShell ? ShellNamespace.TitleOf(path) : path); } catch { }
                }));
            }
            if (isNormal || isShell)
            {
                menu.Items.Add(MenuItem("属性", "", delegate
                {
                    if (isShell) System.Diagnostics.Process.Start("explorer.exe", ShellArg(path));
                    else Shell.NativeProperties(this, path);
                }));
            }
            if (path == ShellNamespace.Recycle)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(MenuItem("清空回收站", "", delegate { EmptyRecycleBinFromNav(); }));
            }
            if (isNormal && !inFavorites)
            {
                menu.Items.Add(MenuItem("添加到收藏夹", "", delegate
                {
                    if (!AppConfig.Favorites.Any(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase)))
                    {
                        AppConfig.Favorites.Add(path);
                        AppConfig.Save();
                        BuildNavTree();
                        SyncNavSelection();
                    }
                }));
            }
            if (inFavorites)
            {
                menu.Items.Add(MenuItem("从收藏夹移除", "", delegate
                {
                    AppConfig.Favorites.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
                    AppConfig.Save();
                    BuildNavTree();
                    SyncNavSelection();
                }));
            }
            if (node.Nodes.Count > 0 && !(node.Nodes.Count == 1 && node.Nodes[0].Text == "加载中..."))
            {
                menu.Items.Add(MenuItem(node.IsExpanded ? "折叠" : "展开", "", delegate { node.Toggle(); }));
            }
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(MenuItem("刷新导航", "F5", delegate { BuildNavTree(); SyncNavSelection(); }));
            return menu;
        }

        // 导航栏“清空回收站”：二次确认后调用系统 API，并刷新正停在回收站的窗格
        void EmptyRecycleBinFromNav()
        {
            if (!Msg.Confirm("确定要永久删除回收站中的全部内容吗？此操作不可撤销。")) return;
            bool ok = ShellNamespace.EmptyRecycleBin(Handle);
            if (!ok) { Msg.Info("回收站已经是空的，或清空失败。"); return; }
            foreach (var p in new[] { LeftPane, RightPane })
                if (string.Equals(p.CurrentPath, ShellNamespace.Recycle, StringComparison.OrdinalIgnoreCase)) p.Refresh2();
            UpdateStatus();
        }

        static string ShellArg(string path)
        {
            if (path == ShellNamespace.Recycle) return "shell:RecycleBinFolder";
            if (path == ShellNamespace.Network) return "shell:NetworkPlacesFolder";
            if (path == ShellNamespace.ControlPanel) return "shell:ControlPanelFolder";
            return "shell:MyComputerFolder";
        }

        void OnTreeDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            // 双击统一按“展开”处理：单击已展开的节点才是折叠
            if (e.Button != MouseButtons.Left) return;
            var node = e.Node;
            _lastNavNode = node;
            string path = Convert.ToString(node.Tag);
            if (!string.IsNullOrEmpty(path) && (path == FilePane.ComputerPath || ShellNamespace.IsShellPath(path) || Directory.Exists(path)))
            {
                ActivePane.Navigate(path);
                ActivePane.SetActive(true);
            }
            if (node.Nodes.Count == 1 && Convert.ToString(node.Nodes[0].Tag) == "" && node.Nodes[0].Text == "加载中...")
                FillDriveNode(node);
            if (!node.IsExpanded) node.Expand();
        }

        void OnTreeKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && _tree.SelectedNode != null)
            {
                string path = Convert.ToString(_tree.SelectedNode.Tag);
                if (!string.IsNullOrEmpty(path)) ActivePane.Navigate(path);
                e.SuppressKeyPress = true;
            }
        }

        void SyncNavSelection()
        {
            string path = ActivePane.CurrentPath;
            if (string.IsNullOrEmpty(path)) return;
            TreeNode hit = LocateInTree(path);
            if (hit == null) return;
            if (!ReferenceEquals(_tree.SelectedNode, hit)) _tree.SelectedNode = hit;
            try { hit.EnsureVisible(); } catch { }
        }

        // 沿当前路径逐级下钻定位导航节点：路径里的每一层都按需加载，走到最深处为止
        // （某层被隐藏文件过滤掉、或无权限时，就停在能到达的最深一层，比如盘符）
        TreeNode LocateInTree(string path)
        {
            string norm = path.TrimEnd('\\');
            TreeNode best = null;
            string bestTag = null;
            var stack = new Stack<TreeNode>();
            foreach (TreeNode n in _tree.Nodes) stack.Push(n);
            while (stack.Count > 0)
            {
                TreeNode n = stack.Pop();
                string tag = Convert.ToString(n.Tag);
                if (!string.IsNullOrEmpty(tag) && tag != FilePane.ComputerPath)
                {
                    string t = tag.TrimEnd('\\');
                    bool match = string.Equals(t, norm, StringComparison.OrdinalIgnoreCase)
                        || norm.StartsWith(t + "\\", StringComparison.OrdinalIgnoreCase);
                    if (match && (bestTag == null || t.Length > bestTag.Length)) { best = n; bestTag = t; }
                }
                foreach (TreeNode c in n.Nodes) stack.Push(c);
            }
            if (best == null) return null;

            TreeNode cur = best;
            string curPath = bestTag;
            if (string.Equals(curPath, norm, StringComparison.OrdinalIgnoreCase))
            {
                EnsureNavChildren(cur);
                if (cur.Nodes.Count > 0) cur.Expand();
                return cur;
            }

            string rest = norm.Substring(curPath.Length).TrimStart('\\');
            foreach (string part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                EnsureNavChildren(cur);
                string want = curPath + "\\" + part;
                TreeNode next = null;
                foreach (TreeNode c in cur.Nodes)
                    if (string.Equals(Convert.ToString(c.Tag), want, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                if (next == null) break;                 // 这一层在树里没有（隐藏/无权限），停在上一层
                cur = next;
                curPath = want;
                if (!string.Equals(curPath, norm, StringComparison.OrdinalIgnoreCase)) cur.Expand();
            }
            EnsureNavChildren(cur);
            if (cur.Nodes.Count > 0) cur.Expand();
            return cur;
        }

        void EnsureNavChildren(TreeNode node)
        {
            if (node.Nodes.Count == 1 && string.IsNullOrEmpty(Convert.ToString(node.Nodes[0].Tag))
                && Convert.ToString(node.Nodes[0].Text) == "加载中...")
                FillDriveNode(node);
        }
        // ------------------------------------------------------------ 设备热插拔（U 盘 / 移动硬盘 / 光盘）
        const int WM_DEVICECHANGE = 0x0219;
        const int DBT_DEVICEARRIVAL = 0x8000;
        const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
        const int DBT_DEVTYP_VOLUME = 0x0002;
        const int DBT_DEVTYP_HID = 0x0005;      // 仅用于自检“非卷设备被过滤”

        [StructLayout(LayoutKind.Sequential)]
        struct DevBroadcastHeader
        {
            public int Size;
            public int DeviceType;
            public int Reserved;
        }

        System.Windows.Forms.Timer _devTimer;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WM_DEVICECHANGE) return;
            int evt = m.WParam.ToInt32();
            Log.Info("收到 WM_DEVICECHANGE: wParam=0x" + evt.ToString("X") + " lParam=" + m.LParam);
            if (evt != DBT_DEVICEARRIVAL && evt != DBT_DEVICEREMOVECOMPLETE) return;
            // 只关心卷（盘符）变化，忽略 USB 鼠标键盘之类的设备节点
            bool isVolume = true;
            try
            {
                if (m.LParam != IntPtr.Zero)
                {
                    var hdr = (DevBroadcastHeader)Marshal.PtrToStructure(m.LParam, typeof(DevBroadcastHeader));
                    isVolume = hdr.DeviceType == DBT_DEVTYP_VOLUME;
                }
            }
            catch { }
            if (isVolume) ScheduleDriveRefresh();
        }

        // 插拔时系统会连发多条消息（还可能先到设备、再到卷），合并成一次刷新
        void ScheduleDriveRefresh()
        {
            if (_devTimer == null)
            {
                _devTimer = new System.Windows.Forms.Timer { Interval = 700 };
                _devTimer.Tick += delegate { _devTimer.Stop(); ApplyDriveRefresh(); };
            }
            _devTimer.Stop();
            _devTimer.Start();
        }

        void ApplyDriveRefresh()
        {
            if (IsDisposed || _tree == null) return;
            _driveRefreshCount++;
            Log.Info("检测到驱动器变化，刷新导航树与盘符列表");
            try
            {
                BuildNavTree();
                SyncNavSelection();
                LeftPane.RefreshDrives();
                RightPane.RefreshDrives();
                DropDeadPanePath(LeftPane);
                DropDeadPanePath(RightPane);
                UpdateStatus();
            }
            catch (Exception ex) { Log.Warn("设备变化后刷新失败: " + ex.Message); }
        }

        // 当前所在盘被拔出：退回“此电脑”，不留一个打不开的路径；停在“此电脑”的窗格顺带刷新盘符列表
        void DropDeadPanePath(FilePane pane)
        {
            if (pane == null) return;
            string p = pane.CurrentPath;
            if (string.IsNullOrEmpty(p)) return;
            if (p == FilePane.ComputerPath) { try { pane.Refresh2(); } catch { } return; }
            if (p.StartsWith("::", StringComparison.Ordinal)) return;
            try { if (!Directory.Exists(p)) pane.Navigate(FilePane.ComputerPath); }
            catch { }
        }

        // 自检/自动化用
        public void DriveRefreshForTest() { ApplyDriveRefresh(); }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        static extern bool SendNotifyMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public bool DevTest;
        int _driveRefreshCount;

        // 自检：直接走 WndProc（同一进程内 SendMessage 会被系统拦掉，故直接调用窗口过程）
        void RunDevTest()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                int before = CountComputerChildren();
                sb.AppendLine("盘符: " + string.Join(", ", DriveInfo.GetDrives().Select(d => d.Name).ToArray()));
                sb.AppendLine("刷新前 此电脑下的盘符节点数=" + before);

                // 0) 先展开 D: 节点，刷新后应仍然展开（不塌陷）
                TreeNode dn = FindNodeByTag(@"D:\");
                if (dn != null) { dn.Expand(); Application.DoEvents(); }
                sb.AppendLine("刷新前 D: 展开=" + (dn != null && dn.IsExpanded) + "，子节点=" + (dn == null ? -1 : dn.Nodes.Count));

                // 1) 直接调用刷新本体
                var sw = Stopwatch.StartNew();
                ApplyDriveRefresh();
                sb.AppendLine("直接刷新：耗时 " + sw.ElapsedMilliseconds + "ms，盘符节点数=" + CountComputerChildren() + "，累计刷新=" + _driveRefreshCount);
                TreeNode dn2 = FindNodeByTag(@"D:\");
                sb.AppendLine("刷新后 D: 展开=" + (dn2 != null && dn2.IsExpanded) + "，子节点=" + (dn2 == null ? -1 : dn2.Nodes.Count) + "（应仍为展开）");

                // 2) 卷到达消息（lParam 为空 → 视为卷）
                int c0 = _driveRefreshCount;
                Message m1 = Message.Create(Handle, WM_DEVICECHANGE, (IntPtr)DBT_DEVICEARRIVAL, IntPtr.Zero);
                WndProc(ref m1);
                Pump(1500);
                sb.AppendLine("卷到达(DBT_DEVICEARRIVAL)：新增刷新=" + (_driveRefreshCount - c0) + "（应为 1），盘符节点数=" + CountComputerChildren());

                // 3) 连发 5 条：去抖后只刷一次
                int c1 = _driveRefreshCount;
                for (int i = 0; i < 5; i++)
                {
                    Message m = Message.Create(Handle, WM_DEVICECHANGE, (IntPtr)DBT_DEVICEREMOVECOMPLETE, IntPtr.Zero);
                    WndProc(ref m);
                }
                Pump(1500);
                sb.AppendLine("连发 5 条移除消息：新增刷新=" + (_driveRefreshCount - c1) + "（应为 1）");

                // 4) 非卷设备（USB 鼠标等）应被过滤
                int c2 = _driveRefreshCount;
                IntPtr p = Marshal.AllocHGlobal(12);
                try
                {
                    Marshal.StructureToPtr(new DevBroadcastHeader { Size = 12, DeviceType = DBT_DEVTYP_HID, Reserved = 0 }, p, false);
                    Message m = Message.Create(Handle, WM_DEVICECHANGE, (IntPtr)DBT_DEVICEARRIVAL, p);
                    WndProc(ref m);
                }
                finally { Marshal.FreeHGlobal(p); }
                Pump(1200);
                sb.AppendLine("非卷设备消息：新增刷新=" + (_driveRefreshCount - c2) + "（应为 0）");

                // 5) 无关消息不应触发刷新
                int c3 = _driveRefreshCount;
                Message m2 = Message.Create(Handle, 0x000F, IntPtr.Zero, IntPtr.Zero);
                WndProc(ref m2);
                Pump(900);
                sb.AppendLine("普通消息(WM_PAINT)：新增刷新=" + (_driveRefreshCount - c3) + "（应为 0）");

                sb.AppendLine(before == CountComputerChildren() ? "结论：刷新链路可用（盘符数量未变化，符合预期）" : "结论：盘符数量有变化，请核对");
                Log.Info("设备刷新自检完成");
            }
            catch (Exception ex)
            {
                sb.AppendLine("异常: " + ex);
            }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "devtest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // 自检：导航到指定路径后，看导航树选中了哪个节点、是否精确命中
        void RunNavSyncTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string[] parts = path.Split('|');
                ActivePane.Activate();
                ActivePane.Navigate(parts[0]);
                Application.DoEvents();
                System.Threading.Thread.Sleep(400);
                Application.DoEvents();
                TreeNode sel = _tree.SelectedNode;
                sb.AppendLine("[左窗格] 目标: " + parts[0]);
                sb.AppendLine("  窗格当前路径: " + ActivePane.CurrentPath);
                sb.AppendLine("  导航选中: " + (sel == null ? "(无)" : sel.Text + "  →  " + Convert.ToString(sel.Tag)));
                sb.AppendLine("  精确命中: " + (sel != null && string.Equals(Convert.ToString(sel.Tag).TrimEnd('\\'), ActivePane.CurrentPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "是" : "否"));
                if (parts.Length > 1)
                {
                    RightPane.Activate();
                    RightPane.Navigate(parts[1]);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(400);
                    Application.DoEvents();
                    TreeNode sel2 = _tree.SelectedNode;
                    sb.AppendLine("[右窗格] 目标: " + parts[1]);
                    sb.AppendLine("  窗格当前路径: " + RightPane.CurrentPath);
                    sb.AppendLine("  导航选中: " + (sel2 == null ? "(无)" : sel2.Text + "  →  " + Convert.ToString(sel2.Tag)));
                    sb.AppendLine("  精确命中: " + (sel2 != null && string.Equals(Convert.ToString(sel2.Tag).TrimEnd('\\'), RightPane.CurrentPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "是" : "否"));
                }
                Log.Info("导航定位自检完成");
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navsync.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // 自检：右键菜单里是否包含“发送到 → 桌面快捷方式”“固定到开始”等项
        void RunFileMenuTest(string filePath)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string dir = File.Exists(filePath) ? Path.GetDirectoryName(filePath) : filePath;
                if (Directory.Exists(dir)) LeftPane.Navigate(dir);
                Pump(300);
                if (File.Exists(filePath)) LeftPane.SelectPath(filePath);
                else
                {
                    foreach (ListViewItem it in LeftPane.List.Items) { it.Selected = true; it.Focused = true; break; }
                }
                Pump(150);
                sb.AppendLine("右键菜单（选中 1 项）：");
                sb.AppendLine("  " + LeftPane.ContextMenuTextForTest());
                // 空白处菜单
                LeftPane.List.SelectedItems.Clear();
                Pump(100);
                sb.AppendLine();
                sb.AppendLine("右键菜单（空白处）：");
                sb.AppendLine("  " + LeftPane.ContextMenuTextForTest());
                Log.Info("右键菜单自检完成");
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "filemenu.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // 自检：外部程序（模拟资源管理器）增删文件/文件夹后，窗格与导航是否自动跟上
        void RunPasteTest(string root)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("粘贴 / 拖放目标自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                string src = Path.Combine(root, "src");
                string dest = Path.Combine(root, "dest");
                string sub = Path.Combine(dest, "子文件夹");
                Directory.CreateDirectory(src);
                Directory.CreateDirectory(sub);
                string a = Path.Combine(src, "甲.txt");
                string b = Path.Combine(src, "乙.txt");
                File.WriteAllText(a, "A");
                File.WriteAllText(b, "B");
                foreach (string leftover in new string[]
                {
                    Path.Combine(sub, "甲.txt"), Path.Combine(sub, "乙.txt"),
                    Path.Combine(dest, "甲.txt"), Path.Combine(dest, "乙.txt")
                }) { try { if (File.Exists(leftover)) File.Delete(leftover); } catch { } }

                // ① 另一窗格复制 → 本窗格选中子文件夹 → 右键“粘贴”
                ClipboardFiles.Paths = new List<string> { a };
                ClipboardFiles.Cut = false;
                RightPane.Navigate(dest);
                RightPane.SetActive(true);
                Pump(400);
                RightPane.SelectPath(sub);
                Pump(200);
                sb.AppendLine("① 粘贴目标解析: " + RightPane.PasteTargetDirectory());
                RightPane.Paste();
                Pump(500);
                sb.AppendLine("① 粘贴到选中文件夹: " + (File.Exists(Path.Combine(sub, "甲.txt")) ? "是" : "否")
                    + "（落到当前目录: " + (File.Exists(Path.Combine(dest, "甲.txt")) ? "是" : "否") + "）");

                // ② 选中文件夹后复制态仍保留（复制不应清空剪贴板）
                sb.AppendLine("② 复制后剪贴板仍可用: " + (ClipboardFiles.HasFiles ? "是" : "否"));

                // ③ 拖动文件到另一窗格的文件夹上（模拟落点在该文件夹行上）
                RightPane.Navigate(dest);
                Pump(300);
                RightPane.SelectPath(sub);
                Pump(200);
                Point pt;
                bool got = RightPane.TryGetItemPoint(sub, out pt);
                sb.AppendLine("③ 定位到“子文件夹”行: " + (got ? "是 (" + pt.X + "," + pt.Y + ")" : "否"));
                if (got) RightPane.HandleDrop(new string[] { b }, pt, DragDropEffects.Copy);
                Pump(500);
                sb.AppendLine("③ 拖放到文件夹内: " + (File.Exists(Path.Combine(sub, "乙.txt")) ? "是" : "否")
                    + "（落到当前目录: " + (File.Exists(Path.Combine(dest, "乙.txt")) ? "是" : "否") + "）");

                // ④ 没有选中文件夹时，粘贴仍落到当前目录
                ClipboardFiles.Paths = new List<string> { a };
                RightPane.Navigate(dest);
                Pump(300);
                RightPane.ClearSelection();
                Pump(150);
                sb.AppendLine("④ 清空选择后粘贴目标: " + RightPane.PasteTargetDirectory());
                RightPane.Paste();
                Pump(400);
                sb.AppendLine("④ 未选中文件夹时粘到当前目录: " + (File.Exists(Path.Combine(dest, "甲.txt")) ? "是" : "否"));
                ClipboardFiles.Paths.Clear();
                ClipboardFiles.Cut = false;
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "pastetest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("粘贴拖放自检完成");
            Close();
        }
        // 逻辑一致性自检：把“同一件事不同入口说法不一 / 静默什么都不做 / 会误删源文件”的坑逐个验证
        void RunAuditTest(string root)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("逻辑一致性自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bool oldSilent = Msg.Silent;
            Msg.Silent = true;
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                Func<bool, string> YN = v => v ? "是" : "否";

                // ① 把文件“复制到它所在的文件夹”不能把源文件弄丢（旧逻辑会走冲突框替换，先删源）
                string same = Path.Combine(root, "自身复制.txt");
                File.WriteAllText(same, "KEEP", new System.Text.UTF8Encoding(false));
                Msg.SilentLog.Clear();
                FileTransfer.Run(this, new string[] { same }, root, false, "replace");
                bool kept = File.Exists(same) && File.ReadAllText(same) == "KEEP";
                sb.AppendLine("① 复制到自身所在目录后源文件完好: " + YN(kept) + "  提示: " + lastSilent());

                // ② 目标已有同名文件时选“跳过” → 目标与源都不能被改
                string dst = Path.Combine(root, "目标");
                Directory.CreateDirectory(dst);
                string clash = Path.Combine(dst, "自身复制.txt");
                File.WriteAllText(clash, "OTHER", new System.Text.UTF8Encoding(false));
                FileTransfer.Run(this, new string[] { same }, dst, false, "skip");
                bool skipOk = File.ReadAllText(clash) == "OTHER" && File.ReadAllText(same) == "KEEP";
                sb.AppendLine("② 同名冲突选“跳过”后目标与源都未被改: " + YN(skipOk));

                // ③ 把文件夹复制到它自己的子目录 → 必须拒绝（否则无限递归/撑爆磁盘）
                string box = Path.Combine(root, "箱子");
                Directory.CreateDirectory(box);
                File.WriteAllText(Path.Combine(box, "内部.txt"), "x");
                Msg.SilentLog.Clear();
                FileTransfer.Run(this, new string[] { box }, Path.Combine(box), false, "replace");
                bool refused = !Directory.Exists(Path.Combine(box, "箱子"));
                sb.AppendLine("③ 复制文件夹到它自己里面被拒绝: " + YN(refused) + "  提示: " + lastSilent());

                // ④ 解压默认目录：只有一层同名顶层文件夹时不再套娃；平铺压缩包才建同名子文件夹
                string zdir = Path.Combine(root, "压缩");
                string staging = Path.Combine(zdir, "staging");
                Directory.CreateDirectory(Path.Combine(staging, "单根"));
                File.WriteAllText(Path.Combine(staging, "单根", "a.txt"), "a");
                string zipSingle = Path.Combine(zdir, "单根.zip");
                // 压缩包内只有一层“单根”文件夹 → 解压时不应再套一层“单根\单根”
                System.IO.Compression.ZipFile.CreateFromDirectory(staging, zipSingle);
                string t1 = Dialogs.ExtractTargetDir(zipSingle);
                bool flatRoot = string.Equals(Path.GetFullPath(t1).TrimEnd('\\'), Path.GetFullPath(zdir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                sb.AppendLine("④-1 单根同名单层压缩包 → 解到压缩包所在目录: " + YN(flatRoot) + "  (" + t1 + ")");

                string staging2 = Path.Combine(zdir, "staging2");
                Directory.CreateDirectory(staging2);
                File.WriteAllText(Path.Combine(staging2, "b.txt"), "b");
                File.WriteAllText(Path.Combine(staging2, "c.txt"), "c");
                string zipLoose = Path.Combine(zdir, "平铺.zip");
                System.IO.Compression.ZipFile.CreateFromDirectory(staging2, zipLoose);
                string t2 = Dialogs.ExtractTargetDir(zipLoose);
                bool subDir = string.Equals(Path.GetFullPath(t2).TrimEnd('\\'), Path.GetFullPath(Path.Combine(zdir, "平铺")).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                sb.AppendLine("④-2 平铺压缩包 → 解到同名子文件夹: " + YN(subDir) + "  (" + t2 + ")");

                // ⑤ 拖到自己所在的文件夹 → 给出“已经在该文件夹里”的说明，而不是默默不动
                string srcDir = Path.Combine(root, "拖放源");
                Directory.CreateDirectory(srcDir);
                string dragged = Path.Combine(srcDir, "拖我.txt");
                File.WriteAllText(dragged, "d");
                LeftPane.Navigate(srcDir);
                Pump(400);
                Msg.SilentLog.Clear();
                Point pt;
                bool hit = LeftPane.TryGetItemPoint(dragged, out pt);
                // 主要验证“拖到文件自己那一行”这个最常见落点；取不到坐标时退化为拖到窗格空白处
                LeftPane.HandleDrop(new string[] { dragged }, hit ? pt : new Point(6, 6), DragDropEffects.Copy);
                Pump(300);
                sb.AppendLine("⑤-0 落点命中文件行: " + YN(hit) + "  解析目标=" + LeftPane.ResolveDropDirectory(hit ? pt : new Point(6, 6)) + "  日志条数=" + Msg.SilentLog.Count);
                bool notice = Msg.SilentLog.Exists(s => s.Contains("已经在该文件夹里"));
                bool noDup = !File.Exists(Path.Combine(srcDir, "拖我 - 副本.txt"));
                sb.AppendLine("⑤ 拖回原文件夹有说明且没生成副本: " + YN(notice && noDup) + "  提示: " + lastSilent());

                // ⑥ AI 上下文超过上限不再静默截断，要说明“为什么只进了一部分”
                string many = Path.Combine(root, "多文件");
                Directory.CreateDirectory(many);
                var lots = new List<string>();
                for (int k = 1; k <= 15; k++)
                {
                    string f = Path.Combine(many, "f" + k + ".txt");
                    File.WriteAllText(f, "x");
                    lots.Add(f);
                }
                _ai.AttachFiles(lots);
                Pump(120);
                string aiStatus = _ai.StatusText ?? "";
                bool capOk = _ai.AttachedCount == AiPanel.MaxFiles && aiStatus.Contains("超出上限");
                sb.AppendLine("⑥ 上下文超出上限有说明（限 " + AiPanel.MaxFiles + " 个，实际 " + _ai.AttachedCount + "）: " + YN(capOk)
                    + "  状态行: " + aiStatus);


                sb.AppendLine();
                sb.AppendLine("自检提示原文（静默模式记录）：");
                foreach (string s in Msg.SilentLog.ToArray()) sb.AppendLine("  " + s);
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            finally { Msg.Silent = oldSilent; }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "audittest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("逻辑一致性自检完成");
            Close();
        }

        static string lastSilent()
        {
            var list = Msg.SilentLog;
            return list.Count == 0 ? "（无）" : list[list.Count - 1].Replace("\r\n", " / ").Replace("\n", " / ");
        }
        void RunAiUiTest(string question)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AI 对话界面自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("模型: " + AppConfig.Ai.Model + "  地址: " + AppConfig.Ai.BaseUrl + "  maxTokens=" + AppConfig.Ai.MaxTokens);
            sb.AppendLine("问题: " + question);
            ShowTab("ai");
            Pump(800);
            _ai.SelfTestAsk(question);
            var sw = Stopwatch.StartNew();
            while (_ai.SelfTestBusy && sw.ElapsedMilliseconds < 600000) Pump(400);
            string transcript = _ai.SelfTestTranscript();
            string status = _ai.SelfTestStatus();
            sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("状态栏: " + status);
            sb.AppendLine("已显示思考过程: " + (transcript.Contains("思考过程") ? "是" : "否"));
            sb.AppendLine("答复: " + (status.StartsWith("完成") ? "有正文" : "无正文"));
            sb.AppendLine("—— 对话区内容 ——");
            sb.AppendLine(transcript);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ai-ui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 界面自检完成");
            Close();
        }
        void RunLiveSyncTest(string dir)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                LeftPane.Navigate(dir);
                LeftPane.SetActive(true);
                Pump(400);
                sb.AppendLine("测试目录: " + dir);
                sb.AppendLine("窗格当前路径: " + LeftPane.CurrentPath + "，列表条目=" + LeftPane.List.Items.Count + "，目录真实文件=" + Directory.GetFiles(dir).Length);

                string f1 = Path.Combine(dir, "外部新建.txt");
                File.WriteAllText(f1, "来自外部程序");
                Pump(1200);
                sb.AppendLine("  外部新建文件：列表条目=" + LeftPane.List.Items.Count + "，含该项=" + LeftPane.ContainsItem(f1));
                LeftPane.Refresh2();
                Pump(150);
                sb.AppendLine("  手动刷新(兜底)可用: " + (LeftPane.ContainsItem(f1) ? "是" : "否"));
                sb.AppendLine("外部新建文件 → 窗格自动出现: " + (LeftPane.ContainsItem(f1) ? "是" : "否"));

                string sub = Path.Combine(dir, "外部新建文件夹");
                Directory.CreateDirectory(sub);
                Pump(1200);
                sb.AppendLine("外部新建文件夹 → 窗格自动出现: " + (LeftPane.ContainsItem(sub) ? "是" : "否"));
                TreeNode nav = FindNodeByTag(dir);
                bool navHas = false;
                if (nav != null)
                {
                    nav.Expand();
                    Pump(300);
                    foreach (TreeNode c in nav.Nodes)
                        if (string.Equals(Convert.ToString(c.Tag), sub, StringComparison.OrdinalIgnoreCase)) { navHas = true; break; }
                }
                sb.AppendLine("外部新建文件夹 → 导航树深层节点(无独立节点,仅供参考): " + (navHas ? "是" : "否"));

                // 导航栏刷新：在盘符根目录外部新建文件夹，看导航树对应节点是否自动出现
                string navRoot = Path.GetPathRoot(dir);
                string probe = Path.Combine(navRoot, "_afm_nav_probe");
                try { if (Directory.Exists(probe)) Directory.Delete(probe, true); } catch { }
                LeftPane.Navigate(navRoot);
                Pump(500);
                TreeNode driveNode = FindNodeByTag(navRoot);
                if (driveNode != null) driveNode.Expand();
                Pump(300);
                Directory.CreateDirectory(probe);
                Pump(1500);
                bool navDriveHas = false;
                if (driveNode != null)
                    foreach (TreeNode c in driveNode.Nodes)
                        if (string.Equals(Convert.ToString(c.Tag), probe, StringComparison.OrdinalIgnoreCase)) { navDriveHas = true; break; }
                sb.AppendLine("外部新建文件夹 → 导航树(" + navRoot + ")自动出现: " + (navDriveHas ? "是" : "否"));
                try { Directory.Delete(probe, true); } catch { }
                LeftPane.Navigate(dir);
                Pump(400);

                File.Delete(f1);
                Directory.Delete(sub);
                Pump(1200);
                sb.AppendLine("外部删除后 → 窗格自动消失: " + (!LeftPane.ContainsItem(f1) ? "是" : "否"));

                // 模拟“切回本程序”（Activated 走 RefreshAllVisible）
                string f2 = Path.Combine(dir, "激活刷新.txt");
                File.WriteAllText(f2, "x");
                System.Threading.Thread.Sleep(200);
                RefreshAllVisible();
                Pump(200);
                sb.AppendLine("激活刷新(RefreshAllVisible) → 新文件出现: " + (LeftPane.ContainsItem(f2) ? "是" : "否"));
                File.Delete(f2);
                Log.Info("自动刷新自检完成");
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "livesync.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
        }
        int CountComputerChildren()
        {
            foreach (TreeNode n in _tree.Nodes)
                if (Convert.ToString(n.Tag) == FilePane.ComputerPath) return n.Nodes.Count;
            return -1;
        }


        void ToggleNav()
        {
            _navVisible = !_navVisible;
            _navSplit.Panel1Collapsed = !_navVisible;
        }

        // 把窗格里的文件拖到右侧“预览/搜索/对比/AI 对话/工具”标签上：自动切页并执行对应动作
        void OnPanelFilesDropped(Theme.SideTabPage page, string[] files)
        {
            if (files == null || files.Length == 0) return;
            var list = new List<string>(files);
            if (page == _tabPreview)
            {
                ShowToolPanel(_tabPreview);
                _preview.ShowPath(list[0]);
            }
            else if (page == _tabDiff)
            {
                var ok = list.FindAll(x => File.Exists(x) || Directory.Exists(x));
                if (ok.Count == 0) return;
                ShowToolPanel(_tabDiff);
                _diff.SetFiles(ok.Count > 2 ? ok.GetRange(0, 2) : ok);
            }
            else if (page == _tabAi)
            {
                ShowToolPanel(_tabAi);
                int before = _ai.AttachedCount;
                _ai.AttachFiles(list);
                if (_ai.AttachedCount == before)
                    _lblPath.Text = "AI 上下文只接收文件；文件夹请先打开再选中其中的文件";
                _ai.FocusInput();
            }
            else if (page == _tabTools)
            {
                ShowToolPanel(_tabTools);
                _tools.AttachSelection(list, Path.GetDirectoryName(list[0]));
            }
            else if (page == _tabSearch)
            {
                ShowToolPanel(_tabSearch);
                _lblPath.Text = "搜索面板：可在右侧直接输入关键词";
            }
            else if (page == _tabSystem)
            {
                ShowToolPanel(_tabSystem);
                _system.Refresh();
            }
        }

        // 打开右侧工具面板并切到指定标签；面板被折叠时先展开（工具栏 AI/系统/对比 按钮因此总能生效）
        void ShowToolPanel(Theme.SideTabPage page)
        {
            if (_rootSplit.Panel2Collapsed)
            {
                _rootSplit.Panel2Collapsed = false;
                AppConfig.ShowFunctionPanel = true;
                ApplySplitterPositions();
                RefreshLayout();
                SyncLayoutButtons();
            }
            _tabs.SelectedTab = page;
        }

        void ToggleFunctionPanel()
        {            _rootSplit.Panel2Collapsed = !_rootSplit.Panel2Collapsed;
            AppConfig.ShowFunctionPanel = !_rootSplit.Panel2Collapsed;
            if (!_rootSplit.Panel2Collapsed) ApplySplitterPositions();
            RefreshLayout();
            SyncLayoutButtons();
        }

        void ToggleSecondPane()
        {
            bool willHide = !_panesSplit.Panel2Collapsed;
            _panesSplit.Panel2Collapsed = willHide;
            AppConfig.ShowSecondPane = !willHide;
            if (willHide && ActivePane == RightPane)
            {
                LeftPane.SetActive(true);
                RightPane.SetActive(false);
                ActivePane = LeftPane;
            }
            if (!willHide) ApplySplitterPositions();
            RefreshLayout();
            SyncLayoutButtons();
            UpdateStatus();
        }

        // 折叠/展开后必须重排并重绘，否则旧画面会残留在空白区
        void RefreshLayout()
        {
            try
            {
                _rootSplit.PerformLayout();
                _panesSplit.PerformLayout();
                _navSplit.PerformLayout();
                _tabs.Invalidate(true);
                _rootSplit.Invalidate(true);
                _navSplit.Invalidate(true);
                Update();
            }
            catch (Exception ex) { Log.Warn("布局刷新失败: " + ex.Message); }
        }

        void SyncLayoutButtons()
        {
            if (_btnSecondPane != null)
                _btnSecondPane.Checked = !_panesSplit.Panel2Collapsed;
            if (_btnPanel != null)
                _btnPanel.Checked = !_rootSplit.Panel2Collapsed;
        }

        // ------------------------------------------------------------ lifecycle
        void OnLoaded(object sender, EventArgs e)
        {
            IconCache.Init();
            LeftPane.List.SmallImageList = IconCache.Small;
            LeftPane.List.LargeImageList = IconCache.Large;
            RightPane.List.SmallImageList = IconCache.Small;
            RightPane.List.LargeImageList = IconCache.Large;

            BuildNavTree();
            ApplyThemeToAll();

            _rootSplit.Panel2Collapsed = !AppConfig.ShowFunctionPanel;
            _panesSplit.Panel2Collapsed = !AppConfig.ShowSecondPane;
            _navVisible = AppConfig.NavVisible;
            _navSplit.Panel1Collapsed = !_navVisible;
            if (AppConfig.WinMaximized) WindowState = FormWindowState.Maximized;

            BeginInvoke(new Action(delegate
            {
                ApplySplitterPositions();
                string left = !string.IsNullOrEmpty(StartPath) ? StartPath : (AppConfig.RememberPath && Directory.Exists(AppConfig.LeftPath) ? AppConfig.LeftPath : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if (File.Exists(left)) left = Path.GetDirectoryName(left);
                LeftPane.Navigate(left);
                RightPane.Navigate(AppConfig.RememberPath && Directory.Exists(AppConfig.RightPath) ? AppConfig.RightPath : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                if (!string.IsNullOrEmpty(LeftStartPath) && Directory.Exists(LeftStartPath)) LeftPane.Navigate(LeftStartPath);
                if (!string.IsNullOrEmpty(RightStartPath) && Directory.Exists(RightStartPath)) RightPane.Navigate(RightStartPath);
                LeftPane.SetActive(true);
                RightPane.SetActive(false);
                // 左右窗格各自的列宽 / 列显隐 / 排序（互不影响）
                LeftPane.ColumnVisibleState = AppConfig.VisibleLeft;
                RightPane.ColumnVisibleState = AppConfig.VisibleRight;
                LeftPane.ApplyColumnWidths(AppConfig.ColumnsLeft);
                RightPane.ApplyColumnWidths(AppConfig.ColumnsRight);
                LeftPane.SortState = AppConfig.SortLeft;
                RightPane.SortState = AppConfig.SortRight;
                LeftPane.ApplySortArrow();
                RightPane.ApplySortArrow();
                UpdateStatus();
                UpdateMenuChecks();
                _preview.ShowPath(null);
                _ai.ReloadModelList();
                _system.Refresh();
                if (!string.IsNullOrEmpty(TabToShow)) ShowTab(TabToShow);
                else if (!string.IsNullOrEmpty(AppConfig.LastTab)) ShowTab(AppConfig.LastTab);
                if (!string.IsNullOrEmpty(PreviewPath)) { ShowToolPanel(_tabPreview); _preview.ShowPath(PreviewPath); }
                if (!string.IsNullOrEmpty(SelectAfterShow))
                {
                    try
                    {
                        string target = SelectAfterShow;
                        if (target == "回收站") target = ShellNamespace.Recycle;
                        else if (target == "网络") target = ShellNamespace.Network;
                        else if (target == "控制面板") target = ShellNamespace.ControlPanel;
                        if (ShellNamespace.IsShellPath(target))
                        {
                            LeftPane.Navigate(target);
                            LeftPane.SetActive(true);
                            RightPane.SetActive(false);
                            UpdateStatus();
                        }
                        else
                        {
                            string dir = Directory.Exists(target) ? Path.GetDirectoryName(target.TrimEnd('\\')) : Path.GetDirectoryName(target);
                            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) LeftPane.Navigate(dir);
                            LeftPane.SetActive(true);
                            RightPane.SetActive(false);
                            LeftPane.SelectPath(target);
                            UpdateStatus();
                        }
                    }
                    catch { }
                }
                if (DiffPaths != null && DiffPaths.Count > 0) { ShowToolPanel(_tabDiff); _diff.SetFiles(DiffPaths); }
                if (!string.IsNullOrEmpty(AskText)) { ShowToolPanel(_tabAi); _ai.Ask(AskText); }
                if (!string.IsNullOrEmpty(ToggleAfterShow))
                {
                    if (ToggleAfterShow.IndexOf("panel", StringComparison.OrdinalIgnoreCase) >= 0) ToggleFunctionPanel();
                    if (ToggleAfterShow.IndexOf("pane", StringComparison.OrdinalIgnoreCase) >= 0) ToggleSecondPane();
                }
                if (!string.IsNullOrEmpty(NavMenuFor))
                {
                    foreach (TreeNode n in _tree.Nodes)
                    {
                        TreeNode hit = FindNodeByText(n, NavMenuFor);
                        if (hit != null)
                        {
                            _tree.SelectedNode = hit;
                            ContextMenuStrip dm = BuildNavMenu(hit);
                            dm.Show(_tree, new Point(30, 130));
                            break;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(XferSource) && !string.IsNullOrEmpty(XferDest))
                    FileTransfer.Run(this, new[] { XferSource }, XferDest, XferMove, XferAuto);
                if (DevTest) { RunDevTest(); return; }
                if (!string.IsNullOrEmpty(NavSyncPath)) { RunNavSyncTest(NavSyncPath); return; }
                if (!string.IsNullOrEmpty(FileMenuPath)) { RunFileMenuTest(FileMenuPath); return; }
                if (!string.IsNullOrEmpty(LiveSyncPath)) { RunLiveSyncTest(LiveSyncPath); return; }
                if (!string.IsNullOrEmpty(AiUiQuestion)) { RunAiUiTest(AiUiQuestion); return; }
                if (!string.IsNullOrEmpty(PasteTestPath)) { RunPasteTest(PasteTestPath); return; }
                if (!string.IsNullOrEmpty(AuditTestPath)) { RunAuditTest(AuditTestPath); return; }
                if (!string.IsNullOrEmpty(DialogToShow))
                {
                    string d = DialogToShow.Trim().ToLowerInvariant();
                    if (d == "ai" || d == "模型" || d == "ai配置") { using (var dlg = new AiSettingsDialog(d == "模型")) dlg.ShowDialog(this); }
                    else if (d == "settings" || d == "设置") { using (var dlg = new SettingsDialog()) dlg.ShowDialog(this); }
                    else if (d == "about" || d == "关于") { using (var dlg = new AboutForm()) dlg.ShowDialog(this); }
                    else if (d == "lock" || d == "占用")
                    {
                        var targets = Directory.GetFiles(AppPaths.DataDir, "*", SearchOption.TopDirectoryOnly);
                        using (var dlg = new FileLockDialog(targets)) dlg.ShowDialog(this);
                    }
                }
                _uiReady = true;
            }));

            Log.Info("主窗口已启动，数据目录：" + AppPaths.DataDir);
        }

        public void ShowTab(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            switch (name.Trim().ToLowerInvariant())
            {
                case "preview": case "预览": ShowToolPanel(_tabPreview); break;
                case "search": case "搜索": ShowToolPanel(_tabSearch); break;
                case "diff": case "对比": ShowToolPanel(_tabDiff); break;
                case "ai": case "对话": ShowToolPanel(_tabAi); break;
                case "system": case "系统": ShowToolPanel(_tabSystem); _system.Refresh(); break;
                case "tools": case "工具": ShowToolPanel(_tabTools); break;
            }
        }

        void ApplySplitterPositions()
        {
            try
            {
                // 由外向内设置，且按实际宽度计算，避免被挤压
                _rootSplit.PerformLayout();
                int total = _rootSplit.Width;
                if (total < 400) return;
                int side = (int)AppConfig.FunctionWidth;
                if (side < 340) side = 380;
                if (side > 560) side = 560;
                int maxSide = Math.Max(300, total - 460 - _rootSplit.SplitterWidth);
                if (side > maxSide) side = maxSide;
                if (!_rootSplit.Panel2Collapsed)
                    _rootSplit.SplitterDistance = Math.Max(380, total - side - _rootSplit.SplitterWidth);

                int body = _rootSplit.Panel1.Width;
                _navSplit.SplitterDistance = body > 700 ? 212 : Math.Max(160, body / 4);

                int pw = _panesSplit.Width;
                if (!_panesSplit.Panel2Collapsed && pw > 340)
                {
                    double ratio = AppConfig.SplitRatio;
                    if (ratio < 0.2 || ratio > 0.8) ratio = 0.5;
                    int d = (int)(pw * ratio);
                    d = Math.Max(170, Math.Min(pw - 170, d));
                    _panesSplit.SplitterDistance = d;
                }
            }
            catch (Exception ex) { Log.Warn("设置分隔条失败: " + ex.Message); }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                AppConfig.LeftPath = LeftPane.CurrentPath;
                AppConfig.RightPath = RightPane.CurrentPath;
                if (_panesSplit.Width > 200) AppConfig.SplitRatio = (double)_panesSplit.SplitterDistance / _panesSplit.Width;
                if (!_rootSplit.Panel2Collapsed && _rootSplit.Panel2.Width > 200) AppConfig.FunctionWidth = _rootSplit.Panel2.Width;
                AppConfig.ShowFunctionPanel = !_rootSplit.Panel2Collapsed;
                AppConfig.ShowSecondPane = !_panesSplit.Panel2Collapsed;
                AppConfig.NavVisible = _navVisible;
                AppConfig.LastTab = SelectedTabName();
                AppConfig.SortLeft = LeftPane.SortState;
                AppConfig.SortRight = RightPane.SortState;
                AppConfig.VisibleLeft = LeftPane.ColumnVisibleState;
                AppConfig.VisibleRight = RightPane.ColumnVisibleState;
                string cwl = LeftPane.ColumnWidths, cwr = RightPane.ColumnWidths;
                if (!string.IsNullOrEmpty(cwl)) { AppConfig.ColumnsLeft = cwl; AppConfig.ColumnWidths = cwl; }
                if (!string.IsNullOrEmpty(cwr)) AppConfig.ColumnsRight = cwr;
                var b = WindowState == FormWindowState.Maximized ? RestoreBounds : Bounds;
                AppConfig.WinMaximized = WindowState == FormWindowState.Maximized;
                AppConfig.WinX = b.X; AppConfig.WinY = b.Y; AppConfig.WinW = b.Width; AppConfig.WinH = b.Height;
                AppConfig.Save();
            }
            catch (Exception ex) { Log.Warn("退出保存失败: " + ex.Message); }
            _ai.StopStreaming();
        }

        public void ReloadAfterSettings()
        {
            Font f = new Font("Microsoft YaHei UI", AppConfig.FontSize);
            LeftPane.List.Font = f;
            RightPane.List.Font = f;
            LeftPane.Refresh2();
            RightPane.Refresh2();
            ApplyThemeToAll();
        }

        void ChangeTheme(string theme)
        {
            AppConfig.Theme = theme;
            Theme.Set(theme);
            ApplyThemeToAll();
            AppConfig.Save();
        }

        void ApplyThemeToAll()
        {
            Theme.Apply(this);
            _tree.BackColor = Theme.P.Surface;
            _tree.ForeColor = Theme.P.Text;
            _tabs.ThemeChanged();
            LeftPane.ApplyTheme();
            RightPane.ApplyTheme();
            _preview.ApplyTheme();
            _search.ApplyTheme();
            _diff.ApplyTheme();
            _ai.ApplyTheme();
            _system.ApplyTheme();
            _tools.ApplyTheme();
            _toolbar.Renderer = new FlatToolStripRenderer();
            foreach (ToolStripItem item in _toolbar.Items)
            {
                var b = item as ToolStripButton;
                if (b != null && b.Text != null) b.Image = RebuildGlyph(b);
            }
            Invalidate(true);
        }

        Image RebuildGlyph(ToolStripButton b)
        {
            // glyph images were generated with the previous palette; regenerate from tag cache
            string glyph = b.Tag as string;
            if (glyph == null) return b.Image;
            return GlyphIcon(glyph, 18);
        }

        // ------------------------------------------------------------ status & timers
        void UpdateStatus()
        {
            string path = ActivePane.CurrentPath == FilePane.ComputerPath ? "此电脑" : ActivePane.CurrentPath;
            _lblPath.Text = path;
            _lblSel.Text = ActivePane.SelectionSummary();
            if (string.IsNullOrEmpty(_lblSel.Text))
            {
                int n = ActivePane.List.Items.Count;
                _lblSel.Text = n + " 个项目";
            }
            _lblSel.ToolTipText = _lblSel.Text;
        }

        void Tick()
        {
            DateTime now = DateTime.Now;
            string[] week = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
            _lblClock.Text = now.ToString("MM-dd HH:mm:ss") + " " + week[(int)now.DayOfWeek].Replace("周", "");
            _lblClock.ToolTipText = now.ToString("yyyy-MM-dd HH:mm:ss") + " " + week[(int)now.DayOfWeek];

            Performance.Sample();
            _lblCpu.Text = "CPU " + Performance.CpuPercent.ToString("0") + "%";
            _lblMem.Text = "内存 " + Performance.MemoryPercent.ToString("0") + "%  " + ShortSize(Performance.MemoryUsed) + "/" + ShortSize(Performance.MemoryTotal);
            _lblMem.ToolTipText = "物理内存：" + Fmt.Size(Performance.MemoryUsed) + " / " + Fmt.Size(Performance.MemoryTotal);

            if (now.Second % 5 == 0)
            {
                string root = null;
                try
                {
                    if (ActivePane.CurrentPath != FilePane.ComputerPath) root = Path.GetPathRoot(ActivePane.CurrentPath);
                }
                catch { }
                if (!string.IsNullOrEmpty(root))
                {
                    try
                    {
                        var d = new DriveInfo(root);
                        if (d.IsReady)
                        {
                            _lblDisk.Text = root.TrimEnd('\\') + " " + ShortSize(d.TotalSize - d.TotalFreeSpace) + "/" + ShortSize(d.TotalSize) + " 可用 " + ShortSize(d.TotalFreeSpace);
                            _lblDisk.ToolTipText = root + " 已用 " + Fmt.Size(d.TotalSize - d.TotalFreeSpace) + "，共 " + Fmt.Size(d.TotalSize) + "，可用 " + Fmt.Size(d.TotalFreeSpace);
                        }
                    }
                    catch { }
                }
                else _lblDisk.Text = "磁盘 -";
            }
        }

        static string ShortSize(long bytes)
        {
            return Fmt.Size(bytes).Replace(" GB", "G").Replace(" MB", "M").Replace(" KB", "K").Replace(" B", "B");
        }

        void SchedulePreview()
        {
            var items = ActivePane.GetSelectedItems();
            _pendingPreview = items.Count == 1 ? items[0].FullPath : null;
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        // ------------------------------------------------------------ helpers
        void SetView(string mode)
        {
            LeftPane.SetViewMode(mode);
            RightPane.SetViewMode(mode);
            UpdateMenuChecks();
        }

        void SetGroup(string mode)
        {
            LeftPane.SetGroupMode(mode);
            RightPane.SetGroupMode(mode);
            UpdateMenuChecks();
        }

        void UpdateMenuChecks()
        {
            if (_viewMenu != null)
            {
                foreach (ToolStripItem it in _viewMenu.DropDownItems)
                {
                    var mi = it as ToolStripMenuItem;
                    if (mi == null) continue;
                    if (mi.Text == "大图标") mi.Checked = AppConfig.ViewMode == "large";
                    else if (mi.Text == "详细信息") mi.Checked = AppConfig.ViewMode == "details";
                    else if (mi.Text == "列表") mi.Checked = AppConfig.ViewMode == "list";
                    else if (mi.Text == "缩略图") mi.Checked = AppConfig.ViewMode == "thumb";
                    else if (mi.Text == "平铺") mi.Checked = AppConfig.ViewMode == "tile";
                }
            }
            if (_groupMenu != null)
            {
                foreach (ToolStripItem it in _groupMenu.DropDownItems)
                {
                    var mi = it as ToolStripMenuItem;
                    if (mi == null) continue;
                    if (mi.Text == "无分组") mi.Checked = AppConfig.GroupMode == "none";
                    else if (mi.Text == "按类型") mi.Checked = AppConfig.GroupMode == "type";
                    else if (mi.Text == "按修改日期") mi.Checked = AppConfig.GroupMode == "date";
                    else if (mi.Text == "按大小") mi.Checked = AppConfig.GroupMode == "size";
                }
            }
            if (_showHiddenItem != null) _showHiddenItem.Checked = AppConfig.ShowHidden;
            if (_navItem != null) _navItem.Checked = _navVisible;
            if (_panelItem != null) _panelItem.Checked = !_rootSplit.Panel2Collapsed;
            if (_secondPaneItem != null) _secondPaneItem.Checked = !_panesSplit.Panel2Collapsed;
            SyncLayoutButtons();
        }

        // 供工具栏按钮与自检使用：确保右侧面板展开并切到 AI 对话
        public void OpenAiTab()
        {
            ShowToolPanel(_tabAi);
            _ai.FocusInput();
        }

        public bool FunctionPanelExpanded { get { return !_rootSplit.Panel2Collapsed; } }

        // 自检用：导航树里是否存在某项（网络 / 控制面板 / 回收站）
        public bool HasNavItem(string text)
        {
            foreach (TreeNode n in _tree.Nodes) if (n.Text == text) return true;
            return false;
        }

        public string CurrentToolTab { get { return SelectedTabName(); } }

        // 自检用：模拟把文件拖到某个右侧标签，返回结果描述
        public string DropOnPanelForTest(string tabText, string[] files)
        {
            Theme.SideTabPage page = null;
            foreach (var p in new[] { _tabPreview, _tabSearch, _tabDiff, _tabAi, _tabSystem, _tabTools })
                if (p.Text == tabText) page = p;
            if (page == null) return "无此标签";
            OnPanelFilesDropped(page, files);
            string extra = page == _tabAi ? "，上下文 " + _ai.AttachedCount + " 个文件" : "";
            return "拖到「" + tabText + "」→ 当前页=" + SelectedTabName() + "，面板展开=" + FunctionPanelExpanded + extra;
        }

        public void CollapseFunctionPanelForTest()
        {
            if (!_rootSplit.Panel2Collapsed) ToggleFunctionPanel();
        }

        string SelectedTabName()
        {
            if (_tabs.SelectedTab == _tabPreview) return "preview";
            if (_tabs.SelectedTab == _tabSearch) return "search";
            if (_tabs.SelectedTab == _tabDiff) return "diff";
            if (_tabs.SelectedTab == _tabAi) return "ai";
            if (_tabs.SelectedTab == _tabSystem) return "system";
            if (_tabs.SelectedTab == _tabTools) return "tools";
            return "preview";
        }

        void OpenTools(string which)
        {
            ShowToolPanel(_tabTools);
            ActiveControl = _tools;
            _tools.ActivateSubTab(which);
            _tools.AttachSelection(ActivePane.GetSelectedPaths(), ActivePane.CurrentPath);
        }

        void RevealPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (Directory.Exists(path)) ActivePane.Navigate(path);
            else
            {
                ActivePane.Navigate(Path.GetDirectoryName(path));
                ActivePane.SelectPath(path);
            }
            ActivePane.Focus();
        }

        void SelectAll(FilePane pane)
        {
            foreach (ListViewItem it in pane.List.Items) it.Selected = true;
        }

        void InvertSelection(FilePane pane)
        {
            foreach (ListViewItem it in pane.List.Items) it.Selected = !it.Selected;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool editing = ActiveControl is TextBoxBase || ActiveControl is ComboBox || (ActiveControl != null && ActiveControl.Parent is TextBoxBase);
            if (!editing)
            {
                if (keyData == (Keys.Control | Keys.C)) { ActivePane.CopySelected(false); return true; }
                if (keyData == (Keys.Control | Keys.X)) { ActivePane.CopySelected(true); return true; }
                if (keyData == (Keys.Control | Keys.V)) { ActivePane.Paste(); return true; }
                if (keyData == (Keys.Control | Keys.I)) { InvertSelection(ActivePane); return true; }
                if (keyData == (Keys.Control | Keys.L)) { ActivePane.FocusAddress(); return true; }
                if (keyData == Keys.F4) { ActivePane.FocusAddress(); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.N)) { ActivePane.CreateFolder(); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.D1)) { SetView("large"); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.D2)) { SetView("details"); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.D3)) { SetView("list"); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.D4)) { SetView("thumb"); return true; }
                if (keyData == (Keys.Control | Keys.Shift | Keys.D5)) { SetView("tile"); return true; }
                if (keyData == (Keys.Alt | Keys.Left)) { ActivePane.GoBack(); return true; }
                if (keyData == (Keys.Alt | Keys.Right)) { ActivePane.GoForward(); return true; }
                if (keyData == (Keys.Alt | Keys.Up)) { ActivePane.GoUp(); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
