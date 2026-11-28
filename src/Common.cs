using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AoeUnitTool
{
    /// <summary>Little-endian read/write helpers + raw-deflate (the format used by .scx and empires.dat).</summary>
    static class Bin
    {
        public static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static int U16(byte[] d, int o) { return d[o] | (d[o + 1] << 8); }
        public static int I16(byte[] d, int o) { return (short)(d[o] | (d[o + 1] << 8)); }
        public static uint U32(byte[] d, int o) { return BitConverter.ToUInt32(d, o); }
        public static float F(byte[] d, int o) { return BitConverter.ToSingle(d, o); }

        public static void W16(byte[] d, int o, int v) { d[o] = (byte)(v & 0xFF); d[o + 1] = (byte)((v >> 8) & 0xFF); }
        public static void W32(byte[] d, int o, uint v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); d[o + 2] = (byte)(v >> 16); d[o + 3] = (byte)(v >> 24); }
        public static void WF(byte[] d, int o, float v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, d, o, 4); }

        public static byte[] Slice(byte[] d, int o, int n)
        {
            var r = new byte[n];
            Buffer.BlockCopy(d, o, r, 0, n);
            return r;
        }

        public static byte[] Inflate(byte[] src, int off)
        {
            using (var ms = new MemoryStream(src, off, src.Length - off))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var o = new MemoryStream())
            {
                ds.CopyTo(o);
                return o.ToArray();
            }
        }

        public static byte[] Deflate(byte[] data)
        {
            var o = new MemoryStream();
            using (var ds = new DeflateStream(o, CompressionLevel.Optimal, true))
                ds.Write(data, 0, data.Length);
            return o.ToArray();
        }
    }

    /// <summary>Display names of units, read from languagex.dll / language.dll string tables.</summary>
    static class Lang
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string file, IntPtr h, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int LoadString(IntPtr h, uint id, StringBuilder sb, int max);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FreeLibrary(IntPtr h);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool UpdateResource(IntPtr h, IntPtr type, IntPtr name, ushort lang, byte[] data, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool EndUpdateResource(IntPtr h, bool discard);

        delegate bool EnumResLangProc(IntPtr module, IntPtr type, IntPtr name, ushort lang, IntPtr param);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool EnumResourceLanguages(IntPtr module, IntPtr type, IntPtr name, EnumResLangProc proc, IntPtr param);

        static readonly List<IntPtr> mods = new List<IntPtr>();
        static IntPtr hMain = IntPtr.Zero;          // language.dll (where custom names are written)
        static string dir;

        /// <summary>Custom display names created by this tool use string ids in this range of language.dll.</summary>
        public const int CustomBase = 20000, CustomEnd = 20256;

        /// <summary>Names set in the tool but not yet written to language.dll.</summary>
        public static readonly Dictionary<int, string> Pending = new Dictionary<int, string>();

        public static string MainDllPath { get { return Path.Combine(dir, "language.dll"); } }

        public static void Init(string gameDir)
        {
            dir = gameDir;
            foreach (var n in new[] { "languagex.dll", "language.dll" })
            {
                var p = Path.Combine(gameDir, n);
                if (!File.Exists(p)) continue;
                var h = LoadLibraryEx(p, IntPtr.Zero, 2 /* LOAD_LIBRARY_AS_DATAFILE */);
                if (h == IntPtr.Zero) continue;
                mods.Add(h);
                if (n == "language.dll") hMain = h;
            }
        }

        static void Close()
        {
            foreach (var h in mods) FreeLibrary(h);
            mods.Clear();
            hMain = IntPtr.Zero;
        }

        static string Load(IntPtr h, int id)
        {
            var sb = new StringBuilder(512);
            return LoadString(h, (uint)id, sb, 512) > 0 ? sb.ToString() : "";
        }

        public static string Get(int id)
        {
            if (id <= 0) return "";
            string s;
            if (Pending.TryGetValue(id, out s)) return s;
            foreach (var h in mods)
            {
                s = Load(h, id);
                if (s.Length > 0) return s;
            }
            return "";
        }

        public static bool IsCustom(int id) { return id >= CustomBase && id < CustomEnd; }

        /// <summary>
        /// True when language.dll can be rewritten now (no other program - game, another copy of this tool - has it open).
        /// Releases and re-opens this process's own handles for the check.
        /// </summary>
        public static bool CanWriteMain()
        {
            string path = MainDllPath;
            if (!File.Exists(path)) return false;
            Close();
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return true; }   // read-only attribute only; WritePending clears it
            finally { Init(dir); }
        }

        /// <summary>A free string id in the custom range (empty in both dlls and not pending), or -1.</summary>
        public static int AllocateCustomId()
        {
            for (int id = CustomBase; id < CustomEnd; id++)
                if (!Pending.ContainsKey(id) && Get(id).Length == 0) return id;
            return -1;
        }

        /// <summary>
        /// Writes pending names into language.dll (string-table resources, 16 strings per block).
        /// Writes directly (no backup). Returns false if nothing was pending.
        /// </summary>
        public static bool WritePending()
        {
            if (Pending.Count == 0) return false;
            string path = MainDllPath;
            if (hMain == IntPtr.Zero) throw new Exception("Không mở được language.dll");

            // language id of the existing string tables (block containing id 5185 = "Short Swordsman")
            ushort lang = 0;
            bool found = false;
            EnumResLangProc cb = (m, t, n, l, p) => { lang = l; found = true; return false; };
            EnumResourceLanguages(hMain, (IntPtr)6, (IntPtr)((5185 >> 4) + 1), cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            if (!found) lang = 1033;

            // full contents of every touched block (keep strings already there)
            var blocks = new Dictionary<int, byte[]>();
            foreach (int b in Pending.Keys.Select(id => id >> 4).Distinct())
            {
                var ms = new MemoryStream();
                for (int i = 0; i < 16; i++)
                {
                    int id = (b << 4) + i;
                    string s;
                    if (!Pending.TryGetValue(id, out s)) s = Load(hMain, id);
                    var lenb = BitConverter.GetBytes((ushort)s.Length);
                    ms.Write(lenb, 0, 2);
                    var chars = Encoding.Unicode.GetBytes(s);
                    ms.Write(chars, 0, chars.Length);
                }
                blocks[b] = ms.ToArray();
            }

            Close();                                          // release the file before updating it
            var attr = File.GetAttributes(path);
            try
            {
                File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                IntPtr h = BeginUpdateResource(path, false);
                if (h == IntPtr.Zero) throw new Exception("BeginUpdateResource lỗi " + Marshal.GetLastWin32Error());
                foreach (var kv in blocks)
                {
                    if (!UpdateResource(h, (IntPtr)6, (IntPtr)(kv.Key + 1), lang, kv.Value, (uint)kv.Value.Length))
                    {
                        int err = Marshal.GetLastWin32Error();
                        EndUpdateResource(h, true);
                        throw new Exception("UpdateResource lỗi " + err);
                    }
                }
                if (!EndUpdateResource(h, false)) throw new Exception("EndUpdateResource lỗi " + Marshal.GetLastWin32Error());
            }
            finally
            {
                File.SetAttributes(path, attr);
                Init(dir);
            }
            var stillMissing = Pending.Where(kv => Load(hMain, kv.Key) != kv.Value).Select(kv => kv.Key).ToList();
            if (stillMissing.Count > 0) throw new Exception("Ghi tên vào language.dll không thành công (id " + string.Join(",", stillMissing) + ").");
            Pending.Clear();
            return true;
        }
    }

    static class Terrain
    {
        public static bool IsWater(int t) { return t == 1 || t == 22; }
        public static bool IsForest(int t) { return t == 10 || t == 13 || t == 19 || t == 20; }

        public static string Name(int t)
        {
            switch (t)
            {
                case 0: return "Cỏ";
                case 1: return "Nước";
                case 2: return "Bãi biển";
                case 4: return "Nước nông";
                case 6: return "Sa mạc";
                case 10: return "Rừng";
                case 13: return "Rừng cọ";
                case 19: return "Rừng thông";
                case 20: return "Rừng rậm";
                case 22: return "Nước sâu";
                default: return "Địa hình #" + t;
            }
        }

        public static int[] Rgb(int t)
        {
            switch (t)
            {
                case 0: return new[] { 70, 140, 55 };
                case 1: return new[] { 45, 95, 200 };
                case 2: return new[] { 215, 195, 125 };
                case 4: return new[] { 95, 155, 215 };
                case 6: return new[] { 200, 170, 105 };
                case 10: return new[] { 25, 85, 25 };
                case 13: return new[] { 95, 115, 45 };
                case 19: return new[] { 20, 65, 45 };
                case 20: return new[] { 35, 95, 35 };
                case 22: return new[] { 25, 55, 145 };
                default: return new[] { 128, 128, 128 };
            }
        }
    }
}
