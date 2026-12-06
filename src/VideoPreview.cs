using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace AfmEst
{
    /// <summary>内置音视频预览：WPF MediaPlayer 解码（系统自带 Media Foundation），画面用 VideoDrawing 画到 WPF 矩形上，
    /// 外面套 ElementHost。播放/暂停/拖动定位都能用；解不了的格式（如缺解码器的 MKV/HEVC）明确说明并给“系统播放器”。</summary>
    public class VideoPreview : UserControl
    {
        ElementHost _host;
        System.Windows.Controls.Grid _root;
        System.Windows.Shapes.Rectangle _rect;
        System.Windows.Media.MediaPlayer _player;
        System.Windows.Media.VideoDrawing _drawing;

        Button _btnPlay;
        TrackBar _seek;
        Label _time, _err, _caption;
        Timer _timer;
        System.Windows.Controls.Image _poster;          // 打开时贴在画面上的封面（系统缩略图），不放声音、不播放
        System.Windows.Controls.TextBlock _note;        // 没缩略图时的提示文字
        string _path;
        bool _dragging, _failed, _playing, _isVideo, _started, _info, _wantPlay;
        AudioPlayer _audio;
        int _lastSec = -1, _stallTicks, _recoverTries;
        System.Windows.Controls.ScrollViewer _lyricScroll;
        System.Windows.Controls.StackPanel _lyricStack;
        System.Windows.Controls.TextBlock[] _lyricBlocks;
        readonly List<double> _lyricTimes = new List<double>();
        readonly List<string> _lyricTexts = new List<string>();
        int _lyricIndex = -1;
        System.Windows.Controls.Border _lyricPadTop;
        System.Windows.Controls.Border _lyricPadBottom;
        bool _endedFired;
        public event EventHandler Ended;      // 播完一首/一段（供面板接着播下一个）
        static int _counter;
        int _serial;

        public static readonly string[] VideoExts = new string[]
        {
            ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".flv", ".mpg", ".mpeg",
            ".ts", ".mts", ".m2ts", ".3gp", ".3g2", ".asf", ".ogv", ".rm", ".rmvb", ".vob", ".f4v", ".divx"
        };

        public static bool IsVideoExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            return Array.IndexOf(VideoExts, ext.ToLowerInvariant()) >= 0;
        }

        public VideoPreview(string path, bool isVideo)
        {
            _path = path;
            _isVideo = isVideo;
            _serial = ++_counter;
            Log.Info("预览器#" + _serial + " 创建: " + Path.GetFileName(path) + (isVideo ? "（视频）" : "（音频）"));
            if (!isVideo) { _audio = new AudioPlayer(); _audio.Open(path); }
            BackColor = Color.Black;
            BuildUi(isVideo);
            LoadMedia();
        }

        void BuildUi(bool isVideo)
        {
            // 两行：整行进度条 + “播放 / 时间 / 系统播放器”（侧栏只有 400 多像素，单行会被挤扁）
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Theme.P.Toolbar, Padding = new Padding(6, 2, 6, 2) };
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 2,
                BackColor = Theme.P.Toolbar,
                Margin = Padding.Empty
            };
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));

            _btnPlay = new Button { Text = "▶ 播放", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 2, 4, 0) };
            _btnPlay.FlatAppearance.BorderColor = Theme.P.Border;
            _btnPlay.BackColor = Theme.P.Surface;
            _btnPlay.ForeColor = Theme.P.Text;
            _btnPlay.Click += delegate { TogglePlay(); };

            var btnOpen = new Button { Text = "系统播放器", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 2, 0, 0) };
            btnOpen.FlatAppearance.BorderColor = Theme.P.Border;
            btnOpen.BackColor = Theme.P.Surface;
            btnOpen.ForeColor = Theme.P.Text;
            btnOpen.Click += delegate { if (File.Exists(_path)) Shell.Open(_path); };

            _time = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.P.SubtleText, Text = "--:-- / --:--", Margin = new Padding(0, 2, 0, 0) };

            _seek = new TrackBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                TickStyle = TickStyle.None,
                SmallChange = 1,
                LargeChange = 10,
                AutoSize = false,
                Margin = new Padding(0)
            };
            _seek.MouseDown += delegate { _dragging = true; };
            _seek.MouseUp += delegate
            {
                _dragging = false;
                if (!_failed) SeekTo(_seek.Value);
            };
            _seek.Scroll += delegate { if (_dragging && !_failed) SeekTo(_seek.Value); };

            grid.Controls.Add(_seek, 0, 0);
            grid.SetColumnSpan(_seek, 3);
            grid.Controls.Add(_btnPlay, 0, 1);
            grid.Controls.Add(_time, 1, 1);
            grid.Controls.Add(btnOpen, 2, 1);
            bar.Controls.Add(grid);

            // WPF 画面：黑底 + 一个矩形，矩形里画 VideoDrawing
            // 注意：DrawingBrush 默认 TileMode=Tile，画面会平铺重复；这里改成等比缩放、不重复
            _player = new System.Windows.Media.MediaPlayer { ScrubbingEnabled = true, Volume = 0.7 };
            _drawing = new System.Windows.Media.VideoDrawing { Player = _player, Rect = new System.Windows.Rect(0, 0, 1, 1) };
            var brush = new System.Windows.Media.DrawingBrush(_drawing)
            {
                Stretch = System.Windows.Media.Stretch.Uniform,
                AlignmentX = System.Windows.Media.AlignmentX.Center,
                AlignmentY = System.Windows.Media.AlignmentY.Center,
                TileMode = System.Windows.Media.TileMode.None
            };
            _rect = new System.Windows.Shapes.Rectangle
            {
                Fill = brush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                VerticalAlignment = System.Windows.VerticalAlignment.Stretch
            };
            _root = new System.Windows.Controls.Grid { Background = System.Windows.Media.Brushes.Black };
            _root.Children.Add(_rect);

            // 封面层：只显示图片/提示文字，不驱动播放器，所以打开文件不会有声音、也不会有画面在动
            _poster = new System.Windows.Controls.Image
            {
                Stretch = System.Windows.Media.Stretch.Uniform,
                Visibility = System.Windows.Visibility.Collapsed
            };
            _note = new System.Windows.Controls.TextBlock
            {
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(214, 214, 214)),
                TextAlignment = System.Windows.TextAlignment.Center,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Margin = new System.Windows.Thickness(24),
                Visibility = System.Windows.Visibility.Collapsed
            };
            if (isVideo)
            {
                _root.Children.Add(_poster);
                _root.Children.Add(_note);
            }
            else
            {
                // 音频：画面区放一行说明（必须在 WPF 树里，隐藏 ElementHost 会让播放时钟不推进）
                _note.Text = Path.GetFileName(_path) + "\n\n音频文件：点下方「▶ 播放」开始播放";
                _note.Visibility = System.Windows.Visibility.Visible;
                _root.Children.Add(_note);
                BuildLyrics();
            }

            _host = new ElementHost { Dock = DockStyle.Fill, BackColor = Color.Black };
            _host.Child = _root;

            _err = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(230, 230, 230),
                BackColor = Color.Black,
                Visible = false,
                Padding = new Padding(16)
            };
            _caption = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(220, 220, 220),
                BackColor = Color.Black,
                Visible = !isVideo,
                Padding = new Padding(20),
                Text = Path.GetFileName(_path) + "\n\n音频文件：点下方「▶ 播放」开始播放"
            };

            Controls.Add(_host);
            Controls.Add(_caption);
            Controls.Add(_err);
            Controls.Add(bar);
            if (!isVideo)
            {
                // 不要隐藏 ElementHost：WPF 播放器的媒体时钟靠渲染树驱动，隐藏后音频点了没反应
                _caption.Visible = false;     // 说明文字改由上面的 WPF 文本显示
            }

            _timer = new Timer { Interval = 200 };
            _timer.Tick += delegate { TickProgress(); };
            _timer.Start();          // 不依赖 MediaOpened：事件偶发收不到时靠它把时长/状态补上
            SizeChanged += delegate { UpdateVideoRect(); };
            _rect.SizeChanged += delegate { UpdateVideoRect(); };
            Log.Info("音频层构建: note=" + _note.Visibility + " 节点=" + _root.Children.Count + " 歌词=" + (_lyricBlocks == null ? 0 : _lyricBlocks.Length));
        }

        // 画面按原比例缩放居中（交给 DrawingBrush 的 Uniform 拉伸，这里只给原始尺寸）
        void UpdateVideoRect()
        {
            try
            {
                double vw = _player.NaturalVideoWidth, vh = _player.NaturalVideoHeight;
                if (vw <= 0 || vh <= 0) { _drawing.Rect = new System.Windows.Rect(0, 0, 1, 1); return; }
                _drawing.Rect = new System.Windows.Rect(0, 0, vw, vh);
            }
            catch { }
        }

        // 歌词层：同目录同名 .lrc 存在时，在画面区居中滚动显示，当前行高亮；
            // 没有歌词时同一层显示文件名与提示（统一走一条绘制链，避免续播后出现纯黑画面）
            void BuildLyrics()
            {
                _lyricStack = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(18, 0, 18, 0) };
                _lyricScroll = new System.Windows.Controls.ScrollViewer
                {
                    VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden,
                    HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
                    IsHitTestVisible = false,
                    Visibility = System.Windows.Visibility.Collapsed
                };
                _lyricScroll.Content = _lyricStack;
                _lyricPadTop = new System.Windows.Controls.Border();
                _lyricPadBottom = new System.Windows.Controls.Border();
                _lyricStack.Children.Add(_lyricPadTop);
                _lyricStack.Children.Add(_lyricPadBottom);
                _root.Children.Add(_lyricScroll);
                LoadLyrics();
                if (_lyricBlocks == null || _lyricBlocks.Length == 0) FillAudioPlaceholder();
                _lyricScroll.Visibility = System.Windows.Visibility.Visible;
                if (_note != null) _note.Visibility = System.Windows.Visibility.Collapsed;
                _lyricScroll.Dispatcher.BeginInvoke(new Action(delegate { SizeLyricPads(); }));
            }

            // 无歌词时的画面文字：文件名 + 播放提示
            void FillAudioPlaceholder()
            {
                _lyricStack.Children.Insert(1, new System.Windows.Controls.TextBlock
                {
                    Text = Path.GetFileName(_path),
                    TextAlignment = System.Windows.TextAlignment.Center,
                    TextWrapping = System.Windows.TextWrapping.Wrap,
                    FontSize = 15,
                    Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 232, 232)),
                    Margin = new System.Windows.Thickness(0, 0, 0, 10)
                });
                _lyricStack.Children.Insert(2, new System.Windows.Controls.TextBlock
                {
                    Text = "音频文件：点下方「▶ 播放」开始播放",
                    TextAlignment = System.Windows.TextAlignment.Center,
                    TextWrapping = System.Windows.TextWrapping.Wrap,
                    FontSize = 12.5,
                    Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(150, 150, 150))
                });
            }

        void LoadLyrics()
        {
            try
            {
                string lrc = FindLyricFile(_path);
                Log.Info("歌词探测：" + (_path == null ? "(空)" : Path.GetFileName(_path)) + " → " + (lrc == null ? "未找到同名 .lrc" : lrc));
                if (lrc == null) return;
                var times = new List<double>();
                var texts = new List<string>();
                foreach (string raw in File.ReadAllLines(lrc, DetectEncoding(lrc)))
                {
                    string line = raw.Trim();
                    if (line.Length < 6 || line[0] != '[') continue;
                    int close = line.IndexOf(']');
                    if (close < 0) continue;
                    // [00:12.34] 或一行多个时间戳
                    string rest = line.Substring(0, close).Trim('[', ']', ' ');
                    if (rest.Length > 0 && (rest[0] == 'a' || rest[0] == 't' || rest[0] == 'b' || rest[0] == 'o' || rest[0] == 'r' || rest[0] == 'v' || rest[0] == 'l')) continue;
                    double t;
                    if (!TryParseLrcTime(rest, out t)) continue;
                    string text = line.Substring(close + 1).Trim();
                    if (text.Length == 0) continue;
                    times.Add(t);
                    texts.Add(text);
                    // 同一行多个时间戳的情况（[00:10][00:40]词）后面那段也算
                    string tail = line.Substring(close + 1).TrimStart();
                    while (tail.StartsWith("["))
                    {
                        int c2 = tail.IndexOf(']');
                        if (c2 < 0) break;
                        double t2;
                        if (TryParseLrcTime(tail.Substring(1, c2 - 1), out t2))
                        {
                            string tx = tail.Substring(c2 + 1).Trim();
                            if (tx.Length > 0) { times.Add(t2); texts.Add(tx); }
                        }
                        tail = tail.Substring(c2 + 1).TrimStart();
                    }
                }
                if (texts.Count < 2)
                {
                    Log.Info("歌词解析：只读到 " + texts.Count + " 行，忽略");
                    return;
                }
                // 按时间排序
                var idx = new List<int>();
                for (int i = 0; i < times.Count; i++) idx.Add(i);
                idx.Sort(delegate (int a, int b) { return times[a].CompareTo(times[b]); });
                for (int i = 0; i < idx.Count; i++) { _lyricTimes.Add(times[idx[i]]); _lyricTexts.Add(texts[idx[i]]); }

                _lyricBlocks = new System.Windows.Controls.TextBlock[_lyricTexts.Count];
                for (int i = 0; i < _lyricTexts.Count; i++)
                {
                    var tb = new System.Windows.Controls.TextBlock
                    {
                        Text = _lyricTexts[i],
                        TextAlignment = System.Windows.TextAlignment.Center,
                        TextWrapping = System.Windows.TextWrapping.Wrap,
                        Margin = new System.Windows.Thickness(0, 6, 0, 6),
                        FontSize = 13,
                        Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(130, 130, 130))
                    };
                    _lyricBlocks[i] = tb;
                    _lyricStack.Children.Insert(i + 1, tb);   // 0 号是上方留白
                }
                Log.Info("歌词已加载：" + Path.GetFileName(lrc) + "（" + _lyricTexts.Count + " 行）");
            }
            catch (Exception ex) { Log.Warn("歌词加载失败: " + ex.Message); }
        }

        static System.Text.Encoding DetectEncoding(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var head = new byte[3];
                    int n = fs.Read(head, 0, 3);
                    if (n == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return System.Text.Encoding.UTF8;
                    if (n >= 2 && head[0] == 0xFF && head[1] == 0xFE) return System.Text.Encoding.Unicode;
                    if (n >= 2 && head[0] == 0xFE && head[1] == 0xFF) return System.Text.Encoding.BigEndianUnicode;
                }
                // 无 BOM：先按严格 UTF-8 试，失败才回落系统 ANSI（GBK）
                var strict = new System.Text.UTF8Encoding(false, true);
                using (var fs2 = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buf = new byte[fs2.Length];
                    int total = 0, r;
                    while ((r = fs2.Read(buf, total, buf.Length - total)) > 0) { total += r; if (total >= buf.Length) break; }
                    strict.GetString(buf, 0, total);
                }
                return System.Text.Encoding.UTF8;
            }
            catch { }
            return System.Text.Encoding.Default;
        }

        static bool TryParseLrcTime(string s, out double seconds)
        {
            seconds = 0;
            try
            {
                // mm:ss.xx / mm:ss / mm:ss:xx
                s = s.Replace('：', ':').Replace('。', '.');
                int c = s.IndexOf(':');
                if (c <= 0) return false;
                int min;
                if (!int.TryParse(s.Substring(0, c).Trim(), out min)) return false;
                string rest = s.Substring(c + 1).Trim().Replace(':', '.');
                double sec;
                if (!double.TryParse(rest, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sec)) return false;
                seconds = min * 60 + sec;
                return true;
            }
            catch { return false; }
        }

        static string FindLyricFile(string mediaPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(mediaPath);
                if (string.IsNullOrEmpty(dir)) return null;
                string stem = Path.GetFileNameWithoutExtension(mediaPath);
                foreach (string f in Directory.GetFiles(dir, "*.lrc"))
                    if (string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase)) return f;
            }
            catch { }
            return null;
        }

        void SizeLyricPads()
        {
            try
            {
                if (_lyricScroll == null || _lyricPadTop == null || _lyricPadBottom == null) return;
                double vh = _lyricScroll.ViewportHeight;
                if (vh < 4) vh = _lyricScroll.ActualHeight;
                if (vh < 4) return;
                double pad = Math.Max(24, vh * 0.42);
                _lyricPadTop.Height = pad;
                _lyricPadBottom.Height = pad;
            }
            catch { }
        }

        void UpdateLyrics(double seconds)
        {
            if (_lyricBlocks == null || _lyricBlocks.Length == 0) return;
            int cur = -1;
            for (int i = 0; i < _lyricTimes.Count; i++)
            {
                if (_lyricTimes[i] <= seconds + 0.25) cur = i; else break;
            }
            if (cur == _lyricIndex) return;
            _lyricIndex = cur;
            try
            {
                if (_lyricScroll != null && _lyricScroll.ViewportHeight > 4)
                {
                    SizeLyricPads();
                }
                for (int i = 0; i < _lyricBlocks.Length; i++)
                {
                    var tb = _lyricBlocks[i];
                    bool on = i == cur;
                    tb.FontSize = on ? 15 : 13;
                    tb.Foreground = new System.Windows.Media.SolidColorBrush(on
                        ? System.Windows.Media.Color.FromRgb(255, 238, 190)
                        : (i < cur ? System.Windows.Media.Color.FromRgb(110, 110, 110) : System.Windows.Media.Color.FromRgb(140, 140, 140)));
                }
                if (cur >= 0 && _lyricScroll != null)
                {
                    _lyricScroll.UpdateLayout();
                    var tb = _lyricBlocks[cur];
                    double y = 0;
                    try { y = tb.TranslatePoint(new System.Windows.Point(0, 0), _lyricStack).Y; } catch { }
                    _lyricScroll.ScrollToVerticalOffset(Math.Max(0, y - _lyricScroll.ViewportHeight / 2 + tb.ActualHeight / 2));
                }
            }
            catch { }
        }

        // 媒体就绪后初始化一次：读时长、摆好进度条、默认不播放
        void EnsureInfo()
        {
            if (_info || _failed) return;
            try
            {
                int totalSec;
                if (!_isVideo)
                {
                    double len = _audio == null ? -1 : _audio.LengthMs;
                    if (len <= 0) return;
                    totalSec = (int)Math.Round(len / 1000.0);
                }
                else
                {
                    if (_player.Source == null) return;
                    var d = _player.NaturalDuration;
                    if (!d.HasTimeSpan || d.TimeSpan.TotalSeconds <= 0) return;
                    totalSec = (int)d.TimeSpan.TotalSeconds;
                }
                _info = true;
                _seek.Maximum = Math.Max(1, totalSec);
                _time.Text = "00:00 / " + Clock(TimeSpan.FromSeconds(totalSec));
                if (_isVideo) UpdateVideoRect();
                if (!_started && !_playing && !_wantPlay)
                {
                    // 默认不播放：视频停在第 0 帧（画面用系统缩略图顶着）；音频什么都不动
                    if (_isVideo) { try { _player.Position = TimeSpan.Zero; _player.Pause(); } catch { } }
                    _btnPlay.Text = "▶ 播放";
                    ShowPoster();
                }
                else
                {
                    // 用户在媒体还没就绪时就点了播放：这里补上，别让按钮亮着却不走
                    if (_isVideo) _player.Play(); else _audio.Play();
                    _playing = true;
                    _btnPlay.Text = "⏸ 暂停";
                    HidePoster();
                }
            }
            catch { }
        }

        void LoadMedia()
        {
            try
            {
                _player.MediaOpened += delegate
                {
                    try { EnsureInfo(); }
                    catch (Exception ex) { Log.Warn("读取视频信息失败: " + ex.Message); }
                };
                _player.MediaEnded += delegate
                {
                    Log.Warn("MediaEnded 触发（位置 " + Clock(_player.Position) + "）");
                    try
                    {
                        _playing = false;
                        _btnPlay.Text = "▶ 播放";
                        _player.Position = TimeSpan.Zero;
                        _seek.Value = 0;
                    }
                    catch { }
                    RaiseEnded();
                };
                _player.MediaFailed += delegate(object s, System.Windows.Media.ExceptionEventArgs e)
                {
                    string why = e != null && e.ErrorException != null ? e.ErrorException.Message : "系统缺少这种格式的解码器";
                    Fail("无法在这里预览这个文件。\n" + why + "\n\n可以点右下角“系统播放器”用外部程序打开。");
                };
                if (!File.Exists(_path)) { Fail("文件不存在或已被移动。"); return; }
                if (!_isVideo)
                {
                    // 音频走 MCI（见 AudioPlayer），WPF 这边只当说明文字画布用
                    if (_audio == null || !_audio.IsOpen) Fail("这个音频文件播放不了。\n" + (_audio == null ? "" : _audio.LastError));
                    return;
                }
                _player.Open(new Uri(_path));
            }
            catch (Exception ex)
            {
                Fail("视频预览初始化失败：" + ex.Message);
                Log.Warn("预览器初始化异常(" + _path + "): " + ex);
            }
        }

        void Fail(string message)
        {
            _failed = true;
            try { _timer.Stop(); } catch { }
            try { _player.Close(); } catch { }
            _host.Visible = false;
            _caption.Visible = false;
            _err.Text = message;
            _err.Visible = true;
            _err.BringToFront();
            _btnPlay.Enabled = false;
            _seek.Enabled = false;
            Log.Warn("视频预览失败(" + _path + "): " + message.Replace("\n", " "));
        }

        // 打开时贴一张系统缩略图当封面（后台线程取，不阻塞界面）；取不到就只显示一行提示
        void ShowPoster()
        {
            if (!_isVideo || _started) return;
            try
            {
                if (_note != null)
                {
                    _note.Text = Path.GetFileName(_path) + "\n\n点下方「▶ 播放」开始播放";
                    _note.Visibility = System.Windows.Visibility.Visible;
                }
            }
            catch { }
            string p = _path;
            var th = new System.Threading.Thread(delegate ()
            {
                Image img = null;
                try { img = PdfPreview.TryShellVideoPoster(p, 640); } catch { }
                if (img == null) { Log.Info("视频封面：系统没有可用缩略图，只显示提示文字（不会自动播放）"); return; }
                try { BeginInvoke(new Action(delegate { ApplyPoster(img); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void ApplyPoster(Image img)
        {
            if (img == null || IsDisposed || _started || _playing) return;   // 用户已经点播放了，别盖上去
            try
            {
                using (var ms = new MemoryStream())
                {
                    img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    ms.Position = 0;
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    _poster.Source = bmp;
                }
                _poster.Visibility = System.Windows.Visibility.Visible;
                if (_note != null) _note.Visibility = System.Windows.Visibility.Collapsed;
                Log.Info("视频封面已显示：" + img.Width + "×" + img.Height);
            }
            catch (Exception ex) { Log.Warn("视频封面显示失败: " + ex.Message); }
            finally { try { img.Dispose(); } catch { } }
        }

        void HidePoster()
        {
            try
            {
                if (_poster != null) { _poster.Visibility = System.Windows.Visibility.Collapsed; _poster.Source = null; }
                if (_note != null) _note.Visibility = System.Windows.Visibility.Collapsed;
            }
            catch { }
        }

        void TogglePlay()
        {
            if (_failed) return;
            try
            {
                if (_playing)
                {
                    if (_isVideo) _player.Pause(); else if (_audio != null) _audio.Pause();
                    _playing = false;
                    _wantPlay = false;
                    _btnPlay.Text = "▶ 播放";
                }
                else
                {
                    _started = true;                      // 只有用户主动点了“播放”才真正出声、出画面
                    _wantPlay = true;
                    _stallTicks = 0;
                    _recoverTries = 0;
                    _endedFired = false;
                    HidePoster();
                    if (!_isVideo)
                    {
                        if (_audio == null) return;
                        _audio.Play();
                        _playing = true;
                        _btnPlay.Text = "⏸ 暂停";
                        return;
                    }
                    TimeSpan resume = _player.Position;
                    _player.Play();
                    _playing = true;
                    _btnPlay.Text = "⏸ 暂停";
                    // MediaPlayer 有时从暂停恢复会退回开头，这里把位置拉回暂停处
                    if (resume > TimeSpan.FromMilliseconds(500) && _player.Position < resume - TimeSpan.FromMilliseconds(300))
                        _player.Position = resume;
                }
            }
            catch (Exception ex) { Log.Warn("播放控制失败: " + ex.Message); }
        }

        void RaiseEnded()
        {
            if (_endedFired) return;
            _endedFired = true;
            try { var h = Ended; if (h != null) h(this, EventArgs.Empty); } catch { }
        }

        void SeekTo(int seconds)
        {
            try
            {
                int max = Math.Max(1, _seek.Maximum - 1);   // 别拖到最末尾，否则会立刻“播放结束”
                if (seconds > max) seconds = max;
                if (!_isVideo)
                {
                    if (_audio != null) _audio.Seek(seconds * 1000.0);
                    _seek.Value = Math.Max(0, seconds);
                    _time.Text = Clock(TimeSpan.FromSeconds(seconds)) + " / " + Dura();
                    _endedFired = false;
                    UpdateLyrics(seconds);
                    return;
                }
                _player.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
                _seek.Value = Math.Max(0, seconds);
                _time.Text = Clock(_player.Position) + " / " + Dura();
            }
            catch { }
        }

        string Dura()
        {
            try
            {
                if (!_isVideo)
                {
                    double len = _audio == null ? -1 : _audio.LengthMs;
                    return len > 0 ? Clock(TimeSpan.FromMilliseconds(len)) : "--:--";
                }
                var d = _player.NaturalDuration;
                return d.HasTimeSpan ? Clock(d.TimeSpan) : "--:--";
            }
            catch { return "--:--"; }
        }

        static string Clock(TimeSpan t)
        {
            if (t.TotalHours >= 1) return ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
            return t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        void TickProgress()
        {
            if (_failed) return;
            EnsureInfo();                 // 事件没来也能补上时长
            if (_dragging) return;
            try
            {
                double secD;
                if (!_isVideo)
                {
                    double ms = _audio == null ? -1 : _audio.PositionMs;
                    if (ms < 0) ms = 0;
                    secD = ms / 1000.0;
                }
                else secD = _player.Position.TotalSeconds;
                int sec = (int)secD;
                // 音频播完：MCI 会自己停，界面状态跟着回到「▶ 播放」，免得不小心一直显示暂停
                if (!_isVideo && _playing && _info && secD >= _seek.Maximum - 0.6)
                {
                    _playing = false;
                    _wantPlay = false;
                    if (_audio != null) { _audio.Stop(); _audio.Seek(0); }
                    _btnPlay.Text = "▶ 播放";
                    _seek.Value = 0;
                    _time.Text = "00:00 / " + Dura();
                    RaiseEnded();
                    return;
                }
                if (!_isVideo) UpdateLyrics(secD);
                // 卡住自愈：用户点了播放但位置 1 秒多没动，再喊一次 Play
                if (_playing)
                {
                    if (sec == _lastSec)
                    {
                        _stallTicks++;
                        if (_stallTicks >= 6 && _wantPlay)
                        {
                            _stallTicks = 0;
                            _recoverTries++;
                            try
                            {
                                if (!_info) return;
                                if (!_isVideo) { _audio.Play(); }
                                else if (_recoverTries == 1) _player.Play();
                                else if (_recoverTries == 2) { _player.Position = TimeSpan.FromMilliseconds(200); _player.Play(); }
                                else if (_recoverTries == 3)
                                {
                                    // 最后还是不走：整段重开一次（相当于重新打开这个文件）
                                    _player.Close();
                                    _info = false;
                                    _player.Open(new Uri(_path));
                                }
                            }
                            catch { }
                        }
                    }
                    else { _stallTicks = 0; _lastSec = sec; }
                }
                else { _stallTicks = 0; _lastSec = sec; }

                if (sec >= _seek.Minimum && sec <= _seek.Maximum)
                {
                    _seek.Value = sec;
                    _time.Text = Clock(TimeSpan.FromSeconds(secD)) + " / " + Dura();
                }
            }
            catch { }
        }

        public bool IsFailed { get { return _failed; } }

        // 自检用
        public string Status()
        {
            if (_failed) return "失败：" + (_err == null ? "" : _err.Text.Replace("\n", " "));
            try
            {
                if (!_isVideo)
                {
                    double len = _audio == null ? -1 : _audio.LengthMs;
                    double pos = _audio == null ? -1 : _audio.PositionMs;
                    return "已加载 · 时长 " + (len > 0 ? Clock(TimeSpan.FromMilliseconds(len)) : "未知")
                         + " · 当前位置 " + (pos >= 0 ? Clock(TimeSpan.FromMilliseconds(pos)) : "未知")
                         + " · 按钮 " + _btnPlay.Text
                         + " · 正在播放 " + (_playing ? "是" : "否") + " · 用户已点过播放 " + (_started ? "是" : "否")
                         + " · 音频引擎 MCI(" + (_audio != null && _audio.IsOpen ? "已打开" : "未打开") + ")";
                }
                var d = _player.NaturalDuration;
                string dur = d.HasTimeSpan ? Clock(d.TimeSpan) : "未知";
                return "已加载 · 时长 " + dur + " · 当前位置 " + Clock(_player.Position) + " · 按钮 " + _btnPlay.Text
                     + " · 正在播放 " + (_playing ? "是" : "否") + " · 用户已点过播放 " + (_started ? "是" : "否")
                     + " · 封面 " + (_poster != null && _poster.Visibility == System.Windows.Visibility.Visible ? "显示" : "隐藏")
                     + " · 画面 " + (int)_player.NaturalVideoWidth + "×" + (int)_player.NaturalVideoHeight
                     + " · 绘制区 " + (int)_drawing.Rect.Width + "×" + (int)_drawing.Rect.Height
                     + " · 画布可见 " + (_host != null && _host.Visible);
            }
            catch (Exception ex) { return "读取状态失败：" + ex.Message; }
        }

        // 自检/脚本用
        public void TogglePlayback() { TogglePlay(); }
        public void SeekSeconds(int s) { SeekTo(s); }
        public bool IsPlaying { get { return _playing; } }

        public void StartPlayback()
        {
            try
            {
                _started = true;
                _wantPlay = true;
                _stallTicks = 0;
                _recoverTries = 0;
                _endedFired = false;
                HidePoster();
                if (!_isVideo)
                {
                    if (_audio != null) _audio.Play();
                }
                else _player.Play();
                _playing = true;
                _btnPlay.Text = "⏸ 暂停";
            }
            catch (Exception ex) { Log.Warn("开始播放失败: " + ex.Message); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Space) { TogglePlay(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_audio != null) { _audio.Close(); _audio = null; } } catch { }
                try { if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; } } catch { }
                try
                {
                    if (_player != null)
                    {
                        _player.Stop();
                        _player.Close();      // 必须显式关，否则文件会被一直占用
                        _player.Open(null);
                    }
                }
                catch { }
            }
            base.Dispose(disposing);
        }
    }
}