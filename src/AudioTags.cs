using System;
using System.IO;
using System.Text;

namespace AfmEst
{
    /// <summary>
    /// 从音频文件里读「歌名 / 歌手」，不依赖第三方库：
    /// MP3 读 ID3v2（TIT2/TPE1，兼容 v2.2 的 TT2/TP1），再退 ID3v1；
    /// FLAC 读 VORBIS_COMMENT 的 TITLE / ARTIST；
    /// M4A/MP4/M4B 读 moov→udta→meta→ilst 里的 ©nam / ©ART。
    /// 都读不到就按「歌手 - 歌名」拆文件名，仍拆不出就整名当歌名。
    /// </summary>
    public static class AudioTags
    {
        public static void Read(string path, out string title, out string artist)
        {
            title = null; artist = null;
            try
            {
                string e = Path.GetExtension(path).ToLowerInvariant();
                if (e == ".mp3") ReadMp3(path, ref title, ref artist);
                else if (e == ".flac") ReadFlac(path, ref title, ref artist);
                else if (e == ".m4a" || e == ".m4b" || e == ".mp4" || e == ".aac") ReadMp4(path, ref title, ref artist);
            }
            catch { }
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist))
                {
                    int k = name.IndexOf(" - ", StringComparison.Ordinal);
                    if (k > 0)
                    {
                        artist = name.Substring(0, k).Trim();
                        title = name.Substring(k + 3).Trim();
                    }
                }
                if (string.IsNullOrWhiteSpace(title)) title = name;
            }
            title = Clean(title);
            artist = Clean(artist);
        }

        static string Clean(string s)
        {
            if (s == null) return null;
            s = s.Replace("\0", "").Replace("\uFEFF", "").Replace("\u200B", "").Trim();
            return s.Length == 0 ? null : s;
        }

        // ------------------------------------------------------------ MP3

        static void ReadMp3(string path, ref string title, ref string artist)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var head = new byte[10];
                if (fs.Read(head, 0, 10) == 10 && head[0] == 'I' && head[1] == 'D' && head[2] == '3')
                {
                    int ver = head[3];
                    int size = ((head[6] & 0x7F) << 21) | ((head[7] & 0x7F) << 14) | ((head[8] & 0x7F) << 7) | (head[9] & 0x7F);
                    var body = new byte[Math.Min(size, 4 * 1024 * 1024)];
                    int got = 0;
                    while (got < body.Length)
                    {
                        int n = fs.Read(body, got, body.Length - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    if (ver == 2) ReadId3Frames22(body, got, ref title, ref artist);
                    else ReadId3Frames(body, got, ver, ref title, ref artist);
                }
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
                {
                    if (fs.Length > 128)
                    {
                        fs.Seek(-128, SeekOrigin.End);
                        var tag = new byte[128];
                        if (fs.Read(tag, 0, 128) == 128 && tag[0] == 'T' && tag[1] == 'A' && tag[2] == 'G')
                        {
                            if (string.IsNullOrWhiteSpace(title)) title = DecodeLegacy(tag, 3, 30);
                            if (string.IsNullOrWhiteSpace(artist)) artist = DecodeLegacy(tag, 33, 30);
                        }
                    }
                }
            }
        }

        static string DecodeLegacy(byte[] buf, int off, int len)
        {
            int end = off;
            while (end < off + len && buf[end] != 0) end++;
            if (end <= off) return null;
            try { return Encoding.GetEncoding(936).GetString(buf, off, end - off); }
            catch { return Encoding.UTF8.GetString(buf, off, end - off); }
        }

        static void ReadId3Frames(byte[] b, int len, int ver, ref string title, ref string artist)
        {
            int i = 0;
            while (i + 10 <= len)
            {
                string id = Encoding.ASCII.GetString(b, i, 4);
                if (!IsId(id)) break;
                int fsz = ver >= 4
                    ? ((b[i + 4] & 0x7F) << 21) | ((b[i + 5] & 0x7F) << 14) | ((b[i + 6] & 0x7F) << 7) | (b[i + 7] & 0x7F)
                    : (b[i + 4] << 24) | (b[i + 5] << 16) | (b[i + 6] << 8) | b[i + 7];
                if (fsz <= 0 || i + 10 + fsz > len) break;
                if (id == "TIT2" && string.IsNullOrWhiteSpace(title)) title = DecodeText(b, i + 10, fsz);
                else if (id == "TPE1" && string.IsNullOrWhiteSpace(artist)) artist = DecodeText(b, i + 10, fsz);
                i += 10 + fsz;
            }
        }

        static void ReadId3Frames22(byte[] b, int len, ref string title, ref string artist)
        {
            int i = 0;
            while (i + 6 <= len)
            {
                string id = Encoding.ASCII.GetString(b, i, 3);
                if (!IsId(id)) break;
                int fsz = (b[i + 3] << 16) | (b[i + 4] << 8) | b[i + 5];
                if (fsz <= 0 || i + 6 + fsz > len) break;
                if (id == "TT2" && string.IsNullOrWhiteSpace(title)) title = DecodeText(b, i + 6, fsz);
                else if (id == "TP1" && string.IsNullOrWhiteSpace(artist)) artist = DecodeText(b, i + 6, fsz);
                i += 6 + fsz;
            }
        }

        static bool IsId(string id)
        {
            foreach (char c in id) if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            return true;
        }

        static string DecodeText(byte[] b, int off, int len)
        {
            if (len <= 1) return null;
            int enc = b[off];
            int start = off + 1, n = len - 1;
            try
            {
                if (enc == 0) return Encoding.GetEncoding(936).GetString(b, start, n).Trim('\0', ' ');
                if (enc == 1) return Encoding.Unicode.GetString(b, start, n).Trim('\0', ' ');
                if (enc == 2) return Encoding.BigEndianUnicode.GetString(b, start, n).Trim('\0', ' ');
                return Encoding.UTF8.GetString(b, start, n).Trim('\0', ' ');
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ FLAC

        static void ReadFlac(string path, ref string title, ref string artist)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var h = new byte[4];
                if (fs.Read(h, 0, 4) != 4 || h[0] != 'f' || h[1] != 'L' || h[2] != 'a' || h[3] != 'C') return;
                var cb = new byte[4];
                while (true)
                {
                    if (fs.Read(cb, 0, 4) != 4) return;
                    bool last = (cb[0] & 0x80) != 0;
                    int type = cb[0] & 0x7F;
                    int size = (cb[1] << 16) | (cb[2] << 8) | cb[3];
                    if (type == 4)
                    {
                        var body = new byte[Math.Min(size, 1024 * 1024)];
                        int got = 0;
                        while (got < body.Length) { int n = fs.Read(body, got, body.Length - got); if (n <= 0) break; got += n; }
                        ParseVorbis(body, got, ref title, ref artist);
                        return;
                    }
                    if (last) return;
                    fs.Seek(size, SeekOrigin.Current);
                }
            }
        }

        static void ParseVorbis(byte[] b, int len, ref string title, ref string artist)
        {
            int i = 0;
            if (i + 4 > len) return;
            int vlen = BitConverter.ToInt32(b, i); i += 4 + Math.Max(0, vlen);
            if (i + 4 > len) return;
            int count = BitConverter.ToInt32(b, i); i += 4;
            for (int k = 0; k < count && i + 4 <= len; k++)
            {
                int l = BitConverter.ToInt32(b, i); i += 4;
                if (l <= 0 || i + l > len) break;
                string entry = Encoding.UTF8.GetString(b, i, l);
                i += l;
                int eq = entry.IndexOf('=');
                if (eq <= 0) continue;
                string key = entry.Substring(0, eq).Trim().ToUpperInvariant();
                string val = entry.Substring(eq + 1).Trim();
                if (key == "TITLE" && string.IsNullOrWhiteSpace(title)) title = val;
                else if (key == "ARTIST" && string.IsNullOrWhiteSpace(artist)) artist = val;
            }
        }

        // ------------------------------------------------------------ MP4 / M4A

        static void ReadMp4(string path, ref string title, ref string artist)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long len = fs.Length;
                byte[] moov = FindAtomPayload(fs, 0, len, "moov");
                if (moov == null)
                {
                    long probe = Math.Min(len, 8 * 1024 * 1024);
                    moov = FindAtomPayload(fs, len - probe, len, "moov");
                }
                if (moov == null) return;
                byte[] udta = FindAtomPayload(moov, 0, moov.Length, "udta");
                if (udta == null) return;
                byte[] meta = FindAtomPayload(udta, 0, udta.Length, "meta");
                if (meta == null) return;
                // meta 前 4 字节是 version/flags，真正的子原子从第 4 字节开始
                byte[] ilst = FindAtomPayload(meta, 4, meta.Length, "ilst");
                if (ilst == null) ilst = FindAtomPayload(meta, 0, meta.Length, "ilst");
                if (ilst == null) return;

                string t = ReadIlstText(ilst, "\u00A9nam");
                string a = ReadIlstText(ilst, "\u00A9ART");
                if (t != null) title = t;
                if (a != null) artist = a;
            }
        }

        static string ReadIlstText(byte[] ilst, string atom)
        {
            int pos = 0;
            while (pos + 8 <= ilst.Length)
            {
                long size = ((long)ilst[pos] << 24) | ((long)ilst[pos + 1] << 16) | ((long)ilst[pos + 2] << 8) | ilst[pos + 3];
                if (size < 8 || pos + size > ilst.Length) return null;
                string type = Encoding.GetEncoding(28591).GetString(ilst, pos + 4, 4);
                if (type == atom)
                {
                    int p = pos + 8, end = (int)(pos + size);
                    while (p + 8 <= end)
                    {
                        long dsz = ((long)ilst[p] << 24) | ((long)ilst[p + 1] << 16) | ((long)ilst[p + 2] << 8) | ilst[p + 3];
                        string d = Encoding.ASCII.GetString(ilst, p + 4, 4);
                        if (dsz < 16 || p + dsz > end) break;
                        if (d == "data")
                        {
                            int textStart = p + 16;              // size4 + "data"4 + version/flags4 + reserved4
                            int textLen = (int)dsz - 16;
                            if (textLen <= 0) return null;
                            return Encoding.UTF8.GetString(ilst, textStart, textLen).Trim('\0', ' ');
                        }
                        p += (int)dsz;
                    }
                    return null;
                }
                pos += (int)size;
            }
            return null;
        }

        // 在给定范围内找一个原子，返回它的内容（不含 8 字节头）
        static byte[] FindAtomPayload(FileStream fs, long start, long end, string want)
        {
            var head = new byte[8];
            long pos = start;
            while (pos + 8 <= end)
            {
                fs.Seek(pos, SeekOrigin.Begin);
                if (fs.Read(head, 0, 8) != 8) return null;
                long size = ((long)head[0] << 24) | ((long)head[1] << 16) | ((long)head[2] << 8) | head[3];
                string type = Encoding.ASCII.GetString(head, 4, 4);
                long headerLen = 8;
                if (size == 1)
                {
                    var ext = new byte[8];
                    if (fs.Read(ext, 0, 8) != 8) return null;
                    size = 0;
                    for (int i = 0; i < 8; i++) size = (size << 8) | ext[i];
                    headerLen = 16;
                }
                if (size < headerLen) return null;
                if (type == want)
                {
                    long avail = Math.Min(size - headerLen, end - pos - headerLen);
                    if (avail <= 0 || avail > 32L * 1024 * 1024) return null;
                    var buf = new byte[avail];
                    fs.Seek(pos + headerLen, SeekOrigin.Begin);
                    int got = 0;
                    while (got < buf.Length) { int n = fs.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
                    if (got == buf.Length) return buf;
                    var cut = new byte[got];
                    Array.Copy(buf, cut, got);
                    return cut;
                }
                pos += size;
            }
            return null;
        }

        static byte[] FindAtomPayload(byte[] buf, int start, int end, string want)
        {
            int pos = start;
            while (pos + 8 <= end)
            {
                long size = ((long)buf[pos] << 24) | ((long)buf[pos + 1] << 16) | ((long)buf[pos + 2] << 8) | buf[pos + 3];
                string type = Encoding.ASCII.GetString(buf, pos + 4, 4);
                if (size < 8 || pos + size > end) return null;
                if (type == want)
                {
                    int s = pos + 8, e = (int)(pos + size);
                    var r = new byte[e - s];
                    Array.Copy(buf, s, r, 0, r.Length);
                    return r;
                }
                pos += (int)size;
            }
            return null;
        }
    }
}