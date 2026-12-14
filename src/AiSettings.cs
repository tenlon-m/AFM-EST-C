using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AfmEst
{
    public class AiSettingsDialog : Form
    {
        ComboBox _cbProvider, _cbModel;
        TextBox _tbUrl, _tbKey, _tbSystem;
        NumericUpDown _numTemp, _numTokens, _numTimeout, _numFileKB, _numTotalKB;
        CheckBox _chkStream, _chkShowKey;
        Button _btnTest, _btnFetch, _btnAutoTune;
        Label _status;
        ListView _list;
        Button _btnRefreshList, _btnPull, _btnDelete, _btnCopyName, _btnOpenDir;
        Label _lblDetect;
        Theme.LineTabControl _tabs;

        public AiSettingsDialog(bool showModelsTab = false)
        {
            Text = "AI 配置与模型管理";
            ClientSize = new Size(720, 690);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(680, 600);
            Font = new Font("Microsoft YaHei UI", 9f);

            _tabs = new Theme.LineTabControl { Dock = DockStyle.Fill };
            _tabs.ItemSize = new Size(94, 30);
            _tabs.TabPages.Add(BuildConnectionTab());
            _tabs.TabPages.Add(BuildModelsTab());

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(8, 8, 8, 8) };
            var ok = new Button { Text = "保存", Width = 88, Height = 30, Dock = DockStyle.Right };
            var cancel = new Button { Text = "取消", Width = 88, Height = 30, Dock = DockStyle.Right, DialogResult = DialogResult.Cancel };
            ok.Click += delegate { SaveConfig(); DialogResult = DialogResult.OK; Close(); };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);
            Controls.Add(_tabs);
            Controls.Add(bottom);
            AcceptButton = ok;
            CancelButton = cancel;

            Theme.Apply(this);
            LoadConfig();
            if (showModelsTab) _tabs.SelectedIndex = 1;
            Shown += delegate { if (string.IsNullOrEmpty(_cbModel.Text)) FetchModels(); };
        }

        TabPage BuildConnectionTab()
        {
            var page = new TabPage("连接配置");
            page.AutoScroll = true;

            int y = 16;
            var lblProv = new Label { Text = "服务商", Left = 18, Top = y + 4, Width = 82 };
            _cbProvider = new ComboBox { Left = 104, Top = y, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
            _cbProvider.Items.AddRange(new object[] { "Ollama（本地）", "llama.cpp server（本地）", "LM Studio（本地）", "OpenAI", "DeepSeek", "自定义（OpenAI 兼容）" });
            _cbProvider.SelectedIndexChanged += OnProviderChanged;
            y += 36;

            var lblUrl = new Label { Text = "Base URL", Left = 18, Top = y + 4, Width = 82 };
            _tbUrl = new TextBox { Left = 104, Top = y, Width = 420 };
            y += 32;
            var hint = new Label
            {
                Left = 104, Top = y, Width = 560, Height = 56, ForeColor = Theme.P.SubtleText,
                Text = "Ollama 默认 http://127.0.0.1:11434/v1\r\nllama.cpp server 默认 http://127.0.0.1:8080/v1\r\nLM Studio 默认 http://127.0.0.1:1234/v1"
            };
            y += 62;

            var lblKey = new Label { Text = "API Key", Left = 18, Top = y + 4, Width = 82 };
            _tbKey = new TextBox { Left = 104, Top = y, Width = 300, UseSystemPasswordChar = true };
            _chkShowKey = new CheckBox { Text = "显示", Left = 412, Top = y + 2, Width = 60 };
            _chkShowKey.CheckedChanged += delegate { _tbKey.UseSystemPasswordChar = !_chkShowKey.Checked; };
            y += 36;

            var lblModel = new Label { Text = "模型", Left = 18, Top = y + 4, Width = 82 };
            _cbModel = new ComboBox { Left = 104, Top = y, Width = 300, DropDownStyle = ComboBoxStyle.DropDown };
            _btnFetch = new Button { Text = "获取列表", Left = 412, Top = y - 1, Width = 84, Height = 26 };
            _btnFetch.Click += delegate { FetchModels(); };
            y += 40;

            _numTemp = CreateNumber(page, "温度", 18, ref y, 0, 2, 2, 0.1m, (decimal)AppConfig.Ai.Temperature, 90);
            _numTokens = CreateNumber(page, "最大回复 tokens", 18, ref y, 128, 32768, 0, 256, AppConfig.Ai.MaxTokens, 90);
            _numTimeout = CreateNumber(page, "超时（秒）", 18, ref y, 10, 3600, 0, 30, AppConfig.Ai.TimeoutSec, 90);
            _numFileKB = CreateNumber(page, "单文件上限 KB", 18, ref y, 20, 8192, 0, 20, AppConfig.Ai.MaxFileKB, 90);
            _numTotalKB = CreateNumber(page, "总上下文 KB", 18, ref y, 100, 32768, 0, 100, AppConfig.Ai.MaxTotalKB, 90);

            var lblAuto = new Label { Text = "自动配置", Left = 18, Top = y + 6, Width = 100, ForeColor = Theme.P.SubtleText };
            _btnAutoTune = new Button { Text = "按本机配置自动设置（温度 / tokens / 超时 / 上下文）", Left = 122, Top = y, Width = 360, Height = 30 };
            _btnAutoTune.Click += delegate { AutoTune(); };
            page.Controls.Add(lblAuto);
            page.Controls.Add(_btnAutoTune);
            y += 42;

            _chkStream = new CheckBox { Text = "流式输出（逐字显示，推荐）", Left = 104, Top = y, Width = 320, Checked = AppConfig.Ai.Stream };
            y += 30;

            var lblSys = new Label { Text = "系统提示词", Left = 18, Top = y + 4, Width = 82 };
            _tbSystem = new TextBox { Left = 104, Top = y, Width = 560, Height = 80, Multiline = true, ScrollBars = ScrollBars.Vertical };
            y += 92;

            _btnTest = new Button { Text = "测试连接并获取模型", Left = 104, Top = y, Width = 170, Height = 30 };
            _btnTest.Click += delegate { FetchModels(true); };
            _status = new Label { Left = 284, Top = y + 6, Width = 380, Height = 20, ForeColor = Theme.P.SubtleText, AutoEllipsis = true };
            y += 44;

            page.Controls.AddRange(new Control[] { lblProv, _cbProvider, lblUrl, _tbUrl, hint, lblKey, _tbKey, _chkShowKey, lblModel, _cbModel, _btnFetch, _chkStream, lblSys, _tbSystem, _btnTest, _status });
            return page;
        }

        NumericUpDown CreateNumber(TabPage page, string label, int left, ref int y, decimal min, decimal max, int decimals, decimal step, decimal value, int width)
        {
            var lbl = new Label { Text = label, Left = left, Top = y + 4, Width = 100 };
            var num = new NumericUpDown
            {
                Left = 122,
                Top = y,
                Width = width,
                Minimum = min,
                Maximum = max,
                DecimalPlaces = decimals,
                Increment = step,
                Value = Math.Max(min, Math.Min(max, value))
            };
            page.Controls.Add(lbl);
            page.Controls.Add(num);
            y += 34;
            return num;
        }

        TabPage BuildModelsTab()
        {
            var page = new TabPage("模型管理");

            _lblDetect = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 8, 8, 4), ForeColor = Theme.P.SubtleText, Text = "正在检测本地环境..." };

            var bar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 4, 8, 4) };
            _btnRefreshList = new Button { Text = "刷新列表", Left = 4, Top = 4, Width = 84, Height = 28 };
            _btnPull = new Button { Text = "拉取模型...", Left = 94, Top = 4, Width = 94, Height = 28 };
            _btnDelete = new Button { Text = "删除模型", Left = 194, Top = 4, Width = 84, Height = 28 };
            _btnCopyName = new Button { Text = "复制名称", Left = 284, Top = 4, Width = 84, Height = 28 };
            _btnOpenDir = new Button { Text = "模型目录", Left = 374, Top = 4, Width = 84, Height = 28 };
            bar.Controls.AddRange(new Control[] { _btnRefreshList, _btnPull, _btnDelete, _btnCopyName, _btnOpenDir });

            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
            _list.Columns.Add("模型名称", 340);
            _list.Columns.Add("大小", 120, HorizontalAlignment.Right);
            _list.Columns.Add("更新时间", 180);
            _list.DoubleClick += delegate
            {
                if (_list.SelectedItems.Count == 0) return;
                _cbModel.Text = _list.SelectedItems[0].Text;
                _status.Text = "已选择：" + _cbModel.Text;
            };

            page.Controls.Add(_list);
            page.Controls.Add(bar);
            page.Controls.Add(_lblDetect);

            _btnRefreshList.Click += delegate { RefreshModelList(); };
            _btnPull.Click += delegate { PullModel(); };
            _btnDelete.Click += delegate { DeleteModel(); };
            _btnCopyName.Click += delegate
            {
                if (_list.SelectedItems.Count == 0) return;
                Shell.CopyText(_list.SelectedItems[0].Text);
            };
            _btnOpenDir.Click += delegate
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama\\models");
                if (Directory.Exists(dir)) Shell.Open(dir);
                else Msg.Info("未找到 Ollama 模型目录：\n" + dir);
            };
            return page;
        }

        // 按本机配置（CPU / 内存 / 显卡 / 模型大小 / 是否思考型）推荐并填入参数
        void AutoTune()
        {
            AiTunePlan plan;
            _btnAutoTune.Enabled = false;
            try { plan = AiTuner.Suggest(TempConfig()); }
            catch (Exception ex) { _btnAutoTune.Enabled = true; Msg.Error(Msg.Friendly(ex, "读取本机配置")); return; }
            _btnAutoTune.Enabled = true;

            using (var dlg = new AutoTuneForm(plan))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || !dlg.Applied) return;
            }

            _numTemp.Value = Math.Max(_numTemp.Minimum, Math.Min(_numTemp.Maximum, (decimal)plan.Temperature));
            _numTokens.Value = Math.Max(_numTokens.Minimum, Math.Min(_numTokens.Maximum, plan.MaxTokens));
            _numTimeout.Value = Math.Max(_numTimeout.Minimum, Math.Min(_numTimeout.Maximum, plan.TimeoutSec));
            _numFileKB.Value = Math.Max(_numFileKB.Minimum, Math.Min(_numFileKB.Maximum, plan.MaxFileKB));
            _numTotalKB.Value = Math.Max(_numTotalKB.Minimum, Math.Min(_numTotalKB.Maximum, plan.MaxTotalKB));
            _chkStream.Checked = plan.Stream;

            _status.Text = "已按本机配置填入：温度 " + plan.Temperature.ToString("0.0")
                         + " · tokens " + plan.MaxTokens + " · 超时 " + plan.TimeoutSec + "s（点“保存”生效）";
            Log.Info("按本机配置自动设置: 温度 " + plan.Temperature + " tokens " + plan.MaxTokens
                     + " 超时 " + plan.TimeoutSec + " 单文件 " + plan.MaxFileKB + "KB 总 " + plan.MaxTotalKB + "KB");
        }

        void LoadConfig()
        {
            var ai = AppConfig.Ai;
            SelectProviderByName(ai.Provider);
            _tbUrl.Text = ai.BaseUrl;
            _tbKey.Text = ai.ApiKey;
            _cbModel.Text = ai.Model;
            _numTemp.Value = (decimal)Math.Max(0, Math.Min(2, ai.Temperature));
            _numTokens.Value = Math.Max(_numTokens.Minimum, Math.Min(_numTokens.Maximum, ai.MaxTokens));
            _numTimeout.Value = Math.Max(_numTimeout.Minimum, Math.Min(_numTimeout.Maximum, ai.TimeoutSec));
            _numFileKB.Value = Math.Max(_numFileKB.Minimum, Math.Min(_numFileKB.Maximum, ai.MaxFileKB));
            _numTotalKB.Value = Math.Max(_numTotalKB.Minimum, Math.Min(_numTotalKB.Maximum, ai.MaxTotalKB));
            _tbSystem.Text = ai.SystemPrompt;
            DetectEnvironment();
        }

        void SelectProviderByName(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("llama.cpp")) _cbProvider.SelectedIndex = 1;
            else if (n.Contains("lmstudio") || n.Contains("lm studio")) _cbProvider.SelectedIndex = 2;
            else if (n == "openai") _cbProvider.SelectedIndex = 3;
            else if (n.Contains("deepseek")) _cbProvider.SelectedIndex = 4;
            else if (n.Contains("ollama")) _cbProvider.SelectedIndex = 0;
            else _cbProvider.SelectedIndex = 5;
        }

        string ProviderKey()
        {
            switch (_cbProvider.SelectedIndex)
            {
                case 0: return "ollama";
                case 1: return "llama.cpp";
                case 2: return "lmstudio";
                case 3: return "openai";
                case 4: return "deepseek";
                default: return "custom";
            }
        }

        void OnProviderChanged(object sender, EventArgs e)
        {
            switch (_cbProvider.SelectedIndex)
            {
                case 0:
                    if (string.IsNullOrWhiteSpace(_tbUrl.Text) || _tbUrl.Text.Contains("1234") || _tbUrl.Text.Contains("8080") || _tbUrl.Text.Contains("openai") || _tbUrl.Text.Contains("deepseek"))
                        _tbUrl.Text = "http://127.0.0.1:11434/v1";
                    break;
                case 1:
                    if (string.IsNullOrWhiteSpace(_tbUrl.Text) || _tbUrl.Text.Contains("11434") || _tbUrl.Text.Contains("1234") || _tbUrl.Text.Contains("openai.com"))
                        _tbUrl.Text = "http://127.0.0.1:8080/v1";
                    break;
                case 2:
                    if (string.IsNullOrWhiteSpace(_tbUrl.Text) || _tbUrl.Text.Contains("11434") || _tbUrl.Text.Contains("8080"))
                        _tbUrl.Text = "http://127.0.0.1:1234/v1";
                    break;
                case 3:
                    _tbUrl.Text = "https://api.openai.com/v1";
                    break;
                case 4:
                    _tbUrl.Text = "https://api.deepseek.com/v1";
                    break;
            }
        }

        AiConfig TempConfig()
        {
            var ai = AppConfig.Ai.Clone();
            ai.Provider = ProviderKey();
            ai.BaseUrl = _tbUrl.Text.Trim();
            ai.ApiKey = _tbKey.Text.Trim();
            ai.Model = _cbModel.Text.Trim();
            ai.TimeoutSec = (int)_numTimeout.Value;
            return ai;
        }

        void DetectEnvironment()
        {
            string ollama = FindOllama();
            string modelsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama\\models");
            string text = "Ollama：" + (ollama != null ? "已检测到 " + ollama : "未在常见路径检测到（仍可连接远程或已运行的本地服务）") +
                          "    模型目录：" + (Directory.Exists(modelsDir) ? modelsDir : "未找到");
            _lblDetect.Text = text;
        }

        static string FindOllama()
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs\\Ollama\\ollama.exe"),
                @"C:\Program Files\Ollama\ollama.exe",
                @"C:\Program Files (x86)\Ollama\ollama.exe"
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            return null;
        }

        void SaveConfig()
        {
            var ai = AppConfig.Ai;
            ai.Provider = ProviderKey();
            ai.BaseUrl = _tbUrl.Text.Trim();
            ai.ApiKey = _tbKey.Text.Trim();
            // 模型框空着就保留原来记住的那个，绝不因为“没填”把设置清空
            string picked = _cbModel.Text.Trim();
            if (!string.IsNullOrEmpty(picked)) ai.Model = picked;
            ai.Temperature = (double)_numTemp.Value;
            ai.MaxTokens = (int)_numTokens.Value;
            ai.TimeoutSec = (int)_numTimeout.Value;
            ai.MaxFileKB = (int)_numFileKB.Value;
            ai.MaxTotalKB = (int)_numTotalKB.Value;
            ai.Stream = _chkStream.Checked;
            ai.SystemPrompt = _tbSystem.Text;
            AppConfig.Save();
            Log.Info("AI 配置已保存: " + ai.Provider + " " + ai.BaseUrl + " " + ai.Model);
        }

        void FetchModels() { FetchModels(false); }

        void FetchModels(bool announce)
        {
            var cfg = TempConfig();
            _status.Text = "正在连接 " + cfg.BaseUrl + " ...";
            _btnFetch.Enabled = false;
            _btnTest.Enabled = false;
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                List<AiModelInfo> models = null;
                string error = null;
                try { models = AiClient.ListModels(cfg); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    try { models = AiClient.OllamaTags(cfg); error = null; }
                    catch { }
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _btnFetch.Enabled = true;
                        _btnTest.Enabled = true;
                        if (models == null)
                        {
                            _status.Text = "连接失败";
                            if (announce) Msg.Error(error ?? "未知错误");
                            return;
                        }
                        string cur = _cbModel.Text;
                        _cbModel.Items.Clear();
                        foreach (var m in models) _cbModel.Items.Add(m.Id);
                        if (!string.IsNullOrEmpty(cur)) _cbModel.Text = cur;
                        else if (models.Count > 0) _cbModel.Text = models[0].Id;
                        _status.Text = "连接成功，共 " + models.Count + " 个模型";
                        FillModelList(models);
                        if (announce) Msg.Info("连接成功，发现 " + models.Count + " 个模型。");
                    }));
                }
                catch { }
            });
        }

        void FillModelList(List<AiModelInfo> models)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var m in models)
            {
                var it = new ListViewItem(m.Id);
                it.SubItems.Add(m.Size > 0 ? Fmt.Size(m.Size) : "");
                it.SubItems.Add(m.Modified ?? "");
                _list.Items.Add(it);
            }
            _list.EndUpdate();
        }

        void RefreshModelList()
        {
            var cfg = TempConfig();
            _lblDetect.Text = "正在读取模型列表...";
            ThreadPool.QueueUserWorkItem(delegate(object _st)
            {
                List<AiModelInfo> models = null;
                string error = null;
                try { models = AiClient.OllamaTags(cfg); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    try { models = AiClient.ListModels(cfg); error = null; }
                    catch { }
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        DetectEnvironment();
                        if (models == null) { _lblDetect.Text = "读取失败：" + error; return; }
                        FillModelList(models);
                        _lblDetect.Text = "已安装模型 " + models.Count + " 个    模型目录：" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama\\models");
                    }));
                }
                catch { }
            });
        }

        void PullModel()
        {
            if (ProviderKey() != "ollama" && Msg.YesNo("“拉取模型”仅支持 Ollama 服务。\n是否仍按 Ollama 方式尝试？") == false) return;
            string name = Dialogs.Input(this, "拉取模型", "输入 Ollama 模型名称（照 ollama.com 上的写法，含标签，如 name:size）：", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            var cfg = TempConfig();
            var form = new TaskProgressForm("拉取模型 " + name);
            form.Work = delegate (TaskProgressForm p)
            {
                p.Report("正在连接 Ollama...", 0);
                AiClient.OllamaPull(cfg, name.Trim(), delegate (string status, int pct)
                {
                    p.Report(status, pct);
                }, p.Cts.Token);
            };
            form.ShowDialog(this);
            RefreshModelList();
        }

        void DeleteModel()
        {
            if (_list.SelectedItems.Count == 0) { Msg.Info("请先在列表中选择模型。"); return; }
            string name = _list.SelectedItems[0].Text;
            if (!Msg.YesNo("确定删除本地模型 “" + name + "” 吗？\n模型文件将从磁盘删除。")) return;
            var cfg = TempConfig();
            try
            {
                AiClient.OllamaDelete(cfg, name);
                Msg.Info("已删除：" + name);
                RefreshModelList();
            }
            catch (Exception ex)
            {
                Msg.Error(Msg.Friendly(ex, "删除模型") + "\n\n提示：删除仅支持 Ollama 服务。");
            }
        }
    }
}
