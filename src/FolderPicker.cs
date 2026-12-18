using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AfmEst
{
    /// <summary>
    /// 目标位置选择框：左边是树（此电脑 → 各磁盘 → 文件夹，展开时才读子目录），
    /// 上面一条路径框可直接粘贴/输入，所以“复制到某个磁盘根”和“复制到某个深层文件夹”都能一次选到。
    /// </summary>
    public class FolderPickerDialog : Form
    {
        TreeView _tree;
        TextBox _tbPath;
        Button _btnUp, _btnNew, _btnOk, _btnCancel;
        Label _lblHint;
        string _start;

        public string SelectedPath { get; private set; }

        public FolderPickerDialog(string title, string hint, string startPath)
        {
            Text = title;
            Font = new Font("Microsoft YaHei UI", 9f);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 460);
            MinimumSize = new Size(460, 380);
            _start = startPath;

            _lblHint = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Padding = new Padding(10, 6, 10, 0),
                Text = hint ?? "选择目标位置（磁盘根或任意文件夹都可以）"
            };

            var bar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(10, 4, 10, 4) };
            _btnUp = new Button { Text = "上一级", Dock = DockStyle.Left, Width = 68, Height = 26 };
            _tbPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = false };
            bar.Controls.Add(_tbPath);
            bar.Controls.Add(_btnUp);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(10, 8, 10, 8) };
            _btnOk = new Button { Text = "确定", Dock = DockStyle.Right, Width = 84, Height = 28 };
            _btnCancel = new Button { Text = "取消", Dock = DockStyle.Right, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
            _btnNew = new Button { Text = "新建文件夹", Dock = DockStyle.Left, Width = 96, Height = 28 };
            bottom.Controls.Add(_btnOk);
            bottom.Controls.Add(_btnCancel);
            bottom.Controls.Add(_btnNew);

            _tree = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false,
                FullRowSelect = true,
                ShowLines = false,
                ShowRootLines = false,
                BorderStyle = BorderStyle.None,
                ItemHeight = 22
            };
            _tree.BeforeExpand += OnBeforeExpand;
            _tree.AfterSelect += OnAfterSelect;

            Controls.Add(_tree);
            Controls.Add(bar);
            Controls.Add(bottom);
            Controls.Add(_lblHint);

            _btnUp.Click += delegate { GoUp(); };
            _tbPath.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                NavigateTo(_tbPath.Text.Trim());
            };
            _btnNew.Click += delegate { NewFolder(); };
            _btnOk.Click += delegate { Accept(); };
            AcceptButton = _btnOk;
            CancelButton = _btnCancel;

            Load += delegate
            {
                BuildRoots();
                NavigateTo(string.IsNullOrEmpty(_start) || !Directory.Exists(_start) ? null : _start);
            };
            Theme.Apply(this);
        }

        /// <summary>自检用：不显示窗口，直接把树建好并定位到初始路径，返回路径框里的值。</summary>
        public string ProbeStart()
        {
            BuildRoots();
            NavigateTo(_start);
            return _tbPath.Text;
        }

        void BuildRoots()
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();

            var quick = new TreeNode("快速访问");
            AddQuick(quick, "桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddQuick(quick, "下载", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            AddQuick(quick, "文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddQuick(quick, "图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            AddQuick(quick, "音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            AddQuick(quick, "视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            _tree.Nodes.Add(quick);
            quick.Expand();

            var pc = new TreeNode("此电脑") { Tag = null };
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady) continue;
                        if (d.DriveType == DriveType.CDRom && !d.IsReady) continue;
                        string label = "";
                        try { label = d.VolumeLabel; } catch { }
                        string kind = d.DriveType == DriveType.Removable ? "可移动磁盘" : d.DriveType == DriveType.Fixed ? "本地磁盘" : d.DriveType.ToString();
                        string text = (string.IsNullOrEmpty(label) ? kind : label) + " (" + d.Name.TrimEnd('\\') + ")"
                                      + (d.DriveType == DriveType.Removable ? "  ← U 盘" : "");
                        var node = new TreeNode(text) { Tag = d.Name };
                        node.Nodes.Add(new TreeNode("…"));
                        pc.Nodes.Add(node);
                    }
                    catch { }
                }
            }
            catch { }
            _tree.Nodes.Add(pc);
            pc.Expand();
            _tree.EndUpdate();
        }

        void AddQuick(TreeNode parent, string text, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            var n = new TreeNode(text) { Tag = path };
            n.Nodes.Add(new TreeNode("…"));
            parent.Nodes.Add(n);
        }

        void OnBeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            LoadChildren(e.Node);
        }

        // 把一级子目录读进节点（只在还挂着“…”占位时读一次）
        void LoadChildren(TreeNode n)
        {
            if (n == null) return;
            bool placeholder = n.Nodes.Count == 1 && n.Nodes[0].Text == "…";
            if (!placeholder) return;   // 已加载过（或本来就空）就不再读
            string path = Convert.ToString(n.Tag);
            n.Nodes.Clear();
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var dirs = new DirectoryInfo(path).GetDirectories();
                Array.Sort(dirs, delegate (DirectoryInfo a, DirectoryInfo b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
                foreach (var d in dirs)
                {
                    try
                    {
                        if ((d.Attributes & (FileAttributes.System | FileAttributes.Hidden)) != 0) continue;
                        var c = new TreeNode(d.Name) { Tag = d.FullName };
                        c.Nodes.Add(new TreeNode("…"));
                        n.Nodes.Add(c);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Warn("选择目标：读取 " + path + " 失败 " + ex.Message); }
            if (n.Nodes.Count == 0) n.Nodes.Add(new TreeNode("（没有子文件夹）") { Tag = null });
        }

        void OnAfterSelect(object sender, TreeViewEventArgs e)
        {
            string path = Convert.ToString(e.Node == null ? null : e.Node.Tag);
            if (!string.IsNullOrEmpty(path)) _tbPath.Text = path;
        }

        // 按路径定位：逐级展开到目标，选中并显示
        void NavigateTo(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try
            {
                string full = Path.GetFullPath(path).TrimEnd('\\');
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root)) return;
                string rootNorm = Norm(root);

                // 先在“此电脑”里找到对应盘（盘符根也算：Tag 是 "E:\"，比较时统一去掉尾部反斜杠）
                TreeNode cur = null;
                foreach (TreeNode pc in _tree.Nodes)
                {
                    foreach (TreeNode n in pc.Nodes)
                    {
                        if (string.Equals(Norm(Convert.ToString(n.Tag)), rootNorm, StringComparison.OrdinalIgnoreCase)) { cur = n; break; }
                    }
                    if (cur != null) break;
                }
                if (cur == null) return;

                string[] parts = full.Substring(rootNorm.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    LoadChildren(cur);                 // 不依赖 Expand 事件：窗口还没显示时它不一定触发
                    TreeNode next = null;
                    foreach (TreeNode c in cur.Nodes)
                        if (string.Equals(c.Text, part, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                    if (next == null) break;
                    cur = next;
                }
                try { if (!cur.IsExpanded) cur.Expand(); } catch { }
                _tree.SelectedNode = cur;
                try { cur.EnsureVisible(); } catch { }
                _tbPath.Text = Convert.ToString(cur.Tag);
            }
            catch (Exception ex) { Log.Warn("选择目标：定位失败 " + ex.Message); }
        }

        static string Norm(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFullPath(path).TrimEnd('\\'); }
            catch { return path.TrimEnd('\\'); }
        }

        void GoUp()
        {
            string path = _tbPath.Text.Trim();
            if (!Directory.Exists(path)) return;
            try
            {
                string parent = Path.GetDirectoryName(path.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) NavigateTo(parent);
            }
            catch { }
        }

        void NewFolder()
        {
            string basePath = _tbPath.Text.Trim();
            if (!Directory.Exists(basePath)) { Msg.Warn("请先选中一个存在的文件夹，再在里面新建。"); return; }
            string name = Dialogs.Input(this, "新建文件夹", "文件夹名称：", "新建文件夹");
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                string target = Path.Combine(basePath, name.Trim());
                if (Directory.Exists(target)) { Msg.Warn("已经有同名文件夹了。"); return; }
                Directory.CreateDirectory(target);
                NavigateTo(target);
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "新建文件夹")); }
        }

        void Accept()
        {
            string path = _tbPath.Text.Trim();
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                Msg.Warn("这个位置现在不存在，请重新选一个文件夹或磁盘。");
                return;
            }
            SelectedPath = path.TrimEnd('\\');
            if (SelectedPath.Length == 2 && SelectedPath[1] == ':') SelectedPath += "\\";   // 盘符根保留反斜杠
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
