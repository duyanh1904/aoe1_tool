using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AoeUnitTool
{
    static class Program
    {
        /// <summary>Game folder = folder of the exe or its parent, whichever contains data2\empires.dat.</summary>
        static string FindGameDir()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 3 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(dir, "data2", "empires.dat")) || File.Exists(Path.Combine(dir, "Empiresx.exe"))) return dir;
                var p = Directory.GetParent(dir.TrimEnd('\\'));
                dir = p == null ? null : p.FullName;
            }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

#if SELFTEST
        // Console self-test: round-trips empires.dat and a scenario without changes and checks byte equality.
        static int Main(string[] args)
        {
            if (args[0] == "--clonetest") return CloneTest(args[1]);
            string game = args[0];
            Lang.Init(game);
            byte[] raw = File.ReadAllBytes(Path.Combine(game, "data2", "empires.dat"));
            byte[] d = Bin.Inflate(raw, 0);
            var dat = DatFile.Parse(d);
            byte[] back = dat.Serialize();
            Console.WriteLine("dat civs=" + dat.Civs.Count + " units(civ1)=" + dat.Civs[1].Units.Count + " roundtrip-equal=" + d.SequenceEqual(back));
            var bs = dat.Get(76);
            Console.WriteLine("76: " + bs.DisplayName + " / " + bs.Name + " hp=" + bs.HP + " speed=" + bs.Speed + " atk=" + string.Join(",", bs.Attacks.Select(a => a[0] + ":" + a[1]))
                + " arm=" + string.Join(",", bs.Armours.Select(a => a[0] + ":" + a[1])) + " reload=" + bs.Reload + " food=" + bs.Cost(0) + " gold=" + bs.Cost(3) + " train=" + bs.TrainTime);

            // clone + edit test (in memory)
            int nid = dat.Clone(76, "Test_Clone");
            dat.ForAll(nid, u => { u.HP = 500; u.Attacks[0][1] = 50; u.SyncDisplayed(); });
            var d2 = dat.Serialize();
            var dat2 = DatFile.Parse(d2);
            var c = dat2.Get(nid);
            Console.WriteLine("clone id=" + nid + " name=" + c.Name + " hp=" + c.HP + " atk=" + c.Attacks[0][1] + " civsWithIt=" + dat2.Civs.Count(cv => cv.Units.ContainsKey(nid))
                + " orig76 hp=" + dat2.Get(76).HP);

            for (int i = 1; i < args.Length; i++)
            {
                var s = ScenarioFile.Load(args[i]);
                var lists = s.Lists;
                byte[] f = s.BuildFile(lists, s.NextId);
                var s2 = ScenarioFile.Load(new MemoryFile(f).Path);
                bool same = s.Body.SequenceEqual(s2.Body);
                Console.WriteLine(Path.GetFileName(args[i]) + ": " + s.W + "x" + s.H + " counts=" + string.Join(",", s.Lists.Select(l => l.Count)) + " nextId=" + s.NextId + " maxId=" + s.MaxId() + " body-roundtrip-equal=" + same);
            }
            // placement test: 500 Broad Swordsmen for P1 around P1's densest point, then check overlaps
            {
                var dat0 = DatFile.Parse(d);
                var s = ScenarioFile.Load(args[1]);
                Func<int, DatUnit> info = t => dat0.Get(t);
                var obs = new System.Collections.Generic.List<Obs>();
                foreach (var l in s.Lists) foreach (var u in l)
                {
                    var inf = info(u.Type);
                    bool box = inf == null || inf.Type == 80 || inf.Type == 90 || inf.Type == 10;
                    obs.Add(new Obs { X = u.X, Y = u.Y, Rx = inf == null ? 0.5f : Math.Max(0.1f, inf.SizeX), Ry = inf == null ? 0.5f : Math.Max(0.1f, inf.SizeY), Box = box });
                }
                int best;
                var pts = s.Lists[0].Where(u => { var i = info(u.Type); return i != null && i.Type == 70 && u.Type != 83; }).Select(u => new System.Drawing.PointF(u.X, u.Y));
                var center = Placement.Densest(pts, s.W, s.H, out best);
                float rn = Math.Max(info(76).SizeX, info(76).SizeY);
                var pos = Placement.Compute(s, obs, rn, 1f, null, center, 120, 500, false);
                double minGap = double.MaxValue;
                foreach (var p in pos)
                    foreach (var o in obs)
                    {
                        double gap = o.Box ? Math.Max(Math.Abs(o.X - p.X) - o.Rx, Math.Abs(o.Y - p.Y) - o.Ry) - rn
                                           : Math.Sqrt((o.X - p.X) * (o.X - p.X) + (o.Y - p.Y) * (o.Y - p.Y)) - Math.Max(o.Rx, o.Ry) - rn;
                        if (gap < minGap) minGap = gap;
                    }
                int badTerrain = pos.Count(p => { int t = s.Terrain((int)p.X, (int)p.Y); return Terrain.IsWater(t) || Terrain.IsForest(t); });
                Console.WriteLine("placement: center=(" + center.X + "," + center.Y + ") soldiersNear=" + best + " placed=" + pos.Count + " minGapToExisting=" + minGap.ToString("0.00") + " badTerrain=" + badTerrain);

                var lists = s.Lists.Select(l => l.ToList()).ToArray();
                uint next = Math.Max(s.NextId, s.MaxId() + 1);
                foreach (var p in pos) { var u = ScnUnit.Make(p.X, p.Y, 76, 0); u.Id = next++; lists[0].Add(u); }
                var mf = new MemoryFile(s.BuildFile(lists, next));
                var s2 = ScenarioFile.Load(mf.Path);
                Console.WriteLine("after save: counts=" + string.Join(",", s2.Lists.Select(l => l.Count)) + " nextId=" + s2.NextId + " maxId=" + s2.MaxId());
            }
            return 0;
        }

        // Full "new unit" flow on a COPY of the game folder: clone 76, own name, HP 450, save dat + language.dll, read back.
        static int CloneTest(string dir)
        {
            Lang.Init(dir);
            string before5185 = Lang.Get(5185), before5186 = Lang.Get(5186);
            var dat = DatFile.Load(Path.Combine(dir, "data2", "empires.dat"));
            int nid = dat.Clone(76, "Broadswordman 5");
            int lid = Lang.AllocateCustomId();
            dat.ForAll(nid, u => { u.LangName = lid; u.HP = 450; });
            Lang.Pending[lid] = "Broadswordman 5";
            dat.Save(dat.Path);
            bool wrote = Lang.WritePending();
            var back = DatFile.Load(dat.Path);
            var c = back.Get(nid);
            Console.WriteLine("clone id=" + nid + " in " + back.Civs.Count(cv => cv.Units.ContainsKey(nid)) + " civs, hp=" + c.HP + " langId=" + c.LangName +
                              " display='" + c.DisplayName + "' (lang backup " + wrote + ")");
            Console.WriteLine("other strings unchanged: " + (Lang.Get(5185) == before5185 && Lang.Get(5186) == before5186) + " ('" + Lang.Get(5186) + "')");
            Console.WriteLine("orig 76 hp=" + back.Get(76).HP + " name='" + back.Get(76).DisplayName + "'");
            return 0;
        }

        class MemoryFile
        {
            public string Path;
            public MemoryFile(byte[] data) { Path = System.IO.Path.GetTempFileName(); File.WriteAllBytes(Path, data); }
        }
#else
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var f = new MainForm(FindGameDir());
            if (args.Length > 0 && File.Exists(args[0])) f.StartupFile = args[0];   // drag a .scx onto the exe
            Application.Run(f);
        }
#endif
    }
}
