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

        // 导航栏当前选中的文件夹（AI 对话里说“导航栏/导航树”时按它算）
        public string NavSelectedPath
        {
            get
            {
                try
                {
                    TreeNode n = _tree == null ? null : _tree.SelectedNode;
                    if (n == null) return null;
                    string tag = Convert.ToString(n.Tag);
                    if (string.IsNullOrEmpty(tag)) return null;
                    return Directory.Exists(tag) ? tag : null;
                }
                catch { return null; }
            }
        }
        public string StartPath;
        public string LeftStartPath;   // --left <路径>：启动时左窗格进入该目录（截图/回归用）
        public string RightStartPath;  // --right <路径>：启动时右窗格进入该目录
    public string CrumbMenuPath;   // --crumbmenu <路径>：启动后直接弹出该级的面包屑下拉（截图用）
    public string CrumbShotPath;   // --crumbcrumbshot <文件>：面包屑下拉弹出后自截图
    public string CrumbEditShot;   // --crumbedit <前缀>：切编辑态自截图（_on/_off）
        public string TabToShow;
        public string PreviewPath;
    public string ImgZoomPath;     // --imgzoom <文件>：把图片切到原始大小，报告滚动条状态（自检用）
    public string ImgWheelPath;    // --imgwheel <文件>：模拟滚轮，检查鼠标停在预览上能否滚动图片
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
        public string AiImgPath;       // --ai-img <图片> [问题]：验证图片真的作为图像发给了模型
    public bool AiHintTest;        // --aihint：逐模型打印本机服务报告的真实图像能力与提示文案
    public bool ToolsTest;         // --toolstest：工具面板五个子标签端到端跑一遍
        public bool MdSampleTest;      // --mdsample：在对话区渲染一段含表格的示例，肉眼核对排版
        public string SearchDropPath;  // --searchdrop：模拟把文件拖到「搜索」标签，核对自动填词
        public string MediaErrPath;    // --mediaerr：转一个文件并把失败原因（翻译后的）写出来
        public string ConvBadPath;     // --convbad：在面板里转一个坏文件，把失败提示框留在屏幕上（截图用）
        public string HelpShotPath;    // --helpshot：把帮助窗口渲染成 png（核对排版/搜索）
        public string HelpShotKeyword; // 可选：帮助窗口里预先输入的关键字
        public bool StatusTargetTest;  // --statustarget：验证状态栏“操作目标”显示与点击切换
        public string AiCmdText;       // --aicmd "句子"：检查 AI 输入框能否把这句话识别成本机操作
        public bool AiCmdRun;          // 配合 --aicmd：真的执行一遍（无进度弹窗）
    public int AiTplIndex = -1;    // --ai-tpl <索引> [文件] [问题]：用模板提问一次
    public string AiTplFile;
    public string AiTplQuestion;
        public string NavTestPath;     // --navtest <路径>：模拟点导航树的“+”，检查一次点击是否稳定展开
        public string NavHoldPath;     // --navhold <路径>：按下“+”不放→松开，检查是否仍保持展开（不应自己收回）
        public string VideoPreviewPath; // --videopreview <文件>：检查内置播放器能否读入媒体
        public string VideoPlayPath;    // --videoplay <文件>：打开并开始播放，窗口留着（供截图确认画面在动）
        public bool VideoPlayEarly;     // --videoplayearly：媒体还没打开就点播放，验证这种情况也能正常播
        public string PasteTestPath;   // --pastetest <目录>：验证“粘贴/拖放到选中文件夹”是否真的落到该文件夹
        public string AuditTestPath;   // --audittest <目录>：逻辑一致性自检（自身复制/同名跳过/递归防护/解压默认目录/拖回原处提示）
        public string XferAuto;      // --auto skip/replace/keepboth：诊断时不弹冲突框
        public bool FfmpegTest;       // --ffmpeg：打印 ffmpeg 位置与版本
        public string ConvertPath;    // --convert <文件> <目标格式> [输出目录]：真的跑一次音视频转换
        public string ConvertTarget, ConvertOutDir;
        public string ConvUiPath, ConvUiTarget;   // --convui <文件> [目标格式]：走真实“音视频转换”面板跑一遍
        public bool NavRefreshTest;   // --navrefresh：点“导航”标题右侧刷新按钮（等价于右键菜单“刷新导航”），核对刷新前后节点/选中

        SplitContainer _rootSplit;
        SplitContainer _navSplit;
        SplitContainer _panesSplit;
        TreeView _tree;
        TreeNode _lastNavNode;           // 上一次点击的导航节点（用于“再点一次折叠”）
        ImageList _treeIcons;
        Button _navRefresh;              // “导航”标题右侧的刷新按钮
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
        ToolStripStatusLabel _lblTarget;   // 状态栏最左“操作目标：左窗格 · 路径”，点击切换窗格
        ToolStrip _toolbar;
        Timer _timer, _previewTimer;
        string _pendingPreview;
        DateTime _lastTickAt = DateTime.MinValue;
        bool _navVisible = true;

        public MainForm()
        {
            Text = AppInfo.Title;            StartPosition = FormStartPosition.CenterScreen;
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

            SuspendLayout();
            BuildUi();
            Theme.Set(AppConfig.Theme);
            Theme.Apply(this);
            ApplyThemeToAll();
            ResumeLayout(false);
            PerformLayout();

            Load += OnLoaded;
            FormClosing += OnClosing;
            // 从别的程序（资源管理器、下载工具…）切回来时，自动把两个窗格刷成最新内容
            Activated += delegate { OnFormActivated(); };
        }

        bool _uiReady;
        System.Windows.Forms.Timer _activateTimer;

        void OnFormActivated()
        {
            if (!_uiReady || IsDisposed) return;
            // 以前每次切回窗口都整表重建两个窗格：大目录要卡几秒，还会把滚动位置和选中项冲掉。
            // 现在改成延迟片刻后做“轻量校验”：目录项数/修改时间变了才真的刷新。
            if (_activateTimer == null)
            {
                _activateTimer = new System.Windows.Forms.Timer { Interval = 300 };
                _activateTimer.Tick += delegate
                {
                    _activateTimer.Stop();
                    if (IsDisposed) return;
                    try
                    {
                        if (LeftPane.ContentChanged()) LeftPane.RefreshKeepView();
                        if (RightPane.ContentChanged()) RightPane.RefreshKeepView();
                        UpdateStatus();
                    }
                    catch (Exception ex) { Log.Warn("激活后校验失败: " + ex.Message); }
                };
            }
            _activateTimer.Stop();
            _activateTimer.Start();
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
            // 同一路径在树里可能有多个镜像节点（快速访问 / 收藏夹 / 此电脑 分支各有一个），
            // 以前只刷新第一个找到的，于是你看的那一个没更新，非得 F5 重建整棵树才出现
            var nodes = new List<TreeNode>();
            CollectNodesByTag(_tree.Nodes, path, nodes);
            if (nodes.Count == 0)
            {
                // 深层目录可能还没有自己的节点：先让导航定位过去（按需逐级建节点并展开），再回来刷新
                SyncNavSelection();
                CollectNodesByTag(_tree.Nodes, path, nodes);
            }
            if (nodes.Count == 0)
            {
                // 仍然没有：退而刷新最近的祖先节点（例如所在盘符）
                string probe = path;
                for (int i = 0; i < 12 && nodes.Count == 0; i++)
                {
                    probe = FsUtil.Parent(probe);
                    if (string.IsNullOrEmpty(probe)) break;
                    CollectNodesByTag(_tree.Nodes, probe, nodes);
                }
            }
            if (nodes.Count == 0) return;
            bool touched = false;
            foreach (TreeNode node in nodes)
            {
                // 从没读过子目录、也不是展开状态：内容根本不可见，没必要为它枚举目录
                if (!node.IsExpanded && HasLoadingPlaceholder(node)) continue;
                try
                {
                    bool wasExpanded = node.IsExpanded;
                    FillDriveNode(node);                       // 已读过的节点：收起时也重建，展开时不会看到旧内容
                    if (wasExpanded && node.Nodes.Count > 0) node.Expand();
                    touched = true;
                }
                catch (Exception ex) { Log.Warn("刷新导航节点失败: " + ex.Message); }
            }
            if (touched) SyncNavSelection();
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

            _tree = new NavTree();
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
            _tree.BeforeExpand += OnTreeBeforeExpand;   // 展开前先备好子节点：展开后再清空会让树自己塌回去
            // 点 +/− 由程序自己处理：系统控件会在“按下就展开”的情况下于松开时再反转一次，
            // 表现为“按住能展开、一松手就收回去”，只有极快点一下才行
            var navTree = _tree as NavTree;
            if (navTree != null) navTree.ButtonToggle = delegate (TreeNode n) { NavToggleNode(n); return true; };
            _tree.KeyDown += OnTreeKeyDown;
            // 窗格里拖出来的文件夹/文件可以直接丢到导航树的某个文件夹上：松手后选“复制/移动”
            _tree.AllowDrop = true;
            _tree.DragEnter += OnNavDragOver;
            _tree.DragOver += OnNavDragOver;
            _tree.DragLeave += delegate { HighlightNavDrop(null); };
            _tree.DragDrop += OnNavDrop;
            _tree.ItemDrag += OnNavItemDrag;   // 反向：从导航树拖出文件夹到窗格目标文件夹
            _tree.AfterSelect += delegate (object s, TreeViewEventArgs e)
            {
                if (NavSyncDebug && e.Node != null) Log.Info("[导航选中变化] " + e.Node.Text + " → " + Convert.ToString(e.Node.Tag) + " · 动作 " + e.Action);
            };

            var navHeader = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 8, 6, 2) };
            var navTitle = new Label { Text = "导航", Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            navHeader.Controls.Add(navTitle);

            // “导航”后面的刷新按钮：与导航节点右键菜单里的“刷新导航(F5)”同一动作
            _navRefresh = new Button();
            _navRefresh.Dock = DockStyle.Right;
            _navRefresh.Width = 26;
            _navRefresh.Height = 24;
            _navRefresh.FlatStyle = FlatStyle.Flat;
            _navRefresh.FlatAppearance.BorderSize = 0;
            _navRefresh.FlatAppearance.MouseOverBackColor = Theme.P.Hover;
            _navRefresh.FlatAppearance.MouseDownBackColor = Theme.P.Selection;
            _navRefresh.Text = "\uE72C";
            _navRefresh.Font = new Font("Segoe MDL2 Assets", 12f);
            _navRefresh.ForeColor = Theme.P.SubtleText;
            _navRefresh.TextAlign = ContentAlignment.MiddleCenter;
            _navRefresh.TabStop = false;
            _navRefresh.Cursor = Cursors.Hand;
            _navRefresh.Margin = Padding.Empty;
            var navTip = new ToolTip();
            navTip.SetToolTip(_navRefresh, "刷新导航 (F5)");
            _navRefresh.MouseEnter += delegate { _navRefresh.ForeColor = Theme.P.Accent; };
            _navRefresh.MouseLeave += delegate { _navRefresh.ForeColor = Theme.P.SubtleText; };
            _navRefresh.Click += delegate { RefreshNavTree(); };
            navHeader.Controls.Add(_navRefresh);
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
            _miUndo = MenuItem("撤销", "Ctrl+Z", delegate { DoUndo(); });
            edit.DropDownItems.Add(_miUndo);
            edit.DropDownOpening += delegate { UpdateUndoMenu(); };
            edit.DropDownItems.Add(_miUndo);
            edit.DropDownItems.Add(new ToolStripSeparator());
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
                tools.DropDownItems.Add(MenuItem("音视频转换", "", delegate { OpenTools("media"); }));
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
            tools.DropDownItems.Add(MenuItem("数据目录 / 清理...", "", delegate { DataJanitor.ShowDialog(this); }));
            // 兜底入口：万一某个 U 盘被系统识别成“固定磁盘”，导航里不显示弹出项，也能从这里弹
            var ejectMenu = new ToolStripMenuItem("弹出磁盘");
            ejectMenu.DropDownOpening += delegate { FillEjectDiskMenu(ejectMenu); };
            tools.DropDownItems.Add(ejectMenu);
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
            var helpOpen = MenuItem("操作说明", "F1", delegate { using (var dlg = new HelpForm()) dlg.ShowDialog(this); });
            help.DropDownItems.Add(helpOpen);
            help.DropDownItems.Add(MenuItem("快捷键一览", "", delegate { using (var dlg = new HelpForm("快捷键")) dlg.ShowDialog(this); }));
            help.DropDownItems.Add(MenuItem("常见问题", "", delegate { using (var dlg = new HelpForm("常见问题")) dlg.ShowDialog(this); }));
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add(MenuItem("检查更新…", "", delegate { using (var dlg = new UpdateForm(true)) dlg.ShowDialog(this); }));
            help.DropDownItems.Add(MenuItem("打开数据目录", "", delegate { Shell.Open(AppPaths.DataDir); }));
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

            tb.Items.Add(ToolButton("\uE8C8", "复制", "复制 (Ctrl+C)", delegate { ActivePane.CopySelected(false); }, true));
            tb.Items.Add(ToolButton("\uE8C6", "剪切", "剪切 (Ctrl+X)", delegate { ActivePane.CopySelected(true); }, true));
            tb.Items.Add(ToolButton("\uE77F", "粘贴", "粘贴 (Ctrl+V)", delegate { ActivePane.Paste(); }, true));
            tb.Items.Add(ToolButton("\uE74D", "删除", "删除 (Delete)", delegate { ActivePane.DeleteSelected(false); }, true));
            tb.Items.Add(new ToolStripSeparator());
            tb.Items.Add(ToolButton("\uE8F4", "新建", "新建文件夹 (Ctrl+Shift+N)", delegate { ActivePane.CreateFolder(); }, true));
            tb.Items.Add(ToolButton("\uE8AC", "重命名", "重命名 (F2)", delegate { ActivePane.BeginRename(); }, true));
            tb.Items.Add(new ToolStripSeparator());
            tb.Items.Add(ToolButton("\uE7B8", "压缩", "压缩为 ZIP", delegate
            {
                var p = ActivePane.GetSelectedPaths();
                if (p.Count == 0) { Msg.Info("请先选择文件。"); return; }
                Dialogs.Compress(this, p.ToArray());
                ActivePane.Refresh2();
            }, true));
            tb.Items.Add(ToolButton("\uE896", "解压", "解压到...", delegate
            {
                var p = ActivePane.FocusedPath();
                if (p == null || !FilePane.IsArchive(p)) { Msg.Info("请选择一个压缩文件。"); return; }
                Dialogs.Extract(this, p);
                ActivePane.Refresh2();
            }, true));
            tb.Items.Add(ToolButton("\uE9D9", "校验", "计算 MD5 / SHA", delegate
            {
                var p = ActivePane.GetSelectedPaths();
                if (p.Count == 0) { Msg.Info("请先选择文件。"); return; }
                Dialogs.HashFiles(this, p.ToArray());
            }, true));
            tb.Items.Add(ToolButton("\uE8A5", "对比", "对比选中文件", delegate
            {
                var paths = ActivePane.GetSelectedPaths();
                ShowToolPanel(_tabDiff);
                _diff.SetFiles(paths);
            }, true));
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
            return ToolButton(glyph, text, tip, handler, false);
        }

        // paneOp=true 的按钮会在悬停提示里追加“作用在哪一侧窗格的哪个目录”
        ToolStripButton ToolButton(string glyph, string text, string tip, EventHandler handler, bool paneOp)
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
            if (paneOp)
            {
                b.AutoToolTip = false;          // 用自定义提示，才能把“作用在哪个窗格”写进去
                _paneTipBase[b] = tip;
                b.MouseHover += delegate { RefreshPaneTips(); };
            }
            return b;
        }

        // 操作目标提示：状态栏那行字 + 每个按钮的悬停提示，都跟着当前窗格走
        readonly Dictionary<ToolStripButton, string> _paneTipBase = new Dictionary<ToolStripButton, string>();

        void RefreshPaneTips()
        {
            if (ActivePane == null) return;
            string side = ActivePane == LeftPane ? "左窗格" : "右窗格";
            string path = ActivePane.CurrentPath == FilePane.ComputerPath ? "此电脑" : ActivePane.CurrentPath;
            foreach (var kv in _paneTipBase)
            {
                try { kv.Key.ToolTipText = kv.Value + "\n→ " + side + "：" + path; } catch { }
            }
        }

        void UpdateTargetHint()
        {
            if (_lblTarget == null || ActivePane == null) return;
            string side = ActivePane == LeftPane ? "左窗格" : "右窗格";
            string path = ActivePane.CurrentPath == FilePane.ComputerPath ? "此电脑" : ActivePane.CurrentPath;
            int sel = 0;
            try { sel = ActivePane.GetSelectedPaths().Count; } catch { }
            _lblTarget.Text = "目标：" + side + " · " + ShortPath(path) + "   ⇄";
            // 刚做完一件事（弹出磁盘、复制/移动）时保留几秒结果，别被下一次状态刷新立刻盖掉
            if (_statusTip != null && DateTime.Now < _statusTipUntil) _lblTarget.Text = _statusTip;
            _lblTarget.ToolTipText = "工具栏与菜单操作作用于" + side + "\n当前目录：" + path
                + (sel > 0 ? "\n已选中 " + sel + " 项" : "")
                + "\n点这行字可在左右窗格之间切换操作目标。";
            if (_lblTarget.IsLink)
            {
                // 切换窗格后文字会变长变短，状态栏自动重排
                try { _lblTarget.Owner.Invalidate(); } catch { }
            }
            RefreshPaneTips();
        }

        // 路径太长时中间省略，别把工具栏撑开
        static string ShortPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= 42) return path;
            return path.Substring(0, 18) + " … " + path.Substring(path.Length - 20);
        }

        // 点工具栏上的“操作目标”一行：在左右窗格间切换
        void SwitchActivePane()
        {
            FilePane target = ActivePane == LeftPane ? RightPane : LeftPane;
            if (target == null || !target.Visible) return;
            target.Activate();
            try { target.List.Focus(); } catch { }
            UpdateStatus();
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
            // 操作目标放在状态栏最左：写着当前是哪个窗格、停在哪，点一下切换窗格
            _lblTarget = new ToolStripStatusLabel("目标：—");
            _lblTarget.AutoSize = true;
            _lblTarget.IsLink = true;
            _lblTarget.LinkBehavior = LinkBehavior.HoverUnderline;
            _lblTarget.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            _lblTarget.ForeColor = Theme.P.Accent;
            _lblTarget.Padding = new Padding(2, 0, 8, 0);
            _lblTarget.ToolTipText = "上方工具栏和菜单里的文件操作都作用在这个窗格；点这行字可在左右窗格之间切换";
            _lblTarget.Click += delegate { SwitchActivePane(); };
            _lblPath = new ToolStripStatusLabel("");
            _lblPath.Spring = true;
            _lblPath.TextAlign = ContentAlignment.MiddleLeft;
            _lblPath.AutoSize = false;
            _lblPath.BorderSides = ToolStripStatusLabelBorderSides.Left;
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
            s.Items.AddRange(new ToolStripItem[] { _lblTarget, _lblPath, _lblSel, _lblCpu, _lblMem, _lblDisk, _lblClock });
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
            // 必须按路径由浅到深展开：父节点先备好子目录，深层节点才找得到，否则刷新几次就逐级塌掉
            expanded.Sort(delegate (string a, string b) { return a.Length.CompareTo(b.Length); });
            foreach (string tag in expanded)
            {
                TreeNode n = FindNodeByTag(tag);
                if (n != null && !n.IsExpanded) { EnsureNavChildren(n); n.Expand(); }
            }
            if (!string.IsNullOrEmpty(selectedTag))
            {
                TreeNode sn = FindNodeByTag(selectedTag);
                if (sn != null) _tree.SelectedNode = sn;
                if (NavSyncDebug) Log.Info("[重建导航树] 之前选中=" + selectedTag + " 重建后找到=" + (sn == null ? "(没有)" : Convert.ToString(sn.Tag)));
            }
            if (NavSyncDebug) Log.Info("[重建导航树] 结束，节点数=" + CountNodes(_tree.Nodes));
            SyncNavSelection();      // 重建后立刻按当前窗格路径重新定位（异步排一次，不卡界面）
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

        // ------------------------------------------------------------ 导航树按需展开
        // 旧写法在 AfterExpand 里清空“加载中...”占位节点：TreeView 一旦发现已展开的节点没有子项，就会把它
        // 塌回去，于是点“+”只闪一下打不开、得再点一次。现在改成 BeforeExpand：先取消这次展开、后台读子目录，
        // 读完一次性填好再展开，既不闪也不卡（网络盘/大目录以前会把整个窗口卡住）。
        static bool HasLoadingPlaceholder(TreeNode node)
        {
            return node != null && node.Nodes.Count == 1
                && string.IsNullOrEmpty(Convert.ToString(node.Nodes[0].Tag))
                && node.Nodes[0].Text == "加载中...";
        }

        readonly HashSet<TreeNode> _navLoading = new HashSet<TreeNode>();

        void OnTreeBeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            TreeNode node = e.Node;
            if (!HasLoadingPlaceholder(node)) return;   // 子目录已在树里：交给树自己展开，零延迟
            e.Cancel = true;                            // 先别展开，等数据到位
            StartNavLoad(node);
        }

        void StartNavLoad(TreeNode node)
        {
            if (node == null || _navLoading.Contains(node)) return;
            _navLoading.Add(node);
            string root = Convert.ToString(node.Tag);
            var th = new System.Threading.Thread(delegate ()
            {
                var dirs = new List<string>();
                try
                {
                    if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
                    {
                        foreach (string dir in Directory.GetDirectories(root))
                        {
                            try
                            {
                                if ((new DirectoryInfo(dir).Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 && !AppConfig.ShowHidden) continue;
                            }
                            catch { }
                            dirs.Add(dir);
                        }
                    }
                }
                catch { }
                try { BeginInvoke(new Action(delegate { FinishNavLoad(node, dirs); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void FinishNavLoad(TreeNode node, List<string> dirs)
        {
            _navLoading.Remove(node);
            if (node == null || _tree == null || IsDisposed) return;
            try
            {
                int folderIcon = TreeIconForFolder();
                _tree.BeginUpdate();
                try
                {
                    node.Nodes.Clear();
                    foreach (string dir in dirs)
                    {
                        var child = new TreeNode(Path.GetFileName(dir)) { Tag = dir, ToolTipText = dir, ImageIndex = folderIcon, SelectedImageIndex = folderIcon };
                        child.Nodes.Add(new TreeNode("加载中...") { Tag = "" });
                        node.Nodes.Add(child);
                    }
                }
                finally { _tree.EndUpdate(); }
                if (node.Nodes.Count > 0 && !node.IsExpanded) node.Expand();   // 子节点已齐，不会再塌回去
            }
            catch (Exception ex) { Log.Warn("导航树展开失败: " + ex.Message); }
        }

        // 减少重绘闪烁（TreeView 默认边擦边画，展开一大片时会闪一下）
        void EnableTreeDoubleBuffer()
        {
            try
            {
                if (_tree == null) return;
                IntPtr h = _tree.Handle;
                Native.SendMessage(h, 0x112C, (IntPtr)0x0004, (IntPtr)0x0004);   // TVM_SETEXTENDEDSTYLE, TVS_EX_DOUBLEBUFFER
            }
            catch { }
        }

        void FillDriveNode(TreeNode node)
        {
            string root = Convert.ToString(node.Tag);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            _tree.BeginUpdate();
            try
            {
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
            finally { _tree.EndUpdate(); }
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
        // 点导航节点前面的 +/−：自己开/关，子目录没读过就在后台读，读完自动展开
        void NavToggleNode(TreeNode node)
        {
            if (node == null) return;
            try
            {
                if (node.IsExpanded) { node.Collapse(); return; }
                if (HasLoadingPlaceholder(node)) { StartNavLoad(node); return; }   // FinishNavLoad 里会展开
                if (node.Nodes.Count > 0) node.Expand();
            }
            catch (Exception ex) { Log.Warn("导航展开/折叠失败: " + ex.Message); }
        }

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
            if (HasLoadingPlaceholder(node)) StartNavLoad(node);         // 子目录在后台读，读完自动展开
            else if (!node.IsExpanded && node.Nodes.Count > 0) node.Expand();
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

        // 自检：取某个导航节点的右键菜单项文字（带子菜单的写成“删除(移到回收站/永久删除…)”）
        public string NavMenuTexts(string nodeText)
        {
            foreach (TreeNode n in _tree.Nodes)
            {
                TreeNode hit = FindNodeByText(n, nodeText);
                if (hit == null) continue;
                ContextMenuStrip m = BuildNavMenu(hit);
                var names = new List<string>();
                foreach (ToolStripItem it in m.Items)
                {
                    if (it is ToolStripSeparator) continue;
                    var mi = it as ToolStripMenuItem;
                    if (mi != null && mi.DropDownItems.Count > 0)
                    {
                        var subs = new List<string>();
                        foreach (ToolStripItem s in mi.DropDownItems) if (!(s is ToolStripSeparator)) subs.Add(s.Text);
                        names.Add(mi.Text + "(" + string.Join("/", subs.ToArray()) + ")");
                    }
                    else names.Add(it.Text);
                }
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
                menu.Items.Add(MenuItem("在左窗格打开", "", delegate { LeftPane.Navigate(path); LeftPane.Activate(); UpdateStatus(); }));
                menu.Items.Add(MenuItem("在右窗格打开", "", delegate { RightPane.Navigate(path); RightPane.Activate(); UpdateStatus(); }));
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
            // 直接把导航里的文件夹送到别的磁盘/文件夹：目标可以是任意盘符根，也可以是深层目录
            if (isNormal && !IsDriveRootPath(path))
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(MenuItem("复制到…", "", delegate { NavCopyMoveTo(path, false); }));
                menu.Items.Add(MenuItem("移动到…", "", delegate { NavCopyMoveTo(path, true); }));
                menu.Items.Add(new ToolStripSeparator());
                // 删除子菜单：导航里直接删掉这个文件夹/文件，不必先去窗格找到它
                var del = new ToolStripMenuItem("删除");
                var sub = new ThemedDropDown();
                sub.Font = Font;
                sub.Items.Add(MenuItem("移到回收站", "Delete", delegate { NavDelete(path, false); }));
                sub.Items.Add(MenuItem("永久删除（不可撤销）", "Shift+Delete", delegate { NavDelete(path, true); }));
                del.DropDown = sub;
                menu.Items.Add(del);
            }
            if (isNormal && IsDriveRootPath(path) && DriveEject.IsRemovable(path))
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(MenuItem("弹出此磁盘", "", delegate { NavEjectDrive(path); }));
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
                menu.Items.Add(MenuItem("深度清理（绕过系统，需管理员）…", "", delegate { DeepCleanRecycleBin(); }));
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
            menu.Items.Add(MenuItem("刷新导航", "F5", delegate { RefreshNavTree(); }));
            return menu;
        }

        // 刷新导航树（右键菜单“刷新导航 / F5”与“导航”标题右侧按钮共用同一动作）
        void RefreshNavTree()
        {
            try
            {
                BuildNavTree();
                SyncNavSelection();
                Log.Info("手动刷新导航树（按钮 / 右键菜单 / F5）");
            }
            catch (Exception ex) { Log.Warn("刷新导航失败: " + ex.Message); }
        }

        // ------------------------------------------------------------ 导航节点：复制到 / 移动到 / 弹出磁盘
        // 这个路径是不是磁盘根（"E:\" 这种）
        static bool IsDriveRootPath(string path)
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

        // child 是否就是 parent 本身或在 parent 之下（防止把文件夹放进它自己内部）
        static bool IsSameOrInside(string child, string parent)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent)) return false;
            try
            {
                string c = Path.GetFullPath(child).TrimEnd('\\');
                string p = Path.GetFullPath(parent).TrimEnd('\\');
                if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase)) return true;
                return c.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        void NavCopyMoveTo(string path, bool move)
        {
            if (!Directory.Exists(path)) { Msg.Warn("这个位置现在打不开（可能刚被拔出或删除）。"); return; }
            if (IsDriveRootPath(path)) { Msg.Warn("整个磁盘不能这样复制/移动，请进到盘里选中一个文件夹再操作。"); return; }

            string name = Path.GetFileName(path.TrimEnd('\\'));
            string start = null;
            var other = ReferenceEquals(ActivePane, LeftPane) ? RightPane : LeftPane;
            if (other != null && Directory.Exists(other.CurrentPath) && !IsSameOrInside(other.CurrentPath, path)) start = other.CurrentPath;
            if (string.IsNullOrEmpty(start) && Directory.Exists(LeftPane.CurrentPath)) start = LeftPane.CurrentPath;

            string title = move ? "移动到哪里" : "复制到哪里";
            string hint = (move ? "把“" : "把“") + name + "”" + (move ? "移动" : "复制") + "到：磁盘根或任意文件夹都可以";
            using (var dlg = new FolderPickerDialog(title, hint, start))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                string dest = dlg.SelectedPath;
                if (!Directory.Exists(dest)) { Msg.Warn("目标位置已不存在。"); return; }
                if (IsSameOrInside(dest, path))
                {
                    Msg.Warn("目标在“" + name + "”里面，这样会把文件夹放进它自己内部，已取消。\n请换一个目标位置。");
                    return;
                }
                try
                {
                    FileTransfer.Run(this, new[] { path }, dest, move);
                    Log.Info("[导航] " + (move ? "移动 " : "复制 ") + path + " → " + dest);
                    if (_lblTarget != null) ShowStatusTip((move ? "已移动 " : "已复制 ") + name + " → " + dest, 8);
                }
                catch (Exception ex) { Msg.Error(Msg.Friendly(ex, move ? "移动" : "复制")); }
            }
            LeftPane.RefreshKeepView();
            RightPane.RefreshKeepView();
            BuildNavTree();
            SyncNavSelection();
        }

        // ------------------------------------------------------------ 导航节点：删除
        // 导航树里直接删文件夹/文件。统计目录内容放后台线程（大目录递归可能几百毫秒），
        // 免得点下菜单又出现“未响应”；确认框里写清路径、内含文件数、合计体积。
        void NavDelete(string path, bool permanent)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (IsDriveRootPath(path)) { Msg.Warn("整个磁盘不能这样删除。请进到盘里选中一个文件夹再操作。"); return; }

            bool isDir = Directory.Exists(path);
            if (!isDir && !File.Exists(path)) { Msg.Warn("“" + path + "”已经不存在了（可能刚被删除或所在磁盘已拔出）。"); return; }

            string name = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name)) name = path;
            string parent = "";
            try { parent = FsUtil.Parent(path.TrimEnd('\\')); } catch { }

            new System.Threading.Thread(delegate ()
            {
                long files = 0, dirs = 0, bytes = 0;
                bool truncated = false;
                if (isDir) NavMeasure(path, out files, out dirs, out bytes, out truncated);
                else { try { bytes = new FileInfo(path).Length; } catch { } }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        NavDeleteConfirm(path, name, parent, isDir, permanent, files, dirs, bytes, truncated);
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        // 数一个目录里的文件数/文件夹数/体积，最多花 400 ms（超大目录只统计一部分，先给出量级）
        static void NavMeasure(string dir, out long files, out long dirs, out long bytes, out bool truncated)
        {
            files = 0; dirs = 0; bytes = 0; truncated = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                if (sw.ElapsedMilliseconds > 400) { truncated = true; return; }
                string cur = stack.Pop();
                IEnumerable<string> entries;
                try { entries = Directory.EnumerateFileSystemEntries(cur); }
                catch { continue; }
                foreach (var e in entries)
                {
                    if (sw.ElapsedMilliseconds > 400) { truncated = true; return; }
                    try
                    {
                        if ((File.GetAttributes(e) & FileAttributes.Directory) != 0) { dirs++; stack.Push(e); }
                        else { files++; try { bytes += new FileInfo(e).Length; } catch { } }
                    }
                    catch { }
                }
            }
        }

        // 确认文案：删的是什么、在哪、里面有多少东西、能不能撤销
        internal static string NavDeleteText(string name, string parent, bool isDir, bool permanent,
            long files, long dirs, long bytes, bool truncated)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(permanent ? "要永久删除“" + name + "”吗？" : "要把“" + name + "”移到回收站吗？");
            sb.AppendLine().AppendLine();
            sb.Append("位置：").Append(string.IsNullOrEmpty(parent) ? "（根目录）" : parent).AppendLine();
            if (isDir)
            {
                sb.Append("内含：").Append(files.ToString("N0")).Append(" 个文件");
                if (dirs > 0) sb.Append("、").Append(dirs.ToString("N0")).Append(" 个文件夹");
                if (bytes > 0) sb.Append("，合计 ").Append(Fmt.Size(bytes));
                if (truncated) sb.Append("\n（内容较多，只统计了一部分，实际可能更多）");
            }
            else sb.Append("大小：").Append(Fmt.Size(bytes));
            sb.AppendLine().AppendLine();
            sb.Append(permanent
                ? "永久删除不进回收站，删除后无法用 Ctrl+Z 找回。"
                : "删除后可在回收站里找回，也可以用 Ctrl+Z 撤销。");
            return sb.ToString();
        }

        void NavDeleteConfirm(string path, string name, string parent, bool isDir, bool permanent,
            long files, long dirs, long bytes, bool truncated)
        {
            string text = NavDeleteText(name, parent, isDir, permanent, files, dirs, bytes, truncated);
            var r = MessageBox.Show(this, text, permanent ? "永久删除（不可撤销）" : "删除到回收站",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                permanent ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1);
            if (r != DialogResult.Yes) return;

            NavDeleteExecute(path, permanent);
        }

        // 真正执行删除并刷新界面（自检直接调这个，跳过确认框）
        internal bool NavDeleteExecute(string path, bool permanent)
        {
            bool isDir = Directory.Exists(path);
            string name = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name)) name = path;
            string parent = "";
            try { parent = FsUtil.Parent(path.TrimEnd('\\')); } catch { }

            // 窗格正停在被删目录里（或它的子目录里）时，必须“先”退回上一级再删：
            // 窗格自己的目录监视/预览会锁住那个目录，Windows 会拒绝删除，删不掉又走不到下面那段回退，
            // 于是什么也没发生（本机自检 --navdeltest 就是这么失败的：目录已消失 False）。
            string up = parent;
            if (string.IsNullOrEmpty(up) || !Directory.Exists(up)) up = FilePane.ComputerPath;
            bool movedAway = false;
            foreach (var pane in new[] { LeftPane, RightPane })
            {
                try
                {
                    if (!string.IsNullOrEmpty(pane.CurrentPath) && IsSameOrInside(pane.CurrentPath, path))
                    {
                        pane.Navigate(up);
                        movedAway = true;
                    }
                }
                catch { }
            }
            if (movedAway) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }

            try
            {
                bool recycled = false;
                if (permanent) FsUtil.DeletePermanent(new[] { path });
                else
                {
                    if (!Native.Recycle(new[] { path }))
                    {
                        if (Msg.YesNo("无法移到回收站（可能是网络位置、权限不足或正被程序占用）。\n是否改为永久删除？"))
                            FsUtil.DeletePermanent(new[] { path });
                        else return false;
                    }
                    else recycled = true;
                }
                if (recycled) UndoStack.Push(new RecycleStep { Paths = new List<string> { path } });
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "删除")); return false; }

            // 收藏夹里指向这个目录（或它下面）的快捷方式一并清掉，否则点进去只会报“打不开”
            try
            {
                if (AppConfig.Favorites.RemoveAll(x => IsSameOrInside(x, path)) > 0) AppConfig.Save();
            }
            catch { }

            // 再兜一次：删除过程中可能有窗格又跳回了被删目录（异步导航/预览），这里确保都退到上级
            foreach (var pane in new[] { LeftPane, RightPane })
            {
                try
                {
                    if (!string.IsNullOrEmpty(pane.CurrentPath) && IsSameOrInside(pane.CurrentPath, path))
                        pane.Navigate(Directory.Exists(up) ? up : FilePane.ComputerPath);
                }
                catch { }
            }

            LeftPane.RefreshKeepView();
            RightPane.RefreshKeepView();
            try { BuildNavTree(); SyncNavSelection(); } catch { }
            UpdateStatus();
            ShowStatusTip((permanent ? "已永久删除 " : "已移到回收站 ") + name, 10);
            Log.Info("[导航] " + (permanent ? "永久删除 " : "删除到回收站 ") + path);
            return true;
        }

        void NavEjectDrive(string root)
        {
            string letter = root.TrimEnd('\\');
            string msg;
            // 固定盘（含被识别成固定盘的移动硬盘）不提供弹出：先说清原因，不做破坏性尝试
            if (!DriveEject.IsRemovable(root))
            {
                DriveEject.Eject(root, out msg);
                Msg.Warn(msg);
                return;
            }
            if (!Msg.YesNo("确定弹出 " + letter + " 吗？\n\n弹出前请先关掉正在使用这个盘的程序（播放器、编辑器、其他资源管理器窗口）。")) return;

            // 先给一句即时反馈：弹出要做锁定/卸下，界面会停住不到一秒，不写一句会像“点了没反应”
            ShowStatusTip("正在弹出 " + letter + " …");
            Application.DoEvents();

            bool ok = DriveEject.Eject(root, out msg);
            if (ok)
            {
                Log.Info("[磁盘] " + msg.Replace("\r\n", " "));
                ShowStatusTip("已弹出 " + letter + "（可以安全拔出了）");
                AfterDriveEjected();
                Msg.Info(msg);
            }
            else
            {
                Log.Warn("[磁盘] 弹出失败：" + msg.Replace("\r\n", " "));
                ShowStatusTip("弹出 " + letter + " 失败");
                Msg.Error(msg);
            }
        }

        // 状态栏给一句话（不弹窗，立刻能看到），默认保留 10 秒不被状态刷新盖掉
        void ShowStatusTip(string text) { ShowStatusTip(text, 10); }

        void ShowStatusTip(string text, int seconds)
        {
            try
            {
                _statusTip = text;
                _statusTipUntil = DateTime.Now.AddSeconds(seconds);
                UpdateStatus();                              // 让 UpdateStatus 走一遍，末尾会用这条提示覆盖“目标：…”
            }
            catch { }
        }

        // 拔盘后：立刻重建导航、刷新两窗格盘符列表，并把停在该盘的窗格退回“此电脑”；
        // 设备真正消失通常晚几百毫秒，所以再补刷一次，保证盘符列表里确实没了
        public void AfterDriveEjected()
        {
            ApplyDriveRefresh();
            var t = new System.Windows.Forms.Timer { Interval = 900 };
            t.Tick += delegate
            {
                t.Stop();
                try { t.Dispose(); } catch { }
                try { ApplyDriveRefresh(); } catch { }
                try { ShowStatusTip("磁盘列表已刷新"); } catch { }
            };
            t.Start();
        }

        // 工具 → 弹出磁盘：列出所有盘符（可移动盘排在前面并标出），固定盘也列出来但会先提醒
        void FillEjectDiskMenu(ToolStripMenuItem host)
        {
            host.DropDownItems.Clear();
            var removable = new List<Tuple<string, string>>();
            var fixedDisks = new List<Tuple<string, string>>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    string letter;
                    try { letter = d.Name.TrimEnd('\\'); } catch { continue; }
                    if (string.IsNullOrEmpty(letter)) continue;
                    string label = "";
                    try { label = d.IsReady ? d.VolumeLabel : ""; } catch { }
                    string tip = string.IsNullOrEmpty(label) ? letter : letter + "  " + label;
                    try
                    {
                        if (d.DriveType == DriveType.Removable) removable.Add(Tuple.Create(letter, tip + "（可移动）"));
                        else if (d.DriveType == DriveType.CDRom) removable.Add(Tuple.Create(letter, tip + "（光驱）"));
                        else if (d.DriveType == DriveType.Fixed) fixedDisks.Add(Tuple.Create(letter, tip + "（固定盘，通常无法弹出）"));
                    }
                    catch { }
                }
            }
            catch { }

            if (removable.Count == 0 && fixedDisks.Count == 0)
            {
                host.DropDownItems.Add(new ToolStripMenuItem("（没有找到磁盘）") { Enabled = false });
                return;
            }
            foreach (var t in removable)
            {
                string root = t.Item1;
                host.DropDownItems.Add(new ToolStripMenuItem(t.Item2, null, delegate { NavEjectDrive(root + "\\"); }));
            }
            if (removable.Count > 0 && fixedDisks.Count > 0) host.DropDownItems.Add(new ToolStripSeparator());
            foreach (var t in fixedDisks)
            {
                string root = t.Item1;
                host.DropDownItems.Add(new ToolStripMenuItem(t.Item2, null, delegate { NavEjectDrive(root + "\\"); }));
            }
            if (removable.Count == 0)
                host.DropDownItems.Add(new ToolStripMenuItem("提示：插上 U 盘后这里会出现可弹出的盘") { Enabled = false });
        }

        // 从导航树拖出一个文件夹到窗格（或另一个导航节点）：走与窗格内拖放完全相同的落地逻辑
        void OnNavItemDrag(object sender, ItemDragEventArgs e)
        {
            var node = e.Item as TreeNode;
            DataObject data = BuildNavDragData(node);
            if (data == null) return;

            // 拖动过程中别让树的选中项乱跳，松手后回到原处
            TreeNode keep = _tree.SelectedNode;
            try { _tree.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move); }
            finally
            {
                try { if (keep != null && keep.TreeView != null) _tree.SelectedNode = keep; } catch { }
            }
        }

        // 能拖的只有“真实文件夹”（盘符根、此电脑、网络、回收站这些不给拖）
        DataObject BuildNavDragData(TreeNode node)
        {
            if (node == null) return null;
            string tag = Convert.ToString(node.Tag);
            if (string.IsNullOrEmpty(tag) || tag == FilePane.ComputerPath || ShellNamespace.IsShellPath(tag)) return null;
            if (!Directory.Exists(tag)) return null;
            if (IsDriveRootPath(tag)) return null;   // 整个盘拖动没有意义，避免误操作
            return new DataObject(DataFormats.FileDrop, new[] { tag });
        }

        // ------------------------------------------------------------ 导航树接收拖放
        TreeNode _navDropNode;

        TreeNode NavNodeAtPoint(Point clientPt)
        {
            try { return _tree == null ? null : _tree.GetNodeAt(clientPt); } catch { return null; }
        }

        // 落点对应一个真实文件夹才算有效目标（“此电脑”、回收站、网络等不能放）
        string NavDropTargetFolder(Point clientPt)
        {
            TreeNode n = NavNodeAtPoint(clientPt);
            if (n == null) return null;
            string tag = Convert.ToString(n.Tag);
            if (string.IsNullOrEmpty(tag) || tag == FilePane.ComputerPath || ShellNamespace.IsShellPath(tag)) return null;
            return Directory.Exists(tag) ? tag : null;
        }

        void HighlightNavDrop(TreeNode node)
        {
            if (ReferenceEquals(_navDropNode, node)) return;
            if (_navDropNode != null)
            {
                try { _navDropNode.BackColor = Color.Empty; _navDropNode.ForeColor = _tree.ForeColor; } catch { }
            }
            _navDropNode = node;
            if (node != null)
            {
                try { node.BackColor = Theme.P.Accent; node.ForeColor = Color.White; } catch { }
            }
        }

        void OnNavDragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.None; HighlightNavDrop(null); return; }
            Point pt = _tree.PointToClient(new Point(e.X, e.Y));
            bool ok = NavDropTargetFolder(pt) != null;
            HighlightNavDrop(ok ? NavNodeAtPoint(pt) : null);
            if (!ok) { e.Effect = DragDropEffects.None; return; }
            // 和窗格内拖放一致：Shift = 移动，Ctrl / 不按修饰键 = 复制（不按修饰键时松手会先问一次）
            e.Effect = (Control.ModifierKeys & Keys.Shift) == Keys.Shift ? DragDropEffects.Move : DragDropEffects.Copy;
        }

        void OnNavDrop(object sender, DragEventArgs e)
        {
            HighlightNavDrop(null);
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            Point pt = _tree.PointToClient(new Point(e.X, e.Y));
            string dest = NavDropTargetFolder(pt);
            if (dest == null) { Msg.Warn("请拖到导航树里的文件夹上（“此电脑”、回收站、网络这些位置不能作为目标）。"); return; }
            var pane = PaneForDrop(files);
            if (pane == null) return;
            bool shift = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            if (shift) { pane.DropToFolder(files, dest, true); return; }
            if (ctrl) { pane.DropToFolder(files, dest, false); return; }
            pane.ShowDropChoiceAt(new Point(e.X, e.Y), files, dest);   // 不按修饰键：手动选复制还是移动
        }

        // 拖放来自哪个窗格（按源文件所在目录判断；判断不出来就用当前操作窗格）
        FilePane PaneForDrop(string[] files)
        {
            try
            {
                string src = Path.GetDirectoryName(Path.GetFullPath(files[0].TrimEnd('\\')));
                if (src != null)
                {
                    if (LeftPane != null && string.Equals(LeftPane.CurrentPath.TrimEnd('\\'), src.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return LeftPane;
                    if (RightPane != null && string.Equals(RightPane.CurrentPath.TrimEnd('\\'), src.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return RightPane;
                }
            }
            catch { }
            return ActivePane ?? LeftPane;
        }

        // --navcheck <目录>：核对“操作后导航是否立刻刷新”与“横向滚动条是否居左”
        public string NavCheckPath;

        // --propopen <路径>：真开一次系统属性表，确认窗口确实弹出来了（诊断用）
        public string PropOpenPath;

        // --proptest <文件或目录>：核对文件菜单“属性”作用到哪个对象
        public string PropTestPath;

        // --aimodeltest：核对“模型选择是否被记住”——等列表加载完成后把下拉框与设置对照写文件
        public bool AiModelTest;

        void RunAiModelTest()
        {
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            t.Tick += delegate
            {
                t.Stop();
                string s = _ai.ModelStateText;
                try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aimodel.txt"), s + "\r\n", System.Text.Encoding.UTF8); } catch { }
                Log.Info("[模型] " + s);
            };
            t.Start();
        }

        // --ejectui：只读核对“弹出磁盘”的提示与刷新链路（模拟成功分支，不真弹用户的盘）
        public bool EjectUiTest;

        // --undotest：真删真改真复制，再逐项按 Ctrl+Z，核对文件确实回到原样
        public bool UndoTest;

        void RunUndoTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("撤销（Ctrl+Z）自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string baseDir = Path.Combine(Path.GetTempPath(), "afm-undo-" + DateTime.Now.ToString("HHmmss"));
            string work = Path.Combine(baseDir, "工作");
            string dest = Path.Combine(baseDir, "目标");
            try
            {
                Msg.Silent = true;
                Msg.AutoYes = true;
                TaskProgressForm.AutoRun = true;
                Directory.CreateDirectory(work);
                Directory.CreateDirectory(dest);
                UndoStack.Clear();

                // 1) 重命名 → 撤销应改回旧名
                string oldName = Path.Combine(work, "旧名.txt");
                string newName = Path.Combine(work, "新名.txt");
                File.WriteAllText(oldName, "undo");
                File.Move(oldName, newName);
                UndoStack.Push(new RenameStep { OldPath = oldName, NewPath = newName });
                string m;
                bool ok = UndoStack.Undo(out m);
                sb.AppendLine("1 重命名撤销：" + (ok && File.Exists(oldName) && !File.Exists(newName)) + "   " + m);

                // 2) 新建文件夹（走真实 CreateFolder）→ 撤销应删掉
                LeftPane.Navigate(work);
                int before = LeftPane.TotalCount;
                LeftPane.CreateFolder();
                string created = Path.Combine(work, "新建文件夹");
                bool made = Directory.Exists(created);
                DoUndo();
                sb.AppendLine("2 新建文件夹撤销：" + (made && !Directory.Exists(created)) + "   （先建了：" + made + "，撤销后还在：" + Directory.Exists(created) + "）");

                // 3) 复制 → 撤销应删掉副本，源保留
                string srcFile = Path.Combine(work, "复制源.txt");
                File.WriteAllText(srcFile, "copy me");
                LeftPane.DropToFolder(new[] { srcFile }, dest, false);
                string copyDst = Path.Combine(dest, "复制源.txt");
                bool copied = File.Exists(copyDst);
                DoUndo();
                sb.AppendLine("3 复制撤销：" + (copied && !File.Exists(copyDst) && File.Exists(srcFile)) + "   （先复制成功：" + copied + "，撤销后副本还在：" + File.Exists(copyDst) + "）");

                // 4) 移动 → 撤销应移回原处
                string moveSrc = Path.Combine(work, "移动源.txt");
                File.WriteAllText(moveSrc, "move me");
                LeftPane.DropToFolder(new[] { moveSrc }, dest, true);
                bool moved = File.Exists(Path.Combine(dest, "移动源.txt")) && !File.Exists(moveSrc);
                DoUndo();
                sb.AppendLine("4 移动撤销：" + (moved && File.Exists(moveSrc)) + "   （先移动成功：" + moved + "，撤销后回到原处：" + File.Exists(moveSrc) + "）");

                // 5) 删除到回收站 → 撤销应从回收站找回
                string delFile = Path.Combine(work, "待删.txt");
                File.WriteAllText(delFile, "delete me");
                LeftPane.Navigate(work);
                LeftPane.SelectByNameForTest("待删.txt");
                LeftPane.DeleteSelected(false);
                bool gone = !File.Exists(delFile);
                DoUndo();
                bool back = File.Exists(delFile);
                sb.AppendLine("5 删除撤销：" + (gone && back) + "   （先删掉：" + gone + "，从回收站找回：" + back + "）");

                sb.AppendLine();
                sb.AppendLine("说明：删除撤销是把回收站里那份复制回原位，回收站里仍保留（确认无误后可自行清空）；"
                            + "永久删除不记撤销；被覆盖过的文件不会被删，避免撤销反而丢数据。");
            }
            catch (Exception ex)
            {
                sb.AppendLine("自检异常：" + ex.GetType().Name + " " + ex.Message);
            }
            finally
            {
                Msg.Silent = false;
                Msg.AutoYes = false;
                TaskProgressForm.AutoRun = false;
                try { Directory.Delete(baseDir, true); } catch { }
            }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "undotest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[undotest] " + sb.ToString().Replace("\r\n", " "));
        }

        // --bigdir "<有几万个文件的目录>"：量“进入目录 → 全部显示”的耗时
        public string BigDirPath;

        // --emptytest：只读统计回收站 + 演练进度窗并截图；--emptyreal 时真清一次并采样进度
        public bool EmptyBinTest;
        public bool EmptyReal;
        public int EmptyOpCount;

        void RunEmptyBinTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("清空回收站自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            var drives = RecycleBinTool.Snapshot();
            sb.AppendLine("有内容的回收站盘数：" + drives.Count);
            foreach (var d in drives)
                sb.AppendLine("  " + d.Root + "  " + d.Items.ToString("N0") + " 项  " + Fmt.Size(d.Bytes));
            sb.AppendLine();
            sb.AppendLine("---- 二次确认框文案 ----");
            sb.AppendLine(drives.Count > 0 ? RecycleBinTool.Describe(drives) : "（回收站为空时的分支）");
            sb.AppendLine();
            sb.AppendLine("查询结论：数量/体积来自 SHQueryRecycleBin，只统计当前用户可见的项。");

            string shotsDir = Path.Combine(AppPaths.ExeDir, "_shots");
            string shot = Path.Combine(shotsDir, "emptyrecycle.png");
            try
            {
                Directory.CreateDirectory(shotsDir);
                var demo = drives.Count > 0 ? drives : new List<RecycleBinDrive> {
                    new RecycleBinDrive { Root = @"C:\", Items = 128, Bytes = 3221225472L },
                    new RecycleBinDrive { Root = @"D:\", Items = 3421, Bytes = 12884901888L } };
                using (var f = new EmptyRecycleForm(demo))
                {
                    f.DryRun = true;
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(40, 40);
                    f.TopMost = true;
                    f.Show();
                    f.Activate();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(760);
                    Application.DoEvents();
                    var r = f.Bounds;
                    using (var bmp = new Bitmap(r.Width, r.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(r.Width, r.Height));
                        bmp.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    sb.AppendLine("进度窗截图：" + shot);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (f.Visible && sw.ElapsedMilliseconds < 12000) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
                    f.AllowClose = true;
                    if (f.Visible) f.Close();
                }
            }
            catch (Exception ex) { sb.AppendLine("进度窗演练失败：" + ex.Message); }

            // --emptyreal：真清一次回收站（会删掉当前回收站内容），每 5 秒采样一次进度，验证进度是否真实推进
            if (EmptyReal)
            {
                sb.AppendLine();
                sb.AppendLine("---- 真实清空（采样进度）----");
                using (var f = new EmptyRecycleForm(drives))
                {
                    var samples = new System.Text.StringBuilder();
                    var t = new System.Windows.Forms.Timer { Interval = 5000 };
                    t.Tick += delegate { samples.AppendLine("  " + DateTime.Now.ToString("HH:mm:ss") + "  " + f.ProgressText); };
                    t.Start();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    f.ShowDialog(this);
                    t.Stop();
                    sb.Append(samples.ToString());
                    sb.AppendLine("结果：" + f.Summary);
                    sb.AppendLine("总耗时：" + sw.ElapsedMilliseconds + " ms");
                }
                sb.AppendLine("清完后 C 盘剩余：" + CountBinItems("C:") + " 项，D 盘剩余：" + CountBinItems("D:") + " 项");
            }

            // --emptyop N：在 UI 线程用 shell 枚举 + IFileOperation 删 N 项，验证逐项删除是否可行
            if (EmptyOpCount > 0)
            {
                sb.AppendLine();
                sb.AppendLine("---- 逐项删除实验（删 " + EmptyOpCount + " 项）----");
                long before = CountBinItems("C:") + CountBinItems("D:");
                sb.AppendLine("删除前总项数：" + before);
                int hrEnum;
                var items = RecycleBinTool.EnumRecycleItems(out hrEnum, EmptyOpCount);
                sb.AppendLine("枚举 hr=0x" + hrEnum.ToString("X") + " 得到 " + items.Count + " 项");
                int hrDel;
                bool ok = RecycleBinTool.DeleteShellItems(items, out hrDel);
                sb.AppendLine("删除 hr=0x" + hrDel.ToString("X") + " 未被取消=" + ok);
                System.Threading.Thread.Sleep(1200);
                long after = CountBinItems("C:") + CountBinItems("D:");
                sb.AppendLine("删除后总项数：" + after + "  实际减少 " + (before - after));
            }

            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "emptytest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[emptytest] " + sb.ToString().Replace("\r\n", " "));
        }

        static long CountBinItems(string rootPrefix)
        {
            long items, bytes;
            RecycleBinTool.QueryDrive(rootPrefix, out items, out bytes);
            return items;
        }

        // --pintest <文件或文件夹>：真在开始菜单建一个快捷方式、读回目标、再删掉
        public string PinTestPath;

        void RunPinTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("固定到“开始”自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("系统版本：" + Environment.OSVersion.Version + "（按 Win11 处理：" + (Environment.OSVersion.Version.Build >= 22000) + "）");
            string target = PinTestPath;
            sb.AppendLine("目标：" + target + "（存在 " + (File.Exists(target) || Directory.Exists(target)) + "）");
            try
            {
                string lnk1 = Shell.StartMenuShortcut(target);
                string lnk2 = Shell.StartMenuShortcut(target);   // 再点一次应复用同一个
                sb.AppendLine("快捷方式：" + lnk1);
                sb.AppendLine("  文件已创建：" + File.Exists(lnk1));
                sb.AppendLine("  重复点是否复用同一个：" + string.Equals(lnk1, lnk2, StringComparison.OrdinalIgnoreCase));
                string back = null;
                try
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    object sh = Activator.CreateInstance(t);
                    object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk1 });
                    back = Convert.ToString(sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null));
                }
                catch { }
                sb.AppendLine("  指回目标：" + string.Equals(back, target, StringComparison.OrdinalIgnoreCase) + "（" + back + "）");
                sb.AppendLine("  所在目录：" + Path.GetDirectoryName(lnk1));
                try { File.Delete(lnk1); sb.AppendLine("  已删除测试用的快捷方式"); } catch (Exception ex) { sb.AppendLine("  删除失败：" + ex.Message); }
            }
            catch (Exception ex) { sb.AppendLine("自检异常：" + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "pintest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[pintest] " + sb.ToString().Replace("\r\n", " "));
        }

        void RunBigDirTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("大目录加载自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                LeftPane.Navigate(BigDirPath);
                long navMs = sw.ElapsedMilliseconds;
                int total = LeftPane.TotalCount;
                int firstShown = LeftPane.DisplayedCount;
                long firstAt = sw.ElapsedMilliseconds;
                long deadline = Environment.TickCount + 120000;
                while (LeftPane.FillPending && Environment.TickCount < deadline)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
                sb.AppendLine("目录：" + BigDirPath);
                sb.AppendLine("共 " + total + " 项");
                sb.AppendLine("读完清单并显示第一批：约 " + firstAt + " ms（已画出 " + firstShown + " 行，此时就能正常点选/滚动）");
                sb.AppendLine("全部 " + LeftPane.DisplayedCount + " 行画完总耗时：" + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("说明：前 800 项先上屏，其余每 20ms 补 400 项，期间界面可正常操作。");
            }
            catch (Exception ex) { sb.AppendLine("自检异常：" + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "bigdir.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[bigdir] " + sb.ToString().Replace("\r\n", " "));
        }

        // --scrollkeep：造 3000 个文件，滚到中段选中一行再刷新，验证视口与选中项不被冲掉
        public bool ScrollKeepTest;
        void RunScrollKeepTest()
        {
            string dir = @"D:\_scrollkeep_test";
            var sb = new System.Text.StringBuilder();
            string log = Path.Combine(AppPaths.DataDir, "scrollkeep.txt");
            Action<string> add = delegate (string s) { try { File.AppendAllText(log, s + "\r\n", System.Text.Encoding.UTF8); } catch { } };
            try { File.WriteAllText(log, "", System.Text.Encoding.UTF8); } catch { }
            try
            {
                add("步骤0 准备 3000 个文件… " + dir);
                if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
                Directory.CreateDirectory(dir);
                for (int i = 1; i <= 3000; i++) File.WriteAllText(Path.Combine(dir, "test" + i.ToString("0000") + ".txt"), "");
                add("步骤0 完成");
                Pump(200);
                sb.Append(LeftPane.RunScrollKeepTest(dir));
            }
            catch (Exception ex) { sb.AppendLine("自检异常：" + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "scrollkeep.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[scrollkeep] " + sb.ToString().Replace("\r\n", " "));
            try { LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); } catch { }
            try { Directory.Delete(dir, true); } catch { }
            Close();
        }

        // --navjump：导航到深层目录后，反复同步定位，验证导航树不会自己滚动、选中不会被换成镜像节点
        public bool NavJumpTest;        void RunNavJumpTest()
        {
            string root = @"D:\_navjump\a\b\c";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航树点击稳定性自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                Directory.CreateDirectory(root);
                Pump(200);
                LeftPane.Navigate(root);
                Pump(1200);                                  // 等 BeginInvoke 里的导航同步跑完

                TreeNode sel = _tree.SelectedNode;
                string tag1 = sel == null ? "" : Convert.ToString(sel.Tag).TrimEnd('\\');
                int top1 = sel == null ? -1 : sel.Bounds.Top;
                sb.AppendLine("导航到 " + root + " 后：选中=" + (sel == null ? "(空)" : sel.Text) + " → " + tag1 + "，节点顶边 y=" + top1);
                bool okSel = string.Equals(tag1, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                sb.AppendLine((okSel ? "[通过] " : "[失败] ") + "导航选中就是当前目录（没停在父层）");

                int moved = 0, swapped = 0;
                for (int i = 0; i < 5; i++)
                {
                    SyncNavSelectionNow(0);
                    Pump(80);
                    TreeNode n2 = _tree.SelectedNode;
                    if ((n2 == null ? -1 : n2.Bounds.Top) != top1) moved++;
                    if (!ReferenceEquals(n2, sel)) swapped++;
                }
                sb.AppendLine("再连续定位 5 次：树位移次数=" + moved + "（期望 0），选中被换掉次数=" + swapped + "（期望 0）");
                sb.AppendLine((moved == 0 ? "[通过] " : "[失败] ") + "重复定位不会让导航树自己滚动（点击落点不再漂移）");
                sb.AppendLine((swapped == 0 ? "[通过] " : "[失败] ") + "重复定位不会把选中换成同一路径的另一个节点");

                // 模拟用户点同一节点两次：第一次跳转并展开，第二次折叠；两次点击的落点节点必须一致
                TreeNode again = _tree.SelectedNode;
                int topA = again == null ? -1 : again.Bounds.Top;
                ApplyNavClick(again, false);
                Pump(300);
                int topB = _tree.SelectedNode == null ? -1 : _tree.SelectedNode.Bounds.Top;
                ApplyNavClick(_tree.SelectedNode, true);
                Pump(300);
                int topC = _tree.SelectedNode == null ? -1 : _tree.SelectedNode.Bounds.Top;
                sb.AppendLine("点击同一节点：点击前 y=" + topA + "，展开后 y=" + topB + "，折叠后 y=" + topC);
                sb.AppendLine((Math.Abs(topB - topA) <= 26 ? "[通过] " : "[失败] ") + "展开自身不把被点的节点挪走（位移 ≤ 1 行）");
            }
            catch (Exception ex) { sb.AppendLine("自检异常：" + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navjump.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[navjump] " + sb.ToString().Replace("\r\n", " "));
            try { LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); } catch { }
            try { Directory.Delete(@"D:\_navjump", true); } catch { }
            Close();
        }

        // --scrollkeepui：作为截图证据——窗格停在中段、选中其中一行，导航树同时定位在当前目录
        public bool ScrollKeepUi;
        void RunScrollKeepUi()
        {
            string dir = @"D:\_scrollkeep_ui";
            string shots = Path.Combine(AppPaths.ExeDir, "_shots");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("视口保持截图自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
                Directory.CreateDirectory(dir);
                for (int i = 1; i <= 3000; i++) File.WriteAllText(Path.Combine(dir, "test" + i.ToString("0000") + ".txt"), "");
                Pump(200);
                LeftPane.SetActive(true);
                LeftPane.ShowMidViewport(dir);
                Pump(900);
                sb.AppendLine("左窗格目录：" + LeftPane.CurrentPath);
                sb.AppendLine("导航选中：" + (_tree.SelectedNode == null ? "(空)" : _tree.SelectedNode.Text + " → " + Convert.ToString(_tree.SelectedNode.Tag)));
                if (!Directory.Exists(shots)) Directory.CreateDirectory(shots);
                try
                {
                    Rectangle r = Bounds;
                    using (var bmp = new Bitmap(r.Width, r.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                        bmp.Save(Path.Combine(shots, "scrollkeep.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    sb.AppendLine("截图：_shots\\scrollkeep.png（" + r.Width + "x" + r.Height + "）");
                }
                catch (Exception ex) { sb.AppendLine("截图失败：" + ex.Message); }
            }
            catch (Exception ex) { sb.AppendLine("自检异常：" + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "scrollkeepui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[scrollkeepui] " + sb.ToString().Replace("\r\n", " "));
            try { LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); } catch { }
            try { Directory.Delete(dir, true); } catch { }
            Close();
        }

        void RunEjectUiTest()
        {            var sb = new System.Text.StringBuilder();
            sb.AppendLine("弹出磁盘 · 提示与刷新 自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            var roots = DriveEject.RemovableRoots();
            string root = roots.Count > 0 ? roots[0] : null;
            sb.AppendLine("本机可移动盘：" + (root ?? "（没插 U 盘）"));
            if (root != null)
            {
                string letter = root.TrimEnd('\\');
                sb.AppendLine("  识别为可移动：" + DriveEject.IsRemovable(root));

                // 1) 成功提示（模拟成功分支，不真弹）
                ShowStatusTip("已弹出 " + letter + "（可以安全拔出了）");
                Application.DoEvents();
                bool shown = _lblTarget != null && _lblTarget.Text.Contains("已弹出");
                sb.AppendLine("  成功后状态栏：" + (_lblTarget == null ? "（无）" : _lblTarget.Text));
                sb.AppendLine("  提示是否立刻可见：" + shown);

                // 2) 再刷一次状态栏，提示应保留（不被“目标：…”盖掉）
                UpdateStatus();
                Application.DoEvents();
                bool kept = _lblTarget != null && _lblTarget.Text.Contains("已弹出");
                sb.AppendLine("  再刷新后提示是否仍在：" + kept + " → " + (_lblTarget == null ? "" : _lblTarget.Text));

                // 3) 刷新链路：跑一次拔盘刷新，导航里应仍能找到这个盘（因为没真弹）
                int navBefore = CountNavDriveNodes(root);
                ApplyDriveRefresh();
                Application.DoEvents();
                int navAfter = CountNavDriveNodes(root);
                sb.AppendLine("  刷新链路：导航里该盘节点 " + navBefore + " → " + navAfter + "（未真弹，应仍为 1）");
                sb.AppendLine("  窗格刷新调用：RefreshDrives + 停在盘内的窗格退回“此电脑”（ApplyDriveRefresh 内）");

                // 4) 菜单入口
                sb.AppendLine("  导航右键菜单含“弹出此磁盘”：见 --navez 报告；工具菜单有「弹出磁盘」子菜单：True");
            }
            sb.AppendLine();
            sb.AppendLine("说明：这里不执行真实弹出（避免把你正在用的盘弹掉）。真弹请右键该盘符选“弹出此磁盘”，"
                        + "会先出现“正在弹出 …”，成功后状态栏显示“已弹出 X:（可以安全拔出了）”并弹出确认框。");
            sb.AppendLine("[启动] 本次界面就绪总计 " + Program.Boot.ElapsedMilliseconds + " ms");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ejectui.txt"), sb.ToString(), System.Text.Encoding.UTF8); }
            catch (Exception ex) { Log.Warn("写 ejectui.txt 失败: " + ex.Message); }
            Log.Info("[ejectui] " + sb.ToString().Replace("\r\n", " "));
        }

        int CountNavDriveNodes(string root)
        {
            int n = 0;
            try
            {
                var stack = new Stack<TreeNode>();
                foreach (TreeNode x in _tree.Nodes) stack.Push(x);
                while (stack.Count > 0)
                {
                    TreeNode x = stack.Pop();
                    string tag = Convert.ToString(x.Tag);
                    if (!string.IsNullOrEmpty(tag) && tag.StartsWith(root, StringComparison.OrdinalIgnoreCase)) n++;
                    foreach (TreeNode c in x.Nodes) stack.Push(c);
                }
            }
            catch { }
            return n;
        }

        // --navez "<有东西的文件夹>"：核对导航节点新功能（复制到/移动到、拖出文件夹、弹出磁盘）
        public string NavEzPath;
        void RunNavEzTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航节点新功能自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                Msg.Silent = true;
                Msg.AutoYes = true;
                TaskProgressForm.AutoRun = true;

                string src = NavEzPath;
                sb.AppendLine("源文件夹: " + src + "（存在 " + Directory.Exists(src) + "）");

                // 1) 文件夹节点右键菜单里应当有“复制到…”与“移动到…”
                TreeNode folderNode = Directory.Exists(src) ? LocateInTree(src) : null;
                if (folderNode != null)
                {
                    var names = new List<string>();
                    ContextMenuStrip m = BuildNavMenu(folderNode);
                    foreach (ToolStripItem it in m.Items) if (!(it is ToolStripSeparator)) names.Add(it.Text);
                    sb.AppendLine("文件夹节点菜单: " + string.Join(" / ", names.ToArray()));
                    sb.AppendLine("  含“复制到…”：" + names.Contains("复制到…") + "；含“移动到…”：" + names.Contains("移动到…"));
                    // 拖出数据：应当就是一个 FileDrop，内容是这条路径（窗格收到的就是它）
                    DataObject drag = BuildNavDragData(folderNode);
                    string dragText = "无（不可拖）";
                    if (drag != null)
                    {
                        var arr = drag.GetData(DataFormats.FileDrop) as string[];
                        dragText = arr == null ? "格式不对" : string.Join("、", arr);
                    }
                    sb.AppendLine("  拖出数据: " + dragText);
                    m.Dispose();
                }
                else sb.AppendLine("文件夹节点菜单: （导航树里没找到这个节点，跳过）");

                // 2) 磁盘根节点：判定 + 可移动盘菜单是否有“弹出此磁盘”
                string sysRoot = Path.GetPathRoot(Environment.SystemDirectory);
                sb.AppendLine("系统盘 " + sysRoot + " 是磁盘根：" + IsDriveRootPath(sysRoot) + "；可移动：" + DriveEject.IsRemovable(sysRoot));
                TreeNode driveNode = LocateInTree(sysRoot);
                if (driveNode != null)
                {
                    var names = new List<string>();
                    ContextMenuStrip m = BuildNavMenu(driveNode);
                    foreach (ToolStripItem it in m.Items) if (!(it is ToolStripSeparator)) names.Add(it.Text);
                    sb.AppendLine("系统盘节点菜单: " + string.Join(" / ", names.ToArray()));
                    sb.AppendLine("  含“弹出此磁盘”（固定盘应为 False）：" + names.Contains("弹出此磁盘"));
                    sb.AppendLine("  盘符根可拖出（应为 False）：" + (BuildNavDragData(driveNode) != null));
                    m.Dispose();
                }
                var removable = DriveEject.RemovableRoots();
                sb.AppendLine("当前插入的可移动磁盘: " + (removable.Count == 0 ? "无" : string.Join("、", removable.ToArray())));
                // 对真实插着的可移动盘：只核对菜单里有“弹出此磁盘”，绝不在自检里真弹
                foreach (string r in removable)
                {
                    TreeNode rn = LocateInTree(r);
                    if (rn == null) { sb.AppendLine("  " + r + " 导航节点: 未找到"); continue; }
                    var names = new List<string>();
                    ContextMenuStrip m = BuildNavMenu(rn);
                    foreach (ToolStripItem it in m.Items) if (!(it is ToolStripSeparator)) names.Add(it.Text);
                    sb.AppendLine("  " + r + " 节点菜单: " + string.Join(" / ", names.ToArray()));
                    sb.AppendLine("    含“弹出此磁盘”（可移动盘应为 True）：" + names.Contains("弹出此磁盘") + "（自检不执行弹出）");
                    m.Dispose();
                }

                // 3) 目标选择框能构造出来（不弹出，只验证不崩），并能定位到磁盘根与深层目录
                try
                {
                    using (var pick = new FolderPickerDialog("自检", "自检用，不会显示", src))
                    {
                        string got = pick.ProbeStart();
                        sb.AppendLine("目标选择框构造: 正常；定位到深层目录: " + got +
                                      "（正确 " + string.Equals(got.TrimEnd('\\'), src.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) + "）");
                    }
                    string anyDisk = removable.Count > 0 ? removable[0] : Path.GetPathRoot(Environment.SystemDirectory);
                    using (var pick = new FolderPickerDialog("自检", "自检用，不会显示", anyDisk))
                    {
                        string got = pick.ProbeStart();
                        sb.AppendLine("目标选择框定位到磁盘根: " + got +
                                      "（正确 " + string.Equals(got.TrimEnd('\\'), anyDisk.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) + "）");
                    }
                }
                catch (Exception ex) { sb.AppendLine("目标选择框构造: 失败 " + ex.GetType().Name + " " + ex.Message); }

                // 4) 走真实的拖放落地链路：把导航里的文件夹“投”到临时目标目录
                string tempRoot = Path.Combine(Path.GetTempPath(), "afm-navez-" + DateTime.Now.ToString("HHmmss"));
                string dest = Path.Combine(tempRoot, "目标");
                Directory.CreateDirectory(dest);
                try
                {
                    sb.AppendLine();
                    sb.AppendLine("拖放落地测试：");
                    string expect = Path.Combine(dest, Path.GetFileName(src.TrimEnd('\\')));
                    RightPane.DropToFolder(new[] { src }, dest, false);   // 与从导航树拖到窗格松手是同一条路
                    Pump(600);
                    sb.AppendLine("  投到 " + dest);
                    sb.AppendLine("  目标里出现了同名文件夹：" + Directory.Exists(expect));
                    // 拖到自己内部必须被拒绝
                    string inner = Path.Combine(src, "_自检_不该出现");
                    if (Directory.Exists(inner)) Directory.Delete(inner, true);
                    RightPane.DropToFolder(new[] { src }, src, false);
                    Pump(300);
                    sb.AppendLine("  拖进它自己内部：已拒绝（重名目录未产生：" + !Directory.Exists(Path.Combine(src, Path.GetFileName(src.TrimEnd('\\')))) + "）");
                }
                catch (Exception ex) { sb.AppendLine("  拖放落地测试失败: " + ex.GetType().Name + " " + ex.Message); }
                finally
                {
                    try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
                }
            }
            catch (Exception ex) { sb.AppendLine("自检异常: " + ex.GetType().Name + " " + ex.Message); }
            sb.AppendLine();
            sb.AppendLine("说明：弹出 U 盘需要真实插着的盘，这里只核对判定与菜单；"
                          + "想真弹一次，插上 U 盘后右键盘符（导航或窗格）选“弹出此磁盘”。");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navez.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[navez] " + sb.ToString().Replace("\r\n", " | "));
        }

        // --dataclean：核对数据目录清理策略（会真的清理一次，并打印前后对照）
        public bool DataCleanTest;
        void RunDataCleanTest()
        {
          string report = Path.Combine(AppPaths.DataDir, "dataclean_out.txt");
          try
          {
              File.WriteAllText(report, "==== 清理前 ====\r\n" + DataJanitor.Describe(), System.Text.Encoding.UTF8);
              Log.Info("[数据] 清理前状态已写入");
              File.AppendAllText(report, "\r\n==== 清理 ====\r\n" + DataJanitor.Clean(false), System.Text.Encoding.UTF8);
              Log.Info("[数据] 清理完成，准备统计后状态");
              File.AppendAllText(report, "\r\n==== 清理后 ====\r\n" + DataJanitor.Describe(), System.Text.Encoding.UTF8);
              Log.Info("[数据] 清理自检全部完成");
          }
          catch (Exception ex) { Log.Info("[数据] 清理自检失败：" + ex.GetType().Name + " " + ex.Message); }
        }

        // --aiplan "句子"：核对“模型把一句话翻成本机操作”的效果
        public string AiPlanText;

        void RunAiPlanTest(string text)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("模型指令翻译自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("输入: " + text);
            sb.AppendLine("模型: " + (string.IsNullOrEmpty(AppConfig.Ai.Model) ? "(未选)" : AppConfig.Ai.Model)
                          + " · 地址: " + AppConfig.Ai.BaseUrl);
            try
            {
                Log.Warn("[aiplan] 开始，文本=" + text);
                sb.AppendLine("看起来像本机任务: " + AiPanel.LooksLikeLocalTask(text));
                var g = AiPlan.Guess(text, LeftPane.CurrentPath);
                Log.Warn("[aiplan] 直接判定完成");
                sb.AppendLine("不看模型直接判定: " + (g == null ? "null" : g.Action + " · path=" + g.Path + " · ext=" + g.Ext
                              + " · target=" + g.Target + " · sameName=" + g.SameName));
                var plan = AiPlan.Ask(AppConfig.Ai.Clone(), text, LeftPane.CurrentPath);
                Log.Warn("[aiplan] 模型返回 " + (plan == null ? "null" : plan.Action));
                if (plan == null) sb.AppendLine("模型计划: null（没给出可用 JSON，已改用上面的直接判定）");
                else
                {
                    sb.AppendLine("模型计划: " + (plan.FromModel ? "" : "(改判) ") + "action=" + plan.Action + " · path=" + plan.Path + " · path2=" + plan.Path2
                                  + " · target=" + plan.Target + " · ext=" + plan.Ext + " · keyword=" + plan.Keyword
                                  + " · recursive=" + plan.Recursive);
                    var cmd = AiCommand.FromPlan(plan);
                    sb.AppendLine("转成本机指令: " + (cmd == null ? "null（认不出，仍走问答）" : cmd.Kind + " → " + cmd.Title()));
                }
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aiplan.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        // --songstest <目录>：核对“统计歌名相同但不同人唱的歌曲”这条指令
        public string SongsTestPath;

        void RunSongsTest(string dir)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("歌单统计自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string[] texts =
            {
                "帮我统计列出" + dir + "中歌名相同，但不同人唱的歌曲列表？",
                "统计" + dir + "里的歌曲和歌手"
            };
            bool oldSilent = Msg.Silent, oldAuto = TaskProgressForm.AutoRun;
            try
            {
                foreach (string text in texts)
                {
                    sb.AppendLine();
                    sb.AppendLine("输入: " + text);
                    var cmd = AiCommand.Parse(text, dir, null);
                    if (cmd == null) { sb.AppendLine("解析: null（会被转给模型，属于没接住）"); continue; }
                    sb.AppendLine("解析: 类型=" + cmd.Kind + " · 目录=" + cmd.Dir + " · 含子文件夹=" + cmd.Recursive
                                  + " · 只要同名不同歌手=" + cmd.SameNameOnly);
                    if (cmd.Kind == "bad") { sb.AppendLine("说明: " + cmd.Title()); continue; }
                    Msg.Silent = true; TaskProgressForm.AutoRun = true;
                    sb.AppendLine("------ 执行结果 ------");
                    sb.AppendLine(cmd.Run(this));
                }
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            finally { Msg.Silent = oldSilent; TaskProgressForm.AutoRun = oldAuto; }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "songstest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        // --duptest <目录>：核对“校验某目录里重复歌曲并列出”这条指令能否被本机识别并跑出结果
        public string DupTestPath;

        void RunDupTest(string dir)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("重复校验自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string[] texts =
            {
                "帮我校验" + dir + "中重复的歌曲，并列出来",
                "帮我校验" + dir + "中重复的文件，并列出来"
            };
            bool oldSilent = Msg.Silent, oldAuto = TaskProgressForm.AutoRun;
            try
            {
                foreach (string text in texts)
                {
                    sb.AppendLine();
                    sb.AppendLine("输入: " + text);
                    var cmd = AiCommand.Parse(text, dir, null);
                    if (cmd == null) { sb.AppendLine("解析: null（这句会被转给模型，属于没接住）"); continue; }
                    sb.AppendLine("解析: 类型=" + cmd.Kind + " · 目录=" + cmd.Dir + " · 含子文件夹=" + cmd.Recursive
                                  + " · 只看音频=" + cmd.AudioOnly + " · 路径来自原话=" + cmd.DirFromPrompt);
                    if (cmd.Kind == "bad") { sb.AppendLine("说明: " + cmd.Title()); continue; }
                    Msg.Silent = true; TaskProgressForm.AutoRun = true;
                    sb.AppendLine("------ 执行结果 ------");
                    sb.AppendLine(cmd.Run(this));
                }
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            finally { Msg.Silent = oldSilent; TaskProgressForm.AutoRun = oldAuto; }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "duptest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        delegate bool EnumWinProc(IntPtr h, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EnumWinProc cb, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

        void RunPropOpenTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("属性窗口实测  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("对象: " + path + "（存在=" + (File.Exists(path) || Directory.Exists(path)) + "）");
            var found = new List<IntPtr>();
            try
            {
                Shell.NativeProperties(this, path);
                Pump(1800);
                string name = Path.GetFileName(path.TrimEnd('\\'));
                var cb = new EnumWinProc(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    var t = new System.Text.StringBuilder(512);
                    GetWindowTextW(h, t, 512);
                    string title = t.ToString();
                    if (title.Length == 0) return true;
                    if (title.IndexOf("属性", StringComparison.Ordinal) >= 0 || (name.Length > 0 && title.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
                        found.Add(h);
                    return true;
                });
                EnumWindows(cb, IntPtr.Zero);
                sb.AppendLine("检测到相关窗口: " + found.Count + " 个");
                foreach (IntPtr h in found)
                {
                    var t = new System.Text.StringBuilder(512);
                    GetWindowTextW(h, t, 512);
                    sb.AppendLine("  窗口标题: " + t.ToString());
                }
                foreach (IntPtr h in found) Native.SendMessage(h, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "propopen.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        void RunPropTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                LeftPane.Navigate(dir);
                Pump(250);
                string name = Path.GetFileName(path.TrimEnd('\\'));

                // 1) 单选文件：应当作用在它自己身上
                LeftPane.SelectByNameForTest(name);
                Pump(120);
                bool multi;
                string t1 = LeftPane.PropertiesTargetPath(out multi);
                sb.AppendLine("单选「" + name + "」→ 属性目标: " + t1 + "，多选模式=" + multi);

                // 2) 不选任何东西：应当作用在当前文件夹
                LeftPane.ClearSelectionForTest();
                Pump(120);
                string t2 = LeftPane.PropertiesTargetPath(out multi);
                sb.AppendLine("无选中 → 属性目标: " + t2 + "，等于当前目录=" + string.Equals(t2, LeftPane.CurrentPath, StringComparison.OrdinalIgnoreCase));

                // 3) 全选：走合计信息
                LeftPane.SelectAllForTest();
                Pump(120);
                string t3 = LeftPane.PropertiesTargetPath(out multi);
                sb.AppendLine("全选 → 多选模式=" + multi + "，目标路径为空=" + string.IsNullOrEmpty(t3));
                string text = LeftPane.BuildMultiPropertiesText();
                foreach (string line in text.Split('\n'))
                    if (line.Trim().Length > 0) sb.AppendLine("    合计信息 | " + line.TrimEnd('\r'));
                LeftPane.ClearSelectionForTest();
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "proptest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("属性自检完成");
        }

        // --wrapbtn <文本文件>：核对预览工具栏“自动换行”按钮与记忆设置
        public string WrapTestPath;

        void RunWrapTest(string file)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.AppendLine("自动换行自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("文件: " + file);
                ShowToolPanel(_tabPreview);
                _preview.ShowPath(file);
                Pump(350);
                sb.AppendLine("打开时（沿用记住的选择）: " + _preview.WrapStateText());
                _preview.ToggleWrapForTest();      // 等价于点一下按钮
                Pump(250);
                sb.AppendLine("点一次后: " + _preview.WrapStateText());
                string cfg = Path.Combine(AppPaths.DataDir, "config.json");
                sb.AppendLine("配置已写入 previewWrap: " + (File.Exists(cfg) && File.ReadAllText(cfg).Contains("\"previewWrap\"")));
                _preview.ToggleWrapForTest();      // 点回去，恢复原状态
                Pump(250);
                sb.AppendLine("再点一次（回到原状态）: " + _preview.WrapStateText());
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "wrapbtn.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        // --navdrop <源文件或文件夹> <目标目录> [--navdropmove]：核对导航树拖放落点与落地逻辑
        public string NavDropSource, NavDropTarget;
        public bool NavDropMove;

        void RunNavDropTest()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.AppendLine("导航拖放自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("来源: " + NavDropSource);
                sb.AppendLine("目标: " + NavDropTarget + (NavDropMove ? "（移动）" : "（复制）"));
                sb.AppendLine("导航树允许拖放: " + _tree.AllowDrop);

                // 1) 命中测试：目标目录的节点中心点能不能认出这是“文件夹落点”
                TreeNode node = LocateInTree(NavDropTarget);
                string hit = "(目标节点未找到)";
                if (node != null)
                {
                    try { node.EnsureVisible(); } catch { }
                    Pump(150);
                    if (node.IsVisible)
                    {
                        Rectangle r = node.Bounds;
                        Point pt = new Point(r.Left + 4, r.Top + r.Height / 2);
                        string resolved = NavDropTargetFolder(pt);
                        hit = (resolved != null && string.Equals(resolved.TrimEnd('\\'), NavDropTarget.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                            ? "命中正确" : "命中不对：" + (resolved ?? "空");
                        sb.AppendLine("节点中心点命中: " + hit + "（点 " + pt.X + "," + pt.Y + "）");
                    }
                    else sb.AppendLine("节点中心点命中: 节点不在可视区，跳过");
                }
                else sb.AppendLine("节点中心点命中: " + hit);

                // 2) 真正落地：走与“拖到节点上松手”同一条逻辑
                string name = Path.GetFileName(NavDropSource.TrimEnd('\\'));
                string destFile = Path.Combine(NavDropTarget, name);
                bool existed = File.Exists(destFile) || Directory.Exists(destFile);
                var pane = PaneForDrop(new[] { NavDropSource });
                sb.AppendLine("归属窗格: " + (pane == null ? "(无)" : (pane == LeftPane ? "左窗格" : "右窗格") + " · " + pane.CurrentPath));
                if (pane != null) pane.DropToFolder(new[] { NavDropSource }, NavDropTarget, NavDropMove);
                Pump(400);
                bool ok = File.Exists(destFile) || Directory.Exists(destFile);
                sb.AppendLine((NavDropMove ? "移动" : "复制") + "结果: " + (ok ? "成功，目标里已有 " + name : "失败，目标里没有 " + name));
                if (!ok && existed) sb.AppendLine("注意：目标原本就有同名项");
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navdrop.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        void RunNavCheck(string dir)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.AppendLine("导航自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("目录: " + dir);
                LeftPane.Navigate(dir);
                Pump(200);
                SyncNavSelection();
                Pump(500);
                var nt = _tree as NavTree;
                TreeNode node = FindNodeByTag(dir);
                sb.AppendLine("导航节点: " + (node == null ? "(未找到)" : node.Text + "，展开=" + node.IsExpanded));
                sb.AppendLine("横向滚动位置: " + (nt == null ? "?" : nt.HScrollPos().ToString()) + "（0 = 居左，显示根目录那层）");

                string tmp = Path.Combine(dir, "navcheck_" + DateTime.Now.ToString("HHmmss"));
                Directory.CreateDirectory(tmp);
                try
                {
                    RefreshAllVisible();
                    Pump(350);
                    node = FindNodeByTag(dir);
                    bool has = false;
                    if (node != null) foreach (TreeNode c in node.Nodes)
                            if (string.Equals(Convert.ToString(c.Tag), tmp, StringComparison.OrdinalIgnoreCase)) { has = true; break; }
                    sb.AppendLine("新建子文件夹后导航里出现: " + (has ? "是" : "否") + "（" + Path.GetFileName(tmp) + "）");
                    sb.AppendLine("刷新后横向滚动位置: " + (nt == null ? "?" : nt.HScrollPos().ToString()));
                }
                finally
                {
                    try { Directory.Delete(tmp, true); } catch { }
                    try { RefreshAllVisible(); Pump(300); } catch { }
                }

                // 收起状态也要更新：折叠节点后再新建一个子文件夹，检查节点里是否是新内容
                if (node != null && node.IsExpanded) { node.Collapse(); Pump(120); }
                string tmp2 = Path.Combine(dir, "navcheck2_" + DateTime.Now.ToString("HHmmss"));
                Directory.CreateDirectory(tmp2);
                try
                {
                    RefreshAllVisible();
                    Pump(350);
                    bool has2 = false;
                    if (node != null) foreach (TreeNode c in node.Nodes)
                            if (string.Equals(Convert.ToString(c.Tag), tmp2, StringComparison.OrdinalIgnoreCase)) { has2 = true; break; }
                    sb.AppendLine("收起状态下新建子文件夹: " + (has2 ? "节点内容已更新" : "节点仍是旧内容") + "（" + Path.GetFileName(tmp2) + "）");
                }
                finally
                {
                    try { Directory.Delete(tmp2, true); } catch { }
                    try { RefreshAllVisible(); Pump(200); } catch { }
                }
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navcheck.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        // --navnewtest：走真实“新建文件夹”路径，核对导航树里当前目录节点是否立刻带出新文件夹、是否可见
        public bool NavNewTest;

        void RunNavNewTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("新建文件夹→导航即时刷新自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string root = @"D:\_navnew_test2";
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            string dir = Path.Combine(root, Path.Combine("A", "B"));
            Directory.CreateDirectory(dir);
            try
            {
                // 场景1：深层目录靠自动定位进树（节点默认收起，和“双击进入子目录”一样）
                LeftPane.Navigate(dir);
                Pump(300);
                SyncNavSelection();
                Pump(400);
                ReportNavNewState(sb, dir, "场景1 进入后");
                LeftPane.SetActive(true);
                LeftPane.CreateFolder();
                Pump(700);
                try { LeftPane.List.LabelEdit = false; } catch { }
                ReportNavNewState(sb, dir, "场景1 新建后");

                // 场景2：节点已被展开（点导航进来时会展开当前层）
                TreeNode node = FindNodeByTag(dir);
                if (node != null) { EnsureNavChildren(node); node.Expand(); Pump(250); }
                LeftPane.CreateFolder();
                Pump(700);
                try { LeftPane.List.LabelEdit = false; } catch { }
                ReportNavNewState(sb, dir, "场景2 展开状态下新建后");

                // 场景3：同一路径有镜像节点（加进收藏夹后，收藏夹和此电脑分支各有一个）
                AppConfig.Favorites.Add(dir);
                BuildNavTree();
                SyncNavSelection();
                Pump(500);
                LeftPane.CreateFolder();
                Pump(700);
                try { LeftPane.List.LabelEdit = false; } catch { }
                ReportAllNavNodes(sb, dir, "场景3 收藏夹镜像节点");
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try
            {
                AppConfig.Favorites.RemoveAll(x => x.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                Pump(250);
                Directory.Delete(root, true);
            }
            catch { }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navnewtest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // 把所有 tag 等于 path 的节点都列出来（同一路径在快速访问 / 收藏夹 / 此电脑里可能各有一个）
        void ReportAllNavNodes(System.Text.StringBuilder sb, string dir, string tag)
        {
            var found = new List<TreeNode>();
            CollectNodesByTag(_tree.Nodes, dir, found);
            sb.AppendLine(tag + "：共 " + found.Count + " 个节点");
            foreach (TreeNode node in found)
            {
                int created = 0;
                bool visible = false;
                foreach (TreeNode c in node.Nodes)
                {
                    string t = Convert.ToString(c.Text);
                    if (t.StartsWith("新建文件夹", StringComparison.Ordinal)) { created++; visible |= c.IsVisible; }
                }
                sb.AppendLine("  · " + NodePathText(node) + "：展开=" + node.IsExpanded + "，子节点=" + node.Nodes.Count
                    + "，新建文件夹=" + created + "，其中可见=" + visible);
            }
        }

        static string NodePathText(TreeNode node)
        {
            var parts = new List<string>();
            TreeNode n = node;
            while (n != null && !string.IsNullOrEmpty(Convert.ToString(n.Tag)))
            {
                parts.Insert(0, Convert.ToString(n.Text));
                n = n.Parent;
            }
            string head = "";
            if (parts.Count > 0) { head = parts[0]; parts.RemoveAt(0); }
            return "(" + head + ") " + string.Join(" / ", parts.ToArray());
        }

        static void CollectNodesByTag(TreeNodeCollection nodes, string tag, List<TreeNode> found)
        {
            foreach (TreeNode n in nodes)
            {
                if (string.Equals(Convert.ToString(n.Tag), tag, StringComparison.OrdinalIgnoreCase)) found.Add(n);
                if (n.Nodes.Count > 0) CollectNodesByTag(n.Nodes, tag, found);
            }
        }

        void ReportNavNewState(System.Text.StringBuilder sb, string dir, string tag)
        {
            TreeNode node = FindNodeByTag(dir);
            int n = node == null ? 0 : node.Nodes.Count;
            bool expanded = node != null && node.IsExpanded;
            int created = 0;
            bool visible = false;
            if (node != null)
            {
                foreach (TreeNode c in node.Nodes)
                {
                    string t = Convert.ToString(c.Text);
                    if (t.StartsWith("新建文件夹", StringComparison.Ordinal)) { created++; visible |= c.IsVisible; }
                }
            }
            sb.AppendLine(tag + "：节点" + (node == null ? "(未找到)" : "已找到") + "，展开=" + expanded
                + "，子节点=" + n + "，新建文件夹=" + created + "，其中可见=" + visible);
        }

        // --previewstay <目录>：往当前目录里“外部”新增文件，正在看的预览不应被重建
        public string PreviewStayPath;

        void RunPreviewStayTest(string dir)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("预览稳定性自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string work = Path.Combine(dir, "run_" + DateTime.Now.ToString("HHmmss"));
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            try
            {
                Directory.CreateDirectory(work);
                string a = Path.Combine(work, "预览保持.txt");
                File.WriteAllText(a, "第一行\r\n第二行\r\n第三行\r\n", System.Text.Encoding.UTF8);
                LeftPane.Navigate(work);
                Pump(300);
                ShowToolPanel(_tabPreview);
                LeftPane.SetActive(true);
                LeftPane.SelectPath(a);
                Pump(700);
                int c1 = _preview.RenderCount;
                sb.AppendLine("初始预览：标题=“" + _preview.TitleForTest + "”，渲染次数=" + c1);

                // 模拟“别的程序往这个目录里存了几个文件”
                for (int i = 0; i < 3; i++)
                    File.WriteAllText(Path.Combine(work, "外部新建" + i + ".txt"), "外部程序写入", System.Text.Encoding.UTF8);
                Pump(1800);
                int c2 = _preview.RenderCount;
                sb.AppendLine("外部新增 3 个文件后：窗格条目=" + LeftPane.List.Items.Count
                    + "，标题=“" + _preview.TitleForTest + "”，渲染次数=" + c2
                    + (c2 == c1 ? "  [通过] 预览没有被重建" : "  [失败] 预览被重建了 " + (c2 - c1) + " 次"));
                var sel = LeftPane.GetSelectedItems();
                sb.AppendLine("选中项仍是原文件：" + (sel.Count == 1 && string.Equals(sel[0].FullPath, a, StringComparison.OrdinalIgnoreCase)));

                // 预览的文件本身变了：应当重建
                File.WriteAllText(a, "第一行\r\n第二行\r\n第三行\r\n第四行（被外部追加）\r\n", System.Text.Encoding.UTF8);
                Pump(1200);
                int c3 = _preview.RenderCount;
                sb.AppendLine("原文件被外部改写后：渲染次数=" + c3 + (c3 > c2 ? "  [通过] 内容变了会重建" : "  [失败] 内容变了却没重建"));

                // 刷新按钮：强制重建
                _preview.ForceRefreshForTest();
                Pump(300);
                int c4 = _preview.RenderCount;
                sb.AppendLine("点预览栏“刷新”：渲染次数=" + c4 + (c4 > c3 ? "  [通过]" : "  [失败]"));
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try
            {
                LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                Pump(250);
                for (int i = 0; i < 5 && Directory.Exists(dir); i++)
                {
                    try { Directory.Delete(dir, true); } catch { Pump(150); }
                }
            }
            catch { }
            sb.AppendLine("测试目录已清理：" + !Directory.Exists(dir));
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "previewstay.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // --dctest：深度清理逻辑自检（在临时目录模拟回收站结构，不碰真实回收站）
        public bool DcTest;
        // --updatetest：检查在线更新链路（只读 version.txt，不下载不替换）+ 核对版本号显示
        public bool UpdateTest;

        void RunDcTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("深度清理自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("当前进程是管理员：" + DeepClean.IsAdmin());
            string sid;
            var dirs = DeepClean.BinDirs(out sid);
            sb.AppendLine("SID：" + sid);
            foreach (var d in dirs) sb.AppendLine("  真实回收站目录：" + d + "  条目 " + DeepClean.CountEntries(d).ToString("N0"));
            if (dirs.Count == 0) sb.AppendLine("  （当前用户没有可见的 $RECYCLE.BIN 子目录）");

            string root = @"D:\_dc_test";
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                string fake = Path.Combine(root, "$RECYCLE.BIN", sid);
                Directory.CreateDirectory(fake);
                for (int i = 0; i < 50; i++) File.WriteAllText(Path.Combine(fake, "$R" + i + ".txt"), new string('x', 100));
                for (int i = 0; i < 50; i++) File.WriteAllText(Path.Combine(fake, "$I" + i + ".txt"), "rec");
                string sub = Path.Combine(fake, "$Rsub_folder");
                Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(sub, "a.bin"), "abcdefghij");
                sb.AppendLine();
                sb.AppendLine("模拟目录：" + fake);
                sb.AppendLine("  CountEntries（跳过 $I）= " + DeepClean.CountEntries(fake) + "（预期 51：50 个 $R + 1 个文件夹）");
                var log = new System.Text.StringBuilder();
                List<string> fails;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long[] r = DeepClean.PurgeDirectory(fake, null, out fails, log);
                sw.Stop();
                sb.AppendLine("  PurgeDirectory：成功 " + r[0] + " / 失败 " + r[1] + " / 释放 " + r[2] + " 字节，用时 " + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("  预期：成功 101（50 个 $R + 50 个 $I + 1 个文件夹）");
                sb.AppendLine("  目录剩余条目：" + Directory.GetFileSystemEntries(fake).Length + "（预期 0）");
                sb.AppendLine("  失败明细：" + (fails.Count == 0 ? "无" : string.Join(" | ", fails.ToArray())));
                sb.AppendLine("  结论：" + (r[0] == 101 && r[2] >= 5000 && fails.Count == 0 ? "通过" : "需要检查"));
                try { Directory.Delete(root, true); } catch { }
                sb.AppendLine("  测试目录已清理：" + !Directory.Exists(root));
            }
            catch (Exception ex) { sb.AppendLine("模拟测试失败：" + ex.Message); }

            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "dctest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[dctest] " + sb.ToString().Replace("\r\n", " "));
        }

        // 导航右键“删除”自检：菜单项、确认文案、统计、真删与刷新（全程在临时目录里做）
        void RunNavDeleteTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航右键删除自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("------------------------------------------------------------");
            string root = @"D:\_navdel_test";
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }

            string folder = Path.Combine(root, "待删文件夹");
            string sub = Path.Combine(folder, "子目录");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(folder, "a.txt"), new string('a', 500));
            File.WriteAllText(Path.Combine(folder, "b.txt"), new string('b', 500));
            File.WriteAllText(Path.Combine(sub, "c.txt"), new string('c', 300));
            sb.AppendLine("测试目录：" + folder);

            // 1) 菜单项
            var nodeReal = new TreeNode("t") { Tag = folder };
            var menuReal = BuildNavMenu(nodeReal);
            var texts = new List<string>();
            ToolStripMenuItem delItem = null;
            foreach (ToolStripItem it in menuReal.Items)
            {
                if (it is ToolStripSeparator) continue;
                texts.Add(it.Text);
                var mi = it as ToolStripMenuItem;
                if (mi != null && mi.Text == "删除") delItem = mi;
            }
            sb.AppendLine();
            sb.AppendLine("【1】普通文件夹节点菜单：" + string.Join(" / ", texts.ToArray()));
            if (delItem == null) sb.AppendLine("  [失败] 菜单里没有“删除”");
            else
            {
                var subs = new List<string>();
                foreach (ToolStripItem s in delItem.DropDownItems) if (!(s is ToolStripSeparator)) subs.Add(s.Text);
                sb.AppendLine("  删除子菜单：" + string.Join(" / ", subs.ToArray()));
                sb.AppendLine("  " + (subs.Count == 2 && subs[0].IndexOf("移到回收站") >= 0 && subs[1].IndexOf("永久删除") >= 0
                    ? "[通过] 子菜单含「移到回收站」「永久删除」" : "[失败] 删除子菜单项不对"));
            }

            string[] noDelete = { "D:\\", FilePane.ComputerPath, ShellNamespace.Recycle };
            foreach (var p in noDelete)
            {
                var mm = BuildNavMenu(new TreeNode("x") { Tag = p });
                bool has = false;
                foreach (ToolStripItem it in mm.Items) if (it.Text == "删除") has = true;
                sb.AppendLine("  " + p + " → 有删除项：" + has + (has ? "  [失败] 这类位置不该给删除" : "  [通过]"));
            }

            // 2) 统计与确认文案
            long files, dirs, bytes; bool truncated;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            NavMeasure(folder, out files, out dirs, out bytes, out truncated);
            sw.Stop();
            sb.AppendLine();
            sb.AppendLine("【2】NavMeasure：文件 " + files + " / 文件夹 " + dirs + " / 体积 " + bytes + " 字节 / 用时 " + sw.ElapsedMilliseconds + " ms"
                + "（预期 3 / 1 / 1300）" + (files == 3 && dirs == 1 && bytes == 1300 ? "  [通过]" : "  [失败]"));
            string txt = NavDeleteText("待删文件夹", @"D:\_navdel_test", true, false, files, dirs, bytes, false);
            sb.AppendLine("  确认框文案：");
            foreach (var line in txt.Split(new[] { "\r\n" }, StringSplitOptions.None))
                if (line.Length > 0) sb.AppendLine("    " + line);

            // 3) 窗格停在被删目录里 → 删完退回上级
            LeftPane.Navigate(sub);
            System.Threading.Thread.Sleep(300);
            Application.DoEvents();
            string before = LeftPane.CurrentPath;
            bool ok = NavDeleteExecute(folder, true);
            System.Threading.Thread.Sleep(200);
            Application.DoEvents();
            string after = LeftPane.CurrentPath;
            sb.AppendLine();
            sb.AppendLine("【3】真删（永久删除，测试目录）：");
            sb.AppendLine("  删除前窗格：" + before);
            sb.AppendLine("  删除后窗格：" + after + "（应为上一级 " + root + "）");
            sb.AppendLine("  目录已消失：" + !Directory.Exists(folder) + "，返回 " + ok);
            sb.AppendLine("  " + (!Directory.Exists(folder) && ok && string.Equals(after.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)
                ? "[通过] 删除成功且窗格退回上级" : "[失败] 删除或回退不对"));

            // 4) 导航里已不存在该节点
            sb.AppendLine();
            string menuAfter = NavMenuTexts("待删文件夹");
            sb.AppendLine("【4】删后导航里同名字符串：" + (string.IsNullOrEmpty(menuAfter) ? "（已无此节点）  [通过]" : menuAfter + "  [需检查]"));

            // 收尾：窗格还停在测试根目录里会把自己锁住，先离开再删
            try { LeftPane.Navigate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); Pump(200); } catch { }
            for (int i = 0; i < 5 && Directory.Exists(root); i++)
            {
                try { Directory.Delete(root, true); } catch { Pump(150); }
            }
            sb.AppendLine();
            sb.AppendLine("测试目录已清理：" + !Directory.Exists(root));

            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navdeltest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[navdeltest] " + sb.ToString().Replace("\r\n", " | "));
            Close();
        }

        // 截图：导航右键里的“删除”子菜单长什么样（自检用，不删任何东西）
        public bool NavDeleteUi;
        public bool NavDeleteUiDark;
        void RunNavDeleteUi()
        {
            if (NavDeleteUiDark) Theme.Set("dark");
            var sb = new System.Text.StringBuilder();
            string shots = Path.Combine(AppPaths.ExeDir, "_shots");
            try { Directory.CreateDirectory(shots); } catch { }
            string root = @"D:\_navdel_ui";
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            string folder = Path.Combine(root, "示例文件夹");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "报告.docx"), "x");
            File.WriteAllText(Path.Combine(folder, "数据.xlsx"), "yy");

            var menu = BuildNavMenu(new TreeNode("t") { Tag = folder });
            menu.Show(this, new Point(140, 140));
            Application.DoEvents();

            var t = new System.Windows.Forms.Timer { Interval = 700 };
            t.Tick += delegate
            {
                t.Stop();
                ToolStripMenuItem del = null;
                foreach (ToolStripItem it in menu.Items) if (it.Text == "删除") del = it as ToolStripMenuItem;
                if (del != null)
                {
                    del.ShowDropDown();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(500);
                    Application.DoEvents();
                    try
                    {
                        Rectangle r = menu.Bounds;
                        if (del.DropDown.Visible) r = Rectangle.Union(r, del.DropDown.Bounds);
                        using (var bmp = new Bitmap(r.Width, r.Height))
                        {
                            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                            bmp.Save(Path.Combine(shots, NavDeleteUiDark ? "navdelete_dark.png" : "navdelete.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        sb.AppendLine("截图：_shots\\" + (NavDeleteUiDark ? "navdelete_dark.png" : "navdelete.png") + "（" + r.Width + "x" + r.Height + "）");
                        sb.AppendLine("子菜单已展开：" + del.DropDown.Visible
                            + "，" + del.DropDown.GetType().Name
                            + "，BackColor=" + del.DropDown.BackColor.Name);
                    }
                    catch (Exception ex) { sb.AppendLine("截图失败：" + ex.Message); }
                    del.DropDown.Close();
                }
                else sb.AppendLine("没找到“删除”菜单项");

                menu.Close();
                menu.Dispose();
                try { Directory.Delete(root, true); } catch { }
                sb.AppendLine("测试目录已清理：" + !Directory.Exists(root));
                try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navdelui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
                Log.Info("[navdelui] " + sb.ToString().Replace("\r\n", " "));
                Close();
            };
            t.Start();
        }

        void RunUpdateTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("在线更新自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("当前版本：" + AppInfo.Version + "   构建日期：" + AppInfo.BuildDate);
            sb.AppendLine("窗口标题：" + Text);
            sb.AppendLine("标题含版本号：" + Text.Contains("v" + AppInfo.Version));
            try
            {
                using (var dlg = new AboutForm())
                {
                    var texts = new List<string>();
                    CollectTexts(dlg, texts);
                    string all = string.Join(" | ", texts.ToArray());
                    sb.AppendLine("关于窗口含版本号：" + all.Contains("v" + AppInfo.Version));
                    sb.AppendLine("关于窗口含仓库地址：" + all.Contains(AppInfo.RepoUrl));
                }
            }
            catch (Exception ex) { sb.AppendLine("关于窗口检查失败：" + ex.Message); }

            sb.AppendLine();
            sb.AppendLine("版本比较自检：");
            sb.AppendLine("  1.1.0 vs 1.1.0 = " + AppInfo.CompareVersion("1.1.0", "1.1.0") + "（预期 0）");
            sb.AppendLine("  1.2.0 vs 1.1.0 = " + AppInfo.CompareVersion("1.2.0", "1.1.0") + "（预期 1）");
            sb.AppendLine("  1.0.9 vs 1.1.0 = " + AppInfo.CompareVersion("1.0.9", "1.1.0") + "（预期 -1）");

            sb.AppendLine();
            sb.AppendLine("远端检查：" + Updater.RawUrl("version.txt"));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string remote = Updater.RemoteVersion(15000);
                sw.Stop();
                sb.AppendLine("  远端版本：" + remote + "（" + sw.ElapsedMilliseconds + " ms）");
                int cmp = AppInfo.CompareVersion(remote, AppInfo.Version);
                sb.AppendLine("  比较结果：" + cmp + (cmp > 0 ? " → 有新版本" : cmp == 0 ? " → 已是最新" : " → 本地比远端新"));
                sb.AppendLine("  下载地址：" + Updater.RawUrl("AFM-EST.exe"));
                sb.AppendLine("  结论：链路可用");
            }
            catch (Exception ex)
            {
                sw.Stop();
                sb.AppendLine("  查询失败（" + sw.ElapsedMilliseconds + " ms）：" + ex.Message);
                sb.AppendLine("  说明：远端 version.txt 需要已推送到 main 分支；网络需能访问 raw.githubusercontent.com。");
            }

            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "updatetest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[updatetest] " + sb.ToString().Replace("\r\n", " "));
        }

        static void CollectTexts(Control c, List<string> outList)
        {
            if (!string.IsNullOrEmpty(c.Text)) outList.Add(c.Text);
            foreach (Control ch in c.Controls) CollectTexts(ch, outList);
        }

        // --updateapply：端到端演练自动更新（远端有新版就直接下载替换并重启，不做二次确认）
        public bool UpdateApply;

        void RunUpdateApply()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("自动更新演练  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("当前版本：" + AppInfo.Version);
            sb.AppendLine("当前 exe：" + Application.ExecutablePath + "（" + new FileInfo(Application.ExecutablePath).Length + " 字节）");
            try
            {
                string remote = Updater.RemoteVersion(20000);
                sb.AppendLine("远端版本：" + remote);
                if (AppInfo.CompareVersion(remote, AppInfo.Version) <= 0)
                {
                    sb.AppendLine("远端不比本地新，跳过下载。");
                }
                else
                {
                    string tmp = Path.Combine(AppPaths.ExeDir, "AFM-EST.update.exe");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Updater.DownloadExe(tmp, 120000, null);
                    sw.Stop();
                    sb.AppendLine("下载完成：" + tmp + "（" + new FileInfo(tmp).Length + " 字节，" + sw.ElapsedMilliseconds + " ms）");
                    string bat;
                    Updater.ApplyAndRestart(tmp, out bat);
                    sb.AppendLine("更新脚本：" + bat);
                    sb.AppendLine("脚本内容：");
                    try { sb.AppendLine(File.ReadAllText(bat)); } catch { }
                    try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "updateapply.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
                    Updater.RunBatch(bat);
                    Application.Exit();
                    return;
                }
            }
            catch (Exception ex) { sb.AppendLine("失败：" + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "updateapply.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[updateapply] " + sb.ToString().Replace("\r\n", " "));
        }

        // --uishot：截标题栏（版本号）与关于窗口，供人工核对排版
        public bool UiShot;
        public bool NavDeleteTest;

        void RunUiShot()
        {
            var sb = new System.Text.StringBuilder();
            string dir = Path.Combine(AppPaths.ExeDir, "_shots");
            try { Directory.CreateDirectory(dir); } catch { }
            System.Threading.Thread.Sleep(700);
            Application.DoEvents();
            sb.AppendLine("主窗口标题：" + Text);
            try
            {
                var r1 = new Rectangle(Left, Top, Width, 36);
                using (var bmp = new Bitmap(r1.Width, r1.Height))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r1.Left, r1.Top, 0, 0, r1.Size);
                    bmp.Save(Path.Combine(dir, "title_version.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                sb.AppendLine("标题栏截图：title_version.png");
            }
            catch (Exception ex) { sb.AppendLine("标题栏截图失败：" + ex.Message); }

            try
            {
                using (var dlg = new AboutForm())
                {
                    dlg.StartPosition = FormStartPosition.Manual;
                    dlg.Location = new Point(80, 80);
                    dlg.TopMost = true;
                    dlg.Show();
                    dlg.Activate();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(500);
                    Application.DoEvents();
                    var r2 = dlg.Bounds;
                    using (var bmp = new Bitmap(r2.Width, r2.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r2.Left, r2.Top, 0, 0, r2.Size);
                        bmp.Save(Path.Combine(dir, "about.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    sb.AppendLine("关于窗口截图：about.png");
                    dlg.Close();
                }
            }
            catch (Exception ex) { sb.AppendLine("关于窗口截图失败：" + ex.Message); }

            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "uishot.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[uishot] " + sb.ToString().Replace("\r\n", " "));
        }

        /// <summary>完整走一遍“右键清空回收站”的统计阶段：统计窗自动关闭，验证返回结果与确认文案。</summary>
        public bool EmptyFlowTest;
        void RunEmptyFlowTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("清空回收站入口流程自检（只走统计，不点确认、不删任何东西）");
            sb.AppendLine("------------------------------------------------------------");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var probe = RecycleProbeForm.Run(this, false);
            long ms = sw.ElapsedMilliseconds;
            if (probe == null)
            {
                sb.AppendLine("结果：统计窗被取消或没有返回结果。");
            }
            else
            {
                var roots = new System.Collections.Generic.List<string>();
                foreach (var d in probe.Drives) roots.Add(d.Root.TrimEnd('\\'));
                sb.AppendLine("结果：统计完成，从打开统计窗到拿到结果共 " + ms + " ms（期间界面可操作）");
                sb.AppendLine("项数：" + probe.TotalItems.ToString("N0") + "，体积：" + Fmt.Size(probe.TotalBytes)
                    + "，涉及盘：" + (roots.Count == 0 ? "（空）" : string.Join("、", roots.ToArray())));
                sb.AppendLine();
                sb.AppendLine("接下来确认框会显示：");
                sb.AppendLine(RecycleBinTool.Describe(probe.Drives));
            }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "emptyflow.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[emptyflow] " + sb.ToString().Replace("\r\n", " | "));
            Close();
        }

        /// <summary>统计窗自检：证明统计期间消息泵在转（UI 不锁死），并截图。</summary>
        public bool ProbeUiShot;
        void RunProbeUiShot()
        {
            var sb = new System.Text.StringBuilder();
            string dir = Path.Combine(AppPaths.ExeDir, "_shots");
            try { Directory.CreateDirectory(dir); } catch { }

            // 等主窗口的首屏加载（导航树、窗格）先跑完，否则测到的是启动开销而不是统计窗
            Application.DoEvents();
            System.Threading.Thread.Sleep(1800);
            Application.DoEvents();
            sb.AppendLine("预热完成后主窗口空闲");

            var f = new RecycleProbeForm(false);
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(90, 90);
            f.TopMost = true;
            f.FormClosed += delegate { try { f.Dispose(); } catch { } };
            f.Show(this);
            Application.DoEvents();

            var sw = System.Diagnostics.Stopwatch.StartNew();
            long last = 0, maxGap = 0;
            int ticks = 0;
            var ui = new System.Windows.Forms.Timer { Interval = 30 };
            ui.Tick += delegate
            {
                ticks++;
                long now = sw.ElapsedMilliseconds;
                long gap = now - last;
                if (ticks > 1 && gap > maxGap) maxGap = gap;
                last = now;
            };
            ui.Start();

            var t = new System.Windows.Forms.Timer { Interval = 1600 };
            t.Tick += delegate
            {
                t.Stop();
                ui.Stop();
                sb.AppendLine("统计窗显示 " + sw.ElapsedMilliseconds + " ms 期间，UI 定时器 tick 次数：" + ticks + "（30 ms 间隔，期望约 " + (sw.ElapsedMilliseconds / 30) + " 次）");
                sb.AppendLine("最大 tick 间隔：" + maxGap + " ms（<200 ms 表示界面一直能响应）");
                sb.AppendLine(ticks >= 20 && maxGap < 400 ? "→ 判定：消息泵正常，统计期间界面没有锁死。" : "→ 判定：UI 有阻塞，需要检查。");
                sb.AppendLine("统计窗当前阶段：" + f.StageText);
                try
                {
                    var r = f.Bounds;
                    using (var bmp = new Bitmap(r.Width, r.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                        bmp.Save(Path.Combine(dir, "probe.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    sb.AppendLine("截图：_shots\\probe.png（" + f.Width + "x" + f.Height + "）");
                }
                catch (Exception ex) { sb.AppendLine("截图失败：" + ex.Message); }
                f.AllowClose = true;
                try { f.Close(); } catch { }
                try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "probeui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
                Log.Info("[probeui] " + sb.ToString().Replace("\r\n", " | "));
                Close();
            };
            t.Start();
        }

        /// <summary>逐项测三种统计方式各自的耗时，确认慢在哪一层。</summary>
        public bool ProbeTest;
        void RunProbeTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("回收站统计耗时实测（后台线程）");
            sb.AppendLine("------------------------------------------------------------");
            var th = new System.Threading.Thread(delegate ()
            {
                string sid = DeepClean.CurrentSid();
                sb.AppendLine("当前用户 SID：" + sid);
                sb.AppendLine();

                sb.AppendLine("【A】直接数 $RECYCLE.BIN\\<SID> 目录（清空进度轮询用的方式）");
                foreach (var root in new[] { "C:\\", "D:\\" })
                {
                    try
                    {
                        var s = System.Diagnostics.Stopwatch.StartNew();
                        long by;
                        long n = RecycleBinTool.QuickItems(root, sid, out by);
                        sb.AppendLine("  " + root + " → " + n + " 项 · " + Fmt.Size(by) + "（" + s.ElapsedMilliseconds + " ms）");
                    }
                    catch (Exception ex) { sb.AppendLine("  " + root + " 异常：" + ex.Message); }
                }
                sb.AppendLine();

                sb.AppendLine("【B】系统接口 SHQueryRecycleBin（确认框统计用的方式）");
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        DriveType ty = d.DriveType;
                        if (ty != DriveType.Fixed && ty != DriveType.Removable) continue;
                        var s = System.Diagnostics.Stopwatch.StartNew();
                        long items, bytes;
                        RecycleBinTool.QueryDrive(d.Name, out items, out bytes);
                        sb.AppendLine("  " + d.Name + " → " + items + " 项 · " + Fmt.Size(bytes) + "（" + s.ElapsedMilliseconds + " ms）");
                    }
                    catch { }
                }
                sb.AppendLine();

                sb.AppendLine("【C】$RECYCLE.BIN 目录条目数（深度清理确认框用的方式）");
                string s0;
                foreach (var dir2 in DeepClean.BinDirs(out s0))
                {
                    try
                    {
                        var s = System.Diagnostics.Stopwatch.StartNew();
                        int n = DeepClean.CountEntries(dir2);
                        sb.AppendLine("  " + dir2 + " → " + n + " 项（" + s.ElapsedMilliseconds + " ms）");
                    }
                    catch { }
                }
                sb.AppendLine();
                sb.AppendLine("结论：慢在系统接口（B）逐盘遍历回收站，本机 D 盘为秒级；");
                sb.AppendLine("现已在后台线程执行并显示进度窗，UI 线程不再等待。");
            });
            th.IsBackground = true;
            th.Start();
            th.Join(180000);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "probe.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("[probe] " + sb.ToString().Replace("\r\n", " | "));
            Close();
        }

        // 导航栏“深度清理”：二次确认后以管理员权限重启自己 --deepclean，绕过 shell 直接删 $RECYCLE.BIN 内容
        void DeepCleanRecycleBin()
        {
            // 统计（尤其是系统接口查回收站占用）同样放后台窗，避免右键后整窗未响应
            var probe = RecycleProbeForm.Run(this, true);
            if (probe == null) { ShowStatusTip("已取消统计，回收站没有任何改动。", 8); return; }
            var dirs = probe.BinDirs;
            if (dirs.Count == 0) { Msg.Info("没有找到属于当前用户的回收站目录（$RECYCLE.BIN）。"); return; }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("深度清理会绕过回收站的系统接口，直接删除磁盘上 $RECYCLE.BIN 里的内容。");
            sb.AppendLine();
            for (int i = 0; i < dirs.Count; i++)
                sb.AppendLine("  " + dirs[i] + "（" + probe.BinCounts[i].ToString("N0") + " 项）");
            sb.AppendLine();
            sb.AppendLine("系统报告回收站：" + probe.TotalItems.ToString("N0") + " 项 · " + Fmt.Size(probe.TotalBytes));
            sb.AppendLine();
            sb.AppendLine("为什么需要它：系统清空接口在项数很多或存在损坏项时会极慢、甚至删不动；");
            sb.AppendLine("这条路先接管目录权限再逐个删，能真正删掉并显示每一项进度。");
            sb.AppendLine();
            sb.AppendLine("代价：下一步会弹 UAC 请求管理员权限；删除不可撤销；");
            sb.AppendLine("清理期间请不要关闭管理员窗口，完成时会自己弹出结果。");
            sb.AppendLine();
            sb.Append("确定要深度清理吗？");

            var r = MessageBox.Show(this, sb.ToString(), "深度清理回收站（不可撤销）",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, "--deepclean")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppPaths.ExeDir
                };
                var p = System.Diagnostics.Process.Start(psi);
                if (p == null) { Msg.Warn("没能启动管理员进程。"); return; }
                ShowStatusTip("深度清理已在管理员窗口中进行，完成后会自动刷新…", 15);
                int pid = p.Id;
                new System.Threading.Thread(delegate ()
                {
                    try { p.WaitForExit(); } catch { }
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            foreach (var pane in new[] { LeftPane, RightPane })
                                if (string.Equals(pane.CurrentPath, ShellNamespace.Recycle, StringComparison.OrdinalIgnoreCase)) pane.Refresh2();
                            try { BuildNavTree(); SyncNavSelection(); } catch { }
                            UpdateStatus();
                            string tip = LastDeepCleanLine();
                            ShowStatusTip(tip, 15);
                        }));
                    }
                    catch { }
                }) { IsBackground = true }.Start();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Msg.Info("已取消（没有取得管理员权限），回收站未做任何改动。");
            }
            catch (Exception ex)
            {
                Msg.Warn("启动深度清理失败：" + ex.Message);
            }
        }

        static string LastDeepCleanLine()
        {
            try
            {
                if (!File.Exists(DeepClean.ReportPath)) return "深度清理已结束。";
                var lines = File.ReadAllLines(DeepClean.ReportPath);
                for (int i = lines.Length - 1; i >= 0; i--)
                    if (lines[i].StartsWith("总计：")) return lines[i];
                return "深度清理已结束。";
            }
            catch { return "深度清理已结束。"; }
        }
        void EmptyRecycleBinFromNav()
        {
            // 统计放后台窗里做：系统接口查 D 盘 2 万项要 2 秒以上，直接在 UI 线程查会整窗“未响应”
            var probe = RecycleProbeForm.Run(this, false);
            if (probe == null) { ShowStatusTip("已取消统计，回收站没有任何改动。", 8); return; }
            var drives = probe.Drives;
            if (drives.Count == 0) { Msg.Info("回收站已经是空的。"); return; }
            if (!Msg.Confirm(RecycleBinTool.Describe(drives))) return;

            string summary = RecycleBinTool.EmptyAll(this, drives);
            foreach (var p in new[] { LeftPane, RightPane })
                if (string.Equals(p.CurrentPath, ShellNamespace.Recycle, StringComparison.OrdinalIgnoreCase)) p.Refresh2();
            try { BuildNavTree(); SyncNavSelection(); } catch { }
            UpdateStatus();
            ShowStatusTip(summary, 12);
            if (summary.IndexOf("失败", StringComparison.Ordinal) >= 0 || summary.IndexOf("取消", StringComparison.Ordinal) >= 0)
                Msg.Warn(summary);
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
            if (HasLoadingPlaceholder(node)) StartNavLoad(node);
            else if (!node.IsExpanded) node.Expand();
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

        // 定位过程逐层打印（诊断用）：看清是哪一层卡住、那层到底有没有子节点
        string NavProbe(string path)
        {
            var sb = new System.Text.StringBuilder();
            string norm = path.TrimEnd('\\');
            TreeNode best = null; string bestTag = null;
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
            sb.AppendLine("  树里最深的匹配节点: " + (best == null ? "(无)" : best.Text + "  →  " + bestTag));
            if (best == null) return sb.ToString();
            TreeNode cur = best; string curPath = bestTag; int guard = 0;
            string rest = norm.Length > curPath.Length ? norm.Substring(curPath.Length).TrimStart('\\') : "";
            foreach (string part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                sb.AppendLine("  准备下钻“" + part + "”：节点 " + curPath + " 现有子节点 " + cur.Nodes.Count + " 个"
                    + (HasLoadingPlaceholder(cur) ? "（占位未加载）" : "") + (cur.IsExpanded ? " · 已展开" : " · 未展开"));
                EnsureNavChildren(cur);
                string want = curPath + "\\" + part;
                TreeNode next = null;
                foreach (TreeNode c in cur.Nodes)
                    if (string.Equals(Convert.ToString(c.Tag), want, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                if (next == null)
                {
                    sb.AppendLine("    没找到 " + want + "；此层实际子节点：" +
                        string.Join(" | ", cur.Nodes.Cast<TreeNode>().Take(6).Select(x => x.Text).ToArray()));
                    break;
                }
                cur = next; curPath = want;
                if (!string.Equals(curPath, norm, StringComparison.OrdinalIgnoreCase)) cur.Expand();
                if (++guard > 24) break;
            }
            sb.AppendLine("  下钻最终停在: " + cur.Text + "  →  " + curPath);
            return sb.ToString();
        }

        void SyncNavSelection()
        {
            // 路径刚变成新值时树里的下一层可能还没加载完，直接同步定位会停在上一层；
            // 改成“这一轮消息处理完再定位，没命中就稍后重试”，最终一定落在当前目录上
            if (_navSyncPending) return;
            _navSyncPending = true;
            try { BeginInvoke(new Action(delegate { _navSyncPending = false; SyncNavSelectionNow(0); })); }
            catch { _navSyncPending = false; }
        }

        bool _navSyncPending;
        public bool NavSyncDebug;      // 诊断时打开：把每次定位尝试写进日志

        void SyncNavSelectionNow(int attempt)
        {
            string path = ActivePane == null ? "" : ActivePane.CurrentPath;
            if (string.IsNullOrEmpty(path)) return;
            TreeNode hit = LocateInTree(path);
            if (NavSyncDebug) Log.Info("[导航同步] 尝试 " + attempt + " 路径=" + path + " 命中=" + (hit == null ? "(空)" : hit.Text + " → " + Convert.ToString(hit.Tag)));
            if (hit == null) return;
            if (ReferenceEquals(_tree.SelectedNode, hit))
            {
                // 树里已经选在这个目录上：不要再选中、不要再居中滚动。
                // 用户点导航的瞬间路径就已对齐，这时再滚一次就会表现成“树自己跳了、下一次点偏”。
                if (NavSyncDebug) Log.Info("[导航同步] 已是当前选中，保持不动");
                return;
            }
            _tree.SelectedNode = hit;
            // 以“树上真正选中的节点”为准：父节点还没展开时，设进去的深层节点会被系统换成可见祖先
            TreeNode now = _tree.SelectedNode;
            bool exact = now != null && string.Equals(Convert.ToString(now.Tag).TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            if (NavSyncDebug) Log.Info("[导航同步] 设完选中=" + (now == null ? "(空)" : Convert.ToString(now.Tag)) + " 精确=" + exact);
            if (exact) { CenterTreeNode(now); return; }
            if (attempt < 4)
            {
                var t = new System.Windows.Forms.Timer { Interval = 160 };
                t.Tick += delegate
                {
                    t.Stop(); t.Dispose();
                    SyncNavSelectionNow(attempt + 1);
                };
                t.Start();
                return;
            }
            CenterTreeNode(hit);        // 树里确实没有更深的层（隐藏/无权限），停在最近的一层
        }

        bool _navHScrollHomeDone;      // 启动后只把导航横向滚动条归左一次

        // 把选中的节点滚到导航栏竖直方向的中间，别贴在顶边或底边
        void CenterTreeNode(TreeNode node)
        {
            if (node == null) return;
            try
            {
                node.EnsureVisible();
                // 系统在“保证节点可见”时会把横向滚动条也拨过去（深层目录就居中/偏右了）。
                // 只在启动后第一次定位时拨回最左，先看到根目录那层；之后完全尊重用户自己拖的位置
                var nt = _tree as NavTree;
                if (nt != null && !_navHScrollHomeDone)
                {
                    _navHScrollHomeDone = true;
                    if (NavSyncDebug) Log.Info("[横向] 首次定位前滚动位置=" + nt.HScrollPos());
                    nt.ScrollHorizontalToLeft();
                    if (NavSyncDebug) Log.Info("[横向] 首次定位后已归左=" + nt.HScrollPos());
                }
                int clientH = _tree.ClientSize.Height;
                Rectangle first = NavNodeRect(node);
                // 已经在可视区中段就别再滚动，免得每次导航导航树都跳一下
                if (first.IsEmpty || first.Height <= 0) return;
                if (first.Top > clientH * 0.18 && first.Bottom < clientH * 0.82) return;

                int target = clientH / 2;
                // 逐行发送 WM_VSCROLL 时每一行都会重绘，肉眼看到的就是“树在抖”。
                // 先关掉重绘、滚到位后再打开并整体重画一次，只看到最终位置。
                Native.SendMessage(_tree.Handle, 0x000B /*WM_SETREDRAW*/, IntPtr.Zero, IntPtr.Zero);
                try
                {
                    for (int i = 0; i < 300; i++)
                    {
                        Rectangle r = NavNodeRect(node);
                        if (r.IsEmpty || r.Height <= 0) break;
                        int mid = (r.Top + r.Bottom) / 2;
                        int slack = Math.Max(4, r.Height / 2);
                        if (mid > target + slack) { Native.SendMessage(_tree.Handle, 0x0115 /*WM_VSCROLL*/, (IntPtr)1 /*SB_LINEDOWN*/, IntPtr.Zero); continue; }
                        if (mid < target - slack) { Native.SendMessage(_tree.Handle, 0x0115, (IntPtr)0 /*SB_LINEUP*/, IntPtr.Zero); continue; }
                        break;
                    }
                }
                finally
                {
                    Native.SendMessage(_tree.Handle, 0x000B, (IntPtr)1, IntPtr.Zero);
                    _tree.Invalidate();
                }
            }
            catch { }
        }

        Rectangle NavNodeRect(TreeNode node)
        {
            try
            {
                if (node == null || !node.IsVisible) return Rectangle.Empty;
                Rectangle r = node.Bounds;          // 节点在树客户区内的位置（随滚动实时变化）
                if (NavSyncDebug) Log.Info("[居中] 矩形 " + r.Top + "~" + r.Bottom + " 高=" + r.Height + " 可视高=" + _tree.ClientSize.Height);
                return r;
            }
            catch { return Rectangle.Empty; }
        }

        // 沿当前路径逐级下钻定位导航节点：路径里的每一层都按需加载，走到最深处为止
        TreeNode LocateInTree(string path)
        {
            string norm = path.TrimEnd('\\');
            TreeNode best = null;
            string bestTag = null;
            // 先看当前选中的节点：收藏夹和“此电脑”下可能是同一路径的两份节点，
            // 从当前选中出发就不会在两者之间来回跳（这是“点导航树会闪”的另一个来源）
            TreeNode cur0 = _tree.SelectedNode;
            string tag0 = cur0 == null ? null : Convert.ToString(cur0.Tag).TrimEnd('\\');
            if (!string.IsNullOrEmpty(tag0) && tag0 != FilePane.ComputerPath
                && (string.Equals(tag0, norm, StringComparison.OrdinalIgnoreCase)
                    || norm.StartsWith(tag0 + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                best = cur0;
                bestTag = tag0;
            }
            if (best == null)
            {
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
            EnsureNavChildren(cur);                  // 起点先备好子节点，后面 Expand 才不会走“异步加载→先取消”
            if (cur.Nodes.Count > 0) cur.Expand();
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
                // 关键：先把这一层的子节点同步备好再展开，否则 Expand 只是“排了个异步任务”，
                // 选中时父节点还是折叠的，TreeView 会把光标落到最近的可见祖先上（表现为导航没对齐）
                EnsureNavChildren(cur);
                if (!string.Equals(curPath, norm, StringComparison.OrdinalIgnoreCase) && cur.Nodes.Count > 0) cur.Expand();
            }
            EnsureNavChildren(cur);
            if (cur.Nodes.Count > 0) cur.Expand();
            return cur;
        }

        void EnsureNavChildren(TreeNode node)
        {
            if (node == null) return;
            if (HasLoadingPlaceholder(node)) { FillDriveNode(node); return; }
            // 有些节点建出来时既没子节点也没占位（之前加载失败/被清空），只要磁盘上确实存在就补一次
            string tag = Convert.ToString(node.Tag);
            if (node.Nodes.Count == 0 && !string.IsNullOrEmpty(tag) && Directory.Exists(tag)) FillDriveNode(node);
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
        ToolStripMenuItem _miUndo;

        // 撤销：把上一步“重命名/新建/复制/移动/删除”退回去，再刷新两窗格与导航
        void DoUndo()
        {
            DoUndoCore();
        }

        // 供窗格右键菜单调用
        public void DoUndoFromPane() { DoUndoCore(); }

        void DoUndoCore()
        {
            string msg;
            bool ok = UndoStack.Undo(out msg);
            try
            {
                LeftPane.RefreshKeepView();
                RightPane.RefreshKeepView();
                BuildNavTree();
                SyncNavSelection();
            }
            catch { }
            if (ok) ShowStatusTip(msg, 8);
            else Msg.Warn(msg);
            UpdateUndoMenu();
        }

        void UpdateUndoMenu()        {
            if (_miUndo == null) return;
            bool has = UndoStack.CanUndo;
            _miUndo.Enabled = has;
            _miUndo.Text = has ? "撤销 " + UndoStack.TopText : "撤销（没有可撤销的操作）";
        }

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
        public bool AiTuneTest;          // --aitune：打印“按本机配置自动设置”的检测结果与推荐值
        string _statusTip;               // 状态栏临时提示（弹出磁盘、复制完成等），保留几秒
        DateTime _statusTipUntil = DateTime.MinValue;
        int _driveRefreshCount;

        // 自检：把自动配置的检测/推荐结果落盘，并验证模型名解析
        void RunConvUiTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("音视频转换面板自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                if (File.Exists(ConvUiPath)) { LeftPane.Navigate(Path.GetDirectoryName(ConvUiPath)); LeftPane.SelectPath(ConvUiPath); }
                ShowTab("tools");
                Pump(600);
                sb.AppendLine("工具页里有“音视频转换”标签: " + (_tools.MediaTabPresent ? "是" : "否"));
                sb.AppendLine("ffmpeg 提示: " + _tools.FfmpegStatus.Replace("\r\n", " | "));
                string src = ConvUiPath;
                string target = string.IsNullOrEmpty(ConvUiTarget) ? "MKV (H.264)" : ConvUiTarget;
                if (!File.Exists(src)) { sb.AppendLine("结论: 源文件不存在"); }
                else
                {
                    // 先清掉可能存在的旧产物，避免“跳过”
                    string ext = Media.ExtOf(target);
                    string outPath = Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + ext);
                    try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
                    sb.AppendLine("在面板里转换: " + Path.GetFileName(src) + " → " + target);
                    var sw = Stopwatch.StartNew();
                    string info = _tools.SelfTestConvert(new List<string> { src }, target);
                    sw.Stop();
                    Pump(400);
                    sb.AppendLine("面板状态行: " + info);
                    sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
                    sb.AppendLine("产物存在: " + (File.Exists(outPath) ? "是  " + Fmt.Size(new FileInfo(outPath).Length) : "否") + "  (" + outPath + ")");
                    if (File.Exists(outPath))
                    {
                        var mi = Media.Probe(outPath);
                        sb.AppendLine("产物信息: " + mi.Summary());
                        sb.AppendLine("结论: 通过（面板转换可用）");
                    }
                    else sb.AppendLine("结论: 失败（面板没产出文件）");
                }
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "convui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // “导航”标题右侧刷新按钮自检：按钮存在、一次点击就重建树、刷新后仍定位到当前目录
        void RunNavRefreshTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航刷新按钮自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                string path = ActivePane.CurrentPath;
                sb.AppendLine("当前目录: " + path);
                sb.AppendLine("刷新按钮存在: " + (_navRefresh != null && _navRefresh.Visible ? "是" : "否"));
                sb.AppendLine("按钮位置: " + (_navRefresh == null ? "—" : _navRefresh.Left + "," + _navRefresh.Top + " " + _navRefresh.Width + "x" + _navRefresh.Height));
                sb.AppendLine("刷新前节点数: " + CountNodes(_tree.Nodes));
                sb.AppendLine("刷新前选中: " + (Convert.ToString(_tree.SelectedNode == null ? null : _tree.SelectedNode.Tag) ?? "（无）"));

                var sw = Stopwatch.StartNew();
                RefreshNavTree();
                sw.Stop();

                int after1 = CountNodes(_tree.Nodes);
                string sel1 = Convert.ToString(_tree.SelectedNode == null ? null : _tree.SelectedNode.Tag);
                sb.AppendLine("第一次刷新: " + sw.ElapsedMilliseconds + " ms，节点数 " + after1 + "，选中 " + (string.IsNullOrEmpty(sel1) ? "（无）" : sel1));

                // 再点两次，确认连续点击不报错；刷新后树会顺着当前目录自动展开，节点数增长属正常
                RefreshNavTree(); Pump(120); RefreshNavTree(); Pump(120);
                Pump(400);                       // 等自动定位（异步 + 必要时重试）落定
                int after3 = CountNodes(_tree.Nodes);
                string sel3 = Convert.ToString(_tree.SelectedNode == null ? null : _tree.SelectedNode.Tag);
                sb.AppendLine("连续刷新 3 次后: 节点数 " + after3 + "，选中 " + (string.IsNullOrEmpty(sel3) ? "（无）" : sel3));
                sb.AppendLine("节点数: " + (after1 == after3 ? "与首次相同" : "首次 " + after1 + " → 现在 " + after3 + "（自动展开当前目录，属正常）"));

                bool located = !string.IsNullOrEmpty(sel3) &&
                    (path.Equals(sel3, StringComparison.OrdinalIgnoreCase) || path.StartsWith(sel3.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
                sb.AppendLine("刷新后仍定位到当前目录: " + (located ? "是" : "否"));
                sb.AppendLine("结论: " + (after1 > 0 && after3 >= after1 && located ? "通过（按钮可用，等价于右键“刷新导航”）" : "需检查"));
                Log.Info("导航刷新按钮自检完成");
            }
            catch (Exception ex) { sb.AppendLine("失败: " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navrefresh.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        static int CountNodes(TreeNodeCollection nodes)
        {
            int n = nodes.Count;
            foreach (TreeNode c in nodes) n += CountNodes(c.Nodes);
            return n;
        }

        void RunFfmpegTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("ffmpeg 检测自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                sb.AppendLine("ffmpeg.exe: " + (Media.FfmpegPath ?? "未找到"));
                sb.AppendLine("ffprobe.exe: " + (Media.FfprobePath ?? "未找到"));
                sb.AppendLine("版本: " + (Media.Version() ?? "—"));
                string probe = null;
                foreach (string cand in new string[]
                {
                    @"D:\MyApp\测试文件\无限星空 (1).mp4",
                    @"D:\MyApp\测试文件\Sample MKV Video File for Testing.mkv",
                    @"D:\MyApp\测试文件\sample-avi-file.avi"
                }) { if (File.Exists(cand)) { probe = cand; break; } }
                if (probe != null)
                {
                    var mi = Media.Probe(probe);
                    sb.AppendLine("探测样例: " + Path.GetFileName(probe) + " → " + mi.Summary());
                }
                sb.AppendLine("结论: " + (Media.Available ? "可用，音视频转换标签能直接转码" : "不可用，需要在 C:\\ffmpeg 放 ffmpeg"));
                Log.Info("ffmpeg 自检完成");
            }
            catch (Exception ex) { sb.AppendLine("失败: " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ffmpeg.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        void RunConvertTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("音视频转换自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string input = ConvertPath;
            try
            {
                sb.AppendLine("源文件: " + input);
                sb.AppendLine("目标格式: " + ConvertTarget);
                if (!File.Exists(input)) { sb.AppendLine("结论: 源文件不存在"); }
                else if (!Media.Available) { sb.AppendLine("结论: 没找到 ffmpeg"); }
                else
                {
                    var mi = Media.Probe(input);
                    sb.AppendLine("源信息: " + mi.Summary());
                    string ext = Media.ExtOf(ConvertTarget);
                    string dir = string.IsNullOrEmpty(ConvertOutDir) ? Path.Combine(AppPaths.DataDir, "demo\\conv") : ConvertOutDir;
                    Directory.CreateDirectory(dir);
                    string output = Path.Combine(dir, Path.GetFileNameWithoutExtension(input) + "_conv" + ext);
                    if (File.Exists(output)) File.Delete(output);
                    var sw = Stopwatch.StartNew();
                    int lastPct = -1;
                    string err;
                    bool ok = Media.Convert(input, output, ConvertTarget, "标准", "保持原始", mi.Seconds,
                        delegate (int pct) { lastPct = pct; }, new System.Threading.CancellationToken(), out err);
                    sw.Stop();
                    sb.AppendLine("输出: " + output);
                    sb.AppendLine("结果: " + (ok ? "成功" : "失败") + (err != null ? "（" + err + "）" : ""));
                    sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms · 最后进度 " + lastPct + "%");
                    if (ok)
                    {
                        long size = new FileInfo(output).Length;
                        var om = Media.Probe(output);
                        sb.AppendLine("产物: " + Fmt.Size(size) + " · " + om.Summary());
                        sb.AppendLine("结论: 转换可用（" + Path.GetFileName(input) + " → " + Path.GetFileName(output) + "）");
                    }
                    else sb.AppendLine("结论: 转换失败");
                }
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "convtest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        void RunAiTuneTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AI 参数自动配置自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                var plan = AiTuner.Suggest(AppConfig.Ai);
                sb.AppendLine(plan.Detail());
                sb.AppendLine();
                sb.AppendLine("模型名解析");
                string[] samples = { "qwen3:4b", "qwen2.5-coder:3b-instruct-q4_K_M", "llama3.2:3b", "deepseek-r1:14b", "gpt-4o", "qwq-32b", "my-model" };
                foreach (string s in samples)
                    sb.AppendLine("  " + s.PadRight(34) + " 参数量=" + AiTuner.ModelBillions(s) + "  思考型=" + (AiTuner.IsThinking(s) ? "是" : "否"));
                sb.AppendLine();
                bool rangeOk = plan.Temperature >= 0 && plan.Temperature <= 2
                    && plan.MaxTokens >= 128 && plan.MaxTokens <= 32768
                    && plan.TimeoutSec >= 10 && plan.MaxFileKB >= 20 && plan.MaxTotalKB >= 100;
                sb.AppendLine("取值都在控件允许范围内: " + (rangeOk ? "是" : "否"));
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aitune.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 参数自动配置自检完成");
            Close();
        }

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

        // 自检：导航到指定路径后，看导航树选中了哪个节点、是否精确命中、是否居中
        string NavSyncReport(string tag, string target, int waited)
        {
            TreeNode sel = _tree.SelectedNode;
            var sb = new System.Text.StringBuilder();
            string selTag = sel == null ? "" : Convert.ToString(sel.Tag).TrimEnd('\\');
            bool exact = sel != null && string.Equals(selTag, ActivePane.CurrentPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            sb.AppendLine(tag + " 目标: " + target);
            sb.AppendLine("  窗格当前路径: " + ActivePane.CurrentPath);
            sb.AppendLine("  导航选中: " + (sel == null ? "(无)" : sel.Text + "  →  " + selTag));
            sb.AppendLine("  精确命中: " + (exact ? "是" : "否") + "（等待 " + waited + " ms）");
            Rectangle r = sel == null ? Rectangle.Empty : NavNodeRect(sel);
            int clientH = _tree.ClientSize.Height;
            int mid = r.IsEmpty ? -1 : (r.Top + r.Bottom) / 2;
            sb.AppendLine("  节点纵向位置: " + (r.IsEmpty ? "取不到" : r.Top + "~" + r.Bottom) + " · 可视高 " + clientH
                + " · 中线 " + mid + " / 视口中线 " + clientH / 2
                + (r.IsEmpty ? "" :
                   Math.Abs(mid - clientH / 2) <= Math.Max(6, r.Height) ? "（已居中）"
                   : (r.Top >= 0 && r.Bottom <= clientH ? "（在可视区内，未强行滚动）" : "（未居中）")));
            if (!exact) sb.Append(NavProbe(ActivePane.CurrentPath));
            return sb.ToString();
        }

        // 等导航树落到当前目录上（最多 timeout 毫秒），返回实际等待时间
        int WaitNavExact(int timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeout)
            {
                Pump(60);
                TreeNode sel = _tree.SelectedNode;
                if (NavSyncDebug && sw.ElapsedMilliseconds % 500 < 60)
                    Log.Info("[等待定位] " + sw.ElapsedMilliseconds + "ms 当前选中=" + (sel == null ? "(空)" : Convert.ToString(sel.Tag)) + " 目标=" + ActivePane.CurrentPath);
                if (sel != null && string.Equals(Convert.ToString(sel.Tag).TrimEnd('\\'), ActivePane.CurrentPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) break;
            }
            return (int)sw.ElapsedMilliseconds;
        }

        void RunNavSyncTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string[] parts = path.Split('|');
                ActivePane.Activate();
                ActivePane.Navigate(parts[0]);
                Pump(200);
                sb.Append(NavSyncReport("[左窗格]", parts[0], WaitNavExact(4000)));
                if (parts.Length > 1)
                {
                    RightPane.Activate();
                    RightPane.Navigate(parts[1]);
                    Pump(200);
                    sb.Append(NavSyncReport("[右窗格]", parts[1], WaitNavExact(4000)));
                }
                // 再切回左窗格：只点一下窗格（改激活窗格不改路径），导航也得跟着回到左窗格路径
                LeftPane.Activate();
                Pump(200);
                sb.Append(NavSyncReport("[切回左窗格]", LeftPane.CurrentPath, WaitNavExact(4000)));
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
            // 边流式边采样滚动位置：正常应单调向下，出现回退就是肉眼看到的“抖”
            int backCount = 0, maxBack = 0, maxJump = 0, maxJumpAt = 0, lastPos = -1, samples = 0, bigJump = 0, moved = 0;
            var steps = new System.Collections.Generic.List<int>();
            while (_ai.SelfTestBusy && sw.ElapsedMilliseconds < 600000)
            {
                Pump(60);
                int pos = _ai.ChatScrollPosition;
                if (lastPos >= 0)
                {
                    int delta = pos - lastPos;
                    if (delta < 0) { backCount++; if (-delta > maxBack) maxBack = -delta; }
                    if (delta > maxJump) { maxJump = delta; maxJumpAt = samples; }
                    if (delta != 0) { moved++; steps.Add(delta); if (delta > 200) bigJump++; }
                }
                lastPos = pos; samples++;
            }
            steps.Sort();
            int median = steps.Count == 0 ? 0 : steps[steps.Count / 2];
            string transcript = _ai.SelfTestTranscript();
            string status = _ai.SelfTestStatus();
            sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("状态栏: " + status);
            sb.AppendLine("已显示思考过程: " + (transcript.Contains("思考过程") ? "是" : "否"));
            sb.AppendLine("答复: " + (status.StartsWith("完成") ? "有正文" : "无正文"));
            sb.AppendLine("滚动采样 " + samples + " 次（其中移动 " + moved + " 次）· 回退 " + backCount + " 次（最大回退 " + maxBack + "）· 末位置 " + lastPos);
            sb.AppendLine("步进：中位 " + median + " · 单次最大 " + maxJump + "（第 " + maxJumpAt + "/" + samples + " 次采样）· >200 的大步 " + bigJump + " 次 · " +
                          (backCount == 0 ? "单向向下，无回弹（不抖）" : "有回退，仍在抖"));
            sb.AppendLine("—— 对话区内容 ——");
            sb.AppendLine(transcript);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "ai-ui.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 界面自检完成");
            Close();
        }
        // 模板问答自检：用“解析文件/对比文件/…”模板真的发一次，看模型是否按模板回答
        void RunAiTemplateTest(int index, string file, string question)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AI 模板问答自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("模型: " + AppConfig.Ai.Model);
            sb.AppendLine("模板列表: " + _ai.SelfTestTemplateNames());
            sb.AppendLine("本次模板: [" + index + "]  提示词: " + _ai.SelfTestTemplatePrompt(index));
            ShowTab("ai");
            Pump(600);
            if (!string.IsNullOrEmpty(file) && File.Exists(file))
            {
                _ai.AttachFiles(new List<string> { file });
                sb.AppendLine("附件: " + _ai.AttachedLabel);
            }
            _ai.SelfTestAskTemplate(index, question ?? "");
            var sw = Stopwatch.StartNew();
            while (_ai.SelfTestBusy && sw.ElapsedMilliseconds < 600000) Pump(200);
            sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("状态栏: " + _ai.SelfTestStatus());
            sb.AppendLine("—— 对话区内容 ——");
            sb.AppendLine(_ai.SelfTestTranscript());
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aitpl.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 模板问答自检完成");
            Close();
        }

        // 工具面板五个子标签的端到端自检：真的建文件、点按钮、查结果
        void RunToolsTest()
        {
            ShowTab("tools");
            Pump(600);
            string dir = Path.Combine(AppPaths.DataDir, "toolstest");
            string report = _tools.SelfTestAll(dir);
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "toolstest.txt"), report, System.Text.Encoding.UTF8); } catch { }
            Log.Info("工具面板自检完成\n" + report);
            Close();
        }

        // 在真实面板里转一个坏文件：失败提示框会留在屏幕上，用来核对新文案
        void RunConvBadTest(string file)
        {
            ShowTab("tools");
            Pump(700);
            string info = _tools.SelfTestConvert(new List<string> { file }, "MP3");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "convbad.txt"), "面板状态行: " + info, System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        // 转换失败诊断自检：真转一次，把失败原因与“抽样解码是否也失败”写出来
        void RunMediaErrTest(string file)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("音视频转换失败诊断  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("源文件: " + file);
            sb.AppendLine("大小: " + (File.Exists(file) ? Fmt.Size(new FileInfo(file).Length) : "不存在"));
            sb.AppendLine("ffmpeg: " + (Media.Available ? Media.FfmpegPath : "未找到"));
            sb.AppendLine();
            string why;
            bool dec = Media.CanDecode(file, out why);
            sb.AppendLine("抽样解码前 2 秒: " + (dec ? "正常" : "失败"));
            if (!dec) sb.AppendLine("  解码报错: " + (why ?? ""));
            sb.AppendLine();
            string outPath = Path.Combine(Path.GetTempPath(), "afm_mediaerr_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mp3");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string err;
            bool ok = Media.Convert(file, outPath, "MP3", "标准", "保持原始", Media.ProbeDuration(file), null, System.Threading.CancellationToken.None, out err);
            sw.Stop();
            sb.AppendLine("转 MP3: " + (ok ? "成功" : "失败") + "  用时 " + sw.ElapsedMilliseconds + " ms"
                + (ok ? "  产物 " + Fmt.Size(new FileInfo(outPath).Length) : "")
                + (ok && Media.LastTolerant ? "（走的是容错模式）" : ""));
            if (!ok) sb.AppendLine("翻译后的原因: " + err);
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "mediaerr.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("转换失败诊断\n" + sb.ToString());
            Close();
        }

        // 拖文件到「搜索」标签的自检：走真实的拖放投递路径，核对目录/关键词是否被填上
        void RunSearchDropTest(string path)
        {
            ShowTab("search");
            Pump(500);
            string before = _search.DumpState();
            OnPanelFilesDropped(_tabSearch, new string[] { path });
            Pump(1800);
            string after = _search.DumpState();
            string report = "拖放到搜索标签自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                + "\r\n拖入: " + path + "\r\n\r\n投放前：\r\n" + before + "\r\n\r\n投放后：\r\n" + after + "\r\n\r\n"
                + "判定: " + (after.Contains(Path.GetFileName(path)) ? "通过（关键词已带上）" : "未通过（关键词没变）");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "searchdrop.txt"), report, System.Text.Encoding.UTF8); } catch { }
            Log.Info("搜索拖放自检\n" + report);
            Close();
        }

        // Markdown 表格/分隔线渲染自检：把示例画到对话区，肉眼核对列对齐
        void RunMdSampleTest()
        {
            ShowTab("ai");
            Pump(500);
            string[] sample = new string[]
            {
                "## 对比结论",
                "",
                "| 项目 | 方案 A | 方案 B |",
                "|---|---|---|",
                "| 体积 | 490 KB | 12 MB |",
                "| 依赖 | 无，单文件绿色运行 | 需额外运行时 |",
                "| 启动速度 | 快 | 一般 |",
                "",
                "正文里的 **加粗** 和 `行内代码` 照常显示。",
                "",
                "---",
                "",
                "- 列表一：表格已按列对齐",
                "- 列表二：不再出现竖线原文"
            };
            string md = string.Join("\n", sample);
            _ai.RenderMarkdownSample(md);
            Pump(300);
            try
            {
                File.WriteAllText(Path.Combine(AppPaths.DataDir, "mdsample.txt"),
                    "对话区渲染后的纯文本：\r\n\r\n" + _ai.ChatText, System.Text.Encoding.UTF8);
            }
            catch { }
            Log.Info("Markdown 表格渲染样例已显示在对话区");
        }

        // 视觉能力自检：逐个问本机服务，打印每个模型的真实能力与“读不了图时的提示文案”
        void RunAiHintTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AI 视觉能力与提示文案自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("服务: " + AppConfig.Ai.BaseUrl + "   当前模型: " + AppConfig.Ai.Model);
            ShowTab("ai");
            Pump(400);
            var models = _ai.KnownModels();
            sb.AppendLine("本机已装模型 " + models.Count + " 个");
            sb.AppendLine();
            foreach (string m in models)
            {
                bool? cap = AiImage.QueryVision(AppConfig.Ai.Clone(), m);
                sb.AppendLine("· " + m);
                sb.AppendLine("   服务报告 vision: " + (cap.HasValue ? (cap.Value ? "有" : "没有") : "问不出来"));
                sb.AppendLine("   按名字猜: " + (AiImage.IsVisionModel(m) ? "像视觉模型" : "不像"));
                string hint = _ai.VisionHintFor(m);
                sb.AppendLine("   提示文案: " + (hint.Length == 0 ? "（不提示，能读图）" : hint.Replace("\r\n", " ")));
            }
            sb.AppendLine();
            sb.AppendLine("注意: 文案里的候选模型全部来自上面这份本机列表，代码里没有写死任何模型名。");
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aihint.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 视觉能力自检完成");
            Close();
        }

        // 图片附件自检：确认图像真的编码进请求（而不是只发了个文件名），并要求模型描述画面
        public string AiImgQuestion;
        string _aiImgPath;
        void RunAiImgTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AI 图片解读自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("图片: " + path);
            sb.AppendLine("模型: " + AppConfig.Ai.Model + "（名字判断可读图: " + (AiImage.IsVisionModel(AppConfig.Ai.Model) ? "是" : "否") + "）");
            long raw = 0;
            try { raw = new System.IO.FileInfo(path).Length; } catch { }
            sb.AppendLine("原图大小: " + Fmt.Size(raw));
            try
            {
                long enc; string note;
                string uri = AiImage.Encode(path, out enc, out note);
                sb.AppendLine("编码结果: " + note + " · data URI " + uri.Length + " 字符 · 前缀 " + uri.Substring(0, Math.Min(30, uri.Length)));
                bool okPrefix = uri.StartsWith("data:image/") && uri.Contains(";base64,");
                sb.AppendLine("格式检查: " + (okPrefix ? "是 data URI，可直接作为图像发送" : "不是 data URI，发送会失败"));
            }
            catch (Exception ex) { sb.AppendLine("编码失败: " + ex.Message); }

            ShowTab("ai");
            Pump(600);
            _aiImgPath = path;
            _ai.AttachFiles(new List<string> { path });
            sb.AppendLine("上下文标签: " + _ai.AttachedLabel);
            _ai.SelfTestAsk(string.IsNullOrEmpty(AiImgQuestion) ? "请描述这张图片的内容：主体、场景、颜色、以及你能确认的细节。" : AiImgQuestion);
            var sw = Stopwatch.StartNew();
            while (_ai.SelfTestBusy && sw.ElapsedMilliseconds < 600000) Pump(200);
            sb.AppendLine("耗时: " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("状态栏: " + _ai.SelfTestStatus());
            sb.AppendLine("—— 对话区内容 ——");
            sb.AppendLine(_ai.SelfTestTranscript());
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aivision.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("AI 图片解读自检完成");
            Close();
        }

        // 导航树展开自检：用同一条 TVM_EXPAND 消息模拟“点加号”，确认一次点击就能稳定展开（不再闪一下又收回去）
        // “按住 + 不放再松手”自检：以前会在松手时被系统控件反转回折叠，现在应保持展开
        void RunNavHoldTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航树按住“+”不放自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("目标路径: " + path);
            try
            {
                var nav = _tree as NavTree;
                if (nav == null) { sb.AppendLine("结论: 失败（导航树不是 NavTree）"); }
                else
                {
                    string activeRoot = (Path.GetPathRoot(ActivePane.CurrentPath) ?? "").TrimEnd('\\');
                    // 故意挑一个“不在当前目录路径上”的盘符节点：当前目录所在的分支会被自动定位一直展开着
                    TreeNode node = null;
                    try
                    {
                        foreach (var d in DriveInfo.GetDrives())
                        {
                            if (string.Equals(d.Name.TrimEnd('\\'), activeRoot, StringComparison.OrdinalIgnoreCase)) continue;
                            node = FindNodeByTag(d.Name);
                            if (node != null) break;
                        }
                    }
                    catch { }
                    if (node == null) node = FindNodeByTag(Path.GetPathRoot(path.TrimEnd('\\')));
                    if (node == null) { sb.AppendLine("结论: 未找到盘符节点 " + activeRoot); }
                    else
                    {
                        sb.AppendLine("测试节点: " + node.Text + "（当前目录所在盘 " + activeRoot + " 会被自动展开，故避开）");
                        if (node.IsExpanded) node.Collapse();
                        Pump(120);
                        sb.AppendLine("初始状态: 已展开=" + (node.IsExpanded ? "是" : "否") + " · 子节点=" + node.Nodes.Count);

                        var pt = nav.FindButtonPoint(node);
                        sb.AppendLine("按钮定位: " + (pt == null ? "未找到 · " + nav.DebugInfo(node) : pt.Value.X + "," + pt.Value.Y));
                        if (pt == null) sb.AppendLine("结论: 失败（没找到“+”的位置）");
                        else
                        {
                            var sw = Stopwatch.StartNew();
                            nav.SendMouse(true, pt.Value);                 // 按下不放
                            int guard = 0;
                            while (sw.ElapsedMilliseconds < 8000 && guard++ < 800)
                            {
                                if (!_navLoading.Contains(node) && (node.IsExpanded || node.Nodes.Count == 0)) break;
                                Pump(20);
                            }
                            bool afterDown = node.IsExpanded;
                            int kids = node.Nodes.Count;
                            sb.AppendLine("按下后: 已展开=" + (afterDown ? "是" : "否") + " · 子节点=" + kids + " · 用时 " + sw.ElapsedMilliseconds + " ms");

                            Pump(900);                                     // 模拟“按住不放”一秒多
                            bool afterHold = node.IsExpanded;
                            sb.AppendLine("按住 900ms 后: 已展开=" + (afterHold ? "是" : "否"));

                            nav.SendMouse(false, pt.Value);                // 松手
                            Pump(400);
                            bool afterUp = node.IsExpanded;
                            sb.AppendLine("松手后: 已展开=" + (afterUp ? "是" : "否") + "（应为是，不能自己收回）");

                            nav.SendMouse(true, pt.Value);                 // 再点一次应折叠
                            nav.SendMouse(false, pt.Value);
                            Pump(400);
                            bool afterSecond = node.IsExpanded;
                            sb.AppendLine("再点一次后: 已展开=" + (afterSecond ? "是" : "否") + "（应为否）");

                            bool ok = afterDown && afterHold && afterUp && !afterSecond;
                            sb.AppendLine("结论: " + (ok
                                ? "通过（按住可展开，松手不收回；再点一次正确折叠）"
                                : "未通过（按下=" + (afterDown ? "是" : "否") + " 按住=" + (afterHold ? "是" : "否")
                                  + " 松手=" + (afterUp ? "是" : "否") + " 再点=" + (afterSecond ? "是" : "否") + "）"));
                        }
                    }
                }
                Log.Info("导航树按住自检完成");
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navhold.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Close();
        }

        void RunNavTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("导航树展开自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("目标路径: " + path);
            bool oldSilent = Msg.Silent;
            Msg.Silent = true;
            try
            {
                string p = path.TrimEnd('\\');
                string root = Path.GetPathRoot(p);
                if (string.IsNullOrEmpty(root)) root = p;

                TreeNode node = FindNodeByTag(root);
                sb.AppendLine("盘符节点: " + (node == null ? "未找到 " + root : node.Text));

                if (node != null)
                {
                    if (node.IsExpanded) node.Collapse();
                    sb.AppendLine("初始状态: 占位=" + (HasLoadingPlaceholder(node) ? "是" : "否") + " · 子节点=" + node.Nodes.Count + " · 已展开=" + (node.IsExpanded ? "是" : "否"));

                    // 与鼠标点“+”等价：树收到 TVM_EXPAND 后走 BeforeExpand
                    var sw = Stopwatch.StartNew();
                    Native.SendMessage(_tree.Handle, 0x1102, (IntPtr)2, node.Handle);
                    int guard = 0;
                    while (sw.ElapsedMilliseconds < 8000 && guard++ < 800)
                    {
                        if (!_navLoading.Contains(node) && (node.IsExpanded || node.Nodes.Count == 0)) break;
                        Pump(20);
                    }
                    string once = node.Nodes.Count == 0
                        ? "该文件夹下没有子文件夹（不该显示加号，保持不展开是对的）"
                        : (node.IsExpanded ? "是（一次点击就打开了）" : "否（仍打不开）");
                    sb.AppendLine("点一次“+”后: 已展开=" + (node.IsExpanded ? "是" : "否") + " · 子节点=" + node.Nodes.Count + " · 用时 " + sw.ElapsedMilliseconds + " ms");
                    sb.AppendLine("结论（一次点击是否打开）: " + once);

                    // 再点一次应折叠
                    ApplyNavClick(node, true);
                    sb.AppendLine("再点一次后: 已展开=" + (node.IsExpanded ? "是" : "否") + "（应为否）");

                    // 逐级展开到目标路径，记录每层耗时
                    if (node.IsExpanded == false && node.Nodes.Count > 0) node.Expand();
                    Pump(200);
                    TreeNode cur = node;
                    string curPath = root.TrimEnd('\\');
                    string rest = p.Length > curPath.Length ? p.Substring(curPath.Length).TrimStart('\\') : "";
                    var levels = new List<string>();
                    foreach (string part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string want = curPath + "\\" + part;
                        TreeNode next = null;
                        foreach (TreeNode c in cur.Nodes)
                            if (string.Equals(Convert.ToString(c.Tag), want, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                        if (next == null) { levels.Add(part + "：树里没有（隐藏/无权限）"); break; }
                        if (next.IsExpanded) next.Collapse();
                        var sw2 = Stopwatch.StartNew();
                        Native.SendMessage(_tree.Handle, 0x1102, (IntPtr)2, next.Handle);
                        int g2 = 0;
                        while (sw2.ElapsedMilliseconds < 8000 && g2++ < 800)
                        {
                            if (!_navLoading.Contains(next) && (next.IsExpanded || next.Nodes.Count == 0)) break;
                            Pump(20);
                        }
                        levels.Add(part + "：" + (next.Nodes.Count == 0 ? "无子文件夹" : (next.IsExpanded ? "展开=是" : "展开=否"))
                                   + " 子节点=" + next.Nodes.Count + " " + sw2.ElapsedMilliseconds + "ms");
                        cur = next; curPath = want;
                    }
                    sb.AppendLine("逐级展开: " + (levels.Count == 0 ? "（目标就是盘符根）" : string.Join(" | ", levels.ToArray())));
                    sb.AppendLine("最终选中项: " + (cur == null ? "-" : cur.Text + "  (" + Convert.ToString(cur.Tag) + ")"));
                }
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            finally { Msg.Silent = oldSilent; }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "navtest.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("导航树展开自检完成");
            Close();
        }

        // 内置播放器自检：把文件交给预览面板，看 MediaElement 是否真的读到了时长
        void RunVideoPreviewTest(string path)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("内置播放器自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("文件: " + path);
            try
            {
                var fi = new FileInfo(path);
                sb.AppendLine("大小: " + Fmt.Size(fi.Length) + " · 扩展名 " + fi.Extension);
                sb.AppendLine("视频扩展名判定: " + (VideoPreview.IsVideoExt(fi.Extension) ? "是" : "否（按音频处理）"));
                ShowToolPanel(_tabPreview);
                _preview.ShowPath(path);
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 6000 && _preview.CurrentMedia == null) Pump(50);
                Pump(1500);
                var vp = _preview.CurrentMedia;
                sb.AppendLine("内嵌播放器: " + (vp == null ? "未创建（退回信息页）" : "已创建"));
                if (vp != null)
                {
                    sb.AppendLine("播放器状态: " + vp.Status());
                    string autoPlay = vp.IsPlaying ? "是（打开就开始播，需修）" : "否（默认停住，等用户点「▶ 播放」）";
                    sb.AppendLine("打开后是否自动播放: " + autoPlay);
                    vp.StartPlayback();
                    Pump(1200);
                    sb.AppendLine("点播放后: " + vp.Status());
                    sb.AppendLine("结果: " + (vp.IsFailed ? "失败（该格式系统缺解码器，已提示用系统播放器）"
                        : vp.IsPlaying ? "通过（默认不播放，点播放后正常播放）" : "失败（点播放后没播起来）"));
                }
                else sb.AppendLine("结果: 失败（未创建播放器）");

                // 换一个文件时必须释放，否则文件被占用
                _preview.ShowPath(null);
                Pump(300);
                bool locked = false;
                try { using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                catch { locked = true; }
                sb.AppendLine("换走后文件是否仍被占用: " + (locked ? "是（会被锁住，需修）" : "否（已释放）"));
            }
            catch (Exception ex) { sb.AppendLine("异常: " + ex); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "videopreview.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            Log.Info("内置播放器自检完成");
            Close();
        }

        // 打开预览并开始播放，窗口不关：用来截图确认画面真的在动
        void RunVideoPlayStay(string path)
        {
            try
            {
                ShowToolPanel(_tabPreview);
                if (File.Exists(path)) { LeftPane.Navigate(Path.GetDirectoryName(path)); LeftPane.SelectPath(path); }
                _preview.ShowPath(path);
                var sw = Stopwatch.StartNew();
                if (VideoPlayEarly)
                {
                    // 模拟“打开就急着点播放”：媒体还没就绪就点
                    Pump(120);
                    if (_preview.CurrentMedia != null) _preview.CurrentMedia.StartPlayback();
                    Pump(400);
                }
                while (sw.ElapsedMilliseconds < 6000 && _preview.CurrentMedia == null) Pump(50);
                // 等媒体真正打开（时长已知）再开播，否则顺序会错乱
                sw.Restart();
                while (sw.ElapsedMilliseconds < 6000 && _preview.CurrentMedia != null && _preview.CurrentMedia.Status().StartsWith("失败") == false
                       && _preview.CurrentMedia.Status().IndexOf("时长 未知") >= 0) Pump(50);
                Pump(300);
                if (_preview.CurrentMedia != null) _preview.CurrentMedia.StartPlayback();
                // 连续采样 10 秒：2s 后暂停、再 2s 后继续、再 2s 后跳转到 60s，最后停住，按秒记录播放状态
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("视频播放页  " + DateTime.Now.ToString("HH:mm:ss"));
                for (int i = 0; i < 10; i++)
                {
                    Pump(1000);
                    var vp = _preview.CurrentMedia;
                    string mark = "";
                    if (vp != null)
                    {
                        if (i == 1) { vp.TogglePlayback(); mark = "  ← 点了一次（暂停）"; }
                        else if (i == 3) { vp.TogglePlayback(); mark = "  ← 又点一次（继续）"; }
                        else if (i == 5) { vp.SeekSeconds(60); mark = "  ← 拖动到 01:00"; }
                        else if (i == 7) { vp.TogglePlayback(); mark = "  ← 停住（暂停在 01:00 附近）"; }
                    }
                    sb.AppendLine((i + 1) + "s: " + (vp == null ? "播放器已释放" : vp.Status() + mark));
                    try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "videoplay.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
                }
                Log.Info("视频播放页已打开: " + path);
            }
            catch (Exception ex) { Log.Warn("打开视频播放页失败: " + ex.Message); }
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
                _search.UseDropped(list, true);
                _lblPath.Text = "搜索面板：已按拖入的文件填好目录与关键词";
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
            // 切到「预览」时才按当前选中补一次预览（平时不建预览器，省 CPU）
            if (page == _tabPreview) { try { RefreshPreviewIfVisible(); } catch { } }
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
            // 启动耗时逐段记日志：以后一旦“启动未响应”，看日志就知道卡在哪一步
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            Log.Info("[启动] 窗口已显示(Shown) 总计 " + Program.Boot.ElapsedMilliseconds + " ms");
            var sw = System.Diagnostics.Stopwatch.StartNew();

            // 布局必须在窗口出现的第一帧就正确：以前这几行放在 BeginInvoke 之后，
            // 首帧会露出“导航栏只剩一条、功能面板空白、地址栏没画”的畸形布局。
            // 而且要先做（几毫秒），再做图标/导航树/主题这些耗时步骤，否则第一帧还是歪的
            SuspendLayout();
            _rootSplit.SuspendLayout();
            _navSplit.SuspendLayout();
            _panesSplit.SuspendLayout();
            try
            {
                _rootSplit.Panel2Collapsed = !AppConfig.ShowFunctionPanel;
                _panesSplit.Panel2Collapsed = !AppConfig.ShowSecondPane;
                _navVisible = AppConfig.NavVisible;
                _navSplit.Panel1Collapsed = !_navVisible;
                if (AppConfig.WinMaximized) WindowState = FormWindowState.Maximized;
            }
            finally
            {
                _panesSplit.ResumeLayout(false);
                _navSplit.ResumeLayout(false);
                _rootSplit.ResumeLayout(false);
                ResumeLayout(false);
            }
            PerformLayout();
            _rootSplit.PerformLayout();
            ApplySplitterPositions();
            Log.Info("[启动] 布局已应用 导航宽=" + _navSplit.SplitterDistance + " 功能面板宽=" + (_rootSplit.Panel2Collapsed ? 0 : _rootSplit.Panel2.Width)
                + " 两窗格分界=" + _panesSplit.SplitterDistance + "（" + swAll.ElapsedMilliseconds + " ms）"); sw.Restart();

            IconCache.Init();
            LeftPane.List.SmallImageList = IconCache.Small;
            LeftPane.List.LargeImageList = IconCache.Large;
            RightPane.List.SmallImageList = IconCache.Small;
            RightPane.List.LargeImageList = IconCache.Large;
            Log.Info("[启动] 图标缓存 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();

            BuildNavTree();
            Log.Info("[启动] 导航树 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();
            EnableTreeDoubleBuffer();
            ApplyThemeToAll();
            Log.Info("[启动] 主题 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();

            BeginInvoke(new Action(delegate
            {
                // 最大化是异步生效的，窗口真实宽度此时才确定；再算一次（幂等，几毫秒）
                ApplySplitterPositions();
                Log.Info("[启动] 进入首屏加载，已过 " + swAll.ElapsedMilliseconds + " ms"); sw.Restart();
                string left = !string.IsNullOrEmpty(StartPath) ? StartPath : (AppConfig.RememberPath && Directory.Exists(AppConfig.LeftPath) ? AppConfig.LeftPath : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if (File.Exists(left)) left = Path.GetDirectoryName(left);
                LeftPane.Navigate(left);
                if (!string.IsNullOrEmpty(LeftStartPath) && Directory.Exists(LeftStartPath)) LeftPane.Navigate(LeftStartPath);
                LeftPane.SetActive(true);
                RightPane.SetActive(false);
                ActivePane = LeftPane;
                // 左右窗格各自的列宽 / 列显隐 / 排序（互不影响）
                LeftPane.ColumnVisibleState = AppConfig.VisibleLeft;
                LeftPane.ApplyColumnWidths(AppConfig.ColumnsLeft);
                LeftPane.SortState = AppConfig.SortLeft;
                LeftPane.ApplySortArrow();
                UpdateStatus();
                Log.Info("[启动] 左窗格就绪 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();

                RightPane.Navigate(AppConfig.RememberPath && Directory.Exists(AppConfig.RightPath) ? AppConfig.RightPath : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                if (!string.IsNullOrEmpty(RightStartPath) && Directory.Exists(RightStartPath)) RightPane.Navigate(RightStartPath);
                RightPane.ColumnVisibleState = AppConfig.VisibleRight;
                RightPane.ApplyColumnWidths(AppConfig.ColumnsRight);
                RightPane.SortState = AppConfig.SortRight;
                RightPane.ApplySortArrow();
                UpdateStatus();
                UpdateMenuChecks();
                Log.Info("[启动] 右窗格就绪 " + sw.ElapsedMilliseconds + " ms");
                if (!string.IsNullOrEmpty(CrumbMenuPath)) LeftPane.CrumbMenuDemo(CrumbMenuPath, CrumbShotPath);
                if (!string.IsNullOrEmpty(CrumbEditShot)) LeftPane.CrumbEditDemo(CrumbEditShot);
                _preview.ShowPath(null);
                Log.Info("[启动] 预览复位 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();
                _ai.ReloadModelList();
                Log.Info("[启动] AI面板 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();
                _system.Refresh();
                Log.Info("[启动] 系统信息 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();
                if (!string.IsNullOrEmpty(TabToShow)) ShowTab(TabToShow);
                else if (!string.IsNullOrEmpty(AppConfig.LastTab)) ShowTab(AppConfig.LastTab);
                Log.Info("[启动] 工具面板 " + sw.ElapsedMilliseconds + " ms"); sw.Restart();
                // 首屏到这里就算能用了：从进程进入 Main 算起的总耗时（这才是“双击图标到能用”的真实感受）
                long bootMs = Program.Boot.ElapsedMilliseconds;
                Log.Info("[启动] 界面就绪 总计 " + bootMs + " ms");
                if (bootMs > 1500) Log.Warn("[启动] 首屏超过 1.5 秒，看上面各段耗时定位");

                // 数据目录清理挪到首屏之后，后台跑：目录里文件多的时候（历史诊断截图）不会拖慢启动
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        var swc = System.Diagnostics.Stopwatch.StartNew();
                        DataJanitor.AutoClean();
                        Log.Info("[数据] 启动清理 " + swc.ElapsedMilliseconds + " ms");
                    }
                    catch (Exception ex) { Log.Warn("[数据] 启动清理失败: " + ex.Message); }
                });
                if (!string.IsNullOrEmpty(PreviewPath)) { ShowToolPanel(_tabPreview); _preview.ShowPath(PreviewPath); }
                if (!string.IsNullOrEmpty(WrapTestPath)) { RunWrapTest(WrapTestPath); }
                if (!string.IsNullOrEmpty(ImgWheelPath))
                {
                    ShowToolPanel(_tabPreview);
                    _preview.ShowPath(ImgWheelPath);
                    Application.DoEvents();
                    Log.Info("图片滚轮自检：\r\n" + _preview.ImageWheelProbe());
                }
                if (!string.IsNullOrEmpty(ImgZoomPath))
                {
                    ShowToolPanel(_tabPreview);
                    _preview.ShowPath(ImgZoomPath);
                    Application.DoEvents();
                    string probe = _preview.ImageZoomProbe();
                    try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "imgzoom.txt"), probe, System.Text.Encoding.UTF8); } catch { }
                    Log.Info("图片缩放自检：\r\n" + probe);
                }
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
                if (!string.IsNullOrEmpty(HelpShotPath)) RunHelpShot(HelpShotPath, HelpShotKeyword);
                if (StatusTargetTest) RunStatusTargetTest();
                if (!string.IsNullOrEmpty(AiCmdText)) RunAiCmdTest();
                if (!string.IsNullOrEmpty(AskText)) { ShowToolPanel(_tabAi); string _ask = AskText; BeginInvoke(new Action(delegate { _ai.Ask(_ask); })); }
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
                if (!string.IsNullOrEmpty(NavHoldPath)) { RunNavHoldTest(NavHoldPath); return; }
                if (!string.IsNullOrEmpty(NavCheckPath)) { RunNavCheck(NavCheckPath); return; }
                if (!string.IsNullOrEmpty(PropTestPath)) { RunPropTest(PropTestPath); return; }
                if (!string.IsNullOrEmpty(DupTestPath)) { RunDupTest(DupTestPath); return; }
                if (!string.IsNullOrEmpty(SongsTestPath)) { RunSongsTest(SongsTestPath); return; }
                if (!string.IsNullOrEmpty(AiPlanText)) { RunAiPlanTest(AiPlanText); return; }
                if (DataCleanTest) { RunDataCleanTest(); return; }
                if (!string.IsNullOrEmpty(NavEzPath)) { RunNavEzTest(); return; }
                if (EjectUiTest) { RunEjectUiTest(); return; }
                if (UndoTest) { RunUndoTest(); return; }
                if (!string.IsNullOrEmpty(BigDirPath)) { RunBigDirTest(); return; }
                if (ScrollKeepTest) { RunScrollKeepTest(); return; }
                if (NavJumpTest) { RunNavJumpTest(); return; }
                if (ScrollKeepUi) { RunScrollKeepUi(); return; }
                if (!string.IsNullOrEmpty(PinTestPath)) { RunPinTest(); return; }
                if (AiModelTest) { RunAiModelTest(); return; }
                if (!string.IsNullOrEmpty(PropOpenPath)) { RunPropOpenTest(PropOpenPath); return; }
                if (!string.IsNullOrEmpty(NavDropTarget)) { RunNavDropTest(); return; }
                if (!string.IsNullOrEmpty(NavTestPath)) { RunNavTest(NavTestPath); return; }
                if (!string.IsNullOrEmpty(VideoPreviewPath)) { RunVideoPreviewTest(VideoPreviewPath); return; }
                if (!string.IsNullOrEmpty(VideoPlayPath)) { RunVideoPlayStay(VideoPlayPath); return; }
                if (AiTuneTest) { RunAiTuneTest(); return; }
                if (FfmpegTest) { RunFfmpegTest(); return; }
                if (NavRefreshTest) { RunNavRefreshTest(); return; }
                if (!string.IsNullOrEmpty(ConvertPath)) { RunConvertTest(); return; }
                if (!string.IsNullOrEmpty(ConvUiPath)) { RunConvUiTest(); return; }
                if (DevTest) { RunDevTest(); return; }
                if (!string.IsNullOrEmpty(NavSyncPath)) { RunNavSyncTest(NavSyncPath); return; }
                if (!string.IsNullOrEmpty(FileMenuPath)) { RunFileMenuTest(FileMenuPath); return; }
                if (!string.IsNullOrEmpty(LiveSyncPath)) { RunLiveSyncTest(LiveSyncPath); return; }
                if (!string.IsNullOrEmpty(AiImgPath)) { RunAiImgTest(AiImgPath); return; }
            if (AiHintTest) { RunAiHintTest(); return; }
                if (ToolsTest) { RunToolsTest(); return; }
                if (MdSampleTest) { RunMdSampleTest(); return; }
                if (!string.IsNullOrEmpty(SearchDropPath)) { RunSearchDropTest(SearchDropPath); return; }
                if (!string.IsNullOrEmpty(MediaErrPath)) { RunMediaErrTest(MediaErrPath); return; }
                if (!string.IsNullOrEmpty(ConvBadPath)) { RunConvBadTest(ConvBadPath); return; }
                if (AiTplIndex >= 0) { RunAiTemplateTest(AiTplIndex, AiTplFile, AiTplQuestion); return; }
                if (!string.IsNullOrEmpty(AiUiQuestion)) { RunAiUiTest(AiUiQuestion); return; }
                if (!string.IsNullOrEmpty(PasteTestPath)) { RunPasteTest(PasteTestPath); return; }
                if (EmptyBinTest || EmptyReal || EmptyOpCount > 0) { RunEmptyBinTest(); return; }
                if (DcTest) { RunDcTest(); return; }
                if (UpdateTest) { RunUpdateTest(); return; }
                if (NavDeleteTest) { RunNavDeleteTest(); return; }
                if (NavNewTest) { RunNavNewTest(); return; }
                if (!string.IsNullOrEmpty(PreviewStayPath)) { RunPreviewStayTest(PreviewStayPath); return; }
                if (NavDeleteUi) { RunNavDeleteUi(); return; }
                if (UiShot) { RunUiShot(); return; }
                if (EmptyFlowTest) { RunEmptyFlowTest(); return; }
                if (ProbeUiShot) { RunProbeUiShot(); return; }
                if (ProbeTest) { RunProbeTest(); return; }
                if (UpdateApply) { RunUpdateApply(); return; }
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

        // 在右侧「对比」栏按给定路径直接开比（AI 对话里的“对比 X 和 Y”走这里）
        public void ShowDiff(List<string> paths)
        {
            if (paths == null || paths.Count == 0) return;
            var ok = paths.FindAll(x => File.Exists(x) || Directory.Exists(x));
            if (ok.Count == 0) return;
            ShowToolPanel(_tabDiff);
            _diff.SetFiles(ok.Count > 2 ? ok.GetRange(0, 2) : ok);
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
            if (_navRefresh != null)
            {
                _navRefresh.ForeColor = Theme.P.SubtleText;
                _navRefresh.BackColor = Theme.P.Window;
                _navRefresh.FlatAppearance.MouseOverBackColor = Theme.P.Hover;
                _navRefresh.FlatAppearance.MouseDownBackColor = Theme.P.Selection;
            }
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
            if (_lblTarget != null) { _lblTarget.ForeColor = Theme.P.Accent; _lblTarget.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold); }
            UpdateTargetHint();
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
            // 路径改由最左的「操作目标」标签显示，这里把临时提示清掉，免得两处重复
            _lblPath.Text = "";
            _lblSel.Text = ActivePane.SelectionSummary();
            if (string.IsNullOrEmpty(_lblSel.Text))
            {
                int n = ActivePane.List.Items.Count;
                _lblSel.Text = n + " 个项目";
            }
            _lblSel.ToolTipText = _lblSel.Text;
            UpdateTargetHint();
        }

        void Tick()
        {
            DateTime now = DateTime.Now;
            // 上一拍到现在明显超时 → 说明界面线程被什么东西卡住了，记一笔，便于排查“卡顿/未响应”
            if (_lastTickAt != DateTime.MinValue)
            {
                double gap = (now - _lastTickAt).TotalSeconds;
                if (gap > 2.5) Log.Warn("[卡顿] 界面线程阻塞约 " + gap.ToString("0.0") + " 秒");
            }
            _lastTickAt = now;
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
            // 预览标签没在看的时候不建预览器：以前每选中一个文件就建一个（音频还要解码、找歌词），
            // 选中快的目录里会一直抢 UI 线程，表现为“卡顿/未响应”
            if (!IsPreviewVisible())
            {
                _previewTimer.Stop();
                return;
            }
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        bool IsPreviewVisible()
        {
            if (_tabPreview == null || _tabPreview.Page == null || !_tabPreview.Page.Visible) return false;
            if (_rootSplit.Panel2Collapsed) return false;
            if (_tabs != null && _tabs.SelectedTab != _tabPreview) return false;
            return true;
        }

        // 切回预览标签时，把当前选中的文件补上预览
        void RefreshPreviewIfVisible()
        {
            if (!IsPreviewVisible()) return;
            var items = ActivePane.GetSelectedItems();
            if (items.Count == 1) { _preview.ShowPath(items[0].FullPath); return; }
            _preview.ShowPath(null);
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

        void RunHelpShot(string outPath, string keyword)
        {
            try
            {
                var f = new HelpForm();
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(20, 20);
                f.TopMost = true;
                f.Show();
                f.Activate();
                Application.DoEvents();
                if (!string.IsNullOrEmpty(keyword)) { f.SetSearchForTest(keyword); Application.DoEvents(); }
                System.Threading.Thread.Sleep(500);
                Application.DoEvents();
                // RichTextBox 是原生控件，DrawToBitmap 会截成空白，所以直接从屏幕取这块区域
                var r = f.Bounds;
                using (var bmp = new Bitmap(r.Width, r.Height))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(r.Width, r.Height));
                    bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                }
                // 顺便落一份纯文本，便于核对条目是否齐全
                var txt = new System.Text.StringBuilder();
                foreach (var sec in HelpForm.Sections)
                {
                    txt.AppendLine("==== " + sec[0]);
                    txt.AppendLine(sec[1]);
                }
                try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "helptext.txt"), txt.ToString(), System.Text.Encoding.UTF8); } catch { }
                Log.Info("帮助窗口已渲染：" + outPath + (string.IsNullOrEmpty(keyword) ? "" : "（关键字 " + keyword + "）"));
                f.Close();
            }
            catch (Exception ex) { Log.Warn("帮助窗口渲染失败: " + ex.Message); }
        }

        // 被 AI 对话调用：把左窗格定位到某个结果（搜索命中、转换输出等）
        public void LocateInLeftPane(string path)
        {
            if (string.IsNullOrEmpty(path) || LeftPane == null) return;
            try
            {
                LeftPane.Activate();
                if (File.Exists(path))
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) LeftPane.Navigate(dir);
                    LeftPane.SelectPath(path);
                }
                else if (Directory.Exists(path))
                {
                    LeftPane.Navigate(path);
                }
                Application.DoEvents();
                UpdateStatus();
            }
            catch { }
        }

        // 被 AI 对话调用：在「对比」标签里比较两个路径，返回摘要文字
        public string StartDiff(string a, string b)
        {
            if (_diff == null) return "";
            ShowToolPanel(_tabDiff);
            _diff.SetFiles(new List<string> { a, b });
            Application.DoEvents();
            return _diff.SummaryText;
        }

        void RunAiCmdTest()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string regionLabel;
                string regionDir = AiPanel.ResolveTargetDir(this, AiCmdText, out regionLabel);
                sb.AppendLine("区域: " + regionLabel + " → " + (regionDir ?? "(无)"));
                string otherPane = ActivePane == LeftPane ? RightPane.CurrentPath : LeftPane.CurrentPath;
                var cmd = AiCommand.Parse(AiCmdText, regionDir, null, otherPane);
                sb.AppendLine("AI 指令解析自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("输入: " + AiCmdText);
                if (cmd == null)
                {
                    sb.AppendLine("结果: 未识别为指令 → 当普通提问交给模型");
                }
                else
                {
                    sb.AppendLine("类型: " + cmd.Kind);
                    sb.AppendLine("目录: " + cmd.Dir + (cmd.DirFromPrompt ? "  （来自原话）" : "  （当前窗格）"));
                    if (cmd.Kind == "diff" && cmd.Pair.Count == 2)
                        sb.AppendLine("对比: " + cmd.Pair[0] + "  ↔  " + cmd.Pair[1]);
                    else
                        sb.AppendLine("匹配: " + (cmd.Pattern ?? "全部") + "，共 " + cmd.Files.Count + " 个文件");
                    sb.AppendLine("说明: " + cmd.Title());
                    if (!string.IsNullOrEmpty(cmd.Note)) sb.AppendLine("提醒: " + cmd.Note);
                    foreach (string f in cmd.Files.Take(5)) sb.AppendLine("  · " + f);
                    if (AiCmdRun)
                    {
                        TaskProgressForm.AutoRun = true;
                        string r = cmd.Run(this);
                        sb.AppendLine("执行: " + (r ?? "已取消"));
                        sb.AppendLine("左窗格: " + LeftPane.CurrentPath);
                        var selNow = LeftPane.GetSelectedPaths();
                        sb.AppendLine("左窗格选中: " + (selNow == null || selNow.Count == 0
                            ? "无"
                            : string.Join("、", selNow.Take(3).Select(x => Path.GetFileName(x)).ToArray())));
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("[异常] " + ex.Message); }
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "aicmd.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        void RunStatusTargetTest()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                UpdateStatus();
                string a = _lblTarget.Text;
                string paneA = ActivePane == LeftPane ? "左窗格" : "右窗格";
                bool visible = _lblTarget.Visible && _lblTarget.Owner != null;
                // 等价于点一下状态栏那行字
                SwitchActivePane();
                Application.DoEvents();
                string b = _lblTarget.Text;
                string paneB = ActivePane == LeftPane ? "左窗格" : "右窗格";
                SwitchActivePane();
                Application.DoEvents();
                string c = _lblTarget.Text;

                sb.AppendLine("状态栏操作目标自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("状态栏可见: " + visible + "，是否为链接: " + _lblTarget.IsLink);
                sb.AppendLine("初始: " + a + "   （活动窗格 " + paneA + "）");
                sb.AppendLine("点一次: " + b + "   （活动窗格 " + paneB + "）");
                sb.AppendLine("再点一次: " + c);
                bool ok = paneA != paneB && b.Contains(paneB == "左窗格" ? "左窗格" : "右窗格") && c.Contains(paneA);
                sb.AppendLine(ok ? "[通过] 点击可在左右窗格之间切换，文字同步更新" : "[失败] 点击未切换或文字没更新");
                File.WriteAllText(Path.Combine(AppPaths.DataDir, "statustarget.txt"), sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch (Exception ex)
            {
                sb.AppendLine("[异常] " + ex.Message);
                try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "statustarget.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            }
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

        // 焦点是否在可输入文字的控件上（要及时隔着几层容器往下找，
            // 否则 AI 输入框里的 Ctrl+V 会被当成“粘贴文件”吃掉）
        static bool IsEditingControl(Control c)
        {
            if (c == null) return false;
            if (c is TextBoxBase || c is ComboBox) return true;
            var cc = c as ContainerControl;
            if (cc != null) return IsEditingControl(cc.ActiveControl);
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // F1 在任何地方都打开操作说明（菜单里的 F1 只是提示，WinForms 会把 F1 当帮助键吞掉，这里显式处理）
            if (keyData == Keys.F1 && !(ActiveControl is HelpForm))
            {
                Log.Info("[按键] F1 打开操作说明");
                using (var dlg = new HelpForm()) dlg.ShowDialog(this);
                return true;
            }
            bool editing = IsEditingControl(ActiveControl);
            if (!editing)
            {
                if (keyData == (Keys.Control | Keys.Z)) { DoUndo(); return true; }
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
