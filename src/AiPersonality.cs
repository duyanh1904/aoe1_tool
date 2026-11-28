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
            "4 - Săn tìm đối thủ (trinh sát và đánh theo đợt)",
        };

        const string Marker = "//AoeUnitTool AI level ";
        static readonly Regex Setting = new Regex(@"^(\s*)(\d+)(\s+)(-?\d+)(.*)$");
        static readonly Regex Variant = new Regex(@"^\s*VC\s", RegexOptions.IgnoreCase);

        // Land scouting and attack waves. Leave naval and economic settings to the personality.
        static readonly Dictionary<int, int> Hunt = new Dictionary<int, int>
        {
            { 42, 1 }, { 43, 1 }, { 44, 2 },       // one scout group, one or two units
            { 36, 3 }, { 16, 4 }, { 26, 12 },      // up to three attack groups of 4..12
            { 46, 20 }, { 48, 5 }, { 47, 2 },      // attack interval, response interval, coordination
            { 19, 99 }, { 20, 100 }, { 49, 0 },    // react to sightings and continue after a kill
            { 38, 1 }, { 25, 1 }, { 28, 3 },       // small home guard
            { 41, 2 }, { 76, 4 }                   // gathering distance and idle limit
        };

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
                if (m == null) return 0;
                return int.TryParse(m.Substring(Marker.Length).Trim(), out v) && v >= 0 && v < Levels.Length ? v : -1;
            }).Distinct().ToList();
            return lv.Count == 1 ? lv[0] : lv.Count == 0 ? 0 : -1;
        }

        /// <summary>Applies a level to every .per (0 = restore originals). Returns the number of files written.</summary>
        public static int Apply(string gameDir, int level)
        {
            if (level < 0 || level >= Levels.Length) throw new ArgumentOutOfRangeException("level");
            var files = Files(gameDir);
            if (files.Length == 0) throw new Exception("Không thấy file *.per trong " + Dir(gameDir));
            string bdir = BackupDir(gameDir);
            Directory.CreateDirectory(bdir);
            foreach (var f in files)
            {
                string b = Path.Combine(bdir, Path.GetFileName(f));
                bool touched = File.ReadLines(f).Any(l => l.StartsWith(Marker));
                if (!File.Exists(b) && touched) throw new IOException("Thiếu bản gốc: " + b);
                if (!File.Exists(b) && !touched) File.Copy(f, b);          // keep the very first original
            }
            int n = 0;
            foreach (var f in files)
            {
                string b = Path.Combine(bdir, Path.GetFileName(f));
                if (level == 0)
                {
                    File.Copy(b, f, true);
                    n++;
                    continue;
                }
                var lines = File.ReadAllLines(b).ToList();
                if (!lines.Any(l => Setting.IsMatch(l)))
                {
                    // Default.per is empty ("set out of the code"): start from a complete personality instead
                    string full = Directory.GetFiles(bdir, "*.per").FirstOrDefault(x => Path.GetFileName(x).Equals("Super aggressive.per", StringComparison.OrdinalIgnoreCase))
                               ?? Directory.GetFiles(bdir, "*.per").FirstOrDefault(x => File.ReadLines(x).Any(l => Setting.IsMatch(l)));
                    if (full != null) lines = File.ReadAllLines(full).ToList();
                }
                SetLevel(lines, level);
                File.WriteAllLines(f, lines);
                n++;
            }
            return n;
        }

        public static void SetLevel(List<string> lines, int level)
        {
            lines.RemoveAll(l => l.StartsWith(Marker));
            var settings = level == 4 ? Hunt : Presets.ToDictionary(kv => kv.Key, kv => kv.Value[level - 1]);
            // VC sections override individual default settings. Put missing keys in
            // the default section and update any explicit VC overrides in place.
            int end = lines.FindIndex(l => Variant.IsMatch(l) || l.Trim().Equals("END", StringComparison.OrdinalIgnoreCase));
            if (end < 0) end = lines.Count;
            var seen = new HashSet<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                var m = Setting.Match(lines[i]);
                int id, value;
                if (!m.Success || !int.TryParse(m.Groups[2].Value, out id) || !settings.TryGetValue(id, out value)) continue;
                lines[i] = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + value.ToString().PadRight(m.Groups[4].Value.Length) + m.Groups[5].Value;
                if (i < end) seen.Add(id);
            }
            foreach (var kv in settings.Where(kv => !seen.Contains(kv.Key)))
                lines.Insert(end++, kv.Key.ToString().PadRight(6) + kv.Value.ToString().PadRight(6) + "//added by AoeUnitTool");
            lines.Insert(0, Marker + level);
        }
    }
}
