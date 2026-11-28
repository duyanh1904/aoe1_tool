using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AoeUnitTool
{
    /// <summary>One placed object in a scenario: 23 bytes = x, y, z (float), id (uint32), type (uint16), state (byte), rotation (float).</summary>
    class ScnUnit
    {
        public byte[] Raw = new byte[23];

        public float X { get { return Bin.F(Raw, 0); } set { Bin.WF(Raw, 0, value); } }
        public float Y { get { return Bin.F(Raw, 4); } set { Bin.WF(Raw, 4, value); } }
        public float Z { get { return Bin.F(Raw, 8); } set { Bin.WF(Raw, 8, value); } }
        public uint Id { get { return Bin.U32(Raw, 12); } set { Bin.W32(Raw, 12, value); } }
        public int Type { get { return Bin.U16(Raw, 16); } set { Bin.W16(Raw, 16, value); } }
        public byte State { get { return Raw[18]; } set { Raw[18] = value; } }
        public float Rot { get { return Bin.F(Raw, 19); } set { Bin.WF(Raw, 19, value); } }

        public static ScnUnit Make(float x, float y, int type, float rot)
        {
            var u = new ScnUnit();
            u.X = x; u.Y = y; u.Z = 0; u.Type = type; u.State = 2; u.Rot = rot;
            return u;
        }
    }

    /// <summary>
    /// AoE / Rise of Rome scenario (.scx/.scn).
    /// File = uncompressed header ("1.11", uint32 header length, header) + raw-deflate body.
    /// Body: uint32 next-object-id at offset 0, ..., map (uint32 w, uint32 h, w*h tiles of {terrain, elevation, 0}),
    /// ..., 8 unit lists (P1..P8): uint32 count + count * 23-byte records, then a short tail.
    /// Map and unit offsets are located by scanning + validating, not hard-coded.
    /// </summary>
    class ScenarioFile
    {
        public string Path;
        public string Version;
        public byte[] Raw;
        public int BodyOff;
        public byte[] Body;
        public int W, H, TileOff;
        public int UnitOff, UnitEnd;
        public List<ScnUnit>[] Lists = new List<ScnUnit>[8];
        public uint NextId;

        public int Terrain(int x, int y) { return Body[TileOff + (y * W + x) * 3]; }
        public int Elev(int x, int y) { return Body[TileOff + (y * W + x) * 3 + 1]; }

        public static ScenarioFile Load(string path)
        {
            var s = new ScenarioFile();
            s.Path = System.IO.Path.GetFullPath(path);
            s.Raw = File.ReadAllBytes(path);
            s.Version = Encoding.ASCII.GetString(s.Raw, 0, 4);
            s.BodyOff = 8 + (int)Bin.U32(s.Raw, 4);
            s.Body = Bin.Inflate(s.Raw, s.BodyOff);
            s.NextId = Bin.U32(s.Body, 0);

            int mapOff = FindMap(s.Body, out s.W, out s.H);
            if (mapOff < 0) throw new Exception("Không tìm thấy dữ liệu bản đồ trong file scenario.");
            s.TileOff = mapOff + 8;

            s.UnitOff = FindUnits(s.Body, s.TileOff + s.W * s.H * 3, s.W, s.H);
            if (s.UnitOff < 0) throw new Exception("Không tìm thấy danh sách quân trong file scenario.");

            int p = s.UnitOff;
            for (int l = 0; l < 8; l++)
            {
                int n = (int)Bin.U32(s.Body, p); p += 4;
                s.Lists[l] = new List<ScnUnit>(n);
                for (int k = 0; k < n; k++)
                {
                    var u = new ScnUnit();
                    Buffer.BlockCopy(s.Body, p, u.Raw, 0, 23);
                    p += 23;
                    s.Lists[l].Add(u);
                }
            }
            s.UnitEnd = p;
            return s;
        }

        /// <summary>Builds a complete .scx file with the given unit lists; everything else is copied unchanged.</summary>
        public byte[] BuildFile(List<ScnUnit>[] lists, uint nextId)
        {
            var ms = new MemoryStream();
            ms.Write(Body, 0, UnitOff);
            var cnt = new byte[4];
            foreach (var list in lists)
            {
                Bin.W32(cnt, 0, (uint)list.Count);
                ms.Write(cnt, 0, 4);
                foreach (var u in list) ms.Write(u.Raw, 0, 23);
            }
            ms.Write(Body, UnitEnd, Body.Length - UnitEnd);
            byte[] body = ms.ToArray();
            Bin.W32(body, 0, nextId);

            byte[] comp = Bin.Deflate(body);
            var o = new byte[BodyOff + comp.Length];
            Buffer.BlockCopy(Raw, 0, o, 0, BodyOff);
            Buffer.BlockCopy(comp, 0, o, BodyOff, comp.Length);
            return o;
        }

        public ScenarioFile Save(List<ScnUnit>[] lists, uint nextId)
        {
            string temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path), System.IO.Path.GetRandomFileName());
            byte[] file = BuildFile(lists, nextId);
            try
            {
                File.WriteAllBytes(temp, file);
                var saved = Load(temp);
                File.Replace(temp, Path, null);
                saved.Path = Path;
                return saved;
            }
            finally
            {
                File.Delete(temp);
            }
        }

        public uint MaxId()
        {
            uint m = 0;
            foreach (var l in Lists) foreach (var u in l) if (u.Id > m && u.Id < 0x7FFFFFFF) m = u.Id;   // ignore id -1
            return m;
        }

        static int FindMap(byte[] d, out int w, out int h)
        {
            for (int i = 0; i + 8 < d.Length; i++)
            {
                uint W = Bin.U32(d, i), H = Bin.U32(d, i + 4);
                if (W < 32 || W > 256 || H < 32 || H > 256) continue;
                long end = i + 8 + (long)W * H * 3;
                if (end > d.Length) continue;
                bool ok = true;
                for (long t = i + 8; t < end; t += 3)
                {
                    if (d[t + 2] != 0 || d[t] > 40 || d[t + 1] > 15) { ok = false; break; }
                }
                if (ok) { w = (int)W; h = (int)H; return i; }
            }
            w = h = 0;
            return -1;
        }

        static bool RecOk(byte[] d, int r, int w, int h)
        {
            float x = Bin.F(d, r), y = Bin.F(d, r + 4), z = Bin.F(d, r + 8), rot = Bin.F(d, r + 19);
            int t = Bin.U16(d, r + 16);
            return x >= 0 && x <= w && y >= 0 && y <= h && z >= 0 && z <= 20 && t < 2000 && d[r + 18] <= 10 && rot >= 0 && rot <= 7;
        }

        /// <summary>
        /// The 8 lists (P1..P8, no Gaia list) are followed directly by uint32 9 (start of the player-data block).
        /// Requiring that marker avoids locking on one list too early when a 0 value precedes the section.
        /// </summary>
        static int FindUnits(byte[] d, int from, int w, int h)
        {
            int p = FindUnits(d, from, w, h, true);
            return p >= 0 ? p : FindUnits(d, from, w, h, false);
        }

        static int FindUnits(byte[] d, int from, int w, int h, bool needMarker)
        {
            for (int p = from; p + 32 < d.Length; p++)
            {
                int q = p, total = 0;
                bool ok = true;
                for (int l = 0; l < 8 && ok; l++)
                {
                    if (q + 4 > d.Length) { ok = false; break; }
                    uint n = Bin.U32(d, q);
                    if (n > 60000 || q + 4 + (long)n * 23 > d.Length) { ok = false; break; }
                    for (int k = 0; k < n; k++)
                        if (!RecOk(d, q + 4 + k * 23, w, h)) { ok = false; break; }
                    total += (int)n;
                    q += 4 + (int)n * 23;
                }
                if (!ok || total == 0 || d.Length - q >= 8192) continue;
                if (!needMarker || (q + 4 <= d.Length && Bin.U32(d, q) == 9)) return p;
            }
            return -1;
        }
    }
}
