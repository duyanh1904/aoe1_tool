using System;
using System.IO;
using System.Linq;

namespace AoeUnitTool
{
    /// <summary>
    /// Patches Empiresx.exe (Rise of Rome 1.0a) so a player can select more than 25 units at once.
    ///
    /// The game keeps the selection inside the player object: +0x134 main unit, +0x138 Unit*[25], +0x1A0 short count,
    /// and other fields right after, so the array cannot grow in place. The patch:
    ///  1. moves the array to +0x860 (past the end of every player class, largest is 0x85C) and enlarges the
    ///     11 player allocations to 0xA60 bytes = room for 127 entries;
    ///  2. replaces the 19 "25" loop/full limits with N (1..127; 127 is the max because most of those compares
    ///     use a signed 8-bit immediate);
    ///  3. moves the drag-box pick buffer (64 entries in .data) to a new zero-filled section with 256 entries,
    ///     so one drag can pick more than 64 units. The click-pick function keeps its 64 limit (its caller has
    ///     64-entry stack arrays).
    /// Unit commands carry the unit count as an unsigned byte and are heap-allocated, so 127 fits.
    /// </summary>
    static class SelectionPatch
    {
        public const int Original = 25, Max = 127;
        const uint NewArr = 0x860, AllocSize = 0xA60;
        const uint SecVA = 0x7FD000, SecSize = 0x1000;           // new section ".selbuf"
        const uint OldBuf = 0x7D6D60, NewBuf = SecVA, BoxEntries = 256;

        // (field VA, width) of every selection-size limit; original value 25
        static readonly uint[][] Limits = {
            new uint[]{0x0042DB9F,1}, new uint[]{0x0045EB7F,1}, new uint[]{0x0045EC60,1}, new uint[]{0x0045ECA3,1}, new uint[]{0x0045ED43,2},
            new uint[]{0x0045EE93,1}, new uint[]{0x0045EF44,1}, new uint[]{0x0045EFB2,1}, new uint[]{0x0045F00D,1}, new uint[]{0x0045F127,1},
            new uint[]{0x0045F1AE,1}, new uint[]{0x0045F20A,1}, new uint[]{0x00483D41,1}, new uint[]{0x00483E83,1}, new uint[]{0x0048475A,1},
            new uint[]{0x00486EF6,1}, new uint[]{0x00486F33,1}, new uint[]{0x00486F9A,1}, new uint[]{0x004F919E,1} };

        // disp32 fields: player+0x138 (array) and player+idx*4+0x134 (array[idx-1])
        static readonly uint[] Disp138 = {
            0x0042DB7D, 0x0045EAE0, 0x0045EB8F, 0x0045EBA8, 0x0045EBCA, 0x0045EC47, 0x0045EC4E, 0x0045EC92, 0x0045ECCA, 0x0045ECED,
            0x0045ECFD, 0x0045ED3A, 0x0045ED53, 0x0045EE7E, 0x0045EF2E, 0x0045EF8C, 0x0045EFF1, 0x0045F08A, 0x0045F18B, 0x0045F1EB,
            0x00483D14, 0x00483E6C, 0x0048471A, 0x00486ED0, 0x00486F01, 0x00486F16, 0x00486F67, 0x004F90C3, 0x0045CF2F };
        static readonly uint[] Disp134 = { 0x0045ECF6, 0x0045ED0B };

        // push <size> before operator new for every player class (RGE 0x224, TRIBE 0x84C, AI 0x85C)
        static readonly uint[][] Allocs = {
            new uint[]{0x0051F5A3,0x224}, new uint[]{0x0051F9EA,0x224}, new uint[]{0x0051FA7D,0x224}, new uint[]{0x00521652,0x224},
            new uint[]{0x0050CBA6,0x84C}, new uint[]{0x0050CCCA,0x84C}, new uint[]{0x0050CD34,0x84C}, new uint[]{0x0050D002,0x84C},
            new uint[]{0x0050D02B,0x84C}, new uint[]{0x0050CB75,0x85C}, new uint[]{0x0050CC2A,0x85C} };

        // references into the 64-entry pick buffer (12-byte entries at 0x7D6D60, end 0x7D7064)
        static readonly uint[][] BufRefs = {
            new uint[]{0x00513CF5,0x7D6D60}, new uint[]{0x00513DBA,0x7D6D60}, new uint[]{0x0051718F,0x7D6D64}, new uint[]{0x005174B9,0x7D6D64},
            new uint[]{0x00517548,0x7D6D64}, new uint[]{0x00517557,0x7D6D64}, new uint[]{0x0051755E,0x7D6D60}, new uint[]{0x00517581,0x7D6D64},
            new uint[]{0x0051758D,0x7D6D64}, new uint[]{0x0051D239,0x7D6D60}, new uint[]{0x0051D36B,0x7D6D60}, new uint[]{0x0051D485,0x7D6D68},
            new uint[]{0x0051D48C,0x7D6D6A}, new uint[]{0x0051D4CD,0x7D6D68}, new uint[]{0x0051D4D4,0x7D6D6A}, new uint[]{0x0051D662,0x7D6D64},
            new uint[]{0x0051D86B,0x7D6D60} };
        const uint ClickEnd = 0x005171BC;   // cmp eax,7D7064h  (click pick, stays 64 entries)
        const uint BoxEnd = 0x005175C1;     // cmp edi,7D7064h  (drag-box pick)
        const uint BoxFullRet = 0x005175FC; // mov eax,40h      (count returned when the box buffer is full)
        const uint CtorClear = 0x0045EAA7;  // mov ecx,19h      (rep stosd clearing the array)

