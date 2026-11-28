using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AoeUnitTool
{
    /// <summary>
    /// One unit record of Rise of Rome empires.dat ("VER 3.7"). Layout (offsets relative to record start):
    ///  0 type(i8) 1 nameLen(u16) 3 id(i16) 5 langName(u16) 7 langCreation(u16) 9 class(i16)
    /// 11 standingGfx 13 dyingGfx 15 undeadGfx 17 deathMode(i8) 18 HP(i16) 20 LOS(f) 24 garrison(i8)
    /// 25 collision size x,y,z (3f) 37 trainSound 39 deadUnit 41..85 misc 86 langHelp(i32) 90 langHotkey(i32)
    /// 94 22 bytes misc 116 3 resource storages (3*7) 137 damage-graphic count + count*5, selSound, dyingSound,
    /// attackMode, edible, name, copyId(i16).
    /// type>=20: speed(f)  type>=30: +17 bytes (walk gfx x2, ...)  type>=40: +20 bytes + task list (u16 + n*59)
    /// type>=50: baseArmor(i8) attacks(u16 + n*(class,amount)) armours(same) + 52 fixed bytes (range, reload ...)
    /// type 60: +9  type>=70: +25 (costs 3*(type,amount,flag), trainTime, trainLocation, button, dispPierce)  type 80: +16.
    /// Verified: parses all 17 civs of data2\empires.dat byte-exactly.
    /// </summary>
    class DatUnit
    {
        public byte[] Pre;      // [0, nameOffset)
        public string Name;
        public int CopyId;
        public byte[] Mid;      // speed .. end of task list (empty for type 10/90)
        public bool Has50;
        public byte BaseArmor;
        public List<int[]> Attacks = new List<int[]>();
        public List<int[]> Armours = new List<int[]>();
        public byte[] Fixed50;  // 52 bytes
        public byte[] Tail;     // type-specific tail

        public int Type { get { return Pre[0]; } }
        public int Id { get { return Bin.I16(Pre, 3); } set { Bin.W16(Pre, 3, value); } }
        public int LangName { get { return Bin.U16(Pre, 5); } set { Bin.W16(Pre, 5, value); } }
        public int Class { get { return Bin.I16(Pre, 9); } }
        public int StandingGfx { get { return Bin.I16(Pre, 11); } set { Bin.W16(Pre, 11, value); } }
        public int DyingGfx { get { return Bin.I16(Pre, 13); } set { Bin.W16(Pre, 13, value); } }
        public int UndeadGfx { get { return Bin.I16(Pre, 15); } set { Bin.W16(Pre, 15, value); } }
        public int HP { get { return Bin.I16(Pre, 18); } set { Bin.W16(Pre, 18, value); } }
        public float LOS { get { return Bin.F(Pre, 20); } set { Bin.WF(Pre, 20, value); } }
        public float SizeX { get { return Bin.F(Pre, 25); } set { Bin.WF(Pre, 25, value); } }
        public float SizeY { get { return Bin.F(Pre, 29); } set { Bin.WF(Pre, 29, value); } }
        public bool HideInEditor { get { return Pre[45] != 0; } set { Pre[45] = (byte)(value ? 1 : 0); } }
        public int DeadUnitId { get { return Bin.I16(Pre, 39); } }
        public int InteractionMode { get { return Pre[78]; } }
        /// <summary>How fast the resource storages drain (corpses: "corpse decay time" storage, 1 per second).</summary>
        public float ResourceDecay { get { return Bin.F(Pre, 72); } set { Bin.WF(Pre, 72, value); } }
        public int StorageType(int i) { return Bin.I16(Pre, 116 + i * 7); }

        /// <summary>Resource 12 = corpse decay time: the unit disappears when it runs out.</summary>
        public bool HasCorpseDecayStorage
        {
            get { for (int i = 0; i < 3; i++) if (StorageType(i) == 12) return true; return false; }
        }

        public bool HasSpeed { get { return Type >= 20 && Type != 90; } }
        public bool HasWalk { get { return Type >= 30 && Type != 90; } }
        public bool Creatable { get { return Type == 70 || Type == 80; } }

        public float Speed { get { return Bin.F(Mid, 0); } set { Bin.WF(Mid, 0, value); } }
        public int WalkGfx { get { return Bin.I16(Mid, 4); } set { Bin.W16(Mid, 4, value); } }
        public int RunGfx { get { return Bin.I16(Mid, 6); } set { Bin.W16(Mid, 6, value); } }

        public float MaxRange { get { return Bin.F(Fixed50, 2); } set { Bin.WF(Fixed50, 2, value); } }
        public float Reload { get { return Bin.F(Fixed50, 10); } set { Bin.WF(Fixed50, 10, value); } }
        public int Accuracy { get { return Bin.I16(Fixed50, 16); } set { Bin.W16(Fixed50, 16, value); } }
        public float MinRange { get { return Bin.F(Fixed50, 34); } set { Bin.WF(Fixed50, 34, value); } }
        public int AttackGfx { get { return Bin.I16(Fixed50, 38); } set { Bin.W16(Fixed50, 38, value); } }

        public int TrainTime { get { return Bin.I16(Tail, 18); } set { Bin.W16(Tail, 18, value); } }
        public int CostType(int i) { return Bin.I16(Tail, i * 6); }
        public int CostAmount(int i) { return Bin.I16(Tail, i * 6 + 2); }

        /// <summary>Amount of a resource (0 food, 1 wood, 2 stone, 3 gold) in the cost slots.</summary>
        public int Cost(int res)
        {
            int s = 0;
            for (int i = 0; i < 3; i++) if (CostType(i) == res) s += CostAmount(i);
            return s;
        }

        /// <summary>Rewrites the 3 cost slots, keeping the population slot. Returns false if more than 3 slots are needed.</summary>
        public bool SetCosts(int food, int wood, int gold, int stone)
        {
            var slots = new List<int[]>();
            if (food > 0) slots.Add(new[] { 0, food, 1 });
            if (wood > 0) slots.Add(new[] { 1, wood, 1 });
            if (gold > 0) slots.Add(new[] { 3, gold, 1 });
            if (stone > 0) slots.Add(new[] { 2, stone, 1 });
            for (int i = 0; i < 3; i++)
                if (CostType(i) == 4) slots.Add(new[] { 4, CostAmount(i), Bin.I16(Tail, i * 6 + 4) });
            if (slots.Count > 3) return false;
            while (slots.Count < 3) slots.Add(new[] { -1, 0, 0 });
            for (int i = 0; i < 3; i++)
            {
                Bin.W16(Tail, i * 6, slots[i][0]);
                Bin.W16(Tail, i * 6 + 2, slots[i][1]);
                Bin.W16(Tail, i * 6 + 4, slots[i][2]);
            }
            return true;
        }

        /// <summary>Updates the values shown in the game's info panel from the real combat values.</summary>
        public void SyncDisplayed()
        {
            if (!Has50) return;
            int atk = 0;
            foreach (var a in Attacks) if ((a[0] == 3 || a[0] == 4) && a[1] > atk) atk = a[1];
            if (atk == 0) foreach (var a in Attacks) if (a[1] > atk) atk = a[1];
            int melee = 0, pierce = 0;
            foreach (var a in Armours) { if (a[0] == 4) melee = a[1]; if (a[0] == 3) pierce = a[1]; }
            Bin.W16(Fixed50, 40, melee);
            Bin.W16(Fixed50, 42, atk);
            Bin.WF(Fixed50, 44, MaxRange);
            Bin.WF(Fixed50, 48, Reload);
            if (Type >= 70) Bin.W16(Tail, 23, pierce);
        }

        public static DatUnit Parse(byte[] d, int st, out int end)
        {
            int type = d[st];
            if (type != 10 && type != 20 && type != 25 && type != 30 && type != 40 && type != 50 && type != 60 && type != 70 && type != 80 && type != 90)
                throw new Exception("Loại unit không hỗ trợ: " + type + " tại " + st);
            var u = new DatUnit();
            int nl = Bin.U16(d, st + 1);
            int dg = d[st + 137];
            int nameOff = 137 + 1 + dg * 5 + 6;
            u.Pre = Bin.Slice(d, st, nameOff);
            u.Name = nl > 0 ? Bin.Latin1.GetString(d, st + nameOff, nl - 1) : "";
            int p = st + nameOff + nl;
            u.CopyId = Bin.I16(d, p);
            p += 2;
            int midStart = p;
            if (type != 10 && type != 90)
            {
                p += 4;                                   // speed
                if (type >= 30) p += 17;                  // movement
                if (type >= 40) { p += 20; int tc = Bin.U16(d, p); p += 2 + tc * 59; } // tasks
            }
            u.Mid = Bin.Slice(d, midStart, p - midStart);
            u.Has50 = type >= 50 && type != 90;
            if (u.Has50)
            {
                u.BaseArmor = d[p]; p++;
                int na = Bin.U16(d, p); p += 2;
                for (int k = 0; k < na; k++) { u.Attacks.Add(new[] { Bin.I16(d, p), Bin.I16(d, p + 2) }); p += 4; }
                int nr = Bin.U16(d, p); p += 2;
                for (int k = 0; k < nr; k++) { u.Armours.Add(new[] { Bin.I16(d, p), Bin.I16(d, p + 2) }); p += 4; }
                u.Fixed50 = Bin.Slice(d, p, 52); p += 52;
            }
            int tail = type == 60 ? 9 : type == 70 ? 25 : type == 80 ? 41 : 0;
            u.Tail = Bin.Slice(d, p, tail);
            p += tail;
            end = p;
            return u;
        }

        public byte[] Build()
        {
            var ms = new MemoryStream();
            var pre = (byte[])Pre.Clone();
            byte[] name = Bin.Latin1.GetBytes(Name ?? "");
            int nl = name.Length > 0 ? name.Length + 1 : 0;
            Bin.W16(pre, 1, nl);
            ms.Write(pre, 0, pre.Length);
            if (nl > 0) { ms.Write(name, 0, name.Length); ms.WriteByte(0); }
            var b2 = new byte[2];
            Bin.W16(b2, 0, CopyId); ms.Write(b2, 0, 2);
            ms.Write(Mid, 0, Mid.Length);
            if (Has50)
            {
                ms.WriteByte(BaseArmor);
                foreach (var list in new[] { Attacks, Armours })
                {
                    Bin.W16(b2, 0, list.Count); ms.Write(b2, 0, 2);
                    foreach (var a in list)
                    {
                        Bin.W16(b2, 0, a[0]); ms.Write(b2, 0, 2);
                        Bin.W16(b2, 0, a[1]); ms.Write(b2, 0, 2);
                    }
                }
                ms.Write(Fixed50, 0, 52);
            }
            ms.Write(Tail, 0, Tail.Length);
            return ms.ToArray();
        }

        public DatUnit Clone()
        {
            var c = (DatUnit)MemberwiseClone();
            c.Pre = (byte[])Pre.Clone();
            c.Mid = (byte[])Mid.Clone();
            c.Fixed50 = Fixed50 == null ? null : (byte[])Fixed50.Clone();
            c.Tail = (byte[])Tail.Clone();
            c.Attacks = Attacks.Select(a => (int[])a.Clone()).ToList();
            c.Armours = Armours.Select(a => (int[])a.Clone()).ToList();
            return c;
        }

        public string DisplayName
        {
            get
            {
                string n = Lang.Get(LangName);
                return string.IsNullOrEmpty(n) ? Name : n;
            }
        }
    }

    class DatCiv
    {
        public byte[] Head;     // type, name[20], resource count, tech tree, resources, icon set
        public string Name;
        public int[] Ptr;       // unit pointer table (non-zero = unit present)
        public SortedDictionary<int, DatUnit> Units = new SortedDictionary<int, DatUnit>();
    }

    class DatFile
    {
        public string Path;
        public string Version;
        byte[] prefix;          // everything before the civ count
        public List<DatCiv> Civs = new List<DatCiv>();
        byte[] suffix;          // everything after the last civ

        public static DatFile Load(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            byte[] d = Bin.Inflate(raw, 0);
            var f = Parse(d);
            f.Path = path;
            return f;
        }

        // ---------------------------------------------------------------------------------
        // Graphics table (inside the prefix). AoE1 graphic record: name[21] file[13] slp(i32) 6*i8 coords(4*i16)
        // deltaCount(u16) sound(i16) angleSoundsUsed(i8) frames(u16) angles(u16) speed(f) frameDuration(f) replayDelay(f)
        // sequenceType(i8) id(i16) mirror(i8) = 77 bytes, then deltaCount*16, then (angleSoundsUsed ? angles*12 : 0).
        // ---------------------------------------------------------------------------------
        Dictionary<int, int> gfxOff;    // graphic id -> record offset in prefix

        Dictionary<int, int> Graphics
        {
            get
            {
                if (gfxOff == null) gfxOff = FindGraphics(prefix) ?? new Dictionary<int, int>();
                return gfxOff;
            }
        }

        static Dictionary<int, int> FindGraphics(byte[] d)
        {
            for (int g = 8; g + 2 < d.Length; g++)
            {
                int cnt = Bin.U16(d, g);
                if (cnt < 50 || cnt > 10000 || g + 2 + cnt * 4 > d.Length) continue;
                int first = -1;
                for (int i = 0; i < cnt && first < 0; i++) if (BitConverter.ToInt32(d, g + 2 + i * 4) != 0) first = i;
                int p = g + 2 + cnt * 4;
                if (first < 0 || p + 77 > d.Length || Bin.I16(d, p + 74) != first || d[p] < 32 || d[p] > 126) continue;
                var res = new Dictionary<int, int>();
                bool ok = true;
                for (int i = 0; i < cnt && ok; i++)
                {
                    if (BitConverter.ToInt32(d, g + 2 + i * 4) == 0) continue;
                    if (p + 77 > d.Length || Bin.I16(d, p + 74) != i) { ok = false; break; }
                    res[i] = p;
                    int deltas = Bin.U16(d, p + 52), angles = Bin.U16(d, p + 59);
                    p += 77 + deltas * 16 + (d[p + 56] != 0 ? angles * 12 : 0);
                }
                if (ok && res.Count >= 50) return res;
            }
            return null;
        }

        public bool HasGraphic(int id) { return Graphics.ContainsKey(id); }
        public int GraphicFrames(int id) { return Bin.U16(prefix, Graphics[id] + 57); }
        public float GraphicFrameDuration(int id) { return Bin.F(prefix, Graphics[id] + 65); }
        void SetGraphicFrameDuration(int id, float v) { Bin.WF(prefix, Graphics[id] + 65, v); }

        // ---------------------------------------------------------------------------------
        // "Keep corpses": dead bodies never disappear and keep the look of the moment of death.
        //  - ResourceDecay of the corpse unit = 0  -> its corpse-decay-time storage never runs out (body stays).
        //  - frame duration of the corpse graphic * FreezeFactor -> the rotting animation stays on frame 0
        //    (= the fresh body). Multiplying (not overwriting) lets "off" restore the exact original value.
        // ---------------------------------------------------------------------------------
        // power of two: multiply/divide is exact, so "off" restores the original bytes
        const float FreezeFactor = 65536f;           // 15 s/frame -> 983,040 s (~11 days of game time)
        const float FrozenThreshold = 1000f;         // a frame longer than this is considered frozen by us
        const float DefaultCorpseDecay = 1f;         // Rise of Rome value for every corpse

        /// <summary>Corpse units of soldiers/villagers/animals: the "dead unit" of a type-70 unit that only decays (not huntable).</summary>
        public List<int> CorpseUnitIds()
        {
            var ids = new SortedSet<int>();
            foreach (var c in Civs)
                foreach (var u in c.Units.Values)
                {
                    if (u.Type != 70) continue;
                    int dead = u.DeadUnitId;
                    DatUnit du;
                    if (dead < 0 || dead == u.Id || !c.Units.TryGetValue(dead, out du)) continue;
                    // type 30 = dead body; type 20 only when it is named as one (excludes the rubble smoke of houses/towers)
                    bool body = du.Type == 30 || (du.Type == 20 && (du.Name ?? "").StartsWith("Dead", StringComparison.OrdinalIgnoreCase));
                    if (body && du.HasCorpseDecayStorage && du.InteractionMode == 0) ids.Add(dead);
                }
            return ids.ToList();
        }

        IEnumerable<int> CorpseGraphics(IEnumerable<int> corpseIds)
        {
            var g = new SortedSet<int>();
            foreach (int id in corpseIds)
                ForAll(id, u => { if (HasGraphic(u.StandingGfx) && GraphicFrames(u.StandingGfx) > 1) g.Add(u.StandingGfx); });
            return g;
        }

        /// <summary>True when every corpse is currently kept (no decay).</summary>
        public bool CorpsesKept()
        {
            var ids = CorpseUnitIds();
            if (ids.Count == 0) return false;
            bool all = true;
            foreach (int id in ids) ForAll(id, u => { if (u.ResourceDecay != 0) all = false; });
            return all;
        }

        /// <summary>Turns "keep corpses" on/off for all civs. Returns the number of corpse unit ids changed (0 = none found).</summary>
        public int SetKeepCorpses(bool keep)
        {
            var ids = CorpseUnitIds();
            foreach (int id in ids)
                ForAll(id, u =>
                {
                    if (keep) u.ResourceDecay = 0;
                    else if (u.ResourceDecay == 0) u.ResourceDecay = DefaultCorpseDecay;
                });
            foreach (int g in CorpseGraphics(ids))
            {
                float fd = GraphicFrameDuration(g);
                if (keep && fd > 0 && fd < FrozenThreshold) SetGraphicFrameDuration(g, fd * FreezeFactor);
                else if (!keep && fd >= FrozenThreshold) SetGraphicFrameDuration(g, fd / FreezeFactor);
            }
            return ids.Count;
        }

        public static DatFile Parse(byte[] d)
        {
            for (int c = 2; c + 300 < d.Length; c++)
            {
                if (d[c] > 5 || !char.IsLetter((char)d[c + 1])) continue;
                int rc = Bin.U16(d, c + 21);
                int cnt = Bin.U16(d, c - 2);
                if (rc < 1 || rc > 300 || cnt < 1 || cnt > 64) continue;
                try
                {
                    var f = new DatFile();
                    f.Version = Encoding.ASCII.GetString(d, 0, 8).TrimEnd('\0', ' ');
                    int p = c;
                    for (int ci = 0; ci < cnt; ci++)
                    {
                        var civ = new DatCiv();
                        int r = Bin.U16(d, p + 21);
                        int headLen = 25 + r * 4 + 1;
                        civ.Head = Bin.Slice(d, p, headLen);
                        civ.Name = Bin.Latin1.GetString(d, p + 1, 20).TrimEnd('\0');
                        p += headLen;
                        int uc = Bin.U16(d, p); p += 2;
                        civ.Ptr = new int[uc];
                        for (int i = 0; i < uc; i++) { civ.Ptr[i] = BitConverter.ToInt32(d, p); p += 4; }
                        for (int i = 0; i < uc; i++)
                        {
                            if (civ.Ptr[i] == 0) continue;
                            if (Bin.I16(d, p + 3) != i) throw new Exception("id mismatch");
                            int e;
                            civ.Units[i] = DatUnit.Parse(d, p, out e);
                            p = e;
                        }
                        if (civ.Name.Length == 0 || civ.Name.Any(ch => ch < 32 || ch > 126) || uc == 0 || civ.Units.Count == 0)
                            throw new Exception("not a civ");
                        f.Civs.Add(civ);
                    }
                    if (f.Civs.Sum(cv => cv.Units.Count) < 50) throw new Exception("too few units");
                    f.prefix = Bin.Slice(d, 0, c - 2);
                    f.suffix = Bin.Slice(d, p, d.Length - p);
                    return f;
                }
                catch (Exception) { /* not the civ section, keep scanning */ }
            }
            throw new Exception("Không đọc được cấu trúc empires.dat (chỉ hỗ trợ bản Rise of Rome - data2\\empires.dat).");
        }

        public byte[] Serialize()
        {
            var ms = new MemoryStream();
            ms.Write(prefix, 0, prefix.Length);
            var b = new byte[4];
            Bin.W16(b, 0, Civs.Count); ms.Write(b, 0, 2);
            foreach (var civ in Civs)
            {
                ms.Write(civ.Head, 0, civ.Head.Length);
                Bin.W16(b, 0, civ.Ptr.Length); ms.Write(b, 0, 2);
                foreach (int p in civ.Ptr) { Bin.W32(b, 0, (uint)p); ms.Write(b, 0, 4); }
                for (int i = 0; i < civ.Ptr.Length; i++)
                {
                    if (civ.Ptr[i] == 0) continue;
                    byte[] u = civ.Units[i].Build();
                    ms.Write(u, 0, u.Length);
                }
            }
            ms.Write(suffix, 0, suffix.Length);
            return ms.ToArray();
        }

        public void Save(string path)
        {
            File.WriteAllBytes(path, Bin.Deflate(Serialize()));
        }

        /// <summary>The unit as defined for the first real civ that has it (civ 0 is Gaia).</summary>
        public DatUnit Get(int id)
        {
            DatUnit u;
            for (int i = 1; i < Civs.Count; i++) if (Civs[i].Units.TryGetValue(id, out u)) return u;
            if (Civs.Count > 0 && Civs[0].Units.TryGetValue(id, out u)) return u;
            return null;
        }

        public IEnumerable<int> AllIds()
        {
            var s = new SortedSet<int>();
            foreach (var c in Civs) foreach (int k in c.Units.Keys) s.Add(k);
            return s;
        }

        public void ForAll(int id, Action<DatUnit> act)
        {
            DatUnit u;
            foreach (var c in Civs) if (c.Units.TryGetValue(id, out u)) act(u);
        }

        // ---------------------------------------------------------------------------------
        // Map revealer: invisible, unselectable static object (copy of the Flag, type 30) with a big line of sight.
        // A grid of them owned by a player in a scenario lights up the whole map for that player.
        // ---------------------------------------------------------------------------------
        public const string RevealerName = "Map_Revealer";
        public const float RevealerLos = 16f;
        const int FlagId = 162;

        /// <summary>Id of the map revealer unit in this empires.dat, or -1.</summary>
        public int FindRevealer()
        {
            foreach (int id in AllIds())
            {
                var u = Get(id);
                if (u != null && u.Name == RevealerName) return id;
            }
            return -1;
        }

        /// <summary>Creates the map revealer unit (all civs). Returns its id.</summary>
        public int CreateRevealer()
        {
            if (Get(FlagId) == null) throw new Exception("Không thấy unit Flag [162] để tạo Map Revealer.");
            int id = Clone(FlagId, RevealerName);
            ForAll(id, u =>
            {
                u.LOS = RevealerLos;
                u.StandingGfx = -1;            // invisible
                u.DyingGfx = -1;
                u.HP = 32767;
                u.SizeX = u.SizeY = 0.1f;      // does not block movement
                u.Pre[78] = 0;                 // interaction mode: cannot be selected / attacked
                u.Pre[79] = 0;                 // not on the minimap
                for (int i = 0; i < 3; i++)    // no resource storages (the flag counts as a "discovery")
                {
                    int o = 116 + i * 7;
                    Bin.W16(u.Pre, o, -1); Bin.WF(u.Pre, o + 2, 0); u.Pre[o + 6] = 0;
                }
            });
            return id;
        }

        /// <summary>Copies unit baseId (stats + graphics) to a new unit id in every civ that has it. Returns the new id.</summary>
        public int Clone(int baseId, string newName)
        {
            int maxPresent = -1, minLen = int.MaxValue, maxLen = 0;
            foreach (var c in Civs)
            {
                foreach (int k in c.Units.Keys) if (k > maxPresent) maxPresent = k;
                minLen = Math.Min(minLen, c.Ptr.Length);
                maxLen = Math.Max(maxLen, c.Ptr.Length);
            }
            // prefer an id that no civ uses (keeps the unit table size unchanged); append only if none is free
            Func<int, bool> free = id =>
            {
                foreach (var c in Civs) if (c.Ptr[id] != 0) return false;
                return true;
            };
            int newId = -1;
            for (int id = maxPresent + 1; id < minLen && newId < 0; id++) if (free(id)) newId = id;
            for (int id = Math.Min(maxPresent, minLen - 1); id > 0 && newId < 0; id--) if (free(id)) newId = id;
            if (newId < 0)
            {
                newId = Math.Max(maxLen, maxPresent + 1);
                foreach (var c in Civs)
                {
                    var p = c.Ptr;
                    Array.Resize(ref p, newId + 1);
                    c.Ptr = p;
                }
            }
            foreach (var c in Civs)
            {
                DatUnit b;
                if (!c.Units.TryGetValue(baseId, out b)) continue;
                var n = b.Clone();
                n.Id = newId;
                n.CopyId = newId;
                n.Name = newName;
                c.Units[newId] = n;
                c.Ptr[newId] = c.Ptr[baseId];
            }
            return newId;
        }
    }
}
