using System;
using System.Text;
using System.Runtime.InteropServices;

namespace AfmEst
{
    /// <summary>音频播放器：用系统 MCI（winmm）播放 mp3/wav/wma/m4a 等。
    /// 之所以不用 WPF MediaPlayer：WinForms 消息循环里放纯音频时它的媒体时钟不推进，点了播放没反应。</summary>
    public class AudioPlayer
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string command, StringBuilder ret, int retLen, IntPtr hwnd);

        string _alias;
        bool _open;
        string _temp;      // ffmpeg 转出来的临时 wav，关掉时删除

        public bool IsOpen { get { return _open; } }
        public string LastError;

        static int Send(string cmd)
        {
            try { return mciSendString(cmd, null, 0, IntPtr.Zero); }
            catch { return -1; }
        }

        static string Ask(string cmd)
        {
            try
            {
                var sb = new StringBuilder(512);
                int r = mciSendString(cmd, sb, sb.Capacity, IntPtr.Zero);
                if (r != 0) return null;
                return sb.ToString();
            }
            catch { return null; }
        }

        public bool Open(string path)
        {
            Close();
            _temp = null;
            if (TryOpen(path)) return true;
            // MCI 打不开的格式（ogg/flac/aac 等）：借 ffmpeg 转成临时 wav 再放，照样能预览
            try
            {
                if (!Media.Available) { LastError = "系统播放不了这个音频（MCI 错误、" + "也没有 ffmpeg）"; return false; }
                string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "afm-audio-" + Guid.NewGuid().ToString("N") + ".wav");
                string args = "-hide_banner -nostdin -y -loglevel error -i \"" + path + "\" -vn -acodec pcm_s16le -ar 44100 -ac 2 \"" + tmp + "\"";
                if (RunFfmpeg(args))
                {
                    if (TryOpen(tmp)) { _temp = tmp; return true; }
                }
                try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { }
            }
            catch { }
            LastError = "系统播放不了这个音频（缺少解码器，也没转换成功）";
            return false;
        }

        bool TryOpen(string path)
        {
            _alias = "afm" + (Environment.TickCount & 0x7fffffff).ToString();
            string p = "\"" + path + "\"";
            int r = Send("open " + p + " alias " + _alias);
            if (r != 0) r = Send("open " + p + " type mpegvideo alias " + _alias);
            if (r != 0) r = Send("open " + p + " type waveaudio alias " + _alias);
            if (r != 0) { LastError = "系统播放不了这个音频（MCI 错误 " + r + "）"; return false; }
            _open = true;
            Send("set " + _alias + " time format milliseconds");
            Send("setaudio " + _alias + " volume to 900");
            return true;
        }

        bool RunFfmpeg(string args)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Media.FfmpegPath, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    if (p.ExitCode != 0) { LastError = "转码失败：" + (err == null ? "" : err.Trim()); return false; }
                    return true;
                }
            }
            catch (Exception ex) { LastError = "调用 ffmpeg 失败：" + ex.Message; return false; }
        }

        double Query(string what)
        {
            if (!_open) return -1;
            string s = Ask("status " + _alias + " " + what);
            if (s == null) return -1;
            long v;
            if (long.TryParse(s.Trim(), out v)) return v;
            return -1;
        }

        public double LengthMs { get { return Query("length"); } }
        public double PositionMs { get { return Query("position"); } }

        public void Play() { if (_open) Send("play " + _alias); }
        public void Pause() { if (_open) Send("pause " + _alias); }
        public void Stop() { if (_open) Send("stop " + _alias); }
        public void Seek(double ms) { if (_open) Send("seek " + _alias + " to " + (long)Math.Max(0, ms)); }

        public void Close()
        {
            if (_open)
            {
                Send("stop " + _alias);
                Send("close " + _alias);
                _open = false;
            }
            if (_temp != null)
            {
                try { System.IO.File.Delete(_temp); } catch { }
                _temp = null;
            }
        }
    }
}