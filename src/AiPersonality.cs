using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AoeUnitTool
{
    /// <summary>
    /// Computer-player aggressiveness: rewrites the strategic numbers ("id value //name" lines) of every
    /// data2\*.per personality file. Originals are copied once to data2\per_goc\ and can be restored.
    /// </summary>
    static class AiPersonality
    {
        public static readonly string[] Levels =
        {
            "0 - Gốc (như game)",
            "1 - Hung hăng (nhiều nhóm hơn, ít rút lui)",
            "2 - Điên cuồng (gần như mọi quân đi đánh)",
            "3 - Tử chiến (toàn quân xông lên, không rút, đánh đến chết)",
        };

        const string Marker = "//AoeUnitTool AI level ";

        // strategic number -> value for levels 1..3
        static readonly Dictionary<int, int[]> Presets = new Dictionary<int, int[]>
        {
            { 36, new[] { 6, 12, 25 } },     // SNNumberAttackGroups
            { 16, new[] { 2, 1, 1 } },       // SNMinimumAttackGroupSize
            { 26, new[] { 20, 50, 100 } },   // SNMaximumAttackGroupSize
            { 38, new[] { 1, 0, 0 } },       // SNNumberDefendGroups
            { 25, new[] { 2, 0, 0 } },       // SNMinimumDefendGroupSize
            { 28, new[] { 3, 0, 0 } },       // SNMaximumDefendGroupSize
            { 42, new[] { 0, 0, 0 } },       // SNNumberExploreGroups (explorers -> attackers)
            { 46, new[] { 15, 5, 0 } },      // SNAttackSeparationTime (s between attacks)
            { 48, new[] { 15, 5, 0 } },      // SNAttackResponseSeparationTime
            { 47, new[] { 2, 2, 2 } },       // SNAttackCoordination
            { 30, new[] { 99, 99, 99 } },    // SNPercentHealthRetreat (99 = practically never retreat)
            { 31, new[] { 99, 99, 99 } },    // SNPercentDeathRetreat
            { 91, new[] { 99, 99, 99 } },    // SNPercentUnitHealthRetreat
            { 49, new[] { 0, 0, 0 } },       // SNRetreatAfterTargetDestroyed: keep going
            { 19, new[] { 99, 99, 99 } },    // SNPercentEnemySightedResponse
            { 20, new[] { 60, 100, 200 } },  // SNEnemySightedResponseDistance
            { 76, new[] { 8, 4, 1 } },       // SNConsecutiveIdleUnitLimit: idle units get re-tasked sooner
            { 41, new[] { 3, 2, 1 } },       // SNAttackGroupGatherSpacing
        };

        public static string Dir(string gameDir) { return Path.Combine(gameDir, "data2"); }
        static string BackupDir(string gameDir) { return Path.Combine(Dir(gameDir), "per_goc"); }

        public static string[] Files(string gameDir)
        {
            var d = Dir(gameDir);
            return Directory.Exists(d) ? Directory.GetFiles(d, "*.per") : new string[0];
        }

        /// <summary>Level written by this tool (from the marker line), 0 when untouched, -1 when files disagree.</summary>
        public static int Current(string gameDir)
        {
            var lv = Files(gameDir).Select(f =>
            {
                var m = File.ReadLines(f).FirstOrDefault(l => l.StartsWith(Marker));
                int v;
                return m != null && int.TryParse(m.Substring(Marker.Length).Trim(), out v) ? v : 0;
            }).Distinct().ToList();
            return lv.Count == 1 ? lv[0] : lv.Count == 0 ? 0 : -1;
        }

        /// <summary>Applies a level to every .per (0 = restore originals). Returns the number of files written.</summary>
        public static int Apply(string gameDir, int level)
        {
            var files = Files(gameDir);
            if (files.Length == 0) throw new Exception("Không thấy file *.per trong " + Dir(gameDir));
            string bdir = BackupDir(gameDir);
            Directory.CreateDirectory(bdir);
            foreach (var f in files)
            {
                string b = Path.Combine(bdir, Path.GetFileName(f));
                bool touched = File.ReadLines(f).Any(l => l.StartsWith(Marker));
                if (!File.Exists(b) && !touched) File.Copy(f, b);          // keep the very first original
            }
            int n = 0;
            foreach (var f in files)
            {
                string b = Path.Combine(bdir, Path.GetFileName(f));
                if (!File.Exists(b)) continue;                               // no original known: never guess
                var lines = File.ReadAllLines(b).ToList();
                var re = new Regex(@"^(\s*)(\d+)(\s+)(-?\d+)(.*)$");
                if (level > 0 && !lines.Any(l => re.IsMatch(l)))
                {
                    // Default.per is empty ("set out of the code"): start from a complete personality instead
                    string full = Directory.GetFiles(bdir, "*.per").FirstOrDefault(x => Path.GetFileName(x).Equals("Super aggressive.per", StringComparison.OrdinalIgnoreCase))
                               ?? Directory.GetFiles(bdir, "*.per").FirstOrDefault(x => File.ReadLines(x).Any(l => re.IsMatch(l)));
                    if (full != null) lines = File.ReadAllLines(full).ToList();
                }
                if (level > 0)
                {
                    var seen = new HashSet<int>();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var m = re.Match(lines[i]);
                        int id;
                        if (!m.Success || !int.TryParse(m.Groups[2].Value, out id) || !Presets.ContainsKey(id)) continue;
                        lines[i] = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + Presets[id][level - 1].ToString().PadRight(m.Groups[4].Value.Length) + m.Groups[5].Value;
                        seen.Add(id);
                    }
                    int end = lines.FindLastIndex(l => l.Trim().Equals("END", StringComparison.OrdinalIgnoreCase));
                    if (end < 0) end = lines.Count;
                    foreach (var kv in Presets.Where(kv => !seen.Contains(kv.Key)))
                        lines.Insert(end++, kv.Key.ToString().PadRight(6) + kv.Value[level - 1].ToString().PadRight(6) + "//added by AoeUnitTool");
                    lines.Insert(0, Marker + level);
                }
                File.WriteAllLines(f, lines);
                n++;
            }
            return n;
        }
    }
}