        public static string ExePath(string gameDir) { return Path.Combine(gameDir, "Empiresx.exe"); }
        public static string BackupPath(string gameDir) { return ExePath(gameDir) + ".goc"; }

        class Pe
        {
            public byte[] D; public int PeOff, NSec, SecTable; public uint ImageBase;
            public Pe(byte[] d)
            {
                D = d;
                if (d.Length < 0x400 || d[0] != 'M' || d[1] != 'Z') throw new Exception("Không phải file exe hợp lệ.");
                PeOff = BitConverter.ToInt32(d, 0x3C);
                NSec = BitConverter.ToUInt16(d, PeOff + 6);
                SecTable = PeOff + 24 + BitConverter.ToUInt16(d, PeOff + 20);
                ImageBase = BitConverter.ToUInt32(d, PeOff + 52);
            }
            public int Off(uint va)
            {
                for (int i = 0; i < NSec; i++)
                {
                    int s = SecTable + i * 40;
                    uint sva = ImageBase + BitConverter.ToUInt32(D, s + 12), raw = BitConverter.ToUInt32(D, s + 20);
                    uint size = Math.Min(BitConverter.ToUInt32(D, s + 8), BitConverter.ToUInt32(D, s + 16));
                    if (va >= sva && va + 4 <= sva + size) return (int)(raw + va - sva);
                }
                throw new Exception("Địa chỉ 0x" + va.ToString("X") + " không có trong file.");
            }
            public uint Get(uint va, int w) { int o = Off(va); return w == 1 ? D[o] : w == 2 ? BitConverter.ToUInt16(D, o) : BitConverter.ToUInt32(D, o); }
            public void Set(uint va, int w, uint v) { int o = Off(va); for (int i = 0; i < w; i++) D[o + i] = (byte)(v >> (8 * i)); }
            public bool HasSection(string name)
            {
                for (int i = 0; i < NSec; i++) if (System.Text.Encoding.ASCII.GetString(D, SecTable + i * 40, 8).TrimEnd('\0') == name) return true;
                return false;
            }
        }

        /// <summary>Current limit in the exe: 25 = original, -1 = unknown/other version, -2 = exe missing.</summary>
        public static int Current(string gameDir)
        {
            string p = ExePath(gameDir);
            if (!File.Exists(p)) return -2;
            try
            {
                var pe = new Pe(File.ReadAllBytes(p));
                int state = State(pe);
                if (state == 0) return Original;
                if (state == 1) return (int)pe.Get(Limits[1][0], 1);
                return -1;
            }
            catch { return -1; }
        }

        /// <summary>0 = untouched original, 1 = patched by this tool, -1 = unknown bytes.</summary>
        static int State(Pe pe)
        {
            bool orig = true, patched = true;
            foreach (var va in Disp138) { uint v = pe.Get(va, 4); orig &= v == 0x138; patched &= v == NewArr; }
            foreach (var va in Disp134) { uint v = pe.Get(va, 4); orig &= v == 0x134; patched &= v == NewArr - 4; }
            foreach (var a in Allocs) { uint v = pe.Get(a[0], 4); orig &= v == a[1]; patched &= v == AllocSize; }
            foreach (var r in BufRefs) { uint v = pe.Get(r[0], 4); orig &= v == r[1]; patched &= v == r[1] - OldBuf + NewBuf; }
            uint ce = pe.Get(ClickEnd, 4), be = pe.Get(BoxEnd, 4), br = pe.Get(BoxFullRet, 4), cc = pe.Get(CtorClear, 4);
            orig &= ce == 0x7D7064 && be == 0x7D7064 && br == 0x40 && cc == 25 && !pe.HasSection(".selbuf");
            patched &= ce == NewBuf + 4 + 64 * 12 && be == NewBuf + 4 + BoxEntries * 12 && br == BoxEntries && cc == Max && pe.HasSection(".selbuf");
            uint lim0 = pe.Get(Limits[0][0], (int)Limits[0][1]);
            foreach (var l in Limits)
            {
                uint v = pe.Get(l[0], (int)l[1]);
                orig &= v == Original;
                patched &= v == lim0 && v >= 1 && v <= Max;
            }
            return orig ? 0 : patched ? 1 : -1;
        }

