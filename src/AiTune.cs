using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Windows.Forms;

namespace AfmEst
{
    // ---------------------------------------------------------------- 按本机配置推荐 AI 参数
    public class AiTunePlan
    {
        public int Cores, Threads;
        public double RamGB, VramGB;
        public string CpuName = "", GpuName = "";
        public bool Local;
        public string Model = "";
        public double Temperature;
        public int MaxTokens, TimeoutSec, MaxFileKB, MaxTotalKB;
        public bool Stream = true;

        public readonly List<string> Facts = new List<string>();    // 检测到的硬件/服务事实
        public readonly List<string> Reasons = new List<string>();  // 每项取值这么定的理由

        public string Detail()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("检测结果");
            foreach (string f in Facts) sb.AppendLine("  · " + f);
            sb.AppendLine();
            sb.AppendLine("推荐参数");
            sb.AppendLine("  温度                 " + Temperature.ToString("0.0"));
            sb.AppendLine("  最大回复 tokens      " + MaxTokens);
            sb.AppendLine("  超时（秒）           " + TimeoutSec);
            sb.AppendLine("  单文件上限 KB        " + MaxFileKB);
            sb.AppendLine("  总上下文上限 KB      " + MaxTotalKB);
            sb.AppendLine("  流式输出             " + (Stream ? "开" : "关"));
            sb.AppendLine();
            sb.AppendLine("依据");
            foreach (string r in Reasons) sb.AppendLine("  · " + r);
            return sb.ToString();
        }
    }

    public static class AiTuner
    {
        // 思考型模型：会先输出推理再给正文，耗时与 token 都要多留
        static readonly string[] ThinkingMarks = { "qwen3", "deepseek-r1", "deepseek-reasoner", "-r1", "qwq", "thinking", "reasoner", "magistral", "glm-z1", "o1", "o3", "o4-mini" };

        public static bool IsThinking(string model)
        {
            string m = (model ?? "").ToLowerInvariant();
            foreach (string k in ThinkingMarks) if (m.Contains(k)) return true;
            return false;
        }

        // 从模型名里猜参数量（4b / 7b / 14b / 32b …），猜不到返回 0
        public static int ModelBillions(string model)
        {
            string m = (model ?? "").ToLowerInvariant();
            int best = 0;
            for (int i = 1; i < m.Length; i++)
            {
                if (m[i] != 'b') continue;
                int j = i - 1, n = 0, mul = 1;
                while (j >= 0 && char.IsDigit(m[j])) { n += (m[j] - '0') * mul; mul *= 10; j--; }
                bool prevSep = j < 0 || !char.IsLetterOrDigit(m[j]);
                bool nextSep = i + 1 >= m.Length || !char.IsLetterOrDigit(m[i + 1]);
                if (prevSep && nextSep && n >= 1 && n <= 500) best = Math.Max(best, n);
            }
            return best;
        }

        public static bool IsLocalProvider(string provider)
        {
            string p = (provider ?? "").ToLowerInvariant();
            return p == "ollama" || p.Contains("llama.cpp") || p.Contains("lmstudio") || p.Contains("lm studio");
        }

        public static AiTunePlan Suggest(AiConfig ai)
        {
            var plan = new AiTunePlan();
            plan.Model = ai == null ? "" : (ai.Model ?? "");
            plan.Local = ai == null || IsLocalProvider(ai.Provider);

            // ---- 硬件
            plan.Threads = Environment.ProcessorCount;
            plan.Cores = Math.Max(1, plan.Threads / 2);
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        plan.CpuName = Convert.ToString(mo["Name"] ?? "").Trim();
                        int c = Convert.ToInt32(mo["NumberOfCores"] ?? 0);
                        int t = Convert.ToInt32(mo["NumberOfLogicalProcessors"] ?? 0);
                        if (c > 0) plan.Cores = c;
                        if (t > 0) plan.Threads = t;
                        break;
                    }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        plan.RamGB = Math.Round(Convert.ToInt64(mo["TotalPhysicalMemory"] ?? 0L) / 1024.0 / 1024 / 1024, 1);
                        break;
                    }
            }
            catch { }
            try
            {
                GpuInfo.Init();
                plan.VramGB = Math.Round(GpuInfo.MemTotal / 1024.0 / 1024 / 1024, 1);
                plan.GpuName = GpuInfo.PrimaryName ?? "";
            }
            catch { }

            bool hasGpu = plan.VramGB >= 2.0;
            bool cpuOnly = plan.Local && !hasGpu;
            int billions = ModelBillions(plan.Model);
            bool thinking = IsThinking(plan.Model);

            // ---- 事实清单
            plan.Facts.Add("处理器：" + (string.IsNullOrEmpty(plan.CpuName) ? "未知" : plan.CpuName) + "（" + plan.Cores + " 核 " + plan.Threads + " 线程）");
            plan.Facts.Add("内存：" + (plan.RamGB > 0 ? plan.RamGB + " GB" : "未知"));
            plan.Facts.Add("显卡：" + (string.IsNullOrEmpty(plan.GpuName) ? "未检测到" : plan.GpuName)
                           + (plan.VramGB > 0 ? "（显存 " + plan.VramGB + " GB" + (plan.VramGB > 24 ? "，注册表读数可能含共享内存" : "") + "）" : "（显存未知，按无独立显卡处理）"));
            plan.Facts.Add("服务：" + (plan.Local ? "本地模型" : "云端 API") + "  ·  模型：" + (string.IsNullOrEmpty(plan.Model) ? "未选择" : plan.Model)
                           + (billions > 0 ? "（约 " + billions + "B 参数）" : "") + (thinking ? "  ·  思考型" : ""));

            // ---- 温度
            if (thinking) { plan.Temperature = 0.6; plan.Reasons.Add("温度 0.6：思考型模型要留推理空间，太低容易“想不动”，太高结论发散"); }
            else if (!plan.Local) { plan.Temperature = 0.5; plan.Reasons.Add("温度 0.5：云端大模型通用取值，文件分析既有稳定结论又能换个说法"); }
            else if (billions > 0 && billions <= 4) { plan.Temperature = 0.3; plan.Reasons.Add("温度 0.3：小参数本地模型靠低温度换稳定，否则容易跑题"); }
            else { plan.Temperature = 0.4; plan.Reasons.Add("温度 0.4：本地中等模型，兼顾稳定与表达"); }

            // ---- 最大回复 tokens
            int tok;
            if (plan.RamGB > 0 && plan.RamGB <= 8) tok = thinking ? 3072 : 1536;
            else if (plan.RamGB > 0 && plan.RamGB < 16) tok = thinking ? 4096 : 2048;
            else tok = thinking ? 8192 : 4096;
            if (cpuOnly && plan.RamGB > 0 && plan.RamGB <= 8) tok = Math.Min(tok, 2048);
            plan.MaxTokens = tok;
            plan.Reasons.Add("最大回复 tokens " + tok + "：" + (thinking ? "思考型模型推理也占额度，按内存 " + plan.RamGB + " GB 留足" : "按内存 " + plan.RamGB + " GB 决定单次能写多长")
                             + (cpuOnly && plan.RamGB > 0 && plan.RamGB <= 8 ? "（纯 CPU 且内存小，压到 2048 免得卡死）" : ""));

            // ---- 超时
            int timeout;
            if (!plan.Local) timeout = 60;
            else if (cpuOnly) timeout = (thinking || billions >= 14) ? 600 : 300;
            else timeout = (thinking || billions >= 14) ? 300 : 180;
            plan.TimeoutSec = timeout;
            plan.Reasons.Add("超时 " + timeout + " 秒：" + (!plan.Local ? "云端通常几十秒内返回" :
                             cpuOnly ? "纯 CPU 推理慢（思考型/大模型一次可能几分钟），给足避免误判超时" : "有显卡加速，一般比纯 CPU 快一倍以上"));

            // ---- 上下文大小
            int fileKB = plan.RamGB >= 32 ? 1024 : (plan.RamGB >= 16 ? 512 : 256);
            if (plan.Local && !hasGpu && plan.RamGB > 0 && plan.RamGB < 12) fileKB = 256;
            plan.MaxFileKB = fileKB;
            plan.MaxTotalKB = Math.Min(8192, Math.Max(512, fileKB * 4));
            plan.Reasons.Add("单文件 " + plan.MaxFileKB + " KB / 总 " + plan.MaxTotalKB + " KB：按内存 " + plan.RamGB
                             + " GB 估算可塞进上下文的文本量，太大反而会挤掉回答额度");
            plan.Stream = true;

            // ---- 磁盘余量提醒（本地模型要落盘）
            try
            {
                string root = System.IO.Path.GetPathRoot(AppPaths.DataDir);
                var drive = new System.IO.DriveInfo(root);
                double freeGB = Math.Round(drive.AvailableFreeSpace / 1024.0 / 1024 / 1024, 1);
                plan.Facts.Add("磁盘可用（" + root + "）：" + freeGB + " GB");
                if (plan.Local && freeGB < 10) plan.Reasons.Add("注意：磁盘只剩 " + freeGB + " GB，拉取本地模型前先清理");
            }
            catch { }

            return plan;
        }
    }

    // 结果确认框：先把“检测到什么、准备改成什么、为什么”说清楚，再让用户点应用
    public class AutoTuneForm : Form
    {
        public bool Applied;

        public AutoTuneForm(AiTunePlan plan)
        {
            Text = "按本机配置自动设置";
            ClientSize = new Size(560, 470);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            var box = new TextBox
            {
                Left = 12, Top = 12, Width = 536, Height = 392,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Text = plan.Detail(), BackColor = Color.White, TabStop = false, SelectionLength = 0
            };

            var ok = new Button { Text = "应用这些参数", Left = 336, Top = 418, Width = 120, Height = 30 };
            var cancel = new Button { Text = "取消", Left = 464, Top = 418, Width = 84, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += delegate { Applied = true; DialogResult = DialogResult.OK; Close(); };

            Controls.AddRange(new Control[] { box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Theme.Apply(this);
        }
    }
}
