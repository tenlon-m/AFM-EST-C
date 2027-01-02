using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class PreviewPanel : UserControl
    {
        Label _title;
        ToolStrip _bar;
        Panel _host;
        string _path;
        // 上一次真正渲染的文件标识（路径 + 大小 + 修改时间）：用来判断“还是同一个没变的文件”
        string _stampPath;
        long _stampLen;
        DateTime _stampTime;
        Image _image;
        bool _zoomFit = true;
        Panel _imgView;                 // 图片预览视口（装绘制区 + 两个滚动条）
        Panel _imgCanvas;               // 实际绘制图片的面板
        VScrollBar _imgV;
        HScrollBar _imgH;
        public VideoPreview CurrentMedia;    // 当前内嵌播放器（自检用，没有则为 null）

        // 自检用：模拟一次滚轮，确认鼠标停在预览上能滚动图片（--imgwheel）
        public string ImageWheelProbe()
        {
            if (_imgCanvas == null || _image == null) return "（没有正在预览的图片）";
            var sb = new System.Text.StringBuilder();
            var form = FindForm();
            try
            {
                if (form != null) { form.TopMost = true; form.Location = new Point(120, 60); Application.DoEvents(); }
                _zoomFit = false;
                ApplyImageMode();
                Application.DoEvents();
                int before = _imgV.Value;
                Point screen = _imgCanvas.PointToScreen(new Point(_imgCanvas.Width / 2, _imgCanvas.Height / 2));
                IntPtr lp = (IntPtr)((screen.Y << 16) | (screen.X & 0xFFFF));
                IntPtr wp = (IntPtr)((-120 & 0xFFFF) << 16);        // 向下滚一格
                PostMessage(_imgCanvas.Handle, 0x020A, wp, lp);
                Application.DoEvents();
                System.Threading.Thread.Sleep(120);
                Application.DoEvents();
                int after = _imgV.Value;
                sb.AppendLine("滚轮前=" + before + " 滚轮后=" + after + " 变化=" + (after - before));
                sb.AppendLine("滚轮生效: " + (after > before));
                sb.AppendLine("路由轨迹: " + WheelTrace);
                try
                {
                    var b = new Bitmap(_imgView.Width, _imgView.Height);
                    _imgView.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                    b.Save(System.IO.Path.Combine(AppPaths.DataDir, "imgwheel.png"), System.Drawing.Imaging.ImageFormat.Png);
                    b.Dispose();
                }
                catch { }
            }
            catch (Exception ex) { sb.AppendLine("出错: " + ex.Message); }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(AppPaths.DataDir, "imgwheel.txt"), sb.ToString(), System.Text.Encoding.UTF8); } catch { }
            return sb.ToString();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        // 自检用：把当前图片切到「原始大小」，报告滚动相关尺寸（--imgzoom）
        public string ImageZoomProbe()
        {
            if (_imgCanvas == null || _image == null) return "（没有正在预览的图片）";
            _zoomFit = false;
            ApplyImageMode();
            Application.DoEvents();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("图片: " + _image.Width + " × " + _image.Height + " px");
            sb.AppendLine("视口: " + _imgView.ClientSize.Width + " × " + _imgView.ClientSize.Height);
            sb.AppendLine("绘制区: " + _imgCanvas.ClientSize.Width + " × " + _imgCanvas.ClientSize.Height);
            sb.AppendLine("横滚动条 可见=" + _imgH.Visible + " 范围=" + _imgH.Minimum + ".." + _imgH.Maximum + " 值=" + _imgH.Value + " 可视宽=" + _imgH.LargeChange);
            sb.AppendLine("竖滚动条 可见=" + _imgV.Visible + " 范围=" + _imgV.Minimum + ".." + _imgV.Maximum + " 值=" + _imgV.Value + " 可视高=" + _imgV.LargeChange);
            // 滚到最右下，确认能滚到底、绘制偏移生效
            _imgH.Value = Math.Max(_imgH.Minimum, _imgH.Maximum - _imgH.LargeChange + 1);
            _imgV.Value = Math.Max(_imgV.Minimum, _imgV.Maximum - _imgV.LargeChange + 1);
            Application.DoEvents();
            sb.AppendLine("滚到右下后: 横=" + _imgH.Value + " 竖=" + _imgV.Value);
            sb.AppendLine("横条能否滚到底: " + (_imgH.Maximum - _imgH.LargeChange + 1 == _imgH.Value));
            File.WriteAllText(System.IO.Path.Combine(AppPaths.DataDir, "imgzoom.txt"), sb.ToString(), System.Text.Encoding.UTF8);
            string shot = System.IO.Path.Combine(AppPaths.DataDir, "imgzoom.png");
            try
            {
                var b = new Bitmap(_imgView.Width, _imgView.Height);
                _imgView.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                b.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                b.Dispose();
            }
            catch (Exception ex) { Log.Warn("图片缩放截图失败: " + ex.Message); }

            // 再切回「适应窗口」：两条滚动条都应消失、图片居中
            _zoomFit = true;
            ApplyImageMode();
            Application.DoEvents();
            sb.AppendLine("切回适应窗口: 横可见=" + _imgH.Visible + " 竖可见=" + _imgV.Visible + " 绘制区=" + _imgCanvas.Width + "×" + _imgCanvas.Height);
            try
            {
                var b2 = new Bitmap(_imgView.Width, _imgView.Height);
                _imgView.DrawToBitmap(b2, new Rectangle(0, 0, b2.Width, b2.Height));
                b2.Save(System.IO.Path.Combine(AppPaths.DataDir, "imgzoom_fit.png"), System.Drawing.Imaging.ImageFormat.Png);
                b2.Dispose();
            }
            catch { }
            return sb.ToString();
        }

        public PreviewPanel()
        {
            BuildUi();
        }

        void BuildUi()
        {
            BackColor = Theme.P.Window;

            var top = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 4, 6, 2) };
            _title = new Label { Dock = DockStyle.Fill, Text = "预览", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            top.Controls.Add(_title);

            _bar = new ToolStrip();
            _bar.Dock = DockStyle.Top;
            _bar.GripStyle = ToolStripGripStyle.Hidden;
            _bar.Height = 30;
            _bar.Padding = new Padding(4, 1, 4, 1);
            _bar.Items.Add(BarButton("\uE8E5", "打开", delegate { if (_path != null) Shell.Open(_path); }));
            _bar.Items.Add(BarButton("\uE8C8", "复制路径", delegate { if (_path != null) Shell.CopyText(_path); }));
            _bar.Items.Add(BarButton("\uE72C", "刷新", delegate { ShowPathForce(_path); }));
            _bar.Items.Add(new ToolStripSeparator());
            _bar.Items.Add(BarButton("\uE71E", "适应窗口", delegate { _zoomFit = true; ApplyImageMode(); }));
            _bar.Items.Add(BarButton("\uE8A3", "原始大小", delegate { _zoomFit = false; ApplyImageMode(); }));
            _wrapBtn = new ToolStripButton();
            _wrapBtn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _wrapBtn.AutoSize = false;
            _wrapBtn.Width = 28;
            _wrapBtn.Height = 24;
            _wrapBtn.ImageScaling = ToolStripItemImageScaling.None;
            _wrapBtn.ToolTipText = WrapTip(AppConfig.PreviewWrap);
            _wrapBtn.Click += delegate { ToggleWrap(); };
            _bar.Items.Add(_wrapBtn);
            UpdateWrapVisual();

            _host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.P.Surface, Padding = new Padding(1) };

            Controls.Add(_host);
            Controls.Add(_bar);
            Controls.Add(top);
        }

        ToolStripButton BarButton(string glyph, string tip, EventHandler handler)
        {
            var b = new ToolStripButton();
            b.Text = glyph;
            b.Font = new Font("Segoe MDL2 Assets", 11f);
            b.ToolTipText = tip;
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.AutoSize = false;
            b.Width = 28;
            b.Click += handler;
            return b;
        }

        // 「自动换行」图标：关＝灰色折行符号，开＝主题色圆角底 + 白色折行符号，一眼能分出按没按下
        static string WrapTip(bool on)
        {
            return on ? "自动换行：已开启（点击关闭，会记住选择）" : "自动换行：已关闭（点击开启，会记住选择）";
        }

        static Image MakeWrapIcon(bool on)
        {
            var bmp = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                if (on)
                {
                    using (var path = new GraphicsPath())
                    {
                        const int r = 4;
                        path.AddArc(0, 0, r * 2, r * 2, 180, 90);
                        path.AddArc(18 - r * 2, 0, r * 2, r * 2, 270, 90);
                        path.AddArc(18 - r * 2, 18 - r * 2, r * 2, r * 2, 0, 90);
                        path.AddArc(0, 18 - r * 2, r * 2, r * 2, 90, 90);
                        path.CloseFigure();
                        using (var bg = new SolidBrush(Theme.P.Accent)) g.FillPath(bg, path);
                    }
                }
                Color c = on ? Color.White : Theme.P.SubtleText;
                using (var pen = new Pen(c, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLine(pen, 3.4f, 4.4f, 14.6f, 4.4f);       // 第一行：整行到底
                    g.DrawLine(pen, 3.4f, 8.2f, 12.0f, 8.2f);       // 第二行：写到右边界
                    // 折行的钩子：右边界向下、再向左回到下一行
                    g.DrawLine(pen, 12.0f, 8.2f, 14.4f, 8.2f);
                    g.DrawLine(pen, 14.4f, 8.2f, 14.4f, 12.2f);
                    g.DrawLine(pen, 14.4f, 12.2f, 10.0f, 12.2f);
                    // 钩子末端的箭头（朝左）
                    g.DrawLine(pen, 10.0f, 12.2f, 11.8f, 10.9f);
                    g.DrawLine(pen, 10.0f, 12.2f, 11.8f, 13.5f);
                    g.DrawLine(pen, 3.4f, 12.2f, 7.0f, 12.2f);      // 折下来的那一小行
                }
            }
            return bmp;
        }

        // 按下/松开、换主题后刷新图标与提示
        void UpdateWrapVisual()
        {
            if (_wrapBtn == null) return;
            bool on = AppConfig.PreviewWrap;
            _wrapBtn.Checked = on;
            var prev = _wrapBtn.Image;
            _wrapBtn.Image = MakeWrapIcon(on);
            if (prev != null) prev.Dispose();
            _wrapBtn.ToolTipText = WrapTip(on);
        }

        // 当前预览里可以换行的文本框（文本 / Word / PPT / 十六进制都算）
        readonly List<RichTextBox> _wrapBoxes = new List<RichTextBox>();
        ToolStripButton _wrapBtn;

        // 新预览内容建好后登记文本框：按记住的选择先设好换行
        void TrackWrapBox(RichTextBox rtb)
        {
            if (rtb == null) return;
            try { rtb.WordWrap = AppConfig.PreviewWrap; } catch { }
            _wrapBoxes.Add(rtb);
            if (_wrapBtn != null) { _wrapBtn.Enabled = true; _wrapBtn.Checked = AppConfig.PreviewWrap; }
        }

        void ToggleWrap()
        {
            AppConfig.PreviewWrap = !AppConfig.PreviewWrap;
            try { AppConfig.Save(); } catch { }
            UpdateWrapVisual();
            foreach (var b in _wrapBoxes.ToArray())
            {
                try { if (b != null && !b.IsDisposed) b.WordWrap = AppConfig.PreviewWrap; } catch { }
            }
        }

        // 自检用：当前“自动换行”按钮与文本框的状态
        public string WrapStateText()
        {
            var sb = new StringBuilder();
            sb.Append("按钮存在=").Append(_wrapBtn != null);
            if (_wrapBtn != null)
            {
                sb.Append("，可用=").Append(_wrapBtn.Enabled)
                  .Append("，按下=").Append(_wrapBtn.Checked)
                  .Append("，图标宽=").Append(_wrapBtn.Image == null ? 0 : _wrapBtn.Image.Width)
                  .Append("，提示=").Append(_wrapBtn.ToolTipText);
                try
                {
                    var im = _wrapBtn.Image as Bitmap;
                    if (im != null) sb.Append("，左上像素=").Append(im.GetPixel(2, 2).ToArgb().ToString("X8"));
                }
                catch { }
            }
            sb.Append("，文本框 ").Append(_wrapBoxes.Count).Append(" 个");
            foreach (var b in _wrapBoxes)
            {
                try { sb.Append("，WordWrap=").Append(b == null || b.IsDisposed ? "(已释放)" : b.WordWrap.ToString()); } catch { }
            }
            sb.Append("，配置 previewWrap=").Append(AppConfig.PreviewWrap);
            return sb.ToString();
        }

        // 自检用：等价于点一下“自动换行”按钮
        public void ToggleWrapForTest() { ToggleWrap(); }

        public void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            _host.BackColor = Theme.P.Surface;
            _bar.BackColor = Theme.P.Toolbar;
            _bar.Renderer = new FlatToolStripRenderer();
            _bar.ForeColor = Theme.P.Text;
            UpdateWrapVisual();
            if (_path != null) ShowPathForce(_path);
        }

        void ClearHost()
        {
            CurrentMedia = null;
            _imgView = null;
            _imgCanvas = null;
            _imgV = null;
            _imgH = null;
            _host.SuspendLayout();
            foreach (Control c in _host.Controls) c.Dispose();
            _host.Controls.Clear();
            _host.ResumeLayout();
            _wrapBoxes.Clear();
            if (_wrapBtn != null) { _wrapBtn.Enabled = false; _wrapBtn.Checked = AppConfig.PreviewWrap; }
            if (_image != null) { _image.Dispose(); _image = null; }
        }

        public void ShowPath(string path)
        {
            ShowPath(path, false);
        }

        // 强制重建（刷新按钮、换主题时用）
        void ShowPathForce(string path)
        {
            ShowPath(path, true);
        }

        // 同一个文件、内容没变时直接返回：窗格因为“别的程序往目录里存了个文件”而刷新时会重发一次选中，
        // 以前这里会清空重建 —— 正在看的图片缩放/滚动位置、文本滚动、视频播放进度全丢。
        bool SameAsShown(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    return string.Equals(_stampPath, path, StringComparison.OrdinalIgnoreCase) && _stampLen < 0;
                var fi = new FileInfo(path);
                if (!fi.Exists) return false;
                return string.Equals(_stampPath, path, StringComparison.OrdinalIgnoreCase)
                       && fi.Length == _stampLen
                       && fi.LastWriteTimeUtc == _stampTime;
            }
            catch { return false; }
        }

        // 自检用：真正渲染了几次（同一文件没变时不应该增加）、当前标题、强制重建一次
        public int RenderCount;
        public string TitleForTest { get { return _title == null ? "" : _title.Text; } }
        public void ForceRefreshForTest() { ShowPathForce(_path); }

        void ShowPath(string path, bool force)
        {
            if (!force && !string.IsNullOrEmpty(path) && string.Equals(path, _path, StringComparison.OrdinalIgnoreCase)
                && SameAsShown(path))
                return;
            RenderCount++;
            _path = path;
            _legacyToken++;
            ClearHost();
            if (string.IsNullOrEmpty(path))
            {
                _stampPath = null;
                _title.Text = "预览";
                ShowHint("选择文件以查看预览");
                return;
            }
            if (Directory.Exists(path))
            {
                _stampPath = path; _stampLen = -1; _stampTime = DateTime.MinValue;
                ShowFolder(path);
                return;
            }
            if (!File.Exists(path))
            {
                _stampPath = null;
                _title.Text = Path.GetFileName(path);
                ShowHint("文件不存在或已被移动");
                return;
            }
            try
            {
                var fi = new FileInfo(path);
                _stampPath = path; _stampLen = fi.Length; _stampTime = fi.LastWriteTimeUtc;
            }
            catch { _stampPath = null; }

            _title.Text = Path.GetFileName(path) + "   ·   " + Fmt.Size(new FileInfo(path).Length);
            string ext = Path.GetExtension(path).ToLowerInvariant();

            if (FilePane.IsArchive(path))
            {
                if (ext == ".zip") ShowArchive(path);
                else ShowArchive7z(path);
                return;
            }
            if (IsImage(ext))
            {
                ShowImage(path);
                return;
            }
            if (OfficePreview.IsWord(ext))
            {
                ShowWord(path);
                return;
            }
            if (ext == ".csv")
            {
                ShowSheet(path, true);
                return;
            }
            if (OfficePreview.IsSheet(ext))
            {
                ShowSheet(path, false);
                return;
            }
            if (OfficePreview.IsSlide(ext))
            {
                ShowSlide(path);
                return;
            }
            if (LegacyOffice.IsLegacyDoc(ext)) { ShowLegacyWord(path); return; }
            if (LegacyOffice.IsLegacySheet(ext)) { ShowLegacySheet(path); return; }
            if (LegacyOffice.IsLegacySlide(ext)) { ShowLegacySlide(path); return; }
            if (ext == ".pdf")
            {
                ShowPdf(path);
                return;
            }
            if (IsMedia(ext))
            {
                ShowMedia(path, ext);
                return;
            }
            if (TextFile.IsText(path) || IsLikelyText(path))
            {
                ShowText(path);
                return;
            }
            ShowHex(path);
        }

        static bool IsImage(string ext)
        {
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".ico" || ext == ".tif" || ext == ".tiff" ||
                   ext == ".webp" || ext == ".heic" || ext == ".heif" || ext == ".avif" || ext == ".jfif" || ext == ".dib" || ext == ".wmf" || ext == ".emf";
        }

        static bool IsMedia(string ext)
        {
            return ext == ".mp3" || ext == ".wav" || ext == ".flac" || ext == ".aac" || ext == ".m4a" || ext == ".ogg" ||
                   ext == ".wma" || ext == ".aiff" || ext == ".opus" || ext == ".ac3" || ext == ".eac3" || ext == ".dts" ||
                   ext == ".ape" || ext == ".mka" || ext == ".wv" || ext == ".amr" || ext == ".m4b" || VideoPreview.IsVideoExt(ext);
        }

        static bool IsLikelyText(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int len = (int)Math.Min(2048, fs.Length);
                    byte[] buf = new byte[len];
                    int n = fs.Read(buf, 0, len);
                    for (int i = 0; i < n; i++)
                        if (buf[i] == 0) return false;
                    return true;
                }
            }
            catch { return false; }
        }

        void ShowHint(string text)
        {
            var lbl = new Label { Dock = DockStyle.Fill, Text = text, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.P.SubtleText };
            _host.Controls.Add(lbl);
        }

        void ShowFolder(string path)
        {
            _title.Text = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(_title.Text)) _title.Text = path;
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), AutoScroll = true };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            AddInfoRow(stack, "位置", path);
            AddInfoRow(stack, "类型", "文件夹");
            try
            {
                var di = new DirectoryInfo(path);
                AddInfoRow(stack, "创建时间", Fmt.DateTime2(di.CreationTime));
                AddInfoRow(stack, "修改时间", Fmt.DateTime2(di.LastWriteTime));
                AddInfoRow(stack, "属性", di.Attributes.ToString());
                int files = 0, dirs = 0;
                try { files = di.EnumerateFiles().Count(); dirs = di.EnumerateDirectories().Count(); } catch { }
                AddInfoRow(stack, "直接包含", files + " 个文件, " + dirs + " 个文件夹");
            }
            catch (Exception ex) { AddInfoRow(stack, "错误", ex.Message); }
            var sizeRow = AddInfoRow(stack, "总大小", "计算中...");
            panel.Controls.Add(stack);
            _host.Controls.Add(panel);

            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                long size = FsUtil.DirectorySize(path, CancellationToken.None);
                try { BeginInvoke(new Action(delegate { sizeRow.Text = Fmt.Size(size); })); } catch { }
            });
        }

        Label AddInfoRow(FlowLayoutPanel parent, string key, string value)
        {
            var row = new Panel { Width = Math.Max(200, _host.Width - 50), Height = 26, Margin = new Padding(0, 2, 0, 2) };
            var k = new Label { Text = key, Dock = DockStyle.Left, Width = 92, ForeColor = Theme.P.SubtleText, TextAlign = ContentAlignment.MiddleLeft };
            var v = new Label { Text = value, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            row.Controls.Add(v);
            row.Controls.Add(k);
            parent.Controls.Add(row);
            return v;
        }

        void ShowText(string path)
        {
            var rtb = new RichTextBox();
            rtb.Dock = DockStyle.Fill;
            rtb.ReadOnly = true;
            rtb.BorderStyle = BorderStyle.None;
            rtb.WordWrap = false;
            rtb.DetectUrls = false;
            rtb.BackColor = Theme.P.Surface;
            rtb.ForeColor = Theme.P.Text;
            rtb.Font = new Font("Consolas", 9.5f);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".md" || ext == ".txt" || ext == ".log" || ext == ".csv")
                rtb.Font = new Font("Microsoft YaHei UI", 9.5f);

            // 底栏：左边显示探测到的编码/大小，右边可手动切换编码（自动识别不准时可自救）
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(8, 3, 6, 2) };
            var note = new Label { Dock = DockStyle.Fill, ForeColor = Theme.P.SubtleText, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            var cb = new ComboBox { Dock = DockStyle.Right, Width = 104, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
            cb.Items.AddRange(new object[] { "自动识别", "UTF-8", "ANSI(GBK)", "UTF-16 LE", "UTF-16 BE", "Latin-1" });
            bar.Controls.Add(note);
            bar.Controls.Add(cb);

            Action<Encoding> load = delegate(Encoding forced)
            {
                try
                {
                    Encoding enc;
                    bool truncated;
                    long size;
                    string text = forced == null
                        ? TextFile.ReadText(path, 600 * 1024, out enc, out truncated, out size)
                        : TextFile.ReadTextWith(path, 600 * 1024, forced, out enc, out truncated, out size);
                    if (ext == ".md") RenderMarkdown(rtb, text);
                    else rtb.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    note.Text = "编码 " + EncName(enc) + (forced != null ? "（手动）" : "") + "  ·  " + Fmt.Size(size) + (truncated ? "（仅显示前 600 KB）" : "");
                }
                catch (Exception ex)
                {
                    rtb.Text = Msg.Friendly(ex, "读取文件");
                }
            };

            bool loading = true;
            cb.SelectedIndexChanged += delegate
            {
                if (loading) return;
                Encoding sel = null;
                switch (cb.SelectedIndex)
                {
                    case 1: sel = new UTF8Encoding(false); break;
                    case 2: try { sel = Encoding.GetEncoding(54936); } catch { sel = Encoding.Default; } break;
                    case 3: sel = Encoding.Unicode; break;
                    case 4: sel = Encoding.BigEndianUnicode; break;
                    case 5: sel = Encoding.GetEncoding(28591); break;
                }
                load(sel);
            };
            cb.SelectedIndex = 0;
            loading = false;
            load(null);

            _host.Controls.Add(rtb);
            _host.Controls.Add(bar);
            TrackWrapBox(rtb);      // 文本框建好后按记住的选择设好换行
        }

        static string EncName(Encoding enc)
        {
            if (enc == null) return "?";
            try
            {
                int cp = enc.CodePage;
                if (cp == 65001) return "UTF-8";
                if (cp == 54936) return "GB18030";
                if (cp == 936) return "GBK";
                if (cp == 1200) return "UTF-16 LE";
                if (cp == 1201) return "UTF-16 BE";
                if (cp == 12000) return "UTF-32 LE";
                if (cp == 12001) return "UTF-32 BE";
                if (cp == 28591) return "Latin-1";
                return enc.WebName;
            }
            catch { return "?"; }
        }

        void ShowImage(string path)
        {
            try
            {
                _image = ImageLoader.Load(path);
            }
            catch (Exception ex)
            {
                ShowHint(Msg.Friendly(ex, "加载图片"));
                return;
            }
            // 自己画，而不是让 PictureBox 直接持有 Image：绘图异常能兜住，不会弹“GDI+ 中发生一般性错误”
            Color bg = Theme.P.Dark ? Color.FromArgb(30, 30, 30) : Color.FromArgb(250, 250, 250);
            var view = new Panel { Dock = DockStyle.Fill, BackColor = bg };
            var canvas = new WheelPanel { BackColor = bg };
            var vbar = new VScrollBar { Visible = false, SmallChange = 48 };
            var hbar = new HScrollBar { Visible = false, SmallChange = 48 };

            canvas.Paint += delegate (object s, PaintEventArgs e)
            {
                try
                {
                    Image img = _image;
                    if (img == null) return;
                    Rectangle r;
                    if (_zoomFit)
                    {
                        r = FitRect(img.Width, img.Height, canvas.ClientSize);
                    }
                    else
                    {
                        int ox = -hbar.Value, oy = -vbar.Value;
                        if (img.Width < canvas.ClientSize.Width) ox = (canvas.ClientSize.Width - img.Width) / 2;     // 比容器小就居中
                        if (img.Height < canvas.ClientSize.Height) oy = (canvas.ClientSize.Height - img.Height) / 2;
                        r = new Rectangle(ox, oy, img.Width, img.Height);
                    }
                    if (r.Width <= 0 || r.Height <= 0) return;
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    e.Graphics.DrawImage(img, r);
                }
                catch (Exception ex)
                {
                    Log.Warn("绘制预览图失败: " + ex.Message);
                    try
                    {
                        using (var f = new Font("Microsoft YaHei UI", 9f))
                            e.Graphics.DrawString("这张图无法绘制（可能已损坏，或系统缺少对应解码组件）。\n可双击用默认程序打开试试。",
                                f, Brushes.Gray, new PointF(16, 16));
                    }
                    catch { }
                }
            };
            canvas.DoubleClick += delegate { Shell.Open(path); };
            vbar.Scroll += delegate { canvas.Invalidate(); };
            hbar.Scroll += delegate { canvas.Invalidate(); };
            canvas.WheelScrolled += delegate (int lines, bool shift)
            {
                if (_zoomFit) return;
                if (shift)
                {
                    if (!hbar.Visible) return;
                    int nv = hbar.Value + lines * vbar.SmallChange / 3;
                    hbar.Value = Math.Max(hbar.Minimum, Math.Min(hbar.Maximum - hbar.LargeChange + 1, nv));
                }
                else
                {
                    if (!vbar.Visible) return;
                    int nv = vbar.Value + lines * vbar.SmallChange / 3;
                    vbar.Value = Math.Max(vbar.Minimum, Math.Min(vbar.Maximum - vbar.LargeChange + 1, nv));
                }
                canvas.Invalidate();
            };
            canvas.Resize += delegate { canvas.Invalidate(); };

            // 三个子控件的位置全部自己算：不依赖 Dock 的 z-order，横竖滚动条一定各就各位
            view.Controls.Add(canvas);
            view.Controls.Add(vbar);
            view.Controls.Add(hbar);
            view.Resize += delegate { LayoutImageScroll(false); canvas.Invalidate(); };

            _host.Controls.Add(view);
            var info = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                Text = " " + _image.Width + " × " + _image.Height + " px   ·   双击用默认查看器打开",
                ForeColor = Theme.P.SubtleText
            };
            _host.Controls.Add(info);
            info.BringToFront();
            _imgView = view;
            _imgCanvas = canvas;
            _imgV = vbar;
            _imgH = hbar;
            ApplyImageMode();
        }

        static Rectangle FitRect(int iw, int ih, Size box)
        {
            if (iw <= 0 || ih <= 0 || box.Width <= 0 || box.Height <= 0) return Rectangle.Empty;
            double scale = Math.Min((double)box.Width / iw, (double)box.Height / ih);
            int w = Math.Max(1, (int)Math.Round(iw * scale));
            int h = Math.Max(1, (int)Math.Round(ih * scale));
            return new Rectangle((box.Width - w) / 2, (box.Height - h) / 2, w, h);
        }

        // 图片在「原始大小」下的滚动条：横竖都按内容实际尺寸决定，缺一不可
        void LayoutImageScroll(bool resetPosition)
        {
            if (_imgView == null || _imgCanvas == null || _imgV == null || _imgH == null || _image == null) return;
            int vw = _imgView.ClientSize.Width, vh = _imgView.ClientSize.Height;
            int iw = _image.Width, ih = _image.Height;
            int sbV = SystemInformation.VerticalScrollBarWidth;
            int sbH = SystemInformation.HorizontalScrollBarHeight;

            bool needV = false, needH = false;
            if (!_zoomFit && vw > 40 && vh > 40)
            {
                needV = ih > vh;
                needH = iw > vw - (needV ? sbV : 0);
                if (!needV && needH && ih > vh - sbH) needV = true;   // 横条吃掉高度后可能又需要竖条
                if (!needH && needV && iw > vw - sbV) needH = true;
            }

            int bw = needV ? sbV : 0, bh = needH ? sbH : 0;
            int cw = Math.Max(1, vw - bw), ch = Math.Max(1, vh - bh);

            _imgCanvas.Bounds = new Rectangle(0, 0, cw, ch);
            _imgV.Bounds = new Rectangle(vw - bw, 0, bw, ch);
            _imgH.Bounds = new Rectangle(0, vh - bh, cw, bh);
            _imgV.Visible = needV;
            _imgH.Visible = needH;

            _imgV.Minimum = 0;
            _imgV.Maximum = Math.Max(0, ih - 1);
            _imgV.LargeChange = ch;
            _imgH.Minimum = 0;
            _imgH.Maximum = Math.Max(0, iw - 1);
            _imgH.LargeChange = cw;

            if (resetPosition || _zoomFit) { _imgV.Value = 0; _imgH.Value = 0; }
            else
            {
                _imgV.Value = Clamp(_imgV.Value, _imgV);
                _imgH.Value = Clamp(_imgH.Value, _imgH);
            }

            // 滚动条要盖在绘制区上面，否则会被图片盖住看不见
            if (needV) _imgV.BringToFront();
            if (needH) _imgH.BringToFront();
        }

        // ScrollBar 的 Value 上限是 Maximum - LargeChange + 1（WinForms 的约定）
        static int Clamp(int v, ScrollBar bar)
        {
            int max = Math.Max(bar.Minimum, bar.Maximum - bar.LargeChange + 1);
            if (v < bar.Minimum) return bar.Minimum;
            if (v > max) return max;
            return v;
        }

        void ApplyImageMode()
        {
            if (_imgCanvas == null || _image == null) return;
            try
            {
                LayoutImageScroll(true);
                _imgCanvas.Invalidate();
            }
            catch (Exception ex) { Log.Warn("切换图片缩放失败: " + ex.Message); }
        }

        // 能被滚轮找到的面板（Panel 默认不可获得焦点，滚轮会丢给别的控件）
        class WheelPanel : Panel
        {
            public event Action<int, bool> WheelScrolled;
            public WheelPanel()
            {
                SetStyle(ControlStyles.Selectable, true);
                TabStop = false;
                DoubleBuffered = true;
            }
            public void ScrollByLines(int lines, bool shift)
            {
                if (WheelScrolled != null) WheelScrolled(lines, shift);   // lines > 0 表示往下滚
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                ScrollByLines(-SystemInformation.MouseWheelScrollLines * e.Delta / 120, (ModifierKeys & Keys.Shift) == Keys.Shift);
            }
        }

        // 滚轮统一路由：鼠标停在图片预览上就滚图片，不去打扰刚点过的文件列表（也不抢焦点）
        public static void InstallWheelRouter()
        {
            Application.AddMessageFilter(new WheelRouter());
        }

        class WheelRouter : IMessageFilter
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            static extern IntPtr WindowFromPoint(POINT p);
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct POINT { public int X; public int Y; }

            public bool PreFilterMessage(ref Message m)
            {
                const int WM_MOUSEWHEEL = 0x020A;
                if (m.Msg != WM_MOUSEWHEEL) return false;
                try
                {
                    long lp = m.LParam.ToInt64();
                    var p = new POINT { X = (short)(lp & 0xFFFF), Y = (short)((lp >> 16) & 0xFFFF) };
                    IntPtr h = WindowFromPoint(p);
                    if (h == IntPtr.Zero) { WheelTrace = "WindowFromPoint=0"; return false; }
                    Control c = Control.FromChildHandle(h) ?? Control.FromHandle(h);
                    WheelTrace = "hwnd=" + h + " ctrl=" + (c == null ? "null" : c.GetType().Name);
                    while (c != null && !(c is WheelPanel)) c = c.Parent;
                    var wp = c as WheelPanel;
                    if (wp == null) return false;
                    int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    bool shift = (ModifierKeys & Keys.Shift) == Keys.Shift;
                    WheelTrace += " → WheelPanel delta=" + delta;
                    wp.ScrollByLines(-SystemInformation.MouseWheelScrollLines * delta / 120, shift);
                    return true;
                }
                catch (Exception ex) { WheelTrace = "异常 " + ex.Message; return false; }
            }
        }

        public static string WheelTrace = "";

        // 当前文件播完后，接着播同目录的下一个音视频（按文件名自然排序）
        void PlayNextInFolder(string current)
        {
            try
            {
                string dir = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                var list = new List<string>();
                foreach (string f in Directory.GetFiles(dir))
                    if (IsMedia(Path.GetExtension(f).ToLowerInvariant())) list.Add(f);
                list.Sort(NaturalComparer.Instance);
                int idx = list.FindIndex(delegate (string s) { return string.Equals(s, current, StringComparison.OrdinalIgnoreCase); });
                if (idx < 0 || idx + 1 >= list.Count)
                {
                    Log.Info("连续播放：已是本文件夹最后一个，停在这里");
                    return;
                }
                string next = list[idx + 1];
                Log.Info("连续播放：接着播 " + Path.GetFileName(next));
                ShowPath(next);
                var p = CurrentMedia;
                if (p != null)
                    BeginInvoke(new Action(delegate
                    {
                        try { if (p != null && CurrentMedia == p) p.StartPlayback(); }
                        catch (Exception ex) { Log.Warn("连续播放启动失败: " + ex.Message); }
                    }));
            }
            catch (Exception ex) { Log.Warn("连续播放失败: " + ex.Message); }
        }

        void ShowMedia(string path, string ext)
        {
            // 音视频直接在面板里播（WPF MediaPlayer + 系统自带解码器），不再只是丢给外部播放器
            bool isVideo = VideoPreview.IsVideoExt(ext);
            CurrentMedia = null;
            if (VideoPreviewAvailable())
            {
                try
                {
                    var player = new VideoPreview(path, isVideo);
                    player.Dock = DockStyle.Fill;     // 不设就会停在上次的小尺寸，画面缩成一小块
                    CurrentMedia = player;
                    string cur = path;
                    player.Ended += delegate
                    {
                        // 播完自动接同文件夹的下一个音视频（按名称自然排序），保持连续播放
                        try { BeginInvoke(new Action(delegate { PlayNextInFolder(cur); })); } catch { }
                    };
                    _host.Controls.Add(player);
                    return;
                }
                catch (Exception ex) { Log.Warn("内置播放器创建失败，退回信息页: " + ex.Message); }
            }

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            var fi = new FileInfo(path);
            AddInfoRow(stack, "文件", fi.Name);
            AddInfoRow(stack, "类型", ext.TrimStart('.').ToUpperInvariant() + " 媒体");
            AddInfoRow(stack, "大小", Fmt.Size(fi.Length));
            AddInfoRow(stack, "修改时间", Fmt.DateTime2(fi.LastWriteTime));
            var btn = new Button { Text = "用系统播放器打开", Width = 160, Height = 30, Margin = new Padding(0, 10, 0, 0) };
            btn.Click += delegate { Shell.Open(path); };
            stack.Controls.Add(btn);
            panel.Controls.Add(stack);
            _host.Controls.Add(panel);
        }

        // 先试一下 WPF 播放器能不能建起来（个别精简版系统缺 WPF 组件），失败就不硬撑，直接给信息页
        static bool? _videoOk;
        static bool VideoPreviewAvailable()
        {
            if (_videoOk.HasValue) return _videoOk.Value;
            try
            {
                using (var probe = new System.Windows.Forms.Integration.ElementHost())
                {
                    probe.Child = new System.Windows.Controls.MediaElement();
                }
                _videoOk = true;
            }
            catch (Exception ex)
            {
                Log.Warn("WPF 播放器不可用，音视频改为信息页: " + ex.Message);
                _videoOk = false;
            }
            return _videoOk.Value;
        }

        void ShowArchive7z(string path)
        {
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
            lv.Columns.Add("名称", 260);
            lv.Columns.Add("大小", 90, HorizontalAlignment.Right);
            lv.Columns.Add("压缩后", 90, HorizontalAlignment.Right);
            lv.Columns.Add("修改时间", 130);
            lv.BackColor = Theme.P.Surface;
            lv.ForeColor = Theme.P.Text;
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText, Text = " 双击解压并打开" };
            try
            {
                var entries = SevenZip.List(path);
                if (entries.Count == 0) { ShowHint("压缩包为空或无法识别"); return; }
                foreach (var e in entries)
                {
                    if (e.IsDir) continue;
                    var it = new ListViewItem(e.Name);
                    it.SubItems.Add(Fmt.Size(e.Size));
                    it.SubItems.Add(Fmt.Size(e.Packed));
                    it.SubItems.Add(Fmt.DateTime2(e.Modified));
                    it.Tag = e.Name;
                    lv.Items.Add(it);
                }
                note.Text = " " + entries.Count + " 个条目 · 引擎 " + Path.GetFileName(SevenZip.ExePath ?? "7-Zip")
                    + " · 双击条目可解压并用默认程序打开";
            }
            catch (Exception ex)
            {
                ShowHint("无法读取压缩包：" + ex.Message);
                return;
            }
            lv.DoubleClick += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                string name = Convert.ToString(lv.SelectedItems[0].Tag);
                ExtractEntry7z(path, name);
            };
            _host.Controls.Add(lv);
            _host.Controls.Add(note);
        }

        void ExtractEntry7z(string archive, string entryName)
        {
            try
            {
                string temp = Path.Combine(Path.GetTempPath(), "AFM-EST-preview");
                string err;
                if (!SevenZip.ExtractOne(archive, entryName, temp, out err)) { Msg.Error("解压这个条目失败。\n" + (string.IsNullOrEmpty(err) ? "可能是压缩包已损坏，或当前 7-Zip 版本不支持该算法。" : err)); return; }
                string target = Path.Combine(temp, entryName.Replace('/', '\\'));
                if (File.Exists(target)) Shell.Open(target);
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "解压条目")); }
        }

        // ---------------- Word / Excel / PPT ----------------
        RichTextBox MakeReadonlyBox(Font font)
        {
            var rtb = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                WordWrap = true,
                DetectUrls = false,
                BackColor = Theme.P.Surface,
                ForeColor = Theme.P.Text,
                Font = font
            };
            TrackWrapBox(rtb);
            return rtb;
        }

        void ShowWord(string path)
        {
            var rtb = MakeReadonlyBox(new Font("Microsoft YaHei UI", 10f));
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText };
            try
            {
                int paras, tables;
                string text = OfficePreview.ReadDocxText(path, out paras, out tables);
                rtb.Text = text.Replace("\n", "\r\n");
                note.Text = " Word 文档 · " + paras + " 段 · " + tables + " 个表格（仅正文，图片与版式不显示）";
            }
            catch (Exception ex)
            {
                rtb.Text = "无法读取 Word 文档：\r\n" + ex.Message;
            }
            _host.Controls.Add(rtb);
            _host.Controls.Add(note);
        }

        void ShowSlide(string path)
        {
            var rtb = MakeReadonlyBox(new Font("Microsoft YaHei UI", 9.5f));
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText };
            try
            {
                int slides;
                string text = OfficePreview.ReadPptxText(path, out slides);
                rtb.Text = text.Replace("\n", "\r\n");
                note.Text = " 演示文稿 · 共 " + slides + " 页（按页列出文字）";
            }
            catch (Exception ex) { rtb.Text = "无法读取演示文稿：\r\n" + ex.Message; }
            _host.Controls.Add(rtb);
            _host.Controls.Add(note);
        }

        void ShowSheet(string path, bool csv)
        {
            var grid = MakeGrid();
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText };
            try
            {
                List<string[]> rows;
                int cols = 24;
                if (csv)
                {
                    rows = new List<string[]>();
                    string text = TextFile.ReadText(path, 400 * 1024, out _, out _, out _);
                    foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (rows.Count >= 500) break;
                        rows.Add(line.Split(','));
                    }
                    note.Text = " CSV · " + rows.Count + " 行";
                }
                else
                {
                    var sheet = OfficePreview.ReadSheet(path, 0, 500, cols);
                    rows = sheet.Rows;
                    note.Text = " Excel · " + rows.Count + " 行" + (sheet.Truncated ? "（仅显示前 500 行）" : "") + " · 仅显示第一个工作表";
                }

                for (int c = 0; c < cols; c++)
                {
                    string head = CsvColumnName(c);
                    grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = head, Width = 96, SortMode = DataGridViewColumnSortMode.NotSortable });
                }
                int max = Math.Min(rows.Count, 500);
                for (int r = 0; r < max; r++)
                {
                    var arr = rows[r];
                    var vals = new object[cols];
                    for (int c = 0; c < cols; c++) vals[c] = c < arr.Length ? (arr[c] ?? "") : "";
                    grid.Rows.Add(vals);
                }
                if (rows.Count == 0) note.Text += " · 没有内容";
            }
            catch (Exception ex) { note.Text = "无法读取表格：" + ex.Message; }
            _host.Controls.Add(grid);
            _host.Controls.Add(note);
        }

        DataGridView MakeGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = false,
                RowHeadersWidth = 56,
                BorderStyle = BorderStyle.None,
                BackgroundColor = Theme.P.Surface,
                GridColor = Theme.P.Dark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(228, 228, 228),
                EnableHeadersVisualStyles = false,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.P.Dark ? Color.FromArgb(48, 48, 48) : Color.FromArgb(246, 246, 246);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.P.Text;
            grid.DefaultCellStyle.BackColor = Theme.P.Surface;
            grid.DefaultCellStyle.ForeColor = Theme.P.Text;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0, 120, 212);
            grid.DefaultCellStyle.SelectionForeColor = Color.White;
            return grid;
        }

        void FillGrid(DataGridView grid, List<string[]> rows, int cols)
        {
            for (int c = 0; c < cols; c++)
            {
                string head = CsvColumnName(c);
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = head, Width = 96, SortMode = DataGridViewColumnSortMode.NotSortable });
            }
            int max = Math.Min(rows.Count, 500);
            for (int r = 0; r < max; r++)
            {
                var arr = rows[r];
                var vals = new object[cols];
                for (int c = 0; c < cols; c++) vals[c] = c < arr.Length ? (arr[c] ?? "") : "";
                grid.Rows.Add(vals);
            }
        }

        // ---------------- 旧版 Office / WPS：借本机 COM 只读解析 ----------------
        int _legacyToken;

        static string EngineName(string progId)
        {
            if (string.IsNullOrEmpty(progId)) return "Office";
            string id = progId.ToLowerInvariant();
            if (id.StartsWith("kwps") || id.StartsWith("ket") || id.StartsWith("kwpp")) return "WPS";
            if (id.StartsWith("word")) return "Word";
            if (id.StartsWith("excel")) return "Excel";
            if (id.StartsWith("powerpoint")) return "PowerPoint";
            return progId;
        }

        void RunBackground(WaitCallback work)
        {
            ThreadPool.QueueUserWorkItem(work);
        }

        void Post(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        void ShowLegacyWord(string path)
        {
            var box = MakeReadonlyBox(new Font("Microsoft YaHei UI", 10f));
            box.Text = "正在调用本机 Word / WPS 解析文档…\r\n（只读打开，不会修改原文件）";
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText, Text = " 正在解析…" };
            _host.Controls.Add(box);
            _host.Controls.Add(note);
            int token = _legacyToken;
            RunBackground(delegate(object _)
            {
                var r = LegacyOffice.ReadDoc(path, 20000);
                Post(delegate
                {
                    if (token != _legacyToken || box.IsDisposed) return;
                    if (!r.Ok)
                    {
                        box.Text = "没有解析出内容。\r\n\r\n本机未检测到可用的 Word / WPS（或拒绝自动化调用）。\r\n双击可用默认程序打开。";
                        note.Text = " 无法解析（缺少 Office / WPS）";
                        return;
                    }
                    box.Text = (r.Text ?? "").Replace("\n", "\r\n");
                    note.Text = " 旧版文档 · 由 " + EngineName(r.Engine) + " 只读解析（仅文字，版式与图片不显示）";
                });
            });
        }

        void ShowLegacySlide(string path)
        {
            var box = MakeReadonlyBox(new Font("Microsoft YaHei UI", 9.5f));
            box.Text = "正在调用本机 PowerPoint / WPS 解析演示文稿…";
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText, Text = " 正在解析…" };
            _host.Controls.Add(box);
            _host.Controls.Add(note);
            int token = _legacyToken;
            RunBackground(delegate(object _)
            {
                var r = LegacyOffice.ReadSlides(path, 200);
                Post(delegate
                {
                    if (token != _legacyToken || box.IsDisposed) return;
                    if (!r.Ok)
                    {
                        box.Text = "没有解析出内容。\r\n\r\n本机未检测到可用的 PowerPoint / WPS。\r\n双击可用默认程序打开。";
                        note.Text = " 无法解析（缺少 Office / WPS）";
                        return;
                    }
                    box.Text = (r.Text ?? "").Replace("\n", "\r\n");
                    note.Text = " 演示文稿 · 共 " + r.Slides + " 页 · 由 " + EngineName(r.Engine) + " 只读解析";
                });
            });
        }

        void ShowLegacySheet(string path)
        {
            var grid = MakeGrid();
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Theme.P.SubtleText, Text = " 正在用本机 Excel / WPS 解析…" };
            _host.Controls.Add(grid);
            _host.Controls.Add(note);
            int token = _legacyToken;
            RunBackground(delegate(object _)
            {
                var r = LegacyOffice.ReadSheet(path, 500, 24);
                Post(delegate
                {
                    if (token != _legacyToken || grid.IsDisposed) return;
                    if (!r.Ok)
                    {
                        note.Text = " 无法解析（本机未检测到 Excel / WPS）";
                        return;
                    }
                    FillGrid(grid, r.Rows, 24);
                    note.Text = " 旧版表格 · " + r.Rows.Count + " 行 · 工作表 “" + r.SheetName + "” · 由 " + EngineName(r.Engine) + " 只读解析";
                });
            });
        }

        static string CsvColumnName(int i)
        {
            string s = "";
            i++;
            while (i > 0)
            {
                int m = (i - 1) % 26;
                s = (char)('A' + m) + s;
                i = (i - 1) / 26;
            }
            return s;
        }

        // ---------------- PDF ----------------
        void ShowPdf(string path)
        {
            PdfPreview.Info info = PdfPreview.Read(path);
            Image first = null;
            double ratio = (info.WidthPt > 1 && info.HeightPt > 1) ? info.WidthPt / info.HeightPt : 0;
            try { first = PdfPreview.TryShellThumbnail(path, 900, 1200, ratio); } catch { }

            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
            if (first != null)
            {
                var pb = new PictureBox { Image = first, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill };
                host.Controls.Add(pb);
            }
            else
            {
                var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                var title = new Label
                {
                    Text = string.IsNullOrEmpty(info.Title) ? Path.GetFileName(path) : info.Title,
                    Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                    AutoSize = true,
                    ForeColor = Theme.P.Text,
                    Margin = new Padding(0, 4, 0, 8)
                };
                stack.Controls.Add(title);
                stack.Controls.Add(new Label { Text = "页数：" + (info.Pages > 0 ? info.Pages.ToString() : "未知"), AutoSize = true, ForeColor = Theme.P.Text, Margin = new Padding(0, 2, 0, 2) });
                if (info.WidthPt > 1 && info.HeightPt > 1)
                    stack.Controls.Add(new Label
                    {
                        Text = "页面尺寸：" + Math.Round(info.WidthPt) + " × " + Math.Round(info.HeightPt) + " pt（"
                            + Math.Round(info.WidthPt / 72 * 25.4) + " × " + Math.Round(info.HeightPt / 72 * 25.4) + " mm）",
                        AutoSize = true, ForeColor = Theme.P.Text, Margin = new Padding(0, 2, 0, 2)
                    });
                if (!string.IsNullOrEmpty(info.Producer))
                    stack.Controls.Add(new Label { Text = "生成工具：" + info.Producer, AutoSize = true, ForeColor = Theme.P.SubtleText, Margin = new Padding(0, 2, 0, 2) });
                if (info.Encrypted)
                    stack.Controls.Add(new Label { Text = "该 PDF 已加密，需要密码才能显示内容", AutoSize = true, ForeColor = Color.FromArgb(200, 90, 90), Margin = new Padding(0, 6, 0, 2) });
                stack.Controls.Add(new Label
                {
                    Text = "当前未内置 PDF 渲染引擎，这里显示文档信息。双击可用系统默认程序查看。",
                    AutoSize = true, ForeColor = Theme.P.SubtleText, Margin = new Padding(0, 10, 0, 6)
                });
                var btn = new Button { Text = "用默认程序打开", Width = 150, Height = 30, Margin = new Padding(0, 4, 0, 0) };
                btn.Click += delegate { Shell.Open(path); };
                stack.Controls.Add(btn);
                host.Controls.Add(stack);
            }
            var note = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                ForeColor = Theme.P.SubtleText,
                Text = " PDF · " + (info.Pages > 0 ? info.Pages + " 页" : "页数未知") + (first != null ? " · 首页由系统处理器渲染" : "")
            };
            host.DoubleClick += delegate { Shell.Open(path); };
            _host.Controls.Add(host);
            _host.Controls.Add(note);
        }

        void ShowArchive(string path)
        {
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
            lv.Columns.Add("名称", 240);
            lv.Columns.Add("大小", 90, HorizontalAlignment.Right);
            lv.Columns.Add("压缩后", 90, HorizontalAlignment.Right);
            lv.Columns.Add("修改时间", 130);
            lv.BackColor = Theme.P.Surface;
            lv.ForeColor = Theme.P.Text;
            lv.DoubleClick += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                string name = lv.SelectedItems[0].Text;
                ExtractEntry(path, name);
            };
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    foreach (var e in zip.Entries)
                    {
                        var it = new ListViewItem(e.FullName);
                        it.SubItems.Add(Fmt.Size(e.Length));
                        it.SubItems.Add(Fmt.Size(e.CompressedLength));
                        it.SubItems.Add(Fmt.DateTime2(e.LastWriteTime.DateTime));
                        lv.Items.Add(it);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowHint("无法读取压缩包：" + ex.Message);
                return;
            }
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, Text = " 双击解压并打开", ForeColor = Theme.P.SubtleText };
            _host.Controls.Add(lv);
            _host.Controls.Add(note);
        }

        void ExtractEntry(string archive, string entryName)
        {
            try
            {
                string temp = Path.Combine(Path.GetTempPath(), "AFM-EST-preview");
                Directory.CreateDirectory(temp);
                using (var zip = ZipFile.OpenRead(archive))
                {
                    var entry = zip.GetEntry(entryName);
                    if (entry == null) return;
                    string target = Path.Combine(temp, Path.GetFileName(entryName));
                    entry.ExtractToFile(target, true);
                    Shell.Open(target);
                }
            }
            catch (Exception ex) { Msg.Error(Msg.Friendly(ex, "解压条目")); }
        }

        void ShowHex(string path)
        {
            var rtb = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                WordWrap = false,
                Font = new Font("Consolas", 9f),
                BackColor = Theme.P.Surface,
                ForeColor = Theme.P.Text
            };
            try
            {
                byte[] buf;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int len = (int)Math.Min(8192, fs.Length);
                    buf = new byte[len];
                    fs.Read(buf, 0, len);
                }
                var sb = new StringBuilder();
                for (int i = 0; i < buf.Length; i += 16)
                {
                    sb.Append(i.ToString("X8")).Append("  ");
                    for (int j = 0; j < 16; j++)
                    {
                        if (i + j < buf.Length) sb.Append(buf[i + j].ToString("X2")).Append(' ');
                        else sb.Append("   ");
                        if (j == 7) sb.Append(' ');
                    }
                    sb.Append(" |");
                    for (int j = 0; j < 16 && i + j < buf.Length; j++)
                    {
                        byte b = buf[i + j];
                        sb.Append(b >= 32 && b < 127 ? (char)b : '.');
                    }
                    sb.Append("|\n");
                }
                rtb.Text = sb.ToString();
            }
            catch (Exception ex) { rtb.Text = "无法读取：" + ex.Message; }
            var note = new Label { Dock = DockStyle.Bottom, Height = 22, Text = " 二进制预览（前 8 KB）", ForeColor = Theme.P.SubtleText };
            _host.Controls.Add(rtb);
            _host.Controls.Add(note);
            TrackWrapBox(rtb);
        }

        public static void RenderMarkdown(RichTextBox rtb, string md)
        {
            rtb.Clear();
            if (string.IsNullOrEmpty(md)) return;
            bool inCode = false;
            foreach (string rawLine in md.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine;
                if (line.TrimStart().StartsWith("```"))
                {
                    inCode = !inCode;
                    continue;
                }
                if (inCode)
                {
                    Append(rtb, line + "\n", new Font("Consolas", 9.5f), Theme.P.Text);
                    continue;
                }
                if (line.StartsWith("#"))
                {
                    string t = line.TrimStart('#').Trim();
                    Append(rtb, t + "\n", new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold), Theme.P.Text);
                    continue;
                }
                if (line.StartsWith("- ") || line.StartsWith("* "))
                {
                    Append(rtb, "• " + line.Substring(2) + "\n", rtb.Font, Theme.P.Text);
                    continue;
                }
                AppendInline(rtb, line + "\n");
            }
        }

        static void Append(RichTextBox rtb, string text, Font font, Color color)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionLength = 0;
            rtb.SelectionFont = font;
            rtb.SelectionColor = color;
            rtb.AppendText(text);
        }

        static void AppendInline(RichTextBox rtb, string line)
        {
            int i = 0;
            while (i < line.Length)
            {
                int b = line.IndexOf("**", i, StringComparison.Ordinal);
                int c = line.IndexOf("`", i, StringComparison.Ordinal);
                int next = -1;
                bool isBold = false;
                if (b >= 0 && (c < 0 || b < c)) { next = b; isBold = true; }
                else if (c >= 0) { next = c; isBold = false; }
                if (next < 0)
                {
                    Append(rtb, line.Substring(i), rtb.Font, Theme.P.Text);
                    return;
                }
                if (next > i) Append(rtb, line.Substring(i, next - i), rtb.Font, Theme.P.Text);
                string marker = isBold ? "**" : "`";
                int end = line.IndexOf(marker, next + marker.Length, StringComparison.Ordinal);
                if (end < 0)
                {
                    Append(rtb, line.Substring(next), rtb.Font, Theme.P.Text);
                    return;
                }
                string inner = line.Substring(next + marker.Length, end - next - marker.Length);
                if (isBold) Append(rtb, inner, new Font(rtb.Font, FontStyle.Bold), Theme.P.Text);
                else Append(rtb, inner, new Font("Consolas", 9.5f), Theme.P.Dark ? Color.FromArgb(160, 220, 255) : Color.FromArgb(150, 40, 90));
                i = end + marker.Length;
            }
        }
    }
}