        /// <summary>Sets the selection limit (1..127). Keeps a one-time copy of the untouched exe as Empiresx.exe.goc.</summary>
        public static void Apply(string gameDir, int n)
        {
            if (n < 1 || n > Max) throw new ArgumentOutOfRangeException("n", "Số quân phải từ 1 đến " + Max + ".");
            string p = ExePath(gameDir);
            if (!File.Exists(p)) throw new Exception("Không thấy " + p);
            byte[] d = File.ReadAllBytes(p);
            var pe = new Pe(d);
            int state = State(pe);
            if (state < 0)
                throw new Exception("Empiresx.exe không phải bản Rise of Rome 1.0a mà công cụ nhận biết (hoặc đã bị sửa bởi chương trình khác).\nKhông dám vá.");

            if (state == 0)
            {
                string bak = BackupPath(gameDir);
                if (!File.Exists(bak)) File.WriteAllBytes(bak, d);
                AddSection(pe);
                foreach (var va in Disp138) pe.Set(va, 4, NewArr);
                foreach (var va in Disp134) pe.Set(va, 4, NewArr - 4);
                foreach (var a in Allocs) pe.Set(a[0], 4, AllocSize);
                foreach (var r in BufRefs) pe.Set(r[0], 4, r[1] - OldBuf + NewBuf);
                pe.Set(ClickEnd, 4, NewBuf + 4 + 64 * 12);
                pe.Set(BoxEnd, 4, NewBuf + 4 + BoxEntries * 12);
                pe.Set(BoxFullRet, 4, BoxEntries);
                pe.Set(CtorClear, 4, Max);
            }
            foreach (var l in Limits) pe.Set(l[0], (int)l[1], (uint)n);
            if (State(pe) != 1) throw new Exception("Kiểm tra sau khi vá thất bại - không ghi file.");

            string tmp = p + ".tmp";
            File.WriteAllBytes(tmp, pe.D);
            try { File.Copy(tmp, p, true); }
            catch (IOException) { throw new Exception("Không ghi được Empiresx.exe - hãy THOÁT GAME rồi thử lại."); }
            catch (UnauthorizedAccessException) { throw new Exception("Không có quyền ghi Empiresx.exe - thoát game, hoặc chạy công cụ bằng quyền Administrator."); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>Copies Empiresx.exe.goc back (exact original). Returns false when there is no backup.</summary>
        public static bool Restore(string gameDir)
        {
            string bak = BackupPath(gameDir);
            if (!File.Exists(bak)) return false;
            try { File.Copy(bak, ExePath(gameDir), true); }
            catch (IOException) { throw new Exception("Không ghi được Empiresx.exe - hãy THOÁT GAME rồi thử lại."); }
            return true;
        }

        /// <summary>Appends a zero-filled, read/write section at 0x7FD000 (right after WE_STK) for the bigger pick buffer.</summary>
        static void AddSection(Pe pe)
        {
            byte[] d = pe.D;
            uint sizeOfImage = BitConverter.ToUInt32(d, pe.PeOff + 80), headers = BitConverter.ToUInt32(d, pe.PeOff + 84);
            uint align = BitConverter.ToUInt32(d, pe.PeOff + 56);
            if (sizeOfImage != SecVA - pe.ImageBase || align != 0x1000)
                throw new Exception("Bố cục Empiresx.exe khác dự kiến (SizeOfImage=0x" + sizeOfImage.ToString("X") + ").");
            int h = pe.SecTable + pe.NSec * 40;
            if (h + 40 > headers) throw new Exception("Không còn chỗ thêm section trong Empiresx.exe.");
            for (int i = 0; i < 40; i++) if (d[h + i] != 0) throw new Exception("Vùng header của Empiresx.exe không trống.");
            uint bound = BitConverter.ToUInt32(d, pe.PeOff + 120 + 11 * 8);              // bound-import table lives in the header gap
            if (bound != 0 && bound < h + 40) throw new Exception("Empiresx.exe có bound import trong header - không thêm section được.");
            var name = System.Text.Encoding.ASCII.GetBytes(".selbuf");
            Array.Copy(name, 0, d, h, name.Length);
            Array.Copy(BitConverter.GetBytes(SecSize), 0, d, h + 8, 4);                 // VirtualSize
            Array.Copy(BitConverter.GetBytes(SecVA - pe.ImageBase), 0, d, h + 12, 4);   // VirtualAddress
            // SizeOfRawData = 0, PointerToRawData = 0 -> loader zero-fills it
            Array.Copy(BitConverter.GetBytes(0xC0000080u), 0, d, h + 36, 4);            // uninitialized data, read/write
            pe.NSec++;
            d[pe.PeOff + 6] = (byte)pe.NSec; d[pe.PeOff + 7] = (byte)(pe.NSec >> 8);
            Array.Copy(BitConverter.GetBytes(sizeOfImage + SecSize), 0, d, pe.PeOff + 80, 4);
        }
    }
}
